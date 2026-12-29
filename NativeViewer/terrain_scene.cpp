#include "terrain_scene.h"
#include "flowing_water.h"
#include "scene_heightmap.h"
#include "capture_bloom.h"
#include "capture_light.h"
#include "capture_metadata.h"
#include "capture_weather.h"
#include "terrain_border.h"
#include "engine_host.h"
#include "world_light_renderer.h"
#include "world_light_source.h"
#include "fixture_scene.h"
#include "fixture_catalogue.h"
#include "fixture_definition.h"
#include "lamp_details.h"
#include "preview_nmf_validation.h"
#include "enhanced_visuals.h"
#include "graphics_settings.h"
#include "time_of_day.h"
#include "native_shadow.h"
#include "native_water.h"
#include "native_timer.h"
#include "preview_effects.h"
#include "vehicle_motion.h"
#include "scene_citizen.h"
#include "scene_vegetation.h"
#include "scene_camera.h"
#include "scene_geometry_budget.h"
#include "model_visibility.h"
#include "billboard_layer.h"
#include "vehicle_trainset.h"
#include "preview_running_gear.h"
#include "native_ocean_haze.h"
#include "native_texture_staging.h"
#include <d3d11.h>
#include <wrl/client.h>
#include <algorithm>
#include <array>
#include <cmath>
#include <cstring>
#include <stdexcept>
#include <filesystem>
#include <limits>
#include <fstream>
#include <iomanip>
#include <iostream>
#include <sstream>
#include <map>
#include <mutex>
#include <numbers>
#include <set>
#include <tuple>
#include <utility>

namespace native_viewer {
namespace {
using Vec3 = SceneVector;
constexpr float underground_surface_opacity=.22f;
Vec3 add(Vec3 a,Vec3 b){return {a.x+b.x,a.y+b.y,a.z+b.z};}
Vec3 sub(Vec3 a,Vec3 b){return {a.x-b.x,a.y-b.y,a.z-b.z};}
Vec3 mul(Vec3 a,float k){return {a.x*k,a.y*k,a.z*k};}
Vec3 mul(Vec3 a,Vec3 b){return {a.x*b.x,a.y*b.y,a.z*b.z};}
Vec3 divide(Vec3 a,Vec3 b){return {a.x/b.x,a.y/b.y,a.z/b.z};}
float dot(Vec3 a,Vec3 b){return a.x*b.x+a.y*b.y+a.z*b.z;}
Vec3 rotate(Vec3 p,Vec3 r,bool inverse=false){
    auto axis=[&](int a,float t){const float c=std::cos(t),s=std::sin(t);if(a==0)p={p.x,p.y*c-p.z*s,p.y*s+p.z*c};if(a==1)p={p.x*c+p.z*s,p.y,-p.x*s+p.z*c};if(a==2)p={p.x*c-p.y*s,p.x*s+p.y*c,p.z};};
    if(inverse){axis(2,-r.z);axis(1,-r.y);axis(0,-r.x);}else{axis(0,r.x);axis(1,r.y);axis(2,r.z);}return p;
}
bool finite(Vec3 p){return std::isfinite(p.x)&&std::isfinite(p.y)&&std::isfinite(p.z);}
void validate_primitive(const PrimitiveState& p){
    if(p.id.empty()||p.id.size()>128||(p.type!="sphere"&&p.type!="box")||!finite(p.position)||!finite(p.rotation)||!finite(p.dimensions)||p.dimensions.x<=0||p.dimensions.y<=0||p.dimensions.z<=0||p.dimensions.x>100000||p.dimensions.y>100000||p.dimensions.z>100000)throw std::invalid_argument("Invalid primitive identity, type or geometry");
    for(float c:p.color)if(!std::isfinite(c)||c<0||c>1)throw std::invalid_argument("Primitive color must be within 0..1");
}
std::vector<Vec3> primitive_vertices(const PrimitiveState& p){
    std::vector<Vec3> v;
    auto emit=[&](Vec3 a){v.push_back(add(p.position,rotate({a.x*p.dimensions.x,a.y*p.dimensions.y,a.z*p.dimensions.z},p.rotation)));};
    if(p.type=="box"){
        const Vec3 c[]={{-.5f,-.5f,-.5f},{.5f,-.5f,-.5f},{.5f,.5f,-.5f},{-.5f,.5f,-.5f},{-.5f,-.5f,.5f},{.5f,-.5f,.5f},{.5f,.5f,.5f},{-.5f,.5f,.5f}};
        const int indices[]={0,2,1,0,3,2,4,5,6,4,6,7,0,1,5,0,5,4,3,7,6,3,6,2,0,4,7,0,7,3,1,2,6,1,6,5};for(int i:indices)emit(c[i]);
    }else{constexpr int rings=16,slices=32;auto point=[](float a,float b){return Vec3{.5f*std::cos(a)*std::sin(b),.5f*std::sin(a),.5f*std::cos(a)*std::cos(b)};};
        for(int y=0;y<rings;y++)for(int x=0;x<slices;x++){float a=-1.570796327f+3.141592654f*y/rings,b=6.283185307f*x/slices,da=3.141592654f/rings,db=6.283185307f/slices;emit(point(a,b));emit(point(a+da,b));emit(point(a+da,b+db));emit(point(a,b));emit(point(a+da,b+db));emit(point(a,b+db));}}
    return v;
}

const char* weather_file(std::string_view preset) {
    if(preset=="day")return "weathers/day1.ini";
    if(preset=="sunset")return "weathers/sunset2.ini";
    if(preset=="night")return "weathers/night.ini";
    throw std::invalid_argument("Weather must be day, sunset or night");
}
using Void = void(*)(void*);
using Ctor = void*(*)(void*);
using Pair = void(*)(void*,void*);
// These are x64 object extents, from the matching DLL's copy constructors,
// not x86 ModelViewer sizes. See native-viewer research for build identity.
template<std::size_t N> struct alignas(16) Storage {
    std::array<std::byte,N> bytes{};
    operator void*() { return bytes.data(); }
};
template<class Fn> Fn virtual_call(void* object, std::size_t byte_offset) {
    return reinterpret_cast<Fn>((*static_cast<void***>(object))[byte_offset / sizeof(void*)]);
}
}
struct TerrainScene::Impl {
    Impl(const std::filesystem::path& directory, const EnhancedVisuals& enhanced)
        : visuals(enhanced), staging_directory(directory) {}
    const EnhancedVisuals& visuals;
    EngineHost* host{};
    NativeShadow shadows;
    float draw_distance{};
    NativeWater native_water;
    std::shared_ptr<FlowingWater> flow;
    NativeOceanHaze ocean_haze;
    WaterState water_state;
    std::map<TerrainPreset,BuildingTerrainEdits> terrain_edits;
    TerrainPreset preset{TerrainPreset::Flat};
    float scene_size{1000.f};
    std::shared_ptr<const SceneHeightmap> heightmap;
    using GroundQuery=float(*)(void*,const Vec3*);
    GroundQuery ground_query{};
    float scene_ground(float x,float z) {
        if((!heightmap&&!edits_for(TerrainPreset::Scene)) || !terrain_initialized || !ground_query)return preview_ground_elevation;
        // Keep the collision query inside the native map even for the outer
        // edge of a road whose centreline reaches the scene boundary.
        const float edge=scene_size*.5f-.001f;
        const Vec3 point{std::clamp(x,-edge,edge),0,std::clamp(z,-edge,edge)};
        return ground_query(terrain,&point);
    }
    std::vector<float> water_ground(){
        std::vector<float> ground(flow_cells*flow_cells);
        const float spacing=scene_size/flow_cells;
        for(int z=0;z<flow_cells;++z)for(int x=0;x<flow_cells;++x)
            ground[z*flow_cells+x]=scene_ground((x-flow_cells/2)*spacing,(z-flow_cells/2)*spacing);
        return ground;
    }
    void attach_flow(FlowingWater& water){
        water.attach(*host,terrain,{texture("waterriver/normalmap.dds"),texture("waterriver/detailbump.dds"),
            texture("waterriver/foamtile.dds")});
    }
    BridgeAssetTerrain bridge_asset_site;
    std::optional<RailBridgeTerrain> rail_bridge_site;
    // C3D_TERRAIN grew from 0x908 to 0x918 bytes in 1.2.0.9 (GPS).
    // Each supported constructor initializes its own fields in this buffer.
    Storage<0x918> terrain;
    Storage<0x28> sky, underground_sky;
    Storage<0x270> lighting, day_lighting, sunset_lighting, night_lighting, underground_lighting;
    Storage<0x268> post;
    Storage<0x3c8> camera;
    Storage<0x30> timer;
    PreviewClock playback;
    PreviewEffects effects;
    struct Gear {
        std::vector<std::string> names;
        std::vector<PreviewRunningGearPart> parts;
        std::vector<PreviewBogieYaw> yaws;
        std::vector<PreviewRunningGearPose> poses;
        float speed{};
        double last_seconds{-1};
        void sample(double seconds) {
            if(parts.empty() || seconds==last_seconds)return;
            poses=preview_running_gear_pose(parts,{true,speed,seconds,yaws});
            last_seconds=seconds;
        }
    } gear;
    PreviewTime preview_time;
    double water_seconds{};
    bool frame_timer_started{};
    Storage<0xc0> node;
    void* terrain_shader{};
    void* grass_shader{};
    void* grass_diffuse{};
    void* grass_fall{};
    void* grass_alpha{};
    const char* terrain_effect_name{};
    bool low_terrain_detail{};
    void* sky_shader{};
    void* underground_shader{};
    bool underground_enabled{}, underground_sky_created{}, underground_lighting_created{}, underground_ready{};
    void* farmap{};
    void* terrain_emission{};
    void* terrain_noise{};
    void* terrain_winter_transition{};
    void* original_terrain_mask{};
    std::map<TerrainPreset,void*> terrain_masks;
    // Managed C3D textures follow the device lifetime. Keep their pixels with
    // the session's authored heights so resizing does not resample the island.
    std::map<TerrainPreset,std::vector<std::uint32_t>> building_mask_pixels;
    void* unshadowed{};
    void* quadtree{};
    std::string terrain_path;
    std::uint32_t width{1280}, height{800};
    bool clouds_enabled{};
    Vec3 position{-15,10,15};
    float yaw{2.35619449f}, pitch{-0.12f}, fov{45.f};
    EnvironmentState environment;
    PreviewFogState preview_fog;
    std::optional<PreviewFogParameters> rendered_preview_fog;
    float capture_adapted_multiplier{1.f};
    CaptureBloom rendered_capture_bloom;
    float time_hour{12};
    NativeClockLighting clock = native_clock_lighting(time_hour);
    std::optional<GamePhase> selected_phase;
    std::array<std::string,3> endpoint_files;
    std::string loaded_weather;
    std::string underground_weather;
    size_t endpoint_count{};
    void* model{};void* model_shader{};void* infrastructure_shader{};void* debug_shader{};
    void* model_noise{};void* winter_snow{};void* vehicle_glass{};
    ModelShaderProfile model_profile{ModelShaderProfile::Generic};
    bool roadside_cascades{};
    std::string model_file, material_file;
    std::optional<ModelBounds> bounds;
    struct ModelResource { void* mesh{}; ModelBounds bounds{}; std::string model, material; void* base_material{}; bool mirror_baked{}; };
    struct ModelInstance {
        ModelInstanceState state;
        ModelResource resource;
        std::array<void*,3> seasonal_materials{};
        ModelBounds bounds{};
        void* night_material{};
        void* night_mesh{};
        Storage<0xc0> node;
        ModelBounds world{};
        void* format{};
        bool mirrored() const { return state.mirror_x&&!resource.mirror_baked; }
        void* material(SceneSeason season) const {
            const auto seasonal=seasonal_materials[static_cast<std::size_t>(season)];
            return seasonal?seasonal:resource.base_material;
        }
    };
    std::vector<ModelInstance> instances;
    std::vector<ModelInstance*> visible_models;
    struct MeshApi {
        Ctor construct{};
        void (*transform)(void*,const float*,bool,bool,bool,const Vec3*){};
        void* (*format)(void*){};
        int (*test_box)(void*,const ModelBounds*){};
        float (*depth)(void*,const Vec3*){};
        Pair bind{}, begin{};
        Void end{};
        bool (*batch_enabled)(void*){};
        void (*node)(void*,void*,bool,bool,bool,float){};
        void (*reflection_node)(void*,void*,bool,bool){};
        void (*render)(void*,int,bool,bool,int,int,void*,bool,void*,unsigned,unsigned,void*,unsigned,unsigned,float){};
        void initialize(EngineHost& host) {
            construct=host.resolve<Ctor>("??0C3D_NODE@@QEAA@XZ");
            transform=host.resolve<decltype(transform)>("?CreateFromMatrix@C3D_NODE@@QEAAXVC3DMATRIX@@_N11VC3DVECTOR3@@@Z");
            format=host.resolve<decltype(format)>("?GetVertFormat@C3D_MESH@@QEAAPEAVC3DAPI_VERTFORMAT@@XZ");
            test_box=host.resolve<decltype(test_box)>("?FrustumBox@C3D_CAMERA@@QEAAHPEBVC3DBBOX@@@Z");
            depth=host.resolve<decltype(depth)>("?GetZDistance@C3D_CAMERA@@QEAAMPEAVC3DVECTOR3@@@Z");
            bind=host.resolve<Pair>("?SetMaterial@C3D_MESH@@QEAAXPEAVC3D_MATERIAL@@@Z");
            begin=host.resolve<Pair>("?BeginMeshBatchRender@C3D_MIDDLEPOINT@@QEAAXPEAVC3DAPI_VERTFORMAT@@@Z");
            end=host.resolve<Void>("?EndMeshBatchRender@C3D_MIDDLEPOINT@@QEAAXXZ");
            batch_enabled=host.resolve<decltype(batch_enabled)>("?IsMeshBatchEnabled@C3D_MIDDLEPOINT@@QEAA_NXZ");
            node=host.resolve<decltype(node)>("?RenderingSetNode@C3D_MIDDLEPOINT@@QEAAXPEAVC3D_NODE@@_N11M@Z");
            reflection_node=host.resolve<decltype(reflection_node)>("?RenderingSetNodeReflection@C3D_MIDDLEPOINT@@QEAAXPEAVC3D_NODE@@_N1@Z");
            render=host.resolve<decltype(render)>("?Render@C3D_MESH@@QEAAXH_N0HHPEAVC3DAPI_SHADERS@@0PEAVC3DAPI_BUFFER@@II2IIM@Z");
        }
    } mesh_api;
    void* model_material{};
    struct FixtureMesh {
        ModelResource resource;
        ModelBounds bounds{};
        int node{-1};
    };
    using FixtureMeshes = std::vector<std::array<FixtureMesh,2>>;
    FixtureMeshes fixture_meshes;
    FixtureScene fixtures;
    FixtureFrame fixture_frame;
    LampWires lamp_wires;
    FixtureHostResolver resolve_host;
    std::filesystem::path fixture_mod;
    std::size_t supplied_fixtures{}, supplied_parts{}, skipped_fixtures{};
    bool definitions_dirty{true};
    std::map<std::string,FixtureAnchor> fixed_anchors;
    std::vector<WorldLight> authored_lamps;
    std::vector<WorldLightCaster> building_casters;
    double last_pose_time{-1};
    bool lamps_dark{};
    FixtureMeshes prepare_fixtures(const FixtureScene& scene);
    bool lamps_dirty{true};
    std::string lit_prefix;

