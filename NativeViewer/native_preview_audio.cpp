#include "native_preview_audio.h"
#include "engine_host.h"
#include "terrain_scene.h"

#include <array>
#include <chrono>
#include <thread>
#include <cmath>
#include <cstddef>
#include <fstream>
#include <stdexcept>
#include <string_view>
#include <utility>

namespace native_viewer {
namespace {
using GlobalMethod = void(*)();
using Method = void(*)(void*);
using Query = bool(*)(void*);
using Volume = void(*)(void*, float);
using Listener = void(*)(SceneVector*, SceneVector*, SceneVector*, float, SceneVector*);
using Emitter = void(*)(void*, SceneVector*, SceneVector*, SceneVector*, SceneVector*, float);
static_assert(sizeof(SceneVector) == 12);

bool finite(SceneVector v) {
    return std::isfinite(v.x) && std::isfinite(v.y) && std::isfinite(v.z);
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
}

struct NativePreviewAudio::Impl {
    // 1.2.0.9 allocates 0x50 bytes for this object in CreateWorldAndGuiAudio.
    alignas(16) std::array<std::byte, 0x50> manager{};
    GlobalMethod shutdown;
    Method stop_all;
    Method destroy;
    Method destruct;
    Method stop_voice;
    Method pause_voice;
    Method resume_voice;
    Query is_queued;
    void (*play_voice)(void*, bool);
    Listener refresh_listener;
    Emitter refresh_emitter;
    Method refresh_manager;
    void (*master_volume)(float);
    void* (*get_voice)(void*,char*,bool);
    Query voice_initialized;
    Volume voice_volume;
    const char* (*voice_filename)(void*);
    std::string event;
    SceneVector position{};
    void* voice{};
    float pitch{1.0f};
    bool initialized{}, constructed{}, bank_ready{}, muted{true}, playing{}, loop{true}, submitted{};

    explicit Impl(EngineHost& host)
        : shutdown(host.resolve<GlobalMethod>("?C3DSound_Destroy@@YAXXZ")),
          stop_all(host.resolve<Method>("?StopAll@C3D_SOUNDMANAGER@@QEAAXXZ")),
          destroy(host.resolve<Method>("?Destroy@C3D_SOUNDMANAGER@@QEAAXXZ")),
          destruct(host.resolve<Method>("??1C3D_SOUNDMANAGER@@QEAA@XZ")),
          stop_voice(host.resolve<Method>("?Stop@C3D_SOUND3D@@QEAAXXZ")),
          pause_voice(host.resolve<Method>("?Pause@C3D_SOUND3D@@QEAAXXZ")),
          resume_voice(host.resolve<Method>("?Resume@C3D_SOUND3D@@QEAAXXZ")),
          is_queued(host.resolve<Query>("?IsPlaying@C3D_SOUND3D@@QEAA_NXZ")),
          play_voice(host.resolve<void(*)(void*,bool)>("?Play@C3D_SOUND3D@@QEAAX_N@Z")),
          refresh_listener(host.resolve<Listener>("?C3DSound_RefreshListener@@YAXVC3DVECTOR3@@00M0@Z")),
          refresh_emitter(host.resolve<Emitter>("?Refresh@C3D_SOUND3D@@QEAAXVC3DVECTOR3@@000M@Z")),
          refresh_manager(host.resolve<Method>("?Refresh@C3D_SOUNDMANAGER@@QEAAXXZ")),
          master_volume(host.resolve<void(*)(float)>("?C3DSound_SetVolume@@YAXM@Z")),
          get_voice(host.resolve<void*(*)(void*,char*,bool)>(
              "?GetSound3DForLoop@C3D_SOUNDMANAGER@@QEAAPEAVC3D_SOUND3D@@PEAD_N@Z")),
          voice_initialized(host.resolve<Query>("?GetInitialized@C3D_SOUND3D@@QEAA_NXZ")),
          voice_volume(host.resolve<Volume>("?SetVolume@C3D_SOUND3D@@QEAAXM@Z")),
          voice_filename(host.resolve<const char*(*)(void*)>("?GetSoundFileName@C3D_SOUND3D@@QEAAPEADXZ")) {}

    void initialize(EngineHost& host) {
        const auto init_audio = host.resolve<GlobalMethod>("?C3DSound_Initialize@@YAXXZ");
        const auto construct = host.resolve<void*(*)(void*)>("??0C3D_SOUNDMANAGER@@QEAA@XZ");
        const auto init_bank = host.resolve<int(*)(void*,char*,bool,char*)>(
            "?Initialize@C3D_SOUNDMANAGER@@QEAAHPEAD_N0@Z");
        init_audio();
        initialized = true;
        // This is the mastering voice in this C3D instance.
        master_volume(0.0f);
        construct(manager.data());
        constructed = true;
        char bank[] = "sounds/script.ini";
        bank_ready = init_bank(manager.data(), bank, true, nullptr) == 0;
    }

