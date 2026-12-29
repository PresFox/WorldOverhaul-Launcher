#include "flowing_water.h"

#include "core_effects.h"
#include "engine_host.h"
#include "flow_simulation.h"
#include "../InjectorUpdater/src/json.h"
#include "preview_clock.h"

#include <d3d11.h>
#include <DirectXPackedVector.h>
#include <wrl/client.h>
#include <algorithm>
#include <cmath>
#include <condition_variable>
#include <cstring>
#include <mutex>
#include <thread>
#include <utility>

namespace native_viewer {
namespace {
using Microsoft::WRL::ComPtr;
using Pixel=DirectX::PackedVector::XMHALF4;
using Vec=std::array<float,4>;
constexpr double interval=.25;

struct Picture {
    std::int64_t tick{};
    double seconds{};
    std::size_t wet{};
    std::vector<Pixel> pixels;

    Picture(const FlowSimulation& flow,std::int64_t index)
        :tick(index),seconds(flow.simulated_seconds()),wet(flow.wet_cells()) {
        pixels.reserve(flow_cells*flow_cells);
        for(const auto& p:flow.pixels()){
            // Extremely concentrated point sources can exceed half-float range.
            const auto half=[](float v){return std::clamp(v,-65504.f,65504.f);};
            pixels.emplace_back(half(p.depth),half(p.vx),half(p.vz),p.foam);
        }
    }
};
using Snapshot=std::shared_ptr<const Picture>;
struct Pair {Snapshot previous,current;};

// Only the worker touches Flow. A live window can keep painting the last pair while a
// large spring fills a valley. A frame capture waits for its exact pair, even after a seek.
class Worker {
    FlowSimulation simulation;
    std::mutex mutex;
    std::condition_variable_any wake;
    std::int64_t wanted{};
    std::vector<float> edited;
    Pair published;
    std::exception_ptr failure;
    std::jthread thread;

    void run(std::stop_token stop) {
        try {
            std::unique_lock lock(mutex);
            while(wake.wait(lock,stop,[&]{return !edited.empty()||!published.current||published.current->tick!=wanted;})) {
                if(stop.stop_requested())return;
                const auto tick=wanted;
                auto last=published.current;
                auto ground=std::exchange(edited,{});
                lock.unlock();
                const bool dug=!ground.empty();
                if(dug)simulation.set_ground(std::move(ground));
                // Recreate both pictures on a jump so interpolation never crosses a cut.
                if(!dug&&tick>0&&(!last||last->tick!=tick-1)) {
                    simulation.advance((tick-1)*interval,stop);
                    if(stop.stop_requested())return;
                    last=std::make_shared<Picture>(simulation,tick-1);
                }
                simulation.advance(tick*interval,stop);
                if(stop.stop_requested())return;
                auto next=std::make_shared<Picture>(simulation,tick);
                lock.lock();
                if(edited.empty())published={!dug&&tick>0?last:next,next};
                wake.notify_all();
            }
        } catch(...) {
            std::lock_guard lock(mutex);
            failure=std::current_exception();
            wake.notify_all();
        }
    }
public:
    Worker(const FlowSettings& options,float size,std::optional<float> sea,std::vector<float> heights)
        :simulation(options,size,sea,std::move(heights)),thread([this](std::stop_token stop){run(stop);}) {}
    void edit(std::vector<float> ground) {
        std::lock_guard lock(mutex);
        edited=std::move(ground);
        published={};
        wake.notify_all();
    }
    Pair sample(std::int64_t tick,bool wait) {
        std::unique_lock lock(mutex);
        if(wanted!=tick){wanted=tick;wake.notify_all();}
        if(wait)wake.wait(lock,[&]{return failure||(published.current&&published.current->tick==tick);});
        if(failure)std::rethrow_exception(failure);
        return published;
    }
};

std::string_view effect_source(){
    const auto resource=FindResourceW(nullptr,L"FLOWING_WATER",RT_RCDATA);
    auto* bytes=resource?static_cast<const char*>(LockResource(LoadResource(nullptr,resource))):nullptr;
    if(!bytes)throw std::runtime_error("Missing bundled miningOverhaul flowing water effect");
    return {bytes,SizeofResource(nullptr,resource)};
}

// Match Core's water_draw pass (C3D 1.2.0.9). C3D keeps pointers to the last
// shader and node. Also preserve the three pipeline states the technique sets.
struct DrawScope {
    ID3D11DeviceContext* ctx;
    std::byte* mp;
    void *effect{}, *node{};
    ComPtr<ID3D11RasterizerState> raster;
    ComPtr<ID3D11DepthStencilState> depth;
    ComPtr<ID3D11BlendState> blend;
    Vec factor{};
    UINT mask{},stencil{};
    DrawScope(ID3D11DeviceContext* context,void* middlepoint)
        :ctx(context),mp(static_cast<std::byte*>(middlepoint)){
        std::memcpy(&effect,mp+0x38,sizeof(effect));
        std::memcpy(&node,mp+0x58,sizeof(node));
        ctx->RSGetState(&raster);
        ctx->OMGetDepthStencilState(&depth,&stencil);
        ctx->OMGetBlendState(&blend,factor.data(),&mask);
    }
    ~DrawScope(){
        std::memcpy(mp+0x38,&effect,sizeof(effect));
        std::memcpy(mp+0x58,&node,sizeof(node));
        ctx->RSSetState(raster.Get());
        ctx->OMSetDepthStencilState(depth.Get(),stencil);
        ctx->OMSetBlendState(blend.Get(),factor.data(),mask);
    }
};

struct Image {
    ComPtr<ID3D11Texture2D> texture;
    ComPtr<ID3D11ShaderResourceView> view;
    Snapshot picture;
    void create(ID3D11Device* device){
        D3D11_TEXTURE2D_DESC desc{};
        desc.Width=desc.Height=flow_cells;
        desc.ArraySize=desc.MipLevels=desc.SampleDesc.Count=1;
        desc.Format=DXGI_FORMAT_R16G16B16A16_FLOAT;
        desc.BindFlags=D3D11_BIND_SHADER_RESOURCE;
        if(FAILED(device->CreateTexture2D(&desc,nullptr,&texture))||
           FAILED(device->CreateShaderResourceView(texture.Get(),nullptr,&view)))
            throw std::runtime_error("Cannot allocate the flowing water textures");
    }
    void upload(ID3D11DeviceContext* context,const Snapshot& snap){
        if(picture==snap)return;
        // Every texel is defined, including the dry -100 sentinel, before binding.
        context->UpdateSubresource(texture.Get(),0,nullptr,snap->pixels.data(),flow_cells*sizeof(Pixel),0);
        picture=snap;
    }
};

struct Renderer {
    void *mp{},*terrain{},*effect{};
    ComPtr<ID3D11DeviceContext> context;
    Image a,b;
    std::array<ComPtr<ID3D11ShaderResourceView>,3> media;
    const char* (*handle)(void*,const char*){};
    void (*vector)(void*,const char*,const float*){};
    void (*resource)(void*,const char*,const void*){};
    void (*shader)(void*,void*,const char*){};
    void (*light)(void*){};
    void (*place)(void*,void*,bool,bool,bool,float){};
    void (*render)(void*,bool,void*,bool,int,int){};
    Vec offset{};

