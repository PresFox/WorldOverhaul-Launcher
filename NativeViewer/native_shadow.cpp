#include "native_shadow.h"
#include "engine_host.h"
#include "terrain_scene.h"
#include <array>
#include <atomic>
#include <cmath>
#include <cstddef>
#include <iostream>
#include <stdexcept>
#include <string>

namespace native_viewer {
namespace {
using VoidMethod = void(*)(void*);
using Pair = void(*)(void*,void*);
// C3DVIEWPORT9 has four DWORDs and two floats. D3D11 SetViewPort (180015430)
// reads the first four and sets the GPU depth interval to [0,1] itself.
struct NativeViewport { std::uint32_t x,y,width,height; float near_z,far_z; };
static_assert(sizeof(NativeViewport)==24);
std::atomic_uint texture_serial{};
}

struct NativeShadow::Impl {
    EngineHost* host{};
    void* device{};
    // x64 native ctor 1800DDB80/copy ctor 180027940 end at +0x28c; native
    // SOVIET64 world initializer 140005920 allocates exactly 0x290 bytes.
    alignas(16) std::array<std::byte,0x290> shadow{};
    void *sample{},*target{},*depth{};
    std::uint32_t size{};
    float distance{};
    bool constructed{},matrices_ready{},rendering{},cascade_active{};
    VoidMethod destroy_shadow{},clear_objects{};
    void (*destroy_texture)(void*,bool){};
    void (*build_cascades)(void*,void*,const SceneVector*,float,float,float,float,float,int,float,float){};
    void (*set_targets)(void*,unsigned,void**,void*,int){};
    void (*set_default_target)(void*,int){};
    void (*clear_target)(void*,unsigned long,unsigned long,int){};
    void (*set_viewport)(void*,const NativeViewport*){};
    void (*set_shadow)(void*,void*,int){};
    Pair set_node{},copy_target{};
    void (*set_texture)(void*,unsigned,void*){};
    void* (*get_matrices)(void*){};
    float* (*get_distances)(void*){};
    float (*get_bias)(void*,float){};
    const char* (*get_handle)(void*,const char*){};
    void (*set_float)(void*,const char*,float){};
    void (*set_float_array)(void*,const char*,const float*,unsigned){};
    void (*set_projection)(void*,const char*,void*,const float*,unsigned){};
    void scalar(const char* name,float value) const {
        auto mp=host->middlepoint();
        set_float(mp,get_handle(mp,name),value);
    }
};

NativeShadow::NativeShadow() : impl_(std::make_unique<Impl>()) {}
NativeShadow::~NativeShadow() { shutdown(); }
void NativeShadow::initialize(EngineHost& host,int detail) {
    auto& s=*impl_;
    if(s.host)throw std::runtime_error("Native shadows are already initialized");
    s.host=&host;s.device=*static_cast<void**>(host.middlepoint());
    // SOVIET64 140005920 sets the cascade range and atlas size by shadow detail.
    // At detail zero the game clears its atlas white and skips all casters.
    // The viewer already supplies a white fallback texture in that case.
    constexpr std::array<float,5> distances{1500.f,1700.f,2000.f,2200.f,2200.f};
    constexpr std::array<std::uint32_t,5> sizes{0,2048,4096,8192,8192};
    if (detail < 0 || detail >= static_cast<int>(sizes.size())) detail = 0;
    s.distance=distances[detail];s.size=sizes[detail];
    if (!s.size) return;
    try {
        s.destroy_shadow=host.resolve<VoidMethod>("??1C3D_SHADOW@@QEAA@XZ");
        s.clear_objects=host.resolve<VoidMethod>("?ClearShadowObects@C3D_SHADOW@@QEAAXXZ");
        s.destroy_texture=host.resolve<decltype(s.destroy_texture)>("?Destroy@C3DAPI_D3D11_TEXTURE@@UEAAX_N@Z");
        s.build_cascades=host.resolve<decltype(s.build_cascades)>("?BuildCascadeShadowMatrix2@C3D_SHADOW@@QEAAXPEAVC3D_CAMERA@@VC3DVECTOR3@@MMMMMHMM@Z");
        s.set_targets=host.resolve<decltype(s.set_targets)>("?SetRenderTargets@C3DAPI_D3D11_DEVICE@@UEAAXIPEAPEAVC3DAPI_TEXTURE@@PEAV2@H@Z");
        s.set_default_target=host.resolve<decltype(s.set_default_target)>("?SetRenderTargetsDefault@C3DAPI_D3D11_DEVICE@@UEAAXH@Z");
        s.clear_target=host.resolve<decltype(s.clear_target)>("?ClearRenderTarget@C3DAPI_D3D11_DEVICE@@UEAAXKKH@Z");
        s.set_viewport=host.resolve<decltype(s.set_viewport)>("?SetViewPort@C3DAPI_D3D11_DEVICE@@UEAAXVC3DVIEWPORT9@@@Z");
        s.set_shadow=host.resolve<decltype(s.set_shadow)>("?RenderingSetShadow@C3D_MIDDLEPOINT@@QEAAXPEAVC3D_SHADOW@@H@Z");
        s.set_node=host.resolve<Pair>("?RenderingSetNodeShadow@C3D_MIDDLEPOINT@@QEAAXPEAVC3D_NODE@@@Z");
        s.copy_target=host.resolve<Pair>("?RenderTargetCopyInto2DTexture@C3DAPI_D3D11_TEXTURE@@UEAAXPEAVC3DAPI_TEXTURE@@@Z");
        s.set_texture=host.resolve<decltype(s.set_texture)>("?SetTexture@C3DAPI_D3D11_TEXTURE@@UEAAXIPEAVC3DAPI_SHADERS@@@Z");
        s.get_matrices=host.resolve<decltype(s.get_matrices)>("?GetLightShadowMatrixCascadesArray@C3D_SHADOW@@QEAAPEAVC3DMATRIX@@XZ");
        s.get_distances=host.resolve<decltype(s.get_distances)>("?GetLightShadowCascadesDistances@C3D_SHADOW@@QEAAPEAMXZ");
        s.get_bias=host.resolve<decltype(s.get_bias)>("?GetZBias@C3D_SHADOW@@QEAAMM@Z");
        s.get_handle=host.resolve<decltype(s.get_handle)>("?ShaderGetHandle@C3D_MIDDLEPOINT@@QEAAPEBDPEBD@Z");
        s.set_float=host.resolve<decltype(s.set_float)>("?ShaderSetFloat@C3D_MIDDLEPOINT@@QEAAXPEBDM@Z");
        s.set_float_array=host.resolve<decltype(s.set_float_array)>("?ShaderSetFloatArray@C3D_MIDDLEPOINT@@QEAAXPEBDPEBMI@Z");
        s.set_projection=host.resolve<decltype(s.set_projection)>("?ShaderSetTextureProjectionMatrixCascades@C3D_MIDDLEPOINT@@QEAAXPEBDPEAVC3DMATRIX@@V2@I@Z");
        host.resolve<void*(*)(void*)>("??0C3D_SHADOW@@QEAA@XZ")(s.shadow.data());s.constructed=true;
        auto create=host.resolve<void*(*)(void*,const char*)>("?CreateManagedTexture@C3D_MIDDLEPOINT@@QEAAPEAVC3DAPI_TEXTURE@@PEBD@Z");
        const auto name="NativeViewerShadow"+std::to_string(++texture_serial);
        s.sample=create(host.middlepoint(),(name+"Sample").c_str());
        s.target=create(host.middlepoint(),(name+"Target").c_str());
        s.depth=create(host.middlepoint(),(name+"Depth").c_str());
        if(!s.sample||!s.target||!s.depth)throw std::runtime_error("Cannot allocate native shadow targets");
        // Same native texture relationship as SOVIET64 140005920 and the
        // existing terrain_loader final stage: R32F sample/RT, D32S8 depth.
        const auto create_sample=host.resolve<int(*)(void*,unsigned,unsigned,int,bool,bool,int)>(
            "?CreateEmpty@C3DAPI_D3D11_TEXTURE@@UEAAHIIW4_C3DFORMAT@@_N1W4_C3DMULTISAMPLING@@@Z");
        const auto create_target=host.resolve<int(*)(void*,unsigned,unsigned,int,int,void*)>(
            "?CreateRenderTargetColor@C3DAPI_D3D11_TEXTURE@@UEAAHIIW4_C3DFORMAT@@W4_C3DMULTISAMPLING@@PEAVC3DAPI_TEXTURE@@@Z");
        const auto create_depth=host.resolve<int(*)(void*,unsigned,unsigned,int,int,void*)>(
            "?CreateRenderTargetDepth@C3DAPI_D3D11_TEXTURE@@UEAAHIIW4_C3DFORMAT@@W4_C3DMULTISAMPLING@@PEAVC3DAPI_TEXTURE@@@Z");
        for (;;) {
            const int sample_result=create_sample(s.sample,s.size,s.size,0x79,true,false,0);
            const int target_result=sample_result?0:create_target(s.target,s.size,s.size,0x79,0,s.sample);
            const int depth_result=(sample_result||target_result)?0:create_depth(s.depth,s.size,s.size,0x32,0,nullptr);
            if (!sample_result && !target_result && !depth_result) break;
            // Out-of-memory and size-limit failures can be retried at the next
            // native atlas resolution. Keep the configured cascade distances.
            const bool allocation_failed=sample_result==2 || target_result==2 || depth_result==1;
            if (!allocation_failed || s.size<=2048)
                throw std::runtime_error("Cannot allocate native shadow atlas at "+std::to_string(s.size)+
                    " (texture "+std::to_string(sample_result)+", target "+std::to_string(target_result)+
                    ", depth "+std::to_string(depth_result)+")");
            for(void* texture:{s.target,s.depth,s.sample})s.destroy_texture(texture,true);
            s.size/=2;
            std::clog<<"Retrying native shadow atlas allocation at "<<s.size<<" pixels\n";
        }
    } catch(...) { shutdown();throw; }
}

void NativeShadow::update(void* camera,const SceneVector& sun_direction) {
    auto& s=*impl_;
    const auto& d=sun_direction;
    if(!s.constructed||!camera)throw std::runtime_error("Native shadow update requires a camera and initialized shadows");
    if(s.rendering)throw std::runtime_error("Cannot change native shadow matrices during a cascade pass");
    if(!std::isfinite(d.x)||!std::isfinite(d.y)||!std::isfinite(d.z)||
       d.x*d.x+d.y*d.y+d.z*d.z<.000001f)
        throw std::invalid_argument("Invalid native shadow light direction");
    // SOVIET64 140008F50: extend the caster frustum behind the camera as the
    // sun approaches the horizon. C3D owns fitting and texel stabilization.
    const float back=sun_frustum_extension(d.y);
    alignas(16) const SceneVector direction=d;
    s.clear_objects(s.shadow.data());
    s.build_cascades(s.shadow.data(),camera,&direction,back,175.f,500.f,1000.f,
                     s.distance,static_cast<int>(s.size),.3f,160.f);
    s.matrices_ready=true;
}
void NativeShadow::begin() {
    auto& s=*impl_;
    if(!s.matrices_ready||s.rendering)throw std::runtime_error("Native shadow pass is not ready");
    s.set_targets(s.device,1,&s.target,s.depth,-1);
    s.clear_target(s.device,3,0xffffffff,-1);
    s.rendering=true;s.cascade_active=false;
}
void NativeShadow::begin_cascade(unsigned index) {
    auto& s=*impl_;
    if(!s.rendering||index>=4)throw std::invalid_argument("Invalid native shadow cascade");
    const auto half=s.size/2;
    alignas(16) const NativeViewport viewport{(index&1)*half,(index>>1)*half,half,half,1.f,3000.f};
    s.set_viewport(s.device,&viewport);
    s.set_shadow(s.host->middlepoint(),s.shadow.data(),static_cast<int>(index));
    s.cascade_active=true;
}
const float* NativeShadow::cascade_matrix(unsigned index) const {
    auto& s=*impl_;
    if(!s.rendering||!s.cascade_active||index>=4)throw std::invalid_argument("Invalid native shadow cascade");
    return static_cast<const float*>(s.get_matrices(s.shadow.data()))+16*index;
}
void NativeShadow::set_caster_node(void* node) {
    auto& s=*impl_;
    if(!s.rendering||!s.cascade_active||!node)throw std::runtime_error("Native caster requires an active cascade and node");
    s.set_node(s.host->middlepoint(),node);
}
void NativeShadow::end() noexcept {
    auto& s=*impl_;
    if(!s.rendering)return;
    s.set_default_target(s.device,-1);
    // Native D3D11 implementation deliberately does nothing for this linked
    // sample/RT pair. Keep the engine operation for its native lifecycle.
    s.copy_target(s.target,s.sample);
    s.rendering=false;s.cascade_active=false;
}
void NativeShadow::bind_receiver(void* shader,unsigned texture_slot,float native_bias) {
    auto& s=*impl_;
    if(!s.matrices_ready||s.rendering||!shader||texture_slot>=32||!std::isfinite(native_bias)||native_bias<0)
        throw std::invalid_argument("Invalid native shadow receiver binding");
    auto mp=s.host->middlepoint();
    s.set_texture(s.sample,texture_slot,shader);
    s.scalar("ShadowZBias",s.get_bias(s.shadow.data(),native_bias));
    s.scalar("ShadowMapSize",static_cast<float>(s.size));
    s.scalar("ShadowOffStart",s.distance*.85f);
    s.scalar("ShadowOffEnd",s.distance);
    alignas(16) const float identity[16]{1,0,0,0,0,1,0,0,0,0,1,0,0,0,0,1};
    // This native helper takes a parameter NAME, applies atlas quadrants,
    // half-texel offsets and transposition. Do not remap its result again.
    s.set_projection(mp,"ShadowProjMatrixCascades",s.get_matrices(s.shadow.data()),identity,s.size);
    s.set_float_array(mp,s.get_handle(mp,"ShadowCascadesDistances"),s.get_distances(s.shadow.data()),4);
}
void NativeShadow::shutdown() noexcept {
    auto& s=*impl_;if(!s.host)return;
    end();
    if(s.set_shadow)s.set_shadow(s.host->middlepoint(),nullptr,0);
    // Managed objects remain in EngineHost's manager; release their GPU
    // resources here in dependency order, never delete with our CRT.
    if(s.destroy_texture)for(void* texture:{s.target,s.depth,s.sample})if(texture)s.destroy_texture(texture,true);
    if(s.constructed&&s.destroy_shadow)s.destroy_shadow(s.shadow.data());
    s=Impl{};
}
bool NativeShadow::ready() const noexcept { return impl_->matrices_ready; }
void* NativeShadow::native_shadow() const noexcept { return impl_->constructed?impl_->shadow.data():nullptr; }
void* NativeShadow::texture() const noexcept { return impl_->sample; }
std::uint32_t NativeShadow::atlas_size() const noexcept { return impl_->size; }
float NativeShadow::far_distance() const noexcept { return impl_->distance; }
}