    void select(std::string name, SceneVector at, float volume, bool repeat, float ratio) {
        if (!bank_ready) throw std::runtime_error("C3D could not open the stock sound bank");
        auto* candidate = get_voice(manager.data(), name.data(), false);
        if (!candidate)
            throw std::runtime_error("C3D 3D sound event is unavailable: " + name);
        if (!voice_initialized(candidate))
            throw std::runtime_error("C3D could not initialize the sound voice: " + name);
        const auto* filename = voice_filename(candidate);
        if (repeat && (!filename || !has_loop_data(std::filesystem::path("media_soviet") / filename)))
            throw std::runtime_error("Sound loop requires a readable WAV with at least 512 bytes of sample data: " + name);
        master_volume(volume);
        voice_volume(candidate, 1.0f);
        event = std::move(name);
        position = at;
        muted = volume == 0.0f;
        loop = repeat;
        pitch = ratio;
        voice = candidate;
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

    bool stop_loop() noexcept {
        if (!voice) return false;
        const bool queued = flush();
        voice = nullptr;
        playing = false;
        submitted = false;
        event.clear();
        muted = true;
        return queued;
    }

    ~Impl() {
        stop_loop();
        if (constructed) {
            stop_all(manager.data());
            destroy(manager.data());
            destruct(manager.data());
        }
        if (initialized) shutdown();
    }
};

NativePreviewAudio::NativePreviewAudio() = default;
NativePreviewAudio::~NativePreviewAudio() = default;

void NativePreviewAudio::set_loop(EngineHost& host, std::string event, SceneVector position, float volume,
                                  bool loop, float pitch) {
    if (event.empty() || event.find('\0') != std::string::npos || !finite(position) ||
        !std::isfinite(volume) || volume < 0.0f || volume > 1.0f)
        throw std::invalid_argument("Sound preview requires an event, a finite position, and volume from 0 to 1");
    // LoadPrepared creates voices with a maximum frequency ratio of 2.
    if (!std::isfinite(pitch) || pitch < 1.0f/1024.0f || pitch > 2.0f)
        throw std::invalid_argument("Sound preview pitch ratio must be from 1/1024 to 2");
    clear();
    if (!impl_) {
        auto sound = std::make_unique<Impl>(host);
        sound->initialize(host);
        impl_ = std::move(sound);
    }
    impl_->select(std::move(event), position, volume, loop, pitch);
    queued_after_stop_ = false;
}

void NativePreviewAudio::tick(const CameraState& camera, const PreviewTime& time) {
    if (!impl_ || !impl_->voice) return;
    auto& sound = *impl_;
    if (time.restart) {
        if(sound.submitted)sound.flush();
        sound.playing = false;
        sound.submitted = false;
    }
    if (!time.playing || !time.realtime) {
        pause();
        return;
    }

    const float sy = std::sin(camera.yaw), cy = std::cos(camera.yaw);
    const float sp = std::sin(camera.pitch), cp = std::cos(camera.pitch);
    // The exported ByVal C3DVECTOR3 parameters use pointers to separate,
    // aligned caller copies in the Windows x64 ABI.
    alignas(16) SceneVector eye{camera.x, camera.y, camera.z};
    alignas(16) SceneVector front{sy*cp, sp, cy*cp};
    alignas(16) SceneVector up{-sy*sp, cp, -cy*sp};
    alignas(16) SceneVector listener_velocity{};
    if (!finite(eye) || !finite(front) || !finite(up)) {
        pause();
        return;
    }
    const auto inverse_dt = time.delta > 0 ? float(time.fps) / float(time.delta) : float(time.fps);
    sound.refresh_listener(&eye, &front, &up, inverse_dt, &listener_velocity);

    alignas(16) SceneVector source = sound.position;
    alignas(16) SceneVector source_front{0, 0, 1};
    alignas(16) SceneVector source_up{0, 1, 0};
    alignas(16) SceneVector source_velocity{};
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
    sound.refresh_manager(sound.manager.data());
}

void NativePreviewAudio::pause() noexcept {
    if (impl_ && impl_->playing) {
        impl_->pause_voice(impl_->voice);
        impl_->playing = false;
    }
}

void NativePreviewAudio::clear() noexcept {
    if (impl_ && impl_->voice)
        queued_after_stop_ = impl_->stop_loop();
}

void NativePreviewAudio::stop() noexcept {
    clear();
    impl_.reset();
}

NativePreviewAudioStatus NativePreviewAudio::status() const {
    if (!impl_ || !impl_->voice) return {{}, true, false, queued_after_stop_};
    const bool queued = impl_->is_queued(impl_->voice);
    return {impl_->event, impl_->muted, impl_->playing && queued, queued};
}
}
