#include "terrain_border.h"
#include "engine_host.h"
#include <cmath>
#include <vector>

namespace native_viewer {
namespace {
struct Vertex {
    SceneVector position, normal{0,1,0}, tangent{1,0,0}, binormal{0,0,1};
    float u,v;
};
static_assert(sizeof(Vertex)==56);

template<class Fn> Fn method(void* object,size_t offset) {
    return reinterpret_cast<Fn>((*static_cast<void***>(object))[offset/sizeof(void*)]);
}

float shore_x(float z,float direction) {
    // The authored shoreline fixes the boundary's endpoints. A later excavation
    // lowers the graphic into the cut without moving the national border.
    float land=0.f,sea=direction*terrain_preset_extent(TerrainPreset::BuildingBorder)*.5f;
    for(int step=0;step<18;++step) {
        const float x=(land+sea)*.5f;
        if(terrain_preset_height(TerrainPreset::BuildingBorder,x,z)>0)land=x;
        else sea=x;
    }
    return (land+sea)*.5f;
}

template<class Sample>
void append_grid(std::vector<Vertex>& triangles,float span_x,float span_z,const Sample& sample) {
    // Two metres tracks the sub-metre native heightmap through coastal slopes
    // and editor brushes while keeping both decals in two static GPU buffers.
    const int columns=std::max(1,int(std::ceil(span_x/2.f)));
    const int rows=std::max(1,int(std::ceil(span_z/2.f)));
    std::vector<Vertex> grid(static_cast<size_t>(columns+1)*(rows+1));
    for(int z=0;z<=rows;++z)for(int x=0;x<=columns;++x)
        grid[static_cast<size_t>(z)*(columns+1)+x]=sample(float(x)/columns,float(z)/rows);
    triangles.reserve(triangles.size()+static_cast<size_t>(columns)*rows*6);
    for(int z=0;z<rows;++z)for(int x=0;x<columns;++x) {
        const auto i=static_cast<size_t>(z)*(columns+1)+x, j=i+columns+1;
        triangles.insert(triangles.end(),{grid[i],grid[i+1],grid[j],grid[i+1],grid[j+1],grid[j]});
    }
}
}

void TerrainBorder::rebuild(EngineHost& host,void* terrain,ID3D11Resource* device_resource,
        void* stripe_mesh,const ModelBounds& stripe,void* emblem_mesh,const ModelBounds& emblem) {
    const auto height=host.resolve<float(*)(void*,const SceneVector*)>("?CollisionTerrainHeightOverPoint@C3D_TERRAIN@@QEAAMVC3DVECTOR3@@@Z");
    const auto vertex=[&](float x,float z,float u,float v) {
        Vertex point{{x,0,z}};
        point.position.y=height(terrain,&point.position)+.08f;
        point.u=u;point.v=v;
        return point;
    };
    // SOVIET64 140411820 scales the border meshes by five and fits the stripe
    // texture once per boundary segment. The custom-border emblems are 70 m
    // to the foreign side, at intervals of at most 500 m (14023F120).
    const float left=shore_x(0,-1),right=shore_x(0,1);
    const float repeat=(right-left)/(std::floor((right-left)/500.f)+1.f);
    const float near_z=stripe.minimum.x*5.f,far_z=stripe.maximum.x*5.f;
    std::array<std::vector<Vertex>,2> geometry;
    float last_t=-1,row_left{},row_right{};
    append_grid(geometry[0],right-left,far_z-near_z,[&](float s,float t) {
        const float z=std::lerp(near_z,far_z,t);
        if(t!=last_t){row_left=shore_x(z,-1);row_right=shore_x(z,1);last_t=t;}
        const float x=std::lerp(row_left,row_right,s);
        return vertex(x,z,x/repeat+.5f,1.f-t);
    });
    const float emblem_width=(emblem.maximum.x-emblem.minimum.x)*5.f;
    const float emblem_depth=(emblem.maximum.z-emblem.minimum.z)*5.f;
    for(int index=int(std::ceil((left+emblem_width*.5f)/repeat));index<=int(std::floor((right-emblem_width*.5f)/repeat));++index) {
        const float center_x=index*repeat;
        append_grid(geometry[1],emblem_width,emblem_depth,[&](float s,float t) {
            const float x=center_x+5.f*std::lerp(emblem.minimum.x,emblem.maximum.x,s);
            const float z=-70.f+5.f*std::lerp(emblem.minimum.z,emblem.maximum.z,t);
            // The installed emblem maps bitmap right toward -Z and down toward +X.
            return vertex(x,z,std::lerp(.993932f,.001984f,t),std::lerp(.001992f,.998008f,s));
        });
    }
    Microsoft::WRL::ComPtr<ID3D11Device> device;
    device_resource->GetDevice(&device);
    std::array<Batch,2> next;
    for(size_t i=0;i<next.size();++i) {
        auto& batch=next[i];auto* mesh=i==0?stripe_mesh:emblem_mesh;
        batch.material=host.resolve<void*(*)(void*)>("?GetMaterial@C3D_MESH@@QEAAPEAVC3D_MATERIAL@@XZ")(mesh);
        batch.format=host.resolve<void*(*)(void*)>("?GetVertFormat@C3D_MESH@@QEAAPEAVC3DAPI_VERTFORMAT@@XZ")(mesh);
        if(!batch.material||!batch.format||host.resolve<int(*)(void*)>("?GetFormatSize@C3DAPI_VERTFORMAT@@QEAAHXZ")(batch.format)!=sizeof(Vertex))
            throw std::runtime_error("Unexpected native terrain border mesh format");
        batch.count=static_cast<unsigned>(geometry[i].size());
        D3D11_BUFFER_DESC desc{};desc.ByteWidth=batch.count*sizeof(Vertex);
        desc.Usage=D3D11_USAGE_IMMUTABLE;desc.BindFlags=D3D11_BIND_VERTEX_BUFFER;
        D3D11_SUBRESOURCE_DATA data{};data.pSysMem=geometry[i].data();
        if(FAILED(device->CreateBuffer(&desc,&data,&batch.vertices)))throw std::runtime_error("Could not create terrain border buffer");
    }
    batches_=std::move(next);
}

void TerrainBorder::draw(EngineHost& host,void* shader,void* world_node) {
    // The editor's BumpBorderWithDepth uses the stock unlit alpha-clipped
    // border pixel shader and lets nearer land occlude the far bank.
    auto mp=host.middlepoint();
    host.resolve<void(*)(void*,void*,const char*)>("?RenderingSetShaderPair@C3D_MIDDLEPOINT@@QEAAXPEAVC3DAPI_SHADERS@@PEBD@Z")(mp,shader,"BumpBorderWithDepth");
    host.resolve<void(*)(void*)>("?RenderingSetLightingConstants@C3D_MIDDLEPOINT@@QEAAXXZ")(mp);
    host.resolve<void(*)(void*,void*,bool,bool,bool,float)>("?RenderingSetNode@C3D_MIDDLEPOINT@@QEAAXPEAVC3D_NODE@@_N11M@Z")(mp,world_node,true,false,false,0);
    Microsoft::WRL::ComPtr<ID3D11Device> device;batches_[0].vertices->GetDevice(&device);
    Microsoft::WRL::ComPtr<ID3D11DeviceContext> context;device->GetImmediateContext(&context);
    // C3D caches its last native vertex stream. Restore that binding after
    // drawing our subdivided copies so subsequent scene passes can reuse it.
    Microsoft::WRL::ComPtr<ID3D11Buffer> previous;
    UINT previous_stride{},previous_offset{};
    context->IAGetVertexBuffers(0,1,&previous,&previous_stride,&previous_offset);
    const unsigned passes=method<unsigned(*)(void*)>(shader,0x30)(shader);
    for(unsigned p=0;p<passes;++p) {
        method<void(*)(void*,unsigned,int)>(shader,0x40)(shader,p,-1);
        for(const auto& batch:batches_) {
            const UINT stride=sizeof(Vertex),offset=0;
            host.resolve<void(*)(void*,int)>("?UseThisVertexFormat@C3DAPI_D3D11_VERTFORMAT@@UEAAXH@Z")(batch.format,-1);
            context->IASetVertexBuffers(0,1,batch.vertices.GetAddressOf(),&stride,&offset);
            host.resolve<void(*)(void*,void*,bool,bool,int,float)>("?UseThisMaterial@C3D_MATERIAL@@QEAAXPEAVC3DAPI_SHADERS@@_N1HM@Z")(batch.material,shader,true,false,0,-1);
            method<void(*)(void*,int)>(shader,0x28)(shader,-1);
            host.resolve<void(*)(void*,int,unsigned,unsigned,int)>("?DrawPrimitive@C3DAPI_D3D11_DEVICE@@UEAAXW4_C3D_PRIMITIVE_TYPE@@IIH@Z")(*static_cast<void**>(mp),1,0,batch.count/3,-1);
        }
        method<void(*)(void*)>(shader,0x48)(shader);
    }
    method<void(*)(void*)>(shader,0x38)(shader);
    context->IASetVertexBuffers(0,1,previous.GetAddressOf(),&previous_stride,&previous_offset);
}
}
