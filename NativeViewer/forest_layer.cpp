#include "forest_layer.h"
#include "forest_limits.h"
#include "engine_host.h"
#include "world_light_renderer.h"
#include "graphics_settings.h"
#include "native_shadow.h"
#include <algorithm>
#include <array>
#include <cmath>
#include <cstring>
#include <filesystem>
#include <fstream>
#include <exception>
#include <map>
#include <set>
#include <stdexcept>

namespace native_viewer {
namespace {
using Vec = SceneVector;
enum class TreeSeasonIndex : int { Base = 1, Fall = 2, Winter = 3 };
int native_season(SceneSeason season) {
    return static_cast<int>(season==SceneSeason::Grow?TreeSeasonIndex::Base:
        season==SceneSeason::Harvest?TreeSeasonIndex::Fall:TreeSeasonIndex::Winter);
}
template<class F> F vslot(void* p, std::size_t offset) {
    return reinterpret_cast<F>((*static_cast<void***>(p))[offset / sizeof(void*)]);
}
bool valid(Vec p) {
    return std::isfinite(p.x) && std::isfinite(p.y) && std::isfinite(p.z) &&
        std::abs(p.x) <= 1000000.f && std::abs(p.y) <= 1000000.f && std::abs(p.z) <= 1000000.f;
}
void append_u32(std::string& out, std::uint32_t v) {
    for (unsigned i=0;i<4;++i) out.push_back(static_cast<char>((v>>(i*8))&0xff));
}
void append_float(std::string& out, float v) {
    std::uint32_t bits{}; std::memcpy(&bits,&v,sizeof(bits)); append_u32(out,bits);
}
}

struct ForestLayer::Impl {
    EngineHost* host{};
    TerrainScene* scene{};
    PreparedTreeCatalogue prepared;
    alignas(16) std::array<std::byte,0x210> forest{};
    alignas(16) std::array<std::byte,0x10710> billboard{};
    bool forest_constructed{}, forest_initialized{}, billboard_constructed{}, billboard_initialized{};
    void* shader{};
    void* noise{};
    std::vector<TreeInstanceState> states;
    std::map<std::string,std::string> names_by_id;
    SceneSeason season{SceneSeason::Harvest};
    // The game can keep its native visibility lists for four frames. Reuse
    // only identical views here so camera cuts and film seeks update at once.
    std::array<float,16> previous_view{};
    SceneVector previous_sun{};
    bool previous_shadows{};
    unsigned frames_left{};
    template<class F> F fn(const char* name) const { return host->resolve<F>(name); }
    void create_native() {
        auto* terrain=scene->native_terrain(); auto* qt=scene->native_quadtree();
        if(!terrain||!qt) throw std::runtime_error("Forest requires initialized terrain and quadtree");
        fn<void*(*)(void*)>("??0C3D_BILLBOARD@@QEAA@XZ")(billboard.data()); billboard_constructed=true;
        fn<void(*)(void*,void*)>("?Initialize@C3D_BILLBOARD@@QEAAXPEAVC3D_MIDDLEPOINT@@@Z")(billboard.data(),host->middlepoint()); billboard_initialized=true;
        shader=host->create_shader("default_trees.ini");
        auto* texture=fn<void*(*)(void*,const char*)>("?CreateManagedTexture@C3D_MIDDLEPOINT@@QEAAPEAVC3DAPI_TEXTURE@@PEBD@Z")(host->middlepoint(),"ViewerForestNoise");
        if(!texture) throw std::runtime_error("Could not allocate native forest noise texture");
        noise=texture;
        std::wstring path(32768,L'\0'); auto n=GetModuleFileNameW(host->module(),path.data(),static_cast<DWORD>(path.size()));
        if(!n||n>=path.size()) throw std::runtime_error("Cannot resolve viewer module path for forest noise"); path.resize(n);
        auto noise_path=(std::filesystem::path(path).parent_path()/L"media_soviet"/L"noise.dds");
        std::wstring short_path(32768,L'\0'); auto sn=GetShortPathNameW(noise_path.c_str(),short_path.data(),static_cast<DWORD>(short_path.size()));
        if(sn&&sn<short_path.size()) short_path.resize(sn); else short_path=noise_path.wstring();
        const auto native_path=std::filesystem::path(short_path).generic_string();
        auto prefix=fn<void(*)(const char*)>("?C3DPath_SetPathPrefix@@YAXPEBD@Z");
        prefix("");
        const int status=vslot<int(*)(void*,const char*,int,int,unsigned,unsigned)>(noise,0x10)(noise,native_path.c_str(),0,0,1,0);
        prefix("media_soviet/");
        if(status!=0&&status!=3) throw std::runtime_error("Could not load native forest noise.dds");
        fn<void*(*)(void*)>("??0C3D_FOREST@@QEAA@XZ")(forest.data()); forest_constructed=true;
        fn<void(*)(void*,void*,void*,void*,void*,void*,int,void*,int,void*,float)>("?Initialize@C3D_FOREST@@QEAAXPEAVC3D_MIDDLEPOINT@@PEAVC3D_TERRAIN@@PEAVC3DAPI_SHADERS@@PEAVC3D_BILLBOARD@@PEAVC3D_PATH@@HPEAVC3D_QUADTREE@@HPEAVC3DAPI_TEXTURE@@M@Z")(
            // World initialization (140005D60) scales each species' BILLBOARDDISTANCE.
            forest.data(),host->middlepoint(),terrain,shader,billboard.data(),nullptr,0,qt,2,noise,
            host->graphics_settings().tree_detail==2?2.f:1.2f);
        forest_initialized=true;
    }
    void destroy_native() noexcept {
        frames_left=0;
        if(!host) return;
        host->world_lights().detach_forest(forest.data());
        try {
            if(forest_initialized) fn<void(*)(void*)>("?Destroy@C3D_FOREST@@QEAAXXZ")(forest.data());
            forest_initialized=false;
            if(forest_constructed) fn<void(*)(void*)>("??1C3D_FOREST@@QEAA@XZ")(forest.data());
        } catch(...) {}
        forest_constructed=false;
        try {
            if(billboard_initialized) fn<void(*)(void*)>("?Destroy@C3D_BILLBOARD@@QEAAXXZ")(billboard.data());
            billboard_initialized=false;
            if(billboard_constructed) fn<void(*)(void*)>("??1C3D_BILLBOARD@@QEAA@XZ")(billboard.data());
        } catch(...) {}
        billboard_constructed=false; shader=nullptr; noise=nullptr;
    }
    std::string instance_file(const std::vector<TreeInstanceState>& items) const {
        std::map<std::string,std::vector<const TreeInstanceState*>> grouped;
        for(const auto& item:items) grouped[item.type].push_back(&item);
        std::string bytes; append_u32(bytes,static_cast<std::uint32_t>(grouped.size()));
        std::size_t total=0; for(const auto& [name,list]:grouped) total+=68+list.size()*17;
        if(total>16*1024*1024) throw std::invalid_argument("Native tree instance file exceeds limit");
        append_u32(bytes,static_cast<std::uint32_t>(total));
        auto* qt=scene->native_quadtree();
        for(const auto& [name,list]:grouped) {
            std::array<char,64> key{}; if(name.size()>=key.size()) throw std::invalid_argument("Native tree type name exceeds 63 bytes");
            std::memcpy(key.data(),name.data(),name.size()); bytes.append(key.data(),key.size()); append_u32(bytes,static_cast<std::uint32_t>(list.size()));
            for(auto* item:list) {
                const Vec pos{item->position.x,scene->terrain_height(item->position.x,item->position.z),item->position.z};
                append_float(bytes,pos.x); append_float(bytes,pos.y); append_float(bytes,pos.z);
                const auto node=fn<std::uint32_t(*)(void*,Vec*,int)>("?GetNodeIndexFromPoint@C3D_QUADTREE@@QEAAIAEAVC3DVECTOR3@@H@Z")(qt,const_cast<Vec*>(&pos),0);
                std::uint32_t node_count{}; std::memcpy(&node_count,static_cast<const std::byte*>(qt)+0x5c,sizeof(node_count));
                if(node==0||node>=node_count) throw std::invalid_argument("Tree position does not resolve to a valid native quadtree node");
                append_u32(bytes,node); bytes.push_back('\0'); // 0 = mature tree
            }
        }
        return bytes;
    }
    void import_instances(const std::vector<TreeInstanceState>& items) {
        const auto bytes=instance_file(items);
        auto types=prepared.engine_types_path, instances=prepared.engine_instances_path;
        if(types.size()>=128||instances.size()>=128) throw std::invalid_argument("C3D forest import path exceeds its 127-byte native field");
        { std::ofstream out(prepared.empty_instances_file,std::ios::binary|std::ios::trunc); out.write(bytes.data(),static_cast<std::streamsize>(bytes.size())); if(!out) throw std::runtime_error("Could not write private native tree instance file"); }
        // Import appends type records. Recreate the native owner on every replace;
        // Import then resets and repopulates its dedicated quadtree slot.
        destroy_native(); forest={}; billboard={};
        create_native();
        auto prefix=fn<void(*)(const char*)>("?C3DPath_SetPathPrefix@@YAXPEBD@Z");
        prefix("media_soviet/");
        const int result=fn<int(*)(void*,char*,char*,bool,bool)>("?Import@C3D_FOREST@@QEAAHPEAD0_N1@Z")(forest.data(),instances.data(),types.data(),true,false);
        if(result!=0) throw std::runtime_error("Native C3D_FOREST::Import rejected prepared tree files");
        states=items;
        if(!states.empty())host->world_lights().set_forest(forest.data(),season);
    }
};

ForestLayer::ForestLayer():impl_(std::make_unique<Impl>()){}
ForestLayer::~ForestLayer(){shutdown();}
void ForestLayer::set_season(SceneSeason season){
    if(season!=SceneSeason::Grow&&season!=SceneSeason::Harvest&&season!=SceneSeason::Winter)
        throw std::invalid_argument("Invalid forest season");
    if(impl_->season!=season && impl_->host && !impl_->states.empty())
        impl_->host->world_lights().set_forest(impl_->forest.data(),season);
    if(impl_->season!=season)impl_->frames_left=0;
    impl_->season=season;
}
void ForestLayer::initialize(EngineHost& host,TerrainScene& scene,const PreparedTreeCatalogue& prepared) {
    auto& s=*impl_; if(s.host) throw std::runtime_error("Forest layer already initialized");
    if(prepared.types.empty()) throw std::invalid_argument("Prepared tree catalogue is empty");
    s.host=&host; s.scene=&scene; s.prepared=prepared;
    for(const auto& type:s.prepared.types) s.names_by_id.emplace(std::to_string(type.id),type.internal_name);
    try { std::vector<TreeInstanceState> none; s.import_instances(none); }
    catch(...) { shutdown(); throw; }
}
void ForestLayer::shutdown() noexcept { auto& s=*impl_; if(!s.host)return; s.destroy_native(); s.host=nullptr; s.scene=nullptr; s.states.clear(); s.names_by_id.clear(); s.prepared={}; }
void ForestLayer::replace_instances(const std::vector<TreeInstanceState>& items) {
    auto& s=*impl_; if(!s.host) throw std::runtime_error("Forest layer is not initialized");
    if(items.size()>forest_instance_limit)
        throw std::invalid_argument("Forest exceeds "+std::to_string(forest_instance_limit)+" trees including roadside trees");
    std::set<std::string> ids; std::set<std::string> types; for(const auto& t:s.prepared.types)types.insert(t.internal_name);
    for(const auto& item:items) {
        if(!types.contains(item.type))throw std::invalid_argument("Unknown tree type "+item.type+" for "+item.id);
        if(item.id.empty()||item.id.size()>128||!ids.insert(item.id).second||!valid(item.position))
            throw std::invalid_argument("Invalid or duplicate tree ID or non-finite/out-of-range position");
    }
    const auto prior=s.states;
    try { s.import_instances(items); }
    catch(...) {
        const auto failure=std::current_exception();
        try { s.import_instances(prior); }
        catch(...) { throw std::runtime_error("Native forest replacement failed and the previous forest could not be restored"); }
        std::rethrow_exception(failure);
    }
}
void ForestLayer::clear() { replace_instances({}); }
void ForestLayer::refresh(NativeShadow* shadows) {
    auto& s=*impl_; if(!s.host||!s.scene||!s.scene->native_camera())return;
    auto* qt=s.scene->native_quadtree(); auto* camera=s.scene->native_camera(); if(!qt)return;
    const bool shadowed=shadows&&shadows->ready();
    alignas(16) std::array<float,16> view{};
    s.fn<void*(*)(void*,void*)>("?ViewProjGetMatrix@C3D_CAMERA@@QEAA?AVC3DMATRIX@@XZ")(camera,view.data());
    const auto sun=s.scene->sun_direction();
    if(s.frames_left&&s.previous_view==view&&s.previous_shadows==shadowed&&
       sun.x==s.previous_sun.x&&sun.y==s.previous_sun.y&&sun.z==s.previous_sun.z){
        --s.frames_left;
        return;
    }
    std::uintptr_t begin_address{},end_address{};
    std::memcpy(&begin_address,static_cast<const std::byte*>(qt)+0x2f8,sizeof(begin_address));
    std::memcpy(&end_address,static_cast<const std::byte*>(qt)+0x300,sizeof(end_address));
    const auto span=(begin_address&&end_address>=begin_address)?static_cast<std::size_t>(end_address-begin_address):0;
    auto* begin=begin_address?reinterpret_cast<void*>(begin_address):nullptr;
    if(span%16||span>16*1024*1024) throw std::runtime_error("Native visible quadtree list is malformed or exceeds safety bound");
    // The native caller passes the list's first 16-byte entry and the count;
    // it does not pass the quadtree's begin/end pair as a wrapper object.
    // Native Refresh uses its fifth argument as the increment in the per-node
    // tree loop. The game passes 1 or 2; zero never advances when a node has trees.
    const auto& graphics=s.host->graphics_settings();
    const bool high_model_shadows=shadowed&&graphics.tree_detail==2&&graphics.shadow_detail==4;
    // The final bool selects high-model versus billboard shadow lists. Native
    // game 140008F50 enables it when it also draws high-model shadow casters.
    s.fn<void(*)(void*,void*,void*,std::uint32_t,float,int,bool)>("?Refresh@C3D_FOREST@@QEAAXPEAVC3D_CAMERA@@PEAUENDNODEVISIBLE_LIST@@IMH_N@Z")(
        s.forest.data(),camera,begin,static_cast<std::uint32_t>(span/16),shadowed?shadows->far_distance():1.f,
        graphics.tree_detail==0?2:1,high_model_shadows);
    s.previous_view=view;
    s.previous_sun=sun;
    s.previous_shadows=shadowed;
    s.frames_left=3;
}
void ForestLayer::draw_shadow(unsigned cascade) {
    if(cascade>=4)throw std::invalid_argument("Forest shadow cascade must be 0..3");
    auto& s=*impl_;if(!s.host||!s.scene||!s.forest_initialized||s.states.empty())return;
    auto* middle=s.host->middlepoint();
    auto set_shader=s.fn<void(*)(void*,void*,const char*)>("?RenderingSetShaderPair@C3D_MIDDLEPOINT@@QEAAXPEAVC3DAPI_SHADERS@@PEBD@Z");
    // The caller has already bound the atlas quadrant and native C3D_SHADOW.
    // Match the game's forest pass (14000A4C0), with the selected seasonal
    // material made explicit by the engine's season/transition arguments.
    const auto& graphics=s.host->graphics_settings();
    if(graphics.tree_detail==2&&graphics.shadow_detail==4){
        set_shader(middle,s.shader,"TreeHighWithWindShadow");
        s.fn<void(*)(void*,int,bool,int,int)>("?RenderHighModelsShadow@C3D_FOREST@@QEAAXH_NHH@Z")(s.forest.data(),static_cast<int>(cascade),false,native_season(s.season),0);
    }
    set_shader(middle,s.shader,"BillBoardShadow");
    s.fn<void(*)(void*)>("?RenderBillBoardModelsShadow@C3D_FOREST@@QEAAXXZ")(s.forest.data());
}
void ForestLayer::draw(NativeShadow* shadows) {
    auto& s=*impl_;if(!s.host||!s.scene||!s.forest_initialized)return;
    auto* middle=s.host->middlepoint();
    auto set_shader=s.fn<void(*)(void*,void*,const char*)>("?RenderingSetShaderPair@C3D_MIDDLEPOINT@@QEAAXPEAVC3DAPI_SHADERS@@PEBD@Z");
    auto lighting=s.fn<void(*)(void*)>("?RenderingSetLightingConstants@C3D_MIDDLEPOINT@@QEAAXXZ");
    const bool shadowed=shadows&&shadows->ready()&&s.host->graphics_settings().shadow_detail==4;
    set_shader(middle,s.shader,shadowed?"BumpWithShadow":"Bump"); lighting(middle);
    if(shadowed)shadows->bind_receiver(s.shader,6,.9f);
    const auto season=native_season(s.season);
    // Native argument order is season then transition, not the reverse.
    // Stable draws use transition=0; seasonal transition shaders are not needed.
    s.fn<void(*)(void*,bool,int,int)>("?RenderHighModels@C3D_FOREST@@QEAAX_NHH@Z")(s.forest.data(),true,season,0);
    set_shader(middle,s.shader,shadowed?"BillBoardWShadow":"BillBoard"); lighting(middle);
    if(shadowed)shadows->bind_receiver(s.shader,6,.9f);
    auto get=vslot<const char*(*)(void*,const char*)>(s.shader,0x50);
    auto set=s.fn<void(*)(void*,const char*,float)>("?ShaderSetFloat@C3D_MIDDLEPOINT@@QEAAXPEBDM@Z");
    // Both native billboard techniques compare the second fade to clip-space
    // position.z (before division by w). In the perspective camera that is
    // depth in metres. The near mesh-to-billboard transition is set by C3D.
    // Keep distinct endpoints if both graphics config files omit the setting.
    const auto distance=static_cast<float>(std::max(1,s.host->graphics_settings().draw_distance));
    set(middle,get(s.shader,"AlphaStart2"),distance*0.93f);
    set(middle,get(s.shader,"AlphaEnd2"),distance*1.05f);
    // Billboard selectors are 1=base, 2=fall, 3=winter. Season zero addresses
    // an uninitialized pointer slot. File suffix order is not season numbering.
    s.fn<void(*)(void*,int,int)>("?RenderBillBoardModels@C3D_FOREST@@QEAAXHH@Z")(s.forest.data(),season,0);
}
const PreparedTreeCatalogue* ForestLayer::catalogue() const noexcept {return impl_->host?&impl_->prepared:nullptr;}
std::vector<TreeInstanceState> ForestLayer::instances() const {return impl_->states;}
}
