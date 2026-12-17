#include "scene_file.h"
#include "scene_curve.h"
#include "time_of_day.h"
#include <windows.h>
#include <shlwapi.h>
#include <xmllite.h>
#include <wrl/client.h>
#include <algorithm>
#include <charconv>
#include <cmath>
#include <fstream>
#include <map>
#include <numbers>
#include <numeric>
#include <set>
#include <stdexcept>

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
            if(attributes.size()>=16)throw std::invalid_argument("Too many attributes");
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
            throw std::invalid_argument("Invalid "+name+" "+key+" (expected "+std::to_string(int(low))+".."+std::to_string(int(high))+")");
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

fs::path resource(const SceneFile& scene,const fs::path& game,const std::string& value) {
    auto path=fs::u8path(value);
    if(path.is_absolute())return path.lexically_normal();
    const auto first=*path.begin();
    if(first.has_root_name()||path.has_root_directory())throw std::invalid_argument("Use a full path or a relative file name");
    bool installed=_wcsicmp(first.c_str(),L"WorldOverhaul")==0||_wcsicmp(first.c_str(),L"media_soviet")==0;
    return ((installed?game:scene.file.parent_path())/path).lexically_normal();
}
constexpr float radians=std::numbers::pi_v<float>/180;
ScenePlacement at_station(const SceneSegment& segment,float station) {
    const auto frame=scene_curve_frame(segment.length,segment.curve,station);
    const float yaw=segment.at.yaw*radians;
    return {segment.at.x+frame.x*std::cos(yaw)+frame.z*std::sin(yaw),
            segment.at.z-frame.x*std::sin(yaw)+frame.z*std::cos(yaw),
            segment.at.yaw+segment.curve*(station/segment.length)};
}

void resolve(SceneFile& scene) {
    std::map<std::string,SceneSegment*> links;
    for(auto& segment:scene.segments) {
        links.emplace(segment.id,&segment);
        segment.first_length=segment.length;
    }
    // Resolve chains independently of XML order. A segment entering a bend
    // starts half a sweep before its midpoint heading.
    std::set<std::string> active,placed;
    const auto place=[&](auto& self,SceneSegment& segment)->void {
        if(segment.after.empty()||placed.contains(segment.id))return;
        if(!active.insert(segment.id).second)
            throw std::invalid_argument("Circular segment placement at "+segment.id);
        auto it=links.find(segment.after);
        if(it==links.end()||(segment.kind==SceneSegmentKind::Railway)!=(it->second->kind==SceneSegmentKind::Railway))
            throw std::invalid_argument(segment.id+" needs a matching road or railway after which to start");
        auto& previous=*it->second;
        self(self,previous);
        if(!segment.height)segment.height=previous.height;
        if(segment.height!=previous.height)
            throw std::invalid_argument(segment.id+" must keep the height of "+previous.id+" (no ramps)");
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
    for(const auto& v:scene.vegetation)
        in_world(v.id,std::abs(v.x)+v.half_width(),std::abs(v.z)+v.half_length());
    for(const auto& p:scene.citizens) {
        in_world(p.id,p.x,p.z);in_world(p.id,p.to_x,p.to_z);
    }
    for(const auto& s:scene.segments) {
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
                throw std::invalid_argument("Crossing "+c.id+" needs a straight "+
                    (kind==SceneSegmentKind::Road?"road":"railway")+" named "+id);
            if(found->second->curve!=0)
                throw std::invalid_argument("Crossing "+c.id+" cannot use curved segment "+id+
                    "; put a straight segment at the crossing");
            return *found->second;
        };
        const auto& road=find(c.road,SceneSegmentKind::Road);
        const auto& rail=find(c.railway,SceneSegmentKind::Railway);
        if(rail.height)throw std::invalid_argument("Crossing "+c.id+" needs ground rail. Omit crossing for an overpass.");
        if(!used.emplace(c.road,c.railway).second)throw std::invalid_argument("Duplicate crossing "+c.id);
        // Dot products give signed distances from each midpoint for a right-angle intersection.
        const float a=road.at.yaw*radians,b=rail.at.yaw*radians;
        if(std::abs(std::cos(a-b))>.00001f)
            throw std::invalid_argument("Crossing "+c.id+" requires a perpendicular road and railway");
        const float dx=rail.at.x-road.at.x,dz=rail.at.z-road.at.z;
        c.road_station=dx*std::sin(a)+dz*std::cos(a);
        c.rail_station=-dx*std::sin(b)-dz*std::cos(b);
        if(std::abs(c.road_station)>=road.length*.5f||std::abs(c.rail_station)>=rail.length*.5f)
            throw std::invalid_argument("The segments for crossing "+c.id+" do not intersect");
        c.at={road.at.x+c.road_station*std::sin(a),road.at.z+c.road_station*std::cos(a),road.at.yaw};
    }
}
} // namespace

