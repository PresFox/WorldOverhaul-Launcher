#include "native_water.h"
#include "engine_host.h"
#include <array>
#include <atomic>
#include <cmath>
#include <cstddef>
#include <cstring>
#include <filesystem>
#include <stdexcept>

namespace native_viewer {
namespace {
using VoidMethod = void(*)(void*);
using Pair = void(*)(void*,void*);
struct Vector3 { float x,y,z; };
std::atomic_uint water_serial{};
template<class Fn> Fn virtual_method(void* object,std::size_t byte_offset) {
    return reinterpret_cast<Fn>((*static_cast<void***>(object))[byte_offset/sizeof(void*)]);
}
}

struct NativeWater::Impl {
    EngineHost* host{};
    // Native world initializer 140005920 allocates 0x668 bytes. Camera/node
    // sizes match the native owners already used by TerrainScene.
    alignas(16) std::array<std::byte,0x668> water{};
    alignas(16) std::array<std::byte,0x3c8> reflected_camera{};
    alignas(16) std::array<std::byte,0xc0> node{};
    void *reflection{},*refraction{},*shader{},*noise{};
    bool initialized{};
    VoidMethod destroy{},begin_bump{},end_bump{},render_bump{};
    VoidMethod begin_reflect{},end_reflect{},begin_refract{},end_refract{},render_water{};
    VoidMethod active_end{},lighting_constants{};
    Pair render_foam{},copy_reflected_camera{},set_camera{};
    void (*projector)(void*,float,void*){};
    void (*set_shader)(void*,void*,const char*){};
    void (*set_node)(void*,void*,bool,bool,bool,float){};
    void (*set_texture)(void*,unsigned,void*){};
    void (*destroy_texture)(void*,bool){};
    float (*get_height)(void*){};
    void (*set_height)(void*,float){};
    float (*get_size)(void*){};
    void (*set_size)(void*,float){};
    VoidMethod build_coords{};
    float asset_half_extent{};
    std::optional<float> plot_extent;
    bool (*get_refraction)(void*){};

