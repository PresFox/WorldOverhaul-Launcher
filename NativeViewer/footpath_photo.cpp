#include "footpath_photo.h"
#include <algorithm>
#include <cmath>
#include <limits>
#include <tuple>

namespace native_viewer {
namespace {
using Target=RoadPreviewEditTarget;

// For a given camera distance D, the optical axis may be translated anywhere
// from lower - slope*D to upper + slope*D and still fit every submitted point.
struct AxisFit {
    float lower=-std::numeric_limits<float>::infinity();
    float upper=std::numeric_limits<float>::infinity();

    void include(float value,float depth_times_slope) {
        lower=std::max(lower,value-depth_times_slope);
        upper=std::min(upper,value+depth_times_slope);
    }
    float translation()const{return (lower+upper)*.5f;}
};
}

FootpathPhoto compose_footpath_photo(const ModelBounds& surface,std::span<const Target> targets,
                                   unsigned viewport_height,unsigned crop_size) {
    const float path_center=(surface.maximum.z+surface.minimum.z)*.5f;
    const float path_x=(surface.maximum.x+surface.minimum.x)*.5f;
    const float ground=surface.maximum.y;
    const float half_length=std::min(15.f,surface.maximum.z-surface.minimum.z)*.5f;
    const float first=surface.minimum.z+half_length,last=surface.maximum.z-half_length;
    constexpr float pitch=-.99f,yaw=-.77f;
    // Frame one local feature. Authored tree surrounds remain part of the
    // ground scene, while the editor indicates trees separately on the icon.
    const Target* subject=nullptr;
    std::tuple<int,float,float> best{0,0.f,0.f};
    for(const auto& item:targets) {
        int priority{};
        if(item.kind=="furniture")priority=3;
        else if(item.kind=="light")priority=2;
        else if(item.kind=="barrier")priority=1;
        else continue;
        const auto score=std::tuple{priority,std::min(item.radius,1.5f),-std::abs(item.z-path_center)};
        if(score>best){best=score;subject=&item;}
    }
    float station=std::clamp(subject?subject->z:path_center,first,last);
    const float sy=std::sin(yaw),cy=std::cos(yaw),sp=std::sin(pitch),cp=std::cos(pitch);
    // The projection uses the full window height; the photo reads its central square.
    // Leave five percent of that square between the fitted bounds and each edge.
    const float slope=.90f*std::tan(viewer_vertical_fov_radians*.5f)*static_cast<float>(crop_size)/static_cast<float>(viewport_height);
    if(subject) {
        // The midway point of a diagonal section does not project halfway
        // between its ends. Choose the stations so the feature lands near
        // the horizontal centre, including a bench at a wide path's edge.
        const float perspective=slope*cp*cy*half_length/std::abs(sy);
        const float lateral=cy*(subject->x-path_x)/sy;
        const float shift=std::clamp(perspective-lateral,-half_length*.85f,half_length*.85f);
        station=std::clamp(subject->z+shift,first,last);
    }
    const SceneVector start{path_x,ground,station-half_length},end{path_x,ground,station+half_length};
    AxisFit horizontal,vertical;
    float closest=0;
    const auto fit=[&](float x,float y,float z) {
        x-=path_x;y-=ground;z-=station;
        const float along=sy*x+cy*z;
        const float depth=cp*along+sp*y;
        horizontal.include(cy*x-sy*z,depth*slope);
        vertical.include(cp*y-sp*along,depth*slope);
        closest=std::min(closest,depth);
    };
    fit(start.x,start.y,start.z);
    fit(end.x,end.y,end.z);
    if(subject) {
        // Keep the path and local detail large in the printed tile.
        const float radius=std::min(subject->radius,1.5f);
        const float height=std::min(subject->height,4.f);
        for(float dx:{-radius,radius})for(float dz:{-radius,radius}) {
            fit(subject->x+dx,subject->y+height,subject->z+dz);
            fit(subject->x+dx,subject->y,subject->z+dz);
        }
    }
    const float distance=std::max(2.f-closest,
        std::max(horizontal.lower-horizontal.upper,vertical.lower-vertical.upper)/(2.f*slope));
    const float across=horizontal.translation(),up=vertical.translation();
    CameraState camera{path_x+cy*across-sy*sp*up-sy*cp*distance,
        ground+cp*up-sp*distance,station-sy*across-cy*sp*up-cy*cp*distance,yaw,pitch};
    return {camera,start,end};
}
}
