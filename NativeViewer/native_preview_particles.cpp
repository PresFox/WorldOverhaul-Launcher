#include "native_preview_particles.h"
#include "engine_host.h"
#include "native_timer.h"
#include "native_particle_heat.h"
#include "preview_particle_library.h"

#include <algorithm>
#include <array>
#include <cmath>
#include <cstddef>
#include <iterator>
#include <utility>

namespace native_viewer {
namespace {
constexpr int regular_rate = 60;
// C3D's first Refresh activates a newborn at age zero. Distance trails need
// short steps to resolve millisecond fades before a fast vehicle moves away.
constexpr int trail_rate = 480;
constexpr double time_tolerance = 1e-9;
constexpr std::size_t max_emitters = 16;
using Method = void(*)(void*);
using Constructor = void*(*)(void*);
using Spawn = void(*)(void*, const SceneVector*, const SceneVector*, bool, float, float, bool, float);
using SpawnDistance = void(*)(void*, float*, float, float, SceneVector*, SceneVector*, int,
                              float, float, float, SceneVector*);
using Refresh = void(*)(void*, void*, void*);
using Render = void(*)(void*, int, int, int, int, void*, void*, void*);

bool valid_position(SceneVector position) {
    return std::abs(position.x) <= 1000000.f && std::abs(position.y) <= 1000000.f &&
           std::abs(position.z) <= 1000000.f;
}
}

struct NativePreviewParticles::Impl {
    struct Emitter {
        void* effect;
        PreviewEmitter source;
        double period;
        double next_spawn{};
        std::optional<SceneVector> previous_body;
        float carry{};
    };

    // Object sizes are from the x64 1.2.0.9 call sites and layouts.
    alignas(16) std::array<std::byte, 0x10710> billboard{};
    alignas(16) std::array<std::byte, 0x240> library{};
    alignas(16) std::array<std::byte, 0x30> timer{};
    Method destroy_billboard{}, destruct_billboard{}, clear_library{}, destruct_library{}, stop_particles{};
    Spawn spawn{};
    SpawnDistance spawn_distance{};
    Refresh refresh{};
    Render render{};
    void (*set_shader)(void*, void*, const char*){};
    Method fog_only{};
    void* shader{};
    bool billboard_constructed{}, library_constructed{}, custom{};
    std::vector<Emitter> emitters;
    int rate{regular_rate};
    std::int64_t timeline_tick{};
    std::int64_t simulated_ticks{};

    ~Impl() {
        if (library_constructed) {
            clear_library(library.data());
            destruct_library(library.data());
        }
        if (billboard_constructed) {
            destroy_billboard(billboard.data());
            destruct_billboard(billboard.data());
        }
    }

