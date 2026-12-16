#include "vehicle_motion.h"
#include "road_preview.h"
#include "preview_effects.h"
#include "preview_nmf_validation.h"
#include "preview_sound_curves.h"
#include "../InjectorUpdater/src/json.h"
#include <numbers>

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
VehicleMotionPose body_pose(const VehicleMotionPath& path,double seconds,double behind,
                            float front,float back) {
    auto pose=path.sample(seconds,behind);
    if(front+back>.01f){
        const auto a=path.point_at(pose.distance-back),b=path.point_at(pose.distance+front);
        const float dx=b.x-a.x,dy=b.y-a.y,dz=b.z-a.z;
        if(std::hypot(dx,dz)>.001f)
            pose.rotation={-std::atan2(dy,std::hypot(dx,dz)),std::atan2(dx,dz),0};
    }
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
        item.set("start",point(route.points.front()));
        item.set("end",point(route.points.back()));
        list.push(std::move(item));
    }
    return list;
}

VehicleMotion::VehicleMotion(const Json& request,const std::filesystem::path& media,
                             std::span<const PreviewRoute> routes,bool rail_scene) {
    const auto flag=[&](const char* key,bool fallback){
        const auto* field=request.find(key);return field?field->as_bool():fallback;
    };
    const auto script=std::filesystem::u8path(request.string_at("vehicleScript"));
    lead_=read_vehicle_motion_script(script,media);
    diagnostics_=lead_.diagnostics;
    rail_=lead_.kind==VehicleMotionKind::RailLocomotive;
    if(!rail_&&lead_.kind!=VehicleMotionKind::Road)
        throw std::invalid_argument(diagnostics_.empty()?"Select a locomotive or a road vehicle":diagnostics_.front());
    std::vector<Vec> points;
    if(const auto* values=request.find("path")){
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
        if(rail_!=rail_scene)throw std::invalid_argument("The vehicle type does not match this route");
        route_=request.find("route")?request.string_at("route"):routes.front().id;
        const auto found=std::ranges::find(routes,route_,&PreviewRoute::id);
        if(found==routes.end())throw std::invalid_argument("Unknown motion route: "+route_);
        for(const auto& p:found->points)points.push_back({p[0],p[1],p[2]});
    }
    const double gap=numeric(request,"gap",0);
    if(gap<0||gap>25)throw std::invalid_argument("Coupler gap must be between 0 and 25 metres");
    add_body(lead_,0);
    if(const auto* cars=request.find("wagons")){
        if(!rail_||!cars->is_array()||cars->items().size()>31)
            throw std::invalid_argument("A train can have up to 31 trailing wagon scripts");
        for(const auto& item:cars->items()){
            const auto wagon=read_vehicle_motion_script(std::filesystem::u8path(item.as_string()),media);
            if(wagon.kind!=VehicleMotionKind::RailWagon)
                throw std::invalid_argument("Expected a rail wagon in wagons: "+item.as_string());
            add_body(wagon,gap);
        }
    }
    settings_.front_allowance=bodies_.front().front;
    settings_.rear_allowance=bodies_.back().behind+bodies_.back().rear;
    settings_.speed_kmh=numeric(request,"speedKmh",lead_.speed_kmh.value_or(40));
    if(settings_.speed_kmh<=0||settings_.speed_kmh>1500)
        throw std::invalid_argument("Vehicle motion speed must be positive and at most 1500 km/h");
    settings_.acceleration_mps2=numeric(request,"acceleration",0);
    settings_.braking_mps2=numeric(request,"braking",0);
    settings_.reverse=flag("reverse",false);
    settings_.repeat=flag("repeat",false);
    path_=std::make_shared<VehicleMotionPath>(points,settings_);
    particles_=flag("particles",true);
    animation_=flag("animation",true)&&lead_.animation.has_value();
    profile_=read_preview_sound_profile(script,media);
    diagnostics_.insert(diagnostics_.end(),profile_.diagnostics.begin(),profile_.diagnostics.end());
    const auto role=request.find("soundRole")?request.string_at("soundRole"):"auto";
    select_sound(flag("sound",true)?role:"off",float(numeric(request,"volume",.15)));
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
    role_=std::move(selected);
    sound_=role_!="off";
    if(volume)volume_=*volume;
    active_role_.clear();
    pitch_=1;gain_=0;
}

