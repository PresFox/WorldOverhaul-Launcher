#pragma once
#include "billboard_layer.h"
#include "road_preview.h"

namespace native_viewer {
inline BillboardState road_lamp_billboard(const RoadPreviewLight& lamp, const std::string& id, bool ground) {
    BillboardState b;
    b.id = id + (ground ? "-ground" : "-glow");
    b.style = ground ? BillboardStyle::GroundLight : BillboardStyle::LampGlow;
    b.position = {lamp.x, ground ? preview_ground_elevation + lamp.ground_height : lamp.y, lamp.z};
    if(lamp.glow_size==0)b.lamp_source=LampSource::Road;
    b.width = b.height = ground || b.managed_lamp() ? 2 * lamp.radius : lamp.glow_size;
    b.color = {lamp.red / 255.f, lamp.green / 255.f, lamp.blue / 255.f, 1};
    b.strength = b.managed_lamp() && !ground ? 1.f : lamp.strength;
    b.pickable = false;
    b.static_vehicle = lamp.static_vehicle;
    return b;
}
}
