#include "vehicle_preview.h"
#include <algorithm>
#include <array>
#include <charconv>
#include <chrono>
#include <cmath>
#include <cstring>
#include <fstream>
#include <limits>
#include <map>
#include <mutex>
#include <set>
#include <sstream>
#include <stdexcept>
#include <string_view>

namespace native_viewer {
namespace {
namespace fs=std::filesystem;
constexpr std::size_t max_file_bytes=512*1024, max_directories=4096, max_diagnostics=80;
using Rows=std::vector<std::vector<std::string>>;
std::string lower(std::string s) { for(auto& c:s)if(c>='A'&&c<='Z')c+=32;return s; }
std::string upper(std::string s) { for(auto& c:s)if(c>='a'&&c<='z')c-=32;return s; }
void diagnostic(std::vector<std::string>& out,const std::string& text) { if(out.size()<max_diagnostics)out.push_back(text); }
std::string read(const fs::path& file) {
    std::error_code ec;const auto size=fs::file_size(file,ec);
    if(ec||size>max_file_bytes)throw std::runtime_error("missing or oversized file: "+file.string());
    std::ifstream stream(file,std::ios::binary);std::string result(static_cast<std::size_t>(size),'\0');
    if(!stream||!stream.read(result.data(),static_cast<std::streamsize>(result.size())))throw std::runtime_error("cannot read "+file.string());
    if(result.find('\0')!=std::string::npos)throw std::runtime_error("NUL in "+file.string());
    if(result.starts_with("\xEF\xBB\xBF"))result.erase(0,3);return result;
}
std::string trim(std::string s) {
    const auto first=s.find_first_not_of(" \t\r\n");if(first==std::string::npos)return {};
    return s.substr(first,s.find_last_not_of(" \t\r\n")-first+1);
}
std::vector<std::string> words(const std::string& line) {
    std::vector<std::string> out;std::string value;bool quoted=false,started=false;
    for(std::size_t i=0;i<line.size();++i) {
        const char c=line[i];
        if(!quoted&&c=='/'&&i+1<line.size()&&line[i+1]=='/')break;
        if(c=='"'){quoted=!quoted;started=true;continue;}
        if(!quoted&&(c==' '||c=='\t'||c=='\r')){if(started){out.push_back(value);value.clear();started=false;}continue;}
        value+=c;started=true;
    }
    if(quoted)throw std::runtime_error("unterminated quoted operand");
    if(started)out.push_back(value);return out;
}
Rows rows(const fs::path& file) {
    Rows result;std::istringstream stream(read(file));std::string line;unsigned line_number=0;
    while(std::getline(stream,line)) {
        ++line_number;line=trim(line);if(line.empty()||line[0]=='#'||line[0]==';'||line.starts_with("//"))continue;
        try { auto tokens=words(line);if(!tokens.empty()){tokens[0]=upper(tokens[0]);result.push_back(std::move(tokens));} }
        catch(const std::exception& e){throw std::runtime_error(file.string()+":"+std::to_string(line_number)+": "+e.what());}
    }
    return result;
}
int integer(const std::string& s) {
    int value{};const auto [end,error]=std::from_chars(s.data(),s.data()+s.size(),value);
    if(error!=std::errc{}||end!=s.data()+s.size())throw std::runtime_error("invalid integer: "+s);return value;
}
float number(std::string s) {
    std::replace(s.begin(),s.end(),',','.');float value{};
    const auto [end,error]=std::from_chars(s.data(),s.data()+s.size(),value);
    if(error!=std::errc{}||end!=s.data()+s.size()||!std::isfinite(value))throw std::runtime_error("invalid number: "+s);return value;
}
bool contained(const fs::path& child,const fs::path& root) {
    const auto relative=child.lexically_relative(root);
    return !relative.empty()&&!relative.is_absolute()&&*relative.begin()!=L"..";
}
fs::path asset(const fs::path& media,std::string value) {
    std::replace(value.begin(),value.end(),'\\','/');fs::path relative(std::u8string(reinterpret_cast<const char8_t*>(value.data()),value.size()));
    if(relative.empty()||relative.is_absolute()||relative.has_root_name())throw std::runtime_error("asset must be media-relative: "+value);
    std::error_code ec;const auto path=fs::weakly_canonical(media/relative,ec);
    if(ec||!contained(path,media)||!fs::is_regular_file(path,ec)||ec)throw std::runtime_error("missing or escaped asset: "+value);
    return path;
}
bool mesh_header(const fs::path& path) {
    std::ifstream stream(path,std::ios::binary);std::array<char,20> bytes{};
    return stream.read(bytes.data(),bytes.size())&&
        (std::memcmp(bytes.data(),"B3DMH",5)==0||std::memcmp(bytes.data(),"fromObj",7)==0);
}
void material(const fs::path& path,const fs::path& media) {
    bool diffuse=false;
    for(const auto& row:rows(path))if(row[0]=="$TEXTURE"||row[0]=="$TEXTURE_MTL"||row[0]=="$TEXTURE_NOMIP"||row[0]=="$TEXTURE_NOMIP_MTL"||row[0]=="$TEXTURECUBE") {
        if(row.size()<3)throw std::runtime_error("incomplete texture in "+path.string());
        const bool local=row[0]=="$TEXTURE_MTL"||row[0]=="$TEXTURE_NOMIP_MTL";
        (void)asset(media,local?(path.parent_path().lexically_relative(media)/fs::path(row[2])).generic_string():row[2]);
        if(integer(row[1])==0)diffuse=true;
    }
    if(!diffuse)throw std::runtime_error("no diffuse texture in "+path.string());
}
struct Script {
    fs::path directory;std::string id,type,transport;int start{};bool availability{},tram{},powered{};
    std::optional<std::pair<std::string,float>> joint;
    struct Horse {float x{},y{},z{};std::string reference;};
    std::vector<Horse> horses;
    std::string horse_mesh,horse_material;
    std::vector<VehiclePreviewLight> lights;
};
Script script(const fs::path& file,const fs::path& media) {
    Script result;result.directory=file.parent_path();result.id=result.directory.lexically_relative(media).generic_string();
    std::set<std::string> singletons;
    for(const auto& row:rows(file)) {
        const auto& token=row[0];
        if(token=="$TYPE"||token=="$AVAILABLE"||token=="$RESOURCE_TRANSPORT_TYPE"||token=="$JOINT"||token=="$HORSE_MATERIAL")
            if(!singletons.insert(token).second)throw std::runtime_error("duplicate "+token+" in "+file.string());
        if(token=="$TYPE") {if(row.size()!=2)throw std::runtime_error("invalid TYPE");result.type=upper(row[1]);}
        else if(token=="$AVAILABLE") {
            if(row.size()!=3)throw std::runtime_error("invalid AVAILABLE");const auto start=number(row[1]),end=number(row[2]);
            if(start!=std::trunc(start)||end!=std::trunc(end)||start<0||start>10000||end<start||end>10000)throw std::runtime_error("invalid availability years");
            result.start=static_cast<int>(start);result.availability=true;
        } else if(token=="$RESOURCE_TRANSPORT_TYPE") {if(row.size()!=2)throw std::runtime_error("invalid transport type");result.transport=upper(row[1]);}
        else if(token=="$TRAINGROUP_TRAM")result.tram=true;
        else if(token=="$MOVEMENT_POWER_KW") {if(row.size()<2)throw std::runtime_error("invalid power");result.powered=number(row[1])>0;}
        else if(token=="$JOINT") {if(row.size()!=4)throw std::runtime_error("invalid JOINT");result.joint=std::pair{row[1],number(row[2])};(void)number(row[3]);}
        else if(token=="$LIGHT_FORWARD"||token=="$LIGHT_BACKWARD") {
            // Native scripts sometimes carry unmarked notes after the XYZ.
            if(row.size()<4||result.lights.size()>=64)throw std::runtime_error("invalid vehicle light");
            result.lights.push_back({number(row[1]),number(row[2]),number(row[3]),token=="$LIGHT_BACKWARD"});
        }
        else if(token=="$HORSE") {
            if(row.size()!=5||result.horses.size()>=16)throw std::runtime_error("invalid HORSE");
            result.horses.push_back({number(row[1]),number(row[2]),number(row[3]),row[4]});
        } else if(token=="$HORSE_MATERIAL") {if(row.size()!=2)throw std::runtime_error("invalid horse material");result.horse_material=row[1];}
        else if(token=="$HORSE_MESH") {
            if(row.size()!=4)throw std::runtime_error("invalid horse mesh");
            const auto state=integer(row[1]);if(state==0){if(!result.horse_mesh.empty())throw std::runtime_error("duplicate idle horse mesh");result.horse_mesh=row[2];}
        }
    }
    return result;
}
std::optional<VehiclePreviewKind> kind(const Script& value) {
    if(value.tram&&value.powered)return VehiclePreviewKind::Tram;
    if(value.type!="VEHICLETYPE_ROAD")return {};
    const auto name=lower(value.directory.filename().string());
    // Native catalogue's trolley examples use the bust_ family. Keeping the
    // family filter avoids presenting electric cargo trucks as trolleybuses.
    if(name.starts_with("bust_")&&value.transport=="RESOURCE_TRANSPORT_PASSANGER")return VehiclePreviewKind::Trolley;
    if((name.starts_with("open_")||name.starts_with("covered_")||name.starts_with("gravel_")||name=="h_open")&&
        (value.transport=="RESOURCE_TRANSPORT_OPEN"||value.transport=="RESOURCE_TRANSPORT_COVERED"||value.transport=="RESOURCE_TRANSPORT_GRAVEL"))return VehiclePreviewKind::Truck;
    return {};
}
fs::path horse_reference(const fs::path& media,std::string reference) {
    // Native DLC source prefixes are registry identities, not directories.
    if(reference.empty()||reference.find_first_not_of("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789_-.")!=std::string::npos||reference=="..")throw std::runtime_error("invalid horse reference");
    const auto folded=lower(reference);
    for(int dlc=2;dlc<=4;++dlc) {
        const auto prefix="dlc"+std::to_string(dlc)+"_";
        if(folded.starts_with(prefix))return media/("dlc"+std::to_string(dlc))/"vehicles"/reference.substr(prefix.size())/"script.ini";
    }
    return media/"vehicles"/reference/"script.ini";
}
std::vector<fs::path> materials(const Script& value,const fs::path& media) {
    std::vector<fs::path> result;const auto base=asset(media,(value.directory/"material.mtl").lexically_relative(media).generic_string());
    material(base,media);result.push_back(base);
    for(unsigned i=1;i<32;++i){const auto candidate=value.directory/("material_"+std::to_string(i)+".mtl");if(fs::is_regular_file(candidate)){try{const auto variant=asset(media,candidate.lexically_relative(media).generic_string());material(variant,media);result.push_back(variant);}catch(...) {}}}
    return result;
}
std::vector<VehiclePreviewAssembly> assemblies(const Script& value,const fs::path& media) {
    const auto primary=asset(media,(value.directory/"main.nmf").lexically_relative(media).generic_string());
    if(!mesh_header(primary))throw std::runtime_error("missing or invalid primary mesh: "+value.id);
    // Joint poses are deliberately limited to the known native horse-cart
    // example. Other articulated traffic is unnecessary for a static preview.
    if(value.joint&&value.horses.empty())return {};
    auto variants=materials(value,media);std::vector<VehiclePreviewPart> extra;
    if(value.joint) {
        const auto joint=asset(media,value.joint->first);if(!mesh_header(joint))throw std::runtime_error("invalid joint mesh");
        VehiclePreviewPart part;part.mesh_path=joint;part.material_path=variants.front();part.joint_offset=value.joint->second;extra.push_back(std::move(part));
    }
    for(const auto& horse:value.horses) {
        if(horse.reference=="single")throw std::runtime_error("standalone horse is not a cargo example");
        const auto source=horse_reference(media,horse.reference);
        std::error_code ec;const auto canonical=fs::weakly_canonical(source,ec);
        if(ec||!contained(canonical,media))throw std::runtime_error("escaped horse reference");
        const auto definition=script(canonical,media);
        if(definition.horse_mesh.empty()||definition.horse_material.empty())throw std::runtime_error("horse reference has no idle model/material");
        VehiclePreviewPart part;part.mesh_path=asset(media,definition.horse_mesh);part.material_path=asset(media,definition.horse_material);
        if(!mesh_header(part.mesh_path))throw std::runtime_error("invalid horse mesh");material(part.material_path,media);
        part.x=-horse.x;part.y=horse.y;part.z=horse.z;part.lights=definition.lights;extra.push_back(std::move(part));
    }
    std::vector<VehiclePreviewAssembly> result;
    for(const auto& variant:variants) {
        VehiclePreviewAssembly assembly;assembly.id=value.id+":"+variant.filename().string();assembly.start_year=value.start;
        VehiclePreviewPart body;body.mesh_path=primary;body.material_path=variant;body.lights=value.lights;assembly.parts.push_back(std::move(body));
        assembly.parts.insert(assembly.parts.end(),extra.begin(),extra.end());result.push_back(std::move(assembly));
    }
    return result;
}
struct Era {int before{},first{},last{},from{};};
Era eras(const fs::path& runtime) {
    std::map<std::string,std::string> values;std::istringstream stream(read(runtime/"config/core/settings.ini"));std::string line;
    while(std::getline(stream,line)) {
        line=trim(line);if(line.empty()||line[0]=='#')continue;
        const auto equal=line.find('=');if(equal==std::string::npos||equal==0)throw std::runtime_error("Core settings requires key=value");
        auto key=lower(trim(line.substr(0,equal))),value=trim(line.substr(equal+1));
        // Other Core options, such as an empty hideDLC list, have their own syntax.
        if(key!="eraon"&&key!="old"&&key!="mid"&&key!="late")continue;
        if(value.empty())throw std::runtime_error("empty Core era setting");
        if(value.starts_with('"')){if(value.size()<2||!value.ends_with('"'))throw std::runtime_error("unterminated Core quote");value=value.substr(1,value.size()-2);}
        if(value.find('"')!=std::string::npos||!values.emplace(key,value).second)throw std::runtime_error("duplicate or malformed Core setting");
    }
    if(values.contains("eraon")&&lower(values.at("eraon"))!="0"&&lower(values.at("eraon"))!="1"&&lower(values.at("eraon"))!="true"&&lower(values.at("eraon"))!="false")throw std::runtime_error("invalid eraOn");
    if(!values.contains("old")||!values.contains("mid")||!values.contains("late"))throw std::runtime_error("Core era ranges unavailable");
    const auto old=upper(values.at("old")),mid=values.at("mid"),late=upper(values.at("late"));
    const auto split=mid.find('_');if(!old.starts_with("BEFORE_")||!late.starts_with("FROM_")||split==std::string::npos)throw std::runtime_error("invalid Core era ranges");
    Era result{integer(old.substr(7)),integer(mid.substr(0,split)),integer(mid.substr(split+1)),integer(late.substr(5))};
    if(result.first>result.last||result.before!=result.first||static_cast<std::int64_t>(result.last)+1!=result.from)throw std::runtime_error("Core era ranges have gaps or overlap");
    return result;
}
std::uint64_t mixed(std::uint64_t x) {x+=0x9e3779b97f4a7c15ULL;x=(x^(x>>30))*0xbf58476d1ce4e5b9ULL;x=(x^(x>>27))*0x94d049bb133111ebULL;return x^(x>>31);}
}

bool is_vehicle_model(const std::filesystem::path& model) {
    const auto file=model.parent_path()/"script.ini";
    std::error_code error;
    if(!std::filesystem::is_regular_file(file,error))return false;
    try {
        const auto definition=rows(file);
        std::optional<std::string> type;
        for(const auto& row:definition)if(row[0]=="$TYPE") {
            if(type||row.size()!=2)return false;
            type=upper(row[1]);
        }
        constexpr std::string_view prefix="VEHICLETYPE_";
        return type&&type->starts_with(prefix)&&type->size()>prefix.size();
    } catch(const std::runtime_error&) {
        return false;
    }
}

std::optional<VehiclePreviewAssembly> load_eps_p30_preview(const std::filesystem::path& head, const std::filesystem::path& media_root) {
    try {
        const auto media = fs::weakly_canonical(media_root);
        const std::string pack = "9000000046/";
        std::vector<std::pair<fs::path, bool>> cars{{head, false}};
        for (const auto& row : rows(head / "script.ini")) {
            const bool reverse = row[0] == "$TRAINSET_REVERSE";
            if (row[0] != "$TRAINSET" && !reverse) continue;
            if (row.size() != 2 || !row[1].starts_with(pack) || cars.size() >= 16) return std::nullopt;
            const auto script = asset(media, "workshop_wip/" + row[1] + "/script.ini");
            cars.emplace_back(script.parent_path(), reverse);
        }
        VehiclePreviewAssembly consist;
        consist.id = "intamin_p30_eps";
        float rear = 0.f;
        float front = 0.f;
        for (const auto& [directory, reverse] : cars) {
            VehiclePreviewPart part;
            part.mesh_path = asset(directory, "main.nmf");
            part.material_path = asset(directory, "material.mtl");
            if (directory != head) material(part.material_path, media);
            const auto bbox = asset(directory, "bbox.bin");
            std::ifstream input(bbox, std::ios::binary);
            std::array<float, 6> bounds{};
            if (!input.read(reinterpret_cast<char*>(bounds.data()), sizeof(bounds)) ||
                input.peek() != std::char_traits<char>::eof()) return std::nullopt;
            // These cached bounds already include the native coupling corrections.
            if (!std::isfinite(bounds[2]) || !std::isfinite(bounds[5]) || bounds[2] >= bounds[5])
                return std::nullopt;
            const float min_z = reverse ? -bounds[5] : bounds[2];
            const float max_z = reverse ? -bounds[2] : bounds[5];
            const bool first = consist.parts.empty();
            part.z = first ? 0.f : rear - max_z;
            part.yaw_degrees = reverse ? 180.f : 0.f;
            if (first) front = max_z;
            rear = part.z + min_z;
            consist.parts.push_back(std::move(part));
        }
        const float centre = (front + rear) * .5f;
        for (auto& part : consist.parts) part.z -= centre;
        return consist;
    } catch (const std::runtime_error&) {
        return std::nullopt;
    }
}

struct VehiclePreviewCatalogue::Data {
    struct Entry {VehiclePreviewKind kind;VehiclePreviewAssembly assembly;};
    std::vector<Entry> entries;std::vector<std::string> diagnostics;
};
namespace {
struct Cached {std::shared_ptr<const void> data;std::chrono::steady_clock::time_point read_at;};
// Constructor calls during debounced road refreshes share immutable metadata.
// A bounded thirty-second refresh observes native script/asset edits without
// scanning and decoding every vehicle for every lane or camera change.
std::mutex cache_mutex;
std::map<fs::path,Cached> cache;
}
VehiclePreviewCatalogue::VehiclePreviewCatalogue(const fs::path& media_root,const fs::path& runtime) {
    try {const auto e=eras(runtime);old_before_=e.before;mid_first_=e.first;mid_last_=e.last;late_from_=e.from;}
    catch(const std::exception& e){diagnostic(diagnostics_,std::string("Vehicle preview eras unavailable: ")+e.what());}
    try {
        const auto media=fs::weakly_canonical(media_root);const auto now=std::chrono::steady_clock::now();const std::lock_guard lock(cache_mutex);
        if(auto entry=cache.find(media);entry!=cache.end()&&now-entry->second.read_at<std::chrono::seconds(30))data_=std::static_pointer_cast<const Data>(entry->second.data);
        else {
            auto data=std::make_shared<Data>();std::vector<fs::path> directories;
            for(const auto* root:{"vehicles","trains","dlc2/vehicles","dlc2/trains","dlc3/vehicles","dlc3/trains","dlc4/vehicles","dlc4/trains"}) {
                std::error_code ec;fs::directory_iterator cursor(media/root,fs::directory_options::skip_permission_denied,ec),end;
                for(;!ec&&cursor!=end;cursor.increment(ec)) {
                    if(directories.size()>=max_directories)throw std::runtime_error("native vehicle directory limit exceeded");
                    if(cursor->is_directory(ec)&&!cursor->is_symlink(ec)&&fs::is_regular_file(cursor->path()/"script.ini",ec))directories.push_back(cursor->path());
                }
            }
            std::sort(directories.begin(),directories.end());
            for(const auto& directory:directories)try {
                const auto name=lower(directory.filename().string());
                // Script tag discovery covers powered trams in the train trees;
                // native truck/trolley family names bound road candidate reads.
                if(directory.parent_path().filename()!="trains"&&!name.starts_with("russian_tram")&&!name.starts_with("bust_")&&!name.starts_with("open_")&&!name.starts_with("covered_")&&!name.starts_with("gravel_")&&name!="h_open")continue;
                const auto value=script(asset(media,(directory/"script.ini").lexically_relative(media).generic_string()),media);const auto selected=kind(value);if(!selected)continue;
                if(!value.availability){diagnostic(data->diagnostics,"Missing availability: "+value.id);continue;}
                for(auto& assembly:assemblies(value,media))data->entries.push_back({*selected,std::move(assembly)});
            } catch(const std::exception& e){diagnostic(data->diagnostics,directory.string()+": "+e.what());}
            data_=data;if(cache.size()>=8)cache.erase(cache.begin());cache[media]={data,now};
        }
        for(const auto& message:data_->diagnostics)diagnostic(diagnostics_,message);
    } catch(const std::exception& e){diagnostic(diagnostics_,std::string("Vehicle preview catalogue unavailable: ")+e.what());}
}
std::vector<VehiclePreviewAssembly> VehiclePreviewCatalogue::candidates(VehiclePreviewKind kind,const std::wstring& requested)const {
    std::vector<VehiclePreviewAssembly> result;if(!data_||!old_before_)return result;
    const auto era=requested==L"default"?L"mid":requested;
    for(const auto& value:data_->entries)if(value.kind==kind) {
        const auto year=value.assembly.start_year;
        if((era==L"old"&&year<*old_before_)||(era==L"mid"&&year>=*mid_first_&&year<=*mid_last_)||(era==L"late"&&year>=*late_from_))result.push_back(value.assembly);
    }
    return result;
}
std::optional<VehiclePreviewAssembly> VehiclePreviewCatalogue::select(VehiclePreviewKind kind,const std::wstring& era,std::uint64_t seed)const {
    auto choices=candidates(kind,era);if(choices.empty())return {};return choices[static_cast<std::size_t>(mixed(seed)%choices.size())];
}
void VehiclePreviewCatalogue::clear_cache(){const std::lock_guard lock(cache_mutex);cache.clear();}
}