void VehicleMotion::add_body(const VehicleMotionScript& script,double gap) {
    if(script.mesh_path.empty()||script.material_path.empty())
        throw std::invalid_argument("Vehicle requires main.nmf and material.mtl next to its script");
    auto parts=read_preview_nmf_parts(script.mesh_path);
    if(parts.empty()||parts.size()>512)throw std::invalid_argument("Invalid vehicle mesh part count");
    MotionBody body;
    body.model=utf8(script.mesh_path);body.material=utf8(script.material_path);
    body.names.reserve(parts.size());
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
    body.front+=script.train.forward_bbox_correction.value_or(0);
    body.rear-=script.train.backward_bbox_correction.value_or(0);
    if(body.front<0||body.rear<0||body.front+body.rear<=0)
        throw std::invalid_argument("Vehicle coupling positions are invalid");
    body.axis_front=std::abs(script.train.forward_axis_distance.value_or(float(body.front*.6)));
    body.axis_back=std::abs(script.train.backward_axis_distance.value_or(float(body.rear*.6)));
    if(!bodies_.empty())body.behind=bodies_.back().behind+bodies_.back().rear+gap+body.front;
    bodies_.push_back(std::move(body));
}

void VehicleMotion::bind(PreviewEffects& effects) {
    effects.clear();
    const auto& body=bodies_.front();
    if(animation_){
        try {
            effects.load({utf8(lead_.animation->mesh_path),body.material,utf8(lead_.animation->clip_path),{},{}});
        }catch(const std::exception& e){diagnostics_.push_back(e.what());animation_=false;}
    }
    if(!particles_)return;
    std::vector<PreviewEmitter> emitters;
    for(const auto& source:lead_.particles){
        if(source.joint){
            diagnostics_.push_back("Joint emitter requires a trailer: "+source.effect);
            continue;
        }
        PreviewEmitter emitter{source.effect,{-source.x,source.y,source.z},0};
        emitter.position_at=[path=path_,front=body.axis_front,back=body.axis_back](Vec local,double t)
                ->std::optional<Vec>{
            const auto pose=body_pose(*path,t,0,front,back);
            if(pose.speed_kmh<=0)return std::nullopt;
            return place(frame(pose),local);
        };
        emitters.push_back(std::move(emitter));
    }
    try { if(!emitters.empty())effects.particles(std::move(emitters)); }
    catch(const std::exception& e){diagnostics_.push_back(e.what());}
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
        drive=preview_engine_sound(profile_,rail_,speed,lead_.speed_kmh.value_or(float(settings_.speed_kmh)),lead_.steam);
    else if(role.starts_with("sound_underlay_"))
        drive=preview_underlay_sound(profile_,std::string_view(role).substr(15),speed);
    pitch_=drive.pitch;
    gain_=drive.gain;
    try {
        if(active_role_!=role||(!loop&&time.seconds()<last_time_)){
            effects.sound({profile_.events.at(role),pose.position,volume_,loop,pitch_});
            active_role_=role;
        }
        effects.move_sound(pose.position,pose.velocity,pitch_,gain_,active);
    }catch(const std::exception& e){
        effects.sound({});active_role_.clear();sound_=false;diagnostics_.push_back(e.what());
    }
}

void VehicleMotion::update(const PreviewTime& time,PreviewEffects& effects) {
    const double seconds=time.seconds();
    if(last_time_!=seconds)for(auto& body:bodies_){
        body.pose=body_pose(*path_,seconds,body.behind,body.axis_front,body.axis_back);
        if(&body==&bodies_.front())travel_=std::max(0.,body.pose.distance-settings_.rear_allowance);
        const auto world=frame(body.pose);
        if(!body.articulated){
            body.transforms={{-1,world}};
            continue;
        }
        std::vector<PreviewBogieYaw> yaws;
        for(const auto& part:body.parts){
            if(!preview_running_gear_detail::chassis(part.name))continue;
            const auto a=path_->point_at(body.pose.distance+part.bounds.minimum.z);
            const auto b=path_->point_at(body.pose.distance+part.bounds.maximum.z);
            if(std::hypot(b.x-a.x,b.z-a.z)>.001f)
                yaws.push_back({part.index,std::remainder(std::atan2(b.x-a.x,b.z-a.z)-body.pose.rotation.y,
                                                         2*std::numbers::pi_v<float>)});
        }
        body.transforms=preview_running_gear_pose(body.parts,{true,0,0,yaws,travel_});
        for(auto& part:body.transforms)part.local_matrix=compose(part.local_matrix,world);
    }
    const auto& lead=bodies_.front().pose;
    if(animation_)effects.move_animation(lead.position,lead.rotation,travel_*3.6*lead_.animation->rate/100.);
    update_sound(effects,time);
    last_time_=seconds;
}

Json VehicleMotion::status()const {
    auto result=Json::Object();
    result.set("route",Json::String(route_));
    result.set("length",Json::Number(path_->length()));
    result.set("duration",Json::Number(path_->duration()));
    result.set("distance",Json::Number(travel_));
    result.set("phase",Json::String(phase_name(bodies_.front().pose.phase)));
    result.set("speedKmh",Json::Number(bodies_.front().pose.speed_kmh));
    result.set("soundRole",Json::String(active_role_));
    result.set("pitch",Json::Number(pitch_));
    result.set("gain",Json::Number(gain_));
    auto bodies=Json::Array();
    for(const auto& body:bodies_){
        auto item=Json::Object();
        item.set("model",Json::String(body.model));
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
