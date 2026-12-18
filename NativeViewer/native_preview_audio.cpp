#include "native_preview_audio.h"
#include "audio_zoom.h"
#include "engine_host.h"
#include "terrain_scene.h"
#include "native_texture_staging.h"
#include "preview_sound_bank.h"

#include <array>
#include <chrono>
#include <thread>
#include <cmath>
#include <cstddef>
#include <fstream>
#include <optional>
#include <stdexcept>
#include <string_view>
#include <unordered_map>
#include <utility>

namespace native_viewer {
namespace {
using GlobalMethod = void(*)();
using Method = void(*)(void*);
using Query = bool(*)(void*);
using Volume = void(*)(void*, float);
using Listener = void(*)(SceneVector*, SceneVector*, SceneVector*, float, SceneVector*);
using Emitter = void(*)(void*, SceneVector*, SceneVector*, SceneVector*, SceneVector*, float);
using PathPrefix = void(*)(const char*);
static_assert(sizeof(SceneVector) == 12);

bool finite(SceneVector v) {
    return std::isfinite(v.x) && std::isfinite(v.y) && std::isfinite(v.z);
}

bool valid_pitch(float pitch) {
    // LoadPrepared creates voices with a maximum frequency ratio of 2.
    return pitch >= 1.0f / 1024.0f && pitch <= 2.0f;
}

std::uint32_t read_u32(const unsigned char* bytes) {
    return std::uint32_t(bytes[0]) | (std::uint32_t(bytes[1]) << 8) |
           (std::uint32_t(bytes[2]) << 16) | (std::uint32_t(bytes[3]) << 24);
}

bool has_loop_data(const std::filesystem::path& path) {
    std::ifstream wave(path, std::ios::binary | std::ios::ate);
    const auto length = wave.tellg();
    wave.seekg(0);
    std::array<char, 12> riff{};
    if (!wave.read(riff.data(), riff.size()) || std::string_view(riff.data(), 4) != "RIFF" ||
        std::string_view(riff.data()+8, 4) != "WAVE")
        return false;
    std::array<char, 8> chunk{};
    while (wave.read(chunk.data(), chunk.size())) {
        const auto size = read_u32(reinterpret_cast<const unsigned char*>(chunk.data()+4));
        if (length-wave.tellg() < std::streamoff(size)) return false;
        // Play(true) takes rand() modulo the cached data size shifted by 9.
        if (std::string_view(chunk.data(), 4) == "data") return size >= 512;
        wave.seekg(std::streamoff(size) + (size & 1), std::ios::cur);
    }
    return false;
}

struct PreviewMixer {
    EngineHost& host;
    std::filesystem::path directory;
    std::string path_prefix;
    GlobalMethod shutdown;
    Listener refresh_listener;
    PathPrefix set_prefix;
    std::unordered_map<std::string, std::string> staged_banks;
    std::optional<CameraState> listener_camera;

    explicit PreviewMixer(EngineHost& engine)
        : host(engine),
          directory(engine.private_directory()),
          path_prefix(native_asset_path(directory)),
          shutdown(engine.resolve<GlobalMethod>("?C3DSound_Destroy@@YAXXZ")),
          refresh_listener(engine.resolve<Listener>("?C3DSound_RefreshListener@@YAXVC3DVECTOR3@@00M0@Z")),
          set_prefix(engine.resolve<PathPrefix>("?C3DPath_SetPathPrefix@@YAXPEBD@Z")) {
        if (path_prefix.empty() || path_prefix.size() > 180)
            throw std::runtime_error("Invalid C3D audio staging path");
        path_prefix += '/';
        const auto initialize = engine.resolve<GlobalMethod>("?C3DSound_Initialize@@YAXXZ");
        const auto master_volume = engine.resolve<void(*)(float)>("?C3DSound_SetVolume@@YAXM@Z");
        initialize();
        master_volume(1.0f);
    }

    ~PreviewMixer() { shutdown(); }

    std::string bank_file(const std::string& event) {
        if (const auto found = staged_banks.find(event); found != staged_banks.end())
            return found->second;
        const auto stem = "wo_audio_" + std::to_string(staged_banks.size() + 1);
        auto filename = stem + ".ini";
        // The bank and WAVs are immutable once staged for this C3D session.
        // Managers provide separate voices and C3D shares the cached samples.
        prepare_sound_bank("media_soviet", directory, event, stem);
        staged_banks.emplace(event, filename);
        return filename;
    }

