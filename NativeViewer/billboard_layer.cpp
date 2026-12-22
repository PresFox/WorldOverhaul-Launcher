#include "billboard_layer.h"
#include "engine_host.h"
#include "world_light_renderer.h"
#include "builder/core/builder_constants.h"
#include "registry/infrastructure_registry.h"
#include <algorithm>
#include <chrono>
#include <cmath>
#include <cstdint>
#include <filesystem>
#include <map>
#include <ratio>
#include <set>
#include <stdexcept>

namespace native_viewer {
namespace {
using Vec=SceneVector;
using Matrix=std::array<float,16>;
// Native lamp heads and ground pools are drawn individually. A scene can
// contain thousands of them without consuming the caller's sprite slots.
constexpr std::size_t billboard_limit=1024,lamp_limit=16384;
void check_capacity(std::size_t total,std::size_t lamp_effects) {
 if(total-lamp_effects>billboard_limit)throw std::invalid_argument("Billboard limit reached");
 if(lamp_effects>lamp_limit)throw std::invalid_argument("Scene exceeds 16384 lamp glows and ground pools");
}
float dot(Vec a,Vec b){return a.x*b.x+a.y*b.y+a.z*b.z;}
Vec sub(Vec a,Vec b){return {a.x-b.x,a.y-b.y,a.z-b.z};}
Vec vector_add(Vec a,Vec b){return {a.x+b.x,a.y+b.y,a.z+b.z};}
Vec mul(Vec a,float b){return {a.x*b,a.y*b,a.z*b};}
bool valid(Vec a){return std::isfinite(a.x)&&std::isfinite(a.y)&&std::isfinite(a.z)&&std::abs(a.x)<=1000000&&std::abs(a.y)<=1000000&&std::abs(a.z)<=1000000;}
void validate(const BillboardState& b){
 if(b.id.empty()||b.id.size()>128||(b.texture.empty()&&b.style==BillboardStyle::Sprite)||!valid(b.position)||!std::isfinite(b.width)||!std::isfinite(b.height)||b.width<=0||b.height<=0||b.width>100000||b.height>100000)throw std::invalid_argument("Invalid billboard identity, texture or geometry");
 if(b.style!=BillboardStyle::Sprite&&b.style!=BillboardStyle::LampGlow&&b.style!=BillboardStyle::GroundLight&&b.style!=BillboardStyle::SignalGlow&&b.style!=BillboardStyle::VehicleGroundLight)throw std::invalid_argument("Unknown billboard style");
 if((b.style==BillboardStyle::SignalGlow||b.style==BillboardStyle::VehicleGroundLight)&&(b.texture.empty()||!valid(b.forward)||b.forward.x*b.forward.x+b.forward.z*b.forward.z<1e-8f))throw std::invalid_argument("Oriented light requires a texture and horizontal direction");
 if(!std::isfinite(b.strength)||b.strength<0||b.strength>100000)throw std::invalid_argument("Invalid billboard strength");
 if(b.style!=BillboardStyle::Sprite&&!b.depth_test)throw std::invalid_argument("Light effects require native depth testing");
 if(b.flash_phase< -1||b.flash_phase>1||(b.flash_phase>=0&&b.style!=BillboardStyle::SignalGlow))
  throw std::invalid_argument("Flashing signal lights require phase 0 or 1");
 for(float c:b.color)if(!std::isfinite(c)||c<0||c>1)throw std::invalid_argument("Billboard color must be within 0..1");
}
template<class F>F slot(void* p,std::size_t bytes){return reinterpret_cast<F>((*static_cast<void***>(p))[bytes/sizeof(void*)]);}
}
struct BillboardLayer::Impl {
 EngineHost* host{};
 // Native copy operator copies 0x10710 bytes; initialized flag is at0x10708.
 alignas(16) std::array<std::byte,0x10710> native{};
 alignas(16) std::array<std::byte,0xc0> identity_node{};
 bool initialized{};
 void* shader{};
 std::vector<BillboardState> states;
 std::map<std::string,void*> textures;
 unsigned serial{};
 std::function<float(float,float)> ground_height;
 std::function<Vec(float,float)> ground_normal;
 float road_pool_radius_factor{}, road_pool_lift{};
 void set_road_pool_constants(const std::filesystem::path& file) {
  namespace constants = wo_infrastructure::builder::builder_core::constants;
  namespace registry = wo_infrastructure::registry;
  auto values = constants::Defaults();
  if (!file.empty()) {
   std::vector<registry::RegistryIssue> issues;
   for (const auto& entry : registry::ReadBuilderConstantOverrides(file, issues)) {
    if (entry.key == L"ROAD_GROUND_LIGHT_RADIUS_FACTOR") values.Set(constants::Key::ROAD_GROUND_LIGHT_RADIUS_FACTOR, entry.value);
    if (entry.key == L"ROAD_GROUND_LIGHT_LIFT") values.Set(constants::Key::ROAD_GROUND_LIGHT_LIFT, entry.value);
   }
  }
  road_pool_radius_factor = static_cast<float>(values.Get(constants::Key::ROAD_GROUND_LIGHT_RADIUS_FACTOR).value());
  road_pool_lift = static_cast<float>(values.Get(constants::Key::ROAD_GROUND_LIGHT_LIFT).value());
 }