    void initialize(EngineHost& host, PreviewParticleLibrary files = {}) {
        custom = files.custom;
        destroy_billboard = host.resolve<Method>("?Destroy@C3D_BILLBOARD@@QEAAXXZ");
        destruct_billboard = host.resolve<Method>("??1C3D_BILLBOARD@@QEAA@XZ");
        clear_library = host.resolve<Method>("?ClearLibrary@C3D_PARTICLEFFECT_LIBRARY@@QEAAXXZ");
        destruct_library = host.resolve<Method>("??1C3D_PARTICLEFFECT_LIBRARY@@QEAA@XZ");
        stop_particles = host.resolve<Method>("?StopAllActualParticles@C3D_PARTICLEFFECT_LIBRARY@@QEAAXXZ");
        spawn = host.resolve<Spawn>("?SpawnParticles@C3D_PARTICLEFFECT@@QEAAXVC3DVECTOR3@@0_NMM1M@Z");
        spawn_distance = host.resolve<SpawnDistance>(
            "?SpawnParticlesDistance@C3D_PARTICLEFFECT@@QEAAXPEAMMMVC3DVECTOR3@@1HMMM1@Z");
        refresh = host.resolve<Refresh>("?Refresh@C3D_PARTICLEFFECT_LIBRARY@@QEAAXPEAVC3D_TIMER@@PEAVC3D_CAMERA@@@Z");
        render = host.resolve<Render>("?Render@C3D_PARTICLEFFECT_LIBRARY@@QEAAXW4_C3D_PARTICLESYSTEM_TYPE@@HHHPEAVC3DMATRIX@@11@Z");
        set_shader = host.resolve<decltype(set_shader)>("?RenderingSetShaderPair@C3D_MIDDLEPOINT@@QEAAXPEAVC3DAPI_SHADERS@@PEBD@Z");
        fog_only = host.resolve<Method>("?RenderingSetLightingConstantsFogOnly@C3D_MIDDLEPOINT@@QEAAXXZ");

        const auto init_billboard = host.resolve<void(*)(void*, void*)>("?Initialize@C3D_BILLBOARD@@QEAAXPEAVC3D_MIDDLEPOINT@@@Z");
        const auto init_library = host.resolve<int(*)(void*, void*, void*, char*, char*, void*, void*, void*, float, float, bool, bool)>(
            "?InitializeLibrary@C3D_PARTICLEFFECT_LIBRARY@@QEAAHPEAVC3D_MIDDLEPOINT@@PEAVC3D_BILLBOARD@@PEAD2PEAVC3D_PARTICLE_SORT@@33MM_N4@Z");
        // The game calls this at startup. Smoke's interpolation mode reads
        // the resulting lookup table for growth and fade.
        host.resolve<void(*)()>("?C3DSqrt_Initialize@@YAXXZ")();
        shader = host.create_shader("default_particles.ini");
        host.resolve<Constructor>("??0C3D_BILLBOARD@@QEAA@XZ")(billboard.data());
        billboard_constructed = true;
        init_billboard(billboard.data(), host.middlepoint());
        host.resolve<Constructor>("??0C3D_PARTICLEFFECT_LIBRARY@@QEAA@XZ")(library.data());
        library_constructed = true;
        // A null sorter selects C3D's own unsorted billboard batches. Emission
        // and refresh both run on the viewer render thread.
        const int result = init_library(library.data(), host.middlepoint(), billboard.data(),
                                        files.systems.data(), files.effects.data(),
                                        nullptr, nullptr, nullptr, 750.f, 15000.f, false, false);
        if (result != 0)
            throw std::runtime_error("C3D could not load native particle definitions, code " + std::to_string(result));

        // Use a private native timer for substeps so the other scene layers
        // continue to see the shared frame interval.
        host.resolve<Constructor>("??0C3D_TIMER@@QEAA@XZ")(timer.data());
        set_native_interval(host, timer.data(), 1.0 / rate);
    }

    void reset(std::int64_t start_tick = 0) noexcept {
        stop_particles(library.data());
        timeline_tick = start_tick;
        simulated_ticks = 0;
        const double start_time = double(start_tick) / rate;
        for (auto& emitter : emitters) {
            emitter.previous_body.reset();
            emitter.carry = 0;
            emitter.next_spawn = std::ceil((start_time - time_tolerance) / emitter.period) * emitter.period;
        }
    }

    void trail(Emitter& emitter, const PreviewEmitter::Sample& sample) {
        const auto previous = std::exchange(emitter.previous_body, sample.body);
        if (!previous || !sample.active) return;
        const SceneVector step{sample.body.x - previous->x, sample.body.y - previous->y, sample.body.z - previous->z};
        const float distance = std::hypot(step.x, step.y, step.z);
        if (!(distance <= 100.f)) { emitter.carry = 0; return; }
        if (distance <= .0001f) return;
        // SpawnParticlesDistance distributes births along the entire unspent
        // segment. The length argument excludes the carry already in the accumulator.
        const float back = (distance + emitter.carry) / distance;
        alignas(16) SceneVector end = sample.outlet;
        alignas(16) SceneVector start{end.x-step.x*back, end.y-step.y*back, end.z-step.z*back};
        alignas(16) SceneVector up{0, 1, 0};
        const auto& source = emitter.source;
        spawn_distance(emitter.effect, &emitter.carry, distance, source.per_m, &end, &start,
                       64, source.size, source.alpha, 1.f, &up);
        emitter.carry = std::clamp(emitter.carry, 0.f, source.per_m);
    }