    bool update_listener(const CameraState& camera, const PreviewTime& time) {
        if (listener_camera) {
            const auto& last = *listener_camera;
            if (camera.x == last.x && camera.y == last.y && camera.z == last.z &&
                camera.yaw == last.yaw && camera.pitch == last.pitch)
                return true;
        }
        const float sy = std::sin(camera.yaw), cy = std::cos(camera.yaw);
        const float sp = std::sin(camera.pitch), cp = std::cos(camera.pitch);
        // C3DVECTOR3 by-value arguments are separate aligned caller copies
        // in the Windows x64 ABI.
        alignas(16) SceneVector eye{camera.x, camera.y, camera.z};
        alignas(16) SceneVector front{sy*cp, sp, cy*cp};
        alignas(16) SceneVector up{-sy*sp, cp, -cy*sp};
        alignas(16) SceneVector velocity{};
        if (!finite(eye) || !finite(front) || !finite(up)) return false;
        const auto inverse_dt = time.delta > 0 ? float(time.fps) / float(time.delta) : float(time.fps);
        refresh_listener(&eye, &front, &up, inverse_dt, &velocity);
        listener_camera = camera;
        return true;
    }
};

std::shared_ptr<PreviewMixer> acquire_mixer(EngineHost& host) {
    // EngineHost owns one native engine per helper process. The mixer lives
    // until the last attached audio instance releases its source manager.
    static std::weak_ptr<PreviewMixer> active;
    if (auto mixer = active.lock()) {
        if (&mixer->host != &host)
            throw std::runtime_error("C3D audio is already in use by another engine host");
        return mixer;
    }
    auto mixer = std::make_shared<PreviewMixer>(host);
    active = mixer;
    return mixer;
}
}

struct NativePreviewAudio::Impl {
    std::shared_ptr<PreviewMixer> mixer;
    // 1.2.0.9 allocates 0x50 bytes for this object in CreateWorldAndGuiAudio.
    alignas(16) std::array<std::byte, 0x50> manager{};
    void* (*construct)(void*);
    int (*init_bank)(void*, char*, bool, char*);
    Method stop_all;
    Method destroy;
    Method destruct;
    Method stop_voice;
    Method pause_voice;
    Method resume_voice;
    Query is_queued;
    void (*play_voice)(void*, bool);
    Emitter refresh_emitter;
    void* (*get_voice)(void*,char*,bool);
    Query voice_initialized;
    Volume voice_volume;
    const char* (*voice_filename)(void*);
    std::string event;
    SceneVector position{};
    SceneVector velocity{};
    void* voice{};
    float pitch{1.0f};
    float gain{1.0f};
    float volume{};
    bool constructed{}, playing{}, loop{true}, submitted{};
    std::string bank_event;
    bool moving{true}, retiring{};

    explicit Impl(EngineHost& host)
        : mixer(acquire_mixer(host)),
          construct(host.resolve<void*(*)(void*)>("??0C3D_SOUNDMANAGER@@QEAA@XZ")),
          init_bank(host.resolve<int(*)(void*, char*, bool, char*)>(
              "?Initialize@C3D_SOUNDMANAGER@@QEAAHPEAD_N0@Z")),
          stop_all(host.resolve<Method>("?StopAll@C3D_SOUNDMANAGER@@QEAAXXZ")),
          destroy(host.resolve<Method>("?Destroy@C3D_SOUNDMANAGER@@QEAAXXZ")),
          destruct(host.resolve<Method>("??1C3D_SOUNDMANAGER@@QEAA@XZ")),
          stop_voice(host.resolve<Method>("?Stop@C3D_SOUND3D@@QEAAXXZ")),
          pause_voice(host.resolve<Method>("?Pause@C3D_SOUND3D@@QEAAXXZ")),
          resume_voice(host.resolve<Method>("?Resume@C3D_SOUND3D@@QEAAXXZ")),
          is_queued(host.resolve<Query>("?IsPlaying@C3D_SOUND3D@@QEAA_NXZ")),
          play_voice(host.resolve<void(*)(void*,bool)>("?Play@C3D_SOUND3D@@QEAAX_N@Z")),
          refresh_emitter(host.resolve<Emitter>("?Refresh@C3D_SOUND3D@@QEAAXVC3DVECTOR3@@000M@Z")),
          get_voice(host.resolve<void*(*)(void*,char*,bool)>(
              "?GetSound3DForLoop@C3D_SOUNDMANAGER@@QEAAPEAVC3D_SOUND3D@@PEAD_N@Z")),
          voice_initialized(host.resolve<Query>("?GetInitialized@C3D_SOUND3D@@QEAA_NXZ")),
          voice_volume(host.resolve<Volume>("?SetVolume@C3D_SOUND3D@@QEAAXM@Z")),
          voice_filename(host.resolve<const char*(*)(void*)>("?GetSoundFileName@C3D_SOUND3D@@QEAAPEADXZ")) {}

