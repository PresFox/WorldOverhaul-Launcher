#include "road_junction_controls.h"
#include "road_junction_topology.h"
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
bool red_phase(std::wstring_view value) {
    const auto key=reg::NormalizeCatalogueKey(value);
    return key==L"red"||key==L"wait";
}
bool phase(std::wstring_view value,unsigned index) {
    const auto key=reg::NormalizeCatalogueKey(value);
    return index==0?red_phase(key):index==1?(key==L"amber"||key==L"orange"||key==L"pause"):
        (key==L"green"||key==L"go");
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
    const reg::InfrastructureRegistry& registry,const RoadJunctionMeshResolver& resolve) {
    const auto catalogue=registry.CatalogueAssets();
    const auto* selected=catalogue?catalogue->Junctions():nullptr;
    if(!selected)throw std::runtime_error("Selected junction catalogue set is unavailable.");
    const bool needs_signals=std::any_of(network.junctions.begin(),network.junctions.end(),[](const auto& junction) {
        return junction.controls.signalsEnabled&&!managed::IsManagedRoadConnection(junction);
    });
    const bool needs_priority=std::any_of(network.junctions.begin(),network.junctions.end(),[](const auto& junction) {
        return !junction.controls.signalsEnabled&&!junction.controls.incoming.empty()&&!managed::IsManagedRoadConnection(junction);
    });
    RoadJunctionControls output;
    if(needs_priority) {
        if(!selected->priorityMain||!selected->priorityGiveway||!selected->priorityMain->pole||
            !selected->priorityMain->sign||!selected->priorityGiveway->pole||!selected->priorityGiveway->sign)
            throw std::runtime_error("Selected junction priority assemblies are incomplete.");
        render::junction_priority_visuals::Assets assets;
        assets.priorityMesh=selected->priorityMain->sign;assets.giveWayMesh=selected->priorityGiveway->sign;
        if(const auto* material=registry.FindRoadMarking(L"intersection_shark_teeth",0))assets.sharkTeethMaterial=material->material;
        render::junction_priority_visuals::Output priority;
        if(!render::junction_priority_visuals::Build(segments,network,markings,assets,priority,&network))
            throw std::runtime_error("Production junction priority placement failed.");
        output.priority_markings=std::move(priority.markings);
        for(const auto& sign:priority.signs) {
            const auto& assembly=sign.priority==wo_infrastructure::traffic::PriorityRule::Yield?
                *selected->priorityGiveway:*selected->priorityMain;
            const float yaw=std::atan2(sign.forward.x,sign.forward.z)+sign.additionalYawDegrees*radians;
            const auto id="road_junction_"+std::to_string(sign.junction)+"_priority_"+std::to_string(sign.approach);
            output.models.push_back({id+"_pole",assembly.pole,-1,sign.position,{0,yaw/radians,0},sign.scale});
            output.models.push_back({id+"_sign",assembly.sign,-1,
                add(sign.position,rotate_yaw(multiply(from(assembly.offset),sign.scale),yaw)),
                world_rotation(from(assembly.rotationDegrees),yaw),sign.scale});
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
        for(unsigned index=0;index<3;++index) {
            auto found=std::find_if(light.lights.begin(),light.lights.end(),[&](const auto& point) {
                return phase(point.light,index)&&(point.face.empty()||reg::NormalizeCatalogueKey(point.face)==L"front");
            });
            if(found==light.lights.end())found=std::find_if(light.lights.begin(),light.lights.end(),
                [&](const auto& point){return phase(point.light,index);});
            if(found==light.lights.end()||!found->emissive)
                throw std::runtime_error("Junction signal requires wait/red, pause/amber and go/green lamps.");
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
            output.models.push_back({id,signal.mesh,signal.part,signal.position,{0,yaw/radians,0},signal.scale});
            if(signal.group&&signal.glow>0) {
                const unsigned active_phase=signal.segment==preview_main_road_id?2u:0u;
                unsigned lens_index{};
                for(const auto& point:light.lights) {
                    if(!phase(point.light,active_phase)||!point.emissive)continue;
                    auto offset=from(point.offset);if(head_source.mirror_x)offset.x=-offset.x;
                    auto forward=rotate_xyz({0,0,1},from(point.rotationDegrees));
                    if(head_source.mirror_x)forward.x=-forward.x;
                    output.glows.push_back({id+(active_phase==2u?"_green_":"_red_")+std::to_string(lens_index++),point.emissive,
                        add(signal.position,rotate_yaw(add(origin,offset),yaw)),rotate_yaw(forward,yaw),signal.glow});
                }
            }
        }
    }
    return output;
}
} // namespace native_viewer