    void finish_pass() noexcept {
        if(active_end){auto end=active_end;active_end=nullptr;end(water.data());}
    }
    template<class Draw> void pass(VoidMethod begin,VoidMethod end,Draw&& draw) {
        begin(water.data());active_end=end;
        try { draw(); } catch(...) {finish_pass();throw;}
        finish_pass();
    }
};

NativeWater::NativeWater() : impl_(std::make_unique<Impl>()) {}
NativeWater::~NativeWater(){shutdown();}

void NativeWater::initialize(EngineHost& host,const std::string& folder,std::uint32_t bump_size) {
    auto& s=*impl_;
    if(s.host)throw std::runtime_error("Native water is already initialized");
    if(folder.empty()||folder.size()>200||std::filesystem::path(folder).is_absolute()||
       bump_size<128||bump_size>2048||(bump_size&(bump_size-1)))
        throw std::invalid_argument("Invalid native water asset folder or bump target size");
    s.host=&host;
    try {
        // Resolve before constructing native objects so a missing export cannot
        // leave half-initialized C3D ownership behind.
        s.destroy=host.resolve<VoidMethod>("?Destroy@C3D_WATER@@QEAAXXZ");
        s.begin_bump=host.resolve<VoidMethod>("?BeginBump@C3D_WATER@@QEAAXXZ");
        s.end_bump=host.resolve<VoidMethod>("?EndBump@C3D_WATER@@QEAAXXZ");
        s.render_bump=host.resolve<VoidMethod>("?RenderBump@C3D_WATER@@QEAAXXZ");
        s.begin_reflect=host.resolve<VoidMethod>("?BeginReflect@C3D_WATER@@QEAAXXZ");
        s.end_reflect=host.resolve<VoidMethod>("?EndReflect@C3D_WATER@@QEAAXXZ");
        s.begin_refract=host.resolve<VoidMethod>("?BeginRefract@C3D_WATER@@QEAAXXZ");
        s.end_refract=host.resolve<VoidMethod>("?EndRefract@C3D_WATER@@QEAAXXZ");
        s.render_water=host.resolve<VoidMethod>("?RenderWater@C3D_WATER@@QEAAXXZ");
        s.render_foam=host.resolve<Pair>("?RenderTerrainCoastFoams@C3D_WATER@@QEAAXPEAVC3D_TERRAIN@@@Z");
        s.projector=host.resolve<decltype(s.projector)>("?CreateProjector@C3D_WATER@@QEAAXMPEAVC3DMATRIX@@@Z");
        s.copy_reflected_camera=host.resolve<Pair>("?CopyReflectionToRegularCamera@C3D_CAMERA@@QEAAXPEAV1@@Z");
        s.set_camera=host.resolve<Pair>("?RenderingSetCamera@C3D_MIDDLEPOINT@@QEAAXPEAVC3D_CAMERA@@@Z");
        s.get_height=host.resolve<decltype(s.get_height)>("?GetHeight@C3D_WATER@@QEAAMXZ");
        s.set_height=host.resolve<decltype(s.set_height)>("?SetHeight@C3D_WATER@@QEAAXM@Z");
        s.get_size=host.resolve<decltype(s.get_size)>("?GetSize@C3D_WATER@@QEAAMXZ");
        s.set_size=host.resolve<decltype(s.set_size)>("?SetSize@C3D_WATER@@QEAAXM@Z");
        s.build_coords=host.resolve<VoidMethod>("?BuildCoords@C3D_WATER@@QEAAXXZ");
        s.get_refraction=host.resolve<decltype(s.get_refraction)>("?GetRefraction@C3D_WATER@@QEAA_NXZ");
        s.set_shader=host.resolve<decltype(s.set_shader)>("?RenderingSetShaderPair@C3D_MIDDLEPOINT@@QEAAXPEAVC3DAPI_SHADERS@@PEBD@Z");
        s.lighting_constants=host.resolve<VoidMethod>("?RenderingSetLightingConstants@C3D_MIDDLEPOINT@@QEAAXXZ");
        s.set_node=host.resolve<decltype(s.set_node)>("?RenderingSetNode@C3D_MIDDLEPOINT@@QEAAXPEAVC3D_NODE@@_N11M@Z");
        s.set_texture=host.resolve<decltype(s.set_texture)>("?SetTexture@C3DAPI_D3D11_TEXTURE@@UEAAXIPEAVC3DAPI_SHADERS@@@Z");
        s.destroy_texture=host.resolve<decltype(s.destroy_texture)>("?Destroy@C3DAPI_D3D11_TEXTURE@@UEAAX_N@Z");
        const auto create=host.resolve<void*(*)(void*,const char*)>("?CreateManagedTexture@C3D_MIDDLEPOINT@@QEAAPEAVC3DAPI_TEXTURE@@PEBD@Z");
        const auto create_empty=host.resolve<int(*)(void*,unsigned,unsigned,int,bool,bool,int)>(
            "?CreateEmpty@C3DAPI_D3D11_TEXTURE@@UEAAHIIW4_C3DFORMAT@@_N1W4_C3DMULTISAMPLING@@@Z");
        const auto construct=host.resolve<void*(*)(void*)>("??0C3D_WATER@@QEAA@XZ");
        const auto construct_camera=host.resolve<void*(*)(void*)>("??0C3D_CAMERA@@QEAA@XZ");
        const auto construct_node=host.resolve<void*(*)(void*)>("??0C3D_NODE@@QEAA@XZ");
        const auto node_transform=host.resolve<void(*)(void*,const Vector3*,const Vector3*,const Vector3*)>(
            "?CreateFromPositionRotationScale@C3D_NODE@@QEAAXVC3DVECTOR3@@00@Z");
        const auto initialize=host.resolve<int(*)(void*,void*,char*,void*,void*,unsigned)>(
            "?InitializeFromFolder@C3D_WATER@@QEAAHPEAVC3D_MIDDLEPOINT@@PEADPEAVC3DAPI_TEXTURE@@2I@Z");
        // The native loader does not propagate individual texture-load failures.
        // Check its fixed assets first, using the same engine path prefix.
        const auto prefix=host.resolve<const char*(*)()>("?C3DPath_GetPathPrefix@@YAPEADXZ")();
        const auto asset_root=std::filesystem::path(prefix)/folder;
        for(const char* asset:{"script.ini","heightmap.dds","normalmap.dds","mirror.dds",
                              "waterstructure.dds","foam.dds","foamtile.dds","detailbump.dds"})
            if(!std::filesystem::is_regular_file(asset_root/asset))
                throw std::runtime_error("Missing native water asset: "+(asset_root/asset).string());
        s.shader=host.create_shader("default_water.ini");
        const auto name="NativeViewerWater"+std::to_string(++water_serial);
        s.reflection=create(host.middlepoint(),(name+"Reflection").c_str());
        s.refraction=create(host.middlepoint(),(name+"Refraction").c_str());
        if(!s.reflection||!s.refraction)throw std::runtime_error("Cannot allocate native water textures");
        // Native game defaults: RGBA16F reflection512/refraction1024. C3D
        // creates the associated colour/depth targets inside Initialize.
        if(create_empty(s.reflection,512,512,0x78,true,false,0)!=0||
           create_empty(s.refraction,1024,1024,0x78,true,false,0)!=0)
            throw std::runtime_error("Cannot create native water textures");
        s.noise=create(host.middlepoint(),"tiles_normal/graynoise.png");
        if(!s.noise)throw std::runtime_error("Cannot allocate native water noise texture");
        const auto noise_result=virtual_method<int(*)(void*,const char*,int,int,unsigned,unsigned)>(s.noise,0x10)(
            s.noise,"tiles_normal/graynoise.png",0,0,1,0);
        if(noise_result!=0&&noise_result!=3)throw std::runtime_error("Cannot load native water noise texture");
        construct(s.water.data());
        auto mutable_folder=folder;
        const auto status=initialize(s.water.data(),host.middlepoint(),mutable_folder.data(),s.reflection,s.refraction,bump_size);
        // Native Destroy assumes buffers exist. The native nonzero return is
        // its script-open failure before buffer creation; do not Destroy then.
        if(status!=0)throw std::runtime_error("Cannot load native water assets: "+folder);
        s.initialized=true;
        s.asset_half_extent=s.get_size(s.water.data());
        construct_camera(s.reflected_camera.data());
        construct_node(s.node.data());
        alignas(16) const Vector3 zero{},one{1,1,1};
        node_transform(s.node.data(),&zero,&zero,&one);
    } catch(...) {shutdown();throw;}
}

void NativeWater::render_prepasses(void* terrain,void* camera,float delta,
        const std::function<void(void*)>& draw_reflection,const std::function<void()>& draw_refraction) {
    auto& s=*impl_;
    if(!s.initialized||!terrain||!camera||!std::isfinite(delta)||delta<0)
        throw std::invalid_argument("Native water prepasses require initialized terrain, camera and valid time delta");
    if(s.active_end)throw std::runtime_error("Native water prepasses cannot be nested");
    const auto mp=s.host->middlepoint();
    // Use the actual camera for bump, reflection and refraction.
    s.projector(s.water.data(),delta,nullptr);
    try {
        s.pass(s.begin_bump,s.end_bump,[&]{
            s.set_shader(mp,s.shader,"PerspectiveBump");
            s.render_bump(s.water.data());
            s.set_shader(mp,s.shader,uses_refraction()?"PerspectiveBumpTerrainFoamOnlyFoam":"PerspectiveBumpTerrainFoam");
            s.render_foam(s.water.data(),terrain);
        });
        s.pass(s.begin_reflect,s.end_reflect,[&]{
            s.copy_reflected_camera(s.reflected_camera.data(),camera);
            if(draw_reflection)draw_reflection(s.reflected_camera.data());
        });
        s.pass(s.begin_refract,s.end_refract,[&]{
            if(uses_refraction()&&draw_refraction)draw_refraction();
        });
    } catch(...) {s.set_camera(mp,camera);throw;}
    // C3D modifies only the active camera's reflection matrices; its regular
    // view is untouched. Keep the regular camera registered for later passes.
    s.set_camera(mp,camera);
}

void NativeWater::draw_surface(bool lighting_transition,bool untiled) {
    auto& s=*impl_;
    if(!s.initialized||s.active_end)throw std::runtime_error("Native water surface is not ready");
    auto mp=s.host->middlepoint();
    const auto technique=lighting_transition?(untiled?"MeshTransitionUntiled":"MeshTransition"):(untiled?"MeshUntiled":"Mesh");
    s.set_shader(mp,s.shader,technique);
    s.lighting_constants(mp);
    s.set_node(mp,s.node.data(),true,false,false,0);
    s.set_texture(s.noise,21,s.shader);
    if(!s.plot_extent) {
        s.render_water(s.water.data());
        return;
    }
    // The x64 C3D_WATER::RenderWater method reads eight consecutive C3DVECTOR3s
    // (f00..f11, n00..n11) at +0x4F0 to build its grid. The native Mesh vertex
    // shader intersects those rays with Height. Narrow only these draw inputs:
    // all texture projection matrices still reflect the actual viewing position.
    // SetSize/BuildCoords alone defines the bump texture footprint, not this grid.
    using GridRays=std::array<Vector3,8>;
    constexpr size_t rays_offset=0x4f0;
    static_assert(sizeof(GridRays)==0x60 && rays_offset+sizeof(GridRays)<=sizeof(s.water));
    auto* native_rays=s.water.data()+rays_offset;
    struct RestoreRays {
        std::byte* target;
        GridRays saved;
        ~RestoreRays(){std::memcpy(target,saved.data(),sizeof(saved));}
    } restore{native_rays,{}};
    std::memcpy(restore.saved.data(),native_rays,sizeof(GridRays));
    const float edge=*s.plot_extent, y=level();
    const GridRays rays{{{-edge,y-1,-edge},{-edge,y-1,edge},{edge,y-1,-edge},{edge,y-1,edge},
                         {-edge,y+1,-edge},{-edge,y+1,edge},{edge,y+1,-edge},{edge,y+1,edge}}};
    std::memcpy(native_rays,rays.data(),sizeof(rays));
    s.render_water(s.water.data());
}
void NativeWater::shutdown() noexcept {
    auto& s=*impl_;if(!s.host)return;
    s.finish_pass();
    if(s.initialized&&s.destroy)s.destroy(s.water.data());
    // C3D's manager retains shader/asset/internal RT wrappers until EngineHost
    // closes. Only the two sample textures allocated by this owner are freed.
    if(s.destroy_texture)for(void* texture:{s.reflection,s.refraction})if(texture)s.destroy_texture(texture,true);
    s=Impl{};
}
bool NativeWater::ready() const noexcept {return impl_->initialized;}
void* NativeWater::object() const noexcept {return impl_->initialized?impl_->water.data():nullptr;}
float NativeWater::level() const noexcept {auto& s=*impl_;return s.initialized?s.get_height(s.water.data()):0.f;}
void NativeWater::set_level(float height) {
    auto& s=*impl_;
    if(!s.initialized||s.active_end||!std::isfinite(height))throw std::invalid_argument("Invalid native water level");
    s.set_height(s.water.data(),height);
}
void NativeWater::set_half_extent(std::optional<float> extent) {
    auto& s=*impl_;
    const float size=extent.value_or(s.asset_half_extent);
    if(!s.initialized||s.active_end||!std::isfinite(size)||size<=0)
        throw std::invalid_argument("Invalid native water extent");
    if(size!=s.get_size(s.water.data())) {
        s.set_size(s.water.data(),size);
        s.build_coords(s.water.data());
    }
    s.plot_extent=extent;
}
bool NativeWater::uses_refraction() const noexcept {auto& s=*impl_;return s.initialized&&s.get_refraction(s.water.data());}
}