SceneFile read_scene_file(const fs::path& file,const fs::path& game) {
    SceneFile result;
    result.file=fs::absolute(file).lexically_normal();
    std::ifstream input(result.file,std::ios::binary|std::ios::ate);
    if(!input)throw std::runtime_error("Cannot open scene file");
    auto size=input.tellg();
    if(size<=0||size>1024*1024)throw std::invalid_argument("Expected a nonempty scene file up to 1 MiB");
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
    unsigned tree_total=0;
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
                }else if(e.name=="cameras")result.default_camera=e.get("active","");
                else if(e.name!="infrastructure"&&e.name!="buildings"&&e.name!="vehicles"&&e.name!="citizens"&&e.name!="vegetation")
                    throw std::invalid_argument("Unknown scene section "+e.name);
            }else if(parents.size()==2&&parents.back()!="world") {
                auto id=e.get("id");
                if(id.size()>48||id.find_first_not_of("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789-_.")!=std::string::npos||
                    !ids.insert(id).second)throw std::invalid_argument("Invalid or duplicate scene ID "+id);
                if(ids.size()>512)throw std::invalid_argument("Scene exceeds 512 items");
                if(parents.back()=="cameras") {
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
                            const auto count=e.number("count",1,1,4096);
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
                        if(tree_total>4096)throw std::invalid_argument("Vegetation exceeds 4096 trees");
                    }
                    result.vegetation.push_back(std::move(v));
                }else if(parents.back()=="citizens") {
                    if(e.name!="citizen")throw std::invalid_argument("Expected a citizen in citizens");
                    if(result.citizens.size()>=64)throw std::invalid_argument("A scene supports up to 64 citizens");
                    SceneCitizen p;p.id=id;
                    auto era=e.get("era","default");
                    if(era!="default"&&era!="old"&&era!="mid"&&era!="late")throw std::invalid_argument("Unknown era "+era);
                    p.era.assign(era.begin(),era.end());
                    const auto seed=e.number("seed",float(result.citizens.size()+1),0,10000000);
                    if(seed!=std::floor(seed))throw std::invalid_argument("Expected an integer citizen seed");
                    p.seed=static_cast<unsigned>(seed);
                    p.x=e.number("x",0,-2000,2000);p.z=e.number("z",0,-2000,2000);
                    p.to_x=e.number("toX",p.x,-2000,2000);p.to_z=e.number("toZ",p.z,-2000,2000);
                    p.speed=e.number("speedKmh",5,0,20)/3.6f;
                    p.repeat=e.flag("repeat");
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
                    result.vehicles.push_back(std::move(vehicle));
                }else if(parents.back()=="buildings") {
                    if(e.name!="building")throw std::invalid_argument("Expected a building in buildings");
                    result.buildings.push_back({id,resource(result,game,e.get("renderConfig")),e.placement(),e.number("y",0,-500,500)});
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
                    }else if(e.name!="road")throw std::invalid_argument("Unknown infrastructure element "+e.name);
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
                vehicle.wagons.push_back({resource(result,game,e.get("script")),static_cast<unsigned>(count)});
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
    for(const auto& camera:result.cameras) {
        if(camera.keys.empty())throw std::invalid_argument("Camera "+camera.id+" has no keys");
        if(!camera.target.empty()&&std::ranges::find(result.vehicles,camera.target,&SceneVehicle::id)==result.vehicles.end())
            throw std::invalid_argument("Unknown target vehicle "+camera.target+" for "+camera.id);
    }
    if(!result.default_camera.empty()&&std::ranges::find(result.cameras,result.default_camera,&SceneCamera::id)==result.cameras.end())
        throw std::invalid_argument("Unknown active camera "+result.default_camera);
    resolve(result);
    return result;
}
}