    void tick(void* camera) {
        const double start_time = double(timeline_tick) / rate;
        const double end_time = double(timeline_tick + 1) / rate;
        for (auto& emitter : emitters) {
            const auto& source = emitter.source;
            // Core evaluates the body after movement. At 116 m/s even one
            // 60 Hz tick of lag detaches the exhaust by nearly two metres.
            if (source.per_m > 0 && !emitter.previous_body)
                emitter.previous_body = source.position_at(source.position, start_time).body;
            auto sample = source.position_at ? source.position_at(source.position, source.core_moving ? end_time : start_time)
                : PreviewEmitter::Sample{source.position, source.position, true};
            sample.active &= valid_position(sample.outlet);
            if (source.per_m > 0) {
                trail(emitter, sample);
                continue;
            }
            // MSVC x64 passes the native by-value 12-byte vectors as pointers
            // to aligned caller-owned copies.
            const auto emit = [&](bool check_frequency) {
                alignas(16) SceneVector origin = sample.outlet, up{0, 1, 0};
                spawn(emitter.effect, &origin, &up, check_frequency, source.size, source.alpha, false, 1.f);
            };
            if (source.core_moving) {
                if (sample.active) emit(true);
                continue;
            }
            while (emitter.next_spawn < end_time - time_tolerance &&
                   (source.duration == 0 || static_cast<float>(emitter.next_spawn) < source.duration)) {
                if (sample.active) emit(false);
                emitter.next_spawn += emitter.period;
            }
        }
        refresh(library.data(), timer.data(), camera);
        ++timeline_tick;
        ++simulated_ticks;
    }
};

NativePreviewParticles::NativePreviewParticles(EngineHost& host) : host_(host) {}
NativePreviewParticles::~NativePreviewParticles() = default;

void NativePreviewParticles::load_folders(const std::vector<VehicleParticleFolder>& folders,
                                         std::vector<std::string>& warnings) {
    auto files = compose_preview_particles(host_.private_directory(), folders, warnings);
    if (!files.custom) return;
    auto candidate = std::make_unique<Impl>();
    candidate->initialize(host_, std::move(files));
    impl_ = std::move(candidate);
}

void NativePreviewParticles::set_emitters(std::vector<PreviewEmitter>& emitters, bool append,
                                         std::vector<std::string>* warnings) {
    if (emitters.size() > max_emitters)
        throw std::invalid_argument("Particle preview supports up to 16 emitters");
    if (emitters.empty()) {
        if (!append) clear();
        return;
    }
    for (const auto& emitter : emitters) {
        if (emitter.effect.empty() || emitter.effect.size() > 128 || emitter.effect.find('\0') != std::string::npos)
            throw std::invalid_argument("Invalid native particle effect name");
        if (!valid_position(emitter.position))
            throw std::invalid_argument("Invalid native particle effect position");
        if (!std::isfinite(emitter.duration) || emitter.duration < 0)
            throw std::invalid_argument("Particle emitter duration must be finite and nonnegative");
    }
    const auto get_effect = host_.resolve<void*(*)(void*, char*)>("?GetEffect@C3D_PARTICLEFFECT_LIBRARY@@QEAAPEAVC3D_PARTICLEFFECT@@PEAD@Z");
    const auto frequency = host_.resolve<float(*)(void*)>("?GetSpawnFrequency@C3D_PARTICLEFFECT@@QEAAMXZ");

    std::unique_ptr<Impl> candidate;
    if (!impl_) {
        candidate = std::make_unique<Impl>();
        candidate->initialize(host_);
    }
    auto& native = impl_ ? *impl_ : *candidate;
    std::vector<Impl::Emitter> replacement;
    replacement.reserve(emitters.size());
    std::erase_if(emitters, [&](const PreviewEmitter& emitter) {
        void* entry = nullptr;
        if (native.custom) for (const auto& prefix : emitter.prefixes) {
            auto name = prefix + emitter.effect;
            if (name.size() <= 66 && (entry = get_effect(native.library.data(), name.data()))) break;
        }
        auto name = emitter.effect;
        if (!entry) entry = get_effect(native.library.data(), name.data());
        const auto refuse = [&](std::string reason) {
            if (!warnings) throw std::invalid_argument(reason);
            warnings->push_back(std::move(reason));
            return true;
        };
        if (!entry) return refuse("Unknown native particle effect: " + name);
        const float period_ms = frequency(entry);
        if (!std::isfinite(period_ms) || period_ms < (emitter.core_moving ? 0.f : 1.f))
            return refuse("Invalid C3D particle spawn interval: " + name);
        replacement.push_back({entry, emitter, emitter.core_moving ? 1.0 / regular_rate : double(period_ms) * .001});
        return false;
    });
    if (append) {
        native.emitters.insert(native.emitters.end(), std::make_move_iterator(replacement.begin()),
                              std::make_move_iterator(replacement.end()));
    } else {
        native.emitters = std::move(replacement);
        native.reset();
    }
    if (candidate) impl_ = std::move(candidate);
}

void NativePreviewParticles::clear() noexcept {
    if (!impl_) return;
    if (impl_->custom) { impl_.reset(); return; }
    impl_->emitters.clear();
    impl_->reset();
}

void NativePreviewParticles::update(const PreviewTime& time, void* native_camera) {
    if (!impl_ || impl_->emitters.empty() || !time.controlled || !native_camera) return;
    auto& native = *impl_;
    const bool trails = std::ranges::any_of(native.emitters, [](const auto& e){ return e.source.per_m > 0; });
    // End the last substep at the exact displayed frame, including 24/25 fps
    // films. Ordinary particle previews retain the existing 60 Hz clock.
    const int rate = trails ? ((trail_rate + time.fps - 1) / time.fps) * time.fps : regular_rate;
    const std::int64_t target = time.frame * rate / time.fps;
    const std::int64_t replay_limit = 10 * rate;
    const bool retime = rate != native.rate;
    if (retime) {
        native.rate = rate;
        set_native_interval(host_, native.timer.data(), 1.0 / rate);
    }
    if (retime || time.restart || target < native.timeline_tick || target - native.timeline_tick > replay_limit)
        native.reset(std::max<std::int64_t>(0, target - replay_limit));
    while (native.timeline_tick < target)
        native.tick(native_camera);
}

std::int64_t NativePreviewParticles::simulated_ticks() const noexcept {
    return impl_ ? impl_->simulated_ticks : 0;
}

void NativePreviewParticles::draw(bool heat, void* camera, const ParticleDepth& depth) const {
    if (simulated_ticks() == 0) return;
    if (heat && (!camera || !depth.texture || !depth.width || !depth.height)) return;
    auto& native = *impl_;
    auto* middlepoint = host_.middlepoint();
    native.set_shader(middlepoint, native.shader, heat ? "LookHeat" : "Look");
    native.fog_only(middlepoint);
    if (heat) bind_particle_depth(host_, native.shader, camera, depth);
    // The three tags are alternatives. 100 is the game's unused sentinel.
    // Wildcards would paint the heat atlas as an opaque coloured billboard.
    native.render(native.library.data(), 0, heat ? 2 : 0, 100, 100, nullptr, nullptr, nullptr);
    if (!heat) native.render(native.library.data(), 0, 1, 100, 100, nullptr, nullptr, nullptr);
}
}
