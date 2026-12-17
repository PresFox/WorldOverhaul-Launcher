#pragma once
#include "terrain_scene.h"
#include <cmath>

namespace native_viewer {

// 14054D270 queues the sleeper strip separately, only for the camera.
// The 100–110 m noise fade is still evaluated by the native receiver shader.
inline constexpr float sleeper_queue_depth = 135.f;
inline bool model_pass_enabled(ModelShaderProfile profile, bool reflection, int cascade) {
    if (profile == ModelShaderProfile::Sleeper) return !reflection && cascade < 0;
    if (profile == ModelShaderProfile::Roadside && reflection) return false;
    // 14000B2A0 draws the infrastructure caster list only in the first three bands.
    return cascade != 3 || (profile != ModelShaderProfile::Infrastructure &&
                           profile != ModelShaderProfile::Roadside && profile != ModelShaderProfile::Vehicle);
}

inline ModelBounds placed_bounds(const ModelBounds& box, const std::array<float,16>& m) {
    const auto& a=box.minimum;
    const auto& b=box.maximum;
    const SceneVector c{(a.x+b.x)*.5f,(a.y+b.y)*.5f,(a.z+b.z)*.5f};
    const SceneVector h{(b.x-a.x)*.5f,(b.y-a.y)*.5f,(b.z-a.z)*.5f};
    const auto centre=[&](int i){return m[12+i]+c.x*m[i]+c.y*m[4+i]+c.z*m[8+i];};
    const auto radius=[&](int i){
        return .05f+h.x*std::abs(m[i])+h.y*std::abs(m[4+i])+h.z*std::abs(m[8+i]);
    };
    return {{centre(0)-radius(0),centre(1)-radius(1),centre(2)-radius(2)},
            {centre(0)+radius(0),centre(1)+radius(1),centre(2)+radius(2)}};
}

// Test the four side planes of the actual light projection. Preserve depth
// and overlap so objects outside the main camera can still shadow the scene.
inline bool shadow_intersects(const ModelBounds& bounds, const float* m) {
    const auto& a=bounds.minimum;
    const auto& b=bounds.maximum;
    for (int axis=0;axis<2;++axis) {
        for (float sign : {-1.f,1.f}) {
            const auto plane=[&](int i){return m[i+3]+sign*m[i+axis];};
            const float x=plane(0),y=plane(4),z=plane(8);
            if (plane(12)+x*(x<0?a.x:b.x)+y*(y<0?a.y:b.y)+z*(z<0?a.z:b.z)<-1.e-4f)
                return false;
        }
    }
    return true;
}
}