    static std::array<float,16> instance_matrix(const ModelInstance& instance) {
        const auto& p=instance.state;
        const bool mirrored=p.mirror_x&&!instance.resource.mirror_baked;
        const auto scale=mul(p.axis_scale,p.scale);
        const auto x=rotate({mirrored?-scale.x:scale.x,0,0},p.rotation),y=rotate({0,scale.y,0},p.rotation),z=rotate({0,0,scale.z},p.rotation);
        return {x.x,x.y,x.z,0,y.x,y.y,y.z,0,z.x,z.y,z.z,0,p.position.x,p.position.y,p.position.z,1};
    }
    void prepare_instance(ModelInstance& instance) {
        alignas(16) const auto matrix=instance_matrix(instance);
        const Vec3 zero{};
        mesh_api.construct(instance.node);
        mesh_api.transform(instance.node,matrix.data(),true,true,true,&zero);
        instance.world=placed_bounds(instance.bounds,matrix);
        instance.format=mesh_api.format(instance.resource.mesh);
    }
    std::map<std::string,FixtureAnchor> fixture_anchors(std::string_view prefix,const FixtureScene& source) const {
        std::map<std::string,FixtureAnchor> anchors;
        if(source.fixtures.empty())return anchors;
        std::set<std::string> requested;
        for(const auto& f:source.fixtures){
            if(f.parent_fixture||f.building.empty())continue;
            if(f.external_host&&resolve_host&&prefix.empty()){
                FixtureAnchor anchor;
                if(resolve_host(f,anchor)){
                    anchors.emplace(f.anchor_key(),anchor);
                    continue;
                }
            }
            if(!f.host_station)requested.insert(f.building);
        }
        if(model && prefix.empty()){
            FixtureAnchor main;
            main.building[13]=preview_ground_elevation;
            anchors.emplace("@model",main);
        }
        for(const auto& instance:instances){
            const auto& p=instance.state;
            if((!requested.contains(p.id)&&!requested.contains(p.building_id))||!p.id.starts_with(prefix))continue;
            FixtureAnchor anchor{instance_matrix(instance),p.mirror_x};
            // The existing viewer instance matrix already contains its reflection.
            // Factor it as M * B so Core's part and lamp rules reproduce that same transform.
            if(anchor.mirrored)for(int col=0;col<4;++col)anchor.building[8+col]*=-1;
            anchors.emplace(p.id,anchor);
            if(!p.building_id.empty())anchors.emplace(p.building_id,anchor);
        }
        return anchors;
    }
    static void add_caster(std::vector<WorldLightCaster>& casters,const ModelBounds& local, WorldLightCaster caster){
            // Transform the NMF bounds with the same basis as the visible node.
            const auto& a=local.minimum;
            const auto& b=local.maximum;
            const auto& m=caster.matrix;
            for(unsigned i=0;i<3;++i){
                caster.center[i]=m[12+i]+.5f*((a.x+b.x)*m[i]+(a.y+b.y)*m[4+i]+(a.z+b.z)*m[8+i]);
                caster.extent[i]=.5f*((b.x-a.x)*std::abs(m[i])+(b.y-a.y)*std::abs(m[4+i])+(b.z-a.z)*std::abs(m[8+i]));
            }
            casters.push_back(caster);
    }
    void collect_building_lights(std::string_view prefix,bool dark) {
        // Model replacements invalidate saved fixtures. A live group change,
        // blink, turn or time-of-day change keeps the current lamp settings.
        const bool reload=definitions_dirty||prefix!=lit_prefix;
        if(reload){
            fixtures.fixtures.resize(supplied_fixtures);
            fixtures.part_count=supplied_parts;
            fixture_meshes.resize(supplied_parts);
            skipped_fixtures=0;
        }
        struct Definition {
            std::vector<WorldLight> legacy;
            std::vector<BuildingLamp> lamps;
        };
        std::map<std::filesystem::path,Definition> definitions;
        std::optional<FixtureCatalogue> catalogue;
        std::map<std::pair<std::string,std::string>,FixtureMeshes> prepared;
        std::set<std::string> loaded;
        struct Usage {std::size_t lamps{},models{};};
        std::map<std::string,Usage> usage;
        auto total=fixtures.free_lights.size();
        for(const auto& f:fixtures.fixtures){
            total+=f.lamps.size();
            if(f.building.empty()||f.external_host)continue;
            auto& used=usage[f.building];
            used.lamps+=f.lamps.size();
            used.models+=!f.parts.empty();
        }
        const auto mount=[&](const std::string& id,const Definition& def,std::string_view era){
            if(def.lamps.empty())return;
            if(!catalogue)catalogue.emplace(fixture_mod);
            auto& used=usage[id];
            unsigned accepted=0;
            for(const auto& lamp:def.lamps){
                auto f=catalogue->build(lamp,era);
                if(!f || total>=4096 || used.lamps>=256 || (!f->parts.empty()&&used.models>=64) ||
                   fixtures.part_count+f->parts.size()>4096){
                    ++skipped_fixtures;
                    continue;
                }
                f->id=id+"/lamp_"+std::to_string(accepted+1);
                f->building=id;
                if(!f->parts.empty()){
                    // Resolve the named nodes of a variant once, then reuse the
                    // engine resources across all placements of that variant.
                    auto [it,inserted]=prepared.try_emplace(std::pair{lamp.fixture,f->parts.front().model});
                    if(inserted){
                        FixtureScene one;
                        one.fixtures.push_back(*f);
                        for(auto& part:one.fixtures.front().parts)part.resource=one.part_count++;
                        try{it->second=prepare_fixtures(one);}
                        catch(const std::exception& e){std::clog<<"WorldLight fixture "<<lamp.fixture<<" skipped. "<<e.what()<<'\n';}
                    }
                    if(it->second.size()!=f->parts.size()){++skipped_fixtures;continue;}
                    for(auto& part:f->parts)part.resource=fixtures.part_count++;
                    fixture_meshes.insert(fixture_meshes.end(),it->second.begin(),it->second.end());
                    ++used.models;
                }
                ++total;
                ++used.lamps;
                ++accepted;
                fixtures.fixtures.push_back(std::move(*f));
            }
        };
        authored_lamps.clear();
        building_casters.clear();
        std::set<std::string> mounted;
        for(const auto& fixture:fixtures.fixtures)if(!fixture.building.empty())mounted.insert(fixture.building);
        const auto place=[&](const std::string& id,const std::string& path,const ModelBounds& local,
                             WorldLightCaster caster,const std::string& definition={},std::string_view era="default"){
            const auto ini=definition.empty()?std::filesystem::u8path(path).parent_path()/"building.ini":std::filesystem::u8path(definition);
            std::error_code ec;
            const bool saved=std::filesystem::is_regular_file(ini,ec);
            if(!saved && !mounted.contains(id))return; // A generic prop isn't a building.
            if(saved && !fixtures.replace_authored && loaded.insert(id).second){
                auto [it,inserted]=definitions.try_emplace(ini);
                if(inserted){
                    bool has_fixtures=false;
                    it->second.legacy=read_building_lights(ini,&has_fixtures);
                    if(reload&&has_fixtures)it->second.lamps=read_fixture_definitions(ini);
                }
                if(reload)mount(id,it->second,era);
                if(fixtures.has_power(id,dark)&&!it->second.legacy.empty()){
                    auto& used=usage[id];
                    const auto count=std::min({it->second.legacy.size(),4096-std::min<std::size_t>(total,4096),
                                               256-std::min<std::size_t>(used.lamps,256)});
                    append_placed_lights(authored_lamps,std::span(it->second.legacy).first(count),caster.matrix);
                    total+=count;
                    used.lamps+=count;
                }
            }
            add_caster(building_casters,local,caster);
        };
        if(model && model_profile==ModelShaderProfile::Generic && prefix.empty())
            place("@model",model_file,*bounds,{model,model_material,{1,0,0,0,0,1,0,0,0,0,1,0,0,preview_ground_elevation,0,1}});
        for(const auto& instance:instances){
            const auto& p=instance.state;
            if(p.shader_profile!=ModelShaderProfile::Generic || !p.id.starts_with(prefix))continue;
            const auto material=instance.seasonal_materials[static_cast<std::size_t>(season)];
            place(p.building_id.empty()?p.id:p.building_id,instance.resource.model,instance.bounds,
                {instance.resource.mesh,material?material:instance.resource.base_material,
                instance_matrix(instance),p.mirror_x&&!instance.resource.mirror_baked,p.mesh_part},p.building_definition,p.fixture_era);
        }
        definitions_dirty=false;
    }
    void update_lamps(std::string_view prefix) {
        const bool dark=clock.darkness>0;
        const bool refresh=lamps_dirty||prefix!=lit_prefix||lamps_dark!=dark;
        const double seconds=host->world_lights().sample_seconds(preview_time);
        if(!refresh&&!fixtures.has_spin())return;
        if(!refresh&&seconds==last_pose_time)return;
        if(refresh){
            collect_building_lights(prefix,dark);
            fixed_anchors=fixture_anchors(prefix,fixtures);
        }
        auto frame=fixtures.place(fixed_anchors,dark,seconds);
        if(!frame.wire_lamps.empty())prepare_profile(ModelShaderProfile::Vehicle);
        frame.lights.insert(frame.lights.end(),authored_lamps.begin(),authored_lamps.end());
        auto casters=building_casters;
        for(const auto& draw:frame.draws){
            const auto& part=fixture_meshes.at(draw.resource)[draw.mirrored];
            WorldLightCaster caster{part.resource.mesh,part.resource.base_material,draw.matrix,false,part.node};
            caster.fixture_part=draw.resource+1;
            add_caster(casters,part.bounds,caster);
        }
        host->world_lights().replace(std::move(frame.lights),std::move(casters));
        fixture_frame=std::move(frame);
        last_pose_time=seconds;
        lamps_dark=dark;
        lit_prefix=prefix;
        lamps_dirty=false;
    }
    TerrainBorder border;
    ModelResource border_stripe, border_emblem;
    // C3D owns managed meshes until EngineHost shutdown; reuse them across preview replacements.
    std::map<std::tuple<std::string,std::string,bool>,ModelResource> instance_resources;
    std::vector<ModelResource> transient_resources;
    std::unique_ptr<VehicleMotion> motion;
    std::optional<SceneCamera> shot;
    std::vector<ModelResource> motion_models;
    struct Citizen {
        SceneCitizen person;
        SceneCitizenAsset asset;
        std::vector<std::shared_ptr<NativePreviewAnimation>> clips;
    };
    std::vector<Citizen> citizens;
    std::vector<NativePreviewAnimation::WorkerDraw> citizen_draws;
    SceneCitizenPose citizen_pose(const Citizen& actor,double seconds) {
        auto pose=sample_scene_citizen(actor.asset,actor.person,seconds);
        pose.position.y=scene_ground(pose.position.x,pose.position.z);
        return pose;
    }
    void bind_citizens(std::vector<Citizen>& actors) {
        // Each private C3D mesh owns exactly one animation slot. Share its owner, never
        // borrow the raw mesh for a second clip. The render thread sets pose per draw.
        using Path=std::filesystem::path;
        using Key=std::tuple<Path,Path,Path,float>;
        std::map<Key,std::shared_ptr<NativePreviewAnimation>> bound;
        for(auto& actor:actors)try {
            const auto& asset=actor.asset;
            const auto& look=asset.look;
            const auto bind=[&](const Path& path) {
                auto& clip=bound[{look.mesh_path,look.material_path,path,look.scale}];
                if(!clip) {
                    const auto mtl=look.material_path.u8string();
                    auto* material=load_material({mtl.begin(),mtl.end()},look.material_is_texture?look.mesh_path:Path{});
                    auto resource=load_bound_mesh(look.mesh_path,material,false);
                    clip=std::make_shared<NativePreviewAnimation>(*host,resource.mesh,path,
                        SceneVector{},SceneVector{},look.scale,true);
                }
                return clip;
            };
            actor.clips.clear();
            if(asset.sequence.empty()) {
                actor.clips.resize(2);
                if(asset.idle_frame_count)actor.clips[0]=bind(asset.idle_animation_path);
                if(asset.walk_frame_count)actor.clips[1]=bind(asset.walk_animation_path);
            }else for(const auto& step:asset.sequence)actor.clips.push_back(bind(step.path));
        }catch(const std::exception& e){throw std::runtime_error(actor.person.id+": "+e.what());}
    }
    ModelResource cached_resource(const std::string& model_path,const std::string& material_path,bool mirror);
    std::vector<ModelResource> prepare_motion(const VehicleMotion& movement);
    std::map<std::string,void*> materials;
    void* create_managed_mesh();
    ModelResource load_bound_mesh(const std::filesystem::path& mesh,void* material,bool bake_mirror=false,void* reuse=nullptr);
    ModelResource load_resource(const std::string& model_path,const std::string& material_path,bool bake_mirror=false,void* reuse=nullptr);
    ModelResource transient_resource(const ModelInstanceState&,bool bake_mirror,const std::set<void*>& reserved);
    ModelBounds selected_bounds(const ModelResource& resource,int part);
    void* load_material(const std::string& material_path,const std::filesystem::path& skin_mesh={});
    SceneSeason season{SceneSeason::Harvest};
    std::vector<PrimitiveState> primitives;
    Microsoft::WRL::ComPtr<ID3D11DeviceContext> guide_context;
    Microsoft::WRL::ComPtr<ID3D11DepthStencilState> guide_depth;
    unsigned model_serial{},material_serial{};
    std::filesystem::path staging_directory;
    std::vector<std::filesystem::path> material_copies;
    std::map<std::filesystem::path,std::filesystem::path> staged_textures;
    void* endpoint(ClockPreset preset) {
        switch (preset) {
            case ClockPreset::Day: return day_lighting;
            case ClockPreset::Sunset: return sunset_lighting;
            case ClockPreset::Night: return night_lighting;
        }
        throw std::logic_error("Unknown lighting endpoint");
    }
    bool transitioning() const { return clock.source != clock.destination; }
    void load_lighting(void* target, const std::string& file, bool world_textures, std::string& loaded) {
        if (loaded == file) return;
        // C3D updates part of the lighting object before opening its file.
        // A failed load must also re-read the previous file during recovery.
        loaded.clear();
        if (fn<int(*)(void*,const char*,bool)>("?Load@C3D_LIGHTING@@QEAAHPEAD_N@Z")(target,file.c_str(),world_textures) != 0)
            throw std::runtime_error("Could not load lighting preset: " + file);
        loaded=file;
    }
    void load_underground_weather(bool winter) {
        load_lighting(underground_lighting,visuals.weather("weathers/underground.ini",winter),false,underground_weather);
    }
    void apply_weather_season(bool winter) {
        for (auto preset : {ClockPreset::Day,ClockPreset::Sunset,ClockPreset::Night}) {
            const auto file=visuals.weather(weather_file(clock_preset_name(preset)),winter);
            auto& loaded=endpoint_files[static_cast<std::size_t>(preset)];
            load_lighting(endpoint(preset),file,true,loaded);
        }
        if (underground_ready) load_underground_weather(winter);
        apply_daylight(clock);
    }
    void apply_daylight(const NativeClockLighting& next) {
        // Native transitions retain the source's texture table and interpolate
        // its scalar/vector values. Reload the complete primary on a manual seek.
        const auto& file=endpoint_files[static_cast<std::size_t>(next.source)];
        load_lighting(lighting,file,true,loaded_weather);
        fn<void(*)(void*,void*,void*,float)>("?InterpolateValues@C3D_LIGHTING@@QEAAXPEAV1@0M@Z")(
            lighting,endpoint(next.source),endpoint(next.destination),next.factor);
        // World refresh scales the interpolated weather fog for shorter draw distances.
        if (draw_distance <= 6500.f) {
            const float density = fn<float(*)(void*)>("?GetFogDensity@C3D_LIGHTING@@QEAAMXZ")(lighting);
            fn<void(*)(void*,float)>("?SetFogDensity@C3D_LIGHTING@@QEAAXM@Z")(
                lighting, density * (draw_distance <= 4000.f ? 2.f : 1.5f));
        }
        fn<void(*)(void*,const Vec3*)>("?SetSunDirection@C3D_LIGHTING@@QEAAXVC3DVECTOR3@@@Z")(lighting,&next.direction);
    }
    void set_clock(const NativeClockLighting& next,float hour,std::optional<GamePhase> phase) {
        if(host)apply_daylight(next);
        time_hour=hour;
        clock=next;
        selected_phase=phase;
    }
    void release_underground() noexcept {
        try {
            if(underground_sky_created){fn<Void>("?Destroy@C3D_SKYBOX@@QEAAXXZ")(underground_sky);fn<Void>("??1C3D_SKYBOX@@QEAA@XZ")(underground_sky);}
            if(underground_lighting_created){fn<Void>("?Destroy@C3D_LIGHTING@@QEAAXXZ")(underground_lighting);fn<Void>("??1C3D_LIGHTING@@QEAA@XZ")(underground_lighting);}
        }catch(...){}
        underground_sky_created=underground_lighting_created=underground_ready=false;
        underground_weather.clear();
        underground_shader=nullptr;
    }
    void ensure_underground(){
        if(underground_ready)return;
        underground_sky={};underground_lighting={};
        try {
            fn<Ctor>("??0C3D_LIGHTING@@QEAA@XZ")(underground_lighting);underground_lighting_created=true;
            fn<Pair>("?Create@C3D_LIGHTING@@QEAAXPEAVC3D_MIDDLEPOINT@@@Z")(underground_lighting,host->middlepoint());
            load_underground_weather(season==SceneSeason::Winter);
            fn<Ctor>("??0C3D_SKYBOX@@QEAA@XZ")(underground_sky);underground_sky_created=true;
            fn<Pair>("?Create@C3D_SKYBOX@@QEAAXPEAVC3D_MIDDLEPOINT@@@Z")(underground_sky,host->middlepoint());
            const Vec3 dimensions{12000,12000,12000};
            fn<void(*)(void*,const Vec3*)>("?SetDimension@C3D_SKYBOX@@QEAAXVC3DVECTOR3@@@Z")(underground_sky,&dimensions);
            fn<void(*)(void*,const char*)>("?EnableSphereBox@C3D_SKYBOX@@QEAAXPEAD@Z")(underground_sky,"weathers/spherebox.nmf");
            underground_shader=host->create_shader("default_skybox.ini");
            if(!fn<void*(*)(void*,const char*)>("?TextureGet@C3D_LIGHTING@@QEAAPEAVC3DAPI_TEXTURE@@PEBD@Z")(underground_lighting,"SKY"))
                throw std::runtime_error("Underground lighting has no SKY texture");
            underground_ready=true;
        }catch(...){release_underground();throw;}
    }
    void bind_lighting(void* value){
        fn<Pair>("?RenderingSetLighting@C3D_MIDDLEPOINT@@QEAAXPEAVC3D_LIGHTING@@@Z")(host->middlepoint(),value);
        const bool blend = value == static_cast<void*>(lighting) && transitioning();
        fn<void(*)(void*,void*,float)>("?RenderingSetLighting2@C3D_MIDDLEPOINT@@QEAAXPEAVC3D_LIGHTING@@M@Z")(
            host->middlepoint(),blend ? endpoint(clock.destination) : nullptr,blend ? clock.factor : 0.f);
    }
    void draw_underground_background(){
        // SOVIET64 14065FF70: Render2 supplies the native layered ground backdrop.
        bind_lighting(underground_lighting);
        shader(underground_shader,"Single");
        fn<Pair>("?SetStaticConstantsAndTextures@C3D_LIGHTING@@QEAAXPEAVC3DAPI_SHADERS@@@Z")(underground_lighting,underground_shader);
        const Vec3 zero{};
        auto texture=fn<void*(*)(void*,const char*)>("?TextureGet@C3D_LIGHTING@@QEAAPEAVC3DAPI_TEXTURE@@PEBD@Z")(underground_lighting,"SKY");
        fn<void(*)(void*,const Vec3*,void*)>("?Render2@C3D_SKYBOX@@QEAAXVC3DVECTOR3@@PEAVC3DAPI_TEXTURE@@@Z")(underground_sky,&zero,texture);
    }
    void prepare_guide_depth() {
        if(guide_depth)return;
        auto* resource=fn<ID3D11Resource*(*)(void*)>(
            "?GetTextureResource@C3DAPI_D3D11_TEXTURE@@QEAAPEAUID3D11Resource@@XZ")(unshadowed);
        if(!resource)throw std::runtime_error("The viewer has no device for editor guides");
        Microsoft::WRL::ComPtr<ID3D11Device> device;
        resource->GetDevice(&device);
        CD3D11_DEPTH_STENCIL_DESC depth(D3D11_DEFAULT);
        depth.DepthEnable=FALSE;
        depth.DepthWriteMask=D3D11_DEPTH_WRITE_MASK_ZERO;
        depth.DepthFunc=D3D11_COMPARISON_ALWAYS;
        if(FAILED(device->CreateDepthStencilState(&depth,&guide_depth)))
            throw std::runtime_error("Could not create the guide depth state");
        device->GetImmediateContext(&guide_context);
    }
    void draw_primitives(bool depth_test){
        for(const auto& p:primitives){if(p.depth_test!=depth_test||!p.visible||p.color[3]==0)continue;
            if(!depth_test)prepare_guide_depth();
            auto vertices=primitive_vertices(p);
            const auto byte=[](float c){return static_cast<unsigned>(c*255+.5f);};
            const auto color=(byte(p.color[3])<<24)|(byte(p.color[0])<<16)|(byte(p.color[1])<<8)|byte(p.color[2]);
            fn<void(*)(void*,unsigned,void*)>("?DebugDrawSetStuff@C3D_MIDDLEPOINT@@AEAAXKPEAVC3DMATRIX@@@Z")(host->middlepoint(),color,nullptr);
            virtual_call<unsigned(*)(void*)>(debug_shader,0x30)(debug_shader);
            virtual_call<void(*)(void*,unsigned,int)>(debug_shader,0x40)(debug_shader,0,-1);
            auto device=*static_cast<void**>(host->middlepoint());
            const auto draw=[&]{
                virtual_call<void(*)(void*,int,unsigned,const void*,unsigned)>(device,0xa0)(device,1,static_cast<unsigned>(vertices.size()/3),vertices.data(),sizeof(Vec3));
            };
            if(depth_test)draw();
            else{
                // BeginPass binds the debug shader's ordinary depth state. Override it only
                // across this draw and restore the exact state and stencil reference afterward.
                struct RestoreDepth {
                    ID3D11DeviceContext* context;
                    Microsoft::WRL::ComPtr<ID3D11DepthStencilState> previous;
                    UINT reference{};
                    ~RestoreDepth(){context->OMSetDepthStencilState(previous.Get(),reference);}
                } restore{guide_context.Get()};
                guide_context->OMGetDepthStencilState(&restore.previous,&restore.reference);
                guide_context->OMSetDepthStencilState(guide_depth.Get(),0);
                draw();
            }
            virtual_call<Void>(debug_shader,0x48)(debug_shader);virtual_call<Void>(debug_shader,0x38)(debug_shader);
        }
    }
    void prepare_profile(ModelShaderProfile profile) {
        shader_profile_name(profile); // Validate before allocating native resources.
        if(profile==ModelShaderProfile::Generic)return;
        if(!host)throw std::runtime_error("Scene not initialized");
        if(!infrastructure_shader)infrastructure_shader=host->create_shader("default_perpixel2.ini");
        if(profile==ModelShaderProfile::Sleeper&&!model_noise)model_noise=texture("noise.dds");
        if(profile==ModelShaderProfile::Infrastructure&&!winter_snow)winter_snow=texture("tiles_normal/grass2_snow.dds");
        if(profile==ModelShaderProfile::Vehicle&&!vehicle_glass)vehicle_glass=texture("glass.dds");
    }
    void bind_winter_inputs(void* effect) {
        if(!host||!terrain_initialized||!effect)throw std::runtime_error("Winter shader requires an initialized terrain and effect");
        if(!winter_snow)winter_snow=texture("tiles_normal/grass2_snow.dds");
        auto mask=fn<void*(*)(void*)>("?GetMaskTexture@C3D_TERRAIN@@QEAAPEAVC3DAPI_TEXTURE@@XZ")(terrain);
        if(!mask||!terrain_winter_transition)throw std::runtime_error("Native terrain has no winter mask resources");
        for(const auto& binding:{std::pair<void*,unsigned>{mask,9},{terrain_winter_transition,10},{winter_snow,11}})
            virtual_call<void(*)(void*,unsigned,void*)>(binding.first,0x70)(binding.first,binding.second,effect);
        Vec3 center{};std::array<float,2> size{};
        // Native C++ value-return methods use the x64 caller-owned return buffer.
        fn<void(*)(void*,Vec3*)>("?GetPosition@C3D_TERRAIN@@QEAA?AVC3DVECTOR3@@XZ")(terrain,&center);
        fn<void(*)(void*,std::array<float,2>*)>("?GetTerrainSize@C3D_TERRAIN@@QEAA?AVC3DVECTOR2@@XZ")(terrain,&size);
        if(!finite(center)||!std::isfinite(size[0])||!std::isfinite(size[1])||size[0]<=0||size[1]<=0)
            throw std::runtime_error("Native terrain has invalid winter mask bounds");
        alignas(16) const std::array<float,4> box{center.x-size[0]*.5f,center.x+size[0]*.5f,center.z-size[1]*.5f,center.z+size[1]*.5f};
        const auto parameter=[&](const char* name){return virtual_call<const char*(*)(void*,const char*)>(effect,0x50)(effect,name);};
        fn<void(*)(void*,const char*,const float*)>("?ShaderSetVector@C3D_MIDDLEPOINT@@QEAAXPEBDPEBVC3DVECTOR4@@@Z")(host->middlepoint(),parameter("TerrainAABBBox"),box.data());
        fn<void(*)(void*,const char*,float)>("?ShaderSetFloat@C3D_MIDDLEPOINT@@QEAAXPEBDM@Z")(host->middlepoint(),parameter("g_fSnowAmount"),season==SceneSeason::Winter?1.f:0.f);
    }
    void draw_mesh(void* mesh,void* transform,ModelShaderProfile profile,bool caster=false,bool mirrored=false,bool reflection=false,int part=-1,
                   const float* windows=nullptr,std::span<ModelInstance*> batch={}){
        if(!mesh)return;
        const bool receives=environment.shadows&&!underground_enabled&&shadows.ready();
        auto effect=profile==ModelShaderProfile::Generic?model_shader:infrastructure_shader;
        const bool roadside=profile==ModelShaderProfile::Roadside;
        const bool winter=(profile==ModelShaderProfile::Infrastructure||roadside||windows)&&season==SceneSeason::Winter;
        const bool shadow_receiver=receives&&(!roadside||(roadside_cascades&&!winter));
        const bool vehicle=profile==ModelShaderProfile::Vehicle;
        const char* technique{};
        if(reflection) {
            // Vehicle diffuse alpha encodes windows, not holes. Keep Enviro's
            // glass contract when using the viewer's reflected node/camera.
            technique=vehicle?"BumpEnviro":mirrored?"BumpReflMirror":"BumpRefl";
        }else if(caster) {
            // Native infrastructure uses the solid DepthNoAlpha caster. It has
            // no mirrored variant: preserve correct winding with ShadowMirror
            // (which also honors material alpha) for mirrored infrastructure.
            technique=mirrored?"ShadowMirror":(profile==ModelShaderProfile::Infrastructure||roadside||vehicle)?"DepthNoAlpha":"Shadow";
        }else if(vehicle) {
            technique=receives?"BumpEnviroWithShadow":"BumpEnviro";
        }else if(profile==ModelShaderProfile::Sleeper) {
            technique=receives?"BumpDistanceClipWShadow":"BumpDistanceClip";
        }else if(roadside) {
            technique=winter?"BumpWinterBuilding":shadow_receiver?"BumpDecalCascadeShadow":"Bump";
        }else if(windows) {
            if(winter)technique=receives?(mirrored?"BumpWinterEmissiveWShadowMirror":"BumpWinterEmissiveWShadow"):
                                         (mirrored?"BumpWinterEmissiveMirror":"BumpWinterEmissive");
            else technique=receives?(mirrored?"BumpEmissiveWShadowMirror":"BumpEmissiveWShadow"):
                                    (mirrored?"BumpEmissiveMirror":"BumpEmissive");
        }else if(winter) {
            technique=receives?(mirrored?"BumpWinterBuildingWShadowMirror":"BumpWinterBuildingWShadow"):
                (mirrored?"BumpWinterBuildingMirror":"BumpWinterBuilding");
        }else {
            technique=receives?(mirrored?"BumpMirrorWShadow":"BumpWShadow"):(mirrored?"BumpMirror":"Bump");
        }
        const bool sleeper=profile==ModelShaderProfile::Sleeper;
        shader(effect,technique,(roadside||sleeper)&&!caster);
        auto* mp=host->middlepoint();
        const auto place=[&](void* node){
            if(reflection)mesh_api.reflection_node(mp,node,true,false);
            else if(caster){
                if(batch.empty())mesh_api.node(mp,node,false,!roadside||shadow_receiver||winter,false,0);
                shadows.set_caster_node(node);
            }
            else mesh_api.node(mp,node,true,!roadside||shadow_receiver||winter,false,0);
        };
        if(batch.empty())place(transform);
        if(reflection) {
            // Ordinary models use BumpRefl; vehicles retain opaque window
            // shading. Neither receives main-pass shadows or winter overlays.
        }else if(!caster){
            if(shadow_receiver)shadows.bind_receiver(effect,6,(profile==ModelShaderProfile::Sleeper||roadside||vehicle)?.45f:.15f);
            if(winter)bind_winter_inputs(effect);
            if(profile==ModelShaderProfile::Sleeper) {
                virtual_call<void(*)(void*,unsigned,void*)>(model_noise,0x70)(model_noise,5,effect);
                for(const auto& value:{std::pair<const char*,float>{"DistanceClipStart",100.f},{"DistanceClipEnd",110.f}}) {
                    auto parameter=virtual_call<const char*(*)(void*,const char*)>(effect,0x50)(effect,value.first);
                    fn<void(*)(void*,const char*,float)>("?ShaderSetFloat@C3D_MIDDLEPOINT@@QEAAXPEBDM@Z")(host->middlepoint(),parameter,value.second);
                }
            }
        }
        if(windows) {
            const auto parameter=virtual_call<const char*(*)(void*,const char*)>(effect,0x50)(effect,"EMISSIVE_Window");
            fn<void(*)(void*,const char*,const float*)>("?ShaderSetVector@C3D_MIDDLEPOINT@@QEAAXPEBDPEBVC3DVECTOR4@@@Z")(host->middlepoint(),parameter,windows);
        }
        void* vehicle_environment{};
        if(vehicle&&!caster) {
            // Native vehicle draw (SOVIET64 14047F380): diffuse alpha is glass
            // coverage, ENV is slot 7, glass is slot 8, and windows use the
            // current lighting's custom emissive RGB with the night factor.
            void* active_lighting=underground_enabled?static_cast<void*>(underground_lighting):static_cast<void*>(lighting);
            vehicle_environment=fn<void*(*)(void*,const char*)>("?TextureGet@C3D_LIGHTING@@QEAAPEAVC3DAPI_TEXTURE@@PEBD@Z")(active_lighting,"ENV");
            if(!vehicle_environment)throw std::runtime_error("Vehicle lighting has no ENV texture");
            alignas(16) std::array<float,4> emission{};
            fn<void*(*)(void*,void*,const char*)>("?CustomVectorGet@C3D_LIGHTING@@QEAA?AVC3DVECTOR4@@PEBD@Z")(active_lighting,&emission,"EMISSIVE_Window");
            emission[3]=(emission[0]>0||emission[1]>0||emission[2]>0)?clock.darkness:0.f;
            auto parameter=virtual_call<const char*(*)(void*,const char*)>(effect,0x50)(effect,"EMISSIVE_Window");
            fn<void(*)(void*,const char*,const float*)>("?ShaderSetVector@C3D_MIDDLEPOINT@@QEAAXPEBDPEBVC3DVECTOR4@@@Z")(host->middlepoint(),parameter,emission.data());
        }
        // Core shares default_perpixel2 across vehicles, bridges and poles.
        // Reflections and the shadow depth passes must leave it disarmed.
        struct SharedLightScope {
            WorldLightRenderer* lights;
            ~SharedLightScope(){if(lights)lights->vehicle(false);}
        } scope{effect==infrastructure_shader&&!caster&&!reflection?&host->world_lights():nullptr};
        if(scope.lights)scope.lights->vehicle(true);
        const auto passes=virtual_call<unsigned(*)(void*)>(effect,0x30)(effect);
        for(unsigned p=0;p<passes;p++){
            virtual_call<void(*)(void*,unsigned,int)>(effect,0x40)(effect,p,-1);
            // BeginPass applies effect bindings; native vehicle inputs follow
            // it on every pass, as they do in the game.
            if(vehicle_environment) {
                virtual_call<void(*)(void*,unsigned,void*)>(vehicle_environment,0x70)(vehicle_environment,7,effect);
                virtual_call<void(*)(void*,unsigned,void*)>(vehicle_glass,0x70)(vehicle_glass,8,effect);
            }
            if(batch.empty()){
                mesh_api.render(mesh,0,!(roadside&&caster),false,part,-1,nullptr,true,nullptr,0,0,nullptr,0,0,-1);
            }else{
                // Native 1405AE140. One vertex format and technique per batch.
                // C3D flushes its own 64-entry buffer and retains submission order.
                mesh_api.begin(mp,batch.front()->format);
                const bool textures_only=sleeper&&!mesh_api.batch_enabled(mp);
                const bool use_material=!caster||mirrored;
                for(auto* item:batch){
                    const auto model=item->resource.mesh;
                    if(use_material)mesh_api.bind(model,item->material(season));
                    place(item->node);
                    mesh_api.render(model,0,use_material,textures_only,item->state.mesh_part,-1,nullptr,true,nullptr,0,0,nullptr,0,0,-1);
                }
                mesh_api.end(mp);
            }
            virtual_call<Void>(effect,0x48)(effect);
        }virtual_call<Void>(effect,0x38)(effect);
    }
    void draw_model(bool caster=false,bool structures=false,bool reflection=false,bool footpath_icon=false,std::string_view instance_prefix={},int cascade=-1,void* reflected_camera=nullptr){
        const auto selected=[&](ModelShaderProfile profile){
            if(!model_pass_enabled(profile,reflection,cascade))return false;
            if(reflection)return true;
            return caster||(profile==ModelShaderProfile::Infrastructure||profile==ModelShaderProfile::Roadside||profile==ModelShaderProfile::Vehicle)==structures;
        };
        if(instance_prefix.empty()&&model&&selected(model_profile)){
            Storage<0xc0> placed;
            fn<Ctor>("??0C3D_NODE@@QEAA@XZ")(placed);
            const Vec3 model_position{0,preview_ground_elevation,0},zero{},one{1,1,1};
            fn<void(*)(void*,const Vec3*,const Vec3*,const Vec3*)>("?CreateFromPositionRotationScale@C3D_NODE@@QEAAXVC3DVECTOR3@@00@Z")(placed,&model_position,&zero,&one);
            if(gear.poses.empty())draw_mesh(model,placed,model_profile,caster,false,reflection);
            else for(const auto& part:gear.poses){
                alignas(16) auto matrix=part.local_matrix;
                matrix[13]+=preview_ground_elevation;
                fn<void(*)(void*,const float*,bool,bool,bool,const Vec3*)>("?CreateFromMatrix@C3D_NODE@@QEAAXVC3DMATRIX@@_N11VC3DVECTOR3@@@Z")(placed,matrix.data(),true,true,true,&zero);
                draw_mesh(model,placed,model_profile,caster,false,reflection,part.index);
            }
        }
        // Fixtures belong to buildings, including in the fourth cascade.
        if((cascade==3||selected(ModelShaderProfile::Vehicle)) && !fixture_frame.draws.empty()){
            Storage<0xc0> placed;
            fn<Ctor>("??0C3D_NODE@@QEAA@XZ")(placed);
            const Vec3 zero{};
            for(const auto& draw:fixture_frame.draws){
                if(caster&&!draw.shadow)continue;
                const auto& part=fixture_meshes.at(draw.resource)[draw.mirrored];
                alignas(16) const auto matrix=draw.matrix;
                fn<void(*)(void*,const float*,bool,bool,bool,const Vec3*)>("?CreateFromMatrix@C3D_NODE@@QEAAXVC3DMATRIX@@_N11VC3DVECTOR3@@@Z")(placed,matrix.data(),true,true,true,&zero);
                fn<Pair>("?SetMaterial@C3D_MESH@@QEAAXPEAVC3D_MATERIAL@@@Z")(part.resource.mesh,part.resource.base_material);
                draw_mesh(part.resource.mesh,placed,ModelShaderProfile::Vehicle,caster,false,reflection,part.node);
            }
        }
        if(!caster&&selected(ModelShaderProfile::Vehicle)&&!fixture_frame.wire_lamps.empty())
            lamp_wires.draw(*host,fixture_frame.wire_lamps,position,
                reflection?reflected_camera:static_cast<void*>(camera),
                [&](void* mesh,void* placed){draw_mesh(mesh,placed,ModelShaderProfile::Vehicle,false,false,reflection);});
        if(motion&&selected(ModelShaderProfile::Vehicle)&&instance_prefix.empty()&&!footpath_icon){
            Storage<0xc0> placed;
            fn<Ctor>("??0C3D_NODE@@QEAA@XZ")(placed);
            const Vec3 zero{};
            motion->each_body([&](std::size_t i,const MotionBody& body){
                const auto& resource=motion_models[i];
                fn<Pair>("?SetMaterial@C3D_MESH@@QEAAXPEAVC3D_MATERIAL@@@Z")(resource.mesh,resource.base_material);
                for(const auto& part:body.transforms){
                    alignas(16) auto matrix=part.local_matrix;
                    fn<void(*)(void*,const float*,bool,bool,bool,const Vec3*)>("?CreateFromMatrix@C3D_NODE@@QEAAXVC3DMATRIX@@_N11VC3DVECTOR3@@@Z")(placed,matrix.data(),true,true,true,&zero);
                    draw_mesh(resource.mesh,placed,ModelShaderProfile::Vehicle,caster,false,reflection,part.index);
                }
            });
        }
        // The current C3D weather interpolates the window colour through
        // dusk and dawn. No night material participates in the shadow pass.
        alignas(16) std::array<float,4> windows{};
        if(!caster&&!reflection&&!structures&&!underground_enabled)
            fn<void*(*)(void*,void*,const char*)>("?CustomVectorGet@C3D_LIGHTING@@QEAA?AVC3DVECTOR4@@PEBD@Z")(lighting,&windows,"EMISSIVE_Window");
        const bool illuminated=windows[0]>0||windows[1]>0||windows[2]>0;
        const auto light=caster?shadows.cascade_matrix(cascade):nullptr;
        auto* eye=reflection?reflected_camera:static_cast<void*>(camera);
        visible_models.clear();
        for(auto& instance:instances){
            const auto& p=instance.state;
            if(!selected(p.shader_profile)||(motion&&p.static_vehicle))continue;
            if(p.shader_profile==ModelShaderProfile::Sleeper &&
               mesh_api.depth(camera,&p.position)>sleeper_queue_depth)continue;
            if(!p.id.starts_with(instance_prefix)||(footpath_icon&&p.id.starts_with("road_traffic_")))continue;
            if(light){
                if(!shadow_intersects(instance.world,light))continue;
            }else if(!instance.night_mesh&&!mesh_api.test_box(eye,&instance.world))continue;
            visible_models.push_back(&instance);
        }
        // The native batch writes default_perpixel2's 256-byte constant layout.
        // Keep building, emissive and vehicle shaders on their own bindings.
        // Split on changes of vertex format or winding without reordering draws.
        const auto eligible=[](const ModelInstance& item){
            const auto profile=item.state.shader_profile;
            return item.format && (profile==ModelShaderProfile::Sleeper ||
                   profile==ModelShaderProfile::Infrastructure || profile==ModelShaderProfile::Roadside);
        };
        for(std::size_t i=0;i<visible_models.size();){
            auto& instance=*visible_models[i];
            const auto& p=instance.state;
            const bool node_mirrored=instance.mirrored();
            if(eligible(instance)){
                std::size_t end=i+1;
                while(end<visible_models.size()){
                    const auto& next=*visible_models[end];
                    if(next.format!=instance.format||next.state.shader_profile!=p.shader_profile||
                       next.mirrored()!=node_mirrored||!eligible(next))break;
                    ++end;
                }
                draw_mesh(instance.resource.mesh,instance.node,p.shader_profile,caster,node_mirrored,reflection,
                          p.mesh_part,nullptr,{visible_models.data()+i,end-i});
                i=end;
                continue;
            }
            ++i;
            const auto bind=mesh_api.bind;
            const auto base=instance.material(season);
            const bool lit=illuminated&&instance.night_material;
            if(!lit||instance.night_mesh) {
                bind(instance.resource.mesh,base);
                draw_mesh(instance.resource.mesh,instance.node,p.shader_profile,caster,node_mirrored,reflection,p.mesh_part);
            }
            if(lit) {
                // A separate window mesh overlays the building. A same-mesh
                // skin replaces the daytime draw and must restore its material.
                const auto mesh=instance.night_mesh?instance.night_mesh:instance.resource.mesh;
                bind(mesh,instance.night_material);
                draw_mesh(mesh,instance.node,p.shader_profile,false,node_mirrored,false,p.mesh_part,windows.data());
                if(!instance.night_mesh)bind(mesh,base);
            }
        }
    }
    bool terrain_created{}, terrain_initialized{}, sky_created{}, lighting_created{}, post_created{};
    template<class Fn> Fn fn(const char* name) { return host->resolve<Fn>(name); }
    void shader(void* shader, const char* technique, bool reset_material=false) {
        fn<void(*)(void*,void*,const char*)>("?RenderingSetShaderPair@C3D_MIDDLEPOINT@@QEAAXPEAVC3DAPI_SHADERS@@PEBD@Z")
            (host->middlepoint(),shader,technique);
        if(reset_material)fn<Void>("?RenderingSetDefaultMaterial@C3D_MIDDLEPOINT@@QEAAXXZ")(host->middlepoint());
        fn<Void>("?RenderingSetLightingConstants@C3D_MIDDLEPOINT@@QEAAXXZ")(host->middlepoint());
    }
    void* texture(const std::string& logical_path) {
        const auto path=visuals.texture(logical_path);
        auto* result=fn<void*(*)(void*,const char*)>("?CreateManagedTexture@C3D_MIDDLEPOINT@@QEAAPEAVC3DAPI_TEXTURE@@PEBD@Z")(host->middlepoint(),path.c_str());
        if(!result)throw std::runtime_error("C3D could not create texture: "+path);
        const int status=virtual_call<int(*)(void*,const char*,int,int,unsigned,unsigned)>(result,0x10)(result,path.c_str(),0,0,1,0);
        if(status!=0&&status!=3)throw std::runtime_error("C3D could not load texture: "+path);
        return result;
    }
    void no_caster_shadows(void* receiver) {
        // Neutral inputs for disabled shadows and the unused player projector.
        virtual_call<void(*)(void*,unsigned,void*)>(unshadowed,0x70)(unshadowed,3,receiver);
        virtual_call<void(*)(void*,unsigned,void*)>(unshadowed,0x70)(unshadowed,4,receiver);
        alignas(16) float matrices[4][16]{};
        for(auto& m:matrices)m[15]=1.0f;
        const float distances[4]{1000,2000,3000,4000};
        // Despite its historical char* signature, C3D's ShaderSet* receives
        // the opaque parameter handle returned by shader vslot 0x50.
        const auto parameter=[receiver](const char* name){return virtual_call<const char*(*)(void*,const char*)>(receiver,0x50)(receiver,name);};
        fn<void(*)(void*,const char*,const float*,unsigned)>("?ShaderSetMatrixArray@C3D_MIDDLEPOINT@@QEAAXPEBDPEBVC3DMATRIX@@I@Z")(host->middlepoint(),parameter("ShadowProjMatrixCascades"),matrices[0],4);
        fn<void(*)(void*,const char*,const float*)>("?ShaderSetMatrix@C3D_MIDDLEPOINT@@QEAAXPEBDPEBVC3DMATRIX@@@Z")(host->middlepoint(),parameter("PlayerShadowProjMatrix"),matrices[0]);
        fn<void(*)(void*,const char*,const float*,unsigned)>("?ShaderSetFloatArray@C3D_MIDDLEPOINT@@QEAAXPEBDPEBMI@Z")(host->middlepoint(),parameter("ShadowCascadesDistances"),distances,4);
        fn<void(*)(void*,const char*,float)>("?ShaderSetFloat@C3D_MIDDLEPOINT@@QEAAXPEBDM@Z")(host->middlepoint(),parameter("ShadowMapSize"),1);
        fn<void(*)(void*,const char*,float)>("?ShaderSetFloat@C3D_MIDDLEPOINT@@QEAAXPEBDM@Z")(host->middlepoint(),parameter("ShadowZBias"),0);
    }
    const BuildingTerrainEdits* edits_for(TerrainPreset site) const {
        auto it=terrain_edits.find(site);
        return it==terrain_edits.end()||it->second.empty()?nullptr:&it->second;
    }
    std::optional<Vec3> terrain_hit(Vec3 start,Vec3 end,bool nearest=false) {
        if(!host||!terrain_initialized||!environment.terrain||underground_enabled)return std::nullopt;
        Vec3 hit{};
        const auto cast=fn<bool(*)(void*,const Vec3*,const Vec3*,Vec3*,bool,bool,float)>(
            "?CollisionRay@C3D_TERRAIN@@QEAA_NVC3DVECTOR3@@0PEAV2@_N2M@Z");
        if(cast(terrain,&start,&end,&hit,nearest,false,0)&&finite(hit))return hit;
        return std::nullopt;
    }
    // 2 km at just under 2 metres per mask texel. Derive all material weights
    // from a single height sample per texel, including a one-cell slope halo.
    static constexpr int mask_side=1024;
    std::vector<std::uint32_t> mask_pixels(TerrainPreset site,int left,int top,int right,int bottom) const {
        const float step=terrain_preset_extent(site)/mask_side, half=terrain_preset_extent(site)*.5f;
        const auto edits=edits_for(site);
        const auto world=[&](int index){return std::clamp((index+.5f)*step-half,-half,half);};
        const int stride=right-left+2;
        std::vector<float> heights(static_cast<size_t>(stride)*(bottom-top+2));
        for(int z=top-1;z<=bottom;++z)for(int x=left-1;x<=right;++x) {
            const float wx=world(x),wz=world(z);
            heights[static_cast<size_t>(z-top+1)*stride+x-left+1]=
                edits?edits->sample_height(site,wx,wz):terrain_preset_height(site,wx,wz);
        }
        std::vector<std::uint32_t> rgba;rgba.reserve(static_cast<size_t>(right-left)*(bottom-top));
        for(int z=top;z<bottom;++z)for(int x=left;x<right;++x) {
            const auto i=static_cast<size_t>(z-top+1)*stride+x-left+1;
            const float shore=std::clamp((2.f-heights[i])/2.f,0.f,1.f);
            float soil=shore;
            if(edits)soil=std::max(soil,std::clamp(edits->sample_lowering(site,world(x),world(z)),0.f,1.f));
            const float dx=(heights[i+1]-heights[i-1])/(2*step);
            const float dz=(heights[i+stride]-heights[i-stride])/(2*step);
            // Native rock emerges from grass between 15 and 32 degrees and
            // fades into wet soil at the waterline, including coastal bluffs.
            constexpr float low=.267949f, high=.624869f;
            const float t=std::clamp((std::hypot(dx,dz)-low)/(high-low),0.f,1.f);
            const float rock=t*t*(3-2*t)*(1-shore);
            const auto channel=[](float value){return static_cast<std::uint32_t>(std::lround(255*value));};
            rgba.push_back((channel(rock)<<16)|(channel(soil*(1-rock))<<8));
        }
        return rgba;
    }
    void update_edited_appearance(TerrainPreset site,Vec3 center,float radius) {
        const float extent=terrain_preset_extent(site), half=extent*.5f, step=extent/mask_side;
        // Bilinear sampling and the slope stencil consult neighbours on either side.
        const float reach=radius+3*step;
        const auto index=[&](float position){return std::clamp(static_cast<int>(std::floor((position+half)/step)),0,mask_side);};
        const int left=index(center.x-reach),top=index(center.z-reach);
        const int right=std::min(mask_side,index(center.x+reach)+1),bottom=std::min(mask_side,index(center.z+reach)+1);
        const auto rgba=mask_pixels(site,left,top,right,bottom);
        auto mask=terrain_masks.at(site);
        auto texture=fn<ID3D11Resource*(*)(void*)>("?GetTextureResource@C3DAPI_D3D11_TEXTURE@@QEAAPEAUID3D11Resource@@XZ")(mask);
        if(!texture)throw std::runtime_error("C3D terrain material mask has no texture resource");
        Microsoft::WRL::ComPtr<ID3D11Device> device;texture->GetDevice(&device);
        Microsoft::WRL::ComPtr<ID3D11DeviceContext> context;device->GetImmediateContext(&context);
        const D3D11_BOX area{static_cast<UINT>(left),static_cast<UINT>(top),0,static_cast<UINT>(right),static_cast<UINT>(bottom),1};
        context->UpdateSubresource(texture,0,&area,rgba.data(),static_cast<UINT>((right-left)*sizeof(rgba[0])),0);
        auto& retained=building_mask_pixels.at(site);
        for(int row=top;row<bottom;++row)
            std::copy_n(rgba.data()+static_cast<size_t>(row-top)*(right-left),right-left,
                        retained.data()+static_cast<size_t>(row)*mask_side+left);
        if(site==TerrainPreset::BuildingBorder && center.z+radius>=-135.f && center.z-radius<=20.f)
            rebuild_border();
    }
    void rebuild_border() {
        if(!border_stripe.mesh)border_stripe=load_resource("media_soviet/border.nmf","media_soviet/border.mtl");
        if(!border_emblem.mesh)border_emblem=load_resource("media_soviet/border_east.nmf","media_soviet/border_east.mtl");
        const auto resource=fn<ID3D11Resource*(*)(void*)>("?GetTextureResource@C3DAPI_D3D11_TEXTURE@@QEAAPEAUID3D11Resource@@XZ")(original_terrain_mask);
        if(!resource)throw std::runtime_error("Native terrain has no device for border graphics");
        border.rebuild(*host,terrain,resource,border_stripe.mesh,border_stripe.bounds,border_emblem.mesh,border_emblem.bounds);
    }
    void apply_terrain_appearance(TerrainPreset next) {
        void* mask=original_terrain_mask;
        const bool grass_site=next==TerrainPreset::ElectricityLine||next==TerrainPreset::Scene;
        if(next==TerrainPreset::Flat || grass_site || is_building_terrain(next)) {
            auto& cached=terrain_masks[next];
            if(!cached) {
                // The road's exposed soil is (0,255,0,0) in the game's RGBA terrain
                // mask. A constant texel covers the flat site at every viewing angle.
                constexpr std::uint32_t exposed_soil=0x0000ff00;
                // Zero blend weights select the game's base grass layer.
                constexpr std::uint32_t grass=0;
                const std::uint32_t* pixels=grass_site?&grass:&exposed_soil;
                unsigned side=1;
                if(is_building_terrain(next)) {
                    auto& rgba=building_mask_pixels[next];
                    if(rgba.empty())rgba=mask_pixels(next,0,0,mask_side,mask_side);
                    pixels=rgba.data();
                    side=mask_side;
                }
                const auto name=std::string("NativeViewerMask-")+terrain_preset_name(next);
                auto texture=fn<void*(*)(void*,const char*)>("?CreateManagedTexture@C3D_MIDDLEPOINT@@QEAAPEAVC3DAPI_TEXTURE@@PEBD@Z")(host->middlepoint(),name.c_str());
                // C3D format 1 maps to DXGI_FORMAT_R8G8B8A8_UNORM.
                if(!texture||fn<int(*)(void*,unsigned,unsigned,int,const void*)>("?CreateFromData@C3DAPI_D3D11_TEXTURE@@UEAAHIIW4_C3DFORMAT@@PEAE@Z")(texture,side,side,1,pixels)!=0)
                    throw std::runtime_error("C3D could not create the terrain material mask");
                cached=texture;
            }
            mask=cached;
        }
        fn<void(*)(void*,void*)>("?SetMaskTexture@C3D_TERRAIN@@QEAAXPEAVC3DAPI_TEXTURE@@@Z")(terrain,mask);
        native_water.set_half_extent(is_building_terrain(next)?std::optional<float>{building_ocean_extent*.5f}:std::nullopt);
        if(next==TerrainPreset::BuildingBorder)rebuild_border();
    }
    const char* terrain_surface_technique() const {
        if (low_terrain_detail)
            return transitioning() ? "EditorTextureLowTransition" : "EditorTextureLow";
        return transitioning() ? "EditorTextureTransition" : "EditorTexture";
    }
    void draw_terrain(void* cull_camera,bool reflection=false,bool refraction=false) {
        if(!environment.terrain)return;
        const char* technique = terrain_surface_technique();
        if (refraction) technique = "EditorTextureRefractionLow";
        else if (reflection) {
            const bool volume_fog = fn<bool(*)(void*)>("?GetVolumeFogEnabled@C3D_POSTEFFECT@@QEAA_NXZ")(post);
            technique = volume_fog ? "EditorTextureReflVolumeFog" : "EditorTextureRefl";
        }
        shader(terrain_shader,technique);
        if(!reflection) {
            no_caster_shadows(terrain_shader);
            if(environment.shadows&&!underground_enabled&&shadows.ready())shadows.bind_receiver(terrain_shader,3,.1f);
        }
        virtual_call<void(*)(void*,unsigned,void*)>(terrain_emission,0x70)(terrain_emission,18,terrain_shader);
        if (terrain_noise) virtual_call<void(*)(void*,unsigned,void*)>(terrain_noise,0x70)(terrain_noise,21,terrain_shader);
        virtual_call<void(*)(void*,unsigned,void*)>(terrain_winter_transition,0x70)(terrain_winter_transition,22,terrain_shader);
        if(reflection) {
            fn<void(*)(void*,void*,bool,bool)>("?RenderingSetNodeReflection@C3D_MIDDLEPOINT@@QEAAXPEAVC3D_NODE@@_N1@Z")(host->middlepoint(),node,true,refraction);
        }else fn<void(*)(void*,void*,bool,bool,bool,float)>("?RenderingSetNode@C3D_MIDDLEPOINT@@QEAAXPEAVC3D_NODE@@_N11M@Z")(host->middlepoint(),node,true,false,true,0);
        const float shadow_far = shadows.far_distance();
        const float terrain_far = draw_distance * .875f;
        fn<void(*)(void*,void*,float,float,float,float)>("?SetFarMapProperties@C3D_TERRAIN@@QEAAXPEAVC3DAPI_TEXTURE@@MMMM@Z")(
            terrain, farmap, shadow_far * (refraction ? .8f : .85f),
            shadow_far * (refraction ? .95f : 1.f), terrain_far * .85f, terrain_far);
        const int native_season=refraction?1:season==SceneSeason::Grow?1:season==SceneSeason::Harvest?2:3;
        fn<void(*)(void*,bool,void*,bool,int,int)>("?Render@C3D_TERRAIN@@QEAAX_NPEAVC3D_CAMERA@@0HH@Z")(terrain,true,cull_camera,!reflection||refraction,native_season,0);
    }
    // Normal game camera projection. Terrain visibility has its own draw distance.
    float far_clip() const noexcept {return 25000.f;}
    void update_camera(float plan_width=0.f) {
        const Vec3 target{position.x+std::sin(yaw)*std::cos(pitch),position.y+std::sin(pitch),position.z+std::cos(yaw)*std::cos(pitch)};
        // A 12-byte C3DVECTOR3 passed by value uses an indirect pointer in MS x64 ABI.
        fn<void(*)(void*,const Vec3*)>("?ViewSetPosition@C3D_CAMERA@@QEAAXVC3DVECTOR3@@@Z")(camera,&position);
        fn<void(*)(void*,const Vec3*)>("?ViewSetLookAt@C3D_CAMERA@@QEAAXVC3DVECTOR3@@@Z")(camera,&target);
        // A vertical view needs a horizontal up vector to avoid a singular look-at matrix.
        const Vec3 up{ -std::sin(yaw)*std::sin(pitch),std::cos(pitch),-std::cos(yaw)*std::sin(pitch)};
        fn<void(*)(void*,const Vec3*)>("?ViewSetUpVector@C3D_CAMERA@@QEAAXVC3DVECTOR3@@@Z")(camera,&up);
        fn<void(*)(void*,void*,void*)>("?CalculateView@C3D_CAMERA@@QEAAXPEAVC3DMATRIX@@0@Z")(camera,nullptr,nullptr);
        const float y=1.0f/std::tan(camera_fov_radians(fov)/2.0f), x=y*static_cast<float>(height)/static_cast<float>(width);
        // D3D left-handed perspective with a one-metre near plane.
        const float depth=far_clip()/(far_clip()-1.f);
        alignas(16) float projection[16]{x,0,0,0, 0,y,0,0, 0,0,depth,1, 0,0,-depth,0};
        if(plan_width>0.f){
            projection[0]=projection[5]=2.f/plan_width;
            projection[10]=1.f/(far_clip()-1.f);
            projection[11]=0.f;
            projection[14]=-projection[10];
            projection[15]=1.f;
        }
        fn<Pair>("?CalculateProjection@C3D_CAMERA@@QEAAXPEAVC3DMATRIX@@@Z")(camera,projection);
        fn<Void>("?CalculateFinal@C3D_CAMERA@@QEAAXXZ")(camera);
        fn<Pair>("?RenderingSetCamera@C3D_MIDDLEPOINT@@QEAAXPEAVC3D_CAMERA@@@Z")(host->middlepoint(),camera);
    }
};
TerrainScene::TerrainScene(const std::filesystem::path& staging_directory, const EnhancedVisuals& visuals)
    : impl_(std::make_unique<Impl>(staging_directory,visuals)) {}
TerrainScene::~TerrainScene(){
    shutdown();
    std::error_code error;
    for(const auto& file:impl_->material_copies){std::filesystem::remove(file,error);error.clear();}
}
void TerrainScene::set_terrain_path(std::string path){
    if(impl_->host) throw std::runtime_error("Terrain path cannot change while the scene is initialized");
    impl_->terrain_path=std::move(path);
}
void TerrainScene::set_capture_adapted_luminance_multiplier(float multiplier) {
    if (!std::isfinite(multiplier) || multiplier <= 0.f)
        throw std::invalid_argument("Capture adapted-luminance multiplier must be positive and finite");
    impl_->capture_adapted_multiplier = multiplier;
}
void TerrainScene::set_viewport(std::uint32_t w,std::uint32_t h){impl_->width=std::max(w,1u);impl_->height=std::max(h,1u);}
void TerrainScene::initialize(EngineHost& host){
    auto& s=*impl_;
    if(s.host) throw std::runtime_error("Scene already initialized");
    if(s.terrain_path.empty()) throw std::runtime_error("A private terrain-cache path is required");
    // Native constructors do not initialize every byte. Recreate native
    // storage after a resize while retaining the public camera/environment.
    s.terrain={};s.sky={};s.lighting={};s.day_lighting={};s.sunset_lighting={};s.night_lighting={};s.post={};s.camera={};s.timer={};s.node={};
    s.terrain_shader=s.sky_shader=s.farmap=s.unshadowed=s.quadtree=nullptr;
    s.terrain_emission=s.terrain_noise=s.terrain_winter_transition=nullptr;
    s.model_shader=s.infrastructure_shader=s.debug_shader=s.model_noise=s.winter_snow=nullptr;
    const auto& graphics = host.graphics_settings();
    s.draw_distance = static_cast<float>(graphics.draw_distance);
    // 14058ACE0 uses the decal/cascade pass for roadside nodes only at detail 4.
    s.roadside_cascades = graphics.shadow_detail == 4;
    s.host=&host;
    s.mesh_api.initialize(host);
    s.fn<Ctor>("??0C3D_CAMERA@@QEAA@XZ")(s.camera);
    s.fn<Ctor>("??0C3D_TIMER@@QEAA@XZ")(s.timer);
    s.frame_timer_started=false;
    s.water_seconds=0;
    s.preview_time={};
    s.fn<Ctor>("??0C3D_NODE@@QEAA@XZ")(s.node);
    const Vec3 zero{},one{1,1,1};
    s.fn<void(*)(void*,const Vec3*,const Vec3*,const Vec3*)>("?CreateFromPositionRotationScale@C3D_NODE@@QEAAXVC3DVECTOR3@@00@Z")(s.node,&zero,&zero,&one);
    s.fn<Ctor>("??0C3D_LIGHTING@@QEAA@XZ")(s.lighting);s.lighting_created=true;
    s.fn<Pair>("?Create@C3D_LIGHTING@@QEAAXPEAVC3D_MIDDLEPOINT@@@Z")(s.lighting,host.middlepoint());
    for (auto preset : {ClockPreset::Day,ClockPreset::Sunset,ClockPreset::Night}) {
        void* value = s.endpoint(preset);
        s.fn<Ctor>("??0C3D_LIGHTING@@QEAA@XZ")(value);
        ++s.endpoint_count;
        s.fn<Pair>("?Create@C3D_LIGHTING@@QEAAXPEAVC3D_MIDDLEPOINT@@@Z")(value,host.middlepoint());
    }
    s.apply_weather_season(s.season==SceneSeason::Winter);
    s.bind_lighting(s.lighting);
    s.model_shader=host.create_shader("default_perpixel.ini");s.debug_shader=host.create_shader("default_debug.ini");
    s.fn<Pair>("?DebugDrawInitialize@C3D_MIDDLEPOINT@@QEAAXPEAVC3DAPI_SHADERS@@@Z")(host.middlepoint(),s.debug_shader);
    // 140005920 selects the newer effect only at detail 2. Detail 0 also
    // selects the low pixel technique of the older effect (14000AEE0).
    s.terrain_effect_name = graphics.terrain_detail == 2 ? "default_terrain.ini" : "default_terrain_old.ini";
    s.low_terrain_detail = graphics.terrain_detail <= 0;
    s.clouds_enabled = graphics.clouds_detail != 0;
    s.terrain_shader=host.create_shader(s.terrain_effect_name);
    s.sky_shader=host.create_shader("default_skysphere.ini");
    // Terrain borrows C3D_WATER for its shoreline/underwater resources. Allocate
    // it even for a dry preset so enabling water later does not rebuild terrain.
    s.native_water.initialize(host);
    s.native_water.set_level(s.water_state.level);
    s.fn<Ctor>("??0C3D_TERRAIN@@QEAA@XZ")(s.terrain);s.terrain_created=true;
    using InitTerrain=int(*)(void*,void*,const char*,void*,void*,void*,const char*,unsigned,int);
    if(s.fn<InitTerrain>("?InitializeFromFolder@C3D_TERRAIN@@QEAAHPEAVC3D_MIDDLEPOINT@@PEADPEAVC3D_LIGHTING@@PEAVC3D_WATER@@PEAVC3DAPI_SHADERS@@PEBDIH@Z")
        (s.terrain,host.middlepoint(),s.terrain_path.c_str(),s.lighting,s.native_water.object(),s.terrain_shader,"Grassmap",1,0)!=0)
        throw std::runtime_error("C3D could not load the terrain cache");
    s.terrain_initialized=true;
    s.original_terrain_mask=s.fn<void*(*)(void*)>("?GetMaskTexture@C3D_TERRAIN@@QEAAPEAVC3DAPI_TEXTURE@@XZ")(s.terrain);
    if(!s.original_terrain_mask)throw std::runtime_error("C3D terrain has no material mask");
    s.quadtree=s.fn<void*(*)(void*)>("?GetQuadtree@C3D_TERRAIN@@QEAAPEAVC3D_QUADTREE@@XZ")(s.terrain);
    s.fn<void(*)(void*,int)>("?GeneratePointerStorages@C3D_QUADTREE@@QEAAXH@Z")(s.quadtree,3);
    // Directly apply the retained preset here. Calling the public setter would
    // reset an explicit water override whenever the viewport/device is resized.
    s.ground_query=s.fn<Impl::GroundQuery>("?CollisionTerrainHeightOverPoint@C3D_TERRAIN@@QEAAMVC3DVECTOR3@@@Z");
    apply_terrain_preset(host,s.terrain,s.preset,s.edits_for(s.preset),s.bridge_asset_site,s.rail_bridge_site,s.scene_size,s.heightmap.get());
    s.apply_terrain_appearance(s.preset);
    s.farmap=s.texture(s.terrain_path+"/farmap.dds");
    // Native high-detail terrain requires these inputs even at a fixed season.
    // The editor terrain has no emissive map; use the game's black fallback.
    const auto emission=s.terrain_path+"/emissivemap.dds";
    s.terrain_emission=s.texture(std::filesystem::is_regular_file(std::filesystem::current_path()/"media_soviet"/emission)?emission:"black.dds");
    if (graphics.terrain_detail == 2) s.terrain_noise=s.texture("tiles_normal/graynoise.png");
    s.terrain_winter_transition=s.texture("winter_transition.dds");
    s.unshadowed=s.fn<void*(*)(void*,const char*)>("?CreateManagedTexture@C3D_MIDDLEPOINT@@QEAAPEAVC3DAPI_TEXTURE@@PEBD@Z")(host.middlepoint(),"NativeViewerEmptyShadow");
    // C3D format121 maps to DXGI_FORMAT_R32_FLOAT (1800174F0). Unlike the
    // game's compressed white.dds this supports the native comparison sampler.
    const float empty_depth=1.0f;
    if(s.fn<int(*)(void*,unsigned,unsigned,int,const void*)>("?CreateFromData@C3DAPI_D3D11_TEXTURE@@UEAAHIIW4_C3DFORMAT@@PEAE@Z")(s.unshadowed,1,1,121,&empty_depth)!=0)
        throw std::runtime_error("C3D could not create empty shadow input");
    s.fn<Ctor>("??0C3D_SKYBOX@@QEAA@XZ")(s.sky);s.sky_created=true;
    s.fn<Pair>("?Create@C3D_SKYBOX@@QEAAXPEAVC3D_MIDDLEPOINT@@@Z")(s.sky,host.middlepoint());
    const Vec3 sky_dimensions{7000,7000,7000};
    s.fn<void(*)(void*,const Vec3*)>("?SetDimension@C3D_SKYBOX@@QEAAXVC3DVECTOR3@@@Z")(s.sky,&sky_dimensions);
    s.fn<void(*)(void*,const char*)>("?EnableSphereBox@C3D_SKYBOX@@QEAAXPEAD@Z")(s.sky,"weathers/spherebox.nmf");
    s.fn<Ctor>("??0C3D_POSTEFFECT@@QEAA@XZ")(s.post);
    // C3D copies its HDR target with CopyResource. That cannot resolve MSAA
    // into the single-sampled texture used for composition and readback.
    const bool requested_msaa = graphics.aa >= 2;
    if (requested_msaa) {
        static std::once_flag warning;
        std::call_once(warning, [&] {
            char message[] = "NativeViewer: GRAPHIC_AA %d requests MSAA. Using FXAA to preserve HDR color and scene depth.";
            s.fn<void(*)(char*,...)>("?C3DLog_PrintWarning@@YAXPEADZZ")(message, graphics.aa);
        });
    }
    const bool depth_effects = graphics.dof_detail > 0;
    const bool ambient_occlusion = depth_effects && graphics.ssao > 0;
    s.fn<void(*)(void*,void*,void*,int,int,int,int,bool)>("?Initialize@C3D_POSTEFFECT@@QEAAXPEAVC3D_MIDDLEPOINT@@PEAVC3DAPI_SHADERS@@HHHH_N@Z")
        (s.post,host.middlepoint(),nullptr,0,-1,-1,0,ambient_occlusion);
    s.post_created=true;
    if (depth_effects)
        s.fn<Void>("?SetDofQualityHigh@C3D_POSTEFFECT@@QEAAXXZ")(s.post);
    else if (graphics.dof_detail == 0)
        s.fn<Void>("?SetDofQualityOff@C3D_POSTEFFECT@@QEAAXXZ")(s.post);
    s.fn<void(*)(void*,float)>("?SetDofRange@C3D_POSTEFFECT@@QEAAXM@Z")(s.post,2500.f);
    using PostFlag = void(*)(void*,bool);
    s.fn<PostFlag>("?SetEnabledMultiRenderTarget@C3D_POSTEFFECT@@QEAAX_N@Z")(s.post,true);
    s.fn<PostFlag>("?SetFXAA@C3D_POSTEFFECT@@QEAAX_N@Z")(s.post,graphics.aa == -1 || requested_msaa);
    s.fn<PostFlag>("?SetSmoothParticlesEnabled@C3D_POSTEFFECT@@QEAAX_N@Z")(s.post,depth_effects && graphics.smooth_particles == 1);
    s.fn<PostFlag>("?SetHeatParticlesEnabled@C3D_POSTEFFECT@@QEAAX_N@Z")(s.post,depth_effects);
    s.fn<PostFlag>("?SetSSAOEnabled@C3D_POSTEFFECT@@QEAAX_N@Z")(s.post,ambient_occlusion);
    s.fn<PostFlag>("?SetSSAOHighQuality@C3D_POSTEFFECT@@QEAAX_N@Z")(s.post,ambient_occlusion && graphics.ssao == 2);
    s.update_camera();
    s.shadows.initialize(host,graphics.shadow_detail);
    if(s.flow&&s.preset==TerrainPreset::Scene)s.attach_flow(*s.flow);
    if(!s.model_file.empty()){
        auto prior=std::move(s.gear);
        load_model(s.model_file,s.material_file,s.model_profile);
        if(!prior.parts.empty())set_running_gear(prior.speed,prior.yaws);
    }
    if(!s.instances.empty()){std::vector<ModelInstanceState> states;for(const auto& instance:s.instances)states.push_back(instance.state);replace_model_instances(states);}
    if(s.underground_enabled)s.ensure_underground();
    s.fixture_meshes=s.prepare_fixtures(s.fixtures);
    if(s.motion)s.motion_models=s.prepare_motion(*s.motion);
    s.bind_citizens(s.citizens);
    s.effects.attach(host,[&s](const PreviewClip& clip){
        return s.load_resource(clip.model,clip.material).mesh;
    });
    sync_vehicle_motion();
}
void TerrainScene::move_camera(float forward,float right,float up,float yaw_delta,float pitch_delta){
    auto& s=*impl_;s.yaw+=yaw_delta;s.pitch=std::clamp(s.pitch+pitch_delta,-1.5f,1.5f);
    s.position.x+=std::sin(s.yaw)*forward+std::cos(s.yaw)*right;
    s.position.z+=std::cos(s.yaw)*forward-std::sin(s.yaw)*right;s.position.y+=up;
}
CameraState TerrainScene::camera() const noexcept {
    const auto& s=*impl_;return {s.position.x,s.position.y,s.position.z,s.yaw,s.pitch,s.fov};
}
float TerrainScene::far_clip() const noexcept {return impl_->far_clip();}
void TerrainScene::set_camera(const CameraState& state) {
    if(!std::isfinite(state.x)||!std::isfinite(state.y)||!std::isfinite(state.z)||
       std::abs(state.x)>1000000||std::abs(state.y)>1000000||std::abs(state.z)>1000000||
       !std::isfinite(state.yaw)||!std::isfinite(state.pitch)||std::abs(state.pitch)>1.570796327f||
       !std::isfinite(state.fov)||state.fov<camera_min_fov_degrees||state.fov>camera_max_fov_degrees)
        throw std::invalid_argument("Use finite camera values, coordinates within +/-1000000, pitch from -1.5 to 1.5 radians and vertical FOV from 1.89844 to 120 degrees");
    auto& s=*impl_;s.position={state.x,state.y,state.z};
    s.yaw=std::remainder(state.yaw,6.28318530718f);s.pitch=state.pitch;s.fov=state.fov;
}
EnvironmentState TerrainScene::environment() const {return impl_->environment;}
void TerrainScene::set_preview_fog(const PreviewFogState& state) {
    validate_preview_fog(state);
    impl_->preview_fog=state;
}
void TerrainScene::set_preview_fog(bool enabled,float length,float width) {
    auto state=impl_->preview_fog;state.enabled=enabled;state.length=length;state.width=width;
    set_preview_fog(state);
}
PreviewFogState TerrainScene::preview_fog()const noexcept{return impl_->preview_fog;}
TerrainPreset TerrainScene::terrain_preset()const noexcept{return impl_->preset;}
WaterState TerrainScene::water()const noexcept{return impl_->water_state;}
std::function<void()> TerrainScene::prepare_flowing_water(const std::optional<FlowSettings>& settings) {
    auto& s=*impl_;
    std::shared_ptr<FlowingWater> prepared;
    if(settings){
        if(s.preset!=TerrainPreset::Scene||!s.terrain_initialized)
            throw std::invalid_argument("Flowing water needs a loaded XML scene");
        prepared=std::make_shared<FlowingWater>(*settings,s.scene_size,
            s.water_state.enabled?std::optional(s.water_state.level):std::nullopt,s.water_ground());
        s.attach_flow(*prepared);
    }
    return [this,prepared=std::move(prepared)]{impl_->flow=prepared;};
}
void TerrainScene::clear_flowing_water(){
    impl_->flow.reset();
    impl_->terrain_edits.erase(TerrainPreset::Scene);
}
void TerrainScene::swap_scene_edits(BuildingTerrainEdits& saved){
    std::swap(impl_->terrain_edits[TerrainPreset::Scene],saved);
}
void TerrainScene::validate_flowing_water_seek(const PreviewTime& time)const{
    if(impl_->flow)impl_->flow->validate_seek(time);
}
updater::Json TerrainScene::flowing_water_status()const{
    return impl_->flow?impl_->flow->status():updater::Json::Null();
}
void TerrainScene::set_water(const WaterState& state) {
    if(!std::isfinite(state.level)||state.level< -1000.f||state.level>1000.f)
        throw std::invalid_argument("Water level must be finite and within -1000..1000 metres");
    auto& s=*impl_;
    if(s.native_water.ready())s.native_water.set_level(state.level);
    s.water_state=state;
}
float TerrainScene::terrain_extent() const noexcept {
    return impl_->preset==TerrainPreset::Scene?impl_->scene_size:terrain_preset_extent(impl_->preset);
}
std::shared_ptr<const SceneHeightmap> TerrainScene::scene_heightmap() const {return impl_->heightmap;}
float TerrainScene::scene_ground(float x,float z) const {return impl_->scene_ground(x,z);}
void TerrainScene::set_terrain_preset(TerrainPreset preset,float scene_size,std::shared_ptr<const SceneHeightmap> heightmap) {
    terrain_preset_name(preset); // Reject invalid values before changing terrain.
    auto& s=*impl_;
    if(s.host&&s.terrain_initialized) {
        try {
            apply_terrain_preset(*s.host,s.terrain,preset,s.edits_for(preset),s.bridge_asset_site,s.rail_bridge_site,scene_size,heightmap.get());
            s.apply_terrain_appearance(preset);
        }
        catch(...) {
            // The helper validates/resolves before writing. Restore the previous
            // shape if a native rebuild nevertheless rejects a new preset.
            try {
                apply_terrain_preset(*s.host,s.terrain,s.preset,s.edits_for(s.preset),s.bridge_asset_site,s.rail_bridge_site,s.scene_size,s.heightmap.get());
                s.apply_terrain_appearance(s.preset);
            }catch(...){}
            throw;
        }
    }
    set_water({terrain_preset_default_water(preset),0.f});
    s.preset=preset;
    s.scene_size=scene_size;
    s.heightmap=std::move(heightmap);
    if(preset!=TerrainPreset::Bridge)s.rail_bridge_site.reset();
}
BridgeAssetTerrain TerrainScene::bridge_asset_terrain() const noexcept{return impl_->bridge_asset_site;}
void TerrainScene::set_bridge_asset_terrain(BridgeAssetTerrain site) {
    validate_bridge_asset_terrain(site);
    auto& s=*impl_;
    if(site==s.bridge_asset_site)return;
    if(s.preset==TerrainPreset::BridgeAsset&&s.host&&s.terrain_initialized) {
        try {
            apply_terrain_preset(*s.host,s.terrain,s.preset,nullptr,site);
        }catch(...) {
            try {
                apply_terrain_preset(*s.host,s.terrain,s.preset,nullptr,s.bridge_asset_site);
            }catch(...){}
            throw;
        }
    }
    s.bridge_asset_site=site;
}
std::optional<RailBridgeTerrain> TerrainScene::rail_bridge_terrain() const noexcept{return impl_->rail_bridge_site;}
void TerrainScene::set_rail_bridge_terrain(std::optional<RailBridgeTerrain> site) {
    auto& s=*impl_;
    if(site==s.rail_bridge_site)return;
    if(s.preset==TerrainPreset::Bridge&&s.host&&s.terrain_initialized) {
        try {
            apply_terrain_preset(*s.host,s.terrain,s.preset,nullptr,s.bridge_asset_site,site);
        }catch(...) {
            try {
                apply_terrain_preset(*s.host,s.terrain,s.preset,nullptr,s.bridge_asset_site,s.rail_bridge_site);
            }catch(...){}
            throw;
        }
    }
    s.rail_bridge_site=site;
}
std::optional<BuildingTerrainHit> TerrainScene::pick_building_terrain(SceneVector origin,SceneVector direction,float radius) const {
    auto& s=*impl_;
    const float half=terrain_extent()*.5f;
    const float squared=dot(direction,direction);
    if(!is_building_terrain(s.preset)||!finite(origin)||!finite(direction)||std::abs(squared-1.f)>.001f||
       !(radius>=0.f&&radius<=half))return std::nullopt;
    // The editor sends the ray from the presented frame. Neither the current
    // camera nor any building, fixture or overlay should affect this query.
    direction=mul(direction,1.f/std::sqrt(squared));
    const auto hit=s.terrain_hit(origin,add(origin,mul(direction,s.far_clip())),true);
    if(!hit)return std::nullopt;
    const float distance=dot(sub(*hit,origin),direction);
    const float base=terrain_preset_base(s.preset),top=base+terrain_preset_scale(s.preset);
    const auto dry=[&](Vec3 p){
        return p.y>=base&&p.y<=top&&(!s.water_state.enabled||p.y>s.water_state.level);
    };
    const float step=radius>0.f?std::max(radius,.001f):.05f;
    if(!(distance>0.f&&distance<=s.far_clip())||!dry(*hit)||
       std::max(std::abs(hit->x),std::abs(hit->z))+step>half)return std::nullopt;

    // CollisionTerrainHeightOverPoint interpolates across a cell. Cast directly
    // onto C3D's triangles instead, including the live brush edits. The eight
    // evenly spaced offsets give a least-squares plane through the centre.
    constexpr float d=.70710678f;
    constexpr std::array<Vec3,8> rim{{{1,0,0},{d,0,d},{0,0,1},{-d,0,d},
                                      {-1,0,0},{-d,0,-d},{0,0,-1},{d,0,-d}}};
    std::array<Vec3,8> contacts;
    Vec3 slope{};
    for(std::size_t i=0;i<rim.size();++i) {
        const auto p=add(*hit,mul(rim[i],step));
        auto sample=s.terrain_hit({p.x,top+1.f,p.z},{p.x,base-1.f,p.z});
        if(!sample) {
            // Both native half-cell tests exclude their shared diagonal.
            // Shift the probe 0.25 mm towards the map centre to cross the seam.
            const float x=p.x+(p.x>0.f?-.00025f:.00025f);
            sample=s.terrain_hit({x,top+1.f,p.z},{x,base-1.f,p.z});
        }
        if(!sample||!dry(*sample))return std::nullopt;
        contacts[i]=sub(*sample,*hit);
        slope=add(slope,mul(rim[i],contacts[i].y));
    }
    Vec3 normal{-slope.x,4.f*step,-slope.z};
    normal=mul(normal,1.f/std::sqrt(dot(normal,normal)));
    if(!finite(normal)||dot(direction,normal)>=0.f)return std::nullopt;
    // Allow slopes, but reject a base that would float or cut into a ridge
    // by more than one centimetre, measured perpendicular to its plane.
    if(radius>0.f)
        for(const auto offset:contacts)
            if(std::abs(dot(normal,offset))>.01f)return std::nullopt;
    return BuildingTerrainHit{*hit,normal};
}
bool TerrainScene::dig_terrain(float screen_x,float screen_y,float radius,float depth) {
    auto& s=*impl_;
    const bool river=s.preset==TerrainPreset::Scene&&s.flow;
    if(!is_building_terrain(s.preset)&&!river)return false;
    const float extent=terrain_extent();
    const float scale=river&&s.heightmap?s.heightmap->max_height()-s.heightmap->min_height():terrain_preset_scale(s.preset);
    if(!(radius>0&&radius<=extent)||!(depth>0&&depth<=scale))
        throw std::invalid_argument("Invalid terrain brush radius or depth");
    RayClipRange clip;
    const Vec3 direction=view_ray(screen_x,screen_y,&clip);
    if(dot(direction,direction)==0)return false;
    const auto hit=s.terrain_hit(s.position,add(s.position,mul(direction,clip.far_distance)));
    if(!hit||dot(sub(*hit,s.position),direction)<clip.near_distance)return false;
    const float half=extent*.5f;
    if(std::abs(hit->x)>half+.001f||std::abs(hit->z)>half+.001f)return false;
    const Vec3 center{std::clamp(hit->x,-half,half),hit->y,std::clamp(hit->z,-half,half)};
    auto& edits=s.terrain_edits[s.preset];
    if(!lower_building_terrain(*s.host,s.terrain,s.preset,edits,center.x,center.z,radius,depth))return false;
    if(river)s.flow->set_ground(s.water_ground());
    else s.update_edited_appearance(s.preset,center,radius);
    return true;
}
bool TerrainScene::reset_terrain_edits() {
    auto& s=*impl_;
    if(!s.edits_for(s.preset))return false;
    auto previous=s.terrain_edits.extract(s.preset);
    if(s.host&&s.terrain_initialized) {
        const auto restore=[&]{
            apply_terrain_preset(*s.host,s.terrain,s.preset,s.edits_for(s.preset),s.bridge_asset_site,
                s.rail_bridge_site,s.scene_size,s.heightmap.get());
            if(s.preset==TerrainPreset::Scene){
                if(s.flow)s.flow->set_ground(s.water_ground());
            }else s.update_edited_appearance(s.preset,{},terrain_preset_extent(s.preset));
        };
        try {
            restore();
        }catch(...) {
            s.terrain_edits.insert(std::move(previous));
            try {restore();}catch(...){}
            throw;
        }
    }else s.building_mask_pixels.erase(s.preset);
    return true;
}
void TerrainScene::set_environment(const EnvironmentState& state) {
    weather_file(state.weather); // Validate before changing any state.
    auto& s=*impl_;
    if (state.weather != s.environment.weather)
        set_time_of_day(state.weather=="night" ? 0.f : state.weather=="sunset" ? 18.f : 12.f);
    s.environment=state;
}
void TerrainScene::set_underground(bool enabled){
    auto& s=*impl_;if(enabled&&s.host)s.ensure_underground();s.underground_enabled=enabled;
}
bool TerrainScene::underground()const noexcept{return impl_->underground_enabled;}
void* TerrainScene::native_terrain()const noexcept{return impl_->host?static_cast<void*>(impl_->terrain):nullptr;}
void* TerrainScene::native_quadtree()const noexcept{return impl_->host?impl_->quadtree:nullptr;}
void* TerrainScene::native_camera()const noexcept{return impl_->host?static_cast<void*>(impl_->camera):nullptr;}
PreviewClock& TerrainScene::playback() noexcept{return impl_->playback;}
PreviewEffects& TerrainScene::effects() noexcept{return impl_->effects;}
void TerrainScene::set_vehicle_motion(std::unique_ptr<VehicleMotion> motion){
    auto& s=*impl_;
    auto resources=s.prepare_motion(*motion);
    clear_model();
    s.motion_models=std::move(resources);
    if(s.shot&&!s.shot->target.empty())s.shot.reset();
    s.motion=std::move(motion);
    s.playback.configure(s.playback.state().fps);
    s.motion->bind(s.effects);
    s.motion->update(s.playback.state(),s.effects);
}
void TerrainScene::clear_vehicle_motion() noexcept{
    auto& s=*impl_;
    if(s.shot&&!s.shot->target.empty())s.shot.reset();
    if(!s.motion)return;
    s.effects.clear();
    s.motion.reset();
    s.motion_models.clear();
    s.playback.reset();
}
bool TerrainScene::has_vehicle_motion() const noexcept{return bool(impl_->motion);}
void TerrainScene::sync_vehicle_motion(){
    auto& s=*impl_;
    if(s.motion)s.motion->update(s.playback.state(),s.effects);
    sample_scene_camera(s.playback.state().seconds());
}
void TerrainScene::sample_scene_camera(double seconds){
    auto& s=*impl_;
    if(!s.shot)return;
    if(s.shot->target.empty())set_camera(s.shot->sample(seconds));
    else {
        const auto& pose=s.motion->actor(s.shot->target).bodies().front().pose;
        set_camera(s.shot->sample(seconds,pose.position,pose.rotation.y));
    }
}
void TerrainScene::set_scene_camera(const SceneCamera* camera){
    auto& s=*impl_;
    if(!camera){s.shot.reset();return;}
    if(!camera->target.empty()) {
        if(!s.motion)throw std::invalid_argument("No vehicle for tracking camera "+camera->id);
        s.motion->actor(camera->target);
    }
    s.shot=*camera;
    sample_scene_camera(s.playback.state().seconds());
}
std::string TerrainScene::scene_camera_id()const{
    return impl_->shot?impl_->shot->id:"";
}
CameraState TerrainScene::audio_camera() const noexcept{
    auto listener=camera();
    if(!audio_zoom_)listener.fov=CameraState{}.fov;
    return listener;
}
void TerrainScene::append_scene_audio(SceneAudio& audio)const{
    const auto& s=*impl_;
    auto voices=s.motion?s.motion->film_voices():std::vector<FilmVoice>{};
    audio.append(audio_camera(),voices);
}
std::span<const char> TerrainScene::mix_scene_audio(SceneAudio& audio)const{
    const auto& s=*impl_;
    const auto voices=s.motion?s.motion->film_voices():std::vector<FilmVoice>{};
    return audio.mix(audio_camera(),voices);
}
void TerrainScene::set_vehicle_sound(const std::string& role,std::optional<float> volume,const std::string& vehicle){
    auto& s=*impl_;
    if(!s.motion)throw std::invalid_argument("Load a vehicle script before changing its sound");
    auto& actor=s.motion->actor(vehicle);
    actor.select_sound(role,volume);
    s.effects.vehicle(actor.user_index()).sound({});
    sync_vehicle_motion();
}
updater::Json TerrainScene::vehicle_motion_status()const{
    return impl_->motion?impl_->motion->status():updater::Json::Null();
}
updater::Json TerrainScene::traffic_status()const{
    return impl_->motion?impl_->motion->traffic_status(impl_->effects,impl_->playback.state()):updater::Json::Array();
}
std::vector<BillboardState> TerrainScene::vehicle_indicators() const {
    std::vector<BillboardState> lights;
    if(impl_->motion)impl_->motion->indicators(lights);
    return lights;
}
void TerrainScene::set_citizens(std::span<const SceneCitizen> people,const std::filesystem::path& media,
                                const std::filesystem::path& content,SceneSeason season) {
    if(people.empty()){clear_citizens();return;}
    CitizenPreviewCatalogue catalogue(media,content);
    if(people.size()>scene_citizen_limit)throw std::invalid_argument("Too many scene citizens");
    SceneCitizenCache cache;
    std::vector<Impl::Citizen> prepared;
    prepared.reserve(people.size());
    for(const auto& person:people)try {
        auto asset=prepare_scene_citizen(catalogue,media,person,season,&cache);
        if(!asset)throw std::invalid_argument("No compatible look in the installed citizen catalogue");
        prepared.push_back({person,std::move(*asset),{}});
    }catch(const std::exception& e){throw std::runtime_error(person.id+": "+e.what());}
    impl_->bind_citizens(prepared);
    impl_->citizens.swap(prepared);
}
void TerrainScene::clear_citizens() noexcept {impl_->citizens.clear();}
updater::Json TerrainScene::citizen_status() const {
    using updater::Json;
    auto list=Json::Array();
    for(const auto& actor:impl_->citizens) {
        auto entry=Json::Object();
        const auto pose=impl_->citizen_pose(actor,impl_->playback.state().seconds());
        entry.set("id",Json::String(actor.person.id));
        entry.set("model",Json::String(actor.asset.look.model_id));
        if(!actor.person.model_list.empty())entry.set("modelList",Json::String(actor.person.model_list));
        entry.set("yaw",Json::Number(pose.heading_radians * (180.0/std::numbers::pi)));
        const auto mesh=actor.asset.look.mesh_path.u8string();
        entry.set("mesh",Json::String({mesh.begin(),mesh.end()}));
        const auto material=actor.asset.look.material_path.u8string();
        const auto clip=(!actor.asset.sequence.empty()?actor.asset.sequence[pose.clip_index].path:
            pose.walking?actor.asset.walk_animation_path:actor.asset.idle_animation_path).u8string();
        if(!actor.asset.sequence.empty())entry.set("animationIndex",Json::Integer(pose.clip_index));
        entry.set("material",Json::String({material.begin(),material.end()}));
        entry.set("animation",Json::String({clip.begin(),clip.end()}));
        entry.set("walking",Json::Bool(pose.walking));
        entry.set("frame",Json::Number(pose.source_frame));
        auto p=Json::Object();
        p.set("x",Json::Number(pose.position.x));p.set("y",Json::Number(pose.position.y));p.set("z",Json::Number(pose.position.z));
        entry.set("position",std::move(p));list.push(std::move(entry));
    }
    return list;
}
const PreviewTime& TerrainScene::preview_time() const noexcept{return impl_->preview_time;}
void TerrainScene::set_running_gear(float speed_kmh,std::span<const PreviewBogieYaw> bogies){
    auto& s=*impl_;
    if(!s.model||s.model_profile!=ModelShaderProfile::Vehicle)
        throw std::invalid_argument("Load a vehicle model before previewing running gear");
    unsigned count{};
    std::memcpy(&count,static_cast<const std::byte*>(s.model)+0x44,sizeof(count));
    if(!count||count>512)throw std::invalid_argument("Invalid vehicle part count for running gear");
    Impl::Gear gear;
    gear.speed=speed_kmh;
    gear.yaws.assign(bogies.begin(),bogies.end());
    gear.names.reserve(count);
    for(unsigned i=0;i<count;++i){
        alignas(16) std::array<std::byte,0xf8> header{};
        s.fn<void*(*)(void*,void*,int)>("?GetNodeHeader@C3D_MESH@@QEAA?AUC3DMESH_NODE_HEADER@@H@Z")(s.model,header.data(),i);
        unsigned type{};
        std::memcpy(&type,header.data(),sizeof(type));
        if(type!=0)continue;
        const char* name=reinterpret_cast<const char*>(header.data()+8);
        gear.names.emplace_back(name,std::find(name,name+64,'\0'));
        ModelBounds bounds;
        std::memcpy(&bounds,header.data()+0xcc,sizeof(bounds));
        gear.parts.push_back({int(i),gear.names.back(),bounds});
    }
    if(!std::ranges::any_of(gear.parts,[](const auto& p){
        return p.name.starts_with("tire")||preview_running_gear_detail::chassis(p.name);
    }))throw std::invalid_argument("This model has no rigid tire or numbered chassis nodes");
    gear.sample(s.playback.state().seconds());
    s.gear=std::move(gear);
}
void TerrainScene::clear_running_gear() noexcept{impl_->gear={};}
updater::Json TerrainScene::running_gear_status() const {
    using updater::Json;
    const auto& gear=impl_->gear;
    if(gear.parts.empty())return Json::Null();
    auto result=Json::Object(),parts=Json::Array();
    result.set("speedKmh",Json::Number(gear.speed));
    for(const auto& p:gear.parts){
        if(!p.name.starts_with("tire")&&!preview_running_gear_detail::chassis(p.name))continue;
        auto item=Json::Object();
        item.set("index",Json::Integer(p.index));
        item.set("name",Json::String(std::string(p.name)));
        parts.push(std::move(item));
    }
    result.set("parts",std::move(parts));
    return result;
}
void* TerrainScene::native_lighting()const noexcept {auto& s=*impl_;return s.host?(s.underground_enabled?static_cast<void*>(s.underground_lighting):static_cast<void*>(s.lighting)):nullptr;}
ID3D11Resource* TerrainScene::frame_device_resource() const {
    auto& s = *impl_;
    return s.fn<ID3D11Resource*(*)(void*)>(
        "?GetTextureResource@C3DAPI_D3D11_TEXTURE@@QEAAPEAUID3D11Resource@@XZ")(s.unshadowed);
}
NativeShadow* TerrainScene::native_shadows() noexcept {
    auto& s=*impl_;return s.environment.shadows&&!s.underground_enabled&&s.shadows.ready()?&s.shadows:nullptr;
}
void TerrainScene::render_model_plan(float world_width,std::uint32_t background) {
    auto& s=*impl_;
    s.host->begin_frame(background);
    s.bind_lighting(s.lighting);
    s.update_camera(world_width);
    s.update_lamps({});
    s.draw_model();
    s.draw_model(false,true);
}
void TerrainScene::prepare_grass() {
    auto& s=*impl_;
    if(s.grass_shader)return;
    s.grass_diffuse=s.texture("grass/grassdiffuse.dds");
    s.grass_fall=s.texture("grass/grassdiffusefall.dds");
    s.grass_alpha=s.texture("grass/grassalpha.dds");
    s.grass_shader=s.host->create_shader("default_grass.ini");
}

void TerrainScene::draw_grass(SceneGrass& grass,BillboardLayer& billboards) {
    auto& s=*impl_;
    if(s.season==SceneSeason::Winter||s.preset!=TerrainPreset::Scene||!s.environment.terrain||s.underground_enabled)return;
    if(std::abs(s.position.y-s.scene_ground(s.position.x,s.position.z))>SceneGrass::draw_distance)return;
    const auto clumps=grass.nearby(s.position.x,s.position.z);
    if(clumps.empty())return;
    prepare_grass(); // The managed textures are recreated after a device resize.
    auto* effect=s.grass_shader;
    s.shader(effect,"BillBoard");
    // Same material constants as C3D_GRASS::Render. The diffuse and mask
    // textures below override only the three slots used by the grass effect.
    auto* material=s.fn<void*(*)(void*)>("?GetMaterial@C3D_TERRAIN@@QEAAPEAVC3D_MATERIAL@@XZ")(s.terrain);
    if(!material)throw std::runtime_error("Grass requires a terrain material");
    s.fn<void(*)(void*,void*,bool,bool,int,float)>("?UseThisMaterial@C3D_MATERIAL@@QEAAXPEAVC3DAPI_SHADERS@@_N1HM@Z")(
        material,effect,false,false,0,-1.f);
    s.no_caster_shadows(effect);
    if(s.environment.shadows&&s.shadows.ready())s.shadows.bind_receiver(effect,3,.1f);
    const auto bind=[&](void* t,unsigned index){virtual_call<void(*)(void*,unsigned,void*)>(t,0x70)(t,index,effect);};
    bind(s.season==SceneSeason::Harvest?s.grass_fall:s.grass_diffuse,0);
    bind(s.grass_alpha,1);
    bind(s.terrain_masks.at(s.preset),2);
    auto* mp=s.host->middlepoint();
    const auto handle=[&](const char* key){return virtual_call<const char*(*)(void*,const char*)>(effect,0x50)(effect,key);};
    const auto scalar=s.fn<void(*)(void*,const char*,float)>("?ShaderSetFloat@C3D_MIDDLEPOINT@@QEAAXPEBDM@Z");
    constexpr float end=SceneGrass::draw_distance,start=.75f*end;
    scalar(mp,handle("StartAlpha"),start);
    scalar(mp,handle("EndAlpha"),end);
    scalar(mp,handle("DiffAlpha"),1.f/(end-start));
    scalar(mp,handle("HeightFactor"),.65f);
    scalar(mp,handle("MinX"),-s.scene_size*.5f);scalar(mp,handle("MaxX"),s.scene_size*.5f);
    scalar(mp,handle("MinZ"),-s.scene_size*.5f);scalar(mp,handle("MaxZ"),s.scene_size*.5f);
    alignas(16) float vp[16]{},transposed[16]{},upright[16]{};
    s.fn<void*(*)(void*,void*)>("?ViewProjGetMatrix@C3D_CAMERA@@QEAA?AVC3DMATRIX@@XZ")(s.camera,vp);
    s.fn<void*(*)(void*,void*)>("?GetBillBoardMatrix2D@C3D_CAMERA@@QEAA?AVC3DMATRIX@@XZ")(s.camera,upright);
    for(int r=0;r<4;++r)for(int c=0;c<4;++c)transposed[r*4+c]=vp[c*4+r];
    const auto matrix=s.fn<void(*)(void*,const char*,const float*)>("?ShaderSetMatrix@C3D_MIDDLEPOINT@@QEAAXPEBDPEBVC3DMATRIX@@@Z");
    matrix(mp,handle("WorldViewProjMatrix"),transposed);
    matrix(mp,handle("ParticleMatrix"),upright);
    billboards.draw_grass(clumps);
}

void TerrainScene::render(float,const std::function<void()>& draw_content,
                         const std::function<void()>& prepare_content,
                         const std::function<void(unsigned)>& draw_shadow,
                         const std::function<void()>& draw_before_structures,bool footpath_icon,
                         const std::function<void(const ParticleDepth&)>& draw_particles,bool include_photo_lights,std::string_view instance_prefix){
    auto& s=*impl_;
    const float capture_multiplier=std::exchange(s.capture_adapted_multiplier,1.f);
    s.rendered_capture_bloom={};
    s.rendered_preview_fog.reset();
    if(!s.host)return;
    // Sample motion and lens on the same frame before visibility, fog,
    // sound, reflections and both shadow passes evaluate the camera.
    const bool was_controlled=s.preview_time.controlled;
    s.preview_time=s.playback.sample();
    if(s.motion)s.motion->update(s.preview_time,s.effects);
    if(!footpath_icon)sample_scene_camera(s.preview_time.seconds());
    // C3D_LIGHTING's exported setters feed both shader constants and
    // BeginNormal's native post-processing snapshot. Keep the weather colour,
    // POST_SkyBoxFactor and every material/light constant untouched. Restore
    // the original scalars even when a downstream render stage throws.
    using FogGetter=float(*)(void*);
    using FogSetter=void(*)(void*,float);
    struct RestoreFog {
        void* lighting{};FogSetter density_set{},power_set{};float density{},power{};
        ~RestoreFog(){if(lighting){density_set(lighting,density);power_set(lighting,power);}}
    } restore_fog;
    const auto fog=preview_fog_parameters(s.preview_fog,s.position.x,s.position.y,s.position.z,s.yaw,s.pitch);
    if(fog.enabled&&!s.underground_enabled) {
        const auto density_get=s.fn<FogGetter>("?GetFogDensity@C3D_LIGHTING@@QEAAMXZ");
        const auto power_get=s.fn<FogGetter>("?GetFogPow@C3D_LIGHTING@@QEAAMXZ");
        const auto density_set=s.fn<FogSetter>("?SetFogDensity@C3D_LIGHTING@@QEAAXM@Z");
        const auto power_set=s.fn<FogSetter>("?SetFogPow@C3D_LIGHTING@@QEAAXM@Z");
        restore_fog.lighting=s.lighting;restore_fog.density_set=density_set;restore_fog.power_set=power_set;
        restore_fog.density=density_get(s.lighting);restore_fog.power=power_get(s.lighting);
        density_set(s.lighting,fog.density);power_set(s.lighting,fog.power);
    }
    s.gear.sample(s.preview_time.seconds());
    if(s.preview_time.controlled){
        s.frame_timer_started=false;
        // A seek must not pass minutes of time to a single HDR adaptation step.
        set_native_interval(*s.host,s.timer,std::min(s.preview_time.elapsed(),.25));
    }else{
        if(was_controlled)set_native_interval(*s.host,s.timer,1./30.);
        // Existing editor and sheet captures include presentation and wait time.
        if(s.frame_timer_started)s.fn<Void>("?Stop@C3D_TIMER@@QEAAXXZ")(s.timer);
        s.fn<Void>("?Start@C3D_TIMER@@QEAAXXZ")(s.timer);
        s.frame_timer_started=true;
    }
    s.bind_lighting(s.lighting);
    s.update_camera();
    if(!footpath_icon)s.effects.update(s.preview_time,audio_camera(),s.camera);
    const auto sun = sun_direction();
    if(s.environment.terrain) {
        s.fn<void(*)(void*,void*,float,float,bool)>("?GenerateEndNodesVisibleList@C3D_QUADTREE@@QEAAXPEAVC3D_CAMERA@@MM_N@Z")(
            s.quadtree, s.camera, s.draw_distance, sun_frustum_extension(sun.y), true);
    }
    // Reflections, sun shadows and lamp depth all use this exact pose.
    s.update_lamps(instance_prefix);
    const bool render_water=s.water_state.enabled&&!s.underground_enabled;
    if(render_water) {
        float water_delta=s.fn<float(*)(void*,float,bool,bool)>("?Power@C3D_TIMER@@QEAAMM_N0@Z")(s.timer,1.f,false,false);
        if(s.preview_time.controlled){
            // CreateProjector integrates its signed phase delta in 30 Hz units.
            water_delta=static_cast<float>(30.*(s.preview_time.seconds()-s.water_seconds));
            s.water_seconds=s.preview_time.seconds();
        }else s.water_seconds+=water_delta/30.;
        s.native_water.render_prepasses(s.terrain,s.camera,water_delta,[&](void* reflected_camera){
            // CopyReflectionToRegularCamera fills only projection/frustum, not
            // its position/direction. Keep the regular visibility list and let
            // native terrain.Render apply the reflection frustum, as the game does.
            s.draw_terrain(reflected_camera,true);
            s.draw_model(false,false,true,footpath_icon,instance_prefix,-1,reflected_camera);
        },[&]{s.draw_terrain(nullptr,true,true);});
        // NativeWater retains the regular camera and restores the render target.
        s.bind_lighting(s.lighting);
    }
    const bool render_shadows=s.environment.shadows&&!s.underground_enabled&&s.shadows.atlas_size()!=0;
    if(render_shadows)s.shadows.update(s.camera,sun);
    if(prepare_content)prepare_content();
    if(render_shadows){
        s.shadows.begin();
        try{
            for(unsigned cascade=0;cascade<4;++cascade){
                s.shadows.begin_cascade(cascade);
                s.draw_model(true,false,false,footpath_icon,instance_prefix,static_cast<int>(cascade));
                if(draw_shadow)draw_shadow(cascade);
            }
        }catch(...){s.shadows.end();throw;}
        s.shadows.end();
        s.update_camera();
    }
    auto& lamps=s.host->world_lights();
    struct EndLighting { WorldLightRenderer& lamps; ~EndLighting(){lamps.end();} } end_lighting{lamps};
    lamps.begin(frame_device_resource(),s.environment.terrain?static_cast<void*>(s.terrain):nullptr,
        s.position.x,s.position.z,s.clock.darkness,s.preview_time,
        !s.underground_enabled&&(!footpath_icon||include_photo_lights));
    s.fn<void(*)(void*,void*,void*)>("?BeginNormal@C3D_POSTEFFECT@@QEAAXPEAVC3D_TIMER@@PEAVC3D_LIGHTING@@@Z")(s.post,s.timer,s.lighting);
    if(s.environment.sky){
    s.shader(s.sky_shader,s.transitioning()?"BasicTransition":"Basic");
    if(s.transitioning()){
        void* destination=s.endpoint(s.clock.destination);
        auto tex=s.fn<void*(*)(void*,const char*)>("?TextureGet@C3D_LIGHTING@@QEAAPEAVC3DAPI_TEXTURE@@PEBD@Z")(destination,"SKY");
        if(!tex)throw std::runtime_error("Weather has no transition SKY texture");
        virtual_call<void(*)(void*,unsigned,void*)>(tex,0x70)(tex,1,s.sky_shader);
        auto parameter=virtual_call<const char*(*)(void*,const char*)>(s.sky_shader,0x50)(s.sky_shader,"SkyBoxTransition");
        s.fn<void(*)(void*,const char*,float)>("?ShaderSetFloat@C3D_MIDDLEPOINT@@QEAAXPEBDM@Z")(s.host->middlepoint(),parameter,s.clock.factor);
    }
    void* sky_texture=s.fn<void*(*)(void*,const char*)>("?TextureGet@C3D_LIGHTING@@QEAAPEAVC3DAPI_TEXTURE@@PEBD@Z")(s.lighting,"SKY");
    if(!sky_texture)throw std::runtime_error("Weather has no SKY texture");
    s.fn<void(*)(void*,const Vec3*,void*)>("?Render@C3D_SKYBOX@@QEAAXVC3DVECTOR3@@PEAVC3DAPI_TEXTURE@@@Z")(s.sky,&s.position,sky_texture);
    s.fn<void(*)(void*,void*,void*)>("?LensFlareRenderPass1@C3D_POSTEFFECT@@QEAAXPEAVC3D_LIGHTING@@PEAVC3D_TIMER@@@Z")(s.post,s.lighting,s.timer);
    }
    s.draw_terrain(s.camera);
    if(s.preset==TerrainPreset::BuildingBorder && s.environment.terrain && !s.underground_enabled && !footpath_icon)
        s.border.draw(*s.host,s.model_shader,s.node);
    const auto draw_scene_content=[&](){
        if(draw_before_structures)draw_before_structures();
        // Biased road surfaces do not write depth. Draw their ground pass first
        // so it cannot cover vehicle wheels or pedestrian feet afterward.
        s.draw_model(false,false,false,footpath_icon,instance_prefix);
        s.draw_model(false,true,false,footpath_icon,instance_prefix);
        if(!footpath_icon)s.effects.draw_model(s.model_shader,s.preview_time);
        if(!footpath_icon&&instance_prefix.empty()&&!s.citizens.empty()) {
            s.citizen_draws.clear();
            s.citizen_draws.reserve(s.citizens.size());
            for(auto& actor:s.citizens) {
                const auto pose=s.citizen_pose(actor,s.preview_time.seconds());
                s.citizen_draws.push_back({actor.clips[pose.clip_index].get(),pose.position,
                    {0,pose.heading_radians,0},pose.source_frame});
            }
            NativePreviewAnimation::draw_workers(s.model_shader,s.preview_time,s.citizen_draws);
            s.citizen_draws.clear();
        }
        if(!footpath_icon)s.draw_primitives(true);
        if(draw_content)draw_content();
    };
    if(!s.underground_enabled)draw_scene_content();
    if(render_water) {
        s.native_water.draw_surface(s.transitioning());
        if(is_building_terrain(s.preset)&&s.environment.sky)
            s.ocean_haze.draw(*s.host,s.position,s.lighting,s.water_state.level,terrain_preset_extent(s.preset)*.5f,building_ocean_extent*.5f);
    }
    if(s.flow&&s.preset==TerrainPreset::Scene&&s.environment.terrain&&!s.underground_enabled&&!footpath_icon)
        s.flow->draw(s.preview_time,s.playback.recording(),s.node,s.transitioning());
    s.fn<void(*)(void*,bool)>("?AmbientOcclusionCheckPoint@C3D_POSTEFFECT@@QEAAX_N@Z")(s.post,false);
    // The world renderer samples the sky for flares before low-altitude fog
    // and lamp glows. Above the native cloud threshold the fog runs first.
    const bool lens_before_fog = !s.underground_enabled && (s.position.y <= 720.f || !s.clouds_enabled);
    const auto lens_checkpoint=s.fn<Void>("?LensFlareCheckPoint@C3D_POSTEFFECT@@QEAAXXZ");
    if(lens_before_fog)lens_checkpoint(s.post);
    s.fn<Void>("?VolumeFogCheckPoint@C3D_POSTEFFECT@@QEAAXXZ")(s.post);
    s.fn<Void>("?SmoothParticlesCheckPoint@C3D_POSTEFFECT@@QEAAXXZ")(s.post);
    if(!lens_before_fog)lens_checkpoint(s.post);
    const auto particle_depth=[&](){
        ParticleDepth depth{};
        if(s.fn<bool(*)(void*)>("?IsDepthMapRendered@C3D_POSTEFFECT@@QEAA_NXZ")(s.post)){
            depth.texture=s.fn<void*(*)(void*)>("?GetDepthTexture@C3D_POSTEFFECT@@QEAAPEAVC3DAPI_TEXTURE@@XZ")(s.post);
            depth.width=s.width;
            depth.height=s.height;
        }
        return depth;
    };
    if(draw_particles&&!s.underground_enabled&&(!footpath_icon||include_photo_lights)){
        const bool smooth=s.fn<bool(*)(void*)>("?GetSmoothParticlesEnabled@C3D_POSTEFFECT@@QEAA_NXZ")(s.post);
        draw_particles(smooth?particle_depth():ParticleDepth{});
    }
    const bool preview_particles=draw_particles&&!s.underground_enabled&&!footpath_icon&&s.effects.has_particles();
    if(preview_particles)s.effects.draw_particles();
    // The checkpoint switches to the distortion target and resolves depth
    // even when smooth particles are disabled. EndNormal consumes that target.
    s.fn<Void>("?HeatParticlesCheckPoint@C3D_POSTEFFECT@@QEAAXXZ")(s.post);
    if(preview_particles&&s.fn<bool(*)(void*)>("?GetHeatParticlesEnabled@C3D_POSTEFFECT@@QEAA_NXZ")(s.post))
        s.effects.draw_heat_particles(s.camera,particle_depth());
    s.fn<void(*)(void*,bool)>("?EndNormal@C3D_POSTEFFECT@@QEAAX_N@Z")(s.post,false);
    if(capture_multiplier!=1.f)
        s.rendered_capture_bloom=render_capture_bloom(*s.host,s.post,capture_multiplier);
    // EndNormal leaves an offscreen target bound. Restore the native backbuffer
    // before composing the engine's tonemapped image.
    s.host->begin_frame(s.underground_enabled?0xff000000:0xff8099b3);
    if(s.underground_enabled){
        s.draw_underground_background();
        draw_scene_content();
        if(draw_particles&&!footpath_icon)draw_particles({});
        s.bind_lighting(s.lighting);
    }
    // The game composites the normal above-ground context at 22% opacity over
    // its separately rendered underground scene (SOVIET64 140482790).
    s.fn<void(*)(void*,float)>("?RenderFinal@C3D_POSTEFFECT@@QEAAXM@Z")(s.post,s.underground_enabled?underground_surface_opacity:1.f);
    // Editor guides stay legible through soil, overlapping models and night exposure.
    // Ordinary markers still take part in the scene's existing depth and HDR passes.
    if(!footpath_icon)s.draw_primitives(false);
    s.rendered_preview_fog=s.underground_enabled ? PreviewFogParameters{} : fog;
}

updater::Json TerrainScene::capture_lighting() const {
    using updater::Json;
    auto& s=*impl_;
    if (!s.host || !s.post_created || !s.rendered_preview_fog)
        throw std::logic_error("Capture lighting requires a completed frame");

    // BeginNormal always consumes the outdoor light. Underground mode additionally
    // renders its content with a second light before compositing the terrain over it.
    const auto record=[&](void* light, bool outdoor, const PreviewFogParameters& fog,
                          const std::string& from, const std::string& to, float factor) {
        auto entry=capture_weather(*s.host,light,s.visuals,from,to,factor);
        entry.set("light",capture_light(*s.host,light,outdoor,fog));
        return entry;
    };
    const auto& target=s.endpoint_files[static_cast<size_t>(s.clock.destination)];
    auto result=record(s.lighting,true,*s.rendered_preview_fog,s.loaded_weather,target,s.clock.factor);
    result.set("darkness",Json::Number(s.clock.darkness));
    result.set("worldLights",world_light_status());
    auto fade=capture_weather_fade(*s.host);
    if (!fade.is_null()) result.set("fade",std::move(fade));
    auto post=capture_post_effect(*s.host,s.post);
    s.rendered_capture_bloom.record(post);
    result.set("post",std::move(post));
    auto graphics=capture_graphics(*s.host,s.post,s.terrain,result.at("post"));
    graphics.set("terrainEffect",Json::String(s.terrain_effect_name));
    graphics.set("terrainSurfaceTechnique",s.environment.terrain ? Json::String(s.terrain_surface_technique()) : Json::Null());
    graphics.set("terrainDrawDistanceMeters",Json::Number(s.draw_distance));
    graphics.set("cameraFarClipMeters",Json::Number(s.far_clip()));
    const bool shadows=s.environment.shadows && !s.underground_enabled && s.shadows.ready();
    graphics.set("shadows",Json::Bool(shadows));
    graphics.set("shadowAtlasSize",Json::Integer(s.shadows.atlas_size()));
    graphics.set("shadowDistanceMeters",Json::Number(s.shadows.far_distance()));
    graphics.set("roadsideCascadeShadows",Json::Bool(shadows && s.roadside_cascades && s.season!=SceneSeason::Winter));
    result.set("graphics",std::move(graphics));
    if (s.underground_enabled) {
        auto underground=record(s.underground_lighting,false,{},s.underground_weather,s.underground_weather,0.f);
        underground.set("abovegroundCompositeOpacity",Json::Number(underground_surface_opacity));
        result.set("underground",std::move(underground));
    }
    return result;
}

void* TerrainScene::Impl::load_material(const std::string& material_path,const std::filesystem::path& skin_mesh){
    auto& s=*this;if(!s.host)throw std::runtime_error("Scene not initialized");
    namespace fs=std::filesystem;
    const auto material=fs::absolute(fs::u8path(material_path)).lexically_normal();
    if(!fs::is_regular_file(material))throw std::invalid_argument("Material file must exist");
    const auto key=material.generic_string()+(skin_mesh.empty()?std::string{}:"|"+skin_mesh.generic_string());
    if(auto found=s.materials.find(key);found!=s.materials.end())return found->second;
    auto prefix=s.fn<void(*)(const char*)>("?C3DPath_SetPathPrefix@@YAXPEBD@Z");
    struct Restore{decltype(prefix) fn;~Restore(){fn("media_soviet/");}} restore{prefix};
    // Feed C3D a private material copy with resolved texture references. This
    // avoids global-prefix and same-filename manager collisions, while leaving
    // the author's MTL and DDS files untouched.
    const auto& cache=s.staging_directory;
    const auto cached=cache/("material-"+std::to_string(++s.material_serial)+".mtl");
    s.material_copies.push_back(cached);
    std::ostringstream rewritten;
    if(!skin_mesh.empty()){
        // A direct citizen skin supplies diffuse only. Bind it under the mesh's
        // actual submaterial names, using the game's neutral specular and bump.
        std::ifstream mesh(skin_mesh,std::ios::binary);
        std::uint32_t count{};
        mesh.seekg(8);
        if(!mesh.read(reinterpret_cast<char*>(&count),sizeof(count))||!count||count>256)
            throw std::invalid_argument("Invalid citizen submaterial count");
        mesh.seekg(0x14);
        const auto texture=[&](const fs::path& path) {
            return material_texture_path(visuals.texture_path(path),cache,s.material_copies,s.staged_textures,native_asset_path);
        };
        const auto media=fs::current_path()/"media_soviet";
        const auto diffuse=texture(material),spec=texture(media/"blankspecular.dds"),bump=texture(media/"blankbump.dds");
        for(unsigned i=0;i<count;++i){
            std::array<char,64> name{};
            if(!mesh.read(name.data(),name.size()))throw std::invalid_argument("Truncated citizen material names");
            const auto end=std::find(name.begin(),name.end(),'\0');
            if(end==name.end()||end==name.begin()||std::any_of(name.begin(),end,[](unsigned char c){return c<=32||c=='$';}))
                throw std::invalid_argument("Citizen model needs an explicit MTL for this material name");
            rewritten<<"$SUBMATERIAL "<<name.data()<<"\n$TEXTURE 0 "<<diffuse<<"\n$TEXTURE 1 "<<spec
                <<"\n$TEXTURE 2 "<<bump<<"\n$DIFFUSECOLOR 1 1 1 1\n$SPECULARCOLOR 1 1 1 1\n"
                <<"$AMBIENTCOLOR 1 1 1 1\n$SPECULARPOWER 2\n";
        }
        rewritten<<"$END\n";
    }else{
        std::ifstream input(material);if(!input)throw std::runtime_error("Could not open viewer material");std::string line;
        while(std::getline(input,line)){
            std::istringstream row(line);std::string token;row>>token;
            if(token=="$TEXTURE"||token=="$TEXTURE_MTL"||token=="$TEXTURE_NOMIP"||token=="$TEXTURE_NOMIP_MTL"||token=="$TEXTURECUBE"){
                int slot{};std::string texture_name;if(!(row>>slot>>std::quoted(texture_name,'"','\0')))throw std::invalid_argument("Invalid material texture directive");
                auto texture_file=fs::u8path(texture_name);if(!texture_file.is_absolute()){auto local=material.parent_path()/texture_file;texture_file=fs::is_regular_file(local)?local:fs::current_path()/"media_soviet"/texture_file;}
                texture_file=visuals.texture_path(texture_file);
                if(!fs::is_regular_file(texture_file))texture_file=vehicle_pack_texture(material,fs::u8path(texture_name));
                if(texture_file.empty())throw std::invalid_argument("Material texture missing: "+texture_name);
                if(token=="$TEXTURE_MTL")token="$TEXTURE";if(token=="$TEXTURE_NOMIP_MTL")token="$TEXTURE_NOMIP";
                const auto resolved_texture=material_texture_path(texture_file,cache,s.material_copies,s.staged_textures,native_asset_path);
                rewritten<<token<<" "<<slot<<" "<<resolved_texture<<"\n";
            }else rewritten<<line<<"\n";
        }
    }
    {std::ofstream output(cached);output<<rewritten.str();if(!output)throw std::runtime_error("Could not prepare viewer material");}
    prefix("");
    const auto cached_short=bounded_asset_path(cached,cache,s.material_copies,s.staged_textures,native_asset_path,190);
    const auto material_key="ViewerModelMaterial"+std::to_string(s.material_serial);
    auto* candidate=s.fn<void*(*)(void*,const char*)>("?CreateManagedMaterial@C3D_MIDDLEPOINT@@QEAAPEAVC3D_MATERIAL@@PEBD@Z")(s.host->middlepoint(),material_key.c_str());
    if(!candidate)throw std::runtime_error("Native managed material creation failed");
    s.fn<Pair>("?Create@C3D_MATERIAL@@QEAAXPEAVC3D_MIDDLEPOINT@@@Z")(candidate,s.host->middlepoint());
    if(s.fn<int(*)(void*,const char*,int,int)>("?Load@C3D_MATERIAL@@QEAAHPEBDW4_C3DFORMAT@@H@Z")(candidate,cached_short.c_str(),0,0)!=0)throw std::runtime_error("Native material load failed");
    s.materials.emplace(key,candidate);
    return candidate;
}

void* TerrainScene::Impl::create_managed_mesh(){
    auto* mesh=fn<void*(*)(void*,const char*)>("?CreateManagedMesh@C3D_MIDDLEPOINT@@QEAAPEAVC3D_MESH@@PEBD@Z")(host->middlepoint(),("ViewerModel"+std::to_string(++model_serial)).c_str());
    if(!mesh)throw std::runtime_error("Native managed model creation failed");
    return mesh;
}
TerrainScene::Impl::ModelResource TerrainScene::Impl::load_resource(const std::string& model_path,const std::string& material_path,bool bake_mirror,void* reuse){
    auto& s=*this;if(!s.host)throw std::runtime_error("Scene not initialized");
    namespace fs=std::filesystem;
    const auto mesh=fs::absolute(fs::u8path(model_path)),material=fs::absolute(fs::u8path(material_path));
    if(!fs::is_regular_file(mesh)||!fs::is_regular_file(material))throw std::invalid_argument("Model and material files must exist");
    auto resource=s.load_bound_mesh(mesh,s.load_material(material_path),bake_mirror,reuse);
    const auto material_utf8=material.u8string();
    resource.material.assign(reinterpret_cast<const char*>(material_utf8.data()),material_utf8.size());
    return resource;
}
TerrainScene::Impl::ModelResource TerrainScene::Impl::load_bound_mesh(const std::filesystem::path& mesh,void* base_material,bool bake_mirror,void* reuse){
    auto& s=*this;
    namespace fs=std::filesystem;
    const auto& cache=s.staging_directory;
    const std::string mesh_short=bounded_asset_path(mesh,cache,s.material_copies,s.staged_textures,native_asset_path,190);
    auto prefix=s.fn<void(*)(const char*)>("?C3DPath_SetPathPrefix@@YAXPEBD@Z");
    struct Restore{decltype(prefix) fn;~Restore(){fn("media_soviet/");}} restore{prefix};
    void* candidate=reuse?reuse:create_managed_mesh();
    const auto mesh_parent=fs::path(mesh_short).parent_path().generic_string()+"/";
    prefix(mesh_parent.c_str());
    if(s.fn<int(*)(void*,const char*,void*,bool)>("?LoadFromFile@C3D_MESH@@QEAAHPEBDPEAVC3D_MIDDLEPOINT@@_N@Z")(candidate,fs::path(mesh_short).filename().string().c_str(),s.host->middlepoint(),bake_mirror)!=0)throw std::runtime_error("Native model load failed");
    s.fn<Pair>("?SetMaterial@C3D_MESH@@QEAAXPEAVC3D_MATERIAL@@@Z")(candidate,base_material);
    ModelBounds resource_bounds{};
    s.fn<void*(*)(void*,void*)>("?GetEntireMeshBoudingBox@C3D_MESH@@QEAA?AVC3DBBOX@@XZ")(candidate,&resource_bounds);
    if(!finite(resource_bounds.minimum)||!finite(resource_bounds.maximum)||resource_bounds.minimum.x>resource_bounds.maximum.x||resource_bounds.minimum.y>resource_bounds.maximum.y||resource_bounds.minimum.z>resource_bounds.maximum.z)throw std::runtime_error("Model has invalid resource_bounds");
    const auto mesh_utf8=mesh.u8string();
    return {candidate,resource_bounds,
        std::string(reinterpret_cast<const char*>(mesh_utf8.data()),mesh_utf8.size()),
        {},base_material,bake_mirror};
}
TerrainScene::Impl::ModelResource TerrainScene::Impl::transient_resource(const ModelInstanceState& state,bool bake_mirror,const std::set<void*>& reserved){
    // Keep the published mesh intact until the candidate has been accepted. A single
    // editable building alternates between two manager-owned meshes across all its edits.
    const auto same=[&](const ModelResource& item){return item.model==state.model&&item.material==state.material&&item.mirror_baked==bake_mirror;};
    if(const auto found=std::find_if(transient_resources.begin(),transient_resources.end(),same);found!=transient_resources.end())return *found;
    auto free=std::find_if(transient_resources.begin(),transient_resources.end(),[&](const ModelResource& item){return !reserved.contains(item.mesh);});
    if(free==transient_resources.end()){
        transient_resources.emplace_back();
        free=std::prev(transient_resources.end());
    }
    // Destroy releases the mesh's CPU streams and native vertex/index buffers and clears
    // LoadFromFile's loaded flag. The mesh object remains owned by the C3D mesh manager.
    if(free->mesh)fn<Void>("?Destroy@C3D_MESH@@QEAAXXZ")(free->mesh);
    else free->mesh=create_managed_mesh();
    free->model.clear();
    *free=load_resource(state.model,state.material,bake_mirror,free->mesh);
    return *free;
}
ModelBounds TerrainScene::Impl::selected_bounds(const ModelResource& resource,int part){
    if(part==-1)return resource.bounds;
    // Same loaded-node contract as c3d_nodes::ReadMeshPart. The native node
    // selector indexes every authored NMF record, including nondrawable ones.
    // Read the loaded header so native mirror baking is already reflected.
    unsigned count{};
    std::memcpy(&count,static_cast<const std::byte*>(resource.mesh)+0x44,sizeof(count));
    if(part<0||!count||count>65536||static_cast<unsigned>(part)>=count)
        throw std::invalid_argument("Model part index is outside the native node table");
    alignas(16) std::array<std::byte,0xf8> header{};
    fn<void*(*)(void*,void*,int)>("?GetNodeHeader@C3D_MESH@@QEAA?AUC3DMESH_NODE_HEADER@@H@Z")(resource.mesh,header.data(),part);
    unsigned type{};std::memcpy(&type,header.data(),sizeof(type));
    if(type!=0)throw std::invalid_argument("Model part must select drawable native geometry");
    ModelBounds selected{};
    std::memcpy(&selected.minimum,header.data()+0xcc,sizeof(selected.minimum));
    std::memcpy(&selected.maximum,header.data()+0xd8,sizeof(selected.maximum));
    if(!finite(selected.minimum)||!finite(selected.maximum)||selected.minimum.x>selected.maximum.x||
        selected.minimum.y>selected.maximum.y||selected.minimum.z>selected.maximum.z)
        throw std::runtime_error("Model part has invalid native bounds");
    return selected;
}
void TerrainScene::load_model(const std::string& model_path,const std::string& material_path,ModelShaderProfile profile){
    auto& s=*impl_;s.prepare_profile(profile);
    const auto resource=s.load_resource(model_path,material_path,profile==ModelShaderProfile::Vehicle);
    clear_running_gear();
    s.model=resource.mesh;s.bounds=resource.bounds;s.model_file=resource.model;s.material_file=resource.material;s.model_profile=profile;
    s.model_material=resource.base_material;s.definitions_dirty=s.lamps_dirty=true;
}
ModelShaderProfile TerrainScene::model_shader_profile()const noexcept{
    return impl_->motion&&impl_->motion->in_place()?ModelShaderProfile::Vehicle:impl_->model_profile;
}
ModelBounds TerrainScene::place_material_preview_model(const std::filesystem::path& path,void* material,ModelShaderProfile profile){
    auto& s=*impl_;
    if(!s.host||!material||!std::filesystem::is_regular_file(path))
        throw std::invalid_argument("Material preview requires an initialized scene, native material and NMF");
    Impl::ModelInstance instance{};
    s.prepare_profile(profile);
    instance.state.shader_profile=profile;
    instance.state.mirror_x=profile==ModelShaderProfile::Vehicle;
    instance.resource=s.load_bound_mesh(std::filesystem::absolute(path),material,instance.state.mirror_x);
    instance.bounds=instance.resource.bounds;
    const auto& bounds=instance.bounds;
    // Vehicles use the authored wheel datum and the native mirrored mesh bounds.
    // Other previews centre the mesh and rest its lowest point on the terrain.
    instance.state.id="material-preview";
    instance.state.model=instance.resource.model;
    if(profile==ModelShaderProfile::Vehicle)instance.state.position={0,preview_ground_elevation,0};
    else instance.state.position={-(bounds.minimum.x+bounds.maximum.x)*.5f,
        terrain_height(0,0)-bounds.minimum.y,-(bounds.minimum.z+bounds.maximum.z)*.5f};
    const auto position=instance.state.position;
    const ModelBounds world{add(bounds.minimum,position),add(bounds.maximum,position)};
    s.prepare_instance(instance);
    s.instances.assign(1,instance);
    s.definitions_dirty=s.lamps_dirty=true;
    return world;
}
TerrainScene::Impl::ModelResource TerrainScene::Impl::cached_resource(const std::string& model_path,const std::string& material_path,bool mirror){
    const auto key_path=[](const std::string& value){return std::filesystem::absolute(std::filesystem::u8path(value)).lexically_normal().generic_string();};
    const auto key=std::make_tuple(key_path(model_path),key_path(material_path),mirror);
    auto found=instance_resources.find(key);
    if(found==instance_resources.end())found=instance_resources.emplace(key,load_resource(model_path,material_path,mirror)).first;
    return found->second;
}
std::vector<TerrainScene::Impl::ModelResource> TerrainScene::Impl::prepare_motion(const VehicleMotion& movement){
    prepare_profile(ModelShaderProfile::Vehicle);
    std::vector<ModelResource> resources;
    movement.each_body([&](std::size_t,const MotionBody& body){
        resources.push_back(cached_resource(body.model,body.material,true));
    });
    return resources;
}
void TerrainScene::replace_model_instances(const std::vector<ModelInstanceState>& instances){
    auto& s=*impl_;if(!s.host)throw std::runtime_error("Scene not initialized");
    SceneGeometryBudget budget;
    std::set<std::string> ids;
    for(const auto& p:instances){
        budget.add_model(p.shader_profile,p.guideway_slice);
        shader_profile_name(p.shader_profile);
        const auto scale=mul(p.axis_scale,p.scale);
        if(p.id.empty()||p.id.size()>128||!ids.insert(p.id).second||!finite(p.position)||!finite(p.rotation)||!std::isfinite(p.scale)||p.scale<=0||
            p.mesh_part< -1||!finite(p.axis_scale)||p.axis_scale.x<=0||p.axis_scale.y<=0||p.axis_scale.z<=0||
            !finite(scale)||scale.x<=0||scale.y<=0||scale.z<=0)
            throw std::invalid_argument("Invalid or duplicate model instance identity or transform");
        // The native sleeper effect has no mirrored distance-clip technique.
        if(p.mirror_x&&p.shader_profile==ModelShaderProfile::Sleeper)
            throw std::invalid_argument("Sleeper shader profile does not support mirrored instances");
        const auto count=std::count_if(p.seasonal_materials.begin(),p.seasonal_materials.end(),[](const auto& value){return !value.empty();});
        if(count!=0&&count!=3)throw std::invalid_argument("Seasonal model instance requires grow, harvest and winter materials");
    }
    std::vector<Impl::ModelInstance> candidate;candidate.reserve(instances.size());
    std::set<void*> reserved;
    for(const auto& active:s.instances)if(active.state.transient_model&&active.resource.mesh)reserved.insert(active.resource.mesh);
    for(const auto& p:instances){
        s.prepare_profile(p.shader_profile);
        // These native passes use the mirrored mesh resource, including its
        // winding, while selecting the same techniques for either orientation.
        const bool bake_mirror=p.mirror_x&&(p.shader_profile==ModelShaderProfile::Vehicle||
                                            p.shader_profile==ModelShaderProfile::Roadside);
        Impl::ModelResource resource;
        if(p.transient_model){
            resource=s.transient_resource(p,bake_mirror,reserved);
            reserved.insert(resource.mesh);
        }else{
            resource=s.cached_resource(p.model,p.material,bake_mirror);
        }
        std::array<void*,3> variants{};
        for(std::size_t i=0;i<variants.size();++i)
            if(!p.seasonal_materials[i].empty())variants[i]=s.load_material(p.seasonal_materials[i]);
        candidate.push_back({p,resource,variants,s.selected_bounds(resource,p.mesh_part)});
        s.prepare_instance(candidate.back());
        if(!p.emissive_material.empty()) {
            auto& target=candidate.back();
            if(p.emissive_model.empty()||p.emissive_model==p.model)
                target.night_material=s.load_material(p.emissive_material);
            else {
                const auto night=s.cached_resource(p.emissive_model,p.emissive_material,bake_mirror);
                target.night_mesh=night.mesh;
                target.night_material=night.base_material;
            }
        }
    }
    s.instances.swap(candidate);
    s.definitions_dirty=s.lamps_dirty=true;
}
TerrainScene::Impl::FixtureMeshes TerrainScene::Impl::prepare_fixtures(const FixtureScene& scene){
    FixtureMeshes resources(scene.part_count);
    if(!scene.part_count)return resources;
    prepare_profile(ModelShaderProfile::Vehicle);
    // GetNodeHeader returns the file header only. Validate drawable LODs in
    // the NMF first, then verify the name at the loaded index in both copies.
    using Table=std::map<std::string,int>;
    std::map<std::string,Table> tables;
    const auto get=fn<void*(*)(void*,void*,int)>("?GetNodeHeader@C3D_MESH@@QEAA?AUC3DMESH_NODE_HEADER@@H@Z");
    for(const auto& f:scene.fixtures)for(const auto& part:f.parts){
        const auto [it,inserted]=tables.try_emplace(part.model);
        if(inserted){
            for(const auto& node_info:read_preview_nmf_parts(std::filesystem::u8path(part.model))){
                auto [entry,unique]=it->second.emplace(node_info.name,node_info.index);
                if(!unique)entry->second=-1;
            }
        }
        int index=-1;
        if(!part.node.empty()){
            const auto node_it=it->second.find(part.node);
            if(node_it==it->second.end()||node_it->second<0)
                throw std::invalid_argument("Missing or ambiguous drawable fixture node: "+part.node);
            index=node_it->second;
        }
        // C3D keeps the first load's mirror flag on a mesh. The cache key and
        // managed mesh name distinguish the two copies even for the same NMF.
        auto& copies=resources[part.resource];
        const auto load=[&](bool mirror){
            auto& target=copies[mirror];
            target.resource=cached_resource(part.model,part.material,mirror);
            target.node=index;
            target.bounds=selected_bounds(target.resource,index); // also bounds-checks the native selector
            if(index>=0){
                alignas(16) std::array<std::byte,0xf8> header{};
                get(target.resource.mesh,header.data(),index);
                const char* text=reinterpret_cast<const char*>(header.data()+8);
                if(std::string_view(text,std::find(text,text+64,'\0')-text)!=part.node)
                    throw std::invalid_argument("Loaded fixture node mismatch: "+part.node);
            }
        };
        load(false);
        if(f.mirrored||f.parent_fixture||!f.building.empty())load(true);
    }
    return resources;
}
void TerrainScene::set_fixture_hosts(const std::filesystem::path& mod,FixtureHostResolver resolve){
    impl_->fixture_mod=mod;
    impl_->definitions_dirty=true;
    impl_->resolve_host=std::move(resolve);
    fixture_hosts_changed();
}
void TerrainScene::fixture_hosts_changed(){impl_->lamps_dirty=true;}
void TerrainScene::replace_world_lights(FixtureScene scene){
    auto& s=*impl_;
    (void)scene.place(s.fixture_anchors({},scene),s.clock.darkness>0);
    prepare_scene_lights(std::move(scene))();
}
std::function<void()> TerrainScene::prepare_scene_lights(FixtureScene scene){
    auto meshes=impl_->prepare_fixtures(scene);
    return [this,scene=std::move(scene),meshes=std::move(meshes)]() mutable {
        auto& s=*impl_;
        s.supplied_fixtures=scene.fixtures.size();
        s.supplied_parts=scene.part_count;
        s.definitions_dirty=true;
        s.fixtures=std::move(scene);
        s.fixture_meshes=std::move(meshes);
        s.lamps_dirty=true;
    };
}
std::size_t TerrainScene::edit_world_lights(const updater::Json& request){
    auto& s=*impl_;
    if(s.definitions_dirty)s.update_lamps({});
    auto candidate=s.fixtures;
    const auto changed=candidate.edit(request);
    (void)candidate.place(s.fixture_anchors({},candidate),s.clock.darkness>0);
    s.fixtures=std::move(candidate);
    s.lamps_dirty=true;
    return changed;
}
updater::Json TerrainScene::world_light_status()const{
    auto& s=*impl_;
    if(s.lamps_dirty||s.lamps_dark!=(s.clock.darkness>0))s.update_lamps({});
    auto state=s.host->world_lights().status();
    state.set("missingBindings",updater::Json::Integer(s.fixture_frame.missing_bindings));
    state.set("buildingFixtures",updater::Json::Integer(s.fixtures.fixtures.size()-s.supplied_fixtures));
    state.set("skippedFixtures",updater::Json::Integer(s.skipped_fixtures));
    state.set("powered",updater::Json::Bool(s.fixtures.powered));
    return state;
}
std::vector<ModelInstanceState> TerrainScene::model_instances()const{
    std::vector<ModelInstanceState> result;result.reserve(impl_->instances.size());
    for(const auto& instance:impl_->instances)result.push_back(instance.state);
    return result;
}
void TerrainScene::set_flat_ground(bool enabled){
    // Compatibility for older callers. Explicit presets now own terrain shape;
    // disabling this legacy flag must not erase a selected river or coastline.
    if(enabled)set_terrain_preset(TerrainPreset::Flat);
}
void TerrainScene::clear_model_instances(){impl_->instances.clear();impl_->definitions_dirty=impl_->lamps_dirty=true;}
void TerrainScene::set_season(SceneSeason season){
    if(season!=SceneSeason::Grow&&season!=SceneSeason::Harvest&&season!=SceneSeason::Winter)
        throw std::invalid_argument("Invalid scene season");
    auto& s=*impl_;
    const bool winter=season==SceneSeason::Winter;
    const bool was_winter=s.season==SceneSeason::Winter;
    if (s.host && s.visuals.enabled() && winter!=was_winter) {
        try {
            s.apply_weather_season(winter);
        } catch (...) {
            s.apply_weather_season(was_winter);
            throw;
        }
    }
    if(s.season!=season)s.lamps_dirty=true;
    s.season=season;
}
SceneSeason TerrainScene::season()const noexcept{return impl_->season;}
void TerrainScene::bind_winter_shader_inputs(void* shader)const{impl_->bind_winter_inputs(shader);}
std::optional<ModelBounds> TerrainScene::model_instances_bounds(std::span<const std::string> ids)const{
    std::optional<ModelBounds> result;
    for(const auto& instance:impl_->instances){
        if(!ids.empty()&&std::find(ids.begin(),ids.end(),instance.state.id)==ids.end())continue;
        const auto& b=instance.bounds;
        for(int corner=0;corner<8;++corner){
            const bool node_mirrored=instance.state.mirror_x&&!instance.resource.mirror_baked;
            const auto scale=mul(instance.state.axis_scale,instance.state.scale);
            const auto p=add(instance.state.position,rotate(mul({(node_mirrored?-1.f:1.f)*(corner&1?b.maximum.x:b.minimum.x),corner&2?b.maximum.y:b.minimum.y,corner&4?b.maximum.z:b.minimum.z},scale),instance.state.rotation));
            if(!result)result=ModelBounds{p,p};
            else {result->minimum={std::min(result->minimum.x,p.x),std::min(result->minimum.y,p.y),std::min(result->minimum.z,p.z)};
                result->maximum={std::max(result->maximum.x,p.x),std::max(result->maximum.y,p.y),std::max(result->maximum.z,p.z)};}
        }
    }
    return result;
}
std::optional<SceneVector> TerrainScene::model_instance_forward(std::string_view id)const{
    const auto instance=std::find_if(impl_->instances.begin(),impl_->instances.end(),
        [&](const auto& value){return value.state.id==id;});
    if(instance==impl_->instances.end())return std::nullopt;
    return rotate({0,0,1},instance->state.rotation);
}
void TerrainScene::clear_model(){clear_running_gear();impl_->model=nullptr;impl_->model_material=nullptr;impl_->definitions_dirty=impl_->lamps_dirty=true;impl_->bounds.reset();impl_->model_file.clear();impl_->material_file.clear();impl_->model_profile=ModelShaderProfile::Generic;}
std::optional<ModelBounds> TerrainScene::model_bounds()const{
    if(impl_->motion&&impl_->motion->in_place())return impl_->motion->bounds();
    auto bounds=impl_->bounds;
    if(bounds){bounds->minimum.y+=preview_ground_elevation;bounds->maximum.y+=preview_ground_elevation;}
    return bounds;
}
std::string TerrainScene::model_path()const{
    return impl_->motion&&impl_->motion->in_place()?impl_->motion->bodies().front().model:impl_->model_file;
}
std::string TerrainScene::material_path()const{
    return impl_->motion&&impl_->motion->in_place()?impl_->motion->bodies().front().material:impl_->material_file;
}
SceneVector TerrainScene::terrain_normal(float x,float z)const{
 auto& s=*impl_;if(!s.host||!s.environment.terrain)return {0,1,0};Vec3 p{x,0,z},normal{0,1,0};
 s.fn<Vec3*(*)(void*,Vec3*,const Vec3*)>("?CollisionNormalOverPoint@C3D_TERRAIN@@QEAA?AVC3DVECTOR3@@V2@@Z")(s.terrain,&normal,&p);
 return {normal.x,normal.y,normal.z};
}
float TerrainScene::terrain_height(float x,float z)const{auto& s=*impl_;if(!s.host||!s.environment.terrain)return 0;Vec3 p{x,0,z};return s.fn<float(*)(void*,const Vec3*)>("?CollisionTerrainHeightOverPoint@C3D_TERRAIN@@QEAAMVC3DVECTOR3@@@Z")(s.terrain,&p);}
void TerrainScene::replace_primitives(const std::vector<PrimitiveState>& values){
    if(values.size()>1024)throw std::invalid_argument("Primitive limit reached");
    std::set<std::string> ids;
    for(const auto& p:values){validate_primitive(p);if(!ids.insert(p.id).second)throw std::invalid_argument("Duplicate primitive ID");}
    auto candidate=values;impl_->primitives.swap(candidate);
}
void TerrainScene::add_primitive(const PrimitiveState& p){validate_primitive(p);auto& v=impl_->primitives;if(v.size()>=1024)throw std::invalid_argument("Primitive limit reached");for(const auto& e:v)if(e.id==p.id)throw std::invalid_argument("Primitive ID already exists");v.push_back(p);}
void TerrainScene::update_primitive(const PrimitiveState& p){validate_primitive(p);for(auto& e:impl_->primitives)if(e.id==p.id){e=p;return;}throw std::invalid_argument("Primitive ID not found");}
void TerrainScene::remove_primitive(const std::string& id){auto& v=impl_->primitives;auto it=std::find_if(v.begin(),v.end(),[&](const auto& p){return p.id==id;});if(it==v.end())throw std::invalid_argument("Primitive ID not found");v.erase(it);}
std::vector<PrimitiveState> TerrainScene::primitives()const{return impl_->primitives;}
void TerrainScene::set_daylight(float value){set_time_of_day(daylight_time(value));}
float TerrainScene::daylight()const{return clock_daylight(impl_->clock);}
const NativeClockLighting& TerrainScene::clock_lighting()const noexcept{return impl_->clock;}
void TerrainScene::set_phase(GamePhase phase){
    const auto next=game_phase_lighting(phase);
    impl_->set_clock(next,native_cycle_hour(next.cycle_date),phase);
}
std::optional<GamePhase> TerrainScene::selected_phase()const noexcept{return impl_->selected_phase;}
void TerrainScene::set_time_of_day(float hour){
    const float normalized=normalize_time_of_day(hour);
    impl_->set_clock(native_clock_lighting(normalized),normalized,std::nullopt);
}
float TerrainScene::time_of_day()const noexcept{return impl_->time_hour;}
SceneVector TerrainScene::sun_direction()const{
    auto& s=*impl_;auto direction=s.clock.direction;
    // The x64 by-value vec3 return writes through the caller buffer in RDX.
    // Return native state when initialized, making IPC a genuine readback of
    // the light direction supplied to C3D's outdoor shaders.
    if(s.host&&s.lighting_created)s.fn<void(*)(void*,Vec3*)>("?GetSunDirection@C3D_LIGHTING@@QEAA?AVC3DVECTOR3@@XZ")(s.lighting,&direction);
    return direction;
}
SceneVector TerrainScene::view_ray(float x,float y,RayClipRange* clip)const{
    const auto& s=*impl_;
    if(clip)*clip={};
    if(!std::isfinite(x)||!std::isfinite(y)||x<0||y<0||x>=s.width||y>=s.height)return {};
    const float tan_y=std::tan(camera_fov_radians(s.fov)*.5f);
    const float nx=(2*x/s.width-1)*tan_y*s.width/s.height,ny=(1-2*y/s.height)*tan_y;
    Vec3 f{std::sin(s.yaw)*std::cos(s.pitch),std::sin(s.pitch),std::cos(s.yaw)*std::cos(s.pitch)},r{std::cos(s.yaw),0,-std::sin(s.yaw)},u{-std::sin(s.yaw)*std::sin(s.pitch),std::cos(s.pitch),-std::cos(s.yaw)*std::sin(s.pitch)};
    const Vec3 dir=add(f,add(mul(r,nx),mul(u,ny)));
    const float length=std::sqrt(dot(dir,dir));
    // Projection clips against planes perpendicular to the camera axis. An
    // off-centre pixel travels farther along its ray to reach the same plane.
    if(clip){
        const float near_distance=is_building_terrain(s.preset)?length:1.f;
        *clip={near_distance,near_distance*s.far_clip()};
    }
    return mul(dir,1/length);
}
PickResult TerrainScene::pick(float x,float y){
    auto& s=*impl_;PickResult result;if(!s.host||!std::isfinite(x)||!std::isfinite(y)||x<0||y<0||x>=s.width||y>=s.height)return result;
    s.update_camera();
    RayClipRange clip;
    const Vec3 dir=view_ray(x,y,&clip),end=add(s.position,mul(dir,clip.far_distance));
    float nearest=clip.far_distance;auto accept=[&](Vec3 hit,const char* kind,const std::string& id){float distance=dot(sub(hit,s.position),dir);if(distance>=clip.near_distance&&distance<nearest){nearest=distance;result={kind,id,hit};}};
    if(const auto hit=s.terrain_hit(s.position,end))accept(*hit,"terrain","");
    const auto pick_body=[&](void* mesh,const std::vector<PreviewRunningGearPose>& parts,Vec3 offset,const std::string& id){
        alignas(16) float identity[16]{1,0,0,0,0,1,0,0,0,0,1,0,0,0,0,1};int face{};
        const Vec3 start_local=sub(s.position,offset),end_local=sub(end,offset);
        const auto test=[&](int index,const float* m){
            const auto local=[m](Vec3 p){
                p=sub(p,{m[12],m[13],m[14]});
                return Vec3{dot(p,{m[0],m[1],m[2]}),dot(p,{m[4],m[5],m[6]}),dot(p,{m[8],m[9],m[10]})};
            };
            const auto a=local(start_local),b=local(end_local);
            if(s.fn<bool(*)(void*,const float*,const float*,const Vec3*,const Vec3*,int,int,bool,bool,int*)>("?CollisionDetail@C3D_MESH@@QEAA_NVC3DMATRIX@@0VC3DVECTOR3@@1HH_N2PEAH@Z")(mesh,identity,identity,&a,&b,index,0,false,false,&face)){
                Vec3 p{};s.fn<void*(*)(void*,void*)>("?GetCollisionPoint@C3D_MESH@@QEAA?AVC3DVECTOR3@@XZ")(mesh,&p);
                accept(add(offset,{p.x*m[0]+p.y*m[4]+p.z*m[8]+m[12],p.x*m[1]+p.y*m[5]+p.z*m[9]+m[13],
                    p.x*m[2]+p.y*m[6]+p.z*m[10]+m[14]}),"model",id);
            }
        };
        if(parts.empty())test(-1,identity);
        else for(const auto& pose:parts)test(pose.index,pose.local_matrix.data());
    };
    if(s.model)pick_body(s.model,s.gear.poses,{0,preview_ground_elevation,0},"model");
    if(s.motion)s.motion->each_body([&](std::size_t i,const MotionBody& body){
        pick_body(s.motion_models[i].mesh,body.transforms,{},"vehicle_"+std::to_string(i));
    });
    for(const auto& instance:s.instances){
        const auto& p=instance.state;
        if(s.motion&&p.static_vehicle)continue;
        const auto scale=mul(p.axis_scale,p.scale);
        Vec3 local_start=divide(rotate(sub(s.position,p.position),p.rotation,true),scale),local_end=divide(rotate(sub(end,p.position),p.rotation,true),scale);
        const bool node_mirrored=p.mirror_x&&!instance.resource.mirror_baked;
        if(node_mirrored){local_start.x=-local_start.x;local_end.x=-local_end.x;}
        alignas(16) const float identity[]{1,0,0,0,0,1,0,0,0,0,1,0,0,0,0,1};int face{};
        if(s.fn<bool(*)(void*,const float*,const float*,const Vec3*,const Vec3*,int,int,bool,bool,int*)>("?CollisionDetail@C3D_MESH@@QEAA_NVC3DMATRIX@@0VC3DVECTOR3@@1HH_N2PEAH@Z")(instance.resource.mesh,identity,identity,&local_start,&local_end,p.mesh_part,0,false,false,&face)){
            Vec3 hit{};s.fn<void*(*)(void*,void*)>("?GetCollisionPoint@C3D_MESH@@QEAA?AVC3DVECTOR3@@XZ")(instance.resource.mesh,&hit);
            if(node_mirrored)hit.x=-hit.x;
            accept(add(p.position,rotate(mul(hit,scale),p.rotation)),"model",p.id);
        }
    }
    // Native debug draw has no object IDs or picking. Test the exact local shape
    // with the same transform used to submit its native triangle geometry.
    for(const auto& p:s.primitives){if(!p.visible||p.color[3]==0||(!p.pickable&&!p.depth_test))continue;
        auto o=rotate(sub(s.position,p.position),p.rotation,true),d=rotate(dir,p.rotation,true);
        o={o.x/p.dimensions.x,o.y/p.dimensions.y,o.z/p.dimensions.z};d={d.x/p.dimensions.x,d.y/p.dimensions.y,d.z/p.dimensions.z};
        float t=std::numeric_limits<float>::infinity();
        if(p.type=="sphere"){float a=dot(d,d),b=dot(o,d),c=dot(o,o)-.25f,disc=b*b-a*c;if(disc>=0){t=(-b-std::sqrt(disc))/a;if(t<0)t=(-b+std::sqrt(disc))/a;}}
        else{float lo=0,hi=clip.far_distance;const float origins[]{o.x,o.y,o.z},dirs[]{d.x,d.y,d.z};for(int i=0;i<3;i++){if(std::abs(dirs[i])<1e-8f){if(std::abs(origins[i])>.5f)hi=-1;}else{float a=(-.5f-origins[i])/dirs[i],b=(.5f-origins[i])/dirs[i];if(a>b)std::swap(a,b);lo=std::max(lo,a);hi=std::min(hi,b);}}if(hi>=lo)t=lo>0?lo:hi;}
        if(t>=clip.near_distance&&t<nearest){nearest=t;const auto hit=add(s.position,mul(dir,t));if(p.pickable)result={"primitive",p.id,hit};else result={"empty","",std::nullopt,hit};}
    }return result;
}
void TerrainScene::shutdown() noexcept {
    auto& s=*impl_;
    s.capture_adapted_multiplier=1.f;
    s.rendered_capture_bloom={};
    if(!s.host)return;
    s.effects.detach();
    for(auto& actor:s.citizens)actor.clips.clear();
    s.host->world_lights().detach_terrain();
    if(s.flow)s.flow->detach();
    s.ocean_haze.shutdown();
    s.guide_depth.Reset();
    s.guide_context.Reset();
    s.shadows.shutdown();
    try{
        s.release_underground();
        if(s.post_created)s.fn<Void>("?Destroy@C3D_POSTEFFECT@@QEAAXXZ")(s.post);
        if(s.sky_created){s.fn<Void>("?Destroy@C3D_SKYBOX@@QEAAXXZ")(s.sky);s.fn<Void>("??1C3D_SKYBOX@@QEAA@XZ")(s.sky);}
        if(s.terrain_initialized)s.fn<Void>("?Destroy@C3D_TERRAIN@@QEAAXXZ")(s.terrain);
        if(s.terrain_created)s.fn<Void>("??1C3D_TERRAIN@@QEAA@XZ")(s.terrain);
        s.native_water.shutdown();
        for (auto preset : {ClockPreset::Day,ClockPreset::Sunset,ClockPreset::Night}) {
            if (s.endpoint_count == 0) break;
            void* value = s.endpoint(preset);
            s.fn<Void>("?Destroy@C3D_LIGHTING@@QEAAXXZ")(value);
            s.fn<Void>("??1C3D_LIGHTING@@QEAA@XZ")(value);
            --s.endpoint_count;
        }
        if(s.lighting_created){s.fn<Void>("?Destroy@C3D_LIGHTING@@QEAAXXZ")(s.lighting);s.fn<Void>("??1C3D_LIGHTING@@QEAA@XZ")(s.lighting);}
    }catch(...){}
    s.native_water.shutdown();
    for(auto& instance:s.instances)instance.resource.mesh=nullptr;
    s.motion_models.clear();
    s.fixture_meshes.clear();s.fixture_frame={};
    s.lamp_wires={};
    s.fixed_anchors.clear();s.building_casters.clear();s.authored_lamps.clear();
    s.instance_resources.clear();
    s.transient_resources.clear();
    s.border={};s.border_stripe={};s.border_emblem={};
    s.original_terrain_mask=nullptr;
    s.grass_shader=s.grass_diffuse=s.grass_fall=s.grass_alpha=nullptr;
    s.terrain_masks.clear();
    s.materials.clear();
    s.model=nullptr;s.endpoint_count=0;s.endpoint_files={};s.loaded_weather.clear();
    s.model_material=nullptr;s.lamps_dirty=true;
    s.model_shader=s.infrastructure_shader=s.debug_shader=s.model_noise=s.winter_snow=s.vehicle_glass=nullptr;
    s.rendered_preview_fog.reset();
    s.host=nullptr;s.post_created=s.sky_created=s.terrain_created=s.terrain_initialized=s.lighting_created=false;
}
}
