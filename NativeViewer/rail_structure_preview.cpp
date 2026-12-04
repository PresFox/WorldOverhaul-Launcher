#include "rail_structure_preview.h"

#include "builder/families/rail/rail_structure.h"
#include "builder/roads/structure_plan.h"
#include "builder/roads/structure_records.h"

#include <algorithm>
#include <cmath>
#include <optional>
#include <stdexcept>
#include <string>

namespace native_viewer {
namespace {
namespace reg = wo_infrastructure::registry;
namespace sp = wo_infrastructure::builder::road_builder::structure_plan;
namespace sr = wo_infrastructure::builder::road_builder::structure_records;
namespace rail_structure = wo_infrastructure::builder::builder_core::family::rail::structure;

// Like the existing straight road fixture, the definition preview sits over a
// level ground plane. No game world, live bridge store or obstacle graph exists.
class PreviewTerrain final : public sp::TerrainSource {
public:
    float TerrainHeight(float, float) const noexcept override { return 0; }
};

std::optional<sp::MeshBounds> bounds_of(const RailPreviewAssetLookup& assets, void* mesh) {
    if (!mesh) return std::nullopt;
    const auto& bounds = assets.asset(mesh).meshLocalBounds;
    if (!bounds) throw std::runtime_error("Rail structure model has no readable bounds.");
    return sp::MeshBounds{{bounds->minimum.x, bounds->minimum.y, bounds->minimum.z},
        {bounds->maximum.x, bounds->maximum.y, bounds->maximum.z}};
}

sp::StructureInputs bridge_inputs(const reg::InfrastructureDefinition& definition,
    const reg::RailBridgeDefinitionData& bridge, const reg::RailClassDefinition& rail_class,
    const RailPreviewAssetLookup& assets) {
    // Registry GetStructureInputs + structure_world::DefinitionOf lowering,
    // without a live registry store or native piece identity. These are the
    // same inputs to the copied production PlanStructure/records::Build.
    const auto& properties = definition.structure;
    sp::StructureInputs inputs;
    inputs.pillarDistanceMeters = bridge.pillarDistanceMeters ? bridge.pillarDistanceMeters : properties.pillarDistanceMeters;
    inputs.pillarsInsideBuildingsOnly = bridge.pillarsInsideBuildingsOnly;
    inputs.maxSpanLengthMeters = bridge.maxSpanLengthMeters;
    inputs.pillarSpacingMeters = properties.pillarSpacingMeters;
    inputs.pillarEndClearanceMeters = properties.pillarEndClearanceMeters;
    inputs.deckVerticalOffsetMeters = bridge.deckVerticalOffsetMeters ? bridge.deckVerticalOffsetMeters : properties.deckVerticalOffsetMeters;
    inputs.meshWidthFactor = properties.meshWidthFactor;
    if (!inputs.meshWidthFactor) {
        const auto subtype = definition.identity.subType;
        inputs.meshWidthFactor = definition.isNative && (subtype == 3 || subtype == 23 || subtype == 53) ? .5f : 1.f;
    }
    inputs.maximumEndHeightMeters = properties.maximumEndHeightMeters;
    inputs.minHeight = properties.minHeight;
    inputs.overBuildingsAllowed = properties.overBuildingsAllowed;
    inputs.supportDepthMeters = inputs.deckVerticalOffsetMeters.value_or(.5f);
    inputs.curvedAlignment = bridge.curvedAlignment;
    inputs.allowSplitAndMerge = bridge.allowSplitAndMerge;
    inputs.hasEndPiece = bridge.secondary != nullptr;
    inputs.placementClearanceMeters = bridge.placementClearanceMeters;
    inputs.primaryBounds = bounds_of(assets, bridge.primary);
    inputs.secondaryBounds = bounds_of(assets, bridge.secondary);
    inputs.pillarBounds = bounds_of(assets, bridge.pillar);
    inputs.trackVerticalOffsetMeters = bridge.trackOffset;
    inputs.maximumGradePercent = rail_class.bridgeMaximumSlopePercent.value_or(rail_class.maximumSlopePercent);
    if (inputs.primaryBounds)
        inputs.primarySpanLengthMeters = inputs.primaryBounds->maximum.z - inputs.primaryBounds->minimum.z;
    if (inputs.curvedAlignment) {
        inputs.pillarSampleCadence = sp::SampleCadence{6, 15};
    } else {
        inputs.nativeConditionalEndExclusion = true;
        inputs.nativeConditionalEndExclusionMeters = 10;
        inputs.nativeObstructionRetryMeters = 5;
    }
    return inputs;
}

void append_bridge(RoadPreviewData& result, const reg::InfrastructureDefinition& definition,
    const reg::RailBridgeDefinitionData& bridge, const reg::RailClassDefinition& rail_class,
    const RailPreviewAssetLookup& assets, float course_height, float length) {
    if (!bridge.primary) throw std::runtime_error("Rail bridge requires a primary model.");
    const auto inputs = bridge_inputs(definition, bridge, rail_class, assets);
    sp::StructureRequest request;
    request.key = 1;
    request.manager = 1;
    request.mode = sp::PlanMode::Place;
    request.inputs = inputs;
    request.familyHeightOffsetMeters = rail_class.railBaseHeightMeters + rail_class.railProfileHeightMeters;
    request.course.halfWidthMeters = rail_class.trackWidthMeters * .5f;
    if (!std::isfinite(rail_class.sampleDistanceMeters) || rail_class.sampleDistanceMeters <= 0)
        throw std::runtime_error("Rail bridge sample distance must be positive.");
    const auto intervals = static_cast<std::size_t>(std::ceil(length / rail_class.sampleDistanceMeters));
    if (intervals == 0 || intervals > 100000)
        throw std::runtime_error("Rail bridge sample count is outside the preview limit.");
    for (std::size_t i = 0; i <= intervals; ++i)
        request.course.samples.push_back({0, course_height, -length * .5f + length * static_cast<float>(i) / static_cast<float>(intervals)});
    for (auto& end : request.ends) {
        end.kind = sp::EndKind::Free;
        end.groundSurfaceY = 0;
        end.requestedHeightMeters = course_height - request.familyHeightOffsetMeters;
    }
    const PreviewTerrain terrain;
    const auto plan = sp::PlanStructure(request, {}, terrain);
    if (!plan.valid) {
        const std::string reason = plan.refusal && plan.refusal->reason ? plan.refusal->reason : "unknown";
        throw std::runtime_error("Rail bridge preview planning failed: " + reason);
    }
    // A caller must select a valid preview height up front: quietly clamping
    // just the structure would separate its deck from the rails above it.
    if (std::any_of(plan.deckSamples.begin(), plan.deckSamples.end(), [course_height](const auto& p) {
        return std::abs(p.y - course_height) > .001f;
    })) throw std::runtime_error("Rail bridge preview height is outside the definition's supported range.");
    const auto records = sr::Build(plan, inputs, {1, rail_class.placementMode == reg::RailPlacementMode::Metro});
    if (!plan.records.empty() && records.empty())
        throw std::runtime_error("Rail bridge record generation failed.");
    std::size_t index = 0;
    for (const auto& record : records) {
        void* mesh = record.mesh == sr::Mesh::Primary ? bridge.primary
            : record.mesh == sr::Mesh::Secondary ? bridge.secondary : bridge.pillar;
        if (!mesh) throw std::runtime_error("Rail bridge plan references a missing structure model.");
        const float yaw = std::atan2(record.direction.x, record.direction.z) * 180.f / 3.14159265358979323846f;
        auto instance = assets.model(mesh, "rail_structure_" + std::to_string(index++),
            record.position.x, record.position.y, record.position.z, yaw);
        instance.axis_scale = {record.scale.x, record.scale.y, record.scale.z};
        instance.pitch_degrees = -std::atan2(record.direction.y,
            std::hypot(record.direction.x, record.direction.z)) * 180.f / 3.14159265358979323846f;
        instance.shader_profile = ModelShaderProfile::Infrastructure;
        result.accessories.push_back(std::move(instance));
    }
}

void append_portals(RoadPreviewData& result, const reg::RailDefinitionData& rail,
    const RailPreviewAssetLookup& assets, float course_height, float length) {
    rail_structure::TunnelRequest request;
    request.inputs.portalTerrainThresholdMeters = rail.tunnelGeometry.portalTerrainThresholdMeters;
    request.ends[0].position = {0, course_height, -length * .5f};
    request.ends[1].position = {0, course_height, length * .5f};
    const auto portals = rail_structure::DecidePortals(request);
    for (std::size_t side = 0; side < portals.size(); ++side) {
        if (!portals[side]) continue;
        if (!rail.surfaces.tunnelPortal) throw std::runtime_error("Rail tunnel requires a portal model.");
        // tunnel_block::Portals uses the endpoint's original Y and faces
        // outward (the endpoint-to-interior yaw plus pi), with unit scale.
        auto instance = assets.model(rail.surfaces.tunnelPortal, "rail_portal_" + std::to_string(side),
            0, course_height, side == 0 ? -length * .5f : length * .5f, side == 0 ? 180.f : 0.f);
        instance.shader_profile = ModelShaderProfile::Infrastructure;
        result.accessories.push_back(std::move(instance));
    }
}
}

void append_rail_structures(RoadPreviewData& result, const reg::InfrastructureDefinition& definition,
    const reg::RailClassDefinition& rail_class, const RailPreviewAssetLookup& assets,
    float course_height, float length) {
    if (const auto* bridge = std::get_if<reg::RailBridgeDefinitionData>(&definition.domainData))
        append_bridge(result, definition, *bridge, rail_class, assets, course_height, length);
    else if (const auto* rail = std::get_if<reg::RailDefinitionData>(&definition.domainData); rail && rail->tunnel)
        append_portals(result, *rail, assets, course_height, length);
}

}