    void release_bank() noexcept {
        if(!constructed)return;
        stop_all(manager.data());
        destroy(manager.data());
        destruct(manager.data());
        constructed=false;
        bank_event.clear();
    }

    void select(std::string name, SceneVector at, float level, bool repeat, float ratio) {
        struct RestorePrefix {
            PathPrefix set;
            ~RestorePrefix() { set("media_soviet/"); }
        } restore{mixer->set_prefix};
        mixer->set_prefix(mixer->path_prefix.c_str());
        if (bank_event != name) {
            auto bank = mixer->bank_file(name);
            release_bank();
            manager.fill({});
            construct(manager.data());
            constructed = true;
            if (init_bank(manager.data(), bank.data(), true, nullptr) != 0) {
                release_bank();
                throw std::runtime_error("C3D could not open the selected sound bank");
            }
            bank_event = name;
        }
        auto* candidate = get_voice(manager.data(), name.data(), false);
        if (!candidate)
            throw std::runtime_error("C3D 3D sound event is unavailable: " + name);
        if (!voice_initialized(candidate))
            throw std::runtime_error("C3D could not initialize the sound voice: " + name);
        const auto* filename = voice_filename(candidate);
        if (repeat && (!filename || !has_loop_data(mixer->directory / filename)))
            throw std::runtime_error("Sound loop requires a readable WAV with at least 512 bytes of sample data: " + name);
        voice_volume(candidate, level);
        event = std::move(name);
        position = at;
        velocity = {};
        volume = level;
        loop = repeat;
        pitch = ratio;
        gain = 1.0f;
        moving = true;
        voice = candidate;
    }

    void stop_playback() noexcept {
        if (submitted) {
            stop_voice(voice);
            retiring = true;
        }
        playing = false;
        submitted = false;
    }

    bool flush() noexcept {
        stop_voice(voice);
        // The mixer retires the stopped buffer asynchronously. Do not select
        // a new slot or resume the old sample during that processing pass.
        using namespace std::chrono;
        const auto deadline=steady_clock::now()+milliseconds(100);
        while(is_queued(voice)&&steady_clock::now()<deadline)
            std::this_thread::sleep_for(milliseconds(1));
        return is_queued(voice);
    }

    void clear_voice() noexcept {
        if (!voice) return;
        if (flush()) release_bank();
        voice = nullptr;
        playing = false;
        submitted = false;
        retiring = false;
        event.clear();
    }

