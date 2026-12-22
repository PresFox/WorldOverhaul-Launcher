#include "lamp_details.h"
#include "engine_host.h"
#include "terrain_scene.h"
#include <algorithm>
#include <cmath>
#include <cstddef>
#include <numbers>
#include <numeric>

namespace native_viewer {
namespace {
using Vec = SceneVector;
using Matrix = std::array<float, 16>;
using Allocate = void*(*)(void*, const char*);
using Pair = void(*)(void*, void*);

constexpr float cable_diameter = .01f;
constexpr float draw_distance = 450.f;
constexpr std::size_t max_pieces = 16384;
constexpr Matrix identity{1,0,0,0, 0,1,0,0, 0,0,1,0, 0,0,0,1};

// Core's cable_v1 profile, one metre along +Y. Emit a single, fixed NMF
// record directly for C3D so a fresh install needs no game-generated cable
// file. Wires cannot be picked or cast shadows, so omit collision streams.
struct CableMesh {
    char magic[8]{'B','3','D','M','H',0,'1','0'};
    std::uint32_t materials{1}, nodes{1}, bytes{};
    char material[64]{"lambert1"};
    std::uint32_t type{}, node_bytes{};
    char name[64]{"wo_wire"};
    std::uint32_t parent{0xffff};
    Matrix local{identity}, world{identity};
    ModelBounds bounds{{-.005f,0,-.005f},{.005f,1,.005f}};
    std::uint32_t lods{1}, lod_bytes{}, vertices{12}, indices{36}, groups{1}, extra{}, flags{0x13a}, extra_flags{};
    std::uint16_t triangles[36]{};
    Vec position[12]{}, normal[12]{}, tangent[12]{}, bitangent[12]{};
    std::array<float,2> uv[12]{};
    std::uint32_t first_index{}, index_count{36};
    std::uint16_t material_index{}, bones{};
};
static_assert(sizeof(CableMesh)==1100 && offsetof(CableMesh,triangles)==344);

void* create_mesh(EngineHost& host) {
    CableMesh cable;
    cable.bytes=sizeof cable;
    cable.node_bytes=sizeof cable - offsetof(CableMesh,type) + 4;
    cable.lod_bytes=sizeof cable - offsetof(CableMesh,lod_bytes) + 8;
    for (std::uint16_t i=0;i<6;++i) {
        const float u=i/6.f, angle=2.f*std::numbers::pi_v<float>*u;
        const float c=std::cos(angle), s=std::sin(angle);
        for (int ring=0;ring<2;++ring) {
            const auto v=i+6*ring;
            cable.position[v]={c*cable_diameter*.5f,float(ring),s*cable_diameter*.5f};
            cable.normal[v]={c,0,s};
            cable.tangent[v]={0,1,0};
            cable.bitangent[v]={-s,0,c};
            cable.uv[v]={u,float(ring)};
        }
        const auto j=std::uint16_t((i+1)%6);
        const std::uint16_t face[]{i,std::uint16_t(i+6),j,j,std::uint16_t(i+6),std::uint16_t(j+6)};
        std::copy_n(face,6,cable.triangles+6*i);
    }
    auto* mesh=host.resolve<Allocate>("?CreateManagedMesh@C3D_MIDDLEPOINT@@QEAAPEAVC3D_MESH@@PEBD@Z")(
        host.middlepoint(),"ViewerWorldLightWire");
    if (!mesh) throw std::runtime_error("Cannot allocate the WorldLight wire mesh");
    host.resolve<void(*)(void*,char*,void*,bool)>("?LoadFromMemory@C3D_MESH@@QEAAXPEADPEAVC3D_MIDDLEPOINT@@_N@Z")(
        mesh,reinterpret_cast<char*>(&cable),host.middlepoint(),false);
    return mesh;
}

void* new_texture(EngineHost& host, const std::string& key) {
    auto* texture=host.resolve<Allocate>("?CreateManagedTexture@C3D_MIDDLEPOINT@@QEAAPEAVC3DAPI_TEXTURE@@PEBD@Z")(
        host.middlepoint(),key.c_str());
    if (!texture) throw std::runtime_error("Cannot allocate a WorldLight wire texture");
    return texture;
}

void* blank_texture(EngineHost& host, const char* filename) {
    auto* texture=new_texture(host,std::string("ViewerWire_")+filename);
    const int result=host.resolve<int(*)(void*,const char*,int,int,unsigned,unsigned)>(
        "?Load2DFromFile@C3DAPI_D3D11_TEXTURE@@UEAAHPEBDHHIW4_C3DFORMAT@@@Z")(texture,filename,0,0,1,0);
    if (result!=0&&result!=3) throw std::runtime_error("Cannot load a WorldLight wire material texture");
    return texture;
}

std::uint32_t wire_rgb(const WorldLight& lamp) {
    const auto channel=[](float c){return std::uint32_t(std::lround(255.f*std::clamp(c,0.f,1.f)));};
    const auto& c=lamp.wire_color;
    return (channel(c[0])<<16)|(channel(c[1])<<8)|channel(c[2]);
}

Vec cross(Vec a, Vec b) { return {a.y*b.z-a.z*b.y,a.z*b.x-a.x*b.z,a.x*b.y-a.y*b.x}; }
Vec mul(Vec a, float k) { return {a.x*k,a.y*k,a.z*k}; }
float squared(Vec a) { return a.x*a.x+a.y*a.y+a.z*a.z; }
}

void* LampWires::material(EngineHost& host, std::uint32_t rgb) {
    if (const auto it=materials_.find(rgb);it!=materials_.end()) return it->second;
    if (!specular_) specular_=blank_texture(host,"blankspecular.dds");
    if (!bump_) bump_=blank_texture(host,"blankbump.dds");
    // A solid 4 x 4 RGBA DDS, with the same sRGB byte order as Core's ColorDds.
    std::array<std::uint32_t,48> dds{0x20534444,124,0x100f,4,4,16};
    dds[19]=32; dds[20]=0x41; dds[22]=32;
    dds[23]=0xff; dds[24]=0xff00; dds[25]=0xff0000; dds[26]=0xff000000; dds[27]=0x1000;
    std::fill(dds.begin()+32,dds.end(),0xff000000u|(rgb>>16)|(rgb&0xff00u)|((rgb&0xffu)<<16));
    const auto key="ViewerWire_"+std::to_string(rgb);
    auto* diffuse=new_texture(host,key+"_rgb");
    const int result=host.resolve<int(*)(void*,void*,unsigned,int,int,unsigned,unsigned)>(
        "?Load2DFromFileInMemory@C3DAPI_D3D11_TEXTURE@@UEAAHPEAXIHHIW4_C3DFORMAT@@@Z")(diffuse,dds.data(),sizeof dds,0,0,1,0);
    if (result!=0&&result!=3) throw std::runtime_error("Cannot load the WorldLight wire colour");
    auto* mat=host.resolve<Allocate>("?CreateManagedMaterial@C3D_MIDDLEPOINT@@QEAAPEAVC3D_MATERIAL@@PEBD@Z")(
        host.middlepoint(),key.c_str());
    if (!mat) throw std::runtime_error("Cannot create the WorldLight wire material");
    host.resolve<Pair>("?Create@C3D_MATERIAL@@QEAAXPEAVC3D_MIDDLEPOINT@@@Z")(mat,host.middlepoint());
    host.resolve<void(*)(void*,const char*)>("?AddSubMaterial@C3D_MATERIAL@@QEAAXPEBD@Z")(mat,"lambert1");
    const auto activate=host.resolve<void(*)(void*,unsigned,void*)>("?TextureActivate@C3D_MATERIAL@@QEAAXIPEAVC3DAPI_TEXTURE@@@Z");
    activate(mat,0,diffuse);
    activate(mat,1,specular_);
    activate(mat,2,bump_);
    materials_.emplace(rgb,mat);
    return mat;
}

void LampWires::draw(EngineHost& host, std::span<const WorldLight> lamps, Vec eye, void* camera,
                     const std::function<void(void*,void*)>& draw_mesh) {
    if (!camera || lamps.size()<2) return;
    // Each wire can be interleaved with others in the input. Preserve the
    // authored sequence within it, independent of the lighting grid or blink.
    order_.resize(lamps.size());
    std::iota(order_.begin(),order_.end(),std::size_t{});
    const auto by_wire=[&](auto a,auto b){return lamps[a].wire<lamps[b].wire;};
    if (!std::is_sorted(order_.begin(),order_.end(),by_wire))
        std::stable_sort(order_.begin(),order_.end(),by_wire);
    const auto visible=host.resolve<bool(*)(void*,const float*)>("?FrustumSphere@C3D_CAMERA@@QEAA_NPEBVC3DBSPHERE@@@Z");
    const auto place=host.resolve<void(*)(void*,const float*,bool,bool,bool,const Vec*)>(
        "?CreateFromMatrix@C3D_NODE@@QEAAXVC3DMATRIX@@_N11VC3DVECTOR3@@@Z");
    const auto bind=host.resolve<Pair>("?SetMaterial@C3D_MESH@@QEAAXPEAVC3D_MATERIAL@@@Z");
    alignas(16) std::array<std::byte,0xc0> node{};
    host.resolve<void*(*)(void*)>("??0C3D_NODE@@QEAA@XZ")(node.data());
    const Vec zero{};
    std::size_t drawn=0;
    for (std::size_t i=1;i<order_.size() && drawn<max_pieces;++i) {
        const auto& lamp=lamps[order_[i-1]];
        const auto& next=lamps[order_[i]];
        if (!lamp.wire || lamp.wire!=next.wire) continue;
        const auto& a=lamp.position;
        const auto& b=next.position;
        const Vec axis{b[0]-a[0],b[1]-a[1],b[2]-a[2]};
        const float length=std::sqrt(squared(axis));
        if (!(length>1e-4f)) continue;
        const float sphere[]{(a[0]+b[0])*.5f,(a[1]+b[1])*.5f,(a[2]+b[2])*.5f,length*.5f+lamp.wire_thickness};
        const float reach=draw_distance+sphere[3];
        if (squared({sphere[0]-eye.x,sphere[1]-eye.y,sphere[2]-eye.z})>reach*reach || !visible(camera,sphere)) continue;
        const Vec u=mul(axis,1.f/length);
        const Vec side=cross(u,std::abs(u.y)<.9f?Vec{0,1,0}:Vec{1,0,0});
        const float scale=lamp.wire_thickness/cable_diameter;
        const Vec x=mul(side,scale/std::sqrt(squared(side))), z=cross(x,u);
        alignas(16) const Matrix matrix{x.x,x.y,x.z,0, axis.x,axis.y,axis.z,0, z.x,z.y,z.z,0, a[0],a[1],a[2],1};
        place(node.data(),matrix.data(),true,true,true,&zero);
        if (!mesh_) mesh_=create_mesh(host);
        bind(mesh_,material(host,wire_rgb(lamp)));
        draw_mesh(mesh_,node.data());
        ++drawn;
    }
}
}