 void create_road_pool_node(void* node, const BillboardState& lamp) const {
  Vec position = lamp.position;
  Vec up{0,1,0};
  const float terrain_y = ground_height(position.x, position.z);
  if (terrain_y >= position.y) {
   position.y = terrain_y;
   up = ground_normal(position.x, position.z);
   const float length = std::sqrt(dot(up,up));
   if (!(length > 0.f) || !(up.y > 0.f)) throw std::runtime_error("Invalid terrain normal below streetlight");
   up = mul(up,1.f/length);
  }
  position.y += road_pool_lift;
  Vec angles{};
  fn<void(*)(Vec*,const Vec*)>("?C3DVec3GetRotationXY@@YAXPEAVC3DVECTOR3@@PEBV1@@Z")(&angles,&up);
  const float footprint = lamp.width * .5f * road_pool_radius_factor;
  const Vec scale{footprint,footprint,footprint};
  fn<void(*)(void*,const Vec*,const Vec*,const Vec*)>("?CreateFromPositionRotationScale@C3D_NODE@@QEAAXVC3DVECTOR3@@00@Z")(node,&position,&angles,&scale);
 }
 std::string ground_texture_path()const{
  std::wstring path(32768,L'\0');auto n=GetModuleFileNameW(host->module(),path.data(),static_cast<DWORD>(path.size()));
  if(!n||n>=path.size())throw std::runtime_error("Cannot resolve native ground-light texture");path.resize(n);
  return (std::filesystem::path(path).parent_path()/"media_soviet"/"lamp_decal.dds").generic_string();
 }
 void prepare(const BillboardState& b){if(!b.texture.empty())texture(b.texture);else if(b.style==BillboardStyle::GroundLight)texture(ground_texture_path());}