    ~Impl() {
        release_bank();
    }
};

NativePreviewAudio::NativePreviewAudio() = default;
NativePreviewAudio::~NativePreviewAudio() = default;

void NativePreviewAudio::set_loop(EngineHost& host, std::string event, SceneVector position, float volume,
                                  bool loop, float pitch) {
    if (event.empty() || event.find('\0') != std::string::npos || !finite(position) ||
        !std::isfinite(volume) || volume < 0.0f || volume > 1.0f)
        throw std::invalid_argument("Sound preview requires an event, a finite position, and volume from 0 to 1");
    if (!valid_pitch(pitch))
        throw std::invalid_argument("Sound preview pitch ratio must be from 1/1024 to 2");
    if (impl_ && &impl_->mixer->host != &host) stop();
    clear();
    if (impl_) {
        impl_->select(std::move(event), position, volume, loop, pitch);
    } else {
        auto sound = std::make_unique<Impl>(host);
        sound->select(std::move(event), position, volume, loop, pitch);
        impl_ = std::move(sound);
    }
}

void NativePreviewAudio::set_motion(SceneVector position, SceneVector velocity, float pitch, float gain, bool moving) {
    if (!impl_ || !impl_->voice) return;
    // The native moving-vehicle calls scale the orientation by speed in km/h.
    const SceneVector native_velocity{velocity.x * 3.6f, velocity.y * 3.6f, velocity.z * 3.6f};
    if (!finite(position) || !finite(native_velocity) || !valid_pitch(pitch) || !(gain >= 0.0f && gain <= 1.0f))
        throw std::invalid_argument("Sound motion requires finite position and velocity, valid pitch, and gain from 0 to 1");
    auto& sound = *impl_;
    sound.position = position;
    sound.velocity = native_velocity;
    sound.pitch = pitch;
    sound.gain = gain;
    sound.moving = moving;
}

void NativePreviewAudio::tick(const CameraState& camera, const PreviewTime& time) {
    if (!impl_ || !impl_->voice) return;
    auto& sound = *impl_;
    const bool active = sound.moving && sound.gain > 0.0f;
    if (time.restart || !active) sound.stop_playback();
    if (!active) return;
    if (!time.playing || !time.realtime) {
        pause();
        return;
    }

    if (!sound.mixer->update_listener(camera, time)) {
        pause();
        return;
    }

    alignas(16) SceneVector source = sound.position;
    // Keep the emitter's bearing and velocity so zooming preserves pitch.
    const float dx=source.x-camera.x,dy=source.y-camera.y,dz=source.z-camera.z;
    const auto focus=audio_zoom_for_source(camera,dx,dy,dz);
    const auto scale=static_cast<float>(focus.distance_scale);
    if(scale<1.f)source={camera.x+dx*scale,camera.y+dy*scale,camera.z+dz*scale};
    alignas(16) SceneVector source_front{0, 0, 1};
    alignas(16) SceneVector source_up{0, 1, 0};
    alignas(16) SceneVector source_velocity = sound.velocity;
    const double horizontal_speed = std::hypot(double(source_velocity.x), double(source_velocity.z));
    if (horizontal_speed > 0) {
        source_front.x = static_cast<float>(source_velocity.x / horizontal_speed);
        source_front.z = static_cast<float>(source_velocity.z / horizontal_speed);
    }
    if (sound.retiring) {
        // Wait for C3D to retire the stopped sample before playing it again.
        // The bank and selected C3D voice remain available throughout.
        sound.retiring = sound.is_queued(sound.voice);
        if (sound.retiring) return;
    }
    // C3D owns the final device mix. Stay within its normal per-voice range.
    sound.voice_volume(sound.voice,std::min(1.f,sound.volume*sound.gain*static_cast<float>(focus.gain)));
    // GetSound3DForLoop reserves this voice for direct spatial updates.
    sound.refresh_emitter(sound.voice, &source, &source_front, &source_up, &source_velocity, sound.pitch);
    if (!sound.playing) {
        if (sound.is_queued(sound.voice))
            sound.resume_voice(sound.voice);
        else if (!sound.submitted || sound.loop)
            sound.play_voice(sound.voice, sound.loop);
        else
            return;
        sound.playing = sound.is_queued(sound.voice);
        if (!sound.playing)
            throw std::runtime_error("C3D could not queue the sound: " + sound.event);
        sound.submitted = true;
    }
}

void NativePreviewAudio::pause() noexcept {
    if (impl_ && impl_->playing) {
        impl_->pause_voice(impl_->voice);
        impl_->playing = false;
    }
}

void NativePreviewAudio::clear() noexcept {
    if (impl_) impl_->clear_voice();
}

void NativePreviewAudio::stop() noexcept {
    impl_.reset();
}

NativePreviewAudioStatus NativePreviewAudio::status() const {
    if (!impl_ || !impl_->voice) return {};
    const bool queued = impl_->is_queued(impl_->voice);
    return {impl_->event, impl_->volume == 0.0f, impl_->playing && queued, queued};
}
}
