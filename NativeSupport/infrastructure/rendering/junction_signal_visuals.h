#pragma once
#include "rendering/road_markings.h"
#include "rendering/c3d_node_runtime.h"

namespace wo_infrastructure::rendering::junction_signals {
using namespace builder::segment_ownership;
struct Assets {
    void* pole{};
    void* head{};
    std::vector<c3d_nodes::MeshPart> poleParts;
    ManagedFloat3 headMinimum,headMaximum;
    // Red, amber, green: offsets from the centre of the head's bounds, in the
    // head's own axes (x across, y up, z towards approaching vehicles).
    std::array<ManagedFloat3,3> lights{};
    void* red{};
    void* amber{};
    void* green{};
    float glow{}; // glow sprite size in metres; 0 draws no glow
};
struct Instance {
    WorldSegmentId segment{};
    ManagedJunctionId junction{};
    std::uint64_t controlsRevision{};
    void* mesh{};
    int part{-1};
    ManagedFloat3 position,forward,scale{1,1,1};
    std::uint32_t group{}; // nonzero only for a signal head
    std::array<ManagedFloat3,3> lenses; // red, amber, green, world coordinates
    std::array<void*,3> textures{};
    float glow{};
};
// Geometry preparation only; instances borrow the render snapshot's registry.
bool Build(std::span<const ManagedSegmentSnapshot>,const ManagedJunctionNetwork&,
    std::span<const road_markings::Decal>,const Assets&,std::vector<Instance>&) noexcept;
}
