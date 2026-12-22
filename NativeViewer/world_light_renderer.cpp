#include "world_light_renderer.h"
#include "world_light_height.h"
#include "world_light_trees.h"
#include "preview_clock.h"
#include "engine_host.h"
#include "../InjectorUpdater/src/json.h"
#include <d3d11.h>
#include <wrl/client.h>
#include <algorithm>
#include <chrono>
#include <cmath>
#include <iostream>
#include <set>

namespace native_viewer {
namespace {
using Microsoft::WRL::ComPtr;
using SetVector=void(*)(void*,const char*,const float*);
using SetResource=void(*)(void*,const char*,const void*);
using GetHandle=const char*(*)(void*,const char*);
struct Receiver {
    std::string name;
    void* effect;
    const char *state, *grid, *rows, *cells, *atlas;
    bool vehicle;
    const char *height{}, *height2{}, *height3{}, *height_tex{};
    const char *bulb{}, *bulb_rows{}, *bulb_cells{};
};
bool holds(const char* variable) {
    if(!variable)return false;
    const auto table=*reinterpret_cast<void* const* const*>(variable);
    return table && table[3] && reinterpret_cast<bool(*)(const void*)>(table[3])(variable);
}
struct Texture {
    ComPtr<ID3D11Texture2D> texture;
    ComPtr<ID3D11ShaderResourceView> view;
    void create(ID3D11Device* device,UINT width,UINT height,DXGI_FORMAT format,bool target=false) {
        D3D11_TEXTURE2D_DESC desc{};
        desc.Width=width;desc.Height=height;desc.MipLevels=desc.ArraySize=desc.SampleDesc.Count=1;
        desc.Format=format;
        desc.BindFlags=D3D11_BIND_SHADER_RESOURCE|(target?D3D11_BIND_RENDER_TARGET:0);
        if(FAILED(device->CreateTexture2D(&desc,nullptr,&texture)) ||
           FAILED(device->CreateShaderResourceView(texture.Get(),nullptr,&view)))
            throw std::runtime_error("Cannot allocate world light texture");
    }
};
struct Buffers {
    ComPtr<ID3D11Device> device;
    ComPtr<ID3D11DeviceContext> context;
    Texture rows, cells, atlas, bulb_rows, bulb_cells;
    ComPtr<ID3D11RenderTargetView> clear_target;
    std::unique_ptr<WorldLightDepth> depth;
    explicit Buffers(ID3D11Resource* frame) {
        frame->GetDevice(&device);
        device->GetImmediateContext(&context);
        rows.create(device.Get(),world_light_row_texels,world_light_max_rows,DXGI_FORMAT_R32G32B32A32_FLOAT);
        cells.create(device.Get(),world_light_grid_width,world_light_grid_rows,DXGI_FORMAT_R16G16B16A16_UINT);
        atlas.create(device.Get(),world_light_atlas_size,world_light_atlas_size,DXGI_FORMAT_R32_FLOAT,true);
        if(FAILED(device->CreateRenderTargetView(atlas.texture.Get(),nullptr,&clear_target)))
            throw std::runtime_error("Cannot clear world light atlas");
    }
};
constexpr float off[4]{};
}

struct WorldLightRenderer::Impl {
    EngineHost& host;
    const WorldLightHeightSettings settings;
    static constexpr double blink_day_seconds = 86400.0;
    const std::chrono::steady_clock::time_point blink_start = std::chrono::steady_clock::now();
    std::chrono::steady_clock::time_point blink_sample{};
    std::optional<double> sampled_seconds;
    WorldLightHeight ground;
    int terrain_mode{};
    std::vector<Receiver> receivers;
    std::set<std::string> rejected;
    void* building{};
    void* trees{};
    void* forest{};
    SceneSeason season{};
    unsigned tree_count{};
    SetVector vector{};
    SetResource resource{};
    std::unique_ptr<Buffers> gpu;
    std::vector<WorldLight> lights,bulbs;
    std::vector<WorldLightCaster> casters;
    std::array<float,4> grid{},bulb_grid{},state{};
    std::string error;
    bool dirty{}, always{}, active{}, armed{};
    bool has_bulbs{}, bulb_always{}, bulb_truncated{};
    unsigned ordinary_count{}, bulb_overflow{};
    float focus_x{},focus_z{},bulb_focus_x{},bulb_focus_z{};
    Impl(EngineHost& h,const std::filesystem::path& mod):host(h),settings(mod){}

