#pragma once
#include "engine_host.h"
#include "terrain_scene.h"
#include <array>

namespace native_viewer {

// LookHeat samples the resolved scene depth on stage 1. C3D supplies the
// particle atlas on stage 0 when it draws each system (1.2.0.9, 140010440).
inline void bind_particle_depth(EngineHost& host, void* shader, void* camera, const ParticleDepth& depth) {
    using BindTexture = void(*)(void*, unsigned, void*);
    const auto bind = reinterpret_cast<BindTexture>((*static_cast<void***>(depth.texture))[0x70 / sizeof(void*)]);
    bind(depth.texture, 1, shader);
    // The two by-value C3DMATRIX arguments are aligned caller copies on x64.
    alignas(16) std::array<float, 16> projection{}, view{};
    using GetMatrix = void*(*)(void*, void*);
    host.resolve<GetMatrix>("?ProjGetMatrix@C3D_CAMERA@@QEAA?AVC3DMATRIX@@XZ")(camera, projection.data());
    host.resolve<GetMatrix>("?ViewGetMatrix@C3D_CAMERA@@QEAA?AVC3DMATRIX@@XZ")(camera, view.data());
    host.resolve<void(*)(void*, const char*, const float*, const float*, unsigned, unsigned)>(
        "?ShaderSetTextureProjectionMatrix@C3D_MIDDLEPOINT@@QEAAXPEBDVC3DMATRIX@@1II@Z")(
        host.middlepoint(), "DepthProjMatrix", projection.data(), view.data(), depth.width, depth.height);
}
}