 template<class F>F fn(const char* n)const{return host->resolve<F>(n);}
 Matrix camera_matrix(void* camera)const{
  Matrix m{};fn<void*(*)(void*,void*)>("?GetBillBoardMatrix@C3D_CAMERA@@QEAA?AVC3DMATRIX@@XZ")(camera,m.data());return m;
 }
 void* texture(const std::string& filename){
  namespace fs=std::filesystem;
  const auto path=fs::absolute(fs::u8path(filename));
  if(!fs::is_regular_file(path))throw std::invalid_argument("Billboard texture does not exist");
  auto key=path.lexically_normal().generic_string();if(auto it=textures.find(key);it!=textures.end())return it->second;
  std::wstring short_name(32768,L'\0');const auto n=GetShortPathNameW(path.c_str(),short_name.data(),static_cast<DWORD>(short_name.size()));
  if(n&&n<short_name.size())short_name.resize(n);else short_name=path.wstring();
  const auto native_path=fs::path(short_name).generic_string();if(native_path.size()>190)throw std::invalid_argument("Billboard texture path exceeds native capacity");
  auto* result=fn<void*(*)(void*,const char*)>("?CreateManagedTexture@C3D_MIDDLEPOINT@@QEAAPEAVC3DAPI_TEXTURE@@PEBD@Z")(host->middlepoint(),("ViewerBillboard"+std::to_string(++serial)).c_str());
  if(!result)throw std::runtime_error("Could not allocate billboard texture");
  auto prefix=fn<void(*)(const char*)>("?C3DPath_SetPathPrefix@@YAXPEBD@Z");
  struct Restore {decltype(prefix) f;~Restore(){f("media_soviet/");}} restore{prefix};prefix("");
  int status=slot<int(*)(void*,const char*,int,int,unsigned,unsigned)>(result,0x10)(result,native_path.c_str(),0,0,1,0);
  if(status!=0&&status!=3)throw std::runtime_error("Could not load billboard texture");
  textures.emplace(key,result);return result;
 }
};
BillboardLayer::BillboardLayer():impl_(std::make_unique<Impl>()){}
BillboardLayer::~BillboardLayer(){shutdown();}
void BillboardLayer::initialize(EngineHost& host,const std::filesystem::path& builder_constants){
 auto& s=*impl_;if(s.host)throw std::runtime_error("Billboard layer already initialized");s.host=&host;s.native={};s.identity_node={};
 try{
  s.set_road_pool_constants(builder_constants);
  s.fn<void*(*)(void*)>("??0C3D_BILLBOARD@@QEAA@XZ")(s.native.data());
  s.fn<void(*)(void*,void*)>("?Initialize@C3D_BILLBOARD@@QEAAXPEAVC3D_MIDDLEPOINT@@@Z")(s.native.data(),host.middlepoint());s.initialized=true;
  s.shader=host.create_shader("default_particles.ini");
  s.fn<void*(*)(void*)>("??0C3D_NODE@@QEAA@XZ")(s.identity_node.data());const Vec zero{},one{1,1,1};
  s.fn<void(*)(void*,const Vec*,const Vec*,const Vec*)>("?CreateFromPositionRotationScale@C3D_NODE@@QEAAXVC3DVECTOR3@@00@Z")(s.identity_node.data(),&zero,&zero,&one);
  for(const auto& state:s.states)s.prepare(state);
 }catch(...){shutdown();throw;}
}
void BillboardLayer::set_ground_queries(std::function<float(float,float)> height,std::function<Vec(float,float)> normal){impl_->ground_height=std::move(height);impl_->ground_normal=std::move(normal);}
void BillboardLayer::shutdown()noexcept{
 auto& s=*impl_;if(!s.host)return;
 try{if(s.initialized){s.fn<void(*)(void*)>("?Destroy@C3D_BILLBOARD@@QEAAXXZ")(s.native.data());s.fn<void(*)(void*)>("??1C3D_BILLBOARD@@QEAA@XZ")(s.native.data());}}catch(...){}
 s.initialized=false;s.host=nullptr;s.shader=nullptr;s.textures.clear();
}
void BillboardLayer::replace(const std::vector<BillboardState>& values){
 check_capacity(values.size(),std::ranges::count_if(values,&BillboardState::managed_lamp));
 std::set<std::string> ids;
 for(const auto& b:values){validate(b);if(!ids.insert(b.id).second)throw std::invalid_argument("Duplicate billboard ID");}
 auto candidate=values;auto& s=*impl_;if(s.host)for(const auto& b:candidate)s.prepare(b);
 s.states.swap(candidate);
}
void BillboardLayer::add(const BillboardState& b){
 validate(b);auto& s=*impl_;
 check_capacity(s.states.size()+1,std::ranges::count_if(s.states,&BillboardState::managed_lamp)+b.managed_lamp());
 for(const auto& e:s.states)if(e.id==b.id)throw std::invalid_argument("Billboard ID already exists");
 if(s.host)s.prepare(b);s.states.push_back(b);
}
void BillboardLayer::update(const BillboardState& b){
 validate(b);auto& s=*impl_;auto it=std::find_if(s.states.begin(),s.states.end(),[&](const auto& e){return e.id==b.id;});if(it==s.states.end())throw std::invalid_argument("Billboard ID not found");
 if(it->managed_lamp()!=b.managed_lamp())
  check_capacity(s.states.size(),std::ranges::count_if(s.states,&BillboardState::managed_lamp)+b.managed_lamp()-it->managed_lamp());
 if(s.host)s.prepare(b);*it=b;
}
void BillboardLayer::remove(const std::string& id){auto& states=impl_->states;auto it=std::find_if(states.begin(),states.end(),[&](const auto& e){return e.id==id;});if(it==states.end())throw std::invalid_argument("Billboard ID not found");states.erase(it);}
std::vector<BillboardState> BillboardLayer::entries()const{return impl_->states;}
void BillboardLayer::draw_grass(std::span<const std::array<float,4>> clumps) {
    auto& s=*impl_;
    if(!s.initialized||clumps.empty())return;
    // C3D's grass billboard declaration is type 5. Both effect arrays have
    // 50 entries. The flat scene has the same upward normal at every tuft.
    constexpr size_t batch=50;
    static constexpr auto normals=[] {
        std::array<std::array<float,4>,batch> out{};
        out.fill({0,1,0,1});
        return out;
    }();
    const auto begin=s.fn<void(*)(void*,int)>("?RenderEffectBegin@C3D_BILLBOARD@@QEAAXW4BILLBOARD_TYPE_INDEX@@@Z");
    const auto draw=s.fn<void(*)(void*,const float*,const float*,int)>("?RenderEffectContentGrass@C3D_BILLBOARD@@QEAAXPEAVC3DVECTOR4@@0H@Z");
    const auto end=s.fn<void(*)(void*)>("?RenderEffectEnd@C3D_BILLBOARD@@QEAAXXZ");
    begin(s.native.data(),5);
    while(!clumps.empty()) {
        const auto count=std::min(batch,clumps.size());
        draw(s.native.data(),clumps.front().data(),normals.front().data(),int(count));
        clumps=clumps.subspan(count);
    }
    end(s.native.data());
}
void BillboardLayer::draw(void* camera,void* lighting,float darkness,const ParticleDepth& particle_depth,bool hide_static_vehicles,
                          const std::vector<BillboardState>& indicators,double scene_seconds){
 auto& s=*impl_;if(!s.host||!camera)return;const auto rotation=s.camera_matrix(camera);
 // Submit back-to-front within each depth policy; overlay sprites last.
 alignas(16) Matrix view{};s.fn<void*(*)(void*,void*)>("?ViewGetMatrix@C3D_CAMERA@@QEAA?AVC3DMATRIX@@XZ")(camera,view.data());
 std::vector<const BillboardState*> ordered;
 for(const auto& b:indicators)ordered.push_back(&b);
 for(const auto& b:s.states) {
  if(hide_static_vehicles&&b.static_vehicle)continue;
  if(b.visible&&b.color[3]>0&&(b.style==BillboardStyle::Sprite||b.strength>0))ordered.push_back(&b);
 }
 // In 1404046C0 the ground records are drawn in producer order before
 // the coloured head glows. Preserve ordinary billboard depth sorting.
 const auto pass=[](const BillboardState& b) {
  if(!b.depth_test)return 3;
  if(!b.managed_lamp())return 1;
  return b.style==BillboardStyle::GroundLight?0:2;
 };
 const auto depth=[&](const BillboardState& b){return b.position.x*view[2]+b.position.y*view[6]+b.position.z*view[10]+view[14];};
 std::stable_sort(ordered.begin(),ordered.end(),[&](auto a,auto b){
  const int a_pass=pass(*a), b_pass=pass(*b);
  if(a_pass!=b_pass)return a_pass<b_pass;
  return !a->managed_lamp() && depth(*a)>depth(*b);
 });
 std::array<float,4> emissive{};
 if (std::any_of(ordered.begin(),ordered.end(),[](const auto* b){return b->managed_lamp();})) {
  if (!lighting) throw std::runtime_error("Lamp effects require native lighting");
  s.fn<void*(*)(void*,void*,const char*)>("?CustomVectorGet@C3D_LIGHTING@@QEAA?AVC3DVECTOR4@@PEBD@Z")(lighting,emissive.data(),"EMISSIVE_Lights");
 }
 const float emissive_level = std::max({emissive[0],emissive[1],emissive[2]});
 // The crossing update advances one full cycle at 0.0016 phase per native
 // timer unit. The viewer uses elapsed milliseconds and a half-cycle boundary.
 using CrossingHalfCycle = std::chrono::duration<std::int64_t, std::ratio<5, 16>>;
 const auto ticks = scene_seconds>=0
     ? std::chrono::duration_cast<CrossingHalfCycle>(std::chrono::duration<double>(scene_seconds))
     : std::chrono::duration_cast<CrossingHalfCycle>(std::chrono::steady_clock::now().time_since_epoch());
 const auto flash_phase = ticks.count() & 1;
 // Game and WorldLight glows share the weather's LIGHTS texture and C3D's
 // colour billboard technique. The native position and tint arrays hold 50.
 constexpr int light_batch=50;
 const auto draw_lamps=[&](void* tex,bool soft,const Matrix& particle,const float* position,const float* tint,int count){
  if(!tex&&lighting)tex=s.fn<void*(*)(void*,const char*)>("?TextureGet@C3D_LIGHTING@@QEAAPEAVC3DAPI_TEXTURE@@PEBD@Z")(lighting,"LIGHTS");
  if(!tex)throw std::runtime_error("Native lighting has no LIGHTS texture for lamp glow");
  const bool smooth=soft&&particle_depth.texture&&particle_depth.width&&particle_depth.height;
  const char* technique=tint?(smooth?"LookLightRGBSmooth":"LookLightRGB"):(smooth?"LookLightSmooth":"LookLight");
  s.fn<void(*)(void*,void*,const char*)>("?RenderingSetShaderPair@C3D_MIDDLEPOINT@@QEAAXPEAVC3DAPI_SHADERS@@PEBD@Z")(s.host->middlepoint(),s.shader,technique);
  auto handle=[&](const char* name){return slot<const char*(*)(void*,const char*)>(s.shader,0x50)(s.shader,name);};
  if(smooth){
   const auto set_float=s.fn<void(*)(void*,const char*,float)>("?ShaderSetFloat@C3D_MIDDLEPOINT@@QEAAXPEBDM@Z");
   set_float(s.host->middlepoint(),handle("SmoothLength"),.75f);
   set_float(s.host->middlepoint(),handle("DepthOffset"),.35f);
   slot<void(*)(void*,unsigned,void*)>(particle_depth.texture,0x70)(particle_depth.texture,1,s.shader);
   alignas(16) Matrix projection{};
   s.fn<void*(*)(void*,void*)>("?ProjGetMatrix@C3D_CAMERA@@QEAA?AVC3DMATRIX@@XZ")(camera,projection.data());
   s.fn<void(*)(void*,const char*,const float*,const float*,unsigned,unsigned)>("?ShaderSetTextureProjectionMatrix@C3D_MIDDLEPOINT@@QEAAXPEBDVC3DMATRIX@@1II@Z")(
       s.host->middlepoint(),"DepthProjMatrix",projection.data(),view.data(),particle_depth.width,particle_depth.height);
  }
  s.fn<void(*)(void*)>("?RenderingSetLightingConstants@C3D_MIDDLEPOINT@@QEAAXXZ")(s.host->middlepoint());
  alignas(16) Matrix vp{},transposed{};s.fn<void*(*)(void*,void*)>("?ViewProjGetMatrix@C3D_CAMERA@@QEAA?AVC3DMATRIX@@XZ")(camera,vp.data());
  for(int r=0;r<4;r++)for(int c=0;c<4;c++)transposed[r*4+c]=vp[c*4+r];
  auto set_matrix=s.fn<void(*)(void*,const char*,const float*)>("?ShaderSetMatrix@C3D_MIDDLEPOINT@@QEAAXPEBDPEBVC3DMATRIX@@@Z");
  set_matrix(s.host->middlepoint(),handle("WorldViewProjMatrix"),transposed.data());
  set_matrix(s.host->middlepoint(),handle("ParticleMatrix"),particle.data());
  slot<void(*)(void*,unsigned,void*)>(tex,0x70)(tex,0,s.shader);
  s.fn<void(*)(void*,int)>("?RenderEffectBegin@C3D_BILLBOARD@@QEAAXW4BILLBOARD_TYPE_INDEX@@@Z")(s.native.data(),2);
  s.fn<void(*)(void*,const float*,const float*,const float*,const float*,int,int,int)>("?RenderEffectContentLook@C3D_BILLBOARD@@QEAAXPEAVC3DVECTOR4@@PEAM01HHH@Z")(s.native.data(),position,nullptr,tint,nullptr,count,-1,-1);
  s.fn<void(*)(void*)>("?RenderEffectEnd@C3D_BILLBOARD@@QEAAXXZ")(s.native.data());
 };
 // Match Core's bulb_spots.cpp. The surface glow radius affects illuminated
 // geometry only. Even a bare bulb with zero glow radius has a visible spot.
 const auto draw_bulbs=[&]{
  const auto& renderer=s.host->world_lights();
  const auto bulbs=renderer.visible_bulbs();
  if(bulbs.empty())return;
  const float clock=renderer.blink_seconds();
  Vec eye{};
  s.fn<void(*)(void*,Vec*)>("?ViewGetPosition@C3D_CAMERA@@QEAA?AVC3DVECTOR3@@XZ")(camera,&eye);
  alignas(16) std::array<std::array<float,4>,light_batch> positions,colors;
  int count=0;
  const auto flush=[&]{
   if(count)draw_lamps(nullptr,true,rotation,positions.front().data(),colors.front().data(),count);
   count=0;
  };
  for(const auto& bulb:bulbs){
   const float scale=bulb.always?1.f:darkness;
   if(!(scale>0.f))continue;
   if(bulb.blink_period>0.f){
    const float turn=clock/bulb.blink_period+bulb.blink_phase;
    if(turn-std::floor(turn)>=bulb.blink_on)continue;
   }
   const auto& c=bulb.color;
   const auto rgb=mul({c[0],c[1],c[2]},bulb.strength);
   const float most=std::max({rgb.x,rgb.y,rgb.z});
   if(!(most>0.f)||!std::isfinite(most))continue;
   const float level=std::clamp(std::sqrt(most/50.f),.25f,1.f)*scale/most;
   const auto& p=bulb.position;
   const auto delta=sub({p[0],p[1],p[2]},eye);
   positions[count]={p[0],p[1],p[2],std::max(.5f,std::sqrt(dot(delta,delta))*.0055f)};
   colors[count]={rgb.x*level,rgb.y*level,rgb.z*level,1.f};
   if(++count==light_batch)flush();
  }
  flush();
 };
 bool bulbs_drawn=false;
 for(const auto* b:ordered){
  if(!bulbs_drawn&&!b->depth_test){draw_bulbs();bulbs_drawn=true;}
  if(b->flash_phase>=0&&b->flash_phase!=flash_phase)continue;
  if(b->style==BillboardStyle::SignalGlow){
   // Native 140405510 enqueues a position/yaw/scale node and identity local
   // matrix. 1404046C0 draws that queue with NormalNoMaterialAdd; flags=1
   // submits the same face twice. Camera-facing Sprite/Normal is a different
   // alpha/material path and can bury these authored lens faces in the head.
   auto* tex=s.texture(b->texture);
   s.fn<void(*)(void*,void*,const char*)>("?RenderingSetShaderPair@C3D_MIDDLEPOINT@@QEAAXPEAVC3DAPI_SHADERS@@PEBD@Z")(s.host->middlepoint(),s.shader,"NormalNoMaterialAdd");
   s.fn<void(*)(void*)>("?RenderingSetLightingConstantsFogOnly@C3D_MIDDLEPOINT@@QEAAXXZ")(s.host->middlepoint());
   alignas(16) std::array<std::byte,0xc0> signal_node{};
   const Vec yaw{0,std::atan2(b->forward.x,b->forward.z),0},scale{b->width,b->width,b->width};
   s.fn<void*(*)(void*)>("??0C3D_NODE@@QEAA@XZ")(signal_node.data());
   s.fn<void(*)(void*,const Vec*,const Vec*,const Vec*)>("?CreateFromPositionRotationScale@C3D_NODE@@QEAAXVC3DVECTOR3@@00@Z")(signal_node.data(),&b->position,&yaw,&scale);
   s.fn<void(*)(void*,void*,bool,bool,bool,float)>("?RenderingSetNode@C3D_MIDDLEPOINT@@QEAAXPEAVC3D_NODE@@_N11M@Z")(s.host->middlepoint(),signal_node.data(),false,false,false,0);
   slot<void(*)(void*,unsigned,void*)>(tex,0x70)(tex,0,s.shader);
   const Matrix identity{1,0,0,0,0,1,0,0,0,0,1,0,0,0,0,1};
   const float tint[]{1.5f*b->color[0]*b->strength,1.5f*b->color[1]*b->strength,1.5f*b->color[2]*b->strength,b->color[3]};
   s.fn<void(*)(void*,int)>("?RenderEffectBegin@C3D_BILLBOARD@@QEAAXW4BILLBOARD_TYPE_INDEX@@@Z")(s.native.data(),4);
   for(int repeat=0;repeat<2;++repeat)
    s.fn<void(*)(void*,const float*,const float*,int)>("?RenderEffectContentNormal@C3D_BILLBOARD@@QEAAXPEAVC3DMATRIX@@PEAVC3DVECTOR4@@H@Z")(s.native.data(),identity.data(),tint,1);
   s.fn<void(*)(void*)>("?RenderEffectEnd@C3D_BILLBOARD@@QEAAXXZ")(s.native.data());
   continue;
  }
  if(b->style==BillboardStyle::GroundLight||b->style==BillboardStyle::VehicleGroundLight){
   const bool vehicle=b->style==BillboardStyle::VehicleGroundLight;
   if(!s.ground_height||!s.ground_normal)throw std::runtime_error("Ground light requires terrain queries");
   alignas(16) std::array<std::byte,0xc0> ground_node{};const Vec zero{};
   s.fn<void*(*)(void*)>("??0C3D_NODE@@QEAA@XZ")(ground_node.data());
   if (b->managed_lamp()) {
    if (emissive[3]*darkness <= 0.f) continue;
    s.create_road_pool_node(ground_node.data(),*b);
   } else {
   auto normalized=[](Vec v,Vec fallback){float n=std::sqrt(dot(v,v));return n>1e-6f?mul(v,1/n):fallback;};
   const Vec forward=vehicle?normalized(Vec{b->forward.x,0,b->forward.z},{0,0,1}):Vec{0,0,1};
   const float half_width=b->width*(vehicle?1.f:.5f),half_height=b->height*(vehicle?1.f:.5f);
   const auto p0=sub(b->position,mul(forward,half_height)),p1=vector_add(b->position,mul(forward,half_height));
   const float y0=std::max(s.ground_height(p0.x,p0.z),b->position.y),y1=std::max(s.ground_height(p1.x,p1.z),b->position.y);
   Vec normal=normalized(vector_add(s.ground_normal(p0.x,p0.z),s.ground_normal(p1.x,p1.z)),{0,1,0});
   if(b->position.y>=std::max(y0,y1))normal={0,1,0};
   const Vec plan_right{forward.z,0,-forward.x};
   Vec right=normalized(sub(plan_right,mul(normal,dot(normal,plan_right))),{0,0,1});
   Vec along{normal.y*right.z-normal.z*right.y,normal.z*right.x-normal.x*right.z,normal.x*right.y-normal.y*right.x};
   right=mul(right,half_width);along=mul(along,half_height);
   // Use the same visible ground-plane orientation as the streetlight pools.
   // The car texture's bright end lies nearest its lamp; rotate that complete
   // world-space plane with the vehicle, with no second local rotation.
   const float elevation=vehicle?std::max(b->position.y,(y0+y1)*.5f):((y0+y1)*.5f+.3f);
   Matrix transform{right.x,right.y,right.z,0,along.x,along.y,along.z,0,normal.x,normal.y,normal.z,0,b->position.x,elevation,b->position.z,1};
   s.fn<void(*)(void*,const float*,bool,bool,bool,const Vec*)>("?CreateFromMatrix@C3D_NODE@@QEAAXVC3DMATRIX@@_N11VC3DVECTOR3@@@Z")(ground_node.data(),transform.data(),true,true,true,&zero);
   }
   auto* tex=s.texture(b->texture.empty()?s.ground_texture_path():b->texture);
   s.fn<void(*)(void*,void*,const char*)>("?RenderingSetShaderPair@C3D_MIDDLEPOINT@@QEAAXPEAVC3DAPI_SHADERS@@PEBD@Z")(s.host->middlepoint(),s.shader,"NormalNoMaterialAdd");
   s.fn<void(*)(void*)>("?RenderingSetLightingConstantsFogOnly@C3D_MIDDLEPOINT@@QEAAXXZ")(s.host->middlepoint());
   // Match the game's ground-effect handoff: transformed node, identity instance.
   const Matrix identity{1,0,0,0,0,1,0,0,0,0,1,0,0,0,0,1};
   s.fn<void(*)(void*,void*,bool,bool,bool,float)>("?RenderingSetNode@C3D_MIDDLEPOINT@@QEAAXPEAVC3D_NODE@@_N11M@Z")(s.host->middlepoint(),ground_node.data(),false,false,false,0);
   slot<void(*)(void*,unsigned,void*)>(tex,0x70)(tex,0,s.shader);
   float tint[]{b->color[0]*b->strength,b->color[1]*b->strength,b->color[2]*b->strength,b->color[3]*.375f};
   if(b->managed_lamp()){
    // 1404046C0 supplies EMISSIVE_Lights.a * .5 * .75 * darkness.
    // Infrastructure's TintedEffectNormal puts strength in alpha first,
    // carrying any excess above one into the RGB tint.
    const float alpha=emissive[3]*.375f*darkness*std::clamp(b->strength,
        wo_infrastructure::registry::MinimumLampStrength,wo_infrastructure::registry::MaximumLampStrength);
    const float level=emissive_level*std::max(1.f,alpha);
    for(unsigned i=0;i<3;++i)tint[i]=b->color[i]*level;
    tint[3]=std::min(1.f,alpha);
   }else if(vehicle){
    if(!lighting)throw std::runtime_error("Vehicle ground light requires native lighting");
    s.fn<void*(*)(void*,void*,const char*)>("?CustomVectorGet@C3D_LIGHTING@@QEAA?AVC3DVECTOR4@@PEBD@Z")(lighting,tint,"EMISSIVE_Lights");
    tint[3]*=.5f*b->color[3]*b->strength;
   }
   s.fn<void(*)(void*,int)>("?RenderEffectBegin@C3D_BILLBOARD@@QEAAXW4BILLBOARD_TYPE_INDEX@@@Z")(s.native.data(),4);
   s.fn<void(*)(void*,const float*,const float*,int)>("?RenderEffectContentNormal@C3D_BILLBOARD@@QEAAXPEAVC3DMATRIX@@PEAVC3DVECTOR4@@H@Z")(s.native.data(),identity.data(),tint,1);
   s.fn<void(*)(void*)>("?RenderEffectEnd@C3D_BILLBOARD@@QEAAXXZ")(s.native.data());
   continue;
  }
  if(b->style==BillboardStyle::LampGlow){
   if(b->managed_lamp() && emissive_level<=0.f)continue;
   // C3D building LIGHT uses the active weather tint directly. LIGHT_RGB
   // supplies the authored RGB vector to the coloured variant.
   const bool plain=b->lamp_source==LampSource::Building;
   auto particle=rotation;
   if(!b->managed_lamp()){
    for(int i=0;i<3;i++){particle[i]*=b->width*.5f;particle[4+i]*=b->height*.5f;}
    particle[12]=particle[13]=particle[14]=0;
   }
   // EmitColouredLight submits the catalogue radius in position.w; managed
   // head colour follows the active weather, and strength belongs to the pool.
   const float position[]{b->position.x,b->position.y,b->position.z,b->managed_lamp()?b->width*.5f:1.f};
   const float level=b->lamp_source==LampSource::Road?emissive_level:b->color[3]*b->strength;
   const float tint[]{b->color[0]*level,b->color[1]*level,b->color[2]*level,1};
   draw_lamps(b->texture.empty()?nullptr:s.texture(b->texture),b->managed_lamp(),particle,position,plain?nullptr:tint,1);
   continue;
  }

  s.fn<void(*)(void*,void*,const char*)>("?RenderingSetShaderPair@C3D_MIDDLEPOINT@@QEAAXPEAVC3DAPI_SHADERS@@PEBD@Z")(s.host->middlepoint(),s.shader,b->depth_test?"Normal":"NormalNoZBufferNoMaterial");
  s.fn<void(*)(void*)>("?RenderingSetLightingConstantsFogOnly@C3D_MIDDLEPOINT@@QEAAXXZ")(s.host->middlepoint());
  s.fn<void(*)(void*,void*,bool,bool,bool,float)>("?RenderingSetNode@C3D_MIDDLEPOINT@@QEAAXPEAVC3D_NODE@@_N11M@Z")(s.host->middlepoint(),s.identity_node.data(),false,false,false,0);
  // Normal's native PS multiplies texture*tint*MatAmbient and subtracts
  // LightEmitting from alpha. White/zero makes an unlit tinted sprite.
  if(b->depth_test){const float white[]{1,1,1,1};auto handle=[&](const char* name){return slot<const char*(*)(void*,const char*)>(s.shader,0x50)(s.shader,name);};
  s.fn<void(*)(void*,const char*,const float*)>("?ShaderSetVector@C3D_MIDDLEPOINT@@QEAAXPEBDPEBVC3DVECTOR4@@@Z")(s.host->middlepoint(),handle("MatAmbient"),white);
  s.fn<void(*)(void*,const char*,float)>("?ShaderSetFloat@C3D_MIDDLEPOINT@@QEAAXPEBDM@Z")(s.host->middlepoint(),handle("LightEmitting"),0);}
  auto* tex=s.texture(b->texture);slot<void(*)(void*,unsigned,void*)>(tex,0x70)(tex,0,s.shader);
  auto transform=rotation;for(int i=0;i<3;i++){transform[i]*=b->width*.5f;transform[4+i]*=b->height*.5f;}transform[12]=b->position.x;transform[13]=b->position.y;transform[14]=b->position.z;
  s.fn<void(*)(void*,int)>("?RenderEffectBegin@C3D_BILLBOARD@@QEAAXW4BILLBOARD_TYPE_INDEX@@@Z")(s.native.data(),4);
  s.fn<void(*)(void*,const float*,const float*,int)>("?RenderEffectContentNormal@C3D_BILLBOARD@@QEAAXPEAVC3DMATRIX@@PEAVC3DVECTOR4@@H@Z")(s.native.data(),transform.data(),b->color.data(),1);
  s.fn<void(*)(void*)>("?RenderEffectEnd@C3D_BILLBOARD@@QEAAXXZ")(s.native.data());
 }
 if(!bulbs_drawn)draw_bulbs();
}
std::vector<BillboardHit> BillboardLayer::pick(Vec origin,Vec direction,void* camera)const{
 const auto& s=*impl_;std::vector<BillboardHit> hits;if(!s.host||!camera)return hits;auto rotation=s.camera_matrix(camera);
 Vec right{rotation[0],rotation[1],rotation[2]},up{rotation[4],rotation[5],rotation[6]},normal{rotation[8],rotation[9],rotation[10]};
 for(const auto& b:s.states){if(b.style==BillboardStyle::GroundLight||b.style==BillboardStyle::SignalGlow||b.style==BillboardStyle::VehicleGroundLight||!b.visible||b.color[3]==0||(b.style==BillboardStyle::LampGlow&&b.strength==0))continue;const float denom=dot(direction,normal);if(std::abs(denom)<1e-6f)continue;
  const float t=dot(sub(b.position,origin),normal)/denom;if(t<1||t>1000)continue;const auto point=vector_add(origin,mul(direction,t)),local=sub(point,b.position);
  if(std::abs(dot(local,right))<=b.width*.5f&&std::abs(dot(local,up))<=b.height*.5f)hits.push_back({b.id,point,t,b.depth_test,b.pickable});
 }
 std::stable_sort(hits.begin(),hits.end(),[](const auto&a,const auto&b){if(a.depth_test!=b.depth_test)return a.depth_test;return a.distance>b.distance;});return hits;
}
}


