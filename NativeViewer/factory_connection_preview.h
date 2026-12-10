#pragma once

#include "road_preview.h"
#include "terrain_scene.h"
#include <algorithm>
#include <array>
#include <cmath>
#include <stdexcept>
#include <string_view>

namespace native_viewer {

inline constexpr std::array<std::string_view,10> factory_connection_material_roles{
    "foundation", "gravel", "surface", "edge", "arrows", "arrows_forward", "arrows_reverse",
    "edge_blueprint", "surface_blueprint", "arrows_blueprint"
};

struct FactoryConnectionPreview {
    float width{}, vertical_offset{};
    float length{32.f}, sample_distance{4.f};
    std::string selected_role;
    std::map<std::string,std::filesystem::path,std::less<>> materials;
};

inline std::vector<RoadPreviewLayer> factory_connection_layers(const FactoryConnectionPreview& input) {
    if (!std::isfinite(input.width) || input.width<=0.f || input.width>1000.f ||
        !std::isfinite(input.length) || input.length<=0.f || input.length>1000.f ||
        !std::isfinite(input.vertical_offset) || std::abs(input.vertical_offset)>100.f ||
        !std::isfinite(input.sample_distance) || input.sample_distance<=0.f)
        throw std::invalid_argument("Invalid factory connection dimensions.");
    const auto intervals=std::ceil(input.length/input.sample_distance);
    if (intervals>4096) throw std::invalid_argument("Factory connection preview has too many samples.");
    const auto count=std::max(1u,static_cast<unsigned>(intervals));
    const auto& selection=input.selected_role;
    if (!selection.empty() && selection!="overview" &&
        std::find(factory_connection_material_roles.begin(),factory_connection_material_roles.end(),selection)==factory_connection_material_roles.end())
        throw std::invalid_argument("Unknown factory connection material role.");

    // Fixed flat sample of the component's two joined terrain-following strips
    // (industrial/ribbon_geometry.cpp). Start phase is fixed for editor comparisons.
    // 1.2.0.9 manager 5 uses +0x2c = 0x3d4ccccd (0.05 per metre).
    constexpr float texture_v_per_metre=.05f;
    RoadPreviewLayer ribbon;
    ribbon.native_uv=true;
    ribbon.shader_profile=SurfaceShaderProfile::Road; // BumpBias, same as the native ribbon pass
    ribbon.vertices.reserve((count+1)*3);
    const float y=preview_ground_elevation+input.vertical_offset;
    for (unsigned i=0;i<=count;++i) {
        const float distance=input.length*i/count;
        for (const float u:{0.f,.5f,1.f})
            ribbon.vertices.push_back({(u-.5f)*input.width,y,distance-input.length*.5f,
                u,distance*texture_v_per_metre,0.f,1.f});
        if (i==0) continue;
        const auto first=(i-1)*3;
        for (const auto left:{first,first+1})
            ribbon.indices.insert(ribbon.indices.end(),{left,left+3,left+1,left+1,left+3,left+4});
    }

    std::vector<RoadPreviewLayer> layers;
    const auto append=[&](std::string_view role) {
        const auto found=input.materials.find(role);
        if (found==input.materials.end()) return;
        auto& layer=layers.emplace_back(ribbon);
        layer.id="factory_connection_"+std::string(role);
        layer.material_path=found->second;
    };
    // The native arrow pass requires at least four triangles on each half.
    const bool arrows_admitted=count>=2;
    if (selection=="foundation" || selection=="gravel") {
        // Inspect the chosen full-length construction layer.
        append(selection);
    } else if (selection.ends_with("_blueprint")) {
        append("edge_blueprint");
        append("surface_blueprint");
        if (arrows_admitted) append("arrows_blueprint");
    } else {
        append("gravel");
        append("edge");
        append("surface");
        if (arrows_admitted)
            append(selection=="arrows_forward" || selection=="arrows_reverse" ? std::string_view(selection) : "arrows");
    }
    return layers;
}

}