    Renderer(EngineHost& host,void* ground,const std::array<void*,3>& textures)
        :mp(host.middlepoint()),terrain(ground) {
        auto path=stage_flow_effect(host.private_directory(),effect_source());
        effect=host.create_shader(path.c_str());
        handle=host.resolve<decltype(handle)>("?GetHandle@C3DAPI_D3D11_SHADERS@@UEAAPEBDPEBD@Z");
        vector=host.resolve<decltype(vector)>("?SetVector@C3DAPI_D3D11_SHADERS@@UEAAXPEBDPEBVC3DVECTOR4@@@Z");
        resource=host.resolve<decltype(resource)>("?SetResource@C3DAPI_D3D11_SHADERS@@QEAAXPEBDPEBX@Z");
        shader=host.resolve<decltype(shader)>("?RenderingSetShaderPair@C3D_MIDDLEPOINT@@QEAAXPEAVC3DAPI_SHADERS@@PEBD@Z");
        light=host.resolve<decltype(light)>("?RenderingSetLightingConstants@C3D_MIDDLEPOINT@@QEAAXXZ");
        place=host.resolve<decltype(place)>("?RenderingSetNode@C3D_MIDDLEPOINT@@QEAAXPEAVC3D_NODE@@_N11M@Z");
        render=host.resolve<decltype(render)>("?Render@C3D_TERRAIN@@QEAAX_NPEAVC3D_CAMERA@@0HH@Z");
        const auto cols=host.resolve<int(*)(void*)>("?GetHeightmapSizeX@C3D_TERRAIN@@QEAAHXZ")(ground);
        const auto rows=host.resolve<int(*)(void*)>("?GetHeightmapSizeZ@C3D_TERRAIN@@QEAAHXZ")(ground);
        offset={.5f/cols-.5f/flow_cells,.5f/rows-.5f/flow_cells,0,0};
        const auto texture=host.resolve<ID3D11Resource*(*)(void*)>(
            "?GetTextureResource@C3DAPI_D3D11_TEXTURE@@QEAAPEAUID3D11Resource@@XZ");
        ComPtr<ID3D11Device> device;
        for(std::size_t i=0;i<media.size();++i){
            auto* data=texture(textures[i]);
            if(!data)throw std::runtime_error("Missing water ripple or foam texture");
            if(!device)data->GetDevice(&device);
            if(FAILED(device->CreateShaderResourceView(data,nullptr,&media[i])))
                throw std::runtime_error("Cannot bind the native water ripple or foam texture");
        }
        device->GetImmediateContext(&context);
        a.create(device.Get());b.create(device.Get());
    }
    void set(const char* name,const Vec& v)const {vector(effect,handle(effect,name),v.data());}
    void bind(const char* name,ID3D11ShaderResourceView* view)const {resource(effect,handle(effect,name),view);}

