#include "scene_file.h"
#include "forest_limits.h"
#include "scene_curve.h"
#include "time_of_day.h"
#include <windows.h>
#include <shlwapi.h>
#include <xmllite.h>
#include <wrl/client.h>
#include <algorithm>
#include <charconv>
#include <cmath>
#include <cstring>
#include <fstream>
#include <format>
#include <map>
#include <numbers>
#include <numeric>
#include <random>
#include <set>
#include <stdexcept>
#include <string_view>
#include <unordered_map>

namespace native_viewer {
namespace {
namespace fs=std::filesystem;
using Microsoft::WRL::ComPtr;

void check(HRESULT hr) {
    if(FAILED(hr))throw std::runtime_error("Invalid or unsupported XML in scene file");
}
std::string utf8(const wchar_t* text,UINT length) {
    if(!length)return {};
    int count=WideCharToMultiByte(CP_UTF8,WC_ERR_INVALID_CHARS,text,length,nullptr,0,nullptr,nullptr);
    if(!count)throw std::runtime_error("Invalid Unicode in scene");
    std::string result(count,'\0');
    WideCharToMultiByte(CP_UTF8,WC_ERR_INVALID_CHARS,text,length,result.data(),count,nullptr,nullptr);
    return result;
}
std::string read_name(IXmlReader* reader) {
    LPCWSTR name{};UINT length{};
    check(reader->GetQualifiedName(&name,&length));
    return utf8(name,length);
}
struct Element {
    std::string name;
    std::map<std::string,std::string> attributes;
    explicit Element(IXmlReader* reader):name(read_name(reader)) {
        HRESULT hr=reader->MoveToFirstAttribute();
        while(hr==S_OK) {
            if(attributes.size()>=((name=="light"||name=="citizen")?32u:16u))throw std::invalid_argument("Too many attributes");
            auto key=read_name(reader);
            LPCWSTR text{};UINT length{};
            check(reader->GetValue(&text,&length));
            attributes.emplace(std::move(key),utf8(text,length));
            hr=reader->MoveToNextAttribute();
        }
        check(hr);
        if(!attributes.empty())check(reader->MoveToElement());
    }
    std::string get(const char* key,const char* fallback=nullptr) {
        auto value=attributes.extract(key);
        if(value.empty()&&fallback)return fallback;
        if(value.empty()||value.mapped().empty())throw std::invalid_argument("Missing "+name+" attribute "+key);
        return std::move(value.mapped());
    }
    float number(const char* key,float fallback,float low,float high) {
        if(!attributes.contains(key))return fallback;
        const auto text=get(key);
        float value{};
        auto end=text.data()+text.size();
        auto parsed=std::from_chars(text.data(),end,value);
        if(parsed.ec!=std::errc{}||parsed.ptr!=end||!std::isfinite(value)||value<low||value>high)
            throw std::invalid_argument(std::format("Invalid {} {} (expected {}..{})",name,key,low,high));
        return value;
    }
    bool flag(const char* key,bool fallback=false) {
        const auto text=get(key,fallback?"true":"false");
        if(text=="true"||text=="false")return text=="true";
        throw std::invalid_argument(std::string(key)+" must be true or false");
    }
    ScenePlacement placement() {
        return {number("x",0,-2000,2000),number("z",0,-2000,2000),number("yaw",0,-360,360)};
    }
    void finish() const {
        if(!attributes.empty())throw std::invalid_argument("Unknown "+name+" attribute "+attributes.begin()->first);
    }
};

std::string light_name(Element& e,const char* key,bool required) {
    if(!required&&!e.attributes.contains(key))return {};
    auto name=e.get(key);
    if(name.size()>63||name.find_first_not_of("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789_")!=name.npos)
        throw std::invalid_argument(std::string("Invalid light ")+key+" (use up to 63 letters, digits or underscores)");
    return name;
}

std::array<float,3> light_color(Element& e,const char* key,bool linear) {
    const auto text=e.get(key);
    std::string_view input(text);
    constexpr std::string_view blanks=" \t\r\n";
    const auto invalid=[&] { return std::invalid_argument(std::string("Expected three sRGB bytes in ")+key); };
    std::array<float,3> color{};
    for(auto& channel:color) {
        const auto first=input.find_first_not_of(blanks);
        if(first==input.npos)throw invalid();
        input.remove_prefix(first);
        const auto token=input.substr(0,input.find_first_of(blanks));
        std::uint8_t byte{};
        const auto end=token.data()+token.size();
        const auto [pos,ec]=std::from_chars(token.data(),end,byte);
        if(ec!=std::errc{}||pos!=end)throw invalid();
        input.remove_prefix(token.size());
        // The shader receives linear lamp colours. Core draws wires in sRGB.
        const double c=byte/255.;
        channel=static_cast<float>(!linear?c:c<=.04045?c/12.92:std::pow((c+.055)/1.055,2.4));
    }
    if(input.find_first_not_of(blanks)!=input.npos)throw invalid();
    return color;
}

SceneLight read_light(Element& e,const std::string& id) {
    SceneLight result;
    result.id=id;
    result.era=e.get("era","default");
    if(result.era!="default"&&result.era!="old"&&result.era!="mid"&&result.era!="late")
        throw std::invalid_argument("Unknown light era "+result.era);
    result.host_id=e.get("hostId","");
    if(e.attributes.contains("hostStation")) {
        if(result.host_id.empty())throw std::invalid_argument("hostStation requires hostId");
        result.host_station=e.number("hostStation",0,0,1000);
    }
    result.parent_fixture=e.get("parentFixture","");
    result.parent_part=e.get("parentPart","");
    if(!result.parent_fixture.empty()&&!result.host_id.empty())
        throw std::invalid_argument("A child light inherits its parent's host. Choose either parentFixture or hostId.");
    if(!result.parent_part.empty()&&(result.parent_fixture.empty()||result.parent_part.size()>63))
        throw std::invalid_argument("parentPart needs a parentFixture and a node name of up to 63 bytes");

    auto& def=result.lamp;
    auto& lamp=def.lamp;
    auto& light=lamp.light;
    def.fixture=light_name(e,"fixture",true);
    if(_stricmp(def.fixture.c_str(),"NONE")==0) {
        def.fixture="NONE";
        light.bulb=true;
    }
    def.group=light_name(e,"group",false);
    for(auto& c:def.group)if(c>='a'&&c<='z')c=static_cast<char>(c-'a'+'A');
    lamp.group=def.group;
    const auto mode=e.get("mode","night");
    if(mode!="night"&&mode!="always"&&mode!="off")throw std::invalid_argument("Light mode must be night, always or off");
    lamp.off=mode=="off";
    light.always=mode=="always";
    light.no_shadows=e.flag("noShadows");
    light.far_lamp=e.flag("farLight");
    light.strength=e.number("strength",light.bulb?20.f:1000.f,0,light.bulb?50.f:light.far_lamp?300000.f:12000.f);
    if(e.attributes.contains("color"))light.color=light_color(e,"color",true);

    const auto at=e.placement();
    def.pose.position={at.x,e.number("y",0,-500,500),at.z};
    def.pose.rotation={at.yaw,e.number("pitch",0,-360,360),e.number("roll",0,-360,360)};
    def.turn={e.number("swivel",0,-360,360),e.number("tilt",0,-360,360)};
    def.rpm=e.number("rotate",0,-120,120);
    const bool cone=e.attributes.contains("coneAngle"), horizontal=e.attributes.contains("horizontalAngle"),
        vertical=e.attributes.contains("verticalAngle");
    if(horizontal!=vertical||(cone&&horizontal))
        throw std::invalid_argument("Choose coneAngle or both horizontalAngle and verticalAngle");
    const auto angle=[&](const char* key) {
        const float value=e.number(key,0,0,180);
        if(value<=0||value>=180)throw std::invalid_argument(std::string(key)+" must be greater than 0 and less than 180");
        return value;
    };
    if(cone)def.angle[0]=angle("coneAngle");
    if(horizontal)def.angle={angle("horizontalAngle"),angle("verticalAngle")};
    if(light.bulb&&(light.far_lamp||cone||horizontal||def.rpm!=0||def.turn[0]!=0||def.turn[1]!=0))
        throw std::invalid_argument("A bulb cannot use farLight, beam angles, swivel, tilt or rotation speed");

    if(e.attributes.contains("blinkEvery")) {
        if(e.attributes.contains("blinkPhase")&&e.attributes.contains("blinkStart"))
            throw std::invalid_argument("Specify blinkStart in seconds or blinkPhase in cycles");
        const float every=e.number("blinkEvery",0,.05f,3600);
        const float lit=e.number("blinkLitFor",every/2,0,every),start=e.number("blinkStart",0,0,every);
        if(lit==0||start==every)
            throw std::invalid_argument("blinkLitFor must be positive and blinkStart must be less than blinkEvery");
        light.blink_period=every;
        light.blink_on=std::clamp(static_cast<float>(static_cast<double>(lit)/every),1e-6f,1.f);
        if(e.attributes.contains("blinkPhase")){
            light.blink_phase=e.number("blinkPhase",0,0,1);
            if(light.blink_phase>=1)throw std::invalid_argument("blinkPhase must be less than one cycle");
        }else light.blink_phase=start==0?0.f:std::clamp(static_cast<float>(1.-static_cast<double>(start)/every),0.f,.9999f);
    }else if(e.attributes.contains("blinkLitFor")||e.attributes.contains("blinkStart")||e.attributes.contains("blinkPhase"))
        throw std::invalid_argument("Blink timing needs blinkEvery");
    if(e.attributes.contains("glowRadius")&&!light.bulb)throw std::invalid_argument("glowRadius requires a bulb");
    light.glow_radius=e.number("glowRadius",0,0,.5f);
    if(e.attributes.contains("wire")) {
        const auto text=e.get("wire");
        const auto end=text.data()+text.size();
        const auto [pos,ec]=std::from_chars(text.data(),end,light.wire);
        if(ec!=std::errc{}||pos!=end)throw std::invalid_argument("wire must be an unsigned 32-bit integer");
    }
    light.wire_thickness=e.number("wireThickness",0,0,.1f);
    if(light.wire_thickness==0)light.wire_thickness=.01f;
    if(light.wire_thickness<.002f)throw std::invalid_argument("wireThickness must be 0 or 0.002 to 0.1 metres");
    if(e.attributes.contains("wireColor"))light.wire_color=light_color(e,"wireColor",false);
    return result;
}

ScenePlaza read_plaza(Element& e,const std::string& id) {
    ScenePlaza plaza;
    plaza.id=id;
    const auto surface=e.get("surface");
    const auto end=surface.data()+surface.size();
    const auto [pos,ec]=std::from_chars(surface.data(),end,plaza.surface);
    if(ec!=std::errc{}||pos!=end||plaza.surface<=0)
        throw std::invalid_argument("Plaza surface must be a positive catalogue ID");
    if(!e.attributes.contains("width"))throw std::invalid_argument("Missing plaza width");
    plaza.width=e.number("width",0,.25f,1000);
    plaza.tile_size=e.number("tileSize",plaza.tile_size,.5f,20);
    if(e.attributes.contains("length")) {
        plaza.length=e.number("length",0,.25f,1000);
        plaza.at=e.placement();
    }else if(e.attributes.contains("x")||e.attributes.contains("z")||e.attributes.contains("yaw"))
        throw std::invalid_argument("A plaza with x, z or yaw needs a length. Brush strokes use point coordinates.");
    return plaza;
}

void read_cargo(Element& e,auto& target,bool inherited=false) {
    if(e.attributes.contains("cargo")) {
        target.cargo=e.get("cargo");
        if(!valid_cargo_resource(*target.cargo))
            throw std::invalid_argument("Specify a resource name for "+e.name+" cargo");
    }
    if(e.attributes.contains("fill")) {
        target.fill=e.number("fill",0,0,1);
        if(*target.fill>0&&!target.cargo&&!inherited)
            throw std::invalid_argument("Specify a cargo resource for nonzero "+e.name+" fill");
    }
}

fs::path resource(const SceneFile& scene,const fs::path& game,const std::string& value) {
    auto path=fs::u8path(value);
    if(path.is_absolute())return path.lexically_normal();
    const auto first=*path.begin();
    if(first.has_root_name()||path.has_root_directory())throw std::invalid_argument("Use a full path or a relative file name");
    bool installed=_wcsicmp(first.c_str(),L"WorldOverhaul")==0||_wcsicmp(first.c_str(),L"media_soviet")==0;
    return ((installed?game:scene.file.parent_path())/path).lexically_normal();
}

bool has_suffix(const fs::path& path,const wchar_t* extension) {
    return _wcsicmp(path.extension().c_str(),extension)==0;
}

std::string model_key(std::string name) {
    if(name.find_first_not_of(" \t\r\n")==name.npos||name.find_first_of("/\\:")!=name.npos||
        has_suffix(fs::u8path(name),L".nmf"))
        throw std::invalid_argument("Expected a citizen model name or catalogue ID, got "+name);
    for(auto& c:name)if(c>='A'&&c<='Z')c=static_cast<char>(c-'A'+'a');
    return name;
}

fs::path citizen_clip(const SceneFile& scene,const fs::path& game,const std::string& file,bool named=false) {
    if(named&&(file=="walk"||file=="idle"))return fs::u8path(file);
    auto path=resource(scene,game,file);
    if(!has_suffix(path,L".naf"))throw std::invalid_argument("Expected a citizen animation .naf file, got "+file);
    return path;
}

SceneCitizenModel read_citizen_model(Element& e,const SceneFile& scene,const fs::path& game) {
    SceneCitizenModel model;
    if(e.name=="model") {
        if(e.attributes.contains("id")==e.attributes.contains("file"))
            throw std::invalid_argument("A citizen list entry needs either a catalogue id or a model file");
        if(e.attributes.contains("file"))model.file=resource(scene,game,e.get("file"));
        else model.id=e.get("id");
    }else if(e.attributes.contains("model")) {
        const auto ref=e.get("model");
        if(has_suffix(fs::u8path(ref),L".nmf"))model.file=resource(scene,game,ref);
        else model.id=ref; // Resolve list references once every list is available.
    }else {
        if(e.attributes.contains("skin")||e.attributes.contains("walk")||e.attributes.contains("idle")||e.attributes.contains("scale"))
            throw std::invalid_argument("Specify a citizen model before setting its skin, walk, idle or scale");
        return model;
    }
    if(!model.id.empty())model_key(model.id);
    if(!model.file.empty()) {
        if(!has_suffix(model.file,L".nmf"))throw std::invalid_argument("Expected a citizen model .nmf file");
        if(!e.attributes.contains("skin"))throw std::invalid_argument("A citizen .nmf model needs a skin");
    }
    if(e.attributes.contains("skin")) {
        model.skin=resource(scene,game,e.get("skin"));
        if(!has_suffix(model.skin,L".mtl")&&!has_suffix(model.skin,L".dds"))
            throw std::invalid_argument("Expected a citizen skin .mtl or .dds file");
    }
    if(e.attributes.contains("walk"))model.walk=citizen_clip(scene,game,e.get("walk"));
    if(e.attributes.contains("idle"))model.idle=citizen_clip(scene,game,e.get("idle"));
    model.scale=e.number("scale",model.scale,.001f,100);
    return model;
}

// Model lists have their own namespace. A citizen can refer to a list later
// in the file. Only the chosen model and the list's canonical name survive.
struct CitizenModels {
    struct List {
        std::string name;
        std::vector<SceneCitizenModel> models;
    };
    struct Reference {
        std::size_t index;
        bool default_seed,override_scale;
    };
    std::vector<List> lists;
    std::map<std::string,std::size_t> names;
    std::vector<Reference> references;