    unsigned published() const { return ordinary_count+static_cast<unsigned>(bulbs.size()); }

    void clear_publication() {
        ordinary_count=tree_count=bulb_overflow=0;
        always=bulb_always=bulb_truncated=armed=false;
        bulbs.clear();
        bulb_grid={};
    }

    void set_state(const Receiver& r,bool enable) const {
        auto values=state;
        // Only receivers with a complete height binding may sample the live map.
        if(r.height_tex)values[3]=static_cast<float>(terrain_mode);
        vector(r.effect,r.state,enable?values.data():off);
    }

    void begin_receiver(const Receiver& r) const {
        if(terrain_mode && r.height_tex){
            const auto& c=ground.constants();
            vector(r.effect,r.height,c.height.data());
            vector(r.effect,r.height2,c.height2.data());
            vector(r.effect,r.height3,c.height3.data());
            resource(r.effect,r.height_tex,ground.view());
        }
        if(!r.vehicle)set_state(r,true);
    }

    void bind(const Receiver& r, Buffers* b) const {
        resource(r.effect,r.rows,b?b->rows.view.Get():nullptr);
        resource(r.effect,r.cells,b?b->cells.view.Get():nullptr);
        resource(r.effect,r.atlas,b?b->atlas.view.Get():nullptr);
        if(b)vector(r.effect,r.grid,grid.data());
        if(r.bulb_rows){
            const bool show=b && !bulbs.empty();
            resource(r.effect,r.bulb_rows,show?b->bulb_rows.view.Get():nullptr);
            resource(r.effect,r.bulb_cells,show?b->bulb_cells.view.Get():nullptr);
            vector(r.effect,r.bulb,show?bulb_grid.data():off);
        }
    }
    bool bulb_grid_moved(float x,float z) const {
        return has_bulbs && (world_light_bulb_origin(x)!=bulb_grid[0] || world_light_bulb_origin(z)!=bulb_grid[1]
            || (bulb_truncated && (x!=bulb_focus_x || z!=bulb_focus_z)));
    }
    void rebuild_bulbs(float x,float z) {
        // A 64 m step moves the small bulb grid without redrawing the ordinary lamps' atlas.
        auto layout=build_world_light_bulb_layout(lights,x,z);
        bulb_focus_x=x;bulb_focus_z=z;
        bulb_truncated=layout.truncated;
        if(!layout.lights.empty()){
            if(!gpu->bulb_rows.view){
                gpu->bulb_rows.create(gpu->device.Get(),world_light_bulb_texels,world_light_max_bulbs,
                    DXGI_FORMAT_R32G32B32A32_FLOAT);
            }
            if(!gpu->bulb_cells.view){
                gpu->bulb_cells.create(gpu->device.Get(),world_light_bulb_width,world_light_bulb_cells,
                    DXGI_FORMAT_R16G16B16A16_UINT);
            }
            const D3D11_BOX box{0,0,0,world_light_bulb_texels,static_cast<UINT>(layout.lights.size()),1};
            gpu->context->UpdateSubresource(gpu->bulb_rows.texture.Get(),0,&box,layout.rows.data(),
                world_light_bulb_floats*sizeof(float),0);
            gpu->context->UpdateSubresource(gpu->bulb_cells.texture.Get(),0,nullptr,layout.grid.data(),
                world_light_bulb_width*4*sizeof(std::uint16_t),0);
        }
        bulbs=std::move(layout.lights);
        bulb_grid=layout.grid_params;
        bulb_always=layout.has_always;
        bulb_overflow=layout.overflow_cells;
    }
    void rebuild(ID3D11Resource* frame) {
        clear_publication();
        error.clear();
        if(lights.empty()) {
            for(const auto& r:receivers)bind(r,nullptr);
            ground.reset();
            gpu.reset();
            return;
        }
        if(!building)throw std::runtime_error("Compatible Core world light shaders are unavailable");
        if(!frame)throw std::runtime_error("World lights require a native frame texture");
        const auto layout=build_world_light_layout(lights,focus_x,focus_z);
        if(!layout.count && !has_bulbs)return;
        if(!gpu)gpu=std::make_unique<Buffers>(frame);
        const auto ctx=gpu->context.Get();
        constexpr float far_depth[]{1.e9f,1.e9f,1.e9f,1.e9f};
        if(!layout.faces.empty())ctx->ClearRenderTargetView(gpu->clear_target.Get(),far_depth);
        // Only a compatible composed tree effect authorizes reading this
        // version of the native forest. Keep tree pointers local to the draw.
        std::vector<WorldLightCaster> combined;
        if(!layout.faces.empty() && trees && forest){
            combined=read_world_light_trees(forest,season);
            tree_count=static_cast<unsigned>(combined.size());
            combined.insert(combined.end(),casters.begin(),casters.end());
        }
        if(!layout.faces.empty() && (!casters.empty() || tree_count)){
            if(!gpu->depth){
                auto depth=std::make_unique<WorldLightDepth>();
                depth->initialize(host,gpu->device.Get());
                gpu->depth=std::move(depth);
            }
            gpu->depth->draw(ctx,gpu->atlas.texture.Get(),building,trees,layout,tree_count?combined:casters);
        }
        // Publish only after every admitted face was completed on this device.
        if(layout.count){
            const D3D11_BOX box{0,0,0,world_light_row_texels,layout.count,1};
            ctx->UpdateSubresource(gpu->rows.texture.Get(),0,&box,layout.rows.data(),world_light_row_floats*sizeof(float),0);
        }
        // Bulb-only scenes still need a zeroed ordinary grid, including its far list.
        ctx->UpdateSubresource(gpu->cells.texture.Get(),0,nullptr,layout.grid.data(),
            world_light_grid_width*4*sizeof(std::uint16_t),0);
        grid=layout.grid_params;
        if(has_bulbs)rebuild_bulbs(focus_x,focus_z);
        for(const auto& r:receivers)bind(r,gpu.get());
        always=layout.has_always;
        ordinary_count=layout.count;
    }
};

WorldLightRenderer::WorldLightRenderer(EngineHost& host,const std::filesystem::path& mod)
    :impl_(std::make_unique<Impl>(host,mod)){}
WorldLightRenderer::~WorldLightRenderer(){
    end();
    for(const auto& r:impl_->receivers)impl_->bind(r,nullptr);
}
void WorldLightRenderer::reject_shader(const std::string& name) {
    impl_->rejected.insert(name);
}
bool WorldLightRenderer::attach(const std::string& name,void* effect) {
    auto& s=*impl_;
    for(const auto& r:s.receivers)if(r.effect==effect)return true;
    auto get=reinterpret_cast<GetHandle>(GetProcAddress(s.host.module(),"?GetHandle@C3DAPI_D3D11_SHADERS@@UEAAPEBDPEBD@Z"));
    s.vector=reinterpret_cast<SetVector>(GetProcAddress(s.host.module(),"?SetVector@C3DAPI_D3D11_SHADERS@@UEAAXPEBDPEBVC3DVECTOR4@@@Z"));
    s.resource=reinterpret_cast<SetResource>(GetProcAddress(s.host.module(),"?SetResource@C3DAPI_D3D11_SHADERS@@QEAAXPEBDPEBX@Z"));
    if(!get||!s.vector||!s.resource)return false;
    Receiver r{name,effect,get(effect,"WL_State"),get(effect,"WL_Grid"),get(effect,"WLLightTex"),
        get(effect,"WLGridTex"),get(effect,"WLAtlasTex"),name=="default_perpixel2.ini"};
    for(const auto handle:{r.state,r.grid,r.rows,r.cells,r.atlas})if(!holds(handle))return false;
    r.height=get(effect,"WL_Height");
    r.height2=get(effect,"WL_Height2");
    r.height3=get(effect,"WL_Height3");
    if(holds(r.height)&&holds(r.height2)&&holds(r.height3)){
        const auto tex=get(effect,"WLHeightTex");
        if(holds(tex))r.height_tex=tex;
    }
    // As in Core, a receiver needs the entire bulb binding to walk this separate grid.
    r.bulb=get(effect,"WL_Bulb");
    if(holds(r.bulb)){
        const auto rows=get(effect,"WLBulbTex"),cells=get(effect,"WLBulbGridTex");
        if(holds(rows)&&holds(cells)){
            r.bulb_rows=rows;r.bulb_cells=cells;
        }
        s.vector(effect,r.bulb,off);
    }
    if(name=="default_perpixel.ini")s.building=effect;
    if(name=="default_trees.ini")s.trees=effect;
    s.vector(effect,r.state,off);
    if(s.published())s.bind(r,s.gpu.get());
    // Effects can be created lazily after begin(), including the vehicle effect.
    if(s.active)s.begin_receiver(r);
    s.receivers.push_back(r);
    return true;
}
void WorldLightRenderer::set_forest(void* native,SceneSeason season){
    auto& s=*impl_;
    s.forest=native;s.season=season;s.dirty=true;s.clear_publication();
    if(!s.active)s.terrain_mode=0;
}
void WorldLightRenderer::detach_forest(void* native){
    if(impl_->forest==native)set_forest(nullptr,{});
}
void WorldLightRenderer::replace(std::vector<WorldLight> lights,std::vector<WorldLightCaster> casters){
    auto& s=*impl_;
    s.lights=std::move(lights);s.casters=std::move(casters);
    s.has_bulbs=std::ranges::any_of(s.lights,&WorldLight::bulb);
    // Part motion, caster removal, and binding changes can affect other lamps' pictures too.
    s.dirty=true;s.clear_publication();s.error.clear();
    if(!s.active)s.terrain_mode=0;
}
void WorldLightRenderer::detach_terrain(){
    end();
    impl_->ground.reset();
    impl_->terrain_mode=0;
}
double WorldLightRenderer::sample_seconds(const PreviewTime& time){
    auto& s=*impl_;
    s.blink_sample=std::chrono::steady_clock::now();
    s.sampled_seconds=time.controlled ? time.seconds() :
        std::chrono::duration<double>(s.blink_sample-s.blink_start).count();
    return *s.sampled_seconds;
}
void WorldLightRenderer::begin(ID3D11Resource* frame,void* terrain,float x,float z,float darkness,
                               const PreviewTime& time,bool enabled){
    auto& s=*impl_;
    s.armed=false;
    s.terrain_mode=0;
    // One instant for fixture motion, every shader and the visible glow spots, including seeks and recording.
    const double seconds=s.sampled_seconds ? *s.sampled_seconds : sample_seconds(time);
    s.sampled_seconds.reset();
    s.state={1.f,std::clamp(darkness,0.f,1.f),static_cast<float>(std::fmod(seconds,s.blink_day_seconds)),0.f};
    if(!enabled)return;
    // Keep the grid stable during small camera movements and sheet poses.
    try {
        if(s.dirty || (!s.lights.empty() && (std::abs(x-s.focus_x)>512.f || std::abs(z-s.focus_z)>512.f))){
            s.dirty=false;s.focus_x=x;s.focus_z=z;
            s.rebuild(frame);
        }else if(s.error.empty() && s.bulb_grid_moved(x,z)){
            s.rebuild_bulbs(x,z);
            for(const auto& r:s.receivers)s.bind(r,s.gpu.get());
        }
    }catch(const std::exception& e){
        s.clear_publication();s.error=e.what();std::cerr<<"World lights disabled: "<<s.error<<'\n';
    }
    if(!s.published() || (!s.always && !s.bulb_always && darkness<=0))return;
    // The terrain brush can edit or replace the height texture without any
    // changes to the light grid or the building and tree depth atlas.
    if(s.ordinary_count && s.settings.mode && std::ranges::any_of(s.receivers,&Receiver::height_tex) &&
       s.ground.update(s.host,terrain,s.gpu->device.Get(),s.settings.taps))
        s.terrain_mode=s.settings.mode;
    s.active=s.armed=true;
    for(const auto& r:s.receivers)s.begin_receiver(r);
}
void WorldLightRenderer::vehicle(bool enable){
    auto& s=*impl_;
    if(s.active)for(const auto& r:s.receivers)if(r.vehicle)s.set_state(r,enable);
}
void WorldLightRenderer::end(){
    auto& s=*impl_;
    if(s.active)for(const auto& r:s.receivers){
        s.vector(r.effect,r.state,off);
        if(s.terrain_mode && r.height_tex)s.resource(r.effect,r.height_tex,nullptr);
    }
    s.active=false;
}
float WorldLightRenderer::blink_seconds() const {
    return impl_->state[2];
}
std::span<const WorldLight> WorldLightRenderer::visible_bulbs() const {
    if(!impl_->armed)return {};
    return impl_->bulbs;
}
// The hidden building preview draws on demand. Tell it when the displayed
// frame expires, using the same clock and cycle as the shader.
std::optional<double> WorldLightRenderer::next_blink_seconds() const {
    const auto& s=*impl_;
    if(!s.armed)return std::nullopt;
    std::optional<double> delay;
    const auto schedule=[&](const WorldLight& lamp){
        if(lamp.blink_period==0 || lamp.blink_on>=1 || (!lamp.always && s.state[1]<=0) ||
           (lamp.range==0 && lamp.strength<=0.3f))return;
        const float cycles=s.state[2]/lamp.blink_period+lamp.blink_phase;
        const float phase=cycles-std::floor(cycles);
        const double seconds=((phase<lamp.blink_on ? lamp.blink_on : 1.f)-phase)*lamp.blink_period;
        if(!delay || seconds<*delay)delay=seconds;
    };
    if(s.ordinary_count)for(const auto& lamp:s.lights)if(!lamp.bulb)schedule(lamp);
    for(const auto& bulb:s.bulbs)schedule(bulb);
    if(!delay)return std::nullopt;
    const double elapsed=std::chrono::duration<double>(std::chrono::steady_clock::now()-s.blink_sample).count();
    return std::max(0.0,std::min(*delay,s.blink_day_seconds-s.state[2])-elapsed);
}
updater::Json WorldLightRenderer::status()const{
    using updater::Json;
    const auto& s=*impl_;
    auto result=Json::Object(), effects=Json::Array(), bulb_effects=Json::Array();
    for(const auto& r:s.receivers){
        effects.push(Json::String(r.name));
        if(r.bulb_rows)bulb_effects.push(Json::String(r.name));
    }
    result.set("effects",std::move(effects));
    result.set("bulbEffects",std::move(bulb_effects));
    auto rejected=Json::Array();
    for(const auto& name:s.rejected)rejected.push(Json::String(name));
    result.set("rejectedShaders",std::move(rejected));
    result.set("rowContract",Json::Integer(world_light_row_contract));
    result.set("requested",Json::Integer(static_cast<int>(s.lights.size())));
    result.set("published",Json::Integer(s.published()));
    result.set("publishedBulbs",Json::Integer(static_cast<int>(s.bulbs.size())));
    result.set("bulbOverflowCells",Json::Integer(s.bulb_overflow));
    result.set("bulbTableTruncated",Json::Bool(s.bulb_truncated));
    const auto parts=std::ranges::count_if(s.casters,[](const WorldLightCaster& c){return c.fixture_part!=0;});
    result.set("fixtureParts",Json::Integer(parts));
    result.set("buildings",Json::Integer(static_cast<int>(s.casters.size())-parts));
    result.set("trees",Json::Integer(s.tree_count));
    result.set("armed",Json::Bool(s.armed));
    result.set("terrainMode",Json::Integer(s.terrain_mode));
    result.set("terrainTaps",Json::Integer(s.settings.taps));
    result.set("error",Json::String(s.error));
    return result;
}
}
