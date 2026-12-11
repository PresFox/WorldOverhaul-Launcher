#pragma once
#include "builder/network/managed_segment_tail.h"
#include <cmath>
#include <span>
#include <algorithm>

namespace wo_infrastructure::rendering::managed_roads {
using BridgePoint=builder::segment_ownership::ManagedFloat3;
inline bool BridgeStationAt(std::span<const BridgePoint> axis,const BridgePoint& point,float& station) noexcept {
    double closest=std::numeric_limits<double>::infinity(),distance{},selected{};
    for (std::size_t i=1;i<axis.size();++i) {
        const auto& a=axis[i-1]; const auto& b=axis[i];
        const double x=double(b.x)-a.x,z=double(b.z)-a.z;
        const double length2=x*x+z*z;
        if (!std::isfinite(length2) || length2<1.e-12) continue;
        const double length=std::sqrt(length2);
        const double t=((point.x-a.x)*x+(point.z-a.z)*z)/length2;
        const double bounded=std::clamp(t,0.0,1.0);
        const double dx=point.x-a.x-bounded*x,dz=point.z-a.z-bounded*z;
        const double dy=point.y-a.y-bounded*(b.y-a.y);
        const double error=dx*dx+dy*dy+dz*dz;
        if (error<closest) {
            closest=error;
            // End meshes can overhang the native axis. Preserve their extent.
            const double projected=(i==1 && t<0) || (i+1==axis.size() && t>1) ? t:bounded;
            selected=distance+projected*length;
        }
        distance+=length;
    }
    if (!std::isfinite(closest) || !std::isfinite(selected)) return false;
    station=static_cast<float>(selected);return std::isfinite(station);
}
inline bool BridgeForwardAt(std::span<const BridgePoint> axis,const BridgePoint& point,BridgePoint& forward) noexcept {
    double closest=std::numeric_limits<double>::infinity();
    for (std::size_t i=1;i<axis.size();++i) {
        const auto& a=axis[i-1]; const auto& b=axis[i];
        const double x=double(b.x)-a.x,y=double(b.y)-a.y,z=double(b.z)-a.z;
        const double length=x*x+y*y+z*z;
        if (!std::isfinite(length) || x*x+z*z<1.e-12) continue;
        const double t=std::clamp(((point.x-a.x)*x+(point.y-a.y)*y+(point.z-a.z)*z)/length,0.0,1.0);
        const double dx=point.x-a.x-t*x,dy=point.y-a.y-t*y,dz=point.z-a.z-t*z;
        const double distance=dx*dx+dy*dy+dz*dz;
        if (distance<closest) { closest=distance; forward={float(x),float(y),float(z)}; }
    }
    return std::isfinite(closest);
}
inline bool BridgeSidePosition(const BridgePoint& origin,const BridgePoint& unitX,
    const BridgePoint& position,const BridgePoint& forward,float offset,BridgePoint& result) noexcept {
    double x=double(unitX.x)-origin.x,y=double(unitX.y)-origin.y,z=double(unitX.z)-origin.z;
    const double length=std::sqrt(x*x+y*y+z*z);
    // Native first/end pieces can face backwards. Keep left/right offsets in
    // bridge A-to-B coordinates while preserving each mesh's native rotation.
    const double handedness=x*forward.z-z*forward.x;
    if (!std::isfinite(length) || length<1.e-6 || !std::isfinite(handedness) || std::abs(handedness)<1.e-9 || !std::isfinite(offset)) return false;
    const double scale=offset*(handedness<0 ? -1.0 : 1.0)/length;
    result={float(position.x+x*scale),float(position.y+y*scale),float(position.z+z*scale)};
    return std::isfinite(result.x) && std::isfinite(result.y) && std::isfinite(result.z);
}
}
