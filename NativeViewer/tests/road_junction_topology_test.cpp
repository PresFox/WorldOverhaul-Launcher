#include "road_junction_topology.h"
#include "builder/core/builder_constants.h"
#include "builder/roads/managed_road_cuts.h"
#include "router/network/managed_preview_geometry.h"
#include "rendering/road_markings.h"

#include <algorithm>
#include <cassert>
#include <cmath>
#include <cstdlib>
#include <iostream>
#include <limits>
#include <set>
#include <stdexcept>

namespace reg=wo_infrastructure::registry;
namespace so=wo_infrastructure::builder::segment_ownership;
namespace rb=wo_infrastructure::builder::road_builder;
namespace constants=wo_infrastructure::builder::builder_core::constants;
namespace traffic=wo_infrastructure::traffic;
using namespace native_viewer;

// Offline checks must report through stderr; the Windows CRT assertion dialog
// would otherwise leave a hidden test waiting for a user.
#undef assert
#define assert(condition) do { if(!(condition)) { \
    std::cerr<<"Junction topology check failed at "<<__LINE__<<": "<<#condition<<'\n';std::exit(1); \
} } while(false)

const constants::Table* values() noexcept { return &constants::Defaults(); }

reg::LaneDefinition lane(float width,bool pedestrian,bool forward) {
    reg::LaneDefinition result;result.widthMeters=width;result.kind=L"LANE_GENERAL";
    result.supports={pedestrian?L"PEDESTRIANS":L"ROAD_VEHICLES"};
    result.crossing={L"PEDESTRIANS"};
    result.directionValue=pedestrian?reg::LaneDirection::Both:forward?reg::LaneDirection::AToB:reg::LaneDirection::BToA;
    result.surface.normal=reinterpret_cast<C3D_MATERIAL*>(std::uintptr_t(pedestrian?2:1));
    result.surfaceLongitudinalRepeatMeters=5;result.supportsRoadMarkings=true;
    return result;
}

reg::InfrastructureDefinition definition(std::vector<reg::LaneDefinition> lanes,int subtype) {
    reg::InfrastructureDefinition result;result.domain=reg::InfrastructureDomain::Roads;
    result.identity={0,1,subtype};
    reg::RoadDefinitionData road;road.maximumDrivingSpeedKmh=50;road.walkingSpeedPercent=100;
    float total=0;for(const auto& lane:lanes)total+=lane.widthMeters;
    float left=-total*.5f;
    for(auto& lane:lanes){lane.centerOffsetMeters=left+lane.widthMeters*.5f;left+=lane.widthMeters;}
    road.layout.totalWidthMeters=total;road.layout.lanes=std::move(lanes);
    result.domainData=std::move(road);return result;
}

bool approximately(float a,float b) { return std::abs(a-b)<.003f; }