    void begin(Element& e) {
        if(e.name!="list")throw std::invalid_argument("Expected list in citizenModels");
        const auto add=[&](const std::string& name) {
            if(!names.emplace(model_key(name),lists.size()).second)
                throw std::invalid_argument("Duplicate citizen model list name or alias "+name);
        };
        auto name=e.get("name");
        add(name);
        if(e.attributes.contains("alias"))add(e.get("alias"));
        lists.push_back({std::move(name),{}});
    }

    void resolve(std::vector<SceneCitizen>& citizens) const {
        for(const auto& list:lists)
            if(list.models.empty())throw std::invalid_argument("Empty citizen model list "+list.name);
        for(const auto& ref:references) {
            auto& citizen=citizens[ref.index];
            const auto key=model_key(citizen.model.id);
            auto it=names.find(key);
            if(it==names.end())it=names.find(key+"s");
            if(it==names.end())continue; // Direct catalogue ID.
            const auto& list=lists[it->second];
            citizen.model_list=list.name;
            // A stable per-ID seed keeps list and skin choices independent of XML order.
            // Explicit seeds intentionally give the same draw to different citizens.
            if(ref.default_seed) {
                citizen.seed=2166136261u;
                for(unsigned char c:citizen.id)citizen.seed=(citizen.seed^c)*16777619u;
            }
            std::mt19937 rng(citizen.seed);
            const auto draw=(std::uint64_t(rng())*list.models.size())>>32;
            auto chosen=list.models[draw];
            if(!citizen.model.skin.empty())chosen.skin=std::move(citizen.model.skin);
            if(!citizen.model.walk.empty())chosen.walk=std::move(citizen.model.walk);
            if(!citizen.model.idle.empty())chosen.idle=std::move(citizen.model.idle);
            if(ref.override_scale)chosen.scale=citizen.model.scale;
            citizen.model=std::move(chosen);
        }
    }
};

SceneCitizenAnimation read_animation(Element& e,const SceneFile& scene,const fs::path& game) {
    SceneCitizenAnimation clip;
    clip.file=citizen_clip(scene,game,e.get("file"),true);
    clip.speed=e.number("speed",1,.01f,100);
    const auto integer=[&](const char* key,unsigned& value) {
        if(!e.attributes.contains(key))return;
        const auto text=e.get(key);
        const auto end=text.data()+text.size();
        const auto [pos,ec]=std::from_chars(text.data(),end,value);
        if(ec!=std::errc{}||pos!=end)throw std::invalid_argument(std::string("Expected a nonnegative animation integer for ")+key);
    };
    integer("repeat",clip.repeat);
    if(clip.repeat<1||clip.repeat>10000)throw std::invalid_argument("Animation repeat must be 1..10000");
    integer("startFrame",clip.start_frame);
    return clip;
}

constexpr float radians=std::numbers::pi_v<float>/180;
ScenePlacement at_station(const SceneSegment& segment,float station) {
    const auto frame=scene_curve_frame(segment.length,segment.curve,station);
    const float yaw=segment.at.yaw*radians;
    return {segment.at.x+frame.x*std::cos(yaw)+frame.z*std::sin(yaw),
            segment.at.z-frame.x*std::sin(yaw)+frame.z*std::cos(yaw),
            segment.at.yaw+segment.curve*(station/segment.length)};
}

struct Point2 { double x{},z{}; };
struct Circle2 { Point2 centre; double radius{}; };
constexpr double intersection_tolerance=1e-5;

Point2 segment_point(const SceneSegment& segment,double station) {
    const auto frame=scene_curve_frame(segment.length,segment.curve,float(station));
    const double yaw=segment.at.yaw*(std::numbers::pi/180.);
    return {segment.at.x+frame.x*std::cos(yaw)+frame.z*std::sin(yaw),
            segment.at.z-frame.x*std::sin(yaw)+frame.z*std::cos(yaw)};
}
Point2 tangent(double yaw_degrees) {
    const double yaw=yaw_degrees*(std::numbers::pi/180.);
    return {std::sin(yaw),std::cos(yaw)};
}
Circle2 circle(const SceneSegment& segment) {
    const double curvature=segment.curve*(std::numbers::pi/180.)/segment.length;
    const double yaw=segment.at.yaw*(std::numbers::pi/180.);
    return {{segment.at.x+std::cos(yaw)/curvature,
             segment.at.z-std::sin(yaw)/curvature},std::abs(1/curvature)};
}
double cross(Point2 a,Point2 b) { return a.x*b.z-a.z*b.x; }
Point2 subtract(Point2 a,Point2 b) { return {a.x-b.x,a.z-b.z}; }
double dot(Point2 a,Point2 b) { return a.x*b.x+a.z*b.z; }

double station_at(const SceneSegment& segment,Point2 point) {
    const double yaw=segment.at.yaw*(std::numbers::pi/180.);
    const Point2 delta{point.x-segment.at.x,point.z-segment.at.z};
    if(segment.curve==0)return dot(delta,tangent(segment.at.yaw));
    const double curvature=segment.curve*(std::numbers::pi/180.)/segment.length;
    const double local_x=delta.x*std::cos(yaw)-delta.z*std::sin(yaw);
    const double local_z=delta.x*std::sin(yaw)+delta.z*std::cos(yaw);
    const double theta=std::atan2(curvature*local_z,-curvature*(local_x-1/curvature));
    return theta/curvature;
}

std::vector<Point2> intersections(const SceneSegment& a,const SceneSegment& b) {
    std::vector<Point2> result;
    if(a.curve==0&&b.curve==0) {
        const Point2 origin_a{a.at.x,a.at.z},origin_b{b.at.x,b.at.z};
        const auto da=tangent(a.at.yaw),db=tangent(b.at.yaw);
        const double divisor=cross(da,db);
        if(std::abs(divisor)>intersection_tolerance) {
            const double t=cross(subtract(origin_b,origin_a),db)/divisor;
            result.push_back({origin_a.x+da.x*t,origin_a.z+da.z*t});
        }
        return result;
    }
    if(a.curve==0||b.curve==0) {
        const auto& line=a.curve==0?a:b;
        const auto& arc=a.curve==0?b:a;
        const Point2 origin{line.at.x,line.at.z},direction=tangent(line.at.yaw);
        const auto c=circle(arc);
        const auto to_centre=subtract(c.centre,origin);
        const double along=dot(to_centre,direction);
        const double perpendicular2=dot(to_centre,to_centre)-along*along;
        const double remainder=c.radius*c.radius-perpendicular2;
        if(remainder>=-intersection_tolerance) {
            const double reach=std::sqrt(std::max(0.,remainder));
            result.push_back({origin.x+direction.x*(along-reach),origin.z+direction.z*(along-reach)});
            if(reach>intersection_tolerance)
                result.push_back({origin.x+direction.x*(along+reach),origin.z+direction.z*(along+reach)});
        }
        return result;
    }
    const auto ca=circle(a),cb=circle(b);
    const auto between=subtract(cb.centre,ca.centre);
    const double distance=std::hypot(between.x,between.z);
    if(distance<=intersection_tolerance&&std::abs(ca.radius-cb.radius)<=intersection_tolerance)
        return result; // Coincident circular arcs have no unique crossing.
    if(distance<=intersection_tolerance||distance>ca.radius+cb.radius+intersection_tolerance||
       distance<std::abs(ca.radius-cb.radius)-intersection_tolerance)return result;
    const double along=(ca.radius*ca.radius-cb.radius*cb.radius+distance*distance)/(2*distance);
    const double height2=ca.radius*ca.radius-along*along;
    if(height2 < -intersection_tolerance)return result;
    const double height=std::sqrt(std::max(0.,height2));
    const Point2 base{ca.centre.x+between.x*along/distance,ca.centre.z+between.z*along/distance};
    const Point2 perpendicular{-between.z/distance,between.x/distance};
    result.push_back({base.x+perpendicular.x*height,base.z+perpendicular.z*height});
    if(height>intersection_tolerance)
        result.push_back({base.x-perpendicular.x*height,base.z-perpendicular.z*height});
    return result;
}

void resolve_lights(const SceneFile& scene,const std::map<std::string,SceneSegment*>& segments) {
    // Grove instances are named after scattering (grove:1, grove:2, ...).
    // Validate their ordinals without expanding a 50,000-tree forest here.
    std::unordered_map<std::string_view,unsigned> hosts;
    if(std::ranges::any_of(scene.lights,[](const SceneLight& light){return !light.host_id.empty();})) {
        for(const auto& b:scene.buildings)hosts.emplace(b.id,0);
        for(const auto& v:scene.vegetation)
            if(v.kind!=SceneVegetation::Kind::Grass)
                hosts.emplace(v.id,v.kind==SceneVegetation::Kind::Grove?v.count:0);
    }
    const auto known_host=[&](std::string_view name) {
        const auto colon=name.find(':');
        const auto found=hosts.find(name.substr(0,colon));
        if(found==hosts.end())return false;
        if(colon==name.npos)return found->second==0;
        name.remove_prefix(colon+1);
        if(name.empty()||name.front()=='0')return false;
        unsigned index{};
        const auto end=name.data()+name.size();
        const auto [pos,ec]=std::from_chars(name.data(),end,index);
        return ec==std::errc{}&&pos==end&&index>0&&index<=found->second;
    };
    std::unordered_map<std::string_view,const SceneLight*> previous;
    for(const auto& light:scene.lights) {
        if(!light.parent_fixture.empty()) {
            const auto parent=previous.find(light.parent_fixture);
            if(parent==previous.end())throw std::invalid_argument("parentFixture "+light.parent_fixture+" must precede "+light.id);
            if(!light.parent_part.empty()&&parent->second->lamp.lamp.light.bulb)
                throw std::invalid_argument("A bulb has no parentPart for "+light.id);
        }else if(!light.host_id.empty()) {
            if(const auto it=segments.find(light.host_id);it!=segments.end()) {
                if(light.host_station&&*light.host_station>it->second->length)
                    throw std::invalid_argument(light.id+" hostStation exceeds the length of "+light.host_id);
            }else if(light.host_station)
                throw std::invalid_argument(light.id+" needs a network segment for hostStation");
            else if(!known_host(light.host_id))
                throw std::invalid_argument("Unknown light host "+light.host_id+" for "+light.id);
        }
        previous.emplace(light.id,&light);
    }
}

void resolve(SceneFile& scene) {
    std::map<std::string,SceneSegment*> links;
    for(auto& segment:scene.segments) {
        links.emplace(segment.id,&segment);
        segment.first_length=segment.length;
        if(segment.after.empty()&&!segment.end_height)segment.end_height=segment.height;
    }
    // Resolve chains independently of XML order. A segment entering a bend
    // starts half a sweep before its midpoint heading.
    std::set<std::string> active,placed;
    const auto chain_kind=[](SceneSegmentKind kind) {
        return kind==SceneSegmentKind::Tee||kind==SceneSegmentKind::Cross?SceneSegmentKind::Road:kind;
    };
    const auto place=[&](auto& self,SceneSegment& segment)->void {
        if(segment.after.empty()||placed.contains(segment.id))return;
        if(!active.insert(segment.id).second)
            throw std::invalid_argument("Circular segment placement at "+segment.id);
        auto it=links.find(segment.after);
        if(it==links.end()||chain_kind(segment.kind)!=chain_kind(it->second->kind))
            throw std::invalid_argument(segment.id+" needs a matching road, railway or footpath after which to start");
        auto& previous=*it->second;
        self(self,previous);
        if(!segment.height)segment.height=previous.end_height;
        if(segment.height!=previous.end_height)
            throw std::invalid_argument(segment.id+" must start at the end height of "+previous.id);
        if(!segment.end_height)segment.end_height=segment.height;
        segment.chain_start=previous.chain_start+previous.length;
        segment.first_length=previous.first_length;
        const auto join=at_station(previous,previous.length*.5f);
        segment.at.yaw=std::remainder(join.yaw+segment.curve*.5f,360.f);
        const auto start=at_station(segment,-segment.length*.5f);
        segment.at.x=join.x-start.x;
        segment.at.z=join.z-start.z;
        active.erase(segment.id);
        placed.insert(segment.id);
    };
    for(auto& segment:scene.segments)place(place,segment);
    const auto in_world=[&](const std::string& id,float x,float z) {
        if(std::max(std::abs(x),std::abs(z))>scene.size*.5f+.001f)
            throw std::invalid_argument(id+" lies outside the world. Check the centre, length and world size.");
    };
    for(const auto& b:scene.buildings)in_world(b.id,b.at.x,b.at.z);
    // The world may follow flowingWater in the file.
    if(scene.flowing_water) {
        const auto& springs=scene.flowing_water->springs;
        if(!scene.flowing_water->initial.empty()) {
            if(scene.size!=2500)throw std::invalid_argument("Imported water needs a 2500 m world");
        }else if(springs.empty())throw std::invalid_argument("flowingWater needs at least one spring or an initial file");
        for(const auto& spring:springs)
            if(std::max(std::abs(spring.x),std::abs(spring.z))+spring.radius>scene.size*.5f)
                throw std::invalid_argument("Keep each spring and its entire radius inside the world");
    }
    // Let the renderer clip the edges. Only the centre or the brush path has to be in the world.
    for(const auto& plaza:scene.plazas) {
        if(plaza.length>0)in_world(plaza.id,plaza.at.x,plaza.at.z);
        else if(plaza.points.empty())throw std::invalid_argument("Plaza "+plaza.id+" needs a length or at least one point");
        for(const auto& [x,z]:plaza.points)in_world(plaza.id,x,z);
    }
    resolve_lights(scene,links);
    for(const auto& light:scene.lights)
        if(light.host_id.empty()&&light.parent_fixture.empty())
            in_world(light.id,light.lamp.pose.position[0],light.lamp.pose.position[2]);
    for(const auto& v:scene.vegetation)
        in_world(v.id,std::abs(v.x)+v.half_width(),std::abs(v.z)+v.half_length());
    for(const auto& p:scene.citizens) {
        in_world(p.id,p.x,p.z);in_world(p.id,p.to_x,p.to_z);
    }
    for(const auto& s:scene.segments) {
        if(!s.height&&s.end_height)
            throw std::invalid_argument(s.id+" needs a raised railway for endHeight");
        if(!s.height&&(s.no_pillars||!s.pillar_stations.empty()))
            throw std::invalid_argument(s.id+" needs a raised railway for pillars");
        const auto check_station=[&](float station) {
            const auto point=at_station(s,station);
            in_world(s.id,point.x,point.z);
        };
        check_station(-s.length*.5f);
        check_station(s.length*.5f);
        if(s.curve!=0) {
            // Coordinate extrema occur where the tangent is aligned with either world axis.
            const float half=std::abs(s.curve)*.5f;
            const int first=static_cast<int>(std::ceil((s.at.yaw-half)/90.f));
            const int last=static_cast<int>(std::floor((s.at.yaw+half)/90.f));
            for(int n=first;n<=last;++n)
                check_station((n*90.f-s.at.yaw)/s.curve*s.length);
        }
        const float dx=std::sin(s.at.yaw*radians)*s.length*.5f;
        const float dz=std::cos(s.at.yaw*radians)*s.length*.5f;
        if(s.kind==SceneSegmentKind::Tee||s.kind==SceneSegmentKind::Cross)
            in_world(s.id,s.at.x-dz,s.at.z+dx);
        if(s.kind==SceneSegmentKind::Cross)in_world(s.id,s.at.x+dz,s.at.z-dx);
    }
    for(const auto& signal:scene.signals) {
        const auto it=links.find(signal.railway);
        if(it==links.end()||it->second->kind!=SceneSegmentKind::Railway||
           std::abs(signal.station)>=it->second->length*.5f)
            throw std::invalid_argument("Signal "+signal.id+" needs a station on a railway");
    }
    std::set<std::pair<std::string,std::string>> used;
    for(auto& c:scene.crossings) {
        const auto find=[&](const std::string& id,SceneSegmentKind kind)->const SceneSegment&{
            auto found=links.find(id);
            if(found==links.end()||found->second->kind!=kind)
                throw std::invalid_argument("Crossing "+c.id+" needs a "+
                    (kind==SceneSegmentKind::Road?"road ":"railway ")+id);
            return *found->second;
        };
        const auto& road=find(c.road,SceneSegmentKind::Road);
        const auto& rail=find(c.railway,SceneSegmentKind::Railway);
        if(rail.height)throw std::invalid_argument("Crossing "+c.id+" needs ground rail. Omit crossing for an overpass.");
        if(!used.emplace(c.road,c.railway).second)throw std::invalid_argument("Duplicate crossing "+c.id);
        std::vector<std::pair<Point2,std::pair<double,double>>> interior;
        for(const auto point:intersections(road,rail)) {
            const double road_station=station_at(road,point),rail_station=station_at(rail,point);
            constexpr double edge_margin=.001;
            if(road_station<=-road.length*.5+edge_margin||road_station>=road.length*.5-edge_margin||
               rail_station<=-rail.length*.5+edge_margin||rail_station>=rail.length*.5-edge_margin)continue;
            const auto road_point=segment_point(road,road_station),rail_point=segment_point(rail,rail_station);
            if(std::hypot(road_point.x-rail_point.x,road_point.z-rail_point.z)>.01)continue;
            if(std::ranges::none_of(interior,[&](const auto& candidate){
                return std::hypot(candidate.first.x-point.x,candidate.first.z-point.z)<.01;
            }))interior.push_back({point,{road_station,rail_station}});
        }
        if(interior.size()!=1)
            throw std::invalid_argument("Crossing "+c.id+" needs a unique interior road and rail intersection");
        const auto [point,stations]=interior.front();
        const double road_station=stations.first,rail_station=stations.second;
        const double road_yaw=road.at.yaw+road.curve*(road_station/road.length);
        const double rail_yaw=rail.at.yaw+rail.curve*(rail_station/rail.length);
        const auto road_direction=tangent(road_yaw),rail_direction=tangent(rail_yaw);
        const double acute=std::atan2(std::abs(cross(road_direction,rail_direction)),
                                      std::abs(dot(road_direction,rail_direction)));
        if(acute+1e-6<std::numbers::pi/4)
            throw std::invalid_argument("Crossing "+c.id+" angle must be at least 45 degrees");
        c.road_station=static_cast<float>(road_station);
        c.rail_station=static_cast<float>(rail_station);
        c.at={static_cast<float>(point.x),static_cast<float>(point.z),static_cast<float>(road_yaw)};
    }
}
} // namespace

SceneFile read_scene_file(const fs::path& file,const fs::path& game) {
    SceneFile result;
    result.file=fs::absolute(file).lexically_normal();
    std::ifstream input(result.file,std::ios::binary|std::ios::ate);
    if(!input)throw std::runtime_error("Cannot open scene file");
    auto size=input.tellg();
    if(size<=0||size>16*1024*1024)throw std::invalid_argument("Expected a nonempty scene file up to 16 MiB");
    std::vector<BYTE> bytes(static_cast<size_t>(size));
    if(!input.seekg(0).read(reinterpret_cast<char*>(bytes.data()),size))throw std::runtime_error("Cannot read scene file");
    ComPtr<IStream> stream;
    stream.Attach(SHCreateMemStream(bytes.data(),static_cast<UINT>(bytes.size())));
    if(!stream)throw std::bad_alloc();
    ComPtr<IXmlReader> reader;
    check(CreateXmlReader(IID_PPV_ARGS(&reader),nullptr));
    check(reader->SetProperty(XmlReaderProperty_DtdProcessing,DtdProcessing_Prohibit));
    check(reader->SetProperty(XmlReaderProperty_MaxElementDepth,4));
    check(reader->SetInput(stream.Get()));
    std::vector<std::string> parents;
    std::set<std::string> sections,ids;
    CitizenModels citizen_models;
    bool shorthand_animation=false;
    unsigned general_items=0;
    unsigned tree_total=0;
    unsigned plaza_points=0;
    XmlNodeType node;
    try {
        HRESULT hr;
        while((hr=reader->Read(&node))==S_OK) {
            if(node==XmlNodeType_Comment||node==XmlNodeType_Whitespace||node==XmlNodeType_XmlDeclaration)continue;
            if(node==XmlNodeType_EndElement){parents.pop_back();continue;}
            if(node!=XmlNodeType_Element)throw std::invalid_argument("Expected scene elements and attributes only");
            Element e(reader.Get());
            if(parents.empty()) {
                if(e.name!="scene"||e.get("version","1")!="1")throw std::invalid_argument("Expected <scene version=\"1\">");
            }else if(parents.size()==1) {
                if(!sections.insert(e.name).second)throw std::invalid_argument("Repeated scene section "+e.name);
                if(e.name=="world") {
                    result.size=e.number("size",1000,64,4000);
                    if(e.attributes.contains("heightmap")) {
                        result.heightmap=resource(result,game,e.get("heightmap"));
                        result.min_height=e.number("minHeight",0,-500,500);
                        result.max_height=e.number("maxHeight",100,-500,500);
                        if(!(result.max_height-result.min_height>=.001f))
                            throw std::invalid_argument("Heightmap maxHeight must exceed minHeight by at least 1 mm");
                    }else if(e.attributes.contains("minHeight")||e.attributes.contains("maxHeight"))
                        throw std::invalid_argument("Specify a heightmap for minHeight or maxHeight");
                    if(e.attributes.contains("waterLevel"))result.water_level=e.number("waterLevel",0,-500,500);
                    const auto season=e.get("season","grow");
                    if(season=="winter")result.season=SceneSeason::Winter;
                    else if(season=="harvest")result.season=SceneSeason::Harvest;
                    else if(season!="grow")throw std::invalid_argument("Season must be grow, harvest or winter");
                    result.hour=parse_time_of_day(e.get("timeOfDay","12"));
                }else if(e.name=="flowingWater") {
                    auto& water=result.flowing_water.emplace();
                    if(e.attributes.contains("initial")) {
                        const auto value=e.get("initial");
                        if(value.find_first_not_of(" \t\r\n")==value.npos)
                            throw std::invalid_argument("Expected an initial water file");
                        water.initial=resource(result,game,value);
                        if(!water.initial.has_filename()||water.initial.filename()=="..")
                            throw std::invalid_argument("Expected an initial water file");
                    }
                    water.speed=e.number("speed",1,.1f,60);
                    water.warmup=e.number("warmup",0,0,3600);
                }else if(e.name=="cameras") {
                    result.default_camera=e.get("active","");
                    result.start_camera=e.get("start","");
                }
                else if(e.name!="infrastructure"&&e.name!="buildings"&&e.name!="vehicles"&&e.name!="citizens"&&
                    e.name!="vegetation"&&e.name!="lights"&&e.name!="plazas"&&e.name!="citizenModels")
                    throw std::invalid_argument("Unknown scene section "+e.name);
            }else if(parents.size()==2&&parents.back()=="citizenModels") {
                citizen_models.begin(e);
            }else if(parents.size()==2&&parents.back()=="flowingWater") {
                if(e.name!="spring")throw std::invalid_argument("Expected spring in flowingWater");
                auto& springs=result.flowing_water->springs;
                if(springs.size()>=128)throw std::invalid_argument("A scene supports up to 128 springs");
                if(!e.attributes.contains("x")||!e.attributes.contains("z")||!e.attributes.contains("flow"))
                    throw std::invalid_argument("A spring needs x, z and flow");
                auto& spring=springs.emplace_back();
                spring.x=e.number("x",0,-2000,2000);
                spring.z=e.number("z",0,-2000,2000);
                spring.flow=e.number("flow",0,0,100000);
                if(spring.flow<=0)throw std::invalid_argument("Spring flow must be positive");
                spring.radius=e.number("radius",0,0,2000);
            }else if(parents.size()==2&&parents.back()!="world") {
                auto id=e.get("id");
                if(id.size()>48||id.find_first_not_of("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789-_.")!=std::string::npos||
                    !ids.insert(id).second)throw std::invalid_argument("Invalid or duplicate scene ID "+id);
                if(parents.back()!="lights"&&parents.back()!="plazas"&&parents.back()!="citizens"&&
                    !(parents.back()=="vegetation"&&e.name=="tree")&&++general_items>512)
                    throw std::invalid_argument("Scene exceeds 512 items");
                if(parents.back()=="lights") {
                    if(e.name!="light")throw std::invalid_argument("Expected light in lights");
                    if(result.lights.size()>=4096)throw std::invalid_argument("A scene supports up to 4096 lights");
                    result.lights.push_back(read_light(e,id));
                }else if(parents.back()=="plazas") {
                    if(e.name!="plaza")throw std::invalid_argument("Expected plaza in plazas");
                    if(result.plazas.size()>=4096)throw std::invalid_argument("A scene supports up to 4096 plazas");
                    result.plazas.push_back(read_plaza(e,id));
                }else if(parents.back()=="cameras") {
                    if(e.name!="camera")throw std::invalid_argument("Expected camera in cameras");
                    auto& camera=result.cameras.emplace_back();
                    camera.id=id;
                    camera.target=e.get("target","");
                    camera.follow=e.flag("follow");
                    if(camera.follow&&camera.target.empty())throw std::invalid_argument("A following camera needs a target vehicle");
                    if(result.default_camera.empty())result.default_camera=id;
                }else if(parents.back()=="vegetation") {
                    if(e.name!="tree"&&e.name!="grove"&&e.name!="grass")
                        throw std::invalid_argument("Expected tree, grove or grass in vegetation");
                    SceneVegetation v;v.id=id;
                    v.x=e.number("x",0,-2000,2000);v.z=e.number("z",0,-2000,2000);
                    if(e.name!="tree") {
                        v.kind=e.name=="grove"?SceneVegetation::Kind::Grove:SceneVegetation::Kind::Grass;
                        const bool circle=e.attributes.contains("radius");
                        const bool rectangle=e.attributes.contains("width")||e.attributes.contains("length");
                        if(circle==rectangle)throw std::invalid_argument("Specify radius or both width and length for "+e.name);
                        if(circle)v.radius=e.number("radius",0,.001f,4000);
                        else {
                            if(!e.attributes.contains("width")||!e.attributes.contains("length"))
                                throw std::invalid_argument("Specify both width and length for "+e.name);
                            v.width=e.number("width",0,.001f,4000);v.length=e.number("length",0,.001f,4000);
                        }
                        if(v.kind==SceneVegetation::Kind::Grove) {
                            if(!e.attributes.contains("count"))throw std::invalid_argument("Grove count is required");
                            const auto count=e.number("count",1,1,forest_instance_limit);
                            if(count!=std::floor(count))throw std::invalid_argument("Grove count must be an integer");
                            v.count=static_cast<unsigned>(count);
                        } else v.density=e.number("density",1,0,1);
                        const auto seed=e.number("seed",1,0,10000000);
                        if(seed!=std::floor(seed))throw std::invalid_argument("Vegetation seed must be an integer");
                        v.seed=static_cast<unsigned>(seed);
                    }
                    if(v.kind!=SceneVegetation::Kind::Grass) {
                        v.type=e.get("type");
                        if(v.type.size()>63)throw std::invalid_argument("Tree type is too long");
                        tree_total+=v.count;
                        if(tree_total>forest_instance_limit)
                            throw std::invalid_argument("Vegetation exceeds "+std::to_string(forest_instance_limit)+" trees");
                    }
                    result.vegetation.push_back(std::move(v));
                }else if(parents.back()=="citizens") {
                    if(e.name!="citizen")throw std::invalid_argument("Expected a citizen in citizens");
                    if(result.citizens.size()>=scene_citizen_limit)
                        throw std::invalid_argument("A scene supports up to "+std::to_string(scene_citizen_limit)+" citizens");
                    SceneCitizen p;p.id=id;
                    auto era=e.get("era","default");
                    if(era!="default"&&era!="old"&&era!="mid"&&era!="late")throw std::invalid_argument("Unknown era "+era);
                    p.era.assign(era.begin(),era.end());
                    const bool override_scale=e.attributes.contains("scale");
                    p.model=read_citizen_model(e,result,game);
                    if(!p.model.id.empty())
                        citizen_models.references.push_back({result.citizens.size(),!e.attributes.contains("seed"),override_scale});
                    const auto seed=e.number("seed",float(result.citizens.size()+1),0,10000000);
                    if(seed!=std::floor(seed))throw std::invalid_argument("Expected an integer citizen seed");
                    p.seed=static_cast<unsigned>(seed);
                    p.x=e.number("x",0,-2000,2000);p.z=e.number("z",0,-2000,2000);
                    p.to_x=e.number("toX",p.x,-2000,2000);p.to_z=e.number("toZ",p.z,-2000,2000);
                    p.speed=e.number("speedKmh",5,0,20)/3.6f;
                    p.repeat=e.flag("repeat");
                    if(e.attributes.contains("yaw"))p.yaw=e.number("yaw",0,-360,360);
                    p.loop=e.flag("loop",true);
                    shorthand_animation=e.attributes.contains("animation");
                    if(shorthand_animation)
                        p.animations.emplace_back().file=citizen_clip(result,game,e.get("animation"),true);
                    result.citizens.push_back(std::move(p));
                }else if(parents.back()=="vehicles") {
                    if(e.name!="vehicle")throw std::invalid_argument("Expected a vehicle in vehicles");
                    if(result.vehicles.size()>=24)throw std::invalid_argument("A scene supports up to 24 vehicles");
                    SceneVehicle vehicle;
                    vehicle.id=id;vehicle.from=e.get("from");vehicle.to=e.get("to","");
                    vehicle.script=resource(result,game,e.get("script"));
                    vehicle.speed=e.number("speedKmh",35,1,600);
                    vehicle.offset=e.number("offset",0,0,50000);
                    vehicle.gap=e.number("gap",0,0,25);
                    vehicle.acceleration=e.number("acceleration",0,0,1000);
                    vehicle.braking=e.number("braking",0,0,1000);
                    vehicle.volume=e.number("volume",.15f,0,1);
                    vehicle.sound_role=e.get("soundRole","auto");
                    vehicle.particles=e.flag("particles",true);
                    vehicle.animation=e.flag("animation",true);
                    read_cargo(e,vehicle);
                    result.vehicles.push_back(std::move(vehicle));
                }else if(parents.back()=="buildings") {
                    if(e.name!="building")throw std::invalid_argument("Expected a building in buildings");
                    auto era=e.get("era","default");
                    if(era!="default"&&era!="old"&&era!="mid"&&era!="late")throw std::invalid_argument("Unknown building era "+era);
                    result.buildings.push_back({id,resource(result,game,e.get("renderConfig")),e.placement(),e.number("y",0,-500,500),era});
                }else if(e.name=="signal") {
                    const auto aspect=e.get("aspect","red");
                    if(aspect!="red"&&aspect!="green")throw std::invalid_argument("Signal aspect must be red or green");
                    result.signals.push_back({id,e.get("railway"),e.number("station",0,-500,500),aspect=="red",e.flag("reverse")});
                }else if(e.name=="crossing") {
                    result.crossings.push_back({id,e.get("road"),e.get("railway"),e.get("set",""),e.flag("closed")});
                }else{
                    SceneSegment s;
                    s.id=id;
                    if(e.name=="railway") {
                        s.kind=SceneSegmentKind::Railway;
                        s.height=e.number("height",0,1,100);
                        s.end_height=e.number("endHeight",0,1,100);
                        const auto pillars=e.get("pillars","auto");
                        if(pillars!="auto"&&pillars!="none")
                            throw std::invalid_argument("Railway pillars must be auto or none");
                        s.no_pillars=pillars=="none";
                    }
                    else if(e.name=="junction") {
                        auto kind=e.get("type");
                        if(kind!="T"&&kind!="X")throw std::invalid_argument("Junction type must be T or X");
                        s.kind=kind=="T"?SceneSegmentKind::Tee:SceneSegmentKind::Cross;
                        s.traffic_lights=e.flag("trafficLights");
                        if(s.traffic_lights) {
                            s.green=e.get("green","main");
                            if(s.green!="main"&&s.green!="side"&&s.green!="none")
                                throw std::invalid_argument("Junction green must be main, side or none");
                        }
                    }else if(e.name=="footpath")s.kind=SceneSegmentKind::Footpath;
                    else if(e.name!="road")throw std::invalid_argument("Unknown infrastructure element "+e.name);
                    if(s.kind!=SceneSegmentKind::Railway)s.roadside_objects=e.flag("roadsideObjects",true);
                    s.definition=resource(result,game,e.get("definition"));
                    if(e.name!="junction"&&e.attributes.contains("after")) {
                        s.after=e.get("after");
                        if(e.attributes.contains("x")||e.attributes.contains("z")||e.attributes.contains("yaw"))
                            throw std::invalid_argument("Use either after or x, z and yaw for segment "+s.id);
                    }else s.at=e.placement();
                    s.length=e.number("length",100,1,1000);
                    if(e.name=="junction") {
                        if(e.attributes.contains("curve")||e.attributes.contains("radius"))
                            throw std::invalid_argument("Junctions cannot have curve or radius");
                    } else {
                        const bool has_curve=e.attributes.contains("curve"),has_radius=e.attributes.contains("radius");
                        if(has_curve&&has_radius)throw std::invalid_argument("Specify curve or radius, not both");
                        if(has_curve)s.curve=e.number("curve",0,-180,180);
                        else if(has_radius) {
                            const auto text=e.get("radius");
                            float radius{};
                            const auto parsed=std::from_chars(text.data(),text.data()+text.size(),radius);
                            if(parsed.ec!=std::errc{}||parsed.ptr!=text.data()+text.size()||
                               !std::isfinite(radius)||radius==0)
                                throw std::invalid_argument("Radius must be finite and nonzero");
                            s.curve=s.length/radius*180.0f/std::numbers::pi_v<float>;
                            if(!std::isfinite(s.curve)||s.curve < -180||s.curve > 180)
                                throw std::invalid_argument("Radius produces a curve outside -180..180 degrees");
                        }
                    }
                    if(e.name=="junction"&&s.length<40)throw std::invalid_argument("Junction length must be 40..1000 metres");
                    auto era=e.get("era","default");
                    if(era!="default"&&era!="old"&&era!="mid"&&era!="late")throw std::invalid_argument("Unknown era "+era);
                    s.era.assign(era.begin(),era.end());
                    result.segments.push_back(std::move(s));
                }
            }else if(parents.size()==3&&parents.back()=="list") {
                if(e.name!="model")throw std::invalid_argument("Expected model in citizen list");
                citizen_models.lists.back().models.push_back(read_citizen_model(e,result,game));
            }else if(parents.size()==3&&parents.back()=="citizen") {
                if(e.name!="animation")throw std::invalid_argument("Expected animation in citizen");
                if(shorthand_animation)throw std::invalid_argument("Choose the animation attribute or animation children");
                auto& clips=result.citizens.back().animations;
                if(clips.size()>=64)throw std::invalid_argument("A citizen supports up to 64 animations");
                clips.push_back(read_animation(e,result,game));
            }else if(parents.size()==3&&parents.back()=="plaza") {
                if(e.name!="point"||!e.attributes.contains("x")||!e.attributes.contains("z"))
                    throw std::invalid_argument("Expected a plaza point with x and z");
                auto& plaza=result.plazas.back();
                if(plaza.length>0)throw std::invalid_argument("Use either a plaza rectangle or brush points");
                if(++plaza_points>32768)throw std::invalid_argument("A scene supports up to 32768 plaza brush points");
                plaza.points.push_back({e.number("x",0,-2000,2000),e.number("z",0,-2000,2000)});
            }else if(parents.size()==3&&parents.back()=="railway") {
                auto& s=result.segments.back();
                if(e.name!="pillar"||!e.attributes.contains("station"))
                    throw std::invalid_argument("Expected a pillar with a station in railway");
                if(s.no_pillars)throw std::invalid_argument("Cannot add a pillar with pillars=none");
                const float station=e.number("station",0,-s.length*.5f,s.length*.5f);
                if(s.pillar_stations.size()>=256||std::ranges::any_of(s.pillar_stations,
                    [station](float other){return std::abs(station-other)<.01f;}))
                    throw std::invalid_argument(s.id+" accepts up to 256 distinct pillar stations");
                s.pillar_stations.push_back(station);
            }else if(parents.size()==3&&parents.back()=="camera") {
                auto& camera=result.cameras.back();
                if(e.name!="key"||camera.keys.size()>=4096)
                    throw std::invalid_argument("Expected up to 4096 camera keys");
                if(!e.attributes.contains("time"))throw std::invalid_argument("Missing camera key time");
                SceneCameraKey k=camera.keys.empty()?SceneCameraKey{}:camera.keys.back();
                k.time=e.number("time",0,0,86400);
                if(!camera.keys.empty()&&k.time<=camera.keys.back().time)
                    throw std::invalid_argument("Camera key times must increase");
                if(camera.keys.empty()) {
                    for(auto attr:{"x","y","z"})if(!e.attributes.contains(attr))
                        throw std::invalid_argument("The first camera key needs x, y and z");
                    if(camera.target.empty()) {
                        for(auto attr:{"lookX","lookY","lookZ"})if(!e.attributes.contains(attr))
                            throw std::invalid_argument("Supply a target vehicle or lookX, lookY and lookZ");
                    }else k.aim.y=2;
                }
                k.eye={e.number("x",k.eye.x,-10000,10000),e.number("y",k.eye.y,-10000,10000),e.number("z",k.eye.z,-10000,10000)};
                if(camera.target.empty()) {
                    k.aim={e.number("lookX",k.aim.x,-10000,10000),e.number("lookY",k.aim.y,-10000,10000),e.number("lookZ",k.aim.z,-10000,10000)};
                }else {
                    k.aim={e.number("side",k.aim.x,-4000,4000),e.number("height",k.aim.y,-4000,4000),e.number("lead",k.aim.z,-4000,4000)};
                }
                if((camera.target.empty()||camera.follow)&&k.eye.x==k.aim.x&&k.eye.y==k.aim.y&&k.eye.z==k.aim.z)
                    throw std::invalid_argument("Camera eye and aim coincide");
                k.fov=e.number("fov",k.fov,camera_min_fov_degrees,camera_max_fov_degrees);
                auto ease=e.get("ease","linear");
                if(ease=="smooth")k.ease=SceneCameraKey::Ease::Smooth;
                else if(ease=="hold")k.ease=SceneCameraKey::Ease::Hold;
                else if(ease=="linear")k.ease=SceneCameraKey::Ease::Linear;
                else throw std::invalid_argument("Camera ease must be linear, smooth or hold");
                camera.keys.push_back(k);
            }else if(parents.size()==3&&parents.back()=="vehicle") {
                if(e.name!="wagon"||result.vehicles.empty())
                    throw std::invalid_argument("Expected a wagon in vehicle");
                auto& vehicle=result.vehicles.back();
                const auto count=e.number("count",1,1,31);
                if(count!=std::floor(count))throw std::invalid_argument("Wagon count must be an integer");
                const auto total=std::accumulate(vehicle.wagons.begin(),vehicle.wagons.end(),0u,
                    [](unsigned sum,const auto& wagon){return sum+wagon.count;});
                if(total+static_cast<unsigned>(count)>31)
                    throw std::invalid_argument("A vehicle can have up to 31 trailing wagons");
                auto& wagon=vehicle.wagons.emplace_back();
                wagon.script=resource(result,game,e.get("script"));
                wagon.count=static_cast<unsigned>(count);
                read_cargo(e,wagon,vehicle.cargo.has_value());
            }else throw std::invalid_argument("Unexpected child element "+e.name);
            e.finish();
            if(!reader->IsEmptyElement())parents.push_back(e.name);
        }
        check(hr);
    }catch(const std::exception& error) {
        UINT line{};reader->GetLineNumber(&line);
        throw std::invalid_argument("Scene XML line "+std::to_string(line)+": "+error.what());
    }
    if(!sections.contains("world"))throw std::invalid_argument("Scene requires a world section");
    citizen_models.resolve(result.citizens);
    for(const auto& camera:result.cameras) {
        if(camera.keys.empty())throw std::invalid_argument("Camera "+camera.id+" has no keys");
        if(!camera.target.empty()&&std::ranges::find(result.vehicles,camera.target,&SceneVehicle::id)==result.vehicles.end())
            throw std::invalid_argument("Unknown target vehicle "+camera.target+" for "+camera.id);
    }
    if(!result.default_camera.empty()&&std::ranges::find(result.cameras,result.default_camera,&SceneCamera::id)==result.cameras.end())
        throw std::invalid_argument("Unknown active camera "+result.default_camera);
    if(!result.start_camera.empty()) {
        const auto start=std::ranges::find(result.cameras,result.start_camera,&SceneCamera::id);
        if(start==result.cameras.end()||!start->target.empty()||start->keys.size()!=1)
            throw std::invalid_argument("The start camera needs one fixed key and no vehicle target.");
    }
    resolve(result);
    return result;
}
}
