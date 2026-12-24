#include "vehicle_motion.h"
#include "scene_file.h"
#include "scene_routes.h"
#include "billboard_layer.h"
#include "vehicle_script_status.h"
#include "vehicle_trainset.h"
#include "road_preview.h"
#include "preview_effects.h"
#include "preview_nmf_validation.h"
#include "preview_sound_curves.h"
#include "../InjectorUpdater/src/json.h"
#include <numbers>
#include <limits>

namespace native_viewer {
namespace {
using updater::Json;
using Vec=SceneVector;
using Matrix=std::array<float,16>;
std::string utf8(const std::filesystem::path& path) {
    const auto value=path.generic_u8string();
    return {value.begin(),value.end()};
}
double numeric(const Json& item,const char* key,double fallback) {
    const auto* field=item.find(key);
    if(!field)return fallback;
    const auto value=field->as_number();
    if(!std::isfinite(value)||std::abs(value)>1000000)
        throw std::invalid_argument(std::string("Invalid motion value for ")+key);
    return value;
}
float cargo_fill(const Json& item,const std::string& resource) {
    const double fill=numeric(item,"fill",1);
    if(fill<0||fill>1)throw std::invalid_argument("Cargo fill must be from 0 to 1");
    if(!valid_cargo_resource(resource)&&!(resource.empty()&&!item.has("cargo")&&fill==0))
        throw std::invalid_argument("Specify a resource name for cargo");
    return float(fill);
}
Json coordinates(Vec v) {
    auto j=Json::Object();
    j.set("x",Json::Number(v.x));j.set("y",Json::Number(v.y));j.set("z",Json::Number(v.z));
    return j;
}
const char* phase_name(VehicleMotionPhase phase) {
    switch(phase){
        case VehicleMotionPhase::Accelerating:return "accelerating";
        case VehicleMotionPhase::Cruising:return "cruising";
        case VehicleMotionPhase::Braking:return "braking";
        default:return "stopped";
    }
}
// C3D row-vector convention. The same transform places the vehicle body,
// its animated overlay and the emitter at the time each particle was born.
Matrix frame(const VehicleMotionPose& pose) {
    const auto p=pose.position;
    const float sy=std::sin(pose.rotation.y),cy=std::cos(pose.rotation.y);
    const float sx=std::sin(pose.rotation.x),cx=std::cos(pose.rotation.x);
    return {cy,0,-sy,0, sy*sx,cx,cy*sx,0, sy*cx,-sx,cy*cx,0, p.x,p.y,p.z,1};
}
Vec place(const Matrix& m,Vec p) {
    return {m[12]+p.x*m[0]+p.y*m[4]+p.z*m[8],m[13]+p.x*m[1]+p.y*m[5]+p.z*m[9],
            m[14]+p.x*m[2]+p.y*m[6]+p.z*m[10]};
}
Matrix compose(const Matrix& local,const Matrix& parent) {
    Matrix world{};
    for(unsigned row=0;row<4;++row)for(unsigned col=0;col<4;++col)
        for(unsigned k=0;k<4;++k)world[4*row+col]+=local[4*row+k]*parent[4*k+col];
    return world;
}
VehicleMotionPose body_pose(const VehicleMotionPath* route,const VehicleMotionSettings& settings,
                            const MotionPlacement& placement,double seconds,const TrafficFlow* flow=nullptr,std::size_t index=0) {
    VehicleMotionPose pose;
    const auto front=placement.axis_front,back=placement.axis_back;
    if(flow) {
        auto sample=flow->sample(index,seconds);
        const auto previous=flow->sample(index,std::max(0.,seconds-.1));
        auto phase=sample.speed<.001?VehicleMotionPhase::Stopped:sample.speed<previous.speed-.001?VehicleMotionPhase::Braking:
            sample.speed>previous.speed+.001?VehicleMotionPhase::Accelerating:VehicleMotionPhase::Cruising;
        pose=route->pose_at(sample.distance-placement.behind,sample.speed,phase);
    }
    else if(route)pose=route->sample(seconds,placement.behind);
    else {
        const double centre=(settings.rear_allowance-settings.front_allowance)/2;
        pose.position={0,preview_ground_elevation,float(centre-placement.behind)};
        pose.speed_kmh=settings.speed_kmh;
        if(pose.speed_kmh>0)pose.phase=VehicleMotionPhase::Cruising;
    }
    if(route&&front+back>.01f){
        const auto& path=*route;
        const auto a=path.point_at(pose.distance-back),b=path.point_at(pose.distance+front);
        const float dx=b.x-a.x,dy=b.y-a.y,dz=b.z-a.z;
        if(std::hypot(dx,dz)>.001f)
            pose.rotation={-std::atan2(dy,std::hypot(dx,dz)),std::atan2(dx,dz),0};
    }
    if(placement.reversed){
        pose.rotation.x=-pose.rotation.x;
        pose.rotation.y+=std::numbers::pi_v<float>;
    }
    if(placement.origin_offset)pose.position=place(frame(pose),{0,0,placement.origin_offset});
    return pose;
}
}

updater::Json motion_route_list(std::span<const PreviewRoute> routes) {
    auto list=Json::Array();
    for(const auto& route:routes){
        if(route.points.size()<2)continue;
        auto item=Json::Object();
        const auto point=[](const auto& p){return coordinates({p[0],p[1],p[2]});};
        item.set("id",Json::String(route.id));
        if(route.railway)item.set("kind",Json::String(*route.railway?"railway":"road"));
        if(!route.stops.empty())item.set("stop",Json::String(std::ranges::min_element(route.stops,{},&PreviewStop::distance)->id));
        if(!route.turns.empty())item.set("turn",Json::String(route.turns.front().left?"left":"right"));
        item.set("start",point(route.points.front()));
        item.set("end",point(route.points.back()));
        list.push(std::move(item));
    }
    return list;
}

VehicleMotion::VehicleMotion(const Json& request,const std::filesystem::path& media,
                             std::span<const PreviewRoute> routes,bool rail_scene,bool in_place) {
    const auto flag=[&](const char* key,bool fallback){
        const auto* field=request.find(key);return field?field->as_bool():fallback;
    };
    const auto script=std::filesystem::absolute(std::filesystem::u8path(request.string_at("vehicleScript")));
    add_body(script,media,0,false);
    rail_=lead().kind==VehicleMotionKind::RailLocomotive||lead().kind==VehicleMotionKind::RailWagon;
    if(!in_place&&lead().kind!=VehicleMotionKind::RailLocomotive&&lead().kind!=VehicleMotionKind::Road)
        throw std::invalid_argument("Select a locomotive or a road vehicle for motion");
    std::vector<Vec> points;
    if(in_place){
        if(request.has("path")||request.has("route"))
            throw std::invalid_argument("Use setVehicleMotion to follow a path or route");
        route_="inPlace";
    }else if(const auto* values=request.find("path")){
        if(request.find("route")||!values->is_array()||values->items().size()>4096)
            throw std::invalid_argument("Provide a route ID or up to 4096 world-space path points");
        for(const auto& value:values->items()){
            if(!value.find("x")||!value.find("y")||!value.find("z"))
                throw std::invalid_argument("Each motion path point requires x, y and z");
            points.push_back({float(numeric(value,"x",0)),float(numeric(value,"y",0)),float(numeric(value,"z",0))});
        }
        route_="path";
    }else{
        if(routes.empty())throw std::invalid_argument("Load a road or rail with a usable lane or supply a motion path");
        const auto matches=[&](const PreviewRoute& route){return route.railway.value_or(rail_scene)==rail_;};
        auto first=std::ranges::find_if(routes,matches);
        if(first==routes.end())throw std::invalid_argument("The vehicle type does not match this route");
        auto journey=find_scene_route(routes,request.has("route")?request.string_at("route"):first->id,
                                      request.has("destination")?request.string_at("destination"):"");
        if(!matches(journey))throw std::invalid_argument("The vehicle type does not match this route");
        if(journey.railway&&flag("reverse",false))throw std::invalid_argument("Select the opposite scene route for reverse travel");
        route_=journey.id;
        turns_=std::move(journey.turns);
        for(const auto& p:journey.points)points.push_back({p[0],p[1],p[2]});
        // Keep the entire front of the consist on the approach side. The
        // normal motion solver reserves the vehicle nose at the end of a path.
        if(!journey.stops.empty()) {
            const auto& stop=*std::ranges::min_element(journey.stops,{},&PreviewStop::distance);
            stop_=stop.id;
            double remaining=stop.distance;
            if(!(remaining>0))throw std::invalid_argument("No room to stop before "+stop_);
            for(size_t i=1;i<points.size();++i) {
                const auto a=points[i-1],b=points[i];
                const auto length=std::hypot(b.x-a.x,b.y-a.y,b.z-a.z);
                if(remaining<=length&&length>0) {
                    float t=float(remaining/length);
                    points[i]={std::lerp(a.x,b.x,t),std::lerp(a.y,b.y,t),std::lerp(a.z,b.z,t)};
                    points.resize(i+1);
                    break;
                }
                remaining-=length;
            }
        }
    }
    const double gap=numeric(request,"gap",0);
    if(gap<0||gap>25)throw std::invalid_argument("Coupler gap must be between 0 and 25 metres");
    if(request.has("cargo")||request.has("fill")){
        if(request.has("cargo"))cargo_=request.string_at("cargo");
        fill_=cargo_fill(request,cargo_);
    }
    if(const auto* cars=request.find("wagons")){
        if(!rail_||!cars->is_array()||cars->items().size()>31)
            throw std::invalid_argument("A train can have up to 31 trailing wagon scripts");
        unsigned remaining=31;
        for(const auto& item:cars->items()){
            // String entries keep their original meaning. An object can override just
            // the fill, or name a new resource (full unless specified otherwise).
            const bool grouped=item.is_object();
            const auto copies=grouped?numeric(item,"count",1):1;
            if(copies<1||copies>remaining||std::floor(copies)!=copies)
                throw std::invalid_argument("Wagon count must be a positive integer, up to 31 wagons per train");
            remaining-=unsigned(copies);
            const auto file=std::filesystem::u8path(grouped?item.string_at("script"):item.as_string());
            const bool custom=grouped&&(item.has("cargo")||item.has("fill"));
            const auto resource=grouped&&item.has("cargo")?item.string_at("cargo"):cargo_;
            const float fill=custom?cargo_fill(item,resource):fill_;
            for(unsigned n=0;n<unsigned(copies);++n){
                const auto index=bodies_.size(); // add_body can also append a joint
                add_body(file,media,gap,false,true);
                if(custom){
                    bodies_[index].cargo_resource=resource;
                    bodies_[index].cargo_fill=fill;
                }
            }
        }
    }else if(!lead().members.empty()){
        // Some definitions explicitly place the lead itself as the reversed tail.
        // Resolve just this list, even if a member is itself a trainset head.
        if(!rail_||lead().members.size()>31)throw std::invalid_argument("Invalid trainset type or length");
        for(const auto& member:lead().members)
            add_body(resolve_train_member(script,media,member.reference),media,gap,member.reverse);
    }
    settings_.front_allowance=bodies_.front().front;
    settings_.rear_allowance=bodies_.back().behind+bodies_.back().rear;
    settings_.speed_kmh=numeric(request,"speedKmh",in_place?0:lead().speed_kmh.value_or(40));
    if(settings_.speed_kmh<0||(!in_place&&settings_.speed_kmh==0)||settings_.speed_kmh>1500)
        throw std::invalid_argument("Vehicle motion speed must be positive and at most 1500 km/h");
    settings_.acceleration_mps2=numeric(request,"acceleration",0);
    settings_.braking_mps2=numeric(request,"braking",0);
    settings_.reverse=flag("reverse",false);
    settings_.repeat=flag("repeat",false);
    if(!stop_.empty()) {
        settings_.repeat=false;
        if(!settings_.braking_mps2)settings_.braking_mps2=rail_?.9:3.;
    }
    if(!in_place){
        for(const auto& body:bodies_)if(body.behind<0||body.behind>settings_.rear_allowance)
            throw std::invalid_argument("Vehicle attachment falls outside the motion path allowances");
        path_=std::make_shared<VehicleMotionPath>(points,settings_);
    }
    add_cargo(media);
    particles_=flag("particles",true);
    if(flag("animation",true)){
        if(request.has("animationRole")){
            animation_role_=request.string_at("animationRole");
            if(!lead().animations.contains(animation_role_))
                throw std::invalid_argument("No vehicle animation for "+animation_role_);
        }else if(lead().animations.contains("movement"))animation_role_="movement";
        else if(in_place&&lead().animations.contains("landingGear"))animation_role_="landingGear";
        else if(in_place&&!cargo_.empty()&&lead().animations.contains("loading")&&
                std::ranges::any_of(lead().cargo,[](const auto& slot){return !slot.bone.empty();}))
            animation_role_="loading";
    }
    profile_=read_preview_sound_profile(script,media);
    diagnostics_.insert(diagnostics_.end(),profile_.diagnostics.begin(),profile_.diagnostics.end());
    const auto role=request.find("soundRole")?request.string_at("soundRole"):"auto";
    select_sound(flag("sound",true)?role:"off",float(numeric(request,"volume",.15)));
}

std::unique_ptr<VehicleMotion> VehicleMotion::traffic(std::span<const SceneVehicle> users,
    const std::filesystem::path& media,std::span<const PreviewRoute> routes,bool mute) {
    if(users.empty())return {};
    std::vector<TrafficLaneUser> drivers;
    std::unique_ptr<VehicleMotion> group;
    for(const auto& user:users)try {
        auto options=Json::Object();
        options.set("vehicleScript",Json::String(utf8(user.script)));
        options.set("route",Json::String(user.from));
        if(!user.to.empty())options.set("destination",Json::String(user.to));
        options.set("speedKmh",Json::Number(user.speed));
        options.set("gap",Json::Number(user.gap));
        options.set("acceleration",Json::Number(user.acceleration));
        options.set("braking",Json::Number(user.braking));
        if(user.cargo)options.set("cargo",Json::String(*user.cargo));
        if(user.fill)options.set("fill",Json::Number(*user.fill));
        if(!user.wagons.empty()) {
            auto wagons=Json::Array();
            for(const auto& wagon:user.wagons){
                auto item=Json::Object();
                item.set("script",Json::String(utf8(wagon.script)));
                item.set("count",Json::Integer(wagon.count));
                if(wagon.cargo)item.set("cargo",Json::String(*wagon.cargo));
                if(wagon.fill)item.set("fill",Json::Number(*wagon.fill));
                wagons.push(std::move(item));
            }
            options.set("wagons",std::move(wagons));
        }
        options.set("soundRole",Json::String(user.sound_role));
        options.set("volume",Json::Number(user.volume));
        options.set("animation",Json::Bool(user.animation));
        options.set("particles",Json::Bool(user.particles));
        auto motion=std::make_unique<VehicleMotion>(options,media,routes,false);
        const auto& cfg=motion->settings_;
        motion->id_=user.id;
        motion->mute_live_=mute;
        motion->user_index_=drivers.size();
        drivers.push_back({user.id,motion->path_,cfg.front_allowance,cfg.rear_allowance,
                           cfg.speed_kmh/3.6,cfg.acceleration_mps2,cfg.braking_mps2,user.offset,motion->rail_});
        if(!group)group=std::move(motion);
        else group->others_.push_back(std::move(motion));
    }catch(const std::exception& e){throw std::invalid_argument(user.id+": "+e.what());}
    group->flow_=std::make_shared<TrafficFlow>(std::move(drivers));
    for(auto& actor:group->others_)actor->flow_=group->flow_;
    return group;
}

void VehicleMotion::indicators(std::vector<BillboardState>& lights) const {
    if(flashing_)for(const auto& lamp:lead().blinkers) {
        if(lamp.x*indicator_<=0||(lamp.trailer&&!lead().joint))continue;
        const auto& body=bodies_.at(lamp.trailer?1:0);
        float z=lamp.z;
        // Stock head and tail light centres can be recessed behind a bumper.
        // Keep authored indicators exact. Only bring derived glows to the lens face.
        if(lamp.derived) {
            const auto face=lamp.phase==0?body.front+.04:-body.rear-.04;
            z+=static_cast<float>(std::clamp(face-z,-.45,.45));
        }
        BillboardState b;
        b.id="indicator-"+std::to_string(lights.size());
        b.style=BillboardStyle::LampGlow;
        b.color={1,.38f,0,1};b.width=b.height=.9f;b.strength=2.f;b.pickable=false;
        b.position=place(frame(body.pose),{lamp.x,lamp.y,z});
        lights.push_back(std::move(b));
    }
    for(const auto& other:others_)other->indicators(lights);
}

VehicleMotion& VehicleMotion::actor(std::string_view id) {
    if(id.empty()||id_==id)return *this;
    for(auto& actor:others_)if(actor->id_==id)return *actor;
    throw std::invalid_argument("Unknown scene vehicle: "+std::string(id));
}

Json VehicleMotion::traffic_status(const PreviewEffects& effects,const PreviewTime& time) const {
    auto actors=Json::Array();
    const auto append=[&](const VehicleMotion& actor) {
        auto item=Json::Object();
        const auto& pose=actor.bodies_.front().pose;
        item.set("id",Json::String(actor.id_));
        item.set("route",Json::String(actor.route_));
        item.set("position",coordinates(pose.position));
        item.set("rotation",coordinates(pose.rotation));
        item.set("velocity",coordinates(pose.velocity));
        const auto body_count=std::ranges::count_if(actor.bodies_,
            [](const MotionBody& body){return static_cast<bool>(body.definition);});
        item.set("bodyCount",Json::Integer(body_count));
        item.set("loadCount",Json::Integer(std::ranges::count_if(actor.bodies_,
            [](const MotionBody& body){return body.cargo_transform.has_value();})));
        item.set("distance",Json::Number(pose.distance));
        if(actor.flow_)item.set("duration",Json::Number(actor.flow_->duration(actor.user_index_)));
        item.set("front",Json::Number(actor.settings_.front_allowance));
        item.set("rear",Json::Number(actor.settings_.rear_allowance));
        item.set("phase",Json::String(phase_name(pose.phase)));
        item.set("speedKmh",Json::Number(pose.speed_kmh));
        item.set("waitingFor",Json::String(actor.waiting_for_));
        item.set("indicator",Json::String(actor.indicator_<0?"left":actor.indicator_>0?"right":""));
        item.set("flashing",Json::Bool(actor.flashing_));
        item.set("soundRole",Json::String(actor.active_role_));
        item.set("gain",Json::Number(actor.gain_));
        item.set("animationRole",Json::String(actor.animation_role_));
        item.set("effects",effects.vehicle(actor.user_index_).status(time));
        auto warnings=Json::Array();
        for(const auto& message:actor.diagnostics_)warnings.push(Json::String(message));
        item.set("diagnostics",std::move(warnings));
        actors.push(std::move(item));
    };
    append(*this);
    for(const auto& other:others_)append(*other);
    return actors;
}

void VehicleMotion::select_sound(const std::string& role,std::optional<float> volume) {
    if(volume&&(!std::isfinite(*volume)||*volume<0||*volume>1))
        throw std::invalid_argument("Motion volume must be from 0 to 1");
    const auto available=[&](const std::string& key){
        const auto it=profile_.events.find(key);
        return it!=profile_.events.end()&&!it->second.empty();
    };
    auto selected=role;
    if(role=="auto"){
        selected=available("sound_engine")?"sound_engine":rail_?"sound_underlay_rail":"sound_underlay_asphalt";
        if(!available(selected)){
            diagnostics_.push_back("No engine or rolling sound in this vehicle profile");
            selected="off";
        }
    }else if(role!="off"&&!available(role)){
        throw std::invalid_argument("Vehicle has no sound for "+role);
    }
    automatic_=role=="auto";
    live_failed_=false;
    film_voice_.reset();
    role_=std::move(selected);
    sound_=role_!="off";
    if(volume)volume_=*volume;
    active_role_.clear();
    pitch_=1;gain_=0;
}

namespace {
MotionBody mesh_body(const std::filesystem::path& model,const std::filesystem::path& material){
    auto parts=read_preview_nmf_parts(model);
    if(parts.empty()||parts.size()>512)throw std::invalid_argument("Invalid vehicle mesh part count");
    MotionBody body;
    body.model=utf8(model);body.material=utf8(material);
    body.names.reserve(parts.size());
    body.front=body.rear=-std::numeric_limits<double>::infinity();
    for(auto& part:parts){
        body.names.push_back(std::move(part.name));
        const ModelBounds bounds{{-part.maximum.x,part.minimum.y,part.minimum.z},
                                 {-part.minimum.x,part.maximum.y,part.maximum.z}};
        body.parts.push_back({part.index,body.names.back(),bounds});
        body.front=std::max(body.front,double(bounds.maximum.z));
        body.rear=std::max(body.rear,-double(bounds.minimum.z));
        const auto& name=body.names.back();
        body.articulated|=name.starts_with("tire")||preview_running_gear_detail::chassis(name);
    }
    return body;
}
}

void VehicleMotion::add_body(const std::filesystem::path& file,const std::filesystem::path& media,
                             double gap,bool reversed,bool manual) {
    auto parsed=std::make_unique<VehicleMotionScript>(read_vehicle_motion_script(file,media));
    const auto& script=*parsed;
    if(script.kind==VehicleMotionKind::Unsupported||script.mesh_path.empty()||script.material_path.empty())
        throw std::invalid_argument(script.diagnostics.empty()?"Invalid vehicle definition":script.diagnostics.front());
    if(!bodies_.empty()&&script.kind!=VehicleMotionKind::RailWagon&&
       (manual||script.kind!=VehicleMotionKind::RailLocomotive))
        throw std::invalid_argument("Invalid rail member: "+utf8(file));
    diagnostics_.insert(diagnostics_.end(),script.diagnostics.begin(),script.diagnostics.end());
    auto body=mesh_body(script.mesh_path,script.material_path);
    body.source=utf8(std::filesystem::absolute(file));
    body.definition=std::move(parsed);
    body.reversed=reversed;
    const auto rear=body.rear;
    body.front+=script.train.forward_bbox_correction.value_or(0);
    body.rear-=script.train.backward_bbox_correction.value_or(0);
    if(body.front+body.rear<=0)throw std::invalid_argument("Vehicle coupling positions are invalid");
    // Some steam tenders share the locomotive's mesh origin. Sample the
    // centre of their signed coupler interval, then recover the model datum.
    if(body.front<0||body.rear<0){
        body.origin_offset=float((body.rear-body.front)/2);
        body.front=body.rear=(body.front+body.rear)/2;
    }
    body.axis_front=std::abs(script.train.forward_axis_distance.value_or(float(body.front*.6)));
    body.axis_back=std::abs(script.train.backward_axis_distance.value_or(float(body.rear*.6)));
    if(reversed){
        std::swap(body.front,body.rear);
        std::swap(body.axis_front,body.axis_back);
    }
    if(!bodies_.empty())body.behind=bodies_.back().behind+bodies_.back().rear+gap+body.front;
    bodies_.push_back(std::move(body));
    if(script.joint){
        auto trailer=mesh_body(script.joint->mesh_path,script.material_path);
        trailer.parent=bodies_.size()-1;
        // Straight joint datum = body.min.z + authored overlap - joint.max.z.
        trailer.behind=bodies_.back().behind+rear+trailer.front-script.joint->offset;
        trailer.axis_front=float(trailer.front);
        trailer.axis_back=float(trailer.rear);
        bodies_.push_back(std::move(trailer));
    }
}

void VehicleMotion::add_cargo(const std::filesystem::path& media) {
    const auto root=media/"resources";
    const auto count=bodies_.size();
    bool overrides=false;
    for(std::size_t i=0;i<count;++i){
        const auto* def=bodies_[i].definition.get();
        if(!def)continue;
        const bool custom=!bodies_[i].cargo_resource.empty();
        overrides|=custom;
        // Copy before appending cargo bodies, which may reallocate the vector.
        const auto resource=custom?bodies_[i].cargo_resource:cargo_;
        const float fill=custom?bodies_[i].cargo_fill:fill_;
        if(resource.empty()||!fill)continue;
        if(!def->allowed_resources.empty()&&
           std::ranges::find(def->allowed_resources,resource)==def->allowed_resources.end()){
            if(custom)throw std::invalid_argument(bodies_[i].source+" does not allow "+resource);
            continue;
        }
        if(def->cargo.empty()&&!custom)continue;
        auto model=root/(resource+"_vehicle.nmf"),material=root/(resource+".mtl");
        if(resource=="waste")model=root/"waste_container.nmf";
        else if(!std::filesystem::is_regular_file(model))model=root/(resource+".nmf");
        else if(std::filesystem::is_regular_file(root/(resource+"_vehicle.mtl")))material=root/(resource+"_vehicle.mtl");
        if(!std::filesystem::is_regular_file(model)||!std::filesystem::is_regular_file(material))
            throw std::invalid_argument("No resource model and material for "+resource);
        const auto before=bodies_.size();
        for(const auto& slot:def->cargo){
            if(slot.vehicle)continue;
            if((!slot.bone.empty()&&i!=0)||(slot.joint&&!def->joint)){
                diagnostics_.push_back("Resource needs an unavailable attachment: "+(slot.joint?"joint":slot.bone));
                continue;
            }
            if(bodies_.size()-count>=256)throw std::invalid_argument("Too many visible loads");
            const auto lerp=[&](const auto& a,const auto& b){
                return Vec{std::lerp(a[0],b[0],fill),std::lerp(a[1],b[1],fill),std::lerp(a[2],b[2],fill)};
            };
            const auto scale=lerp(slot.min_scale,slot.max_scale);
            if(!scale.x||!scale.y||!scale.z)continue;
            VehicleMotionPose local;
            local.position=lerp(slot.min_position,slot.max_position);
            local.rotation={slot.rotation[0],slot.rotation[1],0};
            const float c=std::cos(slot.rotation[2]),s=std::sin(slot.rotation[2]);
            // Cargo meshes are mirrored at load. Keep the authored translation.
            // C3D applies scale, roll, pitch, yaw, translation, then the parent.
            Matrix roll{scale.x*c,scale.x*s,0,0,-scale.y*s,scale.y*c,0,0,0,0,scale.z,0,0,0,0,1};
            auto body=mesh_body(model,material);
            body.articulated=false;
            body.parent=i+(slot.joint?1:0);
            body.behind=bodies_[body.parent].behind;
            body.cargo_bone=slot.bone;
            body.cargo_resource=resource;
            body.cargo_fill=fill;
            body.cargo_transform=compose(roll,frame(local));
            bodies_.push_back(std::move(body));
        }
        if(custom&&before==bodies_.size())
            throw std::invalid_argument("No drawable slots for "+resource+" on "+bodies_[i].source);
    }
    // An override can deliberately empty every wagon that would take the default load.
    if(fill_>0&&!overrides&&count==bodies_.size())throw std::invalid_argument("No drawable resource slots for "+cargo_);
}

void VehicleMotion::bind(PreviewEffects& effects) {
    effects.clear();
    // C3D resolves systems when it opens the effects file. Collect the whole
    // scene before binding any actor so later vehicles never invalidate earlier ones.
    std::vector<VehicleParticleFolder> folders;
    const auto collect=[&](const VehicleMotion& actor){
        if(!actor.particles_)return;
        for(const auto& body:actor.bodies_){
            if(!body.definition||body.definition->particles.empty())continue;
            for(const auto& folder:body.definition->particle_folders)
                if(std::ranges::find(folders,folder)==folders.end())folders.push_back(folder);
        }
    };
    collect(*this);
    for(const auto& actor:others_)collect(*actor);
    if(!folders.empty())try { effects.particle_folders(std::move(folders),diagnostics_); }
    catch(const std::exception& e){diagnostics_.push_back(e.what());}
    bind_actor(effects);
    for(auto& actor:others_)actor->bind_actor(effects.add_vehicle());
}

void VehicleMotion::bind_actor(PreviewEffects& effects) {
    if(!animation_role_.empty()){
        const auto& clip=lead().animations.at(animation_role_);
        try {
            const auto pose=body_pose(path_.get(),settings_,bodies_.front(),0,flow_.get(),user_index_);
            const auto offset=place(frame(pose),{0,0,clip.offset_forward-clip.offset_backward});
            clip_bounds_=effects.load({utf8(clip.mesh_path),bodies_.front().material,
                                       utf8(clip.clip_path),offset,pose.rotation});
        }catch(const std::exception& e){diagnostics_.push_back(e.what());animation_role_.clear();}
    }
    if(!particles_)return;
    std::vector<PreviewEmitter> emitters;
    for(std::size_t i=0;i<bodies_.size();++i){
        const auto* def=bodies_[i].definition.get();
        if(!def)continue;
        for(const auto& source:def->particles){
            if(source.joint&&!def->joint){
                diagnostics_.push_back("Joint emitter requires a trailer: "+source.effect);
                continue;
            }
            if(emitters.size()==16){
                diagnostics_.push_back("Vehicle particle preview limited to 16 emitters");
                break;
            }
            const MotionPlacement placement=bodies_[i+(source.joint?1:0)];
            // Stock offsets are mirrored with the mesh. Core stores node-local
            // coordinates directly, including the lateral sign.
            PreviewEmitter emitter{source.effect,{source.core_moving?source.x:-source.x,source.y,source.z},0};
            emitter.alpha=source.alpha;
            emitter.size=source.size;
            emitter.per_m=source.per_m;
            emitter.core_moving=source.core_moving;
            for(const auto& folder:def->particle_folders)emitter.prefixes.push_back(folder.prefix);
            emitter.position_at=[path=path_,settings=settings_,placement,flow=flow_,index=user_index_,
                    parent=MotionPlacement(bodies_[i]),joint_trail=source.joint&&source.per_m>0,
                    core=source.core_moving,lo=source.min_kmh,hi=source.max_kmh](Vec local,double t){
                const auto pose=body_pose(path.get(),settings,placement,t,flow.get(),index);
                const float speed=float(pose.speed_kmh);
                const bool active=core?(speed>1.f&&speed>=lo&&speed<=hi):speed>0;
                const auto body=joint_trail?body_pose(path.get(),settings,parent,t,flow.get(),index).position:pose.position;
                return PreviewEmitter::Sample{place(frame(pose),local),body,active};
            };
            emitters.push_back(std::move(emitter));
        }
    }
    try { if(!emitters.empty())effects.particles(std::move(emitters),&diagnostics_); }
    catch(const std::exception& e){diagnostics_.push_back(e.what());}
}

std::vector<FilmVoice> VehicleMotion::film_voices() const {
    std::vector<FilmVoice> result;
    if(film_voice_)result.push_back(*film_voice_);
    for(const auto& other:others_)if(other->film_voice_)result.push_back(*other->film_voice_);
    return result;
}

void VehicleMotion::update_sound(PreviewEffects& effects,const PreviewTime& time) {
    if(!sound_)return;
    const auto& pose=bodies_.front().pose;
    const float speed=float(pose.speed_kmh);
    auto role=role_;
    if(automatic_&&pose.phase==VehicleMotionPhase::Braking&&!profile_.events["sound_brake"].empty())
        role="sound_brake";
    const bool loop=role=="sound_engine"||role.starts_with("sound_underlay_")||role=="sound_wire_electric";
    const bool active=speed>0||(!automatic_&&!loop);
    PreviewSoundDrive drive{1,active?1.f:0.f};
    if(role=="sound_engine")
        drive=preview_engine_sound(profile_,rail_,speed,lead().speed_kmh.value_or(float(settings_.speed_kmh)),lead().steam);
    else if(role.starts_with("sound_underlay_"))
        drive=preview_underlay_sound(profile_,std::string_view(role).substr(15),speed);
    pitch_=drive.pitch;
    gain_=drive.gain;
    // Hidden captures silence the speakers only. Keep the same authored
    // event, drive curve and gain for the frame-indexed offline soundtrack.
    if(active&&volume_>0)film_voice_=FilmVoice{id_.empty()?"single":id_,profile_.events.at(role),
        pose.position.x,pose.position.y,pose.position.z,pitch_,volume_*gain_,loop};
    else film_voice_.reset();
    if(live_failed_)return;
    try {
        if(active_role_!=role||(!loop&&time.seconds()<last_time_)){
            effects.sound({profile_.events.at(role),pose.position,mute_live_?0.f:volume_,loop,pitch_});
            active_role_=role;
        }
        effects.move_sound(pose.position,pose.velocity,pitch_,gain_,active);
    }catch(const std::exception& e){
        effects.sound({});active_role_.clear();live_failed_=true;diagnostics_.push_back(e.what());
    }
}

void VehicleMotion::update(const PreviewTime& time,PreviewEffects& effects) {
    const double seconds=time.seconds();
    // Working and refuse-handling clips contain the whole animated vehicle.
    // Movement overlays and aircraft landing gear need the rigid body too.
    const bool whole_clip=animation_role_=="working"||animation_role_=="loading"||
                          animation_role_=="unloading"||animation_role_=="unloading2";
    if(last_time_!=seconds)for(auto& body:bodies_){
        if(body.cargo_transform)continue;
        body.pose=body_pose(path_.get(),settings_,body,seconds,flow_.get(),user_index_);
        if(&body==&bodies_.front())travel_=path_?std::max(0.,body.pose.distance-settings_.rear_allowance)
                                                  :seconds*settings_.speed_kmh/3.6;
        if(whole_clip&&(&body==&bodies_.front()||(!body.definition&&body.parent==0))){
            body.transforms.clear();
            continue;
        }
        const auto world=frame(body.pose);
        if(!body.articulated){
            body.transforms={{-1,world}};
            continue;
        }
        std::vector<PreviewBogieYaw> yaws;
        const int direction=body.reversed?-1:1;
        if(path_)for(const auto& part:body.parts){
            if(!preview_running_gear_detail::chassis(part.name))continue;
            const auto a=path_->point_at(body.pose.distance+direction*(part.bounds.minimum.z+body.origin_offset));
            const auto b=path_->point_at(body.pose.distance+direction*(part.bounds.maximum.z+body.origin_offset));
            if(std::hypot(b.x-a.x,b.z-a.z)>.001f)
                yaws.push_back({part.index,std::remainder(std::atan2(b.x-a.x,b.z-a.z)-body.pose.rotation.y,
                                                         2*std::numbers::pi_v<float>)});
        }
        body.transforms=preview_running_gear_pose(body.parts,{true,0,0,yaws,direction*travel_});
        for(auto& part:body.transforms)part.local_matrix=compose(part.local_matrix,world);
    }
    auto animated_pose=bodies_.front().pose;
    if(!animation_role_.empty()){
        const auto& pose=bodies_.front().pose;
        const auto& clip=lead().animations.at(animation_role_);
        const auto position=place(frame(pose),{0,0,clip.offset_forward-clip.offset_backward});
        const auto sample=animation_role_=="movement"?travel_*3.6*clip.rate/100.:seconds*effects.animation_fps();
        effects.move_animation(position,pose.rotation,sample);
        animated_pose.position=position;
    }
    if(last_time_!=seconds)for(auto& body:bodies_){
        if(!body.cargo_transform)continue;
        body.pose=bodies_[body.parent].pose;
        auto parent=frame(body.pose);
        if(!body.cargo_bone.empty()){
            const auto bone=effects.bone_matrix(body.cargo_bone,time);
            if(!bone){
                if(last_time_<0)diagnostics_.push_back("No active animation bone for cargo: "+body.cargo_bone);
                body.transforms.clear();
                continue;
            }
            parent=compose(*bone,frame(animated_pose));
        }
        const auto matrix=compose(*body.cargo_transform,parent);
        body.pose.position={matrix[12],matrix[13],matrix[14]};
        body.transforms={{-1,matrix}};
    }
    update_sound(effects,time);
    for(auto& actor:others_)actor->update(time,effects.vehicle(actor->user_index_));
    const auto& head=bodies_.front().pose;
    waiting_for_=flow_?flow_->sample(user_index_,seconds).waiting_for:"";
    if(head.phase==VehicleMotionPhase::Stopped&&path_&&
       head.distance+settings_.front_allowance>=path_->length()-.01)waiting_for_=stop_;
    indicator_=0;
    if(!rail_&&lead().has_forward_lights)for(const auto& turn:turns_) {
        if(head.distance+settings_.front_allowance+std::max(12.,head.speed_kmh/1.8)>=turn.start&&
           head.distance-settings_.rear_allowance<=turn.end) {
            indicator_=turn.left?-1:1;
            break;
        }
    }
    flashing_=indicator_!=0&&std::fmod(seconds,1.)<.5;
    last_time_=seconds;
}

ModelBounds VehicleMotion::bounds()const {
    const auto origin=bodies_.front().pose.position;
    ModelBounds result=clip_bounds_.value_or(ModelBounds{origin,origin});
    for(const auto& body:bodies_){
        if(body.transforms.empty())continue;
        const auto world=body.cargo_transform?body.transforms.front().local_matrix:frame(body.pose);
        for(const auto& part:body.parts){
            const auto& lo=part.bounds.minimum;
            const auto& hi=part.bounds.maximum;
            for(float x:{lo.x,hi.x})for(float y:{lo.y,hi.y})for(float z:{lo.z,hi.z}){
                const auto p=place(world,{x,y,z});
                auto& a=result.minimum;auto& b=result.maximum;
                a={std::min(a.x,p.x),std::min(a.y,p.y),std::min(a.z,p.z)};
                b={std::max(b.x,p.x),std::max(b.y,p.y),std::max(b.z,p.z)};
            }
        }
    }
    return result;
}

Json VehicleMotion::status()const {
    auto result=Json::Object();
    result.set("route",Json::String(route_));
    result.set("waitingFor",Json::String(waiting_for_));
    result.set("indicator",Json::String(indicator_<0?"left":indicator_>0?"right":""));
    result.set("flashing",Json::Bool(flashing_));
    result.set("length",Json::Number(path_?path_->length():settings_.front_allowance+settings_.rear_allowance));
    result.set("duration",Json::Number(flow_?flow_->duration(user_index_):path_?path_->duration():0));
    result.set("distance",Json::Number(travel_));
    result.set("phase",Json::String(phase_name(bodies_.front().pose.phase)));
    result.set("speedKmh",Json::Number(bodies_.front().pose.speed_kmh));
    result.set("soundRole",Json::String(active_role_));
    result.set("pitch",Json::Number(pitch_));
    result.set("gain",Json::Number(gain_));
    result.set("animationRole",Json::String(animation_role_));
    result.set("cargo",Json::String(cargo_));
    result.set("fill",Json::Number(fill_));
    auto bodies=Json::Array();
    for(const auto& body:bodies_){
        auto item=Json::Object();
        item.set("kind",Json::String(body.definition?"body":body.cargo_transform?"cargo":"joint"));
        item.set("reversed",Json::Bool(body.reversed));
        item.set("visible",Json::Bool(!body.transforms.empty()));
        item.set("model",Json::String(body.model));
        item.set("material",Json::String(body.material));
        if(body.definition){
            item.set("vehicleScript",Json::String(body.source));
            append_vehicle_script_status(item,*body.definition);
        }else{
            item.set("parent",Json::Integer(body.parent));
            if(body.cargo_transform){
                item.set("bone",Json::String(body.cargo_bone));
                item.set("cargo",Json::String(body.cargo_resource));
                item.set("fill",Json::Number(body.cargo_fill));
            }else item.set("particles",vehicle_script_status_detail::particles(*bodies_[body.parent].definition,true));
        }
        item.set("behind",Json::Number(body.behind));
        item.set("position",coordinates(body.pose.position));
        item.set("rotation",coordinates(body.pose.rotation));
        item.set("velocity",coordinates(body.pose.velocity));
        item.set("runningGear",Json::Bool(body.articulated));
        bodies.push(std::move(item));
    }
    result.set("bodies",std::move(bodies));
    auto warnings=Json::Array();
    for(const auto& d:diagnostics_)warnings.push(Json::String(d));
    result.set("diagnostics",std::move(warnings));
    return result;
}
}
