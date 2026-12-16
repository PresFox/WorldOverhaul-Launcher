#include "road_junction_topology.h"

#include "builder/roads/derived_junction_adapter.h"
#include "router/network/graph_only_content.h"

#include <algorithm>
#include <array>
#include <cmath>
#include <numeric>
#include <stdexcept>
#include <string>

namespace native_viewer {
namespace {
namespace reg=wo_infrastructure::registry;
namespace probe=wo_infrastructure::builder::geometry_probe;
namespace so=wo_infrastructure::builder::segment_ownership;
namespace rb=wo_infrastructure::builder::road_builder;
namespace graph=wo_infrastructure::traffic::graph_only;
namespace traffic=wo_infrastructure::traffic;

const reg::RoadDefinitionData& road_data(const reg::InfrastructureDefinition& definition) {
    const auto* road=std::get_if<reg::RoadDefinitionData>(&definition.domainData);
    if(!road || definition.domain!=reg::InfrastructureDomain::Roads || road->layout.lanes.empty())
        throw std::invalid_argument("Junction preview requires three bound road definitions.");
    return *road;
}

so::ManagedRenderLayerKind layer_kind(probe::RoadProbeLayerKind kind) {
    switch(kind) {
    case probe::RoadProbeLayerKind::Foundation:return so::ManagedRenderLayerKind::Foundation;
    case probe::RoadProbeLayerKind::LaneSurface:return so::ManagedRenderLayerKind::LaneSurface;
    case probe::RoadProbeLayerKind::LaneOverlay:return so::ManagedRenderLayerKind::Overlay;
    case probe::RoadProbeLayerKind::LaneOverheadWire:return so::ManagedRenderLayerKind::Wire;
    case probe::RoadProbeLayerKind::RoadLine:return so::ManagedRenderLayerKind::Line;
    }
    return so::ManagedRenderLayerKind::Auxiliary;
}

std::vector<probe::RoadProbeSample> straight_samples(rb::Vec3 a,rb::Vec3 b,unsigned intervals) {
    const auto tangent=rb::PlanUnit(b-a);
    if(!tangent)throw std::invalid_argument("Junction preview road has no length.");
    const auto lateral=rb::LateralOf(*tangent);
    std::vector<probe::RoadProbeSample> samples;
    samples.reserve(intervals+1);
    for(unsigned i=0;i<=intervals;++i) {
        const auto p=a+(b-a)*(float(i)/intervals);
        samples.push_back({p.x,p.y,p.z,lateral.x,lateral.z});
    }
    return samples;
}

RoadJunctionPiece make_piece(std::uint64_t id,const reg::InfrastructureDefinition& definition,
    std::vector<probe::RoadProbeSample> samples,std::uint64_t generation) {
    RoadJunctionPiece piece;piece.id=id;
    if(!probe::BuildRoadGeometryProbeBatch(definition,samples,piece.probe))
        throw std::runtime_error("Production road geometry rejected junction scene road "+std::to_string(id)+".");
    // The pure interior-arm builder requires an explicit index for each
    // attachment sample. These are scratch-vector ordinals, never native
    // segment handles or indexes into an installed game's sample memory.
    piece.probe.nativeSampleIndices.resize(samples.size());
    std::iota(piece.probe.nativeSampleIndices.begin(),piece.probe.nativeSampleIndices.end(),0u);
    const auto& road=road_data(definition);
    graph::ContentResult lane_content;
    const so::ManagedInfrastructureIdentity identity{definition.identity.manager,
        definition.identity.mainType,definition.identity.subType};
    if(!graph::BuildLaneContent(id,1,generation,identity,road.layout,road.maximumDrivingSpeedKmh,0,
        samples,piece.probe.nativeSampleIndices,lane_content,so::NoLaneIndex,so::ManagedLaneDirection::None,nullptr,
        graph::WalkingSpeedFactorFromPercent(road.walkingSpeedPercent)))
        throw std::runtime_error("Production lane content rejected junction scene road "+std::to_string(id)+".");
    piece.content=std::move(lane_content.content);
    // The production road-content publisher retains these exact probe fields
    // before upload. The standalone host borrows descriptors, never C3D objects.
    for(std::size_t i=0;i<piece.probe.layers.size();++i) {
        const auto& source=piece.probe.layers[i];
        so::ManagedRenderLayer layer;
        layer.id=(id<<16u)^(i+1u);layer.kind=layer_kind(source.kind);
        if(source.kind==probe::RoadProbeLayerKind::LaneSurface)
            layer.sourceLaneIndices.push_back(source.sourceIndex);
        else if(source.kind==probe::RoadProbeLayerKind::LaneOverlay || source.kind==probe::RoadProbeLayerKind::LaneOverheadWire)
            layer.sourceLaneIndices.push_back(source.sourceIndex>>16u);
        layer.sourceGeometry=std::make_shared<const probe::RoadProbeLayer>(source);
        layer.material=source.material;layer.blueprintMaterial=source.blueprintMaterial;
        layer.widthMeters=source.widthMeters;layer.longitudinalRepeatMeters=source.longitudinalRepeatMeters;
        layer.verticalOffsetMeters=source.verticalOffsetMeters;layer.centerOffsetMeters=source.centerOffsetMeters;
        layer.dashed=source.dashed;layer.stripeLengthMeters=source.stripeLengthMeters;layer.gapLengthMeters=source.gapLengthMeters;
        layer.contexts=so::ManagedRenderContext::Finished|so::ManagedRenderContext::Preview;
        piece.content->renderLayers.push_back(std::move(layer));
    }
    return piece;
}

std::shared_ptr<const rb::RoadProfile> profile_of(const RoadJunctionPiece& piece,const reg::InfrastructureDefinition& definition) {
    auto profile=std::make_shared<rb::RoadProfile>();
    const auto identity=piece.content->definitionIdentity;
    profile->identity={identity.manager,identity.mainType,identity.subType};
    profile->totalWidthMeters=piece.probe.declaredWidthMeters;
    for(const auto& lane:piece.content->lanes) {
        rb::LaneProfile copy;
        copy.definitionLaneIndex=lane.definitionLaneIndex;
        const auto capability=static_cast<so::ManagedLaneCapability>(lane.capabilityBits);
        copy.kind=so::HasFeature(lane.features,so::ManagedLaneFeature::Divider)?rb::LaneKind::Divider:
            graph::SupportsVehicleTraffic(road_data(definition).layout.lanes[lane.definitionLaneIndex])?rb::LaneKind::Vehicle:
            so::HasCapability(capability,so::ManagedLaneCapability::Pedestrians)?rb::LaneKind::Pedestrian:rb::LaneKind::Other;
        switch(lane.direction) {
        case so::ManagedLaneDirection::AToB:copy.direction=rb::LaneDirection::AToB;break;
        case so::ManagedLaneDirection::BToA:copy.direction=rb::LaneDirection::BToA;break;
        case so::ManagedLaneDirection::Both:copy.direction=rb::LaneDirection::Both;break;
        default:copy.direction=rb::LaneDirection::None;break;
        }
        copy.centreOffsetMeters=lane.centerOffsetMeters;copy.widthMeters=lane.widthMeters;
        copy.supports=lane.supports;copy.crossing=lane.crossing;
        copy.supportsRoadMarkings=lane.supportsRoadMarkings;
        profile->lanes.push_back(std::move(copy));
    }
    return profile;
}

std::uint32_t host_lane(const so::ManagedSegmentContent& content,bool right) {
    const so::ManagedLane* outer{};
    for(const auto& lane:content.lanes) {
        if(so::HasFeature(lane.features,so::ManagedLaneFeature::Divider))continue;
        const auto capability=static_cast<so::ManagedLaneCapability>(lane.capabilityBits);
        if(!so::HasCapability(capability,so::ManagedLaneCapability::RoadVehicles) &&
           !so::HasCapability(capability,so::ManagedLaneCapability::Tram) &&
           !so::HasCapability(capability,so::ManagedLaneCapability::Trolley))continue;
        if(!outer || (right?lane.centerOffsetMeters>outer->centerOffsetMeters:lane.centerOffsetMeters<outer->centerOffsetMeters))outer=&lane;
    }
    if(!outer)for(const auto& lane:content.lanes) {
        if(so::HasFeature(lane.features,so::ManagedLaneFeature::Divider))continue;
        if(!outer || (right?lane.centerOffsetMeters>outer->centerOffsetMeters:lane.centerOffsetMeters<outer->centerOffsetMeters))outer=&lane;
    }
    if(!outer)throw std::runtime_error("Junction preview main road has no attachable lane.");
    return outer->definitionLaneIndex;
}

rb::Arm host_arm(float station,bool after) {
    rb::Arm arm;arm.road=preview_main_road_id;arm.where=rb::ArmWhere::Interior;
    arm.stationMeters=station;arm.kind=after?rb::ArmKind::HostAfter:rb::ArmKind::HostBefore;
    return arm;
}

rb::Arm branch_arm(std::uint64_t road,bool at_a,std::uint32_t lane,float x) {
    rb::Arm arm;arm.road=road;arm.where=at_a?rb::ArmWhere::A:rb::ArmWhere::B;
    arm.kind=rb::ArmKind::Branch;arm.sourceLane=lane;
    // A branch meets the selected authored host lane, not an invented road
    // centre seam. Production's tail origin retains that receiving-road mouth.
    arm.nativeShared=true;arm.seamTailX=x;
    return arm;
}

void add_dead_end(RoadJunctionTopology& out,std::uint64_t key,std::uint64_t road,bool at_a,rb::Vec3 p) {
    rb::Junction junction;junction.key=key;junction.position=p;junction.revision=1;
    rb::Arm arm;arm.road=road;arm.where=at_a?rb::ArmWhere::A:rb::ArmWhere::B;
    junction.arms.push_back(arm);out.decisions.junctions.emplace(key,std::move(junction));
    out.decisions.roads.at(road).endJunction[at_a?0:1]=key;
}

void controls_from_derived(rb::Junction& junction,const rb::derivation::DerivedJunction& derived,bool signals,
    bool catalogue_overview) {
    junction.controls.revision=1;junction.controls.signalsEnabled=signals;
    for(const auto& approach:derived.approaches)for(const auto& port:approach.ports) {
        if(port.kind!=rb::LaneKind::Vehicle ||
           (port.travel!=rb::LaneTravel::Arriving && port.travel!=rb::LaneTravel::Both))continue;
        const bool main=approach.road==preview_main_road_id;
        // Both approaches of the through road share one signal phase in the catalogue.
        const bool signalled=signals&&(!catalogue_overview||main);
        junction.controls.incoming.push_back({approach.arm,port.laneIndex,
            signals?traffic::PriorityRule::Uncontrolled:main?traffic::PriorityRule::Priority:traffic::PriorityRule::Yield,
            signalled?(main?1u:2u):0u});
    }
    if(signals) {
        junction.controls.phases={{{1},20,3,2}};
        if(!catalogue_overview)junction.controls.phases.push_back({{2},20,3,2});
    }
}
}

std::vector<so::ManagedSegmentSnapshot> RoadJunctionTopology::snapshots() const {
    std::vector<so::ManagedSegmentSnapshot> result;result.reserve(pieces.size());
    for(const auto& piece:pieces) {
        so::ManagedSegmentSnapshot snapshot;snapshot.id=piece.id;snapshot.content=piece.content;
        result.push_back(std::move(snapshot));
    }
    return result;
}

RoadJunctionTopology build_road_junction_topology(const reg::InfrastructureDefinition& main,
    const reg::InfrastructureDefinition& t_side,const reg::InfrastructureDefinition& cross_side,
    float length,std::uint64_t generation,bool catalogue_overview,RoadPreviewScene scene) {
    const bool centered=scene==RoadPreviewScene::Tee||scene==RoadPreviewScene::Cross;
    if(!std::isfinite(length)||length<((catalogue_overview||centered)?40.f:60.f)||length>1000.f||!generation)
        throw std::invalid_argument("Junction preview requires a road long enough for the fixture and a registry generation.");
    const bool include_t=!catalogue_overview&&scene!=RoadPreviewScene::Cross;
    const bool include_cross=scene!=RoadPreviewScene::Tee;
    if(include_t)road_data(t_side);
    if(include_cross)road_data(cross_side);
    RoadJunctionTopology result;result.pieces.reserve(4);
    // The sample grid includes the exact station of each fixture junction.
    const unsigned intervals=(catalogue_overview||centered)?2u*static_cast<unsigned>(std::ceil(length/4.f)):
        5u*static_cast<unsigned>(std::ceil(length/10.f));
    result.pieces.push_back(make_piece(preview_main_road_id,main,
        straight_samples({0,0,-length*.5f},{0,0,length*.5f},intervals),generation));
    const auto& main_content=*result.pieces.front().content;
    const auto left_lane=host_lane(main_content,false),right_lane=host_lane(main_content,true);
    const auto offset=[&](std::uint32_t lane) {
        return std::find_if(main_content.lanes.begin(),main_content.lanes.end(),
            [&](const auto& value){return value.definitionLaneIndex==lane;})->centerOffsetMeters;
    };
    const float left_x=offset(left_lane),right_x=offset(right_lane);
    const float half_width=result.pieces.front().probe.declaredWidthMeters*.5f;
    if(centered&&length*.5f<=half_width)
        throw std::invalid_argument("Centered junction arms must extend beyond the road width.");
    const float end_x=centered?length*.5f:half_width+(catalogue_overview?16.f:35.f);
    const float left_end_x=end_x+(catalogue_overview?9.f:0.f);
    const float t_station=centered?length*.5f:length/5.f;
    const float cross_station=(catalogue_overview||centered)?length*.5f:length*4.f/5.f;
    const float t_z=t_station-length*.5f,cross_z=cross_station-length*.5f;
    const auto arm_intervals=[&](float start,float end) {
        return centered?std::max(1u,static_cast<unsigned>(std::ceil((end-start)/2.f))):24u;
    };
    if(include_t)result.pieces.push_back(make_piece(preview_t_side_road_id,t_side,
        straight_samples({-end_x,0,t_z},{left_x,0,t_z},arm_intervals(-end_x,left_x)),generation));
    if(include_cross) {
        result.pieces.push_back(make_piece(preview_cross_left_road_id,cross_side,
            straight_samples({-left_end_x,0,cross_z},{left_x,0,cross_z},arm_intervals(-left_end_x,left_x)),generation));
        result.pieces.push_back(make_piece(preview_cross_right_road_id,cross_side,
            straight_samples({right_x,0,cross_z},{end_x,0,cross_z},arm_intervals(right_x,end_x)),generation));
    }
    result.decisions.revision=1;result.decisions.nextRoadKey=5;result.decisions.nextJunctionKey=206;
    rb::adapter::Bindings bindings;bindings.registryGeneration=generation;
    for(const auto& piece:result.pieces) {
        const auto& definition=piece.id==preview_main_road_id?main:piece.id==preview_t_side_road_id?t_side:cross_side;
        auto profile=profile_of(piece,definition);
        rb::Road road;road.key=piece.id;road.mainType=profile->identity.mainType;
        road.subType=profile->identity.subType;road.revision=1;road.nativeSegment=piece.id;
        result.decisions.roads.emplace(piece.id,std::move(road));
        std::vector<rb::Vec3> points;
        for(const auto& p:piece.probe.samples)points.push_back({p.x,p.y,p.z});
        result.source_content.roads.emplace(piece.id,rb::MakeRoadContent(piece.id,1,std::move(profile),std::move(points),{}));
        bindings.segments.emplace(piece.id,piece.id);
    }
    add_dead_end(result,201,preview_main_road_id,true,{0,0,-length*.5f});
    add_dead_end(result,202,preview_main_road_id,false,{0,0,length*.5f});
    if(include_t) {
        add_dead_end(result,203,preview_t_side_road_id,true,{-end_x,0,t_z});
        rb::Junction t;t.key=preview_t_junction_id;t.position={0,0,t_z};t.junctionClass=rb::JunctionClass::Side;t.revision=1;
        t.arms={host_arm(t_station,false),host_arm(t_station,true),branch_arm(preview_t_side_road_id,false,left_lane,left_x)};
        t.through=rb::ThroughPair{0,1,left_lane};
        result.decisions.junctions.emplace(t.key,std::move(t));
        result.decisions.roads.at(preview_t_side_road_id).endJunction[1]=preview_t_junction_id;
    }
    if(include_cross) {
        add_dead_end(result,204,preview_cross_left_road_id,true,{-left_end_x,0,cross_z});
        add_dead_end(result,205,preview_cross_right_road_id,false,{end_x,0,cross_z});
        rb::Junction cross;cross.key=preview_cross_junction_id;cross.position={0,0,cross_z};
        cross.junctionClass=rb::JunctionClass::Intersection;cross.revision=1;
        cross.arms={host_arm(cross_station,false),host_arm(cross_station,true),
            branch_arm(preview_cross_left_road_id,false,left_lane,left_x),branch_arm(preview_cross_right_road_id,true,right_lane,right_x)};
        cross.through=rb::ThroughPair{0,1,left_lane};
        result.decisions.junctions.emplace(cross.key,std::move(cross));
        result.decisions.roads.at(preview_cross_left_road_id).endJunction[1]=preview_cross_junction_id;
        result.decisions.roads.at(preview_cross_right_road_id).endJunction[0]=preview_cross_junction_id;
    }
    // Derivation supplies the arrival set too; controls never assume lane order
    // or direction, so a reordered/one-way main definition remains independent.
    result.derived=rb::derivation::DeriveNetwork(result.decisions,result.source_content);
    for(const auto key:{preview_t_junction_id,preview_cross_junction_id}) {
        const auto junction=result.decisions.junctions.find(key);
        if(junction==result.decisions.junctions.end())continue;
        const auto it=result.derived.junctions.find(key);
        if(it==result.derived.junctions.end()||it->second.status==rb::derivation::DerivationStatus::DeadEndedByFailure)
            throw std::runtime_error("Production junction derivation rejected scene junction "+std::to_string(key)+
                (it!=result.derived.junctions.end()&&it->second.reason?std::string(": ")+it->second.reason:"."));
        controls_from_derived(junction->second,it->second,centered||key==preview_cross_junction_id,catalogue_overview);
    }
    result.derived=rb::derivation::DeriveNetwork(result.decisions,result.source_content);
    result.junctions=rb::adapter::BuildPlaceholders(result.decisions,result.source_content,result.derived,bindings);
    // Free preview road ends are not a third demonstration junction.
    std::erase_if(result.junctions.junctions,[](const auto& junction) {
        return junction.id!=preview_t_junction_id&&junction.id!=preview_cross_junction_id;
    });
    if(result.junctions.junctions.size()!=(include_t?1u:0u)+(include_cross?1u:0u))
        throw std::runtime_error("Production junction adapter omitted a scene junction.");
    std::vector<so::ManagedJunctionPolicySegment> segments;
    for(const auto& piece:result.pieces)segments.push_back({piece.id,piece.content});
    for(auto& junction:result.junctions.junctions)
        if(!so::RebuildManagedJunctionFromContent(junction,segments))
            throw std::runtime_error("Production junction ports rejected scene junction "+std::to_string(junction.id)+".");
    if(!so::BuildManagedJunctionBoundaries(result.junctions,segments))
        throw std::runtime_error("Production junction boundaries rejected the scene.");
    for(auto& junction:result.junctions.junctions) {
        rb::adapter::Report report;
        if(!rb::adapter::ApplyDerivedMovements(junction,result.derived.junctions.at(junction.id),&report)||report.unresolved)
            throw std::runtime_error("Production derived movements rejected scene junction "+std::to_string(junction.id)+".");
    }
    return result;
}
}