void validate_paint(const RoadJunctionTopology& scene,bool main_crossings_required) {
    namespace paint=wo_infrastructure::rendering::road_markings;
    paint::Materials materials;
    for(auto& arrow:materials.arrows)arrow=reinterpret_cast<void*>(std::uintptr_t(10));
    materials.crossing=reinterpret_cast<void*>(std::uintptr_t(11));
    materials.oneWay=reinterpret_cast<void*>(std::uintptr_t(12));materials.interval=30;
    materials.stopLine=reinterpret_cast<void*>(std::uintptr_t(13));
    std::vector<paint::Decal> decals;std::vector<paint::BuildFailure> failures;
    assert(paint::Build(scene.snapshots(),scene.junctions,materials,decals,nullptr,&failures));
    assert(failures.empty());
    unsigned main_crossings{};
    std::set<std::pair<std::uint64_t,int>> bands;
    for(const auto& decal:decals) {
        for(const auto& vertex:decal.vertices)for(float value:vertex.position)assert(std::isfinite(value));
        if(decal.kind!=paint::Kind::Crossing||decal.segment!=preview_main_road_id)continue;
        ++main_crossings;
        float low=std::numeric_limits<float>::infinity(),high=-low;
        for(const auto& vertex:decal.vertices){low=std::min(low,vertex.position[2]);high=std::max(high,vertex.position[2]);}
        const float junction_z=scene.decisions.junctions.at(decal.junction).position.z;
        const auto side_id=decal.junction==preview_t_junction_id?preview_t_side_road_id:preview_cross_left_road_id;
        const auto side=std::find_if(scene.pieces.begin(),scene.pieces.end(),
            [&](const auto& piece){return piece.id==side_id;});
        assert(side!=scene.pieces.end());
        float mouth_low=std::numeric_limits<float>::infinity(),mouth_high=-mouth_low;
        for(const auto& lane:side->content->lanes) {
            const auto capabilities=static_cast<so::ManagedLaneCapability>(lane.capabilityBits);
            if(!so::HasCapability(capabilities,so::ManagedLaneCapability::RoadVehicles)&&
               !so::HasCapability(capabilities,so::ManagedLaneCapability::Tram)&&
               !so::HasCapability(capabilities,so::ManagedLaneCapability::Trolley))continue;
            mouth_low=std::min(mouth_low,junction_z-lane.centerOffsetMeters-lane.widthMeters*.5f);
            mouth_high=std::max(mouth_high,junction_z-lane.centerOffsetMeters+lane.widthMeters*.5f);
        }
        // These bands belong to the approaches outside the perpendicular
        // street's mouth; a centre-station band would fail this check.
        assert(low>mouth_high || high<mouth_low);
        bands.emplace(decal.junction,static_cast<int>(std::round((low+high)*500)));
    }
    assert(main_crossings_required?main_crossings>0:main_crossings==0);
    for(const auto& band:bands)std::cout<<"Main approach crossing junction="<<band.first<<" z="<<band.second/1000.f<<'\n';
}

void validate_render(const RoadJunctionTopology& scene,const char* label,bool catalogue=false) {
    std::cout<<"Render case: "<<label<<'\n';
    namespace render=traffic::managed_network::preview_geometry;
    render::PreparedRenderContent prepared;render::RenderDiagnostics diagnostics;
    diagnostics.quarantine=false;
    assert(render::PrepareRenderContent(scene.snapshots(),
        std::make_shared<const so::ManagedJunctionNetwork>(scene.junctions),prepared,{}, {},nullptr,nullptr,nullptr,&diagnostics));
    assert(!diagnostics.transient&&diagnostics.undrawn==0&&diagnostics.skippedFills==0&&diagnostics.skippedApproaches==0);
    assert(prepared.content&&prepared.meshes&&!prepared.uploads.empty());
    assert(prepared.meshes->roadCuts.size()==(catalogue?3u:4u));
    std::set<std::uint64_t> junctions;
    for(const auto& layer:prepared.meshes->renderLayers)junctions.insert(layer.junctionId);
    const auto expected=catalogue?std::set<std::uint64_t>{preview_cross_junction_id}:
        std::set<std::uint64_t>{preview_t_junction_id,preview_cross_junction_id};
    assert(junctions==expected);
    for(const auto& upload:prepared.uploads) {
        assert(upload.vertices.size()>=3);
        for(const auto& vertex:upload.vertices) {
            for(float value:vertex.position)assert(std::isfinite(value));
            for(float value:vertex.normal)assert(std::isfinite(value));
            for(float value:vertex.tangent)assert(std::isfinite(value));
            for(float value:vertex.surface)assert(std::isfinite(value));
        }
    }
    for(const auto& cuts:prepared.meshes->roadCuts) {
        assert(cuts.source&&cuts.layers.size()==cuts.source->renderLayers.size());
        std::cout<<"  segment="<<cuts.segmentId<<" surface cuts="<<cuts.cuts.size()<<'\n';
        if(cuts.segmentId!=preview_main_road_id)assert(!cuts.cuts.empty());
        else {
            // Interior host carriageways are deliberately retained. Only its
            // sidewalks/dividers require surface openings at the branches.
            const bool has_edge_lane=std::any_of(cuts.source->lanes.begin(),cuts.source->lanes.end(),[](const auto& lane) {
                const auto bits=static_cast<so::ManagedLaneCapability>(lane.capabilityBits);
                return !so::HasCapability(bits,so::ManagedLaneCapability::RoadVehicles);
            });
            assert(has_edge_lane?!cuts.cuts.empty():cuts.cuts.empty());
            if(!has_edge_lane)for(const auto& layer:cuts.layers)assert(layer.useOriginal);
        }
    }
}

