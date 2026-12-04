#pragma once
#include "engine_host.h"
#include "terrain_scene.h"
#include <algorithm>
#include <array>
#include <cmath>
#include <cstddef>
#include <cstdint>
#include <stdexcept>
#include <vector>

namespace native_viewer {

// C3D's native particle shader can blend its HDR fog colour with texture alpha.
// Use one horizontal billboard so the outer ocean fades in world metres even
// when the camera looks straight down and every water pixel has equal depth.
class NativeOceanHaze {
public:
    void draw(EngineHost& host,const SceneVector& eye,void* lighting,float level,
              float terrain_half_extent,float ocean_half_extent) {
        if(!host_)initialize(host,terrain_half_extent,ocean_half_extent);
        auto mp=host.middlepoint();
        host.resolve<void(*)(void*,void*,const char*)>("?RenderingSetShaderPair@C3D_MIDDLEPOINT@@QEAAXPEAVC3DAPI_SHADERS@@PEBD@Z")(
            mp,shader_,"NormalNoMaterialAdd");
        // Full lighting upload supplies the same POST_SkyBoxFactor-scaled
        // FogColor used by the native water and the lower sky hemisphere.
        host.resolve<void(*)(void*,void*)>("?SetStaticConstantsAndTextures@C3D_LIGHTING@@QEAAXPEAVC3DAPI_SHADERS@@@Z")(lighting,shader_);
        const auto scalar=host.resolve<void(*)(void*,const char*,float)>("?ShaderSetFloat@C3D_MIDDLEPOINT@@QEAAXPEBDM@Z");
        const auto parameter=method<const char*(*)(void*,const char*)>(shader_,0x50);
        scalar(mp,parameter(shader_,"FogDensity"),100.f);
        scalar(mp,parameter(shader_,"FogPow"),1.f);
        method<void(*)(void*,unsigned,void*)>(mask_,0x70)(mask_,0,shader_);

        // The particle technique uses strict LESS. Move the plane toward the
        // eye along the original sightlines. Its silhouette stays coincident
        // with the sea even under grazing views. Account for the native ±0.875m
        // wave crests and depth quantization at the 6km editor far clip.
        const float bias=std::clamp(1.05f/std::max(1.05f,std::abs(eye.y-level)),.003f,.85f);
        const float half=ocean_half_extent*(1.f-bias);
        alignas(16) const std::array<float,16> matrix{
            half,0,0,0, 0,0,half,0, 0,-1,0,0,
            eye.x*bias,level+(eye.y-level)*bias,eye.z*bias,1};
        const std::array<float,3> zero{};
        host.resolve<void(*)(void*,const float*,bool,bool,bool,const float*)>(
            "?CreateFromMatrix@C3D_NODE@@QEAAXVC3DMATRIX@@_N11VC3DVECTOR3@@@Z")(
                plane_.data(),matrix.data(),true,true,true,zero.data());
        host.resolve<void(*)(void*,void*,bool,bool,bool,float)>("?RenderingSetNode@C3D_MIDDLEPOINT@@QEAAXPEAVC3D_NODE@@_N11M@Z")(
            mp,plane_.data(),false,false,false,0);
        alignas(16) const std::array<float,16> identity{1,0,0,0,0,1,0,0,0,0,1,0,0,0,0,1};
        alignas(16) const std::array<float,4> tint{1,1,1,1};
        begin_(billboard_.data(),4);
        content_(billboard_.data(),identity.data(),tint.data(),1);
        end_(billboard_.data());
    }

    void shutdown() noexcept {
        if(initialized_)destroy_(billboard_.data());
        if(constructed_)destruct_(billboard_.data());
        if(mask_)destroy_texture_(mask_,true);
        host_=nullptr;mask_=nullptr;shader_=nullptr;
        initialized_=false;constructed_=false;
    }

private:
    using Unary=void(*)(void*);
    template<class Fn> static Fn method(void* object,size_t offset) {
        return reinterpret_cast<Fn>((*static_cast<void***>(object))[offset/sizeof(void*)]);
    }
    void initialize(EngineHost& host,float inner,float outer) {
        if(!(inner>0&&outer>inner))throw std::invalid_argument("Invalid island ocean extents");
        destroy_=host.resolve<Unary>("?Destroy@C3D_BILLBOARD@@QEAAXXZ");
        destruct_=host.resolve<Unary>("??1C3D_BILLBOARD@@QEAA@XZ");
        destroy_texture_=host.resolve<decltype(destroy_texture_)>("?Destroy@C3DAPI_D3D11_TEXTURE@@UEAAX_N@Z");
        begin_=host.resolve<decltype(begin_)>("?RenderEffectBegin@C3D_BILLBOARD@@QEAAXW4BILLBOARD_TYPE_INDEX@@@Z");
        content_=host.resolve<decltype(content_)>("?RenderEffectContentNormal@C3D_BILLBOARD@@QEAAXPEAVC3DMATRIX@@PEAVC3DVECTOR4@@H@Z");
        end_=host.resolve<Unary>("?RenderEffectEnd@C3D_BILLBOARD@@QEAAXXZ");
        host_=&host;
        try {
            constexpr int side=256;
            std::vector<std::uint32_t> pixels(side*side);
            const float feather=(outer-inner)*.9f;
            for(int y=0;y<side;++y)for(int x=0;x<side;++x) {
                const float dx=((2*x+1.f)/side-1.f)*outer;
                const float dz=((2*y+1.f)/side-1.f)*outer;
                const float t=std::clamp((std::hypot(dx,dz)-inner)/feather,0.f,1.f);
                const auto alpha=static_cast<std::uint32_t>(std::lround(255.f*t*t*(3.f-2.f*t)));
                pixels[y*side+x]=0x00ffffffu|(alpha<<24);
            }
            auto mp=host.middlepoint();
            shader_=host.create_shader("default_particles.ini");
            mask_=host.resolve<void*(*)(void*,const char*)>("?CreateManagedTexture@C3D_MIDDLEPOINT@@QEAAPEAVC3DAPI_TEXTURE@@PEBD@Z")(mp,"NativeViewerOceanHaze");
            if(!mask_||host.resolve<int(*)(void*,unsigned,unsigned,int,const void*)>("?CreateFromData@C3DAPI_D3D11_TEXTURE@@UEAAHIIW4_C3DFORMAT@@PEAE@Z")(
                    mask_,side,side,1,pixels.data())!=0)
                throw std::runtime_error("Could not create the island ocean haze mask");
            billboard_={};
            host.resolve<void*(*)(void*)>("??0C3D_NODE@@QEAA@XZ")(plane_.data());
            host.resolve<void*(*)(void*)>("??0C3D_BILLBOARD@@QEAA@XZ")(billboard_.data());
            constructed_=true;
            host.resolve<void(*)(void*,void*)>("?Initialize@C3D_BILLBOARD@@QEAAXPEAVC3D_MIDDLEPOINT@@@Z")(billboard_.data(),mp);
            initialized_=true;
        } catch(...) {shutdown();throw;}
    }
    EngineHost* host_{};
    void* shader_{};
    void* mask_{};
    alignas(16) std::array<std::byte,0x10710> billboard_{};
    alignas(16) std::array<std::byte,0xc0> plane_{};
    bool constructed_{},initialized_{};
    Unary destroy_{},destruct_{},end_{};
    void (*destroy_texture_)(void*,bool){};
    void (*begin_)(void*,int){};
    void (*content_)(void*,const float*,const float*,int){};
};
}
