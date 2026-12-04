#pragma once

#include "builder/core/registry.h"
#include "builder/junctions/managed_junction_geometry.h"
#include "rendering/c3d_geometry_runtime.h"
#include "router/network/managed_network_selection.h"

#include <functional>
#include <limits>
#include <memory>
#include <set>
#include <string>
#include <vector>

namespace wo_infrastructure::registry { class InfrastructureRegistry; }

namespace wo_infrastructure::traffic::managed_network::preview_geometry {

using namespace builder::segment_ownership;

// CPU vertex streams and their existing managed metadata. No native allocation
// or upload occurs here. A road upload indexes roadCuts[roadIndex].layers;
// JunctionLayer indexes meshes->renderLayers. Uncut road layers useOriginal.
struct PreparedRenderUpload {
    static constexpr std::size_t JunctionLayer=std::numeric_limits<std::size_t>::max();
    std::vector<rendering::c3d_geometry::NativeInfrastructureVertex> vertices;
    std::size_t roadIndex{JunctionLayer};
    std::size_t layerIndex{};
};
struct PreparedRenderContent {
    std::shared_ptr<ManagedJunctionRenderContent> content;
    std::shared_ptr<ManagedJunctionRenderMeshes> meshes;
    std::vector<PreparedRenderUpload> uploads;
};

struct RenderDiagnostics final {
    bool quarantine{true};
    bool transient{};
    std::size_t undrawn{},skippedFills{},skippedApproaches{};
};

// Optional runtime observers retain its quarantine and diagnostic ownership.
// Standalone previews leave these empty: failed geometry still suppresses the
// corresponding road cuts, but no live quarantine or native managers are
// consulted. Observers must not change the input geometry or content.
struct PreparationHooks final {
    std::function<void(const std::vector<ManagedJunction>&,
        const std::vector<ManagedJunctionGeometryFailure>&,
        const ManagedNetworkSelectionIndex&, bool, RenderDiagnostics*,
        std::set<ManagedJunctionId>&)> noteJunctionRender;
    std::function<bool(const ManagedJunction&,const ManagedNetworkSelectionIndex&)> junctionQuarantined;
    std::function<void(const ManagedJunctionNetwork&,WorldSegmentId,const ManagedSegmentContent&,
        const std::vector<ManagedRoadCut>&,const std::vector<ManagedRoadCut>&,
        const std::vector<ManagedRoadCut>&,const std::vector<ManagedFloat3>&)> laneMergeDecisions;
    std::function<void(ManagedJunctionId,const std::string&,const ManagedFloat3*)> skippedFill;
    std::function<void(ManagedJunctionId)> skippedApproachMarking;
    std::function<void(WorldSegmentId)> releaseRoad;
};

// Production material selection, cuts, mouth paving and native vertex layout,
// shared by the live uploader and standalone preview. Inputs own all registry
// and source lifetimes; outputs are swapped only on complete success. Uses the
// existing installed builder constants / definition-facts providers, like the
// production geometry functions it calls, and performs no registry lookup from
// a global store. A null registry means no road is classified as a bridge ramp.
[[nodiscard]] bool PrepareRenderContent(
    const std::vector<ManagedSegmentSnapshot>& sources,
    const ManagedJunctionNetworkPtr& junctions,
    PreparedRenderContent& result,
    const std::shared_ptr<const wo_infrastructure::registry::InfrastructureRegistry>& registry={},
    ManagedJunctionRenderContentPtr previousRender={},
    const std::vector<ManagedJunctionId>* selected=nullptr,
    const std::vector<WorldSegmentId>* selectedRoads=nullptr,
    const ManagedNetworkSelectionIndex* sharedIndex=nullptr,
    RenderDiagnostics* diagnostics=nullptr,
    const PreparationHooks& hooks={}) noexcept;

} // namespace wo_infrastructure::traffic::managed_network::preview_geometry