    void draw(const Pair& pair,double seconds,float size,float sea,void* node,bool twilight){
        if(a.picture!=pair.previous&&b.picture==pair.previous)std::swap(a,b);
        a.upload(context.Get(),pair.previous);
        b.upload(context.Get(),pair.current);
        DrawScope scope(context.Get(),mp);
        shader(mp,effect,twilight?"miningOverhaul_FlowingWaterTwilight":"miningOverhaul_FlowingWater");
        // WaterPicture::GiveNumbers, with a fixed sampling cadence on the viewer clock.
        const float cell=size/flow_cells,corner=-(size+cell)*.5f;
        const double rounds=seconds/2.;
        const auto frac=[](double n){return static_cast<float>(n-std::floor(n));};
        const float blend=static_cast<float>(std::clamp((seconds-pair.current->tick*interval)/(.7*interval),0.,1.));
        constexpr double golden=.6180339887;
        set("miningOverhaul_Map",{corner,corner,1.f/size,1});
        set("miningOverhaul_Time",{blend,frac(rounds),frac(std::floor(rounds)*golden),frac(std::floor(rounds+.5)*golden+.37)});
        set("miningOverhaul_Drift",{frac(seconds*.9/90),frac(seconds*.5/90),frac(-seconds*.6/50),frac(seconds*.7/50)});
        set("miningOverhaul_Look",{1,0,cell,sea});
        set("NV_GroundOffset",offset);
        bind("miningOverhaul_WaterA",a.view.Get());
        bind("miningOverhaul_WaterB",b.view.Get());
        bind("miningOverhaul_BigRipples",media[0].Get());
        bind("miningOverhaul_SmallRipples",media[1].Get());
        bind("miningOverhaul_Foam",media[2].Get());
        light(mp);
        place(mp,node,true,false,true,0);
        render(terrain,true,nullptr,false,1,0);
        // The managed effect lives beyond the XML scene. Release its references.
        bind("miningOverhaul_WaterA",nullptr);
        bind("miningOverhaul_WaterB",nullptr);
        bind("miningOverhaul_BigRipples",nullptr);
        bind("miningOverhaul_SmallRipples",nullptr);
        bind("miningOverhaul_Foam",nullptr);
    }
};
} // namespace

struct FlowingWater::Impl {
    FlowSettings settings;
    float size;
    std::optional<float> sea;
    Worker worker;
    std::unique_ptr<Renderer> gpu;
    Snapshot shown;
    Impl(const FlowSettings& config,float extent,std::optional<float> level,std::vector<float> ground)
        :settings(config),size(extent),sea(level),worker(config,extent,level,std::move(ground)){}
};
FlowingWater::FlowingWater(const FlowSettings& config,float size,std::optional<float> sea,std::vector<float> ground)
    :impl_(std::make_unique<Impl>(config,size,sea,std::move(ground))){}
FlowingWater::~FlowingWater()=default;
void FlowingWater::set_ground(std::vector<float> ground){impl_->worker.edit(std::move(ground));}
void FlowingWater::attach(EngineHost& host,void* terrain,const std::array<void*,3>& textures){
    impl_->gpu=std::make_unique<Renderer>(host,terrain,textures);
}
void FlowingWater::detach(){impl_->gpu.reset();}
void FlowingWater::validate_seek(const PreviewTime& time)const{
    const auto& s=*impl_;
    const auto tick=time.frame*4/time.fps;
    if(s.shown&&s.shown->tick==tick)return;
    const double target=s.settings.warmup+tick*interval*s.settings.speed;
    // On a backward seek the worker starts again at the spring's initial state.
    const double from=s.shown&&s.shown->tick<tick?s.shown->seconds:0.;
    if((target-from)/flow_step_seconds(s.size)>flow_step_limit)
        throw std::invalid_argument("Water seek exceeds 500000 simulation steps. Use a smaller jump.");
}
void FlowingWater::draw(const PreviewTime& time,bool recording,void* node,bool twilight){
    auto& s=*impl_;
    const auto tick=time.frame*4/time.fps;
    const auto pair=s.worker.sample(tick,recording||!time.playing||!time.realtime);
    s.shown=pair.current;
    if(pair.current&&(pair.current->wet||pair.previous->wet))
        s.gpu->draw(pair,time.seconds(),s.size,s.sea.value_or(-10000.f),node,twilight);
}
updater::Json FlowingWater::status()const{
    using updater::Json;
    const auto& s=*impl_;
    auto result=Json::Object();
    result.set("springs",Json::Integer(s.settings.springs.size()));
    result.set("imported",Json::Bool(!s.settings.initial.empty()));
    result.set("speed",Json::Number(s.settings.speed));
    result.set("warmup",Json::Number(s.settings.warmup));
    result.set("cellMetres",Json::Number(s.size/flow_cells));
    result.set("simulatedSeconds",Json::Number(s.shown?s.shown->seconds:0));
    result.set("wetCells",Json::Integer(s.shown?s.shown->wet:0));
    result.set("ready",Json::Bool(bool(s.shown)));
    return result;
}
} // namespace native_viewer