void validate(const RoadJunctionTopology& scene) {
    assert(scene.pieces.size()==4 && scene.junctions.junctions.size()==2);
    assert(scene.pieces.front().id==preview_main_road_id);
    assert(approximately(scene.pieces.front().probe.samples.front().z,-100) && approximately(scene.pieces.front().probe.samples.back().z,100));
    assert(scene.decisions.roads.size()==4);
    assert(scene.pieces[1].probe.samples.front().x<scene.pieces[1].probe.samples.back().x);
    for(const auto& piece:scene.pieces) {
        for(const auto& source:piece.probe.layers)for(const auto& vertex:source.vertices)
            assert(std::isfinite(vertex.x)&&std::isfinite(vertex.y)&&std::isfinite(vertex.z));
        for(const auto& source:piece.content->renderLayers)assert(source.sourceGeometry);
    }
    for(const auto& junction:scene.junctions.junctions) {
        const bool t=junction.id==preview_t_junction_id;
        assert(junction.approaches.size()==(t?3u:4u));
        assert(so::ValidateManagedJunction(junction));
        const auto& authoritative=scene.derived.junctions.at(junction.id);
        assert(authoritative.status!=rb::derivation::DerivationStatus::DeadEndedByFailure);
        std::set<std::uint64_t> expected,actual;
        for(const auto& movement:authoritative.movements)expected.insert(movement.id);
        for(const auto& movement:junction.movements) {
            actual.insert(movement.id);
            for(const auto& point:movement.centerline)assert(std::isfinite(point.x)&&std::isfinite(point.y)&&std::isfinite(point.z));
        }
        assert(expected==actual);
        unsigned host_count=0;
        for(const auto& approach:junction.approaches) {
            if(approach.segmentId==preview_main_road_id) {
                ++host_count;
                assert(approach.kind==so::ManagedJunctionApproachKind::InteriorBefore ||
                       approach.kind==so::ManagedJunctionApproachKind::InteriorAfter);
                assert(approximately(approach.interiorAnchor.z,t?-60.f:60.f));
                assert(approach.hasInteriorAnchor);
            }
            if(approach.segmentId==preview_t_side_road_id)
                for(const auto& port:approach.ports) {
                    assert(so::HasCapability(port.capabilities,so::ManagedLaneCapability::RoadVehicles));
                    assert(port.travel==so::ManagedEndpointTravel::Enter);
                }
        }
        assert(host_count==2);
        assert(junction.controls.signalsEnabled==!t);
        for(const auto& control:junction.controls.incoming) {
            const auto approach=std::find_if(junction.approaches.begin(),junction.approaches.end(),
                [&](const auto& value){return value.id==control.approach;});
            assert(approach!=junction.approaches.end());
            const bool main=approach->segmentId==preview_main_road_id;
            if(t)assert(control.priority==(main?traffic::PriorityRule::Priority:traffic::PriorityRule::Yield));
            else assert(control.signalGroup==(main?1u:2u));
        }
        if(!t)assert(junction.controls.phases.size()==2);
    }
    const auto snapshots=scene.snapshots();
    assert(snapshots.size()==4);
    for(std::size_t i=0;i<snapshots.size();++i)assert(snapshots[i].id==scene.pieces[i].id&&snapshots[i].content==scene.pieces[i].content);
}

