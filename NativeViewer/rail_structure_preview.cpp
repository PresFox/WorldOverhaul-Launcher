#include "rail_structure_preview.h"
#include "rail_preview.h"
#include "terrain_scene.h"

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

// Sample the same preview terrain as the renderer, including the bridge channel.
// No game world, live bridge store or obstacle graph exists.
class PreviewTerrain final : public sp::TerrainSource {
public:
    PreviewTerrain(TerrainPreset preset,std::optional<RailBridgeTerrain> rail_bridge)
        :preset_(preset),rail_bridge_(rail_bridge) {}
    float TerrainHeight(float x, float z) const noexcept override { return terrain_preset_height(preset_,x,z,{},rail_bridge_); }
private:
    TerrainPreset preset_;
    std::optional<RailBridgeTerrain> rail_bridge_;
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
    const RailPreviewAssetLookup& assets, float course_height, float length,
    const RailPreviewCourse& course, TerrainPreset terrain_preset, const SceneRailOptions* scene) {
    if (!bridge.primary) throw std::runtime_error("Rail bridge requires a primary model.");
    const auto inputs = bridge_inputs(definition, bridge, rail_class, assets);
    // Planner water level and pillar foot floor are world heights. Publish local
    // geometry afterwards for load_road's common +ground elevation translation.
    const float world_course_height = course_height + preview_ground_elevation;
    sp::StructureRequest request;
    request.key = 1;
    request.manager = 1;
    request.mode = sp::PlanMode::Place;
    request.inputs = inputs;
    request.familyHeightOffsetMeters = rail_class.railBaseHeightMeters + rail_class.railProfileHeightMeters;
    request.course.halfWidthMeters = rail_class.trackWidthMeters * .5f;
    const auto elevation = [&](float station) {
        return world_course_height + (scene ? scene->lift(station, length) : 0.f);
    };
    for (const auto& point:course.samples)
        request.course.samples.push_back({point.x,elevation(point.station),point.z});
    if (scene && (scene->no_pillars || !scene->pillar_stations.empty())) {
        // Regenerate consumes exactly the supplied stations, without inventing
        // end supports. Monorail uses separate power towers on open spans.
        request.mode = sp::PlanMode::Regenerate;
        if (!inputs.pillarsInsideBuildingsOnly) {
            // XML measures arc length. The planner measures the sampled polyline.
            float distance = 0;
            for (std::size_t i=1; i<course.samples.size(); ++i) {
                const auto& a=course.samples[i-1];
                const auto& b=course.samples[i];
                distance += std::hypot(b.x-a.x,b.z-a.z);
            }
            for (const float station:scene->pillar_stations)
                request.storedStations.push_back(std::clamp(.5f+station/length,0.f,1.f)*distance);
        }
    }
    for (auto& end : request.ends) {
        end.kind = sp::EndKind::Free;
        end.groundSurfaceY = preview_ground_elevation;
        end.requestedHeightMeters = course_height - request.familyHeightOffsetMeters;
    }
    if (scene) request.ends[1].requestedHeightMeters =
        course_height - request.familyHeightOffsetMeters + scene->rise;
    const PreviewTerrain terrain(terrain_preset,result.rail_bridge_terrain);
    const auto plan = sp::PlanStructure(request, {}, terrain);
    if (!plan.valid) {
        const std::string reason = plan.refusal && plan.refusal->reason ? plan.refusal->reason : "unknown";
        throw std::runtime_error("Rail bridge preview planning failed: " + reason);
    }
    // A caller must select a valid preview height up front: quietly clamping
    // just the structure would separate its deck from the rails above it.
    if (plan.deckSamples.size()!=course.samples.size())
        throw std::runtime_error("Rail bridge planner returned an inconsistent sample count.");
    for (std::size_t i=0; i<course.samples.size(); ++i)
        if (std::abs(plan.deckSamples[i].y - elevation(course.samples[i].station)) > .001f)
            throw std::runtime_error("Rail bridge preview height is outside the definition's supported range.");
    const auto records = sr::Build(plan, inputs, {1, rail_class.placementMode == reg::RailPlacementMode::Metro});
    if (!plan.records.empty() && records.empty())
        throw std::runtime_error("Rail bridge record generation failed.");
    std::size_t index = 0;
    for (const auto& record : records) {
        void* mesh = record.mesh == sr::Mesh::Primary ? bridge.primary
            : record.mesh == sr::Mesh::Secondary ? bridge.secondary : bridge.pillar;
        if (!mesh) throw std::runtime_error("Rail bridge plan references a missing structure model.");
        const float yaw = std::atan2(record.direction.x, record.direction.z) * 180.f / 3.14159265358979323846f;
        const char* prefix = scene && record.mesh == sr::Mesh::Pillar ? "rail_structure_pillar_" :
            (scene || result.elevated_guideway) && record.mesh != sr::Mesh::Pillar
            ? "rail_structure_beam_" : "rail_structure_";
        auto instance = assets.model(mesh, prefix + std::to_string(index++),
            record.position.x, record.position.y - preview_ground_elevation, record.position.z, yaw);
        instance.axis_scale = {record.scale.x, record.scale.y, record.scale.z};
        instance.guideway_slice = scene && (record.mesh == sr::Mesh::Primary || record.mesh == sr::Mesh::Secondary);
        // The maglev support ends below its mesh origin. Repeating it on the
        // planner's origin-to-foot step leaves an air gap and a second cap.
        // Keep the first cap at the planned elevation and fit one shaft to grade.
        if (scene && record.mesh==sr::Mesh::Pillar && inputs.pillarBounds && inputs.pillarBounds->maximum.y<0) {
            const auto& ref=plan.records.at(record.ref);
            if (ref.piece) continue;
            const auto& bounds=*inputs.pillarBounds;
            const float top=instance.y+bounds.maximum.y;
            const float span=bounds.maximum.y-bounds.minimum.y;
            if (span<=0 || top<=0) throw std::runtime_error("Invalid raised guideway pillar bounds.");
            instance.axis_scale[1]=top/span;
            instance.y=top-bounds.maximum.y*instance.axis_scale[1];
            instance.support_height=top;
        }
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
    float course_height, float length, const RailPreviewCourse& course, TerrainPreset terrain,
    const SceneRailOptions* scene) {
    if (const auto* bridge = std::get_if<reg::RailBridgeDefinitionData>(&definition.domainData))
        append_bridge(result, definition, *bridge, rail_class, assets, course_height, length, course, terrain, scene);
    else if (const auto* rail = std::get_if<reg::RailDefinitionData>(&definition.domainData); rail && rail->tunnel)
        append_portals(result, *rail, assets, course_height, length);
}

}
