#pragma once
#include "terrain_scene.h"
#include <algorithm>
#include <cmath>
#include <iterator>

namespace native_viewer {
struct SceneCameraKey {
    enum class Ease { Linear, Smooth, Hold };
    float time{};
    SceneVector eye{}, aim{};
    float fov{45};
    Ease ease{Ease::Linear};
};
struct SceneCamera {
    std::string id,target;
    bool follow{};
    std::vector<SceneCameraKey> keys;

    // Sample by absolute time, including after a cut, seek or backwards step.
    // For tracking shots X is the actor's right and Z is along its heading.
    CameraState sample(double seconds,SceneVector actor={},float heading=0) const {
        const auto next=std::upper_bound(keys.begin(),keys.end(),seconds,
            [](double t,const SceneCameraKey& key){return t<key.time;});
        const auto& a=next==keys.begin()?keys.front():*std::prev(next);
        const auto& b=next==keys.end()?a:*next;
        float u=b.time>a.time?float((seconds-a.time)/(b.time-a.time)):0.f;
        if(a.ease==SceneCameraKey::Ease::Smooth)u=u*u*(3.f-2.f*u);
        else if(a.ease==SceneCameraKey::Ease::Hold)u=0;
        const auto blend=[u](SceneVector p,SceneVector q) {
            return SceneVector{std::lerp(p.x,q.x,u),std::lerp(p.y,q.y,u),std::lerp(p.z,q.z,u)};
        };
        const auto local=[&](SceneVector p) {
            const auto c=std::cos(heading),s=std::sin(heading);
            return SceneVector{actor.x+c*p.x+s*p.z,actor.y+p.y,actor.z-s*p.x+c*p.z};
        };
        auto eye=blend(a.eye,b.eye),aim=blend(a.aim,b.aim);
        if(follow)eye=local(eye);
        if(!target.empty())aim=local(aim);
        const float dx=aim.x-eye.x,dy=aim.y-eye.y,dz=aim.z-eye.z;
        return {eye.x,eye.y,eye.z,std::atan2(dx,dz),std::atan2(dy,std::hypot(dx,dz)),std::lerp(a.fov,b.fov,u)};
    }
};
}
