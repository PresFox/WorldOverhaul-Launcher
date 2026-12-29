#include "terrain_preset.h"
#include "scene_heightmap.h"
#include "engine_host.h"
#include <cstddef>
#include <vector>

namespace native_viewer {
namespace {
struct NativeVector2 {float x{},z{};};
struct NativeVector3 {float x{},y{},z{};};
bool finite(const NativeVector3& value) {
    return std::isfinite(value.x)&&std::isfinite(value.y)&&std::isfinite(value.z);
}
}

float BuildingTerrainEdits::sample_height(TerrainPreset preset,float x,float z) const {
    return sample(preset,x,z,false);
}

float BuildingTerrainEdits::sample_lowering(TerrainPreset preset,float x,float z) const {
    return sample(preset,x,z,true);
}

float BuildingTerrainEdits::sample(TerrainPreset preset,float x,float z,bool lowering) const {
    if(!std::isfinite(x)||!std::isfinite(z))throw std::invalid_argument("Non-finite terrain coordinate");
    const auto untouched=[&] { return lowering ? 0.f : terrain_preset_height(preset,x,z); };
    if(empty()||preset_!=preset)return untouched();
    const float extent=terrain_preset_extent(preset);
    const float u=std::clamp((x-origin_x_)/extent*columns_,0.f,float(columns_-1));
    const float v=std::clamp((z-origin_z_)/extent*rows_,0.f,float(rows_-1));
    const int left=static_cast<int>(u), top=static_cast<int>(v);
    const int right=std::min(left+1,columns_-1), bottom=std::min(top+1,rows_-1);
    const auto saved=[&](int column,int row){return samples_[static_cast<std::size_t>(row)*columns_+column];};
    if(saved(left,top)<0.f&&saved(right,top)<0.f&&saved(left,bottom)<0.f&&saved(right,bottom)<0.f)
        return untouched();
    const auto at=[&](int column,int row) {
        const float value=saved(column,row);
        if(lowering&&value<0.f)return 0.f;
        const auto original=[&]{return terrain_preset_height(preset,origin_x_+extent*column/columns_,origin_z_+extent*row/rows_);};
        if(value<0.f)return original();
        const float edited=terrain_preset_base(preset)+value*terrain_preset_scale(preset);
        // Compare at the native sample before interpolating. Subtracting the
        // continuous mountain profile from an interpolated patch also measures
        // ordinary slope curvature, which would falsely expose dirt.
        return lowering ? std::max(0.f,original()-edited) : edited;
    };
    return std::lerp(std::lerp(at(left,top),at(right,top),u-left),
                     std::lerp(at(left,bottom),at(right,bottom),u-left),v-top);
}

void apply_terrain_preset(EngineHost& host,void* terrain,TerrainPreset preset,const BuildingTerrainEdits* edits,
                          BridgeAssetTerrain bridge_asset,std::optional<RailBridgeTerrain> rail_bridge,float scene_size,
                          const SceneHeightmap* heightmap) {
    (void)terrain_preset_name(preset);
    if(preset==TerrainPreset::BridgeAsset)validate_bridge_asset_terrain(bridge_asset);
    if(!terrain)throw std::invalid_argument("Terrain preset requires a native terrain");

    // Resolve and validate before modifying native state. These are public C3D
    // editor methods, not layout writes or a second terrain mesh implementation.
    using Void=void(*)(void*);
    const auto get_position=host.resolve<void(*)(void*,NativeVector3*)>("?GetPosition@C3D_TERRAIN@@QEAA?AVC3DVECTOR3@@XZ");
    const auto get_offset=host.resolve<void(*)(void*,NativeVector3*)>("?GetOffset@C3D_TERRAIN@@QEAA?AVC3DVECTOR3@@XZ");
    const auto get_size=host.resolve<void(*)(void*,NativeVector2*)>("?GetTerrainSize@C3D_TERRAIN@@QEAA?AVC3DVECTOR2@@XZ");
    const auto get_width=host.resolve<int(*)(void*)>("?GetHeightmapSizeX@C3D_TERRAIN@@QEAAHXZ");
    const auto get_depth=host.resolve<int(*)(void*)>("?GetHeightmapSizeZ@C3D_TERRAIN@@QEAAHXZ");
    const auto get_texture=host.resolve<void*(*)(void*)>("?GetHeightmapTexture@C3D_TERRAIN@@QEAAPEAVC3DAPI_TEXTURE@@XZ");
    const auto get_quadtree=host.resolve<void*(*)(void*)>("?GetQuadtree@C3D_TERRAIN@@QEAAPEAVC3D_QUADTREE@@XZ");
    const auto set_position=host.resolve<void(*)(void*,const NativeVector3*)>("?SetPosition@C3D_TERRAIN@@QEAAXVC3DVECTOR3@@@Z");
    // The setter takes the 8-byte C3DVECTOR2 value in RDX on x64. Unlike the
    // vector3 setter, it does not receive a pointer.
    const auto set_size=host.resolve<void(*)(void*,NativeVector2)>("?SetTerrainSize@C3D_TERRAIN@@QEAAXVC3DVECTOR2@@@Z");
    const auto get_tile_size=host.resolve<float(*)(void*,int)>("?GetTileSize@C3D_TERRAIN@@QEAAMH@Z");
    const auto set_tile_size=host.resolve<void(*)(void*,int,float)>("?SetTileSize@C3D_TERRAIN@@QEAAXHM@Z");
    const auto set_scale=host.resolve<void(*)(void*,float)>("?SetTerrainHeight@C3D_TERRAIN@@QEAAXM@Z");
    const auto open=host.resolve<Void>("?HeightmapTextureOpen@C3D_TERRAIN@@QEAAXXZ");
    const auto close=host.resolve<Void>("?HeightmapTextureClose@C3D_TERRAIN@@QEAAXXZ");
    const auto set_texel=host.resolve<void(*)(void*,int,int,float)>("?TextureAccesSetTexelFloat@C3DAPI_D3D11_TEXTURE@@UEAAXHHM@Z");
    const auto regenerate_collision=host.resolve<Void>("?RegenerateCollisionDataSoviet@C3D_TERRAIN@@QEAAXXZ");
    const auto regenerate_normals=host.resolve<Void>("?RegenerateCollisionNormalDataSoviet@C3D_TERRAIN@@QEAAXXZ");
    const auto update_height_info=host.resolve<Void>("?UpdateHeightmapInfoSoviet@C3D_QUADTREE@@QEAAXXZ");
    const auto generate_world_info=host.resolve<Void>("?GenerateWorldInfoFromHeightmapInfoDefault@C3D_QUADTREE@@QEAAXXZ");

    NativeVector3 position{},offset{};NativeVector2 size{};
    get_position(terrain,&position);get_offset(terrain,&offset);get_size(terrain,&size);
    const int width=get_width(terrain),depth=get_depth(terrain);
    void* texture=get_texture(terrain);void* quadtree=get_quadtree(terrain);
    if(!texture||!quadtree||!finite(position)||!finite(offset)||!std::isfinite(size.x)||!std::isfinite(size.z)||
       size.x<=0||size.z<=0||width<2||depth<2||width>4096||depth>4096)
        throw std::runtime_error("Native terrain has invalid heightmap dimensions or resources");

    const float extent=preset==TerrainPreset::Scene?scene_size:terrain_preset_extent(preset);
    if(!(extent>=64.f&&extent<=4000.f))throw std::invalid_argument("Invalid scene world size");
    if(heightmap&&preset!=TerrainPreset::Scene)throw std::invalid_argument("Heightmap requires a scene terrain");
    const float base=heightmap?preview_ground_elevation+heightmap->min_height():terrain_preset_base(preset);
    const float scale=heightmap?heightmap->max_height()-heightmap->min_height():
        preset==TerrainPreset::Bridge && rail_bridge
        ? std::max(terrain_preset_scale(preset),rail_bridge->bank_elevation-base)
        : terrain_preset_scale(preset);
    const bool rescale=size.x!=extent || size.z!=extent;
    // Project the new footprint before mutating terrain, so the sampled elevations
    // and interpolated collision surface agree when switching map sizes in-place.
    const float origin_x=rescale ? position.x-extent*.5f : offset.x;
    const float origin_z=rescale ? position.z-extent*.5f : offset.z;
    const bool restore=edits&&!edits->empty();
    if(restore&&(edits->preset_!=preset || edits->columns_!=width || edits->rows_!=depth ||
                 edits->origin_x_!=origin_x || edits->origin_z_!=origin_z))
        throw std::invalid_argument("Terrain edits belong to a different heightmap");

    std::vector<float> heights(static_cast<std::size_t>(width)*depth);
    for(int z=0;z<depth;++z)for(int x=0;x<width;++x) {
        // Native brushes and collision sampling divide by the sample count,
        // not count-1. Preserve this mapping at both edges of the private map.
        const float world_x=origin_x+static_cast<float>(x)*extent/static_cast<float>(width);
        const float world_z=origin_z+static_cast<float>(z)*extent/static_cast<float>(depth);
        const std::size_t index=static_cast<std::size_t>(z)*width+x;
        const float saved=restore ? edits->samples_[index] : -1.f;
        const float normalized=saved>=0.f ? saved : heightmap?
            std::clamp((heightmap->offset(world_x,world_z)-heightmap->min_height())/scale,0.f,1.f):
            (terrain_preset_height(preset,world_x,world_z,bridge_asset,rail_bridge)-base)/scale;
        if(!std::isfinite(normalized)||normalized<0||normalized>1)
            throw std::runtime_error("Terrain preset exceeds the native heightmap range");
        heights[index]=normalized;
    }

    // C3D setters also synchronize the quadtree's world offset and height scale.
    // InitializeFromFolder can load a 1000 m quadtree beside a 500 m script.
    // Its terrain size getter reflects the script, but rendering takes each node's
    // bounds from the quadtree. Always synchronize both before regenerating them.
    set_size(terrain,{extent,extent});
    if(rescale) {
        for(int layer=0;layer<4;++layer)
            set_tile_size(terrain,layer,get_tile_size(terrain,layer)*extent/size.x);
    }
    position.y=base;
    set_position(terrain,&position);set_scale(terrain,scale);
    open(terrain);
    for(int z=0;z<depth;++z)for(int x=0;x<width;++x)
        set_texel(texture,x,z,heights[static_cast<std::size_t>(z)*width+x]);
    close(terrain);

    // Native bulk-import completion, SOVIET64 14022D340 / 140239B90. These
    // rebuild in-memory GPU, collision normals and quadtree bounds together.
    // No Save/SaveCollisionData call: installed terrain files stay untouched.
    regenerate_collision(terrain);
    regenerate_normals(terrain);
    open(terrain);
    update_height_info(quadtree);
    close(terrain);
    generate_world_info(quadtree);
}

bool lower_building_terrain(EngineHost& host,void* terrain,TerrainPreset preset,BuildingTerrainEdits& edits,
                            float world_x,float world_z,float radius,float depth) {
    if(!terrain||(!is_building_terrain(preset)&&preset!=TerrainPreset::Scene))
        throw std::invalid_argument("Digging requires a building site or an XML water scene");
    NativeVector2 size{};
    host.resolve<void(*)(void*,NativeVector2*)>("?GetTerrainSize@C3D_TERRAIN@@QEAA?AVC3DVECTOR2@@XZ")(terrain,&size);
    const float extent=size.x;
    const float scale=host.resolve<float(*)(void*)>("?GetTerrainHeight@C3D_TERRAIN@@QEAAMXZ")(terrain);
    if(!std::isfinite(world_x)||!std::isfinite(world_z)||!(radius>0.f&&radius<=extent)||
       !(depth>0.f&&depth<=scale))throw std::invalid_argument("Invalid terrain brush dimensions or position");

    NativeVector3 origin{};
    host.resolve<void(*)(void*,NativeVector3*)>("?GetOffset@C3D_TERRAIN@@QEAA?AVC3DVECTOR3@@XZ")(terrain,&origin);
    if(!finite(origin))throw std::runtime_error("Invalid native terrain origin");
    if(world_x<origin.x||world_z<origin.z||world_x>origin.x+extent||world_z>origin.z+extent)return false;
    const int columns=host.resolve<int(*)(void*)>("?GetHeightmapSizeX@C3D_TERRAIN@@QEAAHXZ")(terrain);
    const int rows=host.resolve<int(*)(void*)>("?GetHeightmapSizeZ@C3D_TERRAIN@@QEAAHXZ")(terrain);
    if(columns<2||rows<2||columns>4096||rows>4096)throw std::runtime_error("Invalid native brush heightmap dimensions");
    auto* texture=host.resolve<void*(*)(void*)>("?GetHeightmapTexture@C3D_TERRAIN@@QEAAPEAVC3DAPI_TEXTURE@@XZ")(terrain);
    if(!texture)throw std::runtime_error("Missing native brush heightmap");
    const auto open=host.resolve<void(*)(void*)>("?HeightmapTextureOpen@C3D_TERRAIN@@QEAAXXZ");
    const auto close=host.resolve<void(*)(void*)>("?HeightmapTextureClose@C3D_TERRAIN@@QEAAXXZ");
    const auto read=host.resolve<float(*)(void*,int,int)>("?TextureAccesGetTexelFloat@C3DAPI_D3D11_TEXTURE@@UEAAMHH@Z");
    using Brush=void(*)(void*,const NativeVector3*,float,float,float,float,bool);
    const auto brush=host.resolve<Brush>("?EditRaiseLower@C3D_TERRAIN@@QEAAXVC3DVECTOR3@@MMMM_N@Z");

    const float step_x=extent/columns, step_z=extent/rows;
    const int left=std::max(0,static_cast<int>(std::floor((world_x-radius-origin.x)/step_x)));
    const int right=std::min(columns-1,static_cast<int>(std::ceil((world_x+radius-origin.x)/step_x)));
    const int top=std::max(0,static_cast<int>(std::floor((world_z-radius-origin.z)/step_z)));
    const int bottom=std::min(rows-1,static_cast<int>(std::ceil((world_z+radius-origin.z)/step_z)));
    if(left>right||top>bottom)return false;
    if(edits.samples_.empty()) {
        edits.samples_.assign(static_cast<std::size_t>(columns)*rows,-1.f);
        edits.columns_=columns; edits.rows_=rows; edits.preset_=preset;
        edits.origin_x_=origin.x; edits.origin_z_=origin.z;
    }else if(edits.preset_!=preset||edits.columns_!=columns||edits.rows_!=rows||
             edits.origin_x_!=origin.x||edits.origin_z_!=origin.z) {
        throw std::invalid_argument("Terrain brush edits belong to a different heightmap");
    }

    // Read and edit the staged native texture in one mapping. C3D's editor brush
    // writes collision heights and normals and expands the affected quadtree bounds.
    // No full-map collision regeneration or second texture upload is needed here.
    const int patch_width=right-left+1;
    std::vector<float> before(static_cast<std::size_t>(bottom-top+1)*patch_width);
    open(terrain);
    for(int z=top;z<=bottom;++z)for(int x=left;x<=right;++x)
        before[static_cast<std::size_t>(z-top)*patch_width+x-left]=read(texture,x,z);

    // Native radii are in texels. Its linear feather tapers to zero at the
    // perimeter, with full strength through the central quarter of the brush.
    constexpr float core=.25f;
    if(columns==rows) {
        const float outer=radius/step_x;
        // EditRaiseLower excludes exact equality to its inner radius. Moving the
        // boundary one float toward the edge avoids an untouched ring on aligned stamps.
        const float inner=std::nextafter(core*outer,outer);
        const NativeVector3 point{world_x,0,world_z};
        brush(terrain,&point,inner,outer,-depth/scale,0.f,false);
    }else {
        // A non-square heightmap has unequal texel sizes. Use the same native
        // operation at individual samples to keep the footprint circular in metres.
        for(int z=top;z<=bottom;++z)for(int x=left;x<=right;++x) {
            const NativeVector3 point{origin.x+x*step_x,0,origin.z+z*step_z};
            const float distance=std::hypot(point.x-world_x,point.z-world_z)/radius;
            if(distance>=1.f)continue;
            const float weight=std::min(1.f,(1.f-distance)/(1.f-core));
            brush(terrain,&point,.5f,.5f,-depth*weight/scale,0.f,false);
        }
    }
    bool changed=false;
    for(int z=top;z<=bottom;++z)for(int x=left;x<=right;++x) {
        const float height=read(texture,x,z);
        if(height==before[static_cast<std::size_t>(z-top)*patch_width+x-left])continue;
        edits.samples_[static_cast<std::size_t>(z)*columns+x]=height;
        if(is_building_terrain(preset)&&height*scale+terrain_preset_base(preset)<0.f)edits.below_water_=true;
        changed=true;
    }
    close(terrain);
    if(changed)edits.changed_=true;
    return changed;
}
}