int main() try {
    constants::SetProvider(values,nullptr);
    const auto t=definition({lane(4.6f,false,true),lane(4.6f,false,true)},2);
    const auto cross=definition({lane(1.8f,true,true),lane(4.6f,false,false),lane(4.6f,false,true),lane(1.8f,true,true)},3);
    auto main=definition({lane(1.8f,true,true),lane(4.6f,false,false),lane(4.6f,false,true),lane(1.8f,true,true)},1);
    const auto initial=build_road_junction_topology(main,t,cross);validate(initial);
    validate_render(initial,"initial");
    validate_paint(initial,true);
    const auto catalogue=build_road_junction_topology(main,t,cross,44.f,1,true);
    assert(catalogue.pieces.size()==3&&catalogue.junctions.junctions.size()==1);
    const auto& intersection=catalogue.junctions.junctions.front();
    assert(intersection.id==preview_cross_junction_id&&intersection.approaches.size()==4);
    assert(approximately(catalogue.decisions.junctions.at(intersection.id).position.z,0.f));
    std::set<std::uint64_t> signalled_approaches;
    for(const auto& control:intersection.controls.incoming) {
        const auto arm=std::find_if(intersection.approaches.begin(),intersection.approaches.end(),
            [&](const auto& approach){return approach.id==control.approach;});
        assert(arm!=intersection.approaches.end());
        assert(control.signalGroup==(arm->segmentId==preview_main_road_id?1u:0u));
        if(control.signalGroup)signalled_approaches.insert(arm->id);
    }
    assert(signalled_approaches.size()==2&&intersection.controls.phases.size()==1);
    validate_render(catalogue,"catalogue overview",true);
    validate_paint(catalogue,true);
    const auto repeat=build_road_junction_topology(main,t,cross);validate(repeat);
    assert(rb::derivation::NetworkFingerprint(initial.derived)==rb::derivation::NetworkFingerprint(repeat.derived));
    const auto side_before=initial.pieces[1].content->lanes;
    auto wide=definition({lane(2.4f,true,true),lane(3.2f,false,false),lane(5.6f,false,true),lane(3.8f,false,true),lane(2.f,true,true)},1);
    const auto widened=build_road_junction_topology(wide,t,cross);validate(widened);
    validate_render(widened,"widened");
    assert(widened.pieces[1].content->lanes.size()==side_before.size());
    for(std::size_t i=0;i<side_before.size();++i) {
        assert(widened.pieces[1].content->lanes[i].widthMeters==side_before[i].widthMeters);
        assert(widened.pieces[1].content->lanes[i].direction==side_before[i].direction);
    }
    auto divider=lane(2.f,false,true);divider.kind=L"LANE_SPECIAL_DIVIDER";
    divider.supports={L"NONE"};divider.crossing={L"ALL"};divider.directionValue=reg::LaneDirection::None;
    auto divided=definition({lane(2.f,true,true),lane(4.6f,false,false),divider,lane(4.6f,false,true),lane(2.f,true,true)},1);
    const auto divided_scene=build_road_junction_topology(divided,t,cross);
    validate(divided_scene);validate_render(divided_scene,"divider");
    auto oneway=definition({lane(3.2f,false,true),lane(5.6f,false,true)},1);
    const auto oneway_scene=build_road_junction_topology(oneway,t,cross);
    validate(oneway_scene);validate_render(oneway_scene,"one-way");
    auto no_paint=main;
    for(auto& source:std::get<reg::RoadDefinitionData>(no_paint.domainData).layout.lanes) {
        source.supportsRoadMarkings=false;source.crossing.clear();
    }
    const auto unmarked=build_road_junction_topology(no_paint,t,cross);validate(unmarked);
    validate_paint(unmarked,false);
    for(const auto& source:unmarked.pieces[0].content->lanes)assert(!source.supportsRoadMarkings&&source.crossing.empty());
    bool rejected=false;
    try { (void)build_road_junction_topology(main,t,cross,std::numeric_limits<float>::infinity()); }
    catch(const std::invalid_argument&) { rejected=true; }
    assert(rejected);
    constants::SetProvider(nullptr,nullptr);
    std::cout<<"Junction topology: intact main road, independent side definitions, authoritative movements, priority/signals, lane edits and stable identities passed.\n";
} catch(const std::exception& error) {
    std::cerr<<"Junction topology exception: "<<error.what()<<'\n';return 1;
}
