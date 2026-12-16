#include "native_preview_particles.h"
#include "engine_host.h"
#include "native_timer.h"

#include <algorithm>
#include <array>
#include <cmath>
#include <cstddef>
#include <iterator>
#include <utility>

namespace native_viewer {
namespace {
constexpr int ticks_per_second = 60;
constexpr std::int64_t replay_limit = 10 * ticks_per_second;
constexpr double tick_seconds = 1.0 / ticks_per_second;
constexpr double time_tolerance = 1e-9;
constexpr std::size_t max_emitters = 16;
using Method = void(*)(void*);
using Constructor = void*(*)(void*);
using Spawn = void(*)(void*, const SceneVector*, const SceneVector*, bool, float, float, bool, float);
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
        SceneVector position;
        float duration;
        double period;
        PreviewEmitter::PositionAt position_at;
        double next_spawn{};
    };

    // Object sizes are from the x64 1.2.0.9 call sites and layouts.
    alignas(16) std::array<std::byte, 0x10710> billboard{};
    alignas(16) std::array<std::byte, 0x240> library{};
    alignas(16) std::array<std::byte, 0x30> timer{};
    Method destroy_billboard{}, destruct_billboard{}, clear_library{}, destruct_library{}, stop_particles{};
    Spawn spawn{};
    Refresh refresh{};
    Render render{};
    void (*set_shader)(void*, void*, const char*){};
    Method fog_only{};
    void* shader{};
    bool billboard_constructed{}, library_constructed{};
    std::vector<Emitter> emitters;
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

    void initialize(EngineHost& host) {
        destroy_billboard = host.resolve<Method>("?Destroy@C3D_BILLBOARD@@QEAAXXZ");
        destruct_billboard = host.resolve<Method>("??1C3D_BILLBOARD@@QEAA@XZ");
        clear_library = host.resolve<Method>("?ClearLibrary@C3D_PARTICLEFFECT_LIBRARY@@QEAAXXZ");
        destruct_library = host.resolve<Method>("??1C3D_PARTICLEFFECT_LIBRARY@@QEAA@XZ");
        stop_particles = host.resolve<Method>("?StopAllActualParticles@C3D_PARTICLEFFECT_LIBRARY@@QEAAXXZ");
        spawn = host.resolve<Spawn>("?SpawnParticles@C3D_PARTICLEFFECT@@QEAAXVC3DVECTOR3@@0_NMM1M@Z");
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
        char systems[] = "particleeffect/particlesystems.ini";
        char effects[] = "particleeffect/particleeffects.ini";
        // A null sorter selects C3D's own unsorted billboard batches. Emission
        // and refresh both run on the viewer render thread.
        const int result = init_library(library.data(), host.middlepoint(), billboard.data(), systems, effects,
                                        nullptr, nullptr, nullptr, 750.f, 15000.f, false, false);
        if (result != 0)
            throw std::runtime_error("C3D could not load native particle definitions, code " + std::to_string(result));

        // Use a private native timer for substeps so the other scene layers
        // continue to see the shared frame interval.
        host.resolve<Constructor>("??0C3D_TIMER@@QEAA@XZ")(timer.data());
        set_native_interval(host, timer.data(), tick_seconds);
    }

    void reset(std::int64_t start_tick = 0) noexcept {
        stop_particles(library.data());
        timeline_tick = start_tick;
        simulated_ticks = 0;
        const double start_time = start_tick * tick_seconds;
        for (auto& emitter : emitters)
            emitter.next_spawn = std::ceil((start_time - time_tolerance) / emitter.period) * emitter.period;
    }

    void tick(void* camera) {
        const double start_time = timeline_tick * tick_seconds;
        const double end_time = (timeline_tick + 1) * tick_seconds;
        for (auto& emitter : emitters) {
            const auto position = emitter.position_at
                ? emitter.position_at(emitter.position, start_time)
                : std::optional{emitter.position};
            const bool emitting = position && valid_position(*position);
            // MSVC x64 passes the native by-value 12-byte vectors as pointers
            // to aligned caller-owned copies.
            alignas(16) const SceneVector origin = position.value_or(SceneVector{});
            alignas(16) const SceneVector up{0, 1, 0};
            while (emitter.next_spawn < end_time - time_tolerance &&
                   (emitter.duration == 0 || static_cast<float>(emitter.next_spawn) < emitter.duration)) {
                if (emitting) spawn(emitter.effect, &origin, &up, false, 1.f, 1.f, false, 1.f);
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

void NativePreviewParticles::set_emitters(const std::vector<PreviewEmitter>& emitters, bool append) {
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
    for (const auto& emitter : emitters) {
        auto name = emitter.effect;
        auto* entry = get_effect(native.library.data(), name.data());
        if (!entry)
            throw std::invalid_argument("Unknown native particle effect: " + name);
        const float period_ms = frequency(entry);
        if (!std::isfinite(period_ms) || period_ms < 1.f)
            throw std::runtime_error("Invalid C3D particle spawn interval: " + name);
        replacement.push_back({entry, emitter.position, emitter.duration, double(period_ms) * .001, emitter.position_at});
    }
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
    impl_->emitters.clear();
    impl_->reset();
}

void NativePreviewParticles::update(const PreviewTime& time, void* native_camera) {
    if (!impl_ || impl_->emitters.empty() || !time.controlled || !native_camera) return;
    auto& native = *impl_;
    const std::int64_t target = time.frame * ticks_per_second / time.fps;
    if (time.restart || target < native.timeline_tick || target - native.timeline_tick > replay_limit)
        native.reset(std::max<std::int64_t>(0, target - replay_limit));
    while (native.timeline_tick < target)
        native.tick(native_camera);
}

std::int64_t NativePreviewParticles::simulated_ticks() const noexcept {
    return impl_ ? impl_->simulated_ticks : 0;
}

void NativePreviewParticles::draw() const {
    if (simulated_ticks() == 0) return;
    auto& native = *impl_;
    auto* middlepoint = host_.middlepoint();
    native.set_shader(middlepoint, native.shader, "Look");
    native.fog_only(middlepoint);
    native.render(native.library.data(), 0, -1, -1, -1, nullptr, nullptr, nullptr);
}
}
