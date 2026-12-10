#include "road_junction_controls.h"
#include "road_junction_topology.h"
#include "builder/core/builder_constants.h"
#include "rendering/managed_junction_priority_visuals.h"
#include "registry/infrastructure_registry.h"
#include <algorithm>
#include <cmath>
#include <map>
#include <stdexcept>

namespace native_viewer {
namespace {
namespace reg=wo_infrastructure::registry;
namespace render=wo_infrastructure::rendering;
namespace managed=wo_infrastructure::builder::segment_ownership;
using Point=managed::ManagedFloat3;
constexpr float radians=3.14159265358979323846f/180.f;
Point add(Point a,Point b) { return {a.x+b.x,a.y+b.y,a.z+b.z}; }
Point multiply(Point a,Point b) { return {a.x*b.x,a.y*b.y,a.z*b.z}; }
Point rotate_yaw(Point p,float yaw) {
    const float c=std::cos(yaw),s=std::sin(yaw);
    return {c*p.x+s*p.z,p.y,-s*p.x+c*p.z};
}
Point rotate_xyz(Point p,Point degrees) {
    const float cx=std::cos(degrees.x*radians),sx=std::sin(degrees.x*radians);
    const float cy=std::cos(degrees.y*radians),sy=std::sin(degrees.y*radians);
    const float cz=std::cos(degrees.z*radians),sz=std::sin(degrees.z*radians);
    p={p.x,p.y*cx-p.z*sx,p.y*sx+p.z*cx};
    p={p.x*cy+p.z*sy,p.y,-p.x*sy+p.z*cy};
    return {p.x*cz-p.y*sz,p.x*sz+p.y*cz,p.z};
}
// Compose an authored local rotation with the approach yaw without treating
// local roll/pitch as world axes. Extract the viewer's Rz * Ry * Rx order.
Point world_rotation(Point authored,float yaw) {
    const auto x=rotate_yaw(rotate_xyz({1,0,0},authored),yaw);
    const auto y=rotate_yaw(rotate_xyz({0,1,0},authored),yaw);
    const auto z=rotate_yaw(rotate_xyz({0,0,1},authored),yaw);
    const float pitch=std::asin(std::clamp(-x.z,-1.f,1.f));
    if(std::abs(std::cos(pitch))>1e-5f)
        return {std::atan2(y.z,z.z)/radians,pitch/radians,std::atan2(x.y,x.x)/radians};
    return {0,pitch/radians,std::atan2(-y.x,y.y)/radians};
}
std::optional<JunctionSignalPhase> lens_phase(std::wstring_view value) {
    const auto key=reg::NormalizeCatalogueKey(value);
    if(key==L"red"||key==L"wait")return JunctionSignalPhase::Wait;
    if(key==L"amber"||key==L"orange"||key==L"pause")return JunctionSignalPhase::Pause;
    if(key==L"green"||key==L"go")return JunctionSignalPhase::Go;
    return std::nullopt;
}
Point from(const reg::Float3& p) {return {p.x,p.y,p.z};}
Point light_origin(const reg::JunctionTrafficLight& light,Point bounds_center,bool mirrored) {
    const auto origin=reg::NormalizeCatalogueKey(light.lightOffsetOrigin);
    if(origin.empty()||origin==L"model_bounds_center") {
        if(light.lightModelCenter) {
            auto point=from(*light.lightModelCenter);
            if(mirrored)point.x=-point.x;
            return point;
        }
        return bounds_center;
    }
    if(origin==L"model_origin")return {};
    throw std::runtime_error("Junction light offset origin is unsupported.");
}
}


RoadJunctionControls prepare_road_junction_controls(std::span<const managed::ManagedSegmentSnapshot> segments,
    const managed::ManagedJunctionNetwork& network,std::span<const render::road_markings::Decal> markings,
    const reg::InfrastructureRegistry& registry,const RoadJunctionMeshResolver& resolve,bool catalogue_overview) {
    const auto catalogue=registry.CatalogueAssets();
    const auto* selected=catalogue?catalogue->Junctions():nullptr;
    if(!selected)throw std::runtime_error("Selected junction catalogue set is unavailable.");
    namespace traffic=wo_infrastructure::traffic;
    // The catalogue fixture shows each assembly at one practical placement.
    // Use independent renderer inputs so inspection never defines a game policy.
    auto priority_fixture=managed::ManagedJunctionNetwork{};
    if(catalogue_overview) {
        priority_fixture=network;
        for(auto& junction:priority_fixture.junctions) {
            junction.controls.signalsEnabled=false;
            junction.controls.phases.clear();
            for(auto& control:junction.controls.incoming) {
                if(control.signalGroup==0) {
                    const auto arm=std::find_if(junction.approaches.begin(),junction.approaches.end(),
                        [&](const auto& approach){return approach.id==control.approach;});
                    if(arm!=junction.approaches.end())control.priority=arm->segmentId==preview_cross_left_road_id?
                        traffic::PriorityRule::Priority:traffic::PriorityRule::Yield;
                }
                control.signalGroup=0;
            }
        }
    }
    const auto& priority_network=catalogue_overview?priority_fixture:network;
    const bool needs_signals=std::any_of(network.junctions.begin(),network.junctions.end(),[](const auto& junction) {
        return junction.controls.signalsEnabled&&!managed::IsManagedRoadConnection(junction);
    });
    const bool needs_priority=std::any_of(priority_network.junctions.begin(),priority_network.junctions.end(),[](const auto& junction) {
        return !junction.controls.signalsEnabled&&!junction.controls.incoming.empty()&&!managed::IsManagedRoadConnection(junction);
    });
    RoadJunctionControls output;
    if(needs_priority) {
        if(!selected->priorityMain||!selected->priorityGiveway||!selected->priorityMain->pole||
            !selected->priorityMain->sign||!selected->priorityGiveway->pole||!selected->priorityGiveway->sign)
            throw std::runtime_error("Selected junction priority assemblies are incomplete.");
        render::junction_priority_visuals::Assets assets;
        assets.priorityMesh=selected->priorityMain->sign;assets.giveWayMesh=selected->priorityGiveway->sign;
        assets.sharkTeethMaterial=selected->junctionMarkings.giveWay;
        render::junction_priority_visuals::Output priority;
        if(!render::junction_priority_visuals::Build(segments,priority_network,markings,assets,priority,&network))
            throw std::runtime_error("Production junction priority placement failed.");
        output.priority_markings=std::move(priority.markings);
        for(const auto& sign:priority.signs) {
            const auto& assembly=sign.priority==wo_infrastructure::traffic::PriorityRule::Yield?
                *selected->priorityGiveway:*selected->priorityMain;
            const float yaw=std::atan2(sign.forward.x,sign.forward.z)+sign.additionalYawDegrees*radians;
            const auto id="road_junction_"+std::to_string(sign.junction)+"_priority_"+std::to_string(sign.approach);
            const std::string element=catalogue_overview?
                (sign.priority==traffic::PriorityRule::Yield?"priority_giveway":"priority_main"):"";
            output.models.push_back({id+"_pole",assembly.pole,-1,sign.position,{0,yaw/radians,0},sign.scale,element});
            output.models.push_back({id+"_sign",assembly.sign,-1,
                add(sign.position,rotate_yaw(multiply(from(assembly.offset),sign.scale),yaw)),
                world_rotation(from(assembly.rotationDegrees),yaw),sign.scale,element,true});
        }
    }
    if(needs_signals) {
        if(!selected->trafficLight||!selected->trafficLight->pole||!selected->trafficLight->light)
            throw std::runtime_error("Selected junction signal assembly is incomplete.");
        const auto& light=*selected->trafficLight;
        const auto pole_source=resolve(light.pole),head_source=resolve(light.light);
        render::junction_signals::Assets assets;
        assets.pole=light.pole;assets.head=light.light;assets.glow=light.glow;
        assets.poleParts=read_road_junction_mesh_parts(pole_source.path,pole_source.mirror_x);
        const auto head_parts=read_road_junction_mesh_parts(head_source.path,head_source.mirror_x);
        if(head_parts.size()!=1)throw std::runtime_error("Junction signal head requires exactly one geometric part.");
        assets.headMinimum=head_parts[0].minimum;assets.headMaximum=head_parts[0].maximum;
        Point center{(assets.headMinimum.x+assets.headMaximum.x)*.5f,
            (assets.headMinimum.y+assets.headMaximum.y)*.5f,(assets.headMinimum.z+assets.headMaximum.z)*.5f};
        const auto origin=light_origin(light,center,head_source.mirror_x);
        // The placement solver needs three texture handles. Legacy designs
        // may omit a phase; use a placeholder handle for placement only.
        const auto fallback=std::find_if(light.lights.begin(),light.lights.end(),
            [](const auto& point){return point.emissive!=nullptr;});
        if(fallback==light.lights.end())throw std::runtime_error("Junction has no emissive signal lamps.");
        constexpr std::array phases{JunctionSignalPhase::Wait,JunctionSignalPhase::Pause,JunctionSignalPhase::Go};
        for(unsigned index=0;index<phases.size();++index) {
            auto found=std::find_if(light.lights.begin(),light.lights.end(),[&](const auto& point) {
                return lens_phase(point.light)==phases[index]&&(point.face.empty()||reg::NormalizeCatalogueKey(point.face)==L"front");
            });
            if(found==light.lights.end())found=std::find_if(light.lights.begin(),light.lights.end(),
                [&](const auto& point){return lens_phase(point.light)==phases[index];});
            if(found==light.lights.end()||!found->emissive)found=fallback;
            auto offset=from(found->offset);if(head_source.mirror_x)offset.x=-offset.x;
            // Production Build takes offsets from the bounds centre.
            assets.lights[index]={origin.x+offset.x-center.x,origin.y+offset.y-center.y,origin.z+offset.z-center.z};
            if(index==0)assets.red=found->emissive;else if(index==1)assets.amber=found->emissive;else assets.green=found->emissive;
        }
        std::vector<render::junction_signals::Instance> signals;
        if(!render::junction_signals::Build(segments,network,markings,assets,signals))
            throw std::runtime_error("Production junction signal placement failed.");
        std::map<std::pair<std::uint64_t,std::uint64_t>,unsigned> counters;
        for(const auto& signal:signals) {
            const auto index=counters[{signal.junction,signal.segment}]++;
            const auto id="road_junction_"+std::to_string(signal.junction)+"_signal_"+
                std::to_string(signal.segment)+"_"+std::to_string(index);
            const float yaw=std::atan2(signal.forward.x,signal.forward.z);
            // The near (negative Z) assembly is the representative for the
            // signal family. Group its mast parts with the matching head.
            const std::string element=catalogue_overview&&signal.position.z<0?"traffic_light":"";
            output.models.push_back({id,signal.mesh,signal.part,signal.position,{0,yaw/radians,0},signal.scale,
                element,signal.mesh==assets.head});
            if(signal.group&&signal.glow>0) {
                const auto active_phase=signal.segment==preview_main_road_id?JunctionSignalPhase::Go:JunctionSignalPhase::Wait;
                unsigned lens_index{};
                for(const auto& point:light.lights) {
                    const auto phase=lens_phase(point.light);
                    if(!phase||!point.emissive||(!catalogue_overview&&phase!=active_phase))continue;
                    auto offset=from(point.offset);if(head_source.mirror_x)offset.x=-offset.x;
                    auto forward=rotate_xyz({0,0,1},from(point.rotationDegrees));
                    if(head_source.mirror_x)forward.x=-forward.x;
                    const auto color=*phase==JunctionSignalPhase::Go?"_green_":*phase==JunctionSignalPhase::Pause?"_amber_":"_red_";
                    RoadJunctionControlGlow glow{id+color+std::to_string(lens_index++),point.emissive,
                        add(signal.position,rotate_yaw(add(origin,offset),yaw)),rotate_yaw(forward,yaw),signal.glow};
                    if(catalogue_overview)glow.preview_lens=JunctionSignalLens{
                        {JunctionSignalElement::TrafficLight,JunctionSignalFamily::Vehicle,*phase},*phase==active_phase};
                    output.glows.push_back(std::move(glow));
                }
            }
        }
    }
    return output;
}

RoadJunctionControls prepare_road_pedestrian_signals(const reg::JunctionPedestrianCrossing& crossing,
    const reg::RoadDefinitionData& road,const wo_infrastructure::builder::geometry_probe::RoadGeometryProbeBatch& geometry,
    float crossing_station,float crossing_width,const RoadJunctionMeshResolver& resolve) {
    namespace constants=wo_infrastructure::builder::builder_core::constants;
    namespace probe=wo_infrastructure::builder::geometry_probe;
    const auto upstream=constants::RequireFloat(constants::Key::ROAD_SIGNAL_UPSTREAM_OF_CROSSING,"catalogue pedestrian preview");
    const auto edge_offset=constants::RequireFloat(constants::Key::ROAD_SIGNAL_POLE_EDGE_OFFSET,"catalogue pedestrian preview");
    if(!upstream||!edge_offset)throw std::runtime_error("Pedestrian signal placement constants are unavailable.");
    const auto head_source=resolve(crossing.light);
    const auto parts=read_road_junction_mesh_parts(head_source.path,head_source.mirror_x);
    if(parts.empty())throw std::runtime_error("Pedestrian signal head has no geometric part.");
    auto minimum=parts.front().minimum,maximum=parts.front().maximum;
    for(const auto& part:parts) {
        minimum={std::min(minimum.x,part.minimum.x),std::min(minimum.y,part.minimum.y),std::min(minimum.z,part.minimum.z)};
        maximum={std::max(maximum.x,part.maximum.x),std::max(maximum.y,part.maximum.y),std::max(maximum.z,part.maximum.z)};
    }
    const auto origin=light_origin(crossing,multiply(add(minimum,maximum),{.5f,.5f,.5f}),head_source.mirror_x);
    RoadJunctionControls output;
    for(float side:{-1.f,1.f}) {
        const probe::RoadProbeLayer* edge_lane=nullptr;
        const probe::RoadProbeLayer* front_lane=nullptr;
        float edge=-1e30f;
        for(const auto& layer:geometry.layers) {
            if(layer.kind!=probe::RoadProbeLayerKind::LaneSurface||layer.sourceIndex>=road.layout.lanes.size())continue;
            const auto& lane=road.layout.lanes[layer.sourceIndex];
            const auto direction=reg::LaneTravelDirection(lane);
            if(std::find(lane.supports.begin(),lane.supports.end(),L"ROAD_VEHICLES")==lane.supports.end()||
                (direction!=reg::LaneDirection::AToB&&direction!=reg::LaneDirection::BToA))continue;
            const float outer=side*layer.centerOffsetMeters+layer.widthMeters*.5f;
            if(outer>edge){edge=outer;edge_lane=&layer;}
            if(!front_lane||side*layer.centerOffsetMeters>side*front_lane->centerOffsetMeters)front_lane=&layer;
        }
        if(!edge_lane||!front_lane)throw std::runtime_error("Pedestrian signal placement requires a traffic lane.");
        const bool faces_positive=reg::LaneTravelDirection(road.layout.lanes[front_lane->sourceIndex])==reg::LaneDirection::BToA;
        const float yaw=faces_positive?0.f:3.14159265358979323846f;
        const float station=crossing_width*.5f+*upstream;
        const Point base{side*(edge+*edge_offset+.65f),edge_lane->verticalOffsetMeters,
            crossing_station+(faces_positive?station:-station)};
        const auto id=std::string("road_junction_pedestrian_")+(side<0?"left":"right");
        // Frame one placed assembly; its partner remains part of the scene.
        const std::string element=side<0?"pedestrian_crossing":"";
        output.models.push_back({id+"_pole",crossing.pole,-1,base,{0,yaw/radians,0},{1,1,1},element});
        output.models.push_back({id+"_signal",crossing.light,-1,base,{0,yaw/radians,0},{1,1,1},element,true});
        for(std::size_t g=0;g<crossing.groups.size();++g) {
            const auto& group=crossing.groups[g];
            if(group.glow<=0)continue;
            for(const auto index:group.lights) {
                const auto& lens=crossing.lights.at(index);
                const auto phase=lens_phase(lens.light);
                if(!phase||!lens.emissive)continue;
                auto offset=from(lens.offset);
                auto forward=rotate_xyz({0,0,1},from(lens.rotationDegrees));
                if(head_source.mirror_x){offset.x=-offset.x;forward.x=-forward.x;}
                const float size=group.lensSize.value_or(group.glow);
                const auto family=g<2?JunctionSignalFamily::Vehicle:JunctionSignalFamily::Pedestrian;
                const auto active_phase=g<2?JunctionSignalPhase::Wait:JunctionSignalPhase::Go;
                output.glows.push_back({id+"_lens_"+std::to_string(index),lens.emissive,
                    add(base,rotate_yaw(add(origin,offset),yaw)),rotate_yaw(forward,yaw),size,
                    group.lensSize?group.glow:1.f,
                    JunctionSignalLens{{JunctionSignalElement::PedestrianCrossing,family,*phase},*phase==active_phase}});
            }
        }
    }
    return output;
}
} // namespace native_viewer
