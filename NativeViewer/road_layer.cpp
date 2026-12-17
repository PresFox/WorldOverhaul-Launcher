#include "road_layer.h"
#include "capture_material.h"
#include "native_shadow.h"
#include "engine_host.h"
#include "enhanced_visuals.h"
#include "native_texture_staging.h"
#include "vehicle_trainset.h"
#include <d3d11.h>
#include <algorithm>
#include <array>
#include <atomic>
#include <fstream>
#include <iomanip>
#include <sstream>
#include <cmath>
#include <cstdlib>
#include <cstring>
#include <limits>
#include <numbers>
#include <optional>
#include <set>
#include <stdexcept>
#include <string_view>

namespace native_viewer {
ModelInstanceState road_model_instance(const RoadPreviewAccessory& accessory) {
    const auto utf8 = [](const std::filesystem::path& path) {
        const auto bytes = path.u8string();
        return std::string(bytes.begin(), bytes.end());
    };
    constexpr float radians = std::numbers::pi_v<float> / 180.f;
    ModelInstanceState instance;
    instance.id = accessory.id;
    instance.static_vehicle = accessory.static_vehicle;
    instance.guideway_slice = accessory.guideway_slice;
    instance.model = utf8(accessory.mesh_path);
    instance.material = utf8(accessory.material_path);
    for (std::size_t i = 0; i < instance.seasonal_materials.size(); ++i)
        instance.seasonal_materials[i] = utf8(accessory.seasonal_material_paths[i]);
    instance.position = {accessory.x, accessory.y, accessory.z};
    instance.rotation = {accessory.pitch_degrees * radians, accessory.yaw_degrees * radians, accessory.roll_degrees * radians};
    instance.mirror_x = accessory.mirror_x;
    instance.shader_profile = accessory.shader_profile;
    instance.scale = accessory.scale;
    instance.mesh_part = accessory.mesh_part;
    instance.axis_scale = {accessory.axis_scale[0], accessory.axis_scale[1], accessory.axis_scale[2]};
    return instance;
}

namespace {
std::atomic<unsigned long long> serial{0};
constexpr std::array default_texture_names{"", "blankspecular.dds", "blankbump.dds"};
template<class F> F slot(void* p, std::size_t offset) { return reinterpret_cast<F>((*static_cast<void***>(p))[offset/sizeof(void*)]); }
struct Vertex { std::array<float,3> position,normal,tangent,surface; };
static_assert(sizeof(Vertex)==48);

struct MaterialTexture {
    int slot;
    std::filesystem::path path;
    std::string reference;
};

struct SheetLoad {
    SheetMaterial material;
    MaterialCaptureSources sources;
    bool model_sheet{};
};

void read_sheet_setting(const std::string& token, std::istream& row, SheetMaterial& sheet) {
    constexpr std::array<std::string_view, 4> keys{
        "$DIFFUSECOLOR", "$SPECULARCOLOR", "$AMBIENTCOLOR", "$SPECULARPOWER"
    };
    const auto key = std::find(keys.begin(), keys.end(), token);
    if (key == keys.end()) return;
    const int components = token == "$SPECULARPOWER" ? 1 : 4;
    std::wstring values;
    for (int i = 0; i < components; ++i) {
        std::string number;
        if (!(row >> number)) return;
        const auto comment = number.find_first_of("#;/");
        if (comment != std::string::npos) {
            if (i + 1 < components) return;
            number.resize(comment);
        }
        char* end{};
        const double value = std::strtod(number.c_str(), &end);
        if (number.empty() || *end || !std::isfinite(value)) return;
        if (i) values.push_back(L' ');
        values.append(number.begin(), number.end());
    }
    sheet.settings[key - keys.begin()] = std::move(values);
}

std::optional<MaterialTexture> read_texture_reference(const std::string& token, std::istream& row,
    const std::filesystem::path& material, const std::filesystem::path& media, const EnhancedVisuals& visuals) {
    if (token != "$TEXTURE" && token != "$TEXTURE_MTL" && token != "$TEXTURE_NOMIP" &&
        token != "$TEXTURE_NOMIP_MTL" && token != "$TEXTURECUBE")
        return std::nullopt;
    int index;
    std::string name;
    if (!(row >> index >> std::quoted(name, '"', '\0')) || index < 0 || index >= static_cast<int>(material_texture_slots))
        throw std::invalid_argument("Invalid road texture directive");
    auto path = std::filesystem::u8path(name);
    if (path.is_absolute()) {
        path = visuals.texture_path(path);
    } else {
        const auto local = material.parent_path() / path;
        const auto native = media / path;
        const bool local_first = token.ends_with("_MTL");
        // Resolve each candidate before testing existence: a native override
        // can supply a missing stock DDS; an authored _MTL path still wins locally.
        path = visuals.texture_path(local_first ? local : native);
        if (!std::filesystem::is_regular_file(path))
            path = visuals.texture_path(local_first ? native : local);
    }
    if (!std::filesystem::is_regular_file(path))path=vehicle_pack_texture(material,std::filesystem::u8path(name));
    if (path.empty())throw std::invalid_argument("Material texture missing: " + name);
    return MaterialTexture{index, std::move(path), std::move(name)};
}
}
struct RoadLayer::Impl {
    Impl(const std::filesystem::path& directory, const EnhancedVisuals& selected)
        : staging_directory(directory), visuals(selected) {}
    EngineHost* host{};
    std::filesystem::path staging_directory;
    const EnhancedVisuals& visuals;
    std::vector<RoadPreviewLayer> layers;
    struct Resource {
        alignas(16) std::array<std::byte,0x58> buffer{};
        bool constructed{};
        void* material{};
        unsigned triangles{};
        ModelBounds bounds{};
        float bias_scale{1.f};
    };
    std::vector<std::unique_ptr<Resource>> resources;
    std::array<std::vector<std::size_t>,6> visible_layers;
    std::map<std::filesystem::path,void*> guide_materials;
    void* format{}; void* shader{}; void* empty_shadow{}; void* noise{};
    std::vector<std::filesystem::path> material_copies;
    std::map<std::filesystem::path,std::filesystem::path> staged_textures;
    std::filesystem::path media_root(){std::wstring p(32768,L'\0');auto n=GetModuleFileNameW(host->module(),p.data(),static_cast<DWORD>(p.size()));if(!n||n>=p.size())throw std::runtime_error("Cannot resolve C3D root");p.resize(n);return std::filesystem::path(p).parent_path()/"media_soviet";}
    std::string resolved_material(const std::filesystem::path& source, SheetLoad* sheet){
        const auto& directory=staging_directory;
        const auto target=directory/("road-material-"+std::to_string(++serial)+".mtl");material_copies.push_back(target);
        std::ifstream input(source);if(!input)throw std::runtime_error("Cannot read road material");
        const auto media = media_root();
        bool seen_submaterial = false;
        bool capture_submaterial = false;
        std::ostringstream output;std::string line;
        while(std::getline(input,line)){
            if (line.starts_with("\xef\xbb\xbf")) line.erase(0, 3);
            std::istringstream row(line);std::string token;row>>token;
            // Road sheets compare a single surface. Model sheets retain the
            // entire native material, while diagnostics describe slot group 0.
            if (sheet && token == "$SUBMATERIAL") {
                if (seen_submaterial && !sheet->model_sheet) { output << "$END\n"; break; }
                capture_submaterial = !seen_submaterial;
                seen_submaterial = true;
            }
            if (sheet && token == "$END") {
                if (seen_submaterial && !sheet->model_sheet) { output << line << "\n"; break; }
                capture_submaterial = false;
            }
            if (const auto reference = read_texture_reference(token, row, source, media, visuals)) {
                const auto resolved=material_texture_path(reference->path,directory,material_copies,staged_textures,native_asset_path);
                if (sheet && capture_submaterial) {
                    sheet->sources.slots[reference->slot] = {reference->path, token, reference->reference, resolved};
                    if (reference->slot < static_cast<int>(sheet->material.paths.size()))
                        sheet->material.paths[reference->slot] = reference->path;
                }
                if(token=="$TEXTURE_MTL")token="$TEXTURE";if(token=="$TEXTURE_NOMIP_MTL")token="$TEXTURE_NOMIP";output<<token<<" "<<reference->slot<<" "<<resolved<<"\n";
            } else {
                if (sheet && capture_submaterial) {
                    if (token == "$CUSTOMFLOAT" || token == "$CUSTOMVECTOR") {
                        std::string name;
                        if (row >> name) {
                            auto& names = token == "$CUSTOMFLOAT" ? sheet->sources.custom_floats : sheet->sources.custom_vectors;
                            names.insert(std::move(name));
                        }
                    } else read_sheet_setting(token, row, sheet->material);
                }
                output << line << "\n";
            }
        }
        std::ofstream file(target);file<<output.str();file.close();if(!file)throw std::runtime_error("Cannot write resolved road material");
        return bounded_asset_path(target,directory,material_copies,staged_textures,native_asset_path,190);
    }
    alignas(16) std::array<std::byte,0xc0> node{};
    template<class F> F fn(const char* name){return host->resolve<F>(name);}
    void release(std::vector<std::unique_ptr<Resource>>& values) noexcept {
        for(auto& r:values)if(r->constructed)try{
            fn<void(*)(void*)>("?Destroy@C3DAPI_D3D11_BUFFER@@UEAAXXZ")(r->buffer.data());
            fn<void(*)(void*)>("??1C3DAPI_D3D11_BUFFER@@QEAA@XZ")(r->buffer.data());
        }catch(...){}
        values.clear();
    }
    void* texture(const std::filesystem::path& path, std::string* loader_reference = nullptr){
        const auto& directory=staging_directory;
        const auto filename=bounded_asset_path(path,directory,material_copies,staged_textures,native_asset_path,190);
        if (loader_reference) *loader_reference = filename;
        // Managed resource names have a shorter fixed buffer than file paths.
        // Keep the registry key short; pass the full asset path only to Load.
        const auto key="ViewerRoadTexture"+std::to_string(++serial);
        auto t=fn<void*(*)(void*,const char*)>("?CreateManagedTexture@C3D_MIDDLEPOINT@@QEAAPEAVC3DAPI_TEXTURE@@PEBD@Z")(host->middlepoint(),key.c_str());
        if(!t)throw std::runtime_error("Cannot allocate road texture");
        const int status=slot<int(*)(void*,const char*,int,int,unsigned,unsigned)>(t,0x10)(t,filename.c_str(),0,0,1,0);
        if(status!=0&&status!=3)throw std::runtime_error("Cannot load road texture");return t;
    }
    static bool immutable_guide(const RoadPreviewLayer& layer){
        return layer.material_is_texture&&layer.id.starts_with("building-editor-");
    }
    void* make_material(const RoadPreviewLayer& layer, SheetLoad* sheet = nullptr) {
        // The building editor writes each colour/decal to its own immutable texture file.
        // A dragged guide needs a new vertex buffer but can continue using its C3D material.
        const bool immutable = immutable_guide(layer);
        if (immutable) {
            auto existing = guide_materials.find(layer.material_path);
            if (existing != guide_materials.end()) return existing->second;
        }
        auto prefix=fn<void(*)(const char*)>("?C3DPath_SetPathPrefix@@YAXPEBD@Z");
        struct Restore{decltype(prefix) f;~Restore(){f("media_soviet/");}}restore{prefix};prefix("");
        auto key="ViewerRoadMaterial"+std::to_string(++serial);
        void* material=fn<void*(*)(void*,const char*)>("?CreateManagedMaterial@C3D_MIDDLEPOINT@@QEAAPEAVC3D_MATERIAL@@PEBD@Z")(host->middlepoint(),key.c_str());
        if(!material)throw std::runtime_error("Cannot allocate road material");
        fn<void(*)(void*,void*)>("?Create@C3D_MATERIAL@@QEAAXPEAVC3D_MIDDLEPOINT@@@Z")(material,host->middlepoint());
        if(layer.material_is_texture){
            fn<void(*)(void*,const char*)>("?AddSubMaterial@C3D_MATERIAL@@QEAAXPEBD@Z")(material,"surface");
            fn<void(*)(void*,unsigned,void*)>("?TextureActivate@C3D_MATERIAL@@QEAAXIPEAVC3DAPI_TEXTURE@@@Z")(material,0,texture(visuals.texture_path(layer.material_path)));
        }else if(fn<int(*)(void*,const char*,int,int)>("?Load@C3D_MATERIAL@@QEAAHPEBDW4_C3DFORMAT@@H@Z")(material,resolved_material(layer.material_path,sheet).c_str(),0,0)!=0)throw std::runtime_error("Cannot load road material");
        if(!fn<unsigned(*)(void*)>("?GetNumSubMaterials@C3D_MATERIAL@@QEAAIXZ")(material))throw std::invalid_argument("Road material contains no submaterials");
        fn<void(*)(void*,int)>("?SelectSubMaterial@C3D_MATERIAL@@QEAAXH@Z")(material,0);
        // Model rendering owns its texture-slot behavior. A sheet must not add
        // road fallback maps to the very material it will bind to the model.
        if (sheet && sheet->model_sheet) return material;
        if(!fn<void*(*)(void*,unsigned)>("?TextureGet@C3D_MATERIAL@@QEAAPEAVC3DAPI_TEXTURE@@I@Z")(material,0))throw std::invalid_argument("Road material has no diffuse texture");
        for (unsigned index : {1u, 2u}) {
            const bool default_slot = sheet && sheet->material.paths[index].empty();
            if (!default_slot && fn<void*(*)(void*,unsigned)>("?TextureGet@C3D_MATERIAL@@QEAAPEAVC3DAPI_TEXTURE@@I@Z")(material, index)) continue;
            const auto fallback = visuals.texture_path(media_root() / default_texture_names[index]);
            auto* binding = sheet ? &sheet->sources.slots[index] : nullptr;
            fn<void(*)(void*,unsigned,void*)>("?TextureActivate@C3D_MATERIAL@@QEAAXIPEAVC3DAPI_TEXTURE@@@Z")(
                material, index, texture(fallback, binding ? &binding->loader_reference : nullptr));
            if (sheet) {
                binding->source_file = fallback;
                binding->fallback = true;
                sheet->material.paths[index] = fallback;
            }
        }
        if (immutable) guide_materials.emplace(layer.material_path, material);
        return material;
    }
    std::unique_ptr<Resource> prepare(const RoadPreviewLayer& layer, void* material){
        auto r=std::make_unique<Resource>();
        try {
            r->material=material;
            const auto& first=layer.vertices.at(layer.indices.front());
            r->bounds.minimum=r->bounds.maximum={first.x,first.y,first.z};
            auto& lo=r->bounds.minimum;
            auto& hi=r->bounds.maximum;
            std::vector<Vertex> vertices;vertices.reserve(layer.indices.size());
            // The WorldOverhaul road shader derives its normal-map axes from these UVs.
            // A half turn reverses both axes, matching Infrastructure's baked slot-2 R/G inversion.
            for(auto index:layer.indices){const auto& v=layer.vertices.at(index);float u=layer.native_uv?v.u:v.v,w=layer.native_uv?v.v:v.u;
                lo={std::min(lo.x,v.x),std::min(lo.y,v.y),std::min(lo.z,v.z)};
                hi={std::max(hi.x,v.x),std::max(hi.y,v.y),std::max(hi.z,v.z)};
                if(layer.shader_profile==SurfaceShaderProfile::Wire)
                    r->bias_scale=std::max({r->bias_scale,std::abs(v.normal_x),std::abs(v.normal_y),std::abs(v.normal_z)});
                if(layer.texture_rotation_degrees==90){const float old=u;u=w;w=1-old;}
                else if(layer.texture_rotation_degrees==180){u=1-u;w=1-w;}
                else if(layer.texture_rotation_degrees==270){const float old=u;u=1-w;w=old;}
                vertices.push_back({{v.x,v.y,v.z},{v.normal_x,v.normal_y,v.normal_z},{v.tangent_x,v.tangent_y,v.tangent_z},{u,w,v.alpha}});
            }
            fn<void*(*)(void*)>("??0C3DAPI_D3D11_BUFFER@@QEAA@XZ")(r->buffer.data());r->constructed=true;
            slot<void(*)(void*,int,int,int)>(r->buffer.data(),0)(r->buffer.data(),1,static_cast<int>(vertices.size()*sizeof(Vertex)),0x65);
            void* mapped{};slot<void(*)(void*,void**)>(r->buffer.data(),8)(r->buffer.data(),&mapped);
            if(!mapped)throw std::runtime_error("Cannot map road vertex buffer");
            std::memcpy(mapped,vertices.data(),vertices.size()*sizeof(Vertex));slot<void(*)(void*)>(r->buffer.data(),16)(r->buffer.data());
            r->triangles=static_cast<unsigned>(vertices.size()/3);return r;
        }catch(...){std::vector<std::unique_ptr<Resource>> failed;failed.push_back(std::move(r));release(failed);throw;}
    }
    // Track pieces share the same small set of materials. Scope this cache to
    // one upload. Sheet overrides and immutable editor guides keep their owners.
    std::vector<std::unique_ptr<Resource>> prepare_layers(const std::vector<RoadPreviewLayer>& input,
            const std::map<std::filesystem::path,void*>& loaded){
        std::map<std::pair<std::filesystem::path,bool>,void*> materials;
        std::vector<std::unique_ptr<Resource>> result;
        result.reserve(input.size());
        try {
            for(const auto& layer:input){
                const auto found=loaded.find(layer.material_path);
                void* material=found!=loaded.end()?found->second:nullptr;
                if(!material&&immutable_guide(layer))material=make_material(layer);
                if(!material){
                    auto& shared=materials[{layer.material_path,layer.material_is_texture}];
                    if(!shared)shared=make_material(layer);
                    material=shared;
                }
                result.push_back(prepare(layer,material));
            }
        }catch(...){release(result);throw;}
        return result;
    }
};
RoadLayer::RoadLayer(const std::filesystem::path& staging_directory, const EnhancedVisuals& visuals)
    : impl_(std::make_unique<Impl>(staging_directory, visuals)) {}
RoadLayer::~RoadLayer(){shutdown();}
void* RoadLayer::load_sheet_line(const std::filesystem::path& texture) {
    if (!impl_->host) throw std::logic_error("Road layer must be initialized to load a marking");
    RoadPreviewLayer source;
    source.material_path = texture;
    source.material_is_texture = true;
    return impl_->make_material(source);
}
SheetMaterial RoadLayer::load_sheet_material(const std::filesystem::path& material, bool model_sheet) {
    // C3D can create a material and texture handle even when decoding failed.
    // A batch capture must report that failure before publishing the sheet.
    auto& s = *impl_;
    if (!s.host) throw std::logic_error("Road layer must be initialized to load a material");
    RoadPreviewLayer source;
    source.material_path = material;
    SheetLoad sheet;
    sheet.model_sheet = model_sheet;
    auto& result = sheet.material;
    result.native = s.make_material(source, &sheet);
    const auto get_texture = s.fn<void*(*)(void*, unsigned)>("?TextureGet@C3D_MATERIAL@@QEAAPEAVC3DAPI_TEXTURE@@I@Z");
    const auto get_resource = s.fn<ID3D11Resource*(*)(void*)>("?GetTextureResource@C3DAPI_D3D11_TEXTURE@@QEAAPEAUID3D11Resource@@XZ");
    constexpr std::array names{"diffuse", "specular", "normal"};
    for (unsigned i = 0; i < result.textures.size(); ++i) {
        if (model_sheet && result.paths[i].empty()) continue;
        auto* texture = get_texture(result.native, i);
        auto* resource = texture ? get_resource(texture) : nullptr;
        D3D11_RESOURCE_DIMENSION dimension{};
        if (resource) resource->GetType(&dimension);
        if (dimension != D3D11_RESOURCE_DIMENSION_TEXTURE2D)
            throw std::invalid_argument(std::string(model_sheet ? "Model " : "Road ") + names[i] + " map is not a loaded 2D texture");
        result.textures[i] = static_cast<ID3D11Texture2D*>(resource);
    }
    result.material_data = capture_material(*s.host, result.native, material, sheet.sources);
    return std::move(sheet.material);
}
void RoadLayer::initialize(EngineHost& host){
    auto& s=*impl_;if(s.host)throw std::runtime_error("Road layer already initialized");s.host=&host;
    try{
        s.shader=host.create_shader("world_overhaul_road.ini");
        s.format=s.fn<void*(*)(void*,const char*)>("?CreateManagedVertexFormat@C3D_MIDDLEPOINT@@QEAAPEAVC3DAPI_VERTFORMAT@@PEBD@Z")(host.middlepoint(),("ViewerRoad"+std::to_string(++serial)).c_str());
        if(!s.format)throw std::runtime_error("Cannot allocate road vertex format");
        s.fn<void(*)(void*,short,short)>("?CreateStart@C3DAPI_VERTFORMAT@@QEAAXFF@Z")(s.format,1,5);
        for(int purpose:{0,3,6,5})s.fn<void(*)(void*,short,int,int,unsigned char)>("?CreateAdd@C3DAPI_VERTFORMAT@@QEAAXFW4_C3DVERTFORMAT_TYPE@@W4_C3DVERTFORMAT_PURPOSE@@E@Z")(s.format,0,2,purpose,0);
        slot<void(*)(void*)>(s.format,0)(s.format);
        s.empty_shadow=s.fn<void*(*)(void*,const char*)>("?CreateManagedTexture@C3D_MIDDLEPOINT@@QEAAPEAVC3DAPI_TEXTURE@@PEBD@Z")(host.middlepoint(),("ViewerRoadShadow"+std::to_string(++serial)).c_str());const float depth=1;
        if(!s.empty_shadow||s.fn<int(*)(void*,unsigned,unsigned,int,const void*)>("?CreateFromData@C3DAPI_D3D11_TEXTURE@@UEAAHIIW4_C3DFORMAT@@PEAE@Z")(s.empty_shadow,1,1,121,&depth)!=0)throw std::runtime_error("Cannot create road empty shadow");
        {
            auto prefix=s.fn<void(*)(const char*)>("?C3DPath_SetPathPrefix@@YAXPEBD@Z");
            struct RestorePrefix { decltype(prefix) restore; ~RestorePrefix(){restore("media_soviet/");} } restore{prefix};
            prefix("");s.noise=s.texture(s.visuals.texture_path(s.media_root()/"noise.dds"));
        }
        s.fn<void*(*)(void*)>("??0C3D_NODE@@QEAA@XZ")(s.node.data());const SceneVector zero{},one{1,1,1};
        s.fn<void(*)(void*,const SceneVector*,const SceneVector*,const SceneVector*)>("?CreateFromPositionRotationScale@C3D_NODE@@QEAAXVC3DVECTOR3@@00@Z")(s.node.data(),&zero,&zero,&one);
        s.resources=s.prepare_layers(s.layers,{});
    }catch(...){shutdown();throw;}
}
void RoadLayer::shutdown() noexcept {auto& s=*impl_;if(s.host)s.release(s.resources);s.host=nullptr;s.format=s.shader=s.empty_shadow=s.noise=nullptr;for(const auto& p:s.material_copies){std::error_code ec;std::filesystem::remove(p,ec);}s.material_copies.clear();s.staged_textures.clear();s.guide_materials.clear();}
void RoadLayer::replace(const std::vector<RoadPreviewLayer>& layers,
                        const std::map<std::filesystem::path, void*>& loaded_materials){
    std::set<std::string> ids;std::size_t total{};
    for(const auto& l:layers){
        (void)surface_shader_policy(l.shader_profile);
        if(!l.material_path.is_absolute() || !std::filesystem::is_regular_file(
            l.material_is_texture ? impl_->visuals.texture_path(l.material_path) : l.material_path))
            throw std::invalid_argument("Surface material must be an existing absolute path");
        total+=l.indices.size();if(l.id.empty()||!ids.insert(l.id).second||l.indices.empty()||l.indices.size()%3||total>3000000||l.texture_rotation_degrees%90||l.texture_rotation_degrees>270)throw std::invalid_argument("Invalid road layer geometry or identity");
        for(auto i:l.indices)if(i>=l.vertices.size())throw std::invalid_argument("Road index out of bounds");
        for(auto v:l.vertices){
            for(float f:{v.x,v.y,v.z,v.u,v.v,v.tangent_x,v.tangent_z,v.normal_x,v.normal_y,v.normal_z,v.tangent_y,v.alpha})if(!std::isfinite(f))throw std::invalid_argument("Non-finite surface vertex");
            if(v.alpha<0||v.alpha>1)throw std::invalid_argument("Surface vertex alpha must be between zero and one");
        }
    }
    auto copy=layers;auto& s=*impl_;std::vector<std::unique_ptr<Impl::Resource>> prepared;
    if(s.host)prepared=s.prepare_layers(layers,loaded_materials);
    if(s.host)s.release(s.resources);s.resources=std::move(prepared);s.layers=std::move(copy);
}
void RoadLayer::clear(){replace({});}
const std::vector<RoadPreviewLayer>& RoadLayer::layers()const noexcept{return impl_->layers;}
void RoadLayer::draw(NativeShadow* shadows,TerrainScene* scene){draw_early(shadows,scene);draw_late(shadows,scene);}
void RoadLayer::draw_early(NativeShadow* shadows,TerrainScene* scene){draw_pass(true,shadows,scene);}
void RoadLayer::draw_late(NativeShadow* shadows,TerrainScene* scene){draw_pass(false,shadows,scene);}
void RoadLayer::draw_pass(bool before_structures,NativeShadow* shadows,TerrainScene* scene){
    auto& s=*impl_;if(!s.host||s.resources.empty())return;
    auto mp=s.host->middlepoint();
    const bool winter=scene&&scene->season()==SceneSeason::Winter;
    auto* camera=scene?scene->native_camera():nullptr;
    // C3D_CAMERA::FrustumBox returns zero only for a fully disjoint C3DBBOX.
    static_assert(sizeof(ModelBounds)==6*sizeof(float));
    const auto test_box=camera?s.fn<int(*)(void*,const ModelBounds*)>("?FrustumBox@C3D_CAMERA@@QEAAHPEBVC3DBBOX@@@Z"):nullptr;
    // The road shader moves vertices vertically (wires along their normals)
    // by projected depth / DistanceYOffset. Cover even the far plane bias.
    const float max_bias=camera?scene->far_clip()/10400.f+.1f:0.f;
    const bool moving=scene&&scene->has_vehicle_motion();
    // Stable input order inside each native pass preserves layered road paint.
    // Biased roads precede structural meshes; bridge decks/ballast follow them.
    for(auto& list:s.visible_layers)list.clear();
    for(std::size_t i=0;i<s.resources.size();++i){
        const auto& layer=s.layers[i];
        const auto policy=surface_shader_policy(layer.shader_profile);
        if(policy.before_structures!=before_structures||(moving&&layer.id.starts_with("road_direction_lane_")))continue;
        if(test_box){
            const auto& r=*s.resources[i];
            const auto& lo=r.bounds.minimum;
            const auto& hi=r.bounds.maximum;
            const float pad=max_bias*r.bias_scale;
            const ModelBounds box{{lo.x-pad,lo.y-pad,lo.z-pad},{hi.x+pad,hi.y+pad,hi.z+pad}};
            if(!test_box(camera,&box))continue;
        }
        s.visible_layers[policy.order].push_back(i);
    }
    const auto use_buffer=s.fn<void(*)(void*,unsigned,unsigned,int)>("?UseForRendering@C3DAPI_D3D11_BUFFER@@UEAAXIIH@Z");
    const auto use_material=s.fn<void(*)(void*,void*,bool,bool,int,float)>("?UseThisMaterial@C3D_MATERIAL@@QEAAXPEAVC3DAPI_SHADERS@@_N1HM@Z");
    const auto draw_triangles=s.fn<void(*)(void*,int,unsigned,unsigned,int)>("?DrawPrimitive@C3DAPI_D3D11_DEVICE@@UEAAXW4_C3D_PRIMITIVE_TYPE@@IIH@Z");
    for(const auto& visible:s.visible_layers){
    if(visible.empty())continue;
    const auto profile=s.layers[visible.front()].shader_profile;const auto policy=surface_shader_policy(profile);
    s.fn<void(*)(void*,void*,const char*)>("?RenderingSetShaderPair@C3D_MIDDLEPOINT@@QEAAXPEAVC3DAPI_SHADERS@@PEBD@Z")(mp,s.shader,surface_shader_technique(profile,winter));
    s.fn<void(*)(void*)>("?RenderingSetLightingConstants@C3D_MIDDLEPOINT@@QEAAXXZ")(mp);
    for(unsigned texture_slot:{3u,4u})slot<void(*)(void*,unsigned,void*)>(s.empty_shadow,0x70)(s.empty_shadow,texture_slot,s.shader);
    slot<void(*)(void*,unsigned,void*)>(s.noise,0x70)(s.noise,5,s.shader);
    auto handle=[&](const char* name){return slot<const char*(*)(void*,const char*)>(s.shader,0x50)(s.shader,name);};
    auto set_float=[&](const char* name,float value){s.fn<void(*)(void*,const char*,float)>("?ShaderSetFloat@C3D_MIDDLEPOINT@@QEAAXPEBDM@Z")(mp,handle(name),value);};
    set_float("ShadowMapSize",1);set_float("ShadowOffStart",0);set_float("ShadowOffEnd",1);set_float("ShadowZBias",0);
    // Native 14058ACE0 uses 10,400 for normal-directed wire bias; 140588E60
    // restores that value for BumpFences after the other 25,000 surface passes.
    set_float("DistanceYOffset",profile==SurfaceShaderProfile::Wire||profile==SurfaceShaderProfile::Fence?10400.f:25000.f);
    set_float("DistanceClipStart",policy.clip_start);set_float("DistanceClipEnd",policy.clip_end);set_float("g_fRainAmount",0);set_float("g_fSnowAmount",0);
    if(winter&&(profile==SurfaceShaderProfile::Road||profile==SurfaceShaderProfile::BridgeDeck||profile==SurfaceShaderProfile::RailBallast))scene->bind_winter_shader_inputs(s.shader);
    float matrices[4][16]{};for(auto& matrix:matrices)matrix[15]=1;const float distances[]{1000,2000,3000,4000};
    s.fn<void(*)(void*,const char*,const float*,unsigned)>("?ShaderSetMatrixArray@C3D_MIDDLEPOINT@@QEAAXPEBDPEBVC3DMATRIX@@I@Z")(mp,handle("ShadowProjMatrixCascades"),matrices[0],4);
    s.fn<void(*)(void*,const char*,const float*)>("?ShaderSetMatrix@C3D_MIDDLEPOINT@@QEAAXPEBDPEBVC3DMATRIX@@@Z")(mp,handle("PlayerShadowProjMatrix"),matrices[0]);
    s.fn<void(*)(void*,const char*,const float*,unsigned)>("?ShaderSetFloatArray@C3D_MIDDLEPOINT@@QEAAXPEBDPEBMI@Z")(mp,handle("ShadowCascadesDistances"),distances,4);
    if(shadows&&shadows->ready())shadows->bind_receiver(s.shader,3,.1f);
        s.fn<void(*)(void*,void*,bool,bool,bool,float)>("?RenderingSetNode@C3D_MIDDLEPOINT@@QEAAXPEAVC3D_NODE@@_N11M@Z")(mp,s.node.data(),true,false,false,0);
    s.fn<void(*)(void*,int)>("?UseThisVertexFormat@C3DAPI_D3D11_VERTFORMAT@@UEAAXH@Z")(s.format,-1);
    auto passes=slot<unsigned(*)(void*)>(s.shader,0x30)(s.shader);
    for(unsigned p=0;p<passes;++p){slot<void(*)(void*,unsigned,int)>(s.shader,0x40)(s.shader,p,-1);
        for(const auto i:visible){
            const auto& r=s.resources[i];
            use_buffer(r->buffer.data(),0,sizeof(Vertex),-1);
            use_material(r->material,s.shader,true,false,0,-1);
            // Native road draw 14058ACE0 calls ShaderUploadChanges (+0x28) before draw.
            slot<void(*)(void*,int)>(s.shader,0x28)(s.shader,-1);
            draw_triangles(*static_cast<void**>(mp),1,0,r->triangles,-1);
        }slot<void(*)(void*)>(s.shader,0x48)(s.shader);
    }slot<void(*)(void*)>(s.shader,0x38)(s.shader);
    }
}
PickResult RoadLayer::pick(SceneVector origin,SceneVector direction,RayClipRange clip)const{
    auto sub=[](SceneVector a,SceneVector b){return SceneVector{a.x-b.x,a.y-b.y,a.z-b.z};};
    auto cross=[](SceneVector a,SceneVector b){return SceneVector{a.y*b.z-a.z*b.y,a.z*b.x-a.x*b.z,a.x*b.y-a.y*b.x};};
    auto dot=[](SceneVector a,SceneVector b){return a.x*b.x+a.y*b.y+a.z*b.z;};
    PickResult result;float nearest=clip.far_distance;
    for(const auto& l:impl_->layers)for(std::size_t i=0;i<l.indices.size();i+=3){
        auto point=[&](unsigned index){auto v=l.vertices[index];return SceneVector{v.x,v.y,v.z};};
        const auto a=point(l.indices[i]),e1=sub(point(l.indices[i+1]),a),e2=sub(point(l.indices[i+2]),a),p=cross(direction,e2);float det=dot(e1,p);if(std::abs(det)<1e-7f)continue;
        const auto t=sub(origin,a);float u=dot(t,p)/det;if(u<0||u>1)continue;auto q=cross(t,e1);float v=dot(direction,q)/det;if(v<0||u+v>1)continue;
        float distance=dot(e2,q)/det;if(distance>=clip.near_distance&&distance<nearest){nearest=distance;result={"road",l.id,SceneVector{origin.x+direction.x*distance,origin.y+direction.y*distance,origin.z+direction.z*distance}};}
    }return result;
}
}
