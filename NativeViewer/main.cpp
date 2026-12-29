#include "engine_host.h"
#include "world_light_renderer.h"
#include "frame_stream.h"
#include "footpath_photo.h"
#include "road_comparison.h"
#include "surface_sheet_capture.h"
#include "surface_sheet_image.h"
#include "surface_sheet_model.h"
#include "terrain_scene.h"
#include "mixed_scene.h"
#include "scene_heightmap.h"
#include "scene_audio.h"
#include "scene_recording.h"
#include "fixture_scene.h"
#include "fixture_network.h"
#include "scene_lights.h"
#include "preview_effects.h"
#include "vehicle_motion.h"
#include "vehicle_script_status.h"
#include "preview_sound_profile.h"
#include "preview_running_gear.h"
#include "terrain_cache.h"
#include "enhanced_visuals.h"
#include "camera_controller.h"
#include "billboard_layer.h"
#include "road_layer.h"
#include "road_lamp_billboard.h"
#include "road_preview.h"
#include "factory_connection_preview.h"
#include "rail_preview.h"
#include "vehicle_preview.h"
#include "bridge_preview.h"
#include "bridge_asset_preview.h"
#include "shader_profile.h"
#include "terrain_preset.h"
#include "tree_catalogue.h"
#include "forest_layer.h"
#include "forest_limits.h"
#include "command_server.h"
#include "orbit_cursor.h"
#include "time_of_day.h"
#include "../InjectorUpdater/src/json.h"
#include <windows.h>
#include <commdlg.h>
#include <shellapi.h>
#include <windowsx.h>
#include <array>
#include <algorithm>
#include <vector>
#include <chrono>
#include <cctype>
#include <cmath>
#include <cwchar>
#include <filesystem>
#include <fstream>
#include <memory>
#include <limits>
#include <numbers>
#include <optional>
#include <stdexcept>
#include <string>
#include <string_view>
#include <sstream>
#include <map>
#include <set>
#include <tuple>

namespace {
using updater::Json;

Json playback_state(const native_viewer::PreviewTime& t){
    auto j=Json::Object();
    j.set("controlled",Json::Bool(t.controlled));
    j.set("playing",Json::Bool(t.playing));
    j.set("realtime",Json::Bool(t.realtime));
    j.set("fps",Json::Integer(t.fps));
    j.set("frame",Json::Integer(t.frame));
    j.set("seconds",Json::Number(t.seconds()));
    return j;
}

Json sound_profile_state(const native_viewer::PreviewSoundProfile& profile){
    auto info=Json::Object(),events=Json::Object(),tuning=Json::Object(),warnings=Json::Array();
    for(const auto& [key,value]:profile.events)events.set(key,Json::String(value));
    for(const auto& [key,value]:profile.parameters)tuning.set(key,Json::Number(value));
    for(const auto& message:profile.diagnostics)warnings.push(Json::String(message));
    info.set("events",std::move(events));
    info.set("parameters",std::move(tuning));
    info.set("diagnostics",std::move(warnings));
    return info;
}

// Report the files selected by the native catalogue and era resolver. Group
// repeated instances here so a single sleeper model is sent only once.
Json rail_class_assets(const native_viewer::RoadPreviewData& data) {
    using Path = std::filesystem::path;
    std::map<std::tuple<std::string, Path, Path>, int> used;
    for (const auto& model : data.accessories) {
        const auto& id = model.id;
        const auto role = id.starts_with("rail_sleeper_") ? "sleeper" :
            id.starts_with("rail_mast_") ? "mast" :
            id.starts_with("rail_holder_") ? "holder" :
            id.starts_with("rail_signal_regular_") ? "regular" :
            id.starts_with("rail_signal_chain_") ? "chain" :
            id.starts_with("rail_structure_") ? "guideway" :
            id.starts_with("monorail_endpoint_tower_") ? "tower" :
            model.shader_profile == native_viewer::ModelShaderProfile::Vehicle ? "train" : "model";
        ++used[{role,model.mesh_path,model.material_path}];
    }
    // The engine generates the track surfaces in strips. There is no model
    // count for them and the number of render passes is not an asset count.
    for (const auto& layer : data.layers) {
        const auto& id = layer.id;
        const auto role = id.starts_with("rail_ballast_") ? "ballast" :
            id.starts_with("rail_profile_") ? "rail" :
            id.starts_with("rail_catenary_wire") ? "wire" :
            id.starts_with("rail_metro_walls") ? "wall" :
            id.starts_with("rail_metro_strip") ? "contact" :
            id.starts_with("rail_sleeper_ribbon") ? "flatSleeper" :
            id.starts_with("rail_flat_ribbon") ? "flatRail" : nullptr;
        if (role) used[{role,Path{},layer.material_path}] = 0;
    }
    const auto path_text = [](const Path& path) {
        const auto text = path.generic_u8string();
        return Json::String(std::string(text.begin(),text.end()));
    };
    auto assets = Json::Array();
    for (const auto& [key,count] : used) {
        const auto& [role,model,material] = key;
        auto item = Json::Object();
        item.set("role",Json::String(role));
        item.set("model",path_text(model));
        item.set("material",path_text(material));
        item.set("count",Json::Integer(count));
        assets.push(std::move(item));
    }
    return assets;
}

bool running=true, embedded=false, input_enabled=true, interactive=false, hidden=false,mouse_orbit_mode=false,ground_mode=false,editor_mode=false,intentional_capture_release=false;
bool hover_clear_requested{};
bool input_suspended{};
HCURSOR point_orbit_cursor{},ground_eye_cursor{};
int ground_control_inset{};
bool ground_escape_down{};
std::uint64_t rendered_frames{};
struct Click { int x,y; const char* button; };
struct Input {
    std::array<bool,256> keys{};
    bool middle{},pressed{},dragged{},point_orbit_gesture{},point_orbit_pick_pending{},point_orbit_pivot_valid{};
    bool ground_mouse_ready{},ground_look_pending{},ground_exit_requested{};
    int last_x{},last_y{},start_x{},start_y{},point_orbit_press_x{},point_orbit_press_y{};
    UINT down_message{};
    float wheel{},lens_wheel{},dx{},dy{},ground_pitch{};
    std::vector<Click> clicks;
    void clear(){keys.fill(false);middle=pressed=dragged=point_orbit_gesture=point_orbit_pick_pending=point_orbit_pivot_valid=ground_mouse_ready=ground_look_pending=ground_exit_requested=false;wheel=lens_wheel=dx=dy=0;clicks.clear();}
} input;
int ground_look_bottom(HWND window){
    RECT client{};GetClientRect(window,&client);
    return std::max(1,static_cast<int>(client.bottom)-ground_control_inset);
}
bool scene_input_point(HWND window,int x,int y){
    RECT client{};
    return !input_suspended&&GetClientRect(window,&client)&&x>=0&&x<client.right&&y>=0&&y<ground_look_bottom(window);
}
bool scene_hovered(HWND window){
    POINT p{};
    return GetCursorPos(&p)&&WindowFromPoint(p)==window&&ScreenToClient(window,&p)&&scene_input_point(window,p.x,p.y);
}
HCURSOR scene_cursor(HWND window,int x,int y){
    if(input_enabled&&scene_input_point(window,x,y)){
        if(ground_mode&&ground_eye_cursor)return ground_eye_cursor;
        if(mouse_orbit_mode&&point_orbit_cursor)return point_orbit_cursor;
    }
    return LoadCursorW(nullptr,IDC_ARROW);
}
void release_input_capture(){if(GetCapture()){intentional_capture_release=true;ReleaseCapture();intentional_capture_release=false;}}
void reset_input(){input.clear();hover_clear_requested=true;release_input_capture();}
LRESULT CALLBACK window_proc(HWND window,UINT message,WPARAM wparam,LPARAM lparam){
    if(message==WM_SETCURSOR&&LOWORD(lparam)==HTCLIENT){
        POINT p{};if(GetCursorPos(&p)&&ScreenToClient(window,&p))SetCursor(scene_cursor(window,p.x,p.y));
        return TRUE;
    }
    if(message==WM_MOUSELEAVE){reset_input();return 0;}
    if(message==WM_CLOSE){running=false;return 0;}
    if(message==WM_KILLFOCUS){reset_input();return 0;}
    if(message==WM_CAPTURECHANGED){if(!intentional_capture_release){input.clear();hover_clear_requested=true;}return 0;}
    if(message==WM_KEYDOWN || message==WM_KEYUP){
        if(input_suspended)return 0;
        if(wparam<256)input.keys[wparam]=message==WM_KEYDOWN;
        if(message==WM_KEYDOWN&&wparam==VK_ESCAPE){if(ground_mode||editor_mode)input.ground_exit_requested=true;else if(!embedded)running=false;}
        return 0;
    }
    if(message==WM_MOUSEWHEEL){
        if(input_enabled&&scene_hovered(window)){
            auto& wheel=(!embedded&&(GET_KEYSTATE_WPARAM(wparam)&MK_CONTROL))?input.lens_wheel:input.wheel;
            wheel+=GET_WHEEL_DELTA_WPARAM(wparam)/120.f;
        }
        return 0;
    }
    if(message==WM_LBUTTONDOWN||message==WM_RBUTTONDOWN||message==WM_MBUTTONDOWN){
        if(!input_enabled||!scene_input_point(window,GET_X_LPARAM(lparam),GET_Y_LPARAM(lparam)))return 0;
        SetFocus(window);
        input.pressed=true;input.dragged=false;input.down_message=message;
        input.start_x=input.last_x=GET_X_LPARAM(lparam);input.start_y=input.last_y=GET_Y_LPARAM(lparam);
        input.point_orbit_gesture=message==WM_LBUTTONDOWN&&input_enabled&&mouse_orbit_mode;
        input.point_orbit_pick_pending=input.point_orbit_gesture;input.point_orbit_pivot_valid=false;
        input.point_orbit_press_x=input.start_x;input.point_orbit_press_y=input.start_y;
        input.dx=input.dy=0;
        if(ground_mode)return 0; // Keep the cursor free to reach the overlays.
        if(editor_mode&&message!=WM_MBUTTONDOWN)return 0;
        input.middle=message==WM_MBUTTONDOWN&&input_enabled;SetCapture(window);return 0;
    }
    if(message==WM_MOUSEMOVE){
        const int x=GET_X_LPARAM(lparam),y=GET_Y_LPARAM(lparam);
        SetCursor(scene_cursor(window,x,y));
        if(!input_enabled||!scene_input_point(window,x,y)){reset_input();return 0;}
        // Activate our native child on hover only inside the already active
        // editor. Never bring another application to the foreground.
        if(GetForegroundWindow()==GetAncestor(window,GA_ROOT)&&GetFocus()!=window)SetFocus(window);
        TRACKMOUSEEVENT tracking{sizeof(TRACKMOUSEEVENT),TME_LEAVE,window,0};TrackMouseEvent(&tracking);
        if(input.pressed&&(std::abs(x-input.start_x)>4||std::abs(y-input.start_y)>4))input.dragged=true;
        if(ground_mode&&input_enabled){
            const int bottom=ground_look_bottom(window);
            if(input.ground_mouse_ready)input.dx+=float(x-input.last_x);
            input.ground_mouse_ready=true;
            input.ground_pitch=1.5f-3.f*std::clamp(float(y)/std::max(1,bottom-1),0.f,1.f);
            input.ground_look_pending=true;
            input.last_x=x;input.last_y=y;return 0;
        }
        if(input.middle||(input.point_orbit_gesture&&input.pressed)){input.dx+=float(x-input.last_x);input.dy+=float(y-input.last_y);}
        input.last_x=x;input.last_y=y;return 0;
    }
    if(message==WM_LBUTTONUP||message==WM_RBUTTONUP||message==WM_MBUTTONUP){
        const UINT expected=message==WM_LBUTTONUP?WM_LBUTTONDOWN:message==WM_RBUTTONUP?WM_RBUTTONDOWN:WM_MBUTTONDOWN;
        if(interactive&&input.pressed&&!input.dragged&&input.down_message==expected&&input.clicks.size()<64&&scene_input_point(window,GET_X_LPARAM(lparam),GET_Y_LPARAM(lparam)))
            input.clicks.push_back({GET_X_LPARAM(lparam),GET_Y_LPARAM(lparam),message==WM_LBUTTONUP?"left":message==WM_RBUTTONUP?"right":"middle"});
        input.middle=input.pressed=false;release_input_capture();return 0;
    }
    return DefWindowProcW(window,message,wparam,lparam);
}
std::filesystem::path choose_recording(HWND window){
    SYSTEMTIME now{};
    GetLocalTime(&now);
    std::vector<wchar_t> filename(32768);
    swprintf_s(filename.data(),filename.size(),L"Scene %04u-%02u-%02u %02u-%02u-%02u.mp4",
               now.wYear,now.wMonth,now.wDay,now.wHour,now.wMinute,now.wSecond);
    OPENFILENAMEW dialog{sizeof(OPENFILENAMEW)};
    dialog.hwndOwner=window;
    dialog.lpstrTitle=L"Record video with scene audio at 30 FPS";
    dialog.lpstrFilter=L"MP4 video (*.mp4)\0*.mp4\0";
    dialog.lpstrDefExt=L"mp4";
    dialog.lpstrFile=filename.data();
    dialog.nMaxFile=static_cast<DWORD>(filename.size());
    dialog.Flags=OFN_EXPLORER|OFN_NOCHANGEDIR|OFN_PATHMUSTEXIST|OFN_HIDEREADONLY;
    if(GetSaveFileNameW(&dialog))return filename.data();
    if(CommDlgExtendedError())throw std::runtime_error("Unable to open the recording file chooser");
    return {};
}
void update_window_title(HWND window,const native_viewer::CameraController& controller,
                         const native_viewer::RecordingSession& recording,bool audio_zoom){
    const std::string mode=controller.mode_name();
    std::wstring title=L"WorldOverhaul Native Viewer — ";
    if(!embedded){
        if(recording.active()){
            const auto seconds=recording.frames()/native_viewer::PreviewClock::recording_fps;
            title=L"● REC "+std::to_wstring(seconds/60)+(seconds%60<10?L":0":L":")
                +std::to_wstring(seconds%60)+L" · F9 Stop and save · 30 FPS — ";
        }else title+=L"F9 Record MP4 with sound · ";
        title+=audio_zoom?L"F8 Audio zoom on · ":L"F8 Audio zoom off · ";
    }
    if(mode=="Free")title+=L"Free: Ctrl+wheel zoom · wheel dolly · WASD move · Shift faster · middle-drag look";
    else if(mode=="Orbit")title+=L"Orbit: WASD orbit · wheel zoom";
    else if(mode=="ZoomOnly")title+=L"ZoomOnly: wheel dolly";
    else if(mode=="PointOrbit")title+=L"PointOrbit: left-drag orbit · wheel zoom";
    else if(mode=="CenterOrbit")title+=L"CenterOrbit: A/D pan · left-drag orbit · wheel zoom";
    else if(mode=="Ground")title+=L"Ground: mouse look · WASD walk · Esc returns to Orbit";
    else if(mode=="FirstPersonEditor")title+=L"Editor: W/S walk · A/D turn · middle-drag look · click edit · Esc returns to Orbit";
    else title+=L"Off: camera input disabled";
    if(mode!="Ground"&&mode!="FirstPersonEditor")title+=L" · Esc close";
    SetWindowTextW(window,title.c_str());
}
void refresh_viewer_cursor(HWND window){
    POINT position{};RECT client{};
    if(GetCursorPos(&position)&&WindowFromPoint(position)==window&&ScreenToClient(window,&position)&&GetClientRect(window,&client)&&PtInRect(&client,position))
        SetCursor(scene_cursor(window,position.x,position.y));
}
float number(const Json& request,const char* name,bool optional=false){
    const auto* value=request.find(name);
    if(!value && optional)return 0;
    if(!value || !value->is_number())throw std::runtime_error(std::string(name)+" must be a finite number");
    const auto n=value->as_number();
    if(!std::isfinite(n)||std::abs(n)>1000000)throw std::runtime_error(std::string(name)+" is outside the supported range");
    return static_cast<float>(n);
}
unsigned dimension(const Json& request,const char* name){
    const auto& value=request.at(name);
    if(!value.is_integer() || value.as_int64()<16 || value.as_int64()>8192)
        throw std::runtime_error(std::string(name)+" must be an integer from 16 to 8192");
    return static_cast<unsigned>(value.as_int64());
}
unsigned argument_dimension(const wchar_t* text){
    const std::wstring value=text;std::size_t end=0;
    const auto n=std::stoul(value,&end);
    if(end!=value.size() || n<16 || n>8192)throw std::runtime_error("Window dimensions must be integers from 16 to 8192");
    return static_cast<unsigned>(n);
}
std::string lighting_argument(std::wstring_view text){
    std::string value;
    for(auto c:text){
        if(c>127)throw std::invalid_argument("Use ASCII for --time and --phase");
        value.push_back(static_cast<char>(c));
    }
    return value;
}
float argument_water_level(const wchar_t* text){
    const std::wstring value=text;std::size_t end{};const float result=std::stof(value,&end);
    if(end!=value.size()||!std::isfinite(result))throw std::runtime_error("Water level must be a finite number");
    return result;
}
float argument_road_heading(const wchar_t* text) {
    wchar_t* end{};
    const double degrees = std::wcstod(text, &end);
    if (end == text || *end != L'\0' || !std::isfinite(degrees))
        throw std::invalid_argument("--road-heading requires a finite angle in degrees");
    const double wrapped = std::fmod(degrees, 360.0);
    const float heading = static_cast<float>(wrapped < 0.0 ? wrapped + 360.0 : wrapped);
    return heading == 360.f ? 0.f : heading;
}
float preview_site_elevation(native_viewer::TerrainPreset preset) {
    return native_viewer::is_building_terrain(preset)
        ? native_viewer::building_terrain_pad_elevation(preset)
        : native_viewer::preview_ground_elevation;
}
void get_building_site(const native_viewer::TerrainScene& scene,const Json& request,Json& response) {
    if(!native_viewer::is_building_terrain(scene.terrain_preset()))
        throw std::invalid_argument("A building site requires a building terrain");
    float x=number(request,"x"),z=number(request,"z");
    const float size=number(request,"size"),yaw=number(request,"yaw",true);
    if(size<0.f)throw std::invalid_argument("Building site size cannot be negative");
    const float half=scene.terrain_extent()*.5f;
    const auto water=scene.water();
    const auto land=[&](float px,float pz)->std::optional<float>{
        // The ocean extends past the native heightfield. Never sample beyond its edge.
        if(std::max(std::abs(px),std::abs(pz))>half)return std::nullopt;
        const float y=scene.terrain_height(px,pz);
        if(!std::isfinite(y)||(water.enabled&&y<=water.level))return std::nullopt;
        return y;
    };
    if(request.has("projected")&&request.at("projected").as_bool()){
        // The displayed frame can be a few input events behind the current camera.
        // Trace its eye to (x,z) on the sea plane, even while zooming.
        const float eye_x=number(request,"eyeX",true),eye_z=number(request,"eyeZ",true);
        const float camera_height=request.has("eyeY")?number(request,"eyeY"):1600.f;
        float low=0.f,high=native_viewer::terrain_preset_scale(scene.terrain_preset());
        if(camera_height<=high)throw std::invalid_argument("Building site camera must be above the terrain");
        const auto at_height=[&](float y){
            const float t=y/camera_height;
            return std::pair{std::lerp(x,eye_x,t),std::lerp(z,eye_z,t)};
        };
        for(int i=0;i<14;++i){
            const float y=(low+high)*.5f;
            const auto [px,pz]=at_height(y);
            const float ground=land(px,pz).value_or(0.f);
            if(std::abs(y-ground)<.01f){low=high=y;break;}
            if(y>ground)high=y;else low=y;
        }
        const auto [px,pz]=at_height((low+high)*.5f);
        x=px;
        z=pz;
    }

    // Sample equal-area cell centres in the grid's local axes. Positive yaw
    // turns +X towards -Z, matching Matrix4x4.CreateRotationY in the editor.
    const float angle=std::remainder(yaw,360.f)*std::numbers::pi_v<float>/180.f;
    const float c=std::cos(angle),s=std::sin(angle);
    const int count=std::clamp(static_cast<int>(std::ceil(size)),1,256);
    const float step=size/static_cast<float>(count);
    double sum=0;
    int samples=0;
    for(int row=0;row<count;++row){
        const float v=(static_cast<float>(row)+.5f)*step-size*.5f;
        for(int column=0;column<count;++column){
            const float u=(static_cast<float>(column)+.5f)*step-size*.5f;
            if(const auto y=land(x+c*u+s*v,z-s*u+c*v)){
                sum+=*y;
                ++samples;
            }
        }
    }
    response.set("x",Json::Number(x));
    response.set("y",Json::Number(samples?sum/samples:0.));
    response.set("z",Json::Number(z));
    response.set("landSamples",Json::Integer(samples));
}
Json camera_json(const native_viewer::CameraState& value){
    auto result=Json::Object();
    result.set("x",Json::Number(value.x));result.set("y",Json::Number(value.y));result.set("z",Json::Number(value.z));
    result.set("yaw",Json::Number(value.yaw));result.set("pitch",Json::Number(value.pitch));
    result.set("fov",Json::Number(value.fov));return result;
}
Json environment_json(const native_viewer::EnvironmentState& value){
    auto result=Json::Object();result.set("terrain",Json::Bool(value.terrain));result.set("sky",Json::Bool(value.sky));
    result.set("weather",Json::String(value.weather));result.set("shadows",Json::Bool(value.shadows));return result;
}
native_viewer::SceneVector vector_value(const Json& j){return {number(j,"x"),number(j,"y"),number(j,"z")};}
std::string existing_asset(const Json& j,const char* name){
    const auto value=j.string_at(name);const auto path=std::filesystem::u8path(value);
    if(value.empty()||!path.is_absolute()||!std::filesystem::is_regular_file(path))
        throw std::runtime_error(std::string(name)+" must name an existing absolute asset path");
    return value;
}
native_viewer::ModelInstanceState model_instance_value(const Json& j){
    native_viewer::ModelInstanceState p;p.id=j.string_at("id");
    p.model=existing_asset(j,"model");p.material=existing_asset(j,"material");
    if(auto v=j.find("shaderProfile"))p.shader_profile=native_viewer::parse_model_shader_profile(v->as_string());
    if(auto v=j.find("position"))p.position=vector_value(*v);
    if(auto v=j.find("rotation"))p.rotation=vector_value(*v);
    if(auto v=j.find("mirrorX"))p.mirror_x=v->as_bool();
    if(auto v=j.find("transientModel"))p.transient_model=v->as_bool();
    if(auto v=j.find("buildingDefinition");v&&!v->is_null()){
        p.building_definition=existing_asset(j,"buildingDefinition");
        if(_wcsicmp(std::filesystem::u8path(p.building_definition).extension().c_str(),L".ini")!=0)
            throw std::invalid_argument("buildingDefinition must point to a building INI");
    }
    if(j.find("scale"))p.scale=number(j,"scale");
    if(auto v=j.find("meshPart")){if(!v->is_integer()||v->as_int64()< -1||v->as_int64()>65535)throw std::invalid_argument("Invalid mesh part");p.mesh_part=static_cast<int>(v->as_int64());}
    // Same window pass as renderconfig.ini buildings in XML scenes. Without a
    // separate window mesh the night material replaces the main mesh's skin.
    if(auto v=j.find("emissiveMaterial");v&&!v->is_null()){
        if(p.shader_profile!=native_viewer::ModelShaderProfile::Generic)
            throw std::invalid_argument("emissiveMaterial requires a generic building model");
        p.emissive_material=existing_asset(j,"emissiveMaterial");
    }
    if(auto v=j.find("emissiveModel");v&&!v->is_null()){
        if(p.emissive_material.empty()||p.mesh_part!=-1)
            throw std::invalid_argument("emissiveModel requires emissiveMaterial and a whole building mesh");
        p.emissive_model=existing_asset(j,"emissiveModel");
    }
    if(auto v=j.find("axisScale");v&&!v->is_null())p.axis_scale=vector_value(*v);
    if(auto v=j.find("seasonalMaterials");v&&!v->is_null()){
        if(!v->is_object())throw std::runtime_error("seasonalMaterials must contain grow, harvest and winter material paths");
        p.seasonal_materials={existing_asset(*v,"grow"),existing_asset(*v,"harvest"),existing_asset(*v,"winter")};
    }
    return p;
}
native_viewer::BridgeAssetPlacement bridge_asset_value(const Json& request) {
    native_viewer::BridgeAssetPlacement bridge;
    bridge.half_length=number(request,"halfLength");
    bridge.bank_elevation=number(request,"bankElevation");
    native_viewer::validate_bridge_asset_terrain({bridge.half_length,bridge.bank_elevation});
    bridge.curved_alignment=request.at("curvedAlignment").as_bool();
    bridge.smooth_curves=request.at("smoothCurves").as_bool();
    auto optional_number=[&](const char* key)->std::optional<float>{
        const auto* value=request.find(key);
        if(!value||value->is_null())return std::nullopt;
        return number(request,key);
    };
    bridge.pillar_spacing=optional_number("pillarSpacing");
    bridge.pillar_distance=optional_number("pillarDistance");
    bridge.pillar_end_clearance=optional_number("pillarEndClearance");
    bridge.deck_vertical_offset=optional_number("deckVerticalOffset");
    bridge.minimum_radius=optional_number("minimumRadius");
    bridge.surface_vertical_offset=number(request,"surfaceVerticalOffset",true);
    const auto& offsets=request.at("sideOffsets");
    if(!offsets.is_array()||(!offsets.items().empty()&&offsets.items().size()!=2))
        throw std::invalid_argument("Provide both bridge side offsets or an empty array.");
    for(const auto& offset:offsets.items()) {
        const double value=offset.as_number();
        if(!std::isfinite(value)||std::abs(value)>1000000)throw std::invalid_argument("Invalid bridge side offset");
        bridge.side_offsets.push_back(static_cast<float>(value));
    }
    bridge.allow_merge=!bridge.side_offsets.empty();
    const auto& roles=request.at("instances");
    const std::map<std::string,std::optional<native_viewer::ModelInstanceState>*> slots{
        {"bridge-primary",&bridge.primary},{"bridge-secondary",&bridge.secondary},
        {"bridge-pillar",&bridge.pillar},{"bridge-primary-side",&bridge.primary_side},
        {"bridge-secondary-side",&bridge.secondary_side}
    };
    if(!roles.is_array()||roles.items().size()>slots.size())throw std::invalid_argument("Expected the bridge type's model roles");
    for(const auto& role:roles.items()){
        auto model=model_instance_value(role);
        const auto slot=slots.find(model.id);
        if(slot==slots.end()||slot->second->has_value())
            throw std::invalid_argument("Unknown or duplicate bridge model role: "+model.id);
        slot->second->emplace(std::move(model));
    }
    return bridge;
}
std::vector<native_viewer::RoadPreviewLayer> surface_layers_value(const Json& values, const native_viewer::EnhancedVisuals& visuals){
    if(!values.is_array()||values.items().size()>4096)throw std::runtime_error("layers must be an array of at most 4096 surface layers");
    std::vector<native_viewer::RoadPreviewLayer> layers;layers.reserve(values.items().size());
    std::set<std::string> ids;std::size_t vertex_count{},index_count{};
    for(const auto& value:values.items()){
        native_viewer::RoadPreviewLayer layer;layer.id=value.string_at("id");layer.native_uv=true;
        if(layer.id.empty()||layer.id.size()>128||!ids.insert(layer.id).second)throw std::runtime_error("Invalid or duplicate surface layer identity");
        if(auto v=value.find("materialIsTexture"))layer.material_is_texture=v->as_bool();
        layer.material_path=std::filesystem::u8path(value.string_at("material"));
        if(layer.material_is_texture)layer.material_path=visuals.texture_path(layer.material_path);
        if(!layer.material_path.is_absolute()||!std::filesystem::is_regular_file(layer.material_path))
            throw std::runtime_error("material must name an existing absolute asset path");
        if(auto v=value.find("shaderProfile"))layer.shader_profile=native_viewer::parse_surface_shader_profile(v->as_string());
        if(auto v=value.find("textureRotationDegrees")){
            if(!v->is_integer()||v->as_int64()<0||v->as_int64()>270||v->as_int64()%90)
                throw std::runtime_error("textureRotationDegrees must be 0, 90, 180 or 270");
            layer.texture_rotation_degrees=static_cast<std::uint16_t>(v->as_int64());
        }
        const auto& vertices=value.at("vertices");const auto& indices=value.at("indices");
        if(!vertices.is_array()||vertices.items().empty()||!indices.is_array()||indices.items().empty()||indices.items().size()%3)
            throw std::runtime_error("Surface layers require vertices and complete index triangles");
        vertex_count+=vertices.items().size();index_count+=indices.items().size();
        if(vertex_count>1000000||index_count>3000000)throw std::runtime_error("Surface geometry limit exceeded");
        layer.vertices.reserve(vertices.items().size());layer.indices.reserve(indices.items().size());
        for(const auto& v:vertices.items()){
            native_viewer::RoadPreviewVertex vertex{number(v,"x"),number(v,"y"),number(v,"z"),number(v,"u"),number(v,"v"),
                v.find("tangentX")?number(v,"tangentX"):1.f,number(v,"tangentZ",true)};
            if(v.find("normalX"))vertex.normal_x=number(v,"normalX");
            if(v.find("normalY"))vertex.normal_y=number(v,"normalY");
            if(v.find("normalZ"))vertex.normal_z=number(v,"normalZ");
            if(v.find("tangentY"))vertex.tangent_y=number(v,"tangentY");
            if(v.find("alpha")){vertex.alpha=number(v,"alpha");if(vertex.alpha<0||vertex.alpha>1)throw std::runtime_error("Surface alpha must be within 0..1");}
            layer.vertices.push_back(vertex);
        }
        for(const auto& index:indices.items()){
            if(!index.is_integer()||index.as_int64()<0||static_cast<std::uint64_t>(index.as_int64())>=layer.vertices.size())
                throw std::runtime_error("Surface index must be an integer within the vertex array");
            layer.indices.push_back(static_cast<std::uint32_t>(index.as_int64()));
        }
        layers.push_back(std::move(layer));
    }
    return layers;
}
native_viewer::PrimitiveState primitive_value(const Json& j){
    native_viewer::PrimitiveState p;p.id=j.string_at("id");p.type=j.string_at("type");
    if(auto v=j.find("position"))p.position=vector_value(*v);
    if(auto v=j.find("rotation"))p.rotation=vector_value(*v);
    if(auto v=j.find("dimensions"))p.dimensions=vector_value(*v);
    if(auto v=j.find("color"))p.color={number(*v,"r"),number(*v,"g"),number(*v,"b"),number(*v,"a")};
    if(auto v=j.find("visible"))p.visible=v->as_bool();
    if(auto v=j.find("pickable"))p.pickable=v->as_bool();
    if(auto v=j.find("depthTest"))p.depth_test=v->as_bool();
    return p;
}
native_viewer::BillboardState billboard_value(const Json& j){
    native_viewer::BillboardState b;b.id=j.string_at("id");if(auto v=j.find("texture"))b.texture=v->as_string();
    if(auto v=j.find("style")){
        const auto& style=v->as_string();
        if(style=="lampGlow")b.style=native_viewer::BillboardStyle::LampGlow;
        else if(style=="groundLight")b.style=native_viewer::BillboardStyle::GroundLight;
        else if(style=="signalGlow"){
            b.style=native_viewer::BillboardStyle::SignalGlow;
            b.forward=vector_value(j.at("forward"));
        }else if(style!="sprite")throw std::runtime_error("Unknown billboard style");
    }
    if(j.find("strength"))b.strength=number(j,"strength");
    if(auto v=j.find("flashPhase");v&&!v->is_null()){
        const auto phase=v->as_int64();
        if(phase!=0&&phase!=1)throw std::invalid_argument("Flashing signal lights require phase 0 or 1");
        b.flash_phase=static_cast<int>(phase);
    }
    b.position=vector_value(j.at("position"));b.width=number(j,"width");b.height=number(j,"height");
    if(auto v=j.find("color"))b.color={number(*v,"r"),number(*v,"g"),number(*v,"b"),number(*v,"a")};
    if(auto v=j.find("visible"))b.visible=v->as_bool();
    if(auto v=j.find("pickable"))b.pickable=v->as_bool();
    if(auto v=j.find("depthTest"))b.depth_test=v->as_bool();return b;
}
struct WindowOwner{HWND value{};~WindowOwner(){if(value)DestroyWindow(value);}};
struct HandleOwner{HANDLE value{};~HandleOwner(){if(value)CloseHandle(value);}};

// The viewer is a GUI executable. Keep redirected output as UTF-8 for callers
// and use wide text when invoked from a Windows console.
void write_cli_line(DWORD stream, std::string line) {
    HANDLE handle=GetStdHandle(stream);
    if(!handle || handle==INVALID_HANDLE_VALUE){
        AttachConsole(ATTACH_PARENT_PROCESS);
        handle=GetStdHandle(stream);
    }
    line+="\r\n";
    DWORD written{},mode{};
    if(GetConsoleMode(handle,&mode)){
        const int count=MultiByteToWideChar(CP_UTF8,0,line.data(),static_cast<int>(line.size()),nullptr,0);
        std::wstring wide(count,L'\0');
        MultiByteToWideChar(CP_UTF8,0,line.data(),static_cast<int>(line.size()),wide.data(),count);
        WriteConsoleW(handle,wide.data(),count,&written,nullptr);
    }else if(handle && handle!=INVALID_HANDLE_VALUE){
        WriteFile(handle,line.data(),static_cast<DWORD>(line.size()),&written,nullptr);
    }
}

std::filesystem::path surface_sheet_destination(const std::filesystem::path& requested,
                                                const std::filesystem::path& model) {
    auto path=requested;
    if(path.empty()){
        const auto stamp=std::chrono::system_clock::now().time_since_epoch().count();
        path=std::filesystem::temp_directory_path()/L"WorldOverhaul/surface-previews"/
             ((model.empty() ? L"road-" : L"model-")+std::to_wstring(stamp)+L"-"+std::to_wstring(GetCurrentProcessId())+L".png");
    }else if(!model.empty() && (std::filesystem::is_directory(path) ||
             (path.extension().empty() && !std::filesystem::exists(path)))){
        path/=model.stem().wstring()+L"_sheet.png";
    }
    if(_wcsicmp(path.extension().c_str(),L".png")!=0)
        throw std::invalid_argument(model.empty() ? "--out or --output requires a PNG filename" :
            "--out or --output requires a PNG filename or a folder (use a trailing slash for a new folder with a dot in its name)");
    if(std::filesystem::exists(path))throw std::invalid_argument("The output file already exists. Choose a new PNG filename.");
    std::filesystem::create_directories(path.parent_path());
    return path.lexically_normal();
}

native_viewer::ModelShaderProfile preview_profile(const std::filesystem::path& model,
                                                std::optional<native_viewer::ModelShaderProfile> requested) {
    if(requested)return *requested;
    return native_viewer::is_vehicle_model(model) ? native_viewer::ModelShaderProfile::Vehicle :
                                                  native_viewer::ModelShaderProfile::Generic;
}

constexpr auto sheet_usage =
    "Use --road <material.mtl> --name <comparison> for road comparison shots, "
    "or --vehicle <script.ini> [--cargo <resource> --fill <0..1>] [--animation <role>] [--out <sheet.png>] "
    "or --road <material.mtl> [--out <sheet.png>] or --model <file.nmf> <file.mtl> "
    "[--model-shader vehicle|generic] [--out <sheet.png or folder>] [--game-root <directory>]. "
    "--output is an alias for --out. Both sheets accept --world-lights <file.json>. "
    "Road sheets accept --road-heading <degrees>, --enable lines for solid edges and a dashed centre, "
    "--marker <marker.mtl> to draw those lines with a custom material, "
    "--no-divider for adjoining lanes, and --no-lights to omit streetlights.";
}

int WINAPI wWinMain(HINSTANCE instance,HINSTANCE,PWSTR,int show){
    int argc=0;LPWSTR* argv=CommandLineToArgvW(GetCommandLineW(),&argc);
    std::filesystem::path diagnostic_path,world_lights_file,scene_file;
    std::filesystem::path root,startup,model,material,road,road_source,rail,rail_source,bridge,bridge_source,content_root,tree_catalogue_path;
    std::wstring road_era=L"default";float road_length=native_viewer::default_road_length_meters;
    std::wstring rail_era=L"default";float rail_length=200;std::string rail_form="auto";
    std::wstring bridge_era=L"default";float bridge_length=200,bridge_height=6,bridge_display_height=6;
    bool road_junction_scene=false;
    std::string initial_mode="Free";
    std::optional<native_viewer::ModelShaderProfile> initial_model_shader;
    auto initial_terrain=native_viewer::TerrainPreset::Flat;
    std::optional<native_viewer::WaterState> initial_water;
    std::optional<float> initial_time;
    std::optional<native_viewer::GamePhase> initial_phase;
    unsigned frame_limit=0,width=1100,height=760,requested_frames=0;
    bool height_explicit=false;
    std::filesystem::path capture_frame_path;
    std::filesystem::path surface_preview_material;
    std::filesystem::path sheet_model,sheet_material,sheet_output,vehicle_script;
    auto vehicle_options=Json::Object();
    std::optional<std::wstring> comparison_name;
    std::optional<float> road_sheet_heading;
    std::optional<native_viewer::RoadComparison> comparison;
    bool sheet_mode=false;
    native_viewer::RoadSheetOptions road_sheet_options;
    HWND parent=nullptr;
    bool automatic=false,stdio_mode=false,initial_underground=false,initial_top=false,initial_night=false,trees_enabled=false,preview_fog=false;
    std::unique_ptr<native_viewer::CommandServer> commands;
    try{
        native_viewer::OrbitCursor orbit_cursor;point_orbit_cursor=orbit_cursor.get();
        native_viewer::OrbitCursor eye_cursor(native_viewer::OrbitCursor::Style::Eye);ground_eye_cursor=eye_cursor.get();
        wchar_t executable_name[32768]{};
        if(!GetModuleFileNameW(nullptr,executable_name,32768))throw std::runtime_error("Cannot locate viewer executable.");
        const auto executable_directory=std::filesystem::path(executable_name).parent_path();
        diagnostic_path=executable_directory/"native-viewer-error.log";
        const auto has_operand=[&](int i) {
            return i<argc && argv[i][0] && !std::wstring_view(argv[i]).starts_with(L"--");
        };
        const auto is_sheet_output=[](std::wstring_view arg) {
            return arg==L"--out" || arg==L"--output";
        };
        // Recognize automation before parsing so malformed API arguments never show a modal dialog.
        for(int i=1;i<argc;++i){
            const std::wstring_view arg=argv[i];
            if(arg==L"--stdio")stdio_mode=automatic=true;
            if(arg==L"--road-surface-preview"){initial_mode="center-orbit";interactive=true;}
            // --road <definition.ini> is also the interactive editor's entry point.
            const bool road_mtl = arg==L"--road" && i+1<argc &&
                _wcsicmp(std::filesystem::path(argv[i+1]).extension().c_str(),L".mtl")==0;
            // The adjacent two-path form is a sheet. The explicit --material
            // option stays on the ordinary model/API path.
            const bool positional_model = arg==L"--model" && has_operand(i+1) && has_operand(i+2);
            if(arg==L"--surface-sheet" || arg==L"--cube" || is_sheet_output(arg) || arg==L"--name" || arg==L"--road-heading" || arg==L"--no-divider" || arg==L"--no-lights" || arg==L"--enable" || arg==L"--marker" || road_mtl || positional_model)
                sheet_mode=automatic=hidden=true;
        }
        if(sheet_mode && stdio_mode)throw std::invalid_argument("A material sheet is a standalone command and cannot use --stdio");
        if(stdio_mode)commands=std::make_unique<native_viewer::CommandServer>();
        for(int i=1;i<argc;++i){
            const std::wstring arg=argv[i];
            if(arg==L"--cube")throw std::invalid_argument("Use --model <file.nmf> <file.mtl> for model sheets.");
            if(arg==L"--vehicle"||(arg==L"--model"&&has_operand(i+1)&&
               _wcsicmp(std::filesystem::path(argv[i+1]).extension().c_str(),L".ini")==0)){
                if(!vehicle_script.empty()||!sheet_material.empty()||!has_operand(i+1))
                    throw std::invalid_argument("Select one vehicle script.ini");
                vehicle_script=std::filesystem::absolute(argv[++i]);
                const auto path=vehicle_script.u8string();
                vehicle_options.set("vehicleScript",Json::String({path.begin(),path.end()}));
                if(sheet_mode){
                    sheet_model=vehicle_script.parent_path()/"main.nmf";
                    sheet_material=vehicle_script.parent_path()/"material.mtl";
                }
                continue;
            }
            if(arg==L"--cargo"||arg==L"--animation"||arg==L"--sound-role"||arg==L"--speed-kmh"||arg==L"--fill"){
                const char* key=arg==L"--cargo"?"cargo":arg==L"--animation"?"animationRole":
                                arg==L"--sound-role"?"soundRole":arg==L"--speed-kmh"?"speedKmh":"fill";
                if(vehicle_options.has(key)||!has_operand(i+1))throw std::invalid_argument(std::string("Expected one ")+key);
                const std::wstring value=argv[++i];
                if(arg==L"--speed-kmh"||arg==L"--fill"){
                    std::size_t end{};
                    const auto n=std::stod(value,&end);
                    if(end!=value.size()||!std::isfinite(n))throw std::invalid_argument("Invalid vehicle number");
                    vehicle_options.set(key,Json::Number(n));
                }else vehicle_options.set(key,Json::String({value.begin(),value.end()}));
                continue;
            }
            if(sheet_mode && arg==L"--marker"){
                if(!road_sheet_options.marker_material.empty() || !has_operand(i+1))
                    throw std::invalid_argument("Pass one .mtl file after --marker.");
                road_sheet_options.marker_material=std::filesystem::absolute(argv[++i]);
                continue;
            }
            if(sheet_mode && arg==L"--enable"){
                if(road_sheet_options.include_lines || !has_operand(i+1) || std::wstring_view(argv[i+1])!=L"lines")
                    throw std::invalid_argument("Use --enable lines once to add road markings.");
                ++i;
                road_sheet_options.include_lines=true;
                continue;
            }
            if(sheet_mode && arg!=L"--road" && arg!=L"--model" && arg!=L"--model-shader" && !is_sheet_output(arg) && arg!=L"--name" && arg!=L"--road-heading" && arg!=L"--no-divider" && arg!=L"--no-lights" && arg!=L"--game-root" && arg!=L"--hidden" && arg!=L"--world-lights")
                throw std::invalid_argument(sheet_usage);
            if(arg==L"--stdio")continue;
            if(arg==L"--game-root" && has_operand(i+1))root=argv[++i];
            else if(arg==L"--scene"){
                if(!scene_file.empty()||!has_operand(i+1))throw std::invalid_argument("Pass one XML file after --scene");
                scene_file=std::filesystem::absolute(argv[++i]);
            }
            else if(arg==L"--world-lights"){
                if(!world_lights_file.empty()||!has_operand(i+1))throw std::invalid_argument("Pass one JSON file after --world-lights");
                world_lights_file=std::filesystem::absolute(argv[++i]);
            }
            else if(sheet_mode && (arg==L"--road" || arg==L"--model")){
                if(!sheet_material.empty())
                    throw std::invalid_argument("Choose one surface sheet: --road <file.mtl> or --model <file.nmf> <file.mtl>.");
                if(arg==L"--model"){
                    if(!has_operand(i+1) || !has_operand(i+2))
                        throw std::invalid_argument("Pass an NMF and an MTL after --model to capture a sheet.");
                    sheet_model=std::filesystem::absolute(argv[++i]);
                }else if(!has_operand(i+1)){
                    throw std::invalid_argument("Pass an MTL after --road to capture a sheet.");
                }
                sheet_material=std::filesystem::absolute(argv[++i]);
            }
            else if(sheet_mode && is_sheet_output(arg)){
                if(!sheet_output.empty() || !has_operand(i+1))throw std::invalid_argument("Pass one output path using --out or --output.");
                sheet_output=std::filesystem::absolute(argv[++i]);
            }
            else if(sheet_mode && arg==L"--name"){
                if(comparison_name || i+1>=argc || std::wstring_view(argv[i+1]).starts_with(L"--"))
                    throw std::invalid_argument("Pass one comparison folder name after --name");
                comparison_name=argv[++i];
            }
            else if(sheet_mode && arg==L"--road-heading"){
                if(road_sheet_heading || i+1>=argc || std::wstring_view(argv[i+1]).starts_with(L"--"))
                    throw std::invalid_argument("Pass one angle in degrees after --road-heading");
                road_sheet_heading=argument_road_heading(argv[++i]);
            }
            else if(sheet_mode && arg==L"--no-divider")road_sheet_options.include_divider=false;
            else if(sheet_mode && arg==L"--no-lights")road_sheet_options.include_streetlights=false;
            else if(arg==L"--model" && has_operand(i+1))model=std::filesystem::absolute(argv[++i]);
            else if(arg==L"--material" && has_operand(i+1))material=std::filesystem::absolute(argv[++i]);
            else if(arg==L"--model-shader"){
                if(initial_model_shader || !has_operand(i+1))throw std::invalid_argument("Pass one profile after --model-shader.");
                const std::wstring value=argv[++i];
                initial_model_shader=native_viewer::parse_model_shader_profile(std::string(value.begin(),value.end()));
            }
            else if(arg==L"--terrain" && i+1<argc){const std::wstring value=argv[++i];initial_terrain=native_viewer::parse_terrain_preset(std::string(value.begin(),value.end()));}
            else if(arg==L"--water"){if(!initial_water)initial_water=native_viewer::WaterState{};initial_water->enabled=true;}
            else if(arg==L"--no-water"){if(!initial_water)initial_water=native_viewer::WaterState{};initial_water->enabled=false;}
            else if(arg==L"--water-level" && i+1<argc){if(!initial_water)initial_water=native_viewer::WaterState{};initial_water->level=argument_water_level(argv[++i]);initial_water->enabled=true;}
            else if(arg==L"--camera-mode" && i+1<argc){const std::wstring v=argv[++i];if(v==L"Free")initial_mode="Free";else if(v==L"Off")initial_mode="Off";else if(v==L"Orbit")initial_mode="Orbit";else if(v==L"Ground")initial_mode="Ground";else if(v==L"FirstPersonEditor")initial_mode="FirstPersonEditor";else if(v==L"ZoomOnly"||v==L"Zoom only")initial_mode="ZoomOnly";else if(v==L"PointOrbit"||v==L"point-orbit")initial_mode="point-orbit";else if(v==L"CenterOrbit"||v==L"center-orbit")initial_mode="center-orbit";else throw std::runtime_error("Camera mode must be Free, Off, Orbit, ZoomOnly, point-orbit, center-orbit, Ground or FirstPersonEditor");}
            else if(arg==L"--camera-start" && i+1<argc){if(std::wstring(argv[++i])!=L"top")throw std::runtime_error("Camera start must be top");initial_top=true;}
            else if(arg==L"--lighting" && i+1<argc){const std::wstring v=argv[++i];if(v!=L"night"&&v!=L"day")throw std::runtime_error("Lighting must be day or night");initial_night=v==L"night";}
            else if(arg==L"--time" && i+1<argc)initial_time=native_viewer::parse_time_of_day(lighting_argument(argv[++i]));
            else if(arg==L"--phase" && i+1<argc)initial_phase=native_viewer::parse_game_phase(lighting_argument(argv[++i]));
            else if(arg==L"--content-root" && i+1<argc)content_root=std::filesystem::absolute(argv[++i]);
            else if(arg==L"--road" && i+1<argc)road=std::filesystem::absolute(argv[++i]);
            else if(arg==L"--road-surface-preview" && i+1<argc)surface_preview_material=std::filesystem::absolute(argv[++i]);
            else if(arg==L"--road-source" && i+1<argc)road_source=std::filesystem::absolute(argv[++i]);
            else if(arg==L"--rail" && i+1<argc)rail=std::filesystem::absolute(argv[++i]);
            else if(arg==L"--rail-source" && i+1<argc)rail_source=std::filesystem::absolute(argv[++i]);
            else if(arg==L"--rail-era" && i+1<argc)rail_era=argv[++i];
            else if(arg==L"--rail-length" && i+1<argc)rail_length=std::stof(argv[++i]);
            else if(arg==L"--rail-form" && i+1<argc){const std::wstring value=argv[++i];rail_form.assign(value.begin(),value.end());}
            else if(arg==L"--bridge" && i+1<argc)bridge=std::filesystem::absolute(argv[++i]);
            else if(arg==L"--bridge-source" && i+1<argc)bridge_source=std::filesystem::absolute(argv[++i]);
            else if(arg==L"--bridge-era" && i+1<argc)bridge_era=argv[++i];
            else if(arg==L"--bridge-length" && i+1<argc)bridge_length=std::stof(argv[++i]);
            else if(arg==L"--bridge-height" && i+1<argc)bridge_height=std::stof(argv[++i]);
            else if(arg==L"--tree-catalogue" && i+1<argc){tree_catalogue_path=std::filesystem::absolute(argv[++i]);trees_enabled=true;}
            else if(arg==L"--trees")trees_enabled=true;
            else if(arg==L"--road-era" && i+1<argc)road_era=argv[++i];
            else if(arg==L"--road-length" && i+1<argc)road_length=std::stof(argv[++i]);
            else if(arg==L"--road-junctions")road_junction_scene=true;
            else if(arg==L"--preview-fog")preview_fog=true;
            else if(arg==L"--interactive")interactive=true;
            else if(arg==L"--hidden")hidden=automatic=true;
            else if(arg==L"--underground")initial_underground=true;
            else if(arg==L"--frames" && i+1<argc){frame_limit=std::stoul(argv[++i]);automatic=true;}
            else if(arg==L"--capture-frame" && i+1<argc)capture_frame_path=std::filesystem::absolute(argv[++i]);
            else if(arg==L"--width" && i+1<argc)width=argument_dimension(argv[++i]);
            else if(arg==L"--height" && i+1<argc){height=argument_dimension(argv[++i]);height_explicit=true;}
            else if(arg==L"--startup" && i+1<argc)startup=std::filesystem::absolute(argv[++i]);
            else if(arg==L"--parent-hwnd" && i+1<argc){
                const std::wstring text=argv[++i];std::size_t end=0;
                parent=reinterpret_cast<HWND>(static_cast<std::uintptr_t>(std::stoull(text,&end,10)));
                if(end!=text.size() || !parent || !IsWindow(parent))throw std::runtime_error("--parent-hwnd must identify a live window");
                embedded=true;automatic=true;
            }
            else throw std::runtime_error(std::string("Usage: NativeViewer [--game-root path] [--scene file.xml] [--stdio] [--parent-hwnd decimal] [--width n --height n] [--startup jsonl] [--frames n]. ")+sheet_usage);
        }
        LocalFree(argv);argv=nullptr;
        if(!vehicle_script.empty()){
            if(!model.empty()||!material.empty()||(initial_model_shader&&*initial_model_shader!=native_viewer::ModelShaderProfile::Vehicle))
                throw std::invalid_argument("Vehicle scripts select the body, material and vehicle shader");
            initial_model_shader=native_viewer::ModelShaderProfile::Vehicle;
        }else if(!vehicle_options.members().empty())throw std::invalid_argument("Vehicle options require a script.ini");
        if(initial_phase && initial_time)throw std::invalid_argument("Choose either --phase or --time");
        if(sheet_mode){
            const bool model_sheet=!sheet_model.empty();
            const bool road_sheet=!model_sheet && _wcsicmp(sheet_material.extension().c_str(),L".mtl")==0;
            if(initial_model_shader && (!model_sheet || (*initial_model_shader!=native_viewer::ModelShaderProfile::Vehicle &&
                                                         *initial_model_shader!=native_viewer::ModelShaderProfile::Generic)))
                throw std::invalid_argument("Only model sheets accept --model-shader, with vehicle or generic.");
            if(!road_sheet_options.include_streetlights && !road_sheet)
                throw std::invalid_argument("--no-lights requires --road <material.mtl>");
            if(!road_sheet_options.include_divider && !road_sheet)
                throw std::invalid_argument("--no-divider requires --road <material.mtl>");
            if(road_sheet_options.include_lines && !road_sheet)
                throw std::invalid_argument("--enable lines requires --road <material.mtl>");
            if(const auto& marker=road_sheet_options.marker_material; !marker.empty()){
                if(!road_sheet)throw std::invalid_argument("--marker requires --road <material.mtl>");
                if(_wcsicmp(marker.extension().c_str(),L".mtl")!=0 || !std::filesystem::is_regular_file(marker))
                    throw std::invalid_argument("--marker requires an existing .mtl file.");
                road_sheet_options.include_lines=true;
            }
            if(road_sheet_heading && !road_sheet)
                throw std::invalid_argument("--road-heading requires --road <material.mtl>");
            if(sheet_material.empty())throw std::invalid_argument(sheet_usage);
            if(_wcsicmp(sheet_material.extension().c_str(),L".mtl")!=0 || !std::filesystem::is_regular_file(sheet_material))
                throw std::invalid_argument("A surface sheet requires an existing .mtl file.");
            if(model_sheet && (_wcsicmp(sheet_model.extension().c_str(),L".nmf")!=0 ||
                !std::filesystem::is_regular_file(sheet_model)))
                throw std::invalid_argument("A model sheet requires an existing .nmf file.");
            if(comparison_name && (model_sheet || !sheet_output.empty()))
                throw std::invalid_argument("--name requires a road material and writes viewer_sheet.png automatically. Omit --out and --output.");
            if(!comparison_name)sheet_output=surface_sheet_destination(sheet_output,sheet_model);
            if(!root.empty())root=std::filesystem::absolute(root);
            width=comparison_name?2560:640;
            height=comparison_name?1600:400;
            initial_mode="Off";
        }
        if((!scene_file.empty()?1:0)+(!road.empty()?1:0)+(!rail.empty()?1:0)+(!bridge.empty()?1:0)+(!model.empty()||!vehicle_script.empty()?1:0)+(!surface_preview_material.empty()?1:0)>1)
            throw std::runtime_error("Choose only one of --scene, --road, --rail, --bridge, --model, --vehicle or --road-surface-preview");
        if(!scene_file.empty()&&(initial_time||initial_phase||initial_night||initial_water||initial_terrain!=native_viewer::TerrainPreset::Flat))
            throw std::invalid_argument("Set the scene world and time in the XML file");
        if((!road.empty()||!rail.empty()||!bridge.empty())&&initial_top&&!height_explicit)height=350;
        if(!capture_frame_path.empty()) {
            if(!frame_limit || _wcsicmp(capture_frame_path.extension().c_str(),L".png")!=0 ||
                std::filesystem::exists(capture_frame_path) || !std::filesystem::is_directory(capture_frame_path.parent_path()))
                throw std::runtime_error("--capture-frame needs --frames > 0 and a new .png path in an existing directory");
        }
        HandleOwner parent_process;
        if(parent){DWORD pid=0;GetWindowThreadProcessId(parent,&pid);parent_process.value=OpenProcess(SYNCHRONIZE,FALSE,pid);
            if(!parent_process.value)throw std::runtime_error("Cannot monitor the parent window's process");}
        if(root.empty())for(auto candidate=executable_directory;!candidate.empty();candidate=candidate.parent_path()){
            if(std::filesystem::exists(candidate/"C3DDLL64.dll")){root=candidate;break;}
            if(candidate==candidate.root_path())break;
        }
        if(root.empty()||!root.is_absolute())throw std::runtime_error("An absolute --game-root is required.");
        root=std::filesystem::canonical(root);
        if(!std::filesystem::exists(root/"C3DDLL64.dll")||!std::filesystem::exists(root/"media_soviet/terrain_editor/script.ini"))
            throw std::runtime_error("Selected installation lacks C3DDLL64.dll or terrain_editor assets.");
        if(comparison_name){
            comparison.emplace(root,*comparison_name);
            sheet_output=comparison->sheet_path();
        }
        // Match the managed host before creating a cross-process child HWND.
        // Otherwise Windows virtualizes its origin at fractional desktop scaling.
        const auto user32=GetModuleHandleW(L"user32.dll");
        using SetDpiContext=DPI_AWARENESS_CONTEXT(WINAPI*)(DPI_AWARENESS_CONTEXT);
        using GetDpiContext=DPI_AWARENESS_CONTEXT(WINAPI*)(HWND);
        const auto set_dpi=reinterpret_cast<SetDpiContext>(GetProcAddress(user32,"SetThreadDpiAwarenessContext"));
        const auto get_dpi=reinterpret_cast<GetDpiContext>(GetProcAddress(user32,"GetWindowDpiAwarenessContext"));
        struct RestoreDpi { SetDpiContext set{};DPI_AWARENESS_CONTEXT previous{};~RestoreDpi(){if(set&&previous)set(previous);} } dpi;
        if(set_dpi){
            const auto context=parent&&get_dpi?get_dpi(parent):DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2;
            if(context){dpi.set=set_dpi;dpi.previous=set_dpi(context);}
        }
        WNDCLASSW wc{};wc.lpfnWndProc=window_proc;wc.hInstance=instance;wc.hCursor=LoadCursorW(nullptr,IDC_ARROW);wc.lpszClassName=L"WorldOverhaulNativeViewer";
        if(!RegisterClassW(&wc))throw std::runtime_error("Cannot register viewer window.");
        const DWORD style=parent?(WS_CHILD|WS_CLIPSIBLINGS|WS_CLIPCHILDREN):(WS_OVERLAPPED|WS_CAPTION|WS_SYSMENU|WS_MINIMIZEBOX);
        RECT bounds{0,0,static_cast<LONG>(width),static_cast<LONG>(height)};if(!parent)AdjustWindowRect(&bounds,style,FALSE);
        WindowOwner window{CreateWindowW(wc.lpszClassName,L"WorldOverhaul Native Viewer — starting",
            style,parent?0:CW_USEDEFAULT,parent?0:CW_USEDEFAULT,bounds.right-bounds.left,bounds.bottom-bounds.top,parent,nullptr,instance,nullptr)};
        if(!window.value)throw std::runtime_error("Cannot create viewer window.");
        native_viewer::TerrainCache terrain_cache(root);
        const native_viewer::EnhancedVisuals visuals(root,terrain_cache.directory());
        native_viewer::EngineHost engine(terrain_cache.directory(),executable_directory/"c3d-viewer.html");
        native_viewer::TerrainScene scene(terrain_cache.directory(),visuals);
        if(sheet_mode)scene.set_season(native_viewer::SceneSeason::Grow);
        scene.set_terrain_path(terrain_cache.path_for(initial_terrain,visuals));
        scene.set_viewport(width,height);
        scene.set_terrain_preset(initial_terrain);if(initial_water)scene.set_water(*initial_water);
        if(initial_phase)scene.set_phase(*initial_phase);
        else scene.set_time_of_day(initial_time.value_or(initial_night?0.f:12.f));
        engine.initialize(window.value,root,width,height);scene.initialize(engine);scene.set_underground(initial_underground);
        native_viewer::FixtureScene startup_lights;
        if(!world_lights_file.empty()){
            if(std::filesystem::file_size(world_lights_file)>1024*1024)throw std::runtime_error("World lights exceed 1 MiB");
            std::ifstream input(world_lights_file,std::ios::binary);
            if(!input)throw std::runtime_error("Cannot open world lights");
            const std::string text(std::istreambuf_iterator<char>{input},{});
            startup_lights=native_viewer::read_fixture_scene(Json::Parse(text),world_lights_file.parent_path());
            scene.replace_world_lights(startup_lights);
        }
        std::unique_ptr<native_viewer::PreparedTreeCatalogue> tree_catalogue;
        std::unique_ptr<native_viewer::ForestLayer> forest;
        std::vector<native_viewer::TreeInstanceState> tree_instances;
        std::vector<native_viewer::TreeInstanceState> road_trees;
        auto selected_season=scene.season();
        std::string loaded_tree_catalogue;
        std::filesystem::path loaded_tree_source;
        std::uint64_t tree_catalogue_revision{};
        const auto replace_forest_instances=[&](const std::vector<native_viewer::TreeInstanceState>& instances,bool refresh_catalogue){
            if(forest&&!refresh_catalogue){forest->replace_instances(instances);return;}
            const auto runtime=content_root.empty()?root/L"WorldOverhaul":content_root;
            const auto source=tree_catalogue_path.empty()?runtime/L"vfx/core/trees/trees.json":tree_catalogue_path;
            const auto read_catalogue=[&](){
                if(!std::filesystem::is_regular_file(source)||std::filesystem::file_size(source)>1024*1024)
                    throw std::runtime_error("Tree catalogue is missing or larger than 1 MiB: "+source.string());
                std::ifstream catalogue_file(source,std::ios::binary);
                if(!catalogue_file)throw std::runtime_error("Cannot read tree catalogue: "+source.string());
                return std::string(std::istreambuf_iterator<char>(catalogue_file),{});
            };
            const auto catalogue_text=read_catalogue();
            if(forest&&catalogue_text==loaded_tree_catalogue&&std::filesystem::weakly_canonical(source)==loaded_tree_source){forest->replace_instances(instances);return;}
            // Editor saves publish fresh asset filenames before changing the
            // catalogue. Keep each native import cache intact for rollback.
            const auto cache=root/L"WorldOverhaul/cache/nv-trees"/std::to_wstring(GetCurrentProcessId())/std::to_wstring(++tree_catalogue_revision);
            auto prepared=std::make_unique<native_viewer::PreparedTreeCatalogue>(native_viewer::prepare_tree_catalogue(root,source,cache));
            if(read_catalogue()!=catalogue_text)throw std::runtime_error("Tree catalogue changed while loading; retry the preview.");
            const auto prior=forest?forest->instances():std::vector<native_viewer::TreeInstanceState>{};
            auto candidate=std::make_unique<native_viewer::ForestLayer>();candidate->set_season(selected_season);
            // Forests share native quadtree slot 2, so release the old native
            // owner before importing its replacement, then restore on failure.
            if(forest)forest->shutdown();
            try{candidate->initialize(engine,scene,*prepared);candidate->replace_instances(instances);}
            catch(...){
                const auto failure=std::current_exception();candidate->shutdown();
                if(forest)try{forest->initialize(engine,scene,*tree_catalogue);forest->replace_instances(prior);}
                catch(...){running=false;throw std::runtime_error("Tree catalogue reload failed and the previous forest could not be restored");}
                std::rethrow_exception(failure);
            }
            tree_catalogue=std::move(prepared);forest=std::move(candidate);loaded_tree_catalogue=catalogue_text;loaded_tree_source=std::filesystem::weakly_canonical(source);
        };
        const auto combined_trees=[&](const std::vector<native_viewer::TreeInstanceState>& road){
            auto result=tree_instances;result.insert(result.end(),road.begin(),road.end());return result;
        };
        if(trees_enabled)replace_forest_instances({},true);
        native_viewer::BillboardLayer billboards;
        const auto billboard_constants=(content_root.empty()?root/L"WorldOverhaul":content_root)/L"config/infrastructure/builder_constants.ini";
        billboards.initialize(engine,billboard_constants);
        billboards.set_ground_queries([&](float x,float z){return scene.terrain_height(x,z);},[&](float x,float z){return scene.terrain_normal(x,z);});
        auto roads=std::make_unique<native_viewer::RoadLayer>(terrain_cache.directory(),visuals);roads->initialize(engine);
        std::string road_path;std::filesystem::path road_source_path;std::vector<std::string> road_lights;
        std::vector<native_viewer::PreviewRoute> motion_routes;
        std::optional<native_viewer::SceneFile> active_scene;
        // Resolve hosts only when fixtures or the scene change. A moving head
        // reuses the same base even in a forest of thousands of trees.
        scene.set_fixture_hosts(content_root.empty()?root/L"WorldOverhaul":content_root,
          [&](const native_viewer::Fixture& fixture, native_viewer::FixtureAnchor& anchor){
            if(active_scene){
                const auto& segments=active_scene->segments;
                auto it=std::ranges::find(segments,fixture.building,&native_viewer::SceneSegment::id);
                if(it!=segments.end()){
                    anchor=native_viewer::network_anchor(*it,segments,fixture.host_station,scene);
                    return true;
                }
            }
            if(fixture.host_station)return false;
            for(const auto* trees:{&tree_instances,&road_trees}){
                auto tree=std::ranges::find(*trees,fixture.building,&native_viewer::TreeInstanceState::id);
                if(tree==trees->end())continue;
                anchor.building[12]=tree->position.x;
                anchor.building[13]=tree->position.y;
                anchor.building[14]=tree->position.z;
                return true;
            }
            return false;
        });
        native_viewer::SceneGrass scene_grass;
        bool xml_lights_loaded=false;
        const auto leave_xml_scene=[&](){
            active_scene.reset();scene_grass={};scene.clear_citizens();scene.set_scene_camera(nullptr);
            scene.clear_flowing_water();
            if(xml_lights_loaded){
                scene.replace_world_lights(startup_lights);
                xml_lights_loaded=false;
            }
        };
        const auto forget_network=[&](){
            scene.fixture_hosts_changed();
            leave_xml_scene();
            road_path.clear();road_source_path.clear();
            motion_routes.clear();scene.clear_vehicle_motion();
        };
        // Road and rail previews share resource owners; this tag identifies
        // the active definition without maintaining a second scene lifecycle.
        bool rail_loaded=false,bridge_loaded=false,footpath_loaded=false,rail_tunnel_loaded=false;
        std::vector<native_viewer::ModelInstanceState> road_base_instances;
        std::array<std::vector<native_viewer::ModelInstanceState>,3> road_citizen_instances;
        std::vector<std::string> road_user_diagnostics;
        scene.set_preview_fog(preview_fog,road_length,20);
        std::optional<native_viewer::ModelBounds> road_surface_bounds;
        std::vector<native_viewer::BillboardState> road_light_states;float road_light_factor=-1;
        std::vector<native_viewer::BillboardState> asset_light_states;float asset_light_factor=-1;
        std::uint64_t road_scene_revision{};
        std::optional<std::uint64_t> rail_class_preview_revision;
        bool basic_class_view=false;
        std::map<std::string,native_viewer::ModelBounds> rail_class_focus;
        std::optional<std::uint64_t> surface_preview_revision,asset_preview_revision;
        std::optional<native_viewer::ModelBounds> bridge_asset_bounds;
        std::optional<std::uint64_t> bridge_asset_revision;
        std::optional<native_viewer::ModelBounds> electricity_line_bounds;
        std::optional<std::uint64_t> electricity_line_revision;
        std::optional<native_viewer::TerrainPreset> electricity_return_terrain;
        std::optional<native_viewer::ModelBounds> junction_asset_bounds;
        std::optional<native_viewer::ModelBounds> junction_marking_bounds;
        std::optional<std::uint64_t> junction_asset_revision;
        std::map<std::string,native_viewer::RoadPreviewFocus> junction_focus;
        struct JunctionSignalBillboard {
            native_viewer::BillboardState billboard;
            native_viewer::JunctionSignalLens lens;
        };
        std::vector<JunctionSignalBillboard> junction_signal_billboards;
        std::optional<native_viewer::JunctionSignalSelection> junction_signal_selection;
        const auto apply_junction_signal_selection=[&](const std::optional<native_viewer::JunctionSignalSelection>& selection){
            const auto manages=[&](const std::string& id) {
                return std::any_of(junction_signal_billboards.begin(),junction_signal_billboards.end(),
                    [&](const auto& lens){return lens.billboard.id==id;});
            };
            auto next=billboards.entries();
            auto next_road_lights=road_lights;
            std::erase_if(next,[&](const auto& billboard){return manages(billboard.id);});
            std::erase_if(next_road_lights,manages);
            for(const auto& lens:junction_signal_billboards)if(lens.lens.visible(selection)) {
                next.push_back(lens.billboard);
                next_road_lights.push_back(lens.billboard.id);
            }
            billboards.replace(next);
            road_lights=std::move(next_road_lights);
        };
        const auto junction_asset_active=[&]{return junction_asset_revision==road_scene_revision && junction_asset_bounds.has_value();};
        const auto electricity_line_active=[&]{return electricity_line_revision==road_scene_revision &&
            electricity_line_bounds.has_value() && scene.terrain_preset()==native_viewer::TerrainPreset::ElectricityLine;};
        const auto bridge_asset_active=[&]{return bridge_asset_revision==road_scene_revision &&
            bridge_asset_bounds.has_value() && (scene.terrain_preset()==native_viewer::TerrainPreset::Bridge ||
            scene.terrain_preset()==native_viewer::TerrainPreset::BridgeAsset);};
        Json surface_preview_layout=Json::Null();
        const auto surface_preview_active=[&]{return surface_preview_revision==road_scene_revision;};
        std::vector<native_viewer::RoadPreviewEditTarget> road_edit_targets;
        std::map<float,float> bridge_walk_profile;
        std::map<std::string,std::size_t> road_edit_ids;
        std::set<std::string> road_edit_marker_ids;
        bool edit_marker_selection_limited{};
        native_viewer::SceneVector edit_marker_selection_eye{};
        bool hover_published{};
        auto next_hover=std::chrono::steady_clock::now();
        native_viewer::CameraController controller;
        std::optional<native_viewer::GuidewayVisibilityLimit> guideway_zoom;
        const auto clear_scene_zoom_limits=[&](){guideway_zoom.reset();controller.clear_scene_zoom_limits();};
        controller.set_ground_query([&](float x,float z){
            if(bridge_loaded&&!bridge_walk_profile.empty()&&
                (controller.mode()==native_viewer::CameraMode::Ground||controller.mode()==native_viewer::CameraMode::FirstPersonEditor)) {
                // Extend the deck height laterally for editing roadside items;
                // walking beside a railing must not drop the editor into water.
                auto next=bridge_walk_profile.lower_bound(z);
                if(next==bridge_walk_profile.begin())return next->second;
                if(next==bridge_walk_profile.end())return bridge_walk_profile.rbegin()->second;
                const auto previous=std::prev(next);
                return std::lerp(previous->second,next->second,(z-previous->first)/(next->first-previous->first));
            }
            return scene.terrain_height(x,z);
        });
        controller.set_camera(scene.camera());controller.set_mode(initial_mode);scene.set_camera(controller.camera());
        if(initial_terrain==native_viewer::TerrainPreset::Bridge) {
            // Empty bridge drafts still need a useful view of the crossing.
            // Keep these land-end bounds when lanes and structure models load.
            controller.set_bridge_view(float(width)/height);
            scene.set_camera(controller.camera());
        }
        const auto uses_mouse_orbit=[&](){return controller.mode()==native_viewer::CameraMode::PointOrbit||controller.mode()==native_viewer::CameraMode::CenterOrbit;};
        mouse_orbit_mode=uses_mouse_orbit();
        ground_mode=controller.mode()==native_viewer::CameraMode::Ground;
        editor_mode=controller.mode()==native_viewer::CameraMode::FirstPersonEditor;
        bool orbit_tip_sent=false,slide_tip_sent=false,startup_ground_tip_pending=ground_mode||editor_mode;
        const auto send_control_tip=[&](const char* tip){
            if(commands){auto event=Json::Object();event.set("event",Json::String("controlTip"));event.set("tip",Json::String(tip));commands->send(event.dump());}
        };
        native_viewer::RecordingSession recording;
        const auto refresh_title=[&]{update_window_title(window.value,controller,recording,scene.audio_zoom());};
        refresh_title();
        input_enabled=initial_mode!="Off";
        bool explicit_camera=false;
        auto reset_camera=controller.camera();
        std::optional<native_viewer::CameraState> ground_return_camera;
        std::optional<native_viewer::CameraController> editor_return_controller;
        const auto send_pick_event=[&](const char* name,int x,int y,const native_viewer::PickResult& hit,const char* button=nullptr){
            if(!commands)return;
            auto event=Json::Object();event.set("event",Json::String(name));
            if(button)event.set("button",Json::String(button));
            event.set("x",Json::Integer(x));event.set("y",Json::Integer(y));
            event.set("hitKind",Json::String(hit.kind));event.set("objectId",hit.id.empty()?Json::Null():Json::String(hit.id));
            event.set("worldPosition",hit.position?vector_json(*hit.position):Json::Null());
            auto target=Json::Null();
            if(editor_mode&&(!button||std::string_view(button)=="left"))if(const auto found=road_edit_ids.find(hit.id);found!=road_edit_ids.end()){
                const auto& entry=road_edit_targets[found->second];target=Json::Object();
                target.set("laneIndex",Json::Integer(entry.lane_index));target.set("kind",Json::String(entry.kind));
            }
            event.set("editTarget",std::move(target));event.set("sceneRevision",Json::Integer(road_scene_revision));
            commands->send(event.dump());
        };
        const auto clear_hover=[&](){
            if(hover_published)send_pick_event("hover",-1,-1,{});
            hover_published=false;hover_clear_requested=false;next_hover=std::chrono::steady_clock::now();
        };
        const auto remove_edit_markers=[&](){
            if(!road_edit_marker_ids.empty()){
                auto primitives=scene.primitives();
                primitives.erase(std::remove_if(primitives.begin(),primitives.end(),[&](const auto& p){return road_edit_marker_ids.contains(p.id);}),primitives.end());
                scene.replace_primitives(primitives);road_edit_marker_ids.clear();
            }
        };
        const auto clear_edit_targets=[&](){
            clear_hover();remove_edit_markers();road_edit_targets.clear();road_edit_ids.clear();reset_input();
        };
        const auto show_edit_markers=[&](){
            remove_edit_markers();
            edit_marker_selection_limited=false;
            if(!editor_mode)return;
            auto primitives=scene.primitives();
            const auto camera=controller.camera();edit_marker_selection_eye={camera.x,camera.y,camera.z};
            std::vector<std::size_t> marker_targets;
            for(std::size_t i=0;i<road_edit_targets.size();++i)if(road_edit_targets[i].surface_marker)marker_targets.push_back(i);
            const auto capacity=(1024-std::min<std::size_t>(1024,primitives.size()))/3;
            if(marker_targets.size()>capacity){
                edit_marker_selection_limited=true;
                const auto distance=[&](std::size_t i){const auto& target=road_edit_targets[i];const float x=target.x-camera.x,z=target.z-camera.z;return x*x+z*z;};
                std::stable_sort(marker_targets.begin(),marker_targets.end(),[&](auto a,auto b){return distance(a)<distance(b);});
                marker_targets.resize(capacity);
            }
            static constexpr std::array<std::array<float,4>,6> colors{{{.1f,.8f,1,1},{1,.65f,.1f,1},{.65f,.3f,1,1},{.2f,1,.5f,1},{1,.3f,.5f,1},{.9f,.85f,.15f,1}}};
            std::set<std::string> marker_ids;
            for(const auto index:marker_targets){
                const auto& target=road_edit_targets[index];
                for(int ring=0;ring<3;++ring){
                    native_viewer::PrimitiveState marker;marker.type="sphere";
                    marker.id=target.object_id+(ring==0?"_outer":ring==1?"_outline":"");
                    marker.position={target.x,target.y+.035f+.025f*ring,target.z};
                    const float diameter=2*target.radius*(ring==0?1.f:ring==1?.82f:.62f);
                    marker.dimensions={diameter,.035f,diameter};
                    marker.color=ring==0?std::array<float,4>{.025f,.025f,.025f,1}:ring==1?std::array<float,4>{1,1,1,1}:colors[target.lane_index%colors.size()];
                    primitives.push_back(std::move(marker));marker_ids.insert(primitives.back().id);
                }
            }
            scene.replace_primitives(primitives);road_edit_marker_ids=std::move(marker_ids);
        };
        const auto frame_bounds=[&](const std::optional<native_viewer::ModelBounds>& bounds){if(bounds){
            const float low[]{bounds->minimum.x,bounds->minimum.y,bounds->minimum.z},high[]{bounds->maximum.x,bounds->maximum.y,bounds->maximum.z};
            controller.set_model_bounds(low,high,float(width)/height,!explicit_camera);if(initial_top&&!explicit_camera)controller.set_top_view();scene.set_camera(controller.camera());
            auto fitted=controller;fitted.set_model_bounds(low,high,float(width)/height,true);
            if(initial_top)fitted.set_top_view();reset_camera=fitted.camera();
        }};
        const auto frame_model=[&](){frame_bounds(scene.model_bounds());};
        const auto load_vehicle=[&](const Json& options,bool in_place,Json* response){
            auto movement=std::make_unique<native_viewer::VehicleMotion>(
                options,root/L"media_soviet",motion_routes,rail_loaded,in_place);
            if(response)response->set("profile",sound_profile_state(movement->profile()));
            const bool fit=in_place&&!sheet_mode&&(!options.has("preserveView")||!options.at("preserveView").as_bool());
            scene.set_vehicle_motion(std::move(movement));
            if(fit)frame_model();
        };
        if(!vehicle_script.empty()){
            if(sheet_mode||hidden)vehicle_options.set("volume",Json::Number(0));
            load_vehicle(vehicle_options,true,nullptr);
            if(!sheet_mode&&!stdio_mode)scene.playback().play(true);
        }else if(!model.empty()){
            if(material.empty())throw std::runtime_error("--model requires --material");
            const auto mp=model.u8string(),mt=material.u8string();
            scene.load_model(std::string(mp.begin(),mp.end()),std::string(mt.begin(),mt.end()),preview_profile(model,initial_model_shader));
            frame_model();
        }
        else if(!material.empty())throw std::runtime_error("--material requires --model");
        if(initial_top&&initial_terrain!=native_viewer::TerrainPreset::Bridge){controller.set_top_view();scene.set_camera(controller.camera());}
        const auto clear_road=[&](){
            scene.set_rail_bridge_terrain({});
            clear_edit_targets();++road_scene_revision;
            if(forest&&!road_trees.empty())forest->replace_instances(tree_instances);
            road_trees.clear();road_base_instances.clear();for(auto& season:road_citizen_instances)season.clear();road_user_diagnostics.clear();
            roads->clear();scene.clear_model_instances();
            for(const auto& id:road_lights)billboards.remove(id);road_lights.clear();road_light_states.clear();forget_network();
            rail_loaded=false;bridge_loaded=false;road_surface_bounds.reset();clear_scene_zoom_limits();
        };
        const auto pick_scene=[&](float x,float y){
            auto hit=scene.pick(x,y);
            if(x<0||y<0||x>=float(width)||y>=float(height))return hit;
            const auto camera=scene.camera();const native_viewer::SceneVector origin{camera.x,camera.y,camera.z};
            auto distance=[&](const native_viewer::SceneVector& p){const float dx=p.x-origin.x,dy=p.y-origin.y,dz=p.z-origin.z;return std::sqrt(dx*dx+dy*dy+dz*dz);};
            const auto surface=hit.position?hit.position:hit.occluder_position;
            native_viewer::RayClipRange clip;
            const auto ray=scene.view_ray(x,y,&clip);
            float nearest=surface?distance(*surface):clip.far_distance;bool overlay_hit=false;
            auto road_hit=roads->pick(origin,ray,clip);if(road_hit.position&&distance(*road_hit.position)<nearest){nearest=distance(*road_hit.position);hit=road_hit;if(bridge_loaded)hit.kind="bridge";else if(rail_loaded)hit.kind="rail";}
            for(const auto& b:billboards.pick(origin,ray,scene.native_camera())){
                if(native_viewer::is_building_terrain(scene.terrain_preset())&&(b.distance<clip.near_distance||b.distance>clip.far_distance))continue;
                if(!b.depth_test||(!overlay_hit&&b.distance<nearest)){
                    nearest=b.distance;overlay_hit=!b.depth_test;
                    hit=b.pickable?native_viewer::PickResult{"billboard",b.id,b.position}:native_viewer::PickResult{"empty","",std::nullopt,b.position};
                }
            }
            if(editor_mode&&!overlay_hit){
                // Forestry has no per-instance scene pick. Use a bounded crown
                // and trunk proxy, while the native model/road/terrain hit above
                // remains the occluder. Catalogue heights are preview estimates.
                const auto tree_hit=[&](const native_viewer::TreeInstanceState& tree){
                    float height=12.f,radius=2.f;
                    if(tree_catalogue){const auto type=std::find_if(tree_catalogue->types.begin(),tree_catalogue->types.end(),[&](const auto& type){return type.internal_name==tree.type;});
                        if(type!=tree_catalogue->types.end()){height=std::max(.5f,type->preview_height);radius=std::max(.35f,height*.22f);}}
                    if(const auto target=road_edit_ids.find(tree.id);target!=road_edit_ids.end()){
                        const auto& volume=road_edit_targets[target->second];radius=volume.radius;height=volume.height;
                    }
                    float distance=clip.far_distance;
                    const auto ellipsoid=[&](float centre_y,float vertical_radius,float horizontal_radius){
                        const native_viewer::SceneVector o{(origin.x-tree.position.x)/horizontal_radius,(origin.y-centre_y)/vertical_radius,(origin.z-tree.position.z)/horizontal_radius};
                        const native_viewer::SceneVector d{ray.x/horizontal_radius,ray.y/vertical_radius,ray.z/horizontal_radius};
                        const float a=d.x*d.x+d.y*d.y+d.z*d.z,b=o.x*d.x+o.y*d.y+o.z*d.z,c=o.x*o.x+o.y*o.y+o.z*o.z-1;
                        const float discriminant=b*b-a*c;if(discriminant<0||a<=0)return;
                        float t=(-b-std::sqrt(discriminant))/a;if(t<clip.near_distance)t=(-b+std::sqrt(discriminant))/a;
                        if(t>=clip.near_distance)distance=std::min(distance,t);
                    };
                    ellipsoid(tree.position.y+height*.625f,height*.375f,radius);
                    ellipsoid(tree.position.y+height*.3f,height*.3f,std::min(radius,.2f));
                    if(distance<nearest){nearest=distance;hit={"tree",tree.id,native_viewer::SceneVector{origin.x+ray.x*distance,origin.y+ray.y*distance,origin.z+ray.z*distance}};}
                };
                for(const auto& tree:road_trees)tree_hit(tree);
                for(const auto& tree:tree_instances)tree_hit(tree);
            }
            return hit;
        };
        const auto pick_surface=[&](float x,float y)->std::optional<native_viewer::SceneVector>{
            const auto hit=pick_scene(x,y);
            return hit.position?hit.position:hit.occluder_position;
        };
        const auto load_road=[&](const std::filesystem::path& file,const std::wstring& era,float length,bool preserve_view=false,const std::filesystem::path& source_file=std::filesystem::path{},bool junction_scene=false,bool is_rail=false,std::string_view form="auto",bool is_bridge=false,float requested_bridge_height=6.f,const std::filesystem::path& staged_junction_catalogue=std::filesystem::path{},
            const std::optional<native_viewer::JunctionSignalSelection>& initial_signal={},
            native_viewer::RoadPreviewData* class_preview=nullptr,bool basic_class=false,native_viewer::MixedScene* mixed=nullptr){
            const auto runtime=content_root.empty()?root/"WorldOverhaul":content_root;
            const bool catalogue_junction=!staged_junction_catalogue.empty();
            const bool preserve_current_view=(preserve_view||editor_mode)&&
                (mixed ? active_scene.has_value() : class_preview ? rail_class_preview_revision==road_scene_revision :
                    catalogue_junction?junction_asset_active():!road_path.empty());
            // A rejected draft must not retain selectable targets from the
            // preceding draft even when the old geometry remains visible.
            clear_edit_targets();footpath_loaded=false;
            auto data=mixed?std::move(mixed->network):class_preview?std::move(*class_preview):is_bridge?native_viewer::prepare_bridge_preview(runtime/"config/infrastructure",file,runtime/"vfx/infrastructure",root/"media_soviet",era,length,source_file,requested_bridge_height,scene.terrain_preset())
                :is_rail?native_viewer::prepare_rail_preview(runtime/"config/infrastructure",file,runtime/"vfx/infrastructure",root/"media_soviet",era,length,source_file,form,6.f,scene.terrain_preset())
                :native_viewer::prepare_road_preview(runtime/"config/infrastructure",file,runtime/"vfx/infrastructure",root/"media_soviet",era,length,source_file,junction_scene,staged_junction_catalogue);
            const bool rail_geometry=is_rail||data.rail_scene;
            const bool structure_geometry=mixed||rail_geometry||data.bridge_scene;
            const float ground_base=native_viewer::preview_ground_elevation;
            for(auto& layer:data.layers)for(auto& vertex:layer.vertices)vertex.y+=ground_base;
            for(auto& accessory:data.accessories)accessory.y+=ground_base;
            for(auto& route:data.motion_routes)for(auto& point:route.points)point[1]+=ground_base;
            auto traffic=mixed?native_viewer::VehicleMotion::traffic(mixed->file.vehicles,root/"media_soviet",data.motion_routes,hidden):nullptr;
            for(auto& season:data.seasonal_citizens)for(auto& citizen:season)citizen.y+=ground_base;
            for(auto& light:data.lights)light.y+=ground_base;
            for(auto& target:data.edit_targets)target.y+=ground_base;
            native_viewer::ModelBounds surface_bounds{{std::numeric_limits<float>::max(),std::numeric_limits<float>::max(),std::numeric_limits<float>::max()},
                {-std::numeric_limits<float>::max(),-std::numeric_limits<float>::max(),-std::numeric_limits<float>::max()}};
            auto main_surface_bounds=surface_bounds;
            std::optional<native_viewer::ModelBounds> marking_bounds;
            std::map<std::string,native_viewer::ModelBounds> class_focus;
            const auto merge_focus=[&](const std::string& section,const native_viewer::ModelBounds& bounds){
                auto [it,inserted]=class_focus.try_emplace(section,bounds);
                if(inserted)return;
                auto& b=it->second;
                b.minimum={std::min(b.minimum.x,bounds.minimum.x),std::min(b.minimum.y,bounds.minimum.y),std::min(b.minimum.z,bounds.minimum.z)};
                b.maximum={std::max(b.maximum.x,bounds.maximum.x),std::max(b.maximum.y,bounds.maximum.y),std::max(b.maximum.z,bounds.maximum.z)};
            };
            const auto layer_section=[](std::string_view id)->const char*{
                if(id.starts_with("rail_profile_")||id.starts_with("rail_metro_"))return "rail";
                if(id.starts_with("rail_ballast_"))return "ballast";
                if(id=="rail_catenary_wire")return "wire";
                return nullptr;
            };
            std::size_t surface_vertices=0,main_surface_vertices=0;
            for(const auto& layer:data.layers)for(const auto& vertex:layer.vertices){
                surface_bounds.minimum.x=std::min(surface_bounds.minimum.x,vertex.x);surface_bounds.maximum.x=std::max(surface_bounds.maximum.x,vertex.x);
                surface_bounds.minimum.y=std::min(surface_bounds.minimum.y,vertex.y);surface_bounds.maximum.y=std::max(surface_bounds.maximum.y,vertex.y);
                surface_bounds.minimum.z=std::min(surface_bounds.minimum.z,vertex.z);surface_bounds.maximum.z=std::max(surface_bounds.maximum.z,vertex.z);
                if(class_preview)if(const auto section=layer_section(layer.id)) {
                    const float crop=layer.id=="rail_catenary_wire"?15.f:2.5f;
                    if(std::abs(vertex.z)<=crop) {
                        const native_viewer::SceneVector point{vertex.x,vertex.y,vertex.z};
                        merge_focus(section,{point,point});
                    }
                }
                if(layer.catalogue_junction_marking) {
                    const native_viewer::SceneVector point{vertex.x,vertex.y,vertex.z};
                    if(!marking_bounds)marking_bounds=native_viewer::ModelBounds{point,point};
                    else {
                        auto& b=*marking_bounds;
                        b.minimum={std::min(b.minimum.x,point.x),std::min(b.minimum.y,point.y),std::min(b.minimum.z,point.z)};
                        b.maximum={std::max(b.maximum.x,point.x),std::max(b.maximum.y,point.y),std::max(b.maximum.z,point.z)};
                    }
                }
                // Side roads provide context, but must not determine the edited
                // road's framing, orbit centre or zoom-out boundary.
                if(structure_geometry||(layer.road_user_surface&&layer.id.starts_with("road_layer_"))) {
                    main_surface_bounds.minimum.x=std::min(main_surface_bounds.minimum.x,vertex.x);main_surface_bounds.maximum.x=std::max(main_surface_bounds.maximum.x,vertex.x);
                    main_surface_bounds.minimum.y=std::min(main_surface_bounds.minimum.y,vertex.y);main_surface_bounds.maximum.y=std::max(main_surface_bounds.maximum.y,vertex.y);
                    main_surface_bounds.minimum.z=std::min(main_surface_bounds.minimum.z,vertex.z);main_surface_bounds.maximum.z=std::max(main_surface_bounds.maximum.z,vertex.z);
                    ++main_surface_vertices;
                }
                ++surface_vertices;
            }
            if(!surface_vertices&&!structure_geometry)throw std::runtime_error("Road preview has no rendered surface vertices.");
            if(!main_surface_vertices&&!structure_geometry)throw std::runtime_error("Road preview has no main road surface vertices.");
            auto candidate=std::make_unique<native_viewer::RoadLayer>(terrain_cache.directory(),visuals);candidate->initialize(engine);candidate->replace(data.layers);
            std::vector<native_viewer::ModelInstanceState> base_instances;
            if(mixed)base_instances=std::move(mixed->buildings);
            const auto building_count=base_instances.size();
            std::array<std::vector<native_viewer::ModelInstanceState>,3> citizen_instances;
            for(const auto& a:data.accessories)base_instances.push_back(road_model_instance(a));
            for(std::size_t season=0;season<citizen_instances.size();++season)
                for(const auto& a:data.seasonal_citizens[season])citizen_instances[season].push_back(road_model_instance(a));
            auto instances=base_instances;
            const auto& selected_citizens=citizen_instances[static_cast<std::size_t>(selected_season)];
            instances.insert(instances.end(),selected_citizens.begin(),selected_citizens.end());
            if(!surface_vertices&&instances.empty()){
                if(!class_preview&&!mixed)throw std::runtime_error("Preview has no renderable surfaces or models.");
                main_surface_bounds=surface_bounds={{-2.f,ground_base,-8.f},{2.f,ground_base+.1f,8.f}};
                if(mixed&&mixed->file.citizens.empty()&&mixed->file.vegetation.empty()) {
                    const auto half=mixed->file.size*.5f;
                    main_surface_bounds=surface_bounds={{-half,ground_base,-half},{half,ground_base+.1f,half}};
                    if(const auto map=scene.scene_heightmap()) {
                        surface_bounds.minimum.y+=map->min_height();
                        surface_bounds.maximum.y+=map->max_height();
                        main_surface_bounds=surface_bounds;
                    }
                }else if(mixed&&!mixed->file.citizens.empty()) {
                    const auto& p=mixed->file.citizens.front();
                    const float ground=scene.scene_ground(p.x,p.z);
                    surface_bounds={{p.x,ground,p.z},{p.x,ground+2.f,p.z}};
                }else if(mixed) {
                    const auto& p=mixed->file.vegetation.front();
                    const float ground=scene.scene_ground(p.x,p.z);
                    surface_bounds={{p.x,ground,p.z},{p.x,ground+1.f,p.z}};
                }
            }
            // The model/forest owners both stage and roll back their own loads.
            // Keep their cross-owner publication atomic as well: a bad tree type
            // must not leave the newly selected surround/models on the old road.
            const auto prior_instances=scene.model_instances();
            scene.replace_model_instances(instances);
            // Some elevated classes are entirely authored models (for example
            // monorail). Frame those, and include catenaries in rail framing.
            if(structure_geometry)if(auto extras=scene.model_instances_bounds()){
                if(!surface_vertices)surface_bounds=*extras;
                else{surface_bounds.minimum.x=std::min(surface_bounds.minimum.x,extras->minimum.x);surface_bounds.minimum.y=std::min(surface_bounds.minimum.y,extras->minimum.y);surface_bounds.minimum.z=std::min(surface_bounds.minimum.z,extras->minimum.z);surface_bounds.maximum.x=std::max(surface_bounds.maximum.x,extras->maximum.x);surface_bounds.maximum.y=std::max(surface_bounds.maximum.y,extras->maximum.y);surface_bounds.maximum.z=std::max(surface_bounds.maximum.z,extras->maximum.z);}
                main_surface_bounds=surface_bounds;
            }
            if(mixed)for(const auto& p:mixed->file.citizens) {
                surface_bounds.minimum.x=std::min({surface_bounds.minimum.x,p.x-1.f,p.to_x-1.f});
                surface_bounds.maximum.x=std::max({surface_bounds.maximum.x,p.x+1.f,p.to_x+1.f});
                surface_bounds.minimum.z=std::min({surface_bounds.minimum.z,p.z-1.f,p.to_z-1.f});
                surface_bounds.maximum.z=std::max({surface_bounds.maximum.z,p.z+1.f,p.to_z+1.f});
                if(scene.scene_heightmap()) {
                    const auto from=scene.scene_ground(p.x,p.z),to=scene.scene_ground(p.to_x,p.to_z);
                    surface_bounds.minimum.y=std::min({surface_bounds.minimum.y,from,to});
                    surface_bounds.maximum.y=std::max({surface_bounds.maximum.y,from+2.f,to+2.f});
                }
                main_surface_bounds=surface_bounds;
            }
            if(mixed)for(const auto& v:mixed->file.vegetation) {
                const bool trees=v.kind!=native_viewer::SceneVegetation::Kind::Grass;
                const float dx=v.half_width()+(trees?3.f:0.f),dz=v.half_length()+(trees?3.f:0.f);
                auto& b=surface_bounds;
                b.minimum.x=std::min(b.minimum.x,v.x-dx);b.maximum.x=std::max(b.maximum.x,v.x+dx);
                b.minimum.z=std::min(b.minimum.z,v.z-dz);b.maximum.z=std::max(b.maximum.z,v.z+dz);
                const float ground=scene.scene_ground(v.x,v.z);
                b.minimum.y=std::min(b.minimum.y,ground);
                b.maximum.y=std::max(b.maximum.y,ground+(trees?18.f:1.f));
                main_surface_bounds=b;
            }
            if(class_preview) {
                std::vector<std::string> signal_ids,tram_ids,sleeper_ids;
                const native_viewer::RoadPreviewAccessory* nearest_mast=nullptr;
                for(const auto& item:data.accessories) {
                    if(item.id.starts_with("rail_signal_"))signal_ids.push_back(item.id);
                    else if(item.id.starts_with("rail_tram_"))tram_ids.push_back(item.id);
                    else if(item.id.starts_with("rail_sleeper_")&&std::abs(item.z)<2.5f)sleeper_ids.push_back(item.id);
                    else if(item.id.starts_with("rail_mast_")||item.id.starts_with("rail_holder_")) {
                        if(!nearest_mast||std::abs(item.z)<std::abs(nearest_mast->z))nearest_mast=&item;
                    }
                }
                if(const auto b=scene.model_instances_bounds(signal_ids);!signal_ids.empty()&&b)merge_focus("signals",*b);
                if(const auto b=scene.model_instances_bounds(tram_ids);!tram_ids.empty()&&b)merge_focus("tram",*b);
                if(const auto b=scene.model_instances_bounds(sleeper_ids);!sleeper_ids.empty()&&b)merge_focus("sleepers",*b);
                if(nearest_mast)if(const auto b=scene.model_instances_bounds(std::span(&nearest_mast->id,1)))merge_focus("catenary",*b);
                if(!class_focus.contains("rail")&&data.bridge_scene) {
                    const float y=ground_base+data.bridge_height;
                    merge_focus("rail",{{-data.width*.5f,y-2.f,-5.f},{data.width*.5f,y+2.f,5.f}});
                }
            }
            const auto prior_rail_bridge_terrain=scene.rail_bridge_terrain();
            std::vector<native_viewer::TreeInstanceState> next_trees;
            try {
                if(mixed&&!mixed->file.vegetation.empty()) {
                    // The native mesh bounds are available only after model loading.
                    std::vector<native_viewer::ModelBounds> footprints;
                    for(size_t i=0;i<building_count;++i)
                        if(auto b=scene.model_instances_bounds(std::span(&base_instances[i].id,1)))footprints.push_back(*b);
                    mixed->grass=native_viewer::SceneGrass::plant(mixed->file,data,footprints,
                        [&scene](float x,float z){return scene.scene_ground(x,z);});
                    if(!mixed->grass.empty())scene.prepare_grass();
                }
                for(const auto& tree:data.trees)next_trees.push_back({tree.id,tree.type,
                    {tree.x,tree.y+(mixed?scene.scene_ground(tree.x,tree.z):ground_base),tree.z}});
                scene.set_rail_bridge_terrain(data.rail_bridge_terrain);
                if(forest||!next_trees.empty())replace_forest_instances(combined_trees(next_trees),!next_trees.empty());
            }catch(...) {
                const auto failure=std::current_exception();
                scene.set_rail_bridge_terrain(prior_rail_bridge_terrain);
                scene.replace_model_instances(prior_instances);
                std::rethrow_exception(failure);
            }
            road_trees=std::move(next_trees);
            scene.fixture_hosts_changed();
            road_base_instances=std::move(base_instances);road_citizen_instances=std::move(citizen_instances);
            road_user_diagnostics=std::move(data.diagnostics);
            for(const auto& diagnostic:road_user_diagnostics)fprintf(stderr,"Road preview: %s\n",diagnostic.c_str());
            scene.set_preview_fog(scene.preview_fog().enabled,surface_bounds.maximum.z-surface_bounds.minimum.z,
                surface_bounds.maximum.x-surface_bounds.minimum.x);
            roads.swap(candidate);scene.clear_model();
            scene.clear_vehicle_motion();
            if(!mixed)leave_xml_scene();
            if(traffic)scene.set_vehicle_motion(std::move(traffic));
            motion_routes=std::move(data.motion_routes);
            // Replace the previous network in one batch. Adding and removing
            // each individual glow scales quadratically on long city roads.
            std::set<std::string> replaced(road_lights.begin(),road_lights.end());
            for(const auto& b:asset_light_states)replaced.insert(b.id);
            auto next_billboards=billboards.entries();
            std::erase_if(next_billboards,[&](const auto& b){return replaced.contains(b.id);});
            std::vector<std::string> next_road_lights;
            std::vector<native_viewer::BillboardState> next_light_states;
            std::vector<JunctionSignalBillboard> staged_signals;
            for(std::size_t i=0;i<data.lights.size();++i){const auto& l=data.lights[i];
                if(!l.signal_texture.empty()){native_viewer::BillboardState b;b.id="road-signal-"+std::to_string(i);
                    b.style=native_viewer::BillboardStyle::SignalGlow;b.texture=l.signal_texture.string();b.position={l.x,l.y,l.z};
                    b.forward={l.signal_forward[0],l.signal_forward[1],l.signal_forward[2]};
                    b.flash_phase=l.flash_phase;
                    b.width=b.height=l.signal_size;b.strength=l.signal_strength;b.pickable=false;
                    if(l.signal_lens)staged_signals.push_back({b,*l.signal_lens});
                    if(!l.signal_lens||l.signal_lens->visible(initial_signal)){next_billboards.push_back(b);next_road_lights.push_back(b.id);}
                    continue;}
                for(bool ground:{false,true}){if(ground&&!l.ground_patch)continue;
                    auto b=native_viewer::road_lamp_billboard(l,"road-light-"+std::to_string(i),ground);
                    if(ground&&!l.ground_texture.empty()){
                        b.style=native_viewer::BillboardStyle::VehicleGroundLight;b.texture=l.ground_texture.string();
                        b.position={l.ground_position[0],l.ground_position[1],l.ground_position[2]};
                        b.forward={l.ground_forward[0],l.ground_forward[1],l.ground_forward[2]};
                        b.width=b.height=l.ground_size;b.color={1,1,1,1};
                    }
                    next_billboards.push_back(b);next_road_lights.push_back(b.id);
                    if(!b.managed_lamp())next_light_states.push_back(b);}}
            if(mixed)for(const auto& glow:mixed->building_lights) {
                next_road_lights.push_back(glow.id);
                next_billboards.push_back(glow);
            }
            billboards.replace(next_billboards);
            road_lights=std::move(next_road_lights);
            road_light_states=std::move(next_light_states);
            asset_light_states.clear();asset_light_factor=road_light_factor=-1;
            road_path=file.string();road_source_path=source_file;road_era=era;road_length=length;road_junction_scene=junction_scene;
            rail_loaded=rail_geometry;bridge_loaded=is_bridge;rail_tunnel_loaded=data.rail_tunnel_scene;
            if(data.elevated_guideway && length>15.f){
                const float beam_top=ground_base+data.bridge_height;
                guideway_zoom=native_viewer::GuidewayVisibilityLimit{{0,beam_top,-length*.5f},{0,beam_top,length*.5f},length-15.f};
            }else if(guideway_zoom)clear_scene_zoom_limits();
            bridge_walk_profile.clear();
            if(is_bridge)for(const auto& layer:data.layers)if(layer.road_user_surface)for(const auto& vertex:layer.vertices) {
                const auto [entry,inserted]=bridge_walk_profile.emplace(vertex.z,vertex.y);
                if(!inserted)entry->second=std::min(entry->second,vertex.y);
            }
            if(is_rail){rail_era=era;rail_length=length;rail_form=form;}
            if(is_bridge){bridge_era=era;bridge_length=length;bridge_height=requested_bridge_height;bridge_display_height=data.bridge_height;}
            native_viewer::ModelBounds bounds=surface_bounds;
            if(auto extras=scene.model_instances_bounds()){bounds.minimum.x=std::min(bounds.minimum.x,extras->minimum.x);bounds.minimum.y=std::min(bounds.minimum.y,extras->minimum.y);bounds.minimum.z=std::min(bounds.minimum.z,extras->minimum.z);bounds.maximum.x=std::max(bounds.maximum.x,extras->maximum.x);bounds.maximum.y=std::max(bounds.maximum.y,extras->maximum.y);bounds.maximum.z=std::max(bounds.maximum.z,extras->maximum.z);}
            const auto& camera_bounds=(controller.mode()==native_viewer::CameraMode::CenterOrbit||ground_mode||editor_mode)?main_surface_bounds:bounds;
            const float low[]{camera_bounds.minimum.x,camera_bounds.minimum.y,camera_bounds.minimum.z},high[]{camera_bounds.maximum.x,camera_bounds.maximum.y,camera_bounds.maximum.z};
            auto fitted=controller;
            if(ground_mode||editor_mode)fitted.set_mode("center-orbit");
            const bool bridge_crossing=is_bridge&&scene.terrain_preset()==native_viewer::TerrainPreset::Bridge;
            auto junction_bounds=catalogue_junction?scene.model_instances_bounds():std::nullopt;
            if(junction_bounds) {
                // Include the painted crossing even for sets without pedestrian signals.
                for(const auto& crossing:data.junction_crossings)for(const auto& point:crossing.triangles) {
                    junction_bounds->minimum.x=std::min(junction_bounds->minimum.x,point[0]);
                    junction_bounds->maximum.x=std::max(junction_bounds->maximum.x,point[0]);
                    junction_bounds->minimum.z=std::min(junction_bounds->minimum.z,point[1]);
                    junction_bounds->maximum.z=std::max(junction_bounds->maximum.z,point[1]);
                }
                fitted.set_junction_asset_view(*junction_bounds,float(width)/height);
            }
            else if(basic_class)fitted.set_rail_class_view(camera_bounds,float(width)/height);
            else if(rail_geometry&&!class_preview) {
                if(data.bridge_scene)fitted.set_bridge_asset_view(camera_bounds,float(width)/height,false,guideway_zoom);
                else if(data.rail_tunnel_scene)fitted.set_rail_tunnel_view(camera_bounds,float(width)/height);
                else fitted.set_rail_definition_view(camera_bounds,float(width)/height);
            }
            else if(bridge_crossing)fitted.set_bridge_view(float(width)/height);
            else fitted.set_model_bounds(low,high,float(width)/height,!initial_top,true,controller.mode()==native_viewer::CameraMode::CenterOrbit);
            if(initial_top&&!bridge_crossing&&!catalogue_junction&&!basic_class&&(!rail_geometry||class_preview)){
                const float surface_low[]{main_surface_bounds.minimum.x,main_surface_bounds.minimum.y,main_surface_bounds.minimum.z};
                const float surface_high[]{main_surface_bounds.maximum.x,main_surface_bounds.maximum.y,main_surface_bounds.maximum.z};
                fitted.set_top_road_view(surface_low,surface_high);
            }
            reset_camera=fitted.camera();
            if(junction_bounds||basic_class||(rail_geometry&&!class_preview)){
                if(!preserve_current_view)controller=fitted;
                else if(guideway_zoom)controller.set_bridge_asset_view(camera_bounds,float(width)/height,true,guideway_zoom);
            }
            else if(bridge_crossing)controller.set_bridge_view(float(width)/height,true);
            else controller.set_model_bounds(low,high,float(width)/height,false,true,controller.mode()==native_viewer::CameraMode::CenterOrbit);
            road_surface_bounds=main_surface_bounds;footpath_loaded=data.footpath_scene;
            if(!explicit_camera&&!preserve_current_view){auto initial=reset_camera;if((ground_mode||editor_mode)&&(!rail_geometry||class_preview))initial.pitch=0;controller.set_camera(initial);}
            scene.set_camera(controller.camera());
            if(!rail_geometry){
                road_edit_targets=std::move(data.edit_targets);
                for(std::size_t i=0;i<road_edit_targets.size();++i){
                    auto& target=road_edit_targets[i];road_edit_ids.emplace(target.object_id,i);
                    if(target.surface_marker){road_edit_ids.emplace(target.object_id+"_outer",i);road_edit_ids.emplace(target.object_id+"_outline",i);}
                    if(target.kind=="tree"&&target.height<=0){
                        target.height=12.f;
                        const auto tree=std::find_if(road_trees.begin(),road_trees.end(),[&](const auto& tree){return tree.id==target.object_id;});
                        if(tree!=road_trees.end()&&tree_catalogue){
                            const auto type=std::find_if(tree_catalogue->types.begin(),tree_catalogue->types.end(),[&](const auto& type){return type.internal_name==tree->type;});
                            if(type!=tree_catalogue->types.end())target.height=std::max(.5f,type->preview_height);
                        }
                        target.radius=std::max(target.radius,target.height*.22f);
                    }
                }
            }
            try{show_edit_markers();}catch(...){clear_edit_targets();throw;}
            ++road_scene_revision;
            if(class_preview) {
                rail_class_preview_revision=road_scene_revision;
                basic_class_view=basic_class;
                rail_class_focus=std::move(class_focus);
            }
            if(junction_bounds){
                junction_asset_bounds=junction_bounds;
                junction_marking_bounds=marking_bounds;
                junction_focus=std::move(data.junction_focus);
                junction_signal_billboards=std::move(staged_signals);
                junction_signal_selection=initial_signal;
                junction_asset_revision=asset_preview_revision=road_scene_revision;
            }
        };
        if(!road.empty()){if(!model.empty())throw std::runtime_error("Choose either --road or --model");load_road(road,road_era,road_length,false,road_source,road_junction_scene);}
        if(!rail.empty())load_road(rail,rail_era,rail_length,false,rail_source,false,true,rail_form);
        if(!bridge.empty())load_road(bridge,bridge_era,bridge_length,false,bridge_source,false,false,"auto",true,bridge_height);
        const auto load_surface_preview=[&](const std::filesystem::path& mtl,bool preserve){
            const bool keep_camera=preserve&&surface_preview_active();
            auto candidate=std::make_unique<native_viewer::RoadLayer>(terrain_cache.directory(),visuals);
            candidate->initialize(engine);
            auto layout=native_viewer::install_road_surface_preview(mtl,
                content_root.empty()?root/L"WorldOverhaul":content_root,*candidate);
            // Validate and load the replacement before changing the current scene.
            clear_road();
            scene.clear_model();scene.replace_primitives({});billboards.replace({});
            asset_light_states.clear();asset_light_factor=-1;
            if(forest&&!tree_instances.empty())forest->replace_instances({});
            tree_instances.clear();footpath_loaded=false;
            roads.swap(candidate);
            surface_preview_layout=std::move(layout);
            surface_preview_revision=road_scene_revision;
            const float half_width=static_cast<float>(surface_preview_layout.at("widthMeters").as_number())*.5f;
            const float half_length=static_cast<float>(surface_preview_layout.at("lengthMeters").as_number())*.5f;
            const float surface_y=roads->layers().front().vertices.front().y;
            const float low[]{-half_width,surface_y,-half_length},high[]{half_width,surface_y,half_length};
            controller.set_model_bounds(low,high,float(width)/height,false,keep_camera);
            reset_camera=native_viewer::road_surface_preview_camera();
            if(!keep_camera)controller.set_camera(reset_camera);
            scene.set_camera(controller.camera());
        };
        if(!surface_preview_material.empty())load_surface_preview(surface_preview_material,false);
        const auto change_camera_mode=[&](const std::string& mode){
            const bool was_ground=ground_mode||editor_mode;
            const bool was_editor=editor_mode;
            const auto prior_mode=controller.mode();
            const auto prior_controller=controller;
            const auto prior_camera=controller.camera();
            clear_hover();remove_edit_markers();
            controller.set_mode(mode);
            ground_mode=controller.mode()==native_viewer::CameraMode::Ground;
            editor_mode=controller.mode()==native_viewer::CameraMode::FirstPersonEditor;
            if((ground_mode||editor_mode)&&!was_ground)ground_return_camera=prior_camera;
            if(editor_mode&&!was_editor)editor_return_controller=prior_controller;
            if(was_editor&&controller.mode()==native_viewer::CameraMode::CenterOrbit&&editor_return_controller){
                controller=*editor_return_controller;controller.set_mode("center-orbit");editor_return_controller.reset();
            }
            else if(was_editor&&controller.mode()==native_viewer::CameraMode::CenterOrbit)controller.set_camera(ground_return_camera.value_or(reset_camera));
            if(controller.mode()==native_viewer::CameraMode::CenterOrbit&&guideway_zoom&&road_surface_bounds)
                controller.set_bridge_asset_view(*road_surface_bounds,float(width)/height,true,guideway_zoom);
            else if(controller.mode()==native_viewer::CameraMode::CenterOrbit&&scene.terrain_preset()==native_viewer::TerrainPreset::Bridge&&!bridge_asset_active())
                controller.set_bridge_view(float(width)/height,true);
            else if(controller.mode()==native_viewer::CameraMode::CenterOrbit&&!road_path.empty()&&road_surface_bounds){
                const auto& b=*road_surface_bounds;
                const float low[]{b.minimum.x,b.minimum.y,b.minimum.z},high[]{b.maximum.x,b.maximum.y,b.maximum.z};
                controller.set_model_bounds(low,high,float(width)/height,false,true,true);
            }
            if(was_ground&&!was_editor&&controller.mode()==native_viewer::CameraMode::CenterOrbit)controller.set_camera(ground_return_camera.value_or(reset_camera));
            mouse_orbit_mode=uses_mouse_orbit();input_enabled=controller.mode()!=native_viewer::CameraMode::Off;
            scene.set_camera(controller.camera());reset_input();
            try{show_edit_markers();}catch(...){clear_edit_targets();throw;}
            refresh_title();refresh_viewer_cursor(window.value);
            if(commands){auto event=Json::Object();event.set("event",Json::String("cameraMode"));event.set("mode",Json::String(controller.mode_name()));commands->send(event.dump());}
            if(controller.mode()!=prior_mode){
                startup_ground_tip_pending=false;
                if(ground_mode)send_control_tip("ground");
                if(editor_mode)send_control_tip("FirstPersonEditor");
            }
        };
        std::unique_ptr<native_viewer::FrameStream> frame_stream;
        std::string frame_stream_name;
        const auto release_renderer=[&] {
            frame_stream.reset();
            roads->shutdown();
            if(forest)forest->shutdown();
            billboards.shutdown();
            scene.shutdown();
            engine.shutdown();
        };
        const auto initialize_renderer=[&](unsigned w,unsigned h,std::int64_t frame_sequence=0) {
            engine.initialize(window.value,root,w,h);
            scene.set_viewport(w,h);
            scene.initialize(engine);
            billboards.initialize(engine,billboard_constants);
            roads->initialize(engine);
            if(forest) {
                forest->initialize(engine,scene,*tree_catalogue);
                forest->replace_instances(combined_trees(road_trees));
            }
            if(!frame_stream_name.empty())
                frame_stream=std::make_unique<native_viewer::FrameStream>(frame_stream_name,w,h,scene.frame_device_resource(),frame_sequence);
        };
        const auto switch_terrain=[&](native_viewer::TerrainPreset preset,float scene_size=1000.f,
                                      std::shared_ptr<const native_viewer::SceneHeightmap> heightmap={}) {
            const auto previous=scene.terrain_preset();
            const auto prior_extent=scene.terrain_extent();
            if(native_viewer::is_building_terrain(previous)==native_viewer::is_building_terrain(preset)) {
                scene.set_terrain_preset(preset,scene_size,heightmap);
                return;
            }
            // Native heightmap, collision and quadtree allocations are fixed at
            // load time. Stage the new family before releasing any working scene.
            const auto& next_path=terrain_cache.path_for(preset,visuals);
            const auto& previous_path=terrain_cache.path_for(previous,visuals);
            const auto previous_water=scene.water();
            const auto previous_rail_bridge_terrain=scene.rail_bridge_terrain();
            const auto previous_map=scene.scene_heightmap();
            release_renderer();
            try {
                scene.set_terrain_path(next_path);
                scene.set_terrain_preset(preset,scene_size,heightmap);
                initialize_renderer(width,height);
            }catch(...) {
                const auto failure=std::current_exception();
                release_renderer();
                try {
                    scene.set_terrain_path(previous_path);
                    scene.set_terrain_preset(previous,prior_extent,previous_map);
                    scene.set_rail_bridge_terrain(previous_rail_bridge_terrain);
                    scene.set_water(previous_water);
                    initialize_renderer(width,height);
                }catch(...) {
                    running=false;
                    throw std::runtime_error("Could not restore the viewer after changing terrain resolution");
                }
                std::rethrow_exception(failure);
            }
        };
        const auto select_camera=[&](const std::string& id) {
            if(id.empty()){scene.set_scene_camera(nullptr);return;}
            if(!active_scene)throw std::invalid_argument("Open an XML scene before selecting a camera");
            auto it=std::ranges::find(active_scene->cameras,id,&native_viewer::SceneCamera::id);
            if(it==active_scene->cameras.end())throw std::invalid_argument("Unknown scene camera "+id);
            scene.set_scene_camera(&*it);
        };
        const auto load_scene=[&](const std::filesystem::path& path,bool preserve) {
            const auto prior_camera=scene.camera();
            auto file=native_viewer::read_scene_file(path,root);
            const auto heightmap=file.heightmap.empty()?nullptr:
                native_viewer::SceneHeightmap::load(file.heightmap,file.size,file.min_height,file.max_height);
            const auto previous_map=scene.scene_heightmap();
            native_viewer::MixedScene mixed;
            std::function<void()> publish_lights;
            std::function<void()> publish_water;
            const auto prior=scene.terrain_preset();
            const auto extent=scene.terrain_extent();
            const auto water=scene.water();
            const auto bridge_site=scene.rail_bridge_terrain();
            const auto runtime=content_root.empty()?root/"WorldOverhaul":content_root;
            // Brush edits belong to the previous in-memory scene. Only release them
            // once the new scene and all its assets have loaded successfully.
            native_viewer::BuildingTerrainEdits prior_edits;
            scene.swap_scene_edits(prior_edits);
            try {
                switch_terrain(native_viewer::TerrainPreset::Scene,file.size,heightmap);
                if(file.water_level)scene.set_water({true,native_viewer::preview_ground_elevation+*file.water_level});
                publish_water=scene.prepare_flowing_water(file.flowing_water);
                mixed=native_viewer::prepare_mixed_scene(std::move(file),root,content_root,scene);
                // Do this after selecting the new heightmap, but before replacing
                // the old scene. A missing lamp model must not wipe a good take.
                if(xml_lights_loaded||!mixed.file.lights.empty())
                    publish_lights=scene.prepare_scene_lights(
                        native_viewer::scene_lights(mixed.file,runtime,scene,startup_lights));
                scene.set_citizens(mixed.file.citizens,root/"media_soviet",runtime,mixed.file.season);
                load_road({},L"default",mixed.file.size,preserve,{},false,false,"auto",false,6.f,{}, {},nullptr,false,&mixed);
            }catch(...){
                scene.swap_scene_edits(prior_edits);
                switch_terrain(prior,extent,previous_map);
                scene.set_rail_bridge_terrain(bridge_site);
                scene.set_water(water);
                if(active_scene)scene.set_citizens(active_scene->citizens,root/"media_soviet",runtime,selected_season);
                else scene.clear_citizens();
                throw;
            }
            scene.set_season(mixed.file.season);
            selected_season=mixed.file.season;
            if(forest)forest->set_season(selected_season);
            scene.set_time_of_day(mixed.file.hour);
            scene.playback().configure(stdio_mode?scene.playback().state().fps:120);
            // Fixed-frame CLI captures must wait for the spring warmup as well.
            if(!stdio_mode)scene.playback().play(!(frame_limit&&mixed.file.flowing_water));
            scene_grass=std::move(mixed.grass);
            active_scene=std::move(mixed.file);
            publish_water();
            if(publish_lights)publish_lights();
            xml_lights_loaded=!active_scene->lights.empty()&&!startup_lights.replace_authored;
            scene.fixture_hosts_changed();
            if(!preserve&&!active_scene->start_camera.empty()) {
                // A map start point initializes the free view only once. A
                // selected film shot, by contrast, is sampled on every frame.
                select_camera(active_scene->start_camera);
                reset_camera=scene.camera();
                select_camera("");
                controller.set_camera(reset_camera);
                scene.set_camera(controller.camera());
            }else{
                select_camera(preserve?"":active_scene->default_camera);
                if(preserve)scene.set_camera(prior_camera);
            }
            reset_input();
        };
        if(!scene_file.empty())load_scene(scene_file,false);
        const auto draw_scene = [&](float dt,bool clean_photo=false,bool include_forest=false,bool include_photo_lights=false) {
            auto* visible_forest=(!clean_photo||include_forest)?forest.get():nullptr;
            engine.begin_frame();scene.render(dt,
                [&](){
                    roads->draw_late(scene.native_shadows(),&scene);
                    if(visible_forest)visible_forest->draw(scene.native_shadows());
                    if(active_scene&&!clean_photo&&!scene_grass.empty())scene.draw_grass(scene_grass,billboards);
                },
                [&](){if(visible_forest)visible_forest->refresh(scene.native_shadows());},
                [&](unsigned cascade){if(visible_forest)visible_forest->draw_shadow(cascade);},
                [&](){roads->draw_early(scene.native_shadows(),&scene);},clean_photo,
                [&](const native_viewer::ParticleDepth& depth){
                    billboards.draw(scene.native_camera(),scene.native_lighting(),scene.clock_lighting().darkness,
                        depth,scene.has_vehicle_motion(),scene.vehicle_indicators(),
                        active_scene&&scene.preview_time().controlled?scene.preview_time().seconds():-1.);
                },include_photo_lights);
        };
        if(sheet_mode){
            {
                const auto runtime=content_root.empty()?root/L"WorldOverhaul":content_root;
                const bool model_sheet=!sheet_model.empty();
                const auto profile=model_sheet?preview_profile(sheet_model,initial_model_shader):native_viewer::ModelShaderProfile::Generic;
                const auto title=!vehicle_script.empty()?vehicle_script.parent_path().filename().wstring()+L"  \u00b7  script.ini":
                    model_sheet?sheet_model.filename().wstring()+L"  \u00b7  "+sheet_material.filename().wstring():
                    std::wstring{};
                const auto prepared=roads->load_sheet_material(sheet_material,model_sheet);
                native_viewer::SurfaceSheetImage sheet(width,height,scene.frame_device_resource(),title,prepared.settings,comparison.has_value(),model_sheet);
                Json frames;
                if(model_sheet)
                    frames=native_viewer::capture_surface_sheet_model(sheet_model,prepared.native,profile,engine,scene,draw_scene,sheet);
                else
                    frames=native_viewer::capture_surface_sheet_road(sheet_material,prepared,runtime,
                        root/L"media_soviet",engine,scene,*roads,billboards,draw_scene,sheet,
                        comparison ? comparison->staging_directory() : std::filesystem::path{},road_sheet_heading.value_or(90.f),
                        road_sheet_options);
                if(model_sheet) {
                    sheet.add_source_maps(prepared.paths,prepared.textures);
                    sheet.add_model_luminance(frames);
                }
                const auto output=comparison?comparison->staging_directory()/sheet_output.filename():sheet_output;
                if(comparison)comparison->write_reports(prepared.material_data,frames,runtime,width,height);
                native_viewer::save_sheet_with_metadata(output,prepared.material_data,std::move(frames),[&]{sheet.save(output);},
                    sheet_model,profile,scene.vehicle_motion_status());
                if(comparison)comparison->publish();
            }
            release_renderer();
            const auto path=sheet_output.u8string();
            write_cli_line(STD_OUTPUT_HANDLE,std::string(path.begin(),path.end()));
            return 0;
        }
        const auto capture_footpath_icon=[&](const Json& request,std::int64_t id,Json& response) {
            const auto* include_lighting=request.find("includeLighting");
            const bool capture_metadata=include_lighting && include_lighting->as_bool();
            if(!footpath_loaded||road_path.empty()||!road_surface_bounds||
                request.at("sceneRevision").as_int64()!=static_cast<std::int64_t>(road_scene_revision))
                throw std::runtime_error("The footpath preview has changed. Wait for the updated footpath before taking its picture.");
            const unsigned size=dimension(request,"size");
            if(size<96||size>512||size>width||size>height)
                throw std::runtime_error("The footpath photo must fit the viewer and be 96 to 512 pixels wide.");
            native_viewer::FrameStream photo(request.string_at("name"),size,size,scene.frame_device_resource());
            const auto composition=native_viewer::compose_footpath_photo(*road_surface_bounds,road_edit_targets,height,size);
            const auto prior_camera=scene.camera();const auto prior_environment=scene.environment();
            const auto prior_season=scene.season();const auto prior_hour=scene.time_of_day();
            const auto prior_phase=scene.selected_phase();
            const bool prior_underground=scene.underground();
            const auto restore=[&]{
                scene.set_camera(prior_camera);scene.set_season(prior_season);
                scene.set_environment(prior_environment);
                if(prior_phase)scene.set_phase(*prior_phase);else scene.set_time_of_day(prior_hour);
                scene.set_underground(prior_underground);
            };
            std::int64_t sequence{};
            try {
                scene.set_camera(composition.camera);scene.set_underground(false);
                scene.set_environment({true,true,true,"day"});scene.set_time_of_day(12);
                scene.set_season(native_viewer::SceneSeason::Grow);
                // No Display/Present: the next displayed frame always uses the editor camera.
                draw_scene(0,true);sequence=photo.publish(id,true);
                response.set("worldLights",scene.world_light_status());
                    if(capture_metadata)response.set("captureMetadata",native_viewer::capture_frame_metadata(scene));
            }catch(...){restore();throw;}
            restore();
            response.set("frameSequence",Json::Integer(sequence));
            response.set("captureCamera",camera_json(composition.camera));
            response.set("sectionStart",vector_json(composition.section_start));
            response.set("sectionEnd",vector_json(composition.section_end));
        };
        const auto capture_catalogue_preview=[&](const Json& request,std::int64_t id,Json& response,const std::string& command) {
            const bool road_surface=command=="captureRoadSurfacePreview";
            const bool rail_definition=command=="captureRailDefinitionPreview";
            const bool light_top=command=="captureLightTop";
            const bool model_side=command=="captureModelSide";
            const bool light_side=command=="captureLightSide";
            const bool active=rail_definition ? rail_loaded&&!road_path.empty()&&rail_class_preview_revision!=road_scene_revision
                :road_surface?surface_preview_active():asset_preview_revision==road_scene_revision;
            if(!active||request.at("sceneRevision").as_int64()!=static_cast<std::int64_t>(road_scene_revision))
                throw std::runtime_error("The catalogue preview has changed. Wait for the selected asset before taking its picture.");
            const auto size=dimension(request,"size");
            if((light_top||model_side) && size>4096)throw std::invalid_argument("A model plate must fit in 4096 pixels per side");
            if(!light_top&&!model_side && size!=512)throw std::invalid_argument("Catalogue previews are 512 by 512 pixels");
            const auto name=request.string_at("name");
            const auto prior_camera=scene.camera();const auto prior_environment=scene.environment();
            const auto prior_season=scene.season();const auto prior_hour=scene.time_of_day();
            const auto prior_phase=scene.selected_phase();const bool prior_underground=scene.underground();
            const auto prior_mapping=frame_stream_name;
            const auto prior_sequence=frame_stream?frame_stream->sequence():0;
            auto capture_camera=road_surface?native_viewer::road_surface_preview_camera():prior_camera;
            const bool junction_capture=command=="captureAssetPreview"&&junction_asset_active();
            const bool restore_signal_override=junction_capture&&junction_signal_selection.has_value();
            float plan_width=0;
            const bool guideway_photo=rail_definition&&guideway_zoom.has_value();
            constexpr std::string_view beam_prefix="rail_structure_beam_";
            std::vector<native_viewer::ModelInstanceState> original_rail_instances;
            std::optional<native_viewer::ModelInstanceState> icon_support;
            std::optional<std::vector<native_viewer::ModelInstanceState>> rail_photo_instances;
            if(rail_definition){
                if(!road_surface_bounds)throw std::runtime_error("Rail preview has no framing bounds");
                auto fitted=controller;fitted.set_mode("center-orbit");
                if(guideway_photo) {
                    std::vector<std::string> beam_ids;
                    original_rail_instances=scene.model_instances();
                    for(const auto& instance:original_rail_instances){
                        if(instance.id.starts_with(beam_prefix))beam_ids.push_back(instance.id);
                        if(instance.id=="monorail_endpoint_tower_end")icon_support=instance;
                    }
                    if(beam_ids.empty())throw std::runtime_error("Guideway has no beam to photograph");
                    const auto beam=scene.model_instances_bounds(beam_ids).value();
                    const float beam_width=beam.maximum.x-beam.minimum.x,beam_height=beam.maximum.y-beam.minimum.y;
                    const float azimuth=-.44f,elevation=.35f;
                    const float frame_width=std::max({10.f,beam_width*4.f,beam_height*5.f});
                    const float distance=frame_width/(2.f*std::tan(native_viewer::viewer_vertical_fov_radians*.5f));
                    const float target_x=(beam.minimum.x+beam.maximum.x)*.5f;
                    const float target_y=(beam.minimum.y+beam.maximum.y)*.5f-frame_width*.025f;
                    const float target_z=(beam.minimum.z+beam.maximum.z)*.5f;
                    if(icon_support){
                        // Place one of the preview's real supports beneath this icon span.
                        icon_support->id=std::string(beam_prefix)+"icon_support";
                        icon_support->position.x=target_x;
                        icon_support->position.z=target_z-frame_width*.52f;
                    }
                    capture_camera={target_x+distance*std::sin(azimuth)*std::cos(elevation),
                        target_y+distance*std::sin(elevation),target_z+distance*std::cos(azimuth)*std::cos(elevation),
                        azimuth-3.14159265f,-elevation};
                }else {
                    original_rail_instances=scene.model_instances();
                    auto track_only=original_rail_instances;
                    if(std::erase_if(track_only,[](const auto& model){
                        return model.shader_profile==native_viewer::ModelShaderProfile::Vehicle;
                    }))rail_photo_instances=std::move(track_only);
                    if(bridge_loaded)fitted.set_bridge_asset_view(*road_surface_bounds,1.f);
                    else if(rail_tunnel_loaded)fitted.set_rail_tunnel_view(*road_surface_bounds,1.f);
                    else fitted.set_rail_definition_view(*road_surface_bounds,1.f,true);
                    capture_camera=fitted.camera();
                }
            }else if(junction_capture){
                auto fitted=controller;
                fitted.set_mode("center-orbit");
                fitted.set_junction_asset_view(*junction_asset_bounds,1.f);
                capture_camera=fitted.camera();
            }else if(command=="captureAssetPreview" && bridge_asset_active()){
                auto fitted=controller;
                fitted.set_mode("center-orbit");
                fitted.set_bridge_asset_view(*bridge_asset_bounds,1.f);
                capture_camera=fitted.camera();
            }else if(command=="captureAssetPreview" && electricity_line_active()){
                auto fitted=controller;
                fitted.set_mode("center-orbit");
                fitted.set_electricity_line_view(*electricity_line_bounds,1.f);
                capture_camera=fitted.camera();
            }
            if(light_top){
                plan_width=number(request,"worldWidth");
                if(plan_width<=0)throw std::invalid_argument("A light plan requires a positive width in metres");
                const auto bounds=scene.model_instances_bounds();
                if(!bounds)throw std::runtime_error("The light has no model to photograph");
                capture_camera={number(request,"centerX"),bounds->maximum.y+10.f,number(request,"centerZ"),0,-1.570796327f};
            }
            if(model_side){
                const auto bounds=scene.model_instances_bounds();
                if(!bounds)throw std::runtime_error("The scene has no models to photograph");
                const auto& lo=bounds->minimum;const auto& hi=bounds->maximum;
                plan_width=std::max(hi.y-lo.y,hi.z-lo.z)*1.08f;
                if(!std::isfinite(plan_width)||plan_width<=0||!std::isfinite(hi.x-lo.x)||hi.x-lo.x>24980.f)
                    throw std::invalid_argument("Model bounds exceed the orthographic capture range");
                // Native Right is +X: retain world +Y up, looking toward -X.
                // Ten metres clearance leaves the full model beyond the near plane.
                capture_camera={hi.x+10.f,(lo.y+hi.y)*.5f,(lo.z+hi.z)*.5f,-1.570796327f,0};
            }
            const bool capture_tree=!road_surface&&!tree_instances.empty();
            const auto restore=[&]{
                release_renderer();frame_stream_name=prior_mapping;
                initialize_renderer(width,height,prior_sequence);
                if(icon_support||rail_photo_instances)scene.replace_model_instances(original_rail_instances);
                scene.set_season(prior_season);scene.set_environment(prior_environment);
                if(prior_phase)scene.set_phase(*prior_phase);else scene.set_time_of_day(prior_hour);
                scene.set_underground(prior_underground);scene.set_camera(prior_camera);
                if(restore_signal_override)apply_junction_signal_selection(junction_signal_selection);
            };
            std::exception_ptr failure;
            try{
                // Start with a fresh HDR history even when the editor is already square.
                // The first render of a new native timer has no previous frame interval.
                // Later frames adapt exposure according to real elapsed time.
                // The backbuffer size is independent of the embedded child HWND.
                if(restore_signal_override)apply_junction_signal_selection(std::nullopt);
                release_renderer();frame_stream_name.clear();initialize_renderer(size,size);
                if(icon_support){
                    auto photo_instances=original_rail_instances;
                    photo_instances.push_back(*icon_support);
                    scene.replace_model_instances(photo_instances);
                }else if(rail_photo_instances)scene.replace_model_instances(*rail_photo_instances);
                const bool landscape=road_surface||guideway_photo;
                if(landscape || plan_width>0){
                    scene.set_underground(false);scene.set_season(native_viewer::SceneSeason::Grow);
                    scene.set_environment({landscape,landscape,landscape,"day"});scene.set_time_of_day(guideway_photo?15.5f:12.f);
                }
                scene.set_camera(capture_camera);
                native_viewer::FrameStream photo(name,size,size,scene.frame_device_resource());
                if(plan_width>0){
                    const auto sequence=photo.publish_model_plan(id,[&](std::uint32_t background){
                        scene.render_model_plan(plan_width,background);
                    },light_top);
                    response.set("frameSequence",Json::Integer(sequence));
                }else{
                    if(guideway_photo){
                        engine.begin_frame();
                        scene.render(0,{},{},{},{},true,{},false,beam_prefix);
                    }else draw_scene(0,true,capture_tree,light_side);
                    response.set("frameSequence",Json::Integer(photo.publish(id)));
                }
                response.set("captureCamera",camera_json(capture_camera));
            }catch(...){failure=std::current_exception();}
            try{restore();}catch(...){running=false;throw std::runtime_error("Could not restore the editor after the catalogue photo");}
            if(failure)std::rethrow_exception(failure);
        };
        const auto focus_rail_class=[&](std::string_view raw_section){
            std::string section(raw_section);
            std::transform(section.begin(),section.end(),section.begin(),[](unsigned char ch){return static_cast<char>(std::tolower(ch));});
            if(section=="rail_material"||section=="rail_texture")section="rail";
            if(section=="ballast_material")section="ballast";
            if(section=="sleeper_model"||section=="sleeper_material")section="sleepers";
            if(section=="wire_material")section="wire";
            if(section=="catanary_set")section="catenary";
            if(section=="signal_model")section="signals";
            if(section=="tram_pole")section="tram";
            if(section=="overview"||section.empty()) {
                controller.set_camera(reset_camera);
            } else {
                const auto focus=rail_class_focus.find(section);
                if(focus==rail_class_focus.end())return false;
                const auto forward=section=="signals"?native_viewer::SceneVector{0,0,1}:native_viewer::SceneVector{1,0,1};
                if(!controller.set_junction_element_view(focus->second,forward,float(width)/height))return false;
            }
            scene.set_camera(controller.camera());
            explicit_camera=false;reset_input();
            return true;
        };
        const auto set_junction_overview=[&]{
            if(ground_mode||editor_mode)change_camera_mode("center-orbit");
            controller.set_junction_asset_view(*junction_asset_bounds,float(width)/height);
            reset_camera=controller.camera();ground_return_camera.reset();
        };
        const auto read_signal_selection=[](const Json& request,bool staged)
            ->std::optional<native_viewer::JunctionSignalSelection> {
            using namespace native_viewer;
            const auto element_key=staged?"signalElement":"element";
            const auto family_key=staged?"signalFamily":"family";
            const auto phase_key=staged?"signalPhase":"phase";
            if(!request.find(element_key)&&!request.find(family_key)&&!request.find(phase_key))return std::nullopt;
            const auto element=request.string_at(element_key);
            const auto family=request.string_at(family_key);
            const auto phase=request.string_at(phase_key);
            if(element!="traffic_light"&&element!="pedestrian_crossing")
                throw std::invalid_argument("Unknown junction signal element.");
            if(family!="vehicle"&&family!="pedestrian")
                throw std::invalid_argument("Unknown junction signal family.");
            if(element=="traffic_light"&&family=="pedestrian")
                throw std::invalid_argument("Ordinary traffic lights have only vehicle phases.");
            auto active=JunctionSignalPhase::Off;
            if(phase=="wait")active=JunctionSignalPhase::Wait;
            else if(phase=="pause"&&family=="vehicle")active=JunctionSignalPhase::Pause;
            else if(phase=="go")active=JunctionSignalPhase::Go;
            else if(!phase.empty())throw std::invalid_argument("Unsupported phase for this junction signal family.");
            return JunctionSignalSelection{
                element=="traffic_light"?JunctionSignalElement::TrafficLight:JunctionSignalElement::PedestrianCrossing,
                family=="vehicle"?JunctionSignalFamily::Vehicle:JunctionSignalFamily::Pedestrian,active};
        };
        std::unique_ptr<native_viewer::SceneAudio> film_audio;
        const auto start_recording=[&](const std::filesystem::path& output,std::int64_t count=0){
            if(film_audio)throw std::invalid_argument("Finish the current soundtrack first");
            recording.start(scene,root/L"media_soviet",output,width,height,count);
            refresh_title();
        };
        const auto stop_recording=[&]{
            try{recording.stop();}
            catch(...){refresh_title();throw;}
            refresh_title();
        };
        const auto recording_error=[&](const std::exception& e){
            refresh_title();
            if(commands){
                auto event=Json::Object();
                event.set("event",Json::String("recordingError"));
                event.set("error",Json::String(e.what()));
                commands->send(event.dump());
            }
            if(!hidden&&!embedded)MessageBoxA(window.value,e.what(),"Could not record video",MB_OK|MB_ICONERROR);
        };
        const auto toggle_recording=[&]{
            try{
                if(recording.active()){stop_recording();return;}
                auto& clock=scene.playback();
                reset_input();
                scene.effects().pause();
                const auto output=choose_recording(window.value);
                // Exclude the time spent choosing a filename from playback.
                if(clock.state().playing)clock.play(clock.state().realtime);
                if(!output.empty())start_recording(output);
            }catch(const std::exception& e){recording_error(e);}
        };
        std::int64_t audio_next_frame{},audio_frames{};
        int audio_fps{};
        const auto execute=[&](const std::string& line,bool startup_command){
            auto id=Json::Null();auto response=Json::Object();
            try{
                const auto request=Json::Parse(line);
                if(!request.is_object())throw std::runtime_error("Command must be a JSON object");
                const auto& candidate=request.at("id");
                if(!candidate.is_integer()||candidate.as_int64()<0||candidate.as_int64()>9007199254740991LL)
                    throw std::runtime_error("id must be a nonnegative integer no greater than 2^53-1");
                id=candidate;response.set("id",id);response.set("ok",Json::Bool(true));
                const auto command=request.string_at("command");
                if(recording.active()){
                    // Protect the frame target and timeline while leaving camera
                    // controls, lighting and vehicle sound available during a take.
                    static const std::set<std::string> allowed={
                        "ping","getState","stopRecording","shutdown","setVehicleSound","setAudioZoom",
                        "setCamera","setEditorCamera","setSceneCamera","setCameraMode","moveCamera",
                        "resetView","setInput","setEnvironment","setDaylight","setTime","setPreviewFog"};
                    if(!allowed.contains(command))throw std::invalid_argument("Stop recording before "+command);
                }
                if(command=="ping"){
                    response.set("protocol",Json::Integer(1));
                    response.set("renderedFrames",Json::Integer(rendered_frames));
                }
                else if(command=="startRecording"){
                    const auto* frames=request.find("frames");
                    if(frames&&(!frames->is_integer()||frames->as_int64()<1))
                        throw std::invalid_argument("Recording frames must be a positive integer");
                    start_recording(std::filesystem::u8path(request.string_at("file")),frames?frames->as_int64():0);
                }
                else if(command=="stopRecording")stop_recording();
                else if(command=="setAudioZoom"){
                    scene.set_audio_zoom(request.at("enabled").as_bool());
                    refresh_title();
                }
                else if(command=="setPlaybackClock"||command=="play"||command=="pause"||
                        command=="seek"||command=="step"||command=="resetPlaybackClock"){
                    auto& clock=scene.playback();
                    const auto previous=clock;
                    if(command=="setPlaybackClock")
                        clock.configure(request.at("fps").as_int64(),request.find("frame")?request.at("frame").as_int64():0);
                    else if(command=="play")clock.play(!request.find("realtime")||request.at("realtime").as_bool());
                    else if(command=="pause")clock.pause();
                    else if(command=="seek")clock.seek(request.at("frame").as_int64());
                    else if(command=="step")clock.step(request.find("frames")?request.at("frames").as_int64():1);
                    else {clock.reset();scene.clear_vehicle_motion();scene.effects().clear();scene.clear_running_gear();}
                    if(command=="seek"||command=="setPlaybackClock"||command=="step"){
                        try{scene.validate_flowing_water_seek(clock.state());}
                        catch(...){clock=previous;throw;}
                    }
                    if(!clock.state().playing||!clock.state().realtime)scene.effects().pause();
                    scene.sync_vehicle_motion();
                    response.set("playback",playback_state(clock.state()));
                    response.set("camera",camera_json(scene.camera()));
                }
                else if(command=="startSceneAudio"){
                    if(film_audio)throw std::invalid_argument("Finish the current soundtrack first");
                    const auto& t=scene.playback().state();
                    if(!t.controlled||t.playing)throw std::invalid_argument("Pause at the first film frame before starting audio");
                    const auto output=std::filesystem::u8path(request.string_at("file"));
                    if(!output.is_absolute()||_wcsicmp(output.extension().c_str(),L".wav")!=0||std::filesystem::exists(output))
                        throw std::invalid_argument("Use an absolute, new .wav file for the soundtrack");
                    film_audio=std::make_unique<native_viewer::SceneAudio>(root/L"media_soviet",output,t.fps);
                    audio_next_frame=t.frame;audio_frames=0;audio_fps=t.fps;
                }
                else if(command=="finishSceneAudio"){
                    if(!film_audio)throw std::invalid_argument("No active soundtrack");
                    auto audio=std::move(film_audio);
                    audio->finish();
                    response.set("frames",Json::Integer(audio_frames));
                    response.set("samples",Json::Integer(audio_frames*48000/audio_fps));
                    response.set("sampleRate",Json::Integer(48000));
                }
                else if(command=="setVehicleMotion"||command=="loadVehicle"||
                        (command=="loadModel"&&request.has("vehicleScript"))){
                    const bool in_place=command!="setVehicleMotion";
                    load_vehicle(request,in_place,&response);
                    if(in_place&&(surface_preview_active()||asset_preview_revision==road_scene_revision))++road_scene_revision;
                    response.set("vehicleMotion",scene.vehicle_motion_status());
                    response.set("effects",scene.effects().status(scene.playback().state()));
                    response.set("playback",playback_state(scene.playback().state()));
                }
                else if(command=="clearVehicleMotion")scene.clear_vehicle_motion();
                else if(command=="setVehicleSound"){
                    scene.set_vehicle_sound(request.string_at("soundRole"),
                        request.find("volume")?std::optional{number(request,"volume")}:std::nullopt,
                        request.has("vehicle")?request.string_at("vehicle"):"");
                    response.set("vehicleMotion",scene.vehicle_motion_status());
                    response.set("effects",scene.effects().status(scene.playback().state()));
                }
                else if(command=="setRunningGear"){
                    if(request.find("enabled")&&!request.at("enabled").as_bool())scene.clear_running_gear();
                    else{
                        std::vector<native_viewer::PreviewBogieYaw> bogies;
                        if(const auto* values=request.find("bogies")){
                            if(!values->is_array()||values->items().size()>512)
                                throw std::invalid_argument("Invalid bogie list");
                            for(const auto& item:values->items()){
                                const auto index=item.at("index").as_int64();
                                if(index<0||index>=512)throw std::invalid_argument("Invalid bogie index");
                                bogies.push_back({int(index),number(item,"yaw")});
                            }
                        }
                        scene.set_running_gear(number(request,"speedKmh"),bogies);
                        if(!scene.playback().state().controlled)scene.playback().configure(30);
                    }
                    response.set("runningGear",scene.running_gear_status());
                }
                else if(command=="getVehicleSounds"||command=="getVehicleScript"){
                    const auto file=std::filesystem::u8path(request.string_at("vehicleScript"));
                    const auto media=root/L"media_soviet";
                    if(command=="getVehicleScript"){
                        const auto script=native_viewer::read_vehicle_motion_script(file,media);
                        if(script.kind==native_viewer::VehicleMotionKind::Unsupported)
                            throw std::invalid_argument(script.diagnostics.empty()?"Invalid vehicle script":script.diagnostics.front());
                        auto definition=Json::Object(),warnings=Json::Array();
                        native_viewer::append_vehicle_script_status(definition,script);
                        namespace detail=native_viewer::vehicle_script_status_detail;
                        definition.set("jointParticles",detail::particles(script,true));
                        definition.set("model",detail::path(script.mesh_path));
                        definition.set("material",detail::path(script.material_path));
                        for(const auto& message:script.diagnostics)warnings.push(detail::text(message));
                        definition.set("diagnostics",std::move(warnings));
                        response.set("definition",std::move(definition));
                    }
                    response.set("profile",sound_profile_state(native_viewer::read_preview_sound_profile(file,media)));
                }
                else if(command=="loadAnimatedModel"||command=="setParticlePreview"||
                        command=="setSoundPreview"||command=="clearPreviewEffects"){
                    using namespace native_viewer;
                    auto& effects=scene.effects();
                    if(scene.has_vehicle_motion()&&command!="clearPreviewEffects")
                        throw std::invalid_argument("Clear vehicle motion before setting standalone effects");
                    if(command=="clearPreviewEffects")scene.clear_vehicle_motion();
                    const auto position=request.find("position")?vector_value(request.at("position")):
                        SceneVector{0,preview_site_elevation(scene.terrain_preset()),0};
                    if(command=="loadAnimatedModel"){
                        const auto rotation=request.find("rotation")?vector_value(request.at("rotation")):SceneVector{};
                        const bool preserve=request.find("preserveView")&&request.at("preserveView").as_bool();
                        const auto bounds=effects.load({request.string_at("model"),request.string_at("material"),
                            request.string_at("animation"),position,rotation});
                        if(!preserve)frame_bounds(bounds);
                    }else if(command=="setParticlePreview"){
                        std::vector<PreviewEmitter> emitters;
                        const auto add=[&](const Json& item){
                            emitters.push_back({item.string_at("effect"),
                                item.find("position")?vector_value(item.at("position")):position,
                                item.find("duration")?number(item,"duration"):0.f});
                        };
                        if(const auto* values=request.find("emitters")){
                            if(!values->is_array()||values->items().size()>16||request.find("effect"))
                                throw std::invalid_argument("Provide one effect or up to 16 emitters");
                            for(const auto& item:values->items())add(item);
                        }else if(!request.string_at("effect").empty())add(request);
                        effects.particles(std::move(emitters));
                    }else if(command=="setSoundPreview"){
                        std::string event;
                        bool loop=true;
                        if(request.find("vehicleScript")){
                            if(request.find("event"))throw std::invalid_argument("Choose one sound event or a vehicle script");
                            const auto profile=read_preview_sound_profile(
                                std::filesystem::u8path(request.string_at("vehicleScript")),root/L"media_soviet");
                            const auto role=request.find("role")?request.string_at("role"):"sound_engine";
                            const auto selected=profile.events.find(role);
                            if(selected==profile.events.end()||selected->second.empty())
                                throw std::invalid_argument("Vehicle has no sound for "+role+
                                    (profile.diagnostics.empty()?"":" ("+profile.diagnostics.front()+")"));
                            event=selected->second;
                            loop=role!="sound_horn"&&role!="sound_engine_start"&&role!="sound_engine_stop"&&
                                 role!="sound_engine_geardown"&&role!="sound_engine_gearup";
                            response.set("profile",sound_profile_state(profile));
                        }else event=request.string_at("event");
                        if(request.find("loop"))loop=request.at("loop").as_bool();
                        const float pitch=request.find("pitch")?number(request,"pitch"):1.f;
                        effects.sound({event,position,request.find("volume")?number(request,"volume"):0.f,loop,pitch});
                    }else effects.clear();
                    auto& clock=scene.playback();
                    if(command!="clearPreviewEffects"&&!clock.state().controlled)clock.configure(30);
                    response.set("effects",effects.status(clock.state()));
                }
                else if(command=="getState"){
                    response.set("vehicleMotion",scene.vehicle_motion_status());
                    response.set("playback",playback_state(scene.playback().state()));
                    response.set("effects",scene.effects().status(scene.playback().state()));
                    response.set("runningGear",scene.running_gear_status());
                    response.set("worldLights",scene.world_light_status());
                    response.set("flowingWater",scene.flowing_water_status());
                    response.set("roadSurfacePreview",surface_preview_active()?surface_preview_layout:Json::Null());
                    response.set("roadSceneRevision",Json::Integer(road_scene_revision));
                    response.set("inputSuspended",Json::Bool(input_suspended));
                    response.set("camera",camera_json(scene.camera()));response.set("environment",environment_json(scene.environment()));
                    response.set("groundElevation",Json::Number(preview_site_elevation(scene.terrain_preset())));
                    const auto fog_state=scene.preview_fog();auto fog=Json::Object();
                    fog.set("enabled",Json::Bool(fog_state.enabled));fog.set("length",Json::Number(fog_state.length));fog.set("width",Json::Number(fog_state.width));
                    response.set("previewFog",std::move(fog));
                    auto actor_diagnostics=Json::Array();for(const auto& diagnostic:road_user_diagnostics)actor_diagnostics.push(Json::String(diagnostic));
                    response.set("roadUserDiagnostics",std::move(actor_diagnostics));
                    response.set("terrainPreset",Json::String(native_viewer::terrain_preset_name(scene.terrain_preset())));
                    const auto water=scene.water();auto water_state=Json::Object();water_state.set("enabled",Json::Bool(water.enabled));water_state.set("level",Json::Number(water.level));response.set("water",std::move(water_state));
                    response.set("width",Json::Integer(width));response.set("height",Json::Integer(height));
                    response.set("cameraMode",Json::String(controller.mode_name()));response.set("interactive",Json::Bool(interactive));response.set("daylight",Json::Number(scene.daylight()));
                    response.set("timeOfDay",Json::Number(scene.time_of_day()));response.set("sunDirection",vector_json(scene.sun_direction()));
                    const auto& light = scene.clock_lighting();
                    auto lighting = Json::Object();
                    const auto phase = scene.selected_phase();
                    lighting.set("phase",phase ? Json::String(native_viewer::game_phase_name(*phase)) : Json::Null());
                    lighting.set("cycleDate",Json::Number(light.cycle_date));
                    lighting.set("source",Json::String(native_viewer::clock_preset_name(light.source)));
                    lighting.set("destination",Json::String(native_viewer::clock_preset_name(light.destination)));
                    lighting.set("blend",Json::Number(light.factor));
                    lighting.set("darkness",Json::Number(light.darkness));
                    response.set("lighting",std::move(lighting));
                    response.set("underground",Json::Bool(scene.underground()));response.set("model",Json::String(scene.model_path()));response.set("primitiveCount",Json::Integer(scene.primitives().size()));response.set("billboardCount",Json::Integer(billboards.entries().size()));
                    auto billboard_states=Json::Array();for(const auto& b:billboards.entries()){auto value=Json::Object();value.set("id",Json::String(b.id));value.set("strength",Json::Number(b.strength));if(b.flash_phase>=0)value.set("flashPhase",Json::Integer(b.flash_phase));billboard_states.push(std::move(value));}response.set("billboards",std::move(billboard_states));
                    response.set("modelShaderProfile",Json::String(std::string(native_viewer::shader_profile_name(scene.model_shader_profile()))));
                    auto surface_states=Json::Array();for(const auto& layer:roads->layers()){auto value=Json::Object();value.set("id",Json::String(layer.id));value.set("shaderProfile",Json::String(std::string(native_viewer::shader_profile_name(layer.shader_profile))));surface_states.push(std::move(value));}response.set("surfaceLayers",std::move(surface_states));
                    auto instance_states=Json::Array();for(const auto& model_instance:scene.model_instances()){
                        if(scene.has_vehicle_motion()&&model_instance.static_vehicle)continue;
                        auto value=Json::Object();value.set("id",Json::String(model_instance.id));
                        value.set("shaderProfile",Json::String(std::string(native_viewer::shader_profile_name(model_instance.shader_profile))));
                        value.set("model",Json::String(model_instance.model));value.set("material",Json::String(model_instance.material));
                        if(!model_instance.emissive_material.empty())
                            value.set("emissiveMaterial",Json::String(model_instance.emissive_material));
                        if(!model_instance.emissive_model.empty())
                            value.set("emissiveModel",Json::String(model_instance.emissive_model));
                        value.set("position",vector_json(model_instance.position));value.set("rotation",vector_json(model_instance.rotation));
                        value.set("scale",Json::Number(model_instance.scale));value.set("mirrorX",Json::Bool(model_instance.mirror_x));
                        value.set("meshPart",Json::Integer(model_instance.mesh_part));value.set("axisScale",vector_json(model_instance.axis_scale));
                        instance_states.push(std::move(value));
                    }response.set("modelInstances",std::move(instance_states));
                    response.set("road",Json::String(rail_loaded||bridge_loaded?"":road_path));response.set("inputEnabled",Json::Bool(input_enabled));response.set("embedded",Json::Bool(embedded));
                    response.set("roadSourceDefinition",Json::String(rail_loaded||bridge_loaded?"":road_source_path.string()));
                    response.set("roadJunctionScene",Json::Bool(!rail_loaded&&!bridge_loaded&&!road_path.empty()&&road_junction_scene));
                    response.set("junctionCataloguePreview",Json::Bool(junction_asset_active()));
                    response.set("rail",Json::String(rail_loaded&&!bridge_loaded?road_path:""));
                    response.set("railSourceDefinition",Json::String(rail_loaded&&!bridge_loaded?road_source_path.string():""));
                    response.set("railEra",Json::String(std::string(rail_era.begin(),rail_era.end())));response.set("railLength",Json::Number(rail_length));response.set("railForm",Json::String(rail_form));
                    response.set("bridge",Json::String(bridge_loaded?road_path:""));response.set("bridgeSourceDefinition",Json::String(bridge_loaded?road_source_path.string():""));
                    response.set("bridgeKind",Json::String(bridge_loaded?(rail_loaded?"rail":"road"):""));
                    response.set("bridgeEra",Json::String(std::string(bridge_era.begin(),bridge_era.end())));response.set("bridgeLength",Json::Number(bridge_length));
                    response.set("bridgeHeight",Json::Number(bridge_display_height));response.set("bridgeRequestedHeight",Json::Number(bridge_height));
                    if(road_surface_bounds){auto bounds=Json::Object();bounds.set("minimum",vector_json(road_surface_bounds->minimum));bounds.set("maximum",vector_json(road_surface_bounds->maximum));response.set(bridge_loaded?"bridgeBounds":rail_loaded?"railBounds":"roadSurfaceBounds",std::move(bounds));}
                    response.set("roadEra",Json::String(std::string(road_era.begin(),road_era.end())));response.set("roadLength",Json::Number(road_length));
                    response.set("season",Json::String(native_viewer::scene_season_name(selected_season)));
                    response.set("treeCount",Json::Integer(tree_instances.size()+road_trees.size()));
                    response.set("roadTreeCount",Json::Integer(road_trees.size()));
                    auto tree_states=Json::Array();for(const auto& tree:road_trees){auto value=Json::Object();value.set("id",Json::String(tree.id));value.set("type",Json::String(tree.type));value.set("position",vector_json(tree.position));tree_states.push(std::move(value));}response.set("roadTrees",std::move(tree_states));
                    response.set("treeTypeCount",Json::Integer(tree_catalogue?tree_catalogue->types.size():0));response.set("hidden",Json::Bool(hidden));response.set("renderedFrames",Json::Integer(rendered_frames));
                }else if(command=="setSceneCamera"){
                    select_camera(request.string_at("camera"));
                    response.set("camera",camera_json(scene.camera()));
                    response.set("sceneCamera",Json::String(scene.scene_camera_id()));
                }else if(command=="setCamera"||command=="setEditorCamera"){
                    auto camera=scene.camera();
                    if(request.has("fov"))camera.fov=number(request,"fov");
                    if(!request.has("fov")||request.has("x")||request.has("y")||request.has("z")||request.has("yaw")||request.has("pitch")){
                        camera.x=number(request,"x");camera.y=number(request,"y");camera.z=number(request,"z");
                        camera.yaw=number(request,"yaw");camera.pitch=number(request,"pitch");
                    }
                    if(command=="setEditorCamera")controller.set_editor_camera(camera);
                    else controller.set_camera(camera);
                    scene.set_scene_camera(nullptr);
                    scene.set_camera(controller.camera());
                    explicit_camera=true;
                    response.set("camera",camera_json(scene.camera()));
                }
                else if(command=="setCameraMode"){
                    change_camera_mode(request.string_at("mode"));
                    response.set("cameraMode",Json::String(controller.mode_name()));
                    response.set("roadSceneRevision",Json::Integer(road_scene_revision));
                }
                else if(command=="loadScene"){
                    load_scene(std::filesystem::u8path(request.string_at("file")),request.has("preserveView")&&request.at("preserveView").as_bool());
                    response.set("roadSceneRevision",Json::Integer(road_scene_revision));
                }
                else if(command=="loadRoad"){
                    const auto era=request.find("era")?request.string_at("era"):"default";
                    const auto source=request.find("sourceDefinition")?std::filesystem::u8path(request.string_at("sourceDefinition")):std::filesystem::path{};
                    load_road(std::filesystem::u8path(request.string_at("definition")),std::wstring(era.begin(),era.end()),request.find("length")?number(request,"length"):native_viewer::default_road_length_meters,request.find("preserveView")&&request.at("preserveView").as_bool(),source,request.find("junctionScene")&&request.at("junctionScene").as_bool());
                    response.set("roadSceneRevision",Json::Integer(road_scene_revision));
                }
                else if(command=="setJunctionPreview"){
                    const auto era=request.find("era")?request.string_at("era"):"default";
                    const auto catalogue=std::filesystem::u8path(request.string_at("catalogue"));
                    if(!catalogue.is_absolute())throw std::invalid_argument("Junction preview catalogue must use an absolute path.");
                    const auto runtime=content_root.empty()?root/"WorldOverhaul":content_root;
                    const auto definition=runtime/"config/infrastructure/roads/native"/
                        (era=="late"?"road_asphaltside/road_asphaltside.ini":"road_brickside/road_brickside.ini");
                    const bool preserve=request.find("preserveView")&&request.at("preserveView").as_bool();
                    load_road(definition,std::wstring(era.begin(),era.end()),44.f,preserve,{},true,false,"auto",false,6.f,catalogue,
                        read_signal_selection(request,true));
                    response.set("roadSceneRevision",Json::Integer(road_scene_revision));
                    reset_input();
                }
                else if(command=="setJunctionSignalPhase"){
                    const auto revision=request.at("sceneRevision").as_int64();
                    const auto selection=read_signal_selection(request,false);
                    const bool applied=junction_asset_active()&&revision==static_cast<std::int64_t>(road_scene_revision);
                    if(applied) {
                        apply_junction_signal_selection(selection);
                        junction_signal_selection=selection;
                    }
                    response.set("applied",Json::Bool(applied));
                    response.set("roadSceneRevision",Json::Integer(road_scene_revision));
                }
                else if(command=="focusJunctionElement"){
                    const auto element=request.string_at("element");
                    if(element!="traffic_light"&&element!="priority_main"&&element!="priority_giveway"&&element!="pedestrian_crossing"&&element!="markings")
                        throw std::invalid_argument("Unknown junction element.");
                    const auto revision=request.at("sceneRevision").as_int64();
                    bool focused=false;
                    if(junction_asset_active()&&revision==static_cast<std::int64_t>(road_scene_revision)) {
                        if(element=="markings"&&junction_marking_bounds) {
                            if(ground_mode||editor_mode)change_camera_mode("center-orbit");
                            controller.set_junction_asset_view(*junction_marking_bounds,float(width)/height);
                            focused=true;
                        }else if(const auto focus=junction_focus.find(element);focus!=junction_focus.end()) {
                            const auto bounds=scene.model_instances_bounds(focus->second.model_ids);
                            const auto forward=scene.model_instance_forward(focus->second.face_id);
                            if(bounds&&forward) {
                                auto fitted=controller;
                                if(ground_mode||editor_mode)fitted.set_mode("center-orbit");
                                if(fitted.set_junction_element_view(*bounds,*forward,float(width)/height)) {
                                    if(ground_mode||editor_mode)change_camera_mode("center-orbit");
                                    controller=std::move(fitted);
                                    focused=true;
                                }
                            }
                        }
                        if(!focused)set_junction_overview();
                        scene.set_camera(controller.camera());
                        explicit_camera=false;reset_input();
                    }
                    response.set("focused",Json::Bool(focused));
                    response.set("roadSceneRevision",Json::Integer(road_scene_revision));
                }
                else if(command=="focusAssetModel"){
                    const auto id=request.string_at("model");
                    const auto revision=request.at("sceneRevision").as_int64();
                    bool focused=false;
                    if(asset_preview_revision==road_scene_revision&&revision==static_cast<std::int64_t>(road_scene_revision)) {
                        const std::vector<std::string> ids{id};
                        const auto bounds=scene.model_instances_bounds(ids);
                        auto forward=scene.model_instance_forward(id);
                        if(bounds&&forward) {
                            if(request.find("reverseFace")&&request.at("reverseFace").as_bool()) {
                                forward->x=-forward->x;
                                forward->z=-forward->z;
                            }
                            auto fitted=controller;
                            if(ground_mode||editor_mode)fitted.set_mode("center-orbit");
                            if(fitted.set_junction_element_view(*bounds,*forward,float(width)/height)){
                                if(ground_mode||editor_mode)change_camera_mode("center-orbit");
                                controller=std::move(fitted);
                                scene.set_camera(controller.camera());
                                explicit_camera=false;reset_input();
                                focused=true;
                            }
                        }
                    }
                    response.set("focused",Json::Bool(focused));
                    response.set("roadSceneRevision",Json::Integer(road_scene_revision));
                }
                else if(command=="setRoadEra"){
                    const auto era=request.string_at("era");
                    if(era!="default"&&era!="old"&&era!="mid"&&era!="late")throw std::runtime_error("Road era must be default, old, mid or late");
                    if(road_path.empty()||rail_loaded||bridge_loaded)throw std::runtime_error("No road is loaded");
                    load_road(std::filesystem::u8path(road_path),std::wstring(era.begin(),era.end()),road_length,true,road_source_path,road_junction_scene);reset_input();
                    response.set("roadSceneRevision",Json::Integer(road_scene_revision));
                }
                else if(command=="setRoadSurfacePreview"){
                    const bool preserve=!request.find("preserveView")||request.at("preserveView").as_bool();
                    load_surface_preview(std::filesystem::u8path(request.string_at("material")),preserve);
                    response.set("roadSceneRevision",Json::Integer(road_scene_revision));reset_input();
                }
                else if(command=="setRailClassPreview"){
                    const auto runtime=content_root.empty()?root/"WorldOverhaul":content_root;
                    native_viewer::RailClassPreviewRequest preview;
                    preview.basic=request.find("basic")&&request.at("basic").as_bool();
                    preview.profile_file=std::filesystem::u8path(request.string_at("profileFile"));
                    if(!preview.profile_file.is_absolute())throw std::invalid_argument("Rail class preview draft must use an absolute path.");
                    preview.class_id=std::filesystem::u8path(request.string_at("classId")).wstring();
                    if(request.find("era"))preview.era=std::filesystem::u8path(request.string_at("era")).wstring();
                    if(request.find("tramPoleId"))preview.tram_pole_id=std::filesystem::u8path(request.string_at("tramPoleId")).wstring();
                    if(const auto* values=request.find("catalogueDrafts")){
                        if(!values->is_array()||values->items().size()>12)throw std::invalid_argument("Expected at most 12 catalogue draft files.");
                        for(const auto& value:values->items()){
                            const auto source=std::filesystem::u8path(value.string_at("source"));
                            const auto draft=std::filesystem::u8path(value.string_at("draft"));
                            if(!source.is_absolute()||!draft.is_absolute()||!std::filesystem::is_regular_file(draft)||
                                !preview.catalogue_drafts.emplace(std::filesystem::weakly_canonical(source),draft).second)
                                throw std::invalid_argument("Invalid or repeated rail catalogue draft.");
                        }
                    }
                    const bool preserve=request.find("preserveView")&&request.at("preserveView").as_bool()
                        &&rail_class_preview_revision==road_scene_revision;
                    auto data=native_viewer::prepare_rail_class_preview(runtime/"config/infrastructure",
                        runtime/"vfx/infrastructure",root/"media_soviet",preview);
                    if(preview.basic)response.set("railAssets",rail_class_assets(data));
                    const bool empty=data.layers.empty()&&data.accessories.empty();
                    load_road(preview.profile_file,preview.era,data.length,preserve,{},false,true,"auto",false,6.f,{}, {},&data,preview.basic);
                    if(!preserve)focus_rail_class(request.find("section")?request.string_at("section"):"overview");
                    response.set("sceneRevision",Json::Integer(road_scene_revision));
                    response.set("empty",Json::Bool(empty));
                    reset_input();
                }
                else if(command=="focusRailClassSection"){
                    const auto* expected=request.find("sceneRevision");
                    const bool current=rail_class_preview_revision==road_scene_revision &&
                        (!expected||expected->as_int64()==static_cast<std::int64_t>(road_scene_revision));
                    response.set("focused",Json::Bool(current&&focus_rail_class(request.string_at("section"))));
                    response.set("sceneRevision",Json::Integer(road_scene_revision));
                }
                else if(command=="loadRail"){
                    const auto era=request.find("era")?request.string_at("era"):"default";
                    const auto source=request.find("sourceDefinition")?std::filesystem::u8path(request.string_at("sourceDefinition")):std::filesystem::path{};
                    const auto form=request.find("form")?request.string_at("form"):"auto";
                    load_road(std::filesystem::u8path(request.string_at("definition")),std::wstring(era.begin(),era.end()),request.find("length")?number(request,"length"):200.f,request.find("preserveView")&&request.at("preserveView").as_bool(),source,false,true,form);response.set("roadSceneRevision",Json::Integer(road_scene_revision));reset_input();
                }
                else if(command=="setRailEra"){
                    const auto era=request.string_at("era");
                    if(road_path.empty()||!rail_loaded||bridge_loaded||rail_class_preview_revision==road_scene_revision)
                        throw std::runtime_error("No standalone rail definition is loaded");
                    load_road(std::filesystem::u8path(road_path),std::wstring(era.begin(),era.end()),rail_length,true,road_source_path,false,true,rail_form);response.set("roadSceneRevision",Json::Integer(road_scene_revision));reset_input();
                }
                else if(command=="loadBridge"){
                    const auto era=request.find("era")?request.string_at("era"):"default";
                    const auto source=request.find("sourceDefinition")?std::filesystem::u8path(request.string_at("sourceDefinition")):std::filesystem::path{};
                    load_road(std::filesystem::u8path(request.string_at("definition")),std::wstring(era.begin(),era.end()),request.find("length")?number(request,"length"):200.f,
                        request.find("preserveView")&&request.at("preserveView").as_bool(),source,false,false,"auto",true,request.find("height")?number(request,"height"):6.f);response.set("roadSceneRevision",Json::Integer(road_scene_revision));reset_input();
                }
                else if(command=="setBridgeEra"){
                    if(road_path.empty()||!bridge_loaded)throw std::runtime_error("No bridge is loaded");
                    const auto era=request.string_at("era");
                    load_road(std::filesystem::u8path(road_path),std::wstring(era.begin(),era.end()),bridge_length,true,road_source_path,false,false,"auto",true,bridge_height);response.set("roadSceneRevision",Json::Integer(road_scene_revision));reset_input();
                }
                else if(command=="resetView"){
                    scene.set_scene_camera(nullptr);
                    if(junction_asset_active())set_junction_overview();
                    else if(rail_loaded&&rail_class_preview_revision!=road_scene_revision&&road_surface_bounds){
                        if(ground_mode||editor_mode)change_camera_mode("center-orbit");
                        if(bridge_loaded)controller.set_bridge_asset_view(*road_surface_bounds,float(width)/height,false,guideway_zoom);
                        else if(rail_tunnel_loaded)controller.set_rail_tunnel_view(*road_surface_bounds,float(width)/height);
                        else controller.set_rail_definition_view(*road_surface_bounds,float(width)/height);
                        reset_camera=controller.camera();ground_return_camera.reset();
                    }
                    else if(electricity_line_active()){
                        if(ground_mode||editor_mode)change_camera_mode("center-orbit");
                        controller.set_electricity_line_view(*electricity_line_bounds,float(width)/height);
                        reset_camera=controller.camera();ground_return_camera.reset();
                    }
                    else if(bridge_asset_active()){
                        if(ground_mode||editor_mode)change_camera_mode("center-orbit");
                        controller.set_bridge_asset_view(*bridge_asset_bounds,float(width)/height);
                        reset_camera=controller.camera();ground_return_camera.reset();
                    }else if(scene.terrain_preset()==native_viewer::TerrainPreset::Bridge){
                        if(ground_mode||editor_mode)change_camera_mode("center-orbit");
                        controller.set_bridge_view(float(width)/height);reset_camera=controller.camera();ground_return_camera.reset();
                    }else if(!rail_loaded&&!road_path.empty()&&road_surface_bounds&&initial_top){
                        if(ground_mode||editor_mode)change_camera_mode("center-orbit");
                        const auto& b=*road_surface_bounds;
                        const float low[]{b.minimum.x,b.minimum.y,b.minimum.z},high[]{b.maximum.x,b.maximum.y,b.maximum.z};
                        controller.set_aspect_ratio(float(width)/height);
                        controller.set_top_road_view(low,high);
                        reset_camera=controller.camera();ground_return_camera.reset();
                    }else{auto reset=reset_camera;if(ground_mode||editor_mode)reset.pitch=0;controller.set_camera(reset);}
                    scene.set_camera(controller.camera());explicit_camera=false;reset_input();
                }
                else if(command=="clearRoad"){if(!rail_loaded&&!bridge_loaded){clear_road();controller.clear_model();}}
                else if(command=="clearRail"){if(rail_loaded&&!bridge_loaded){clear_road();controller.clear_model();}}
                else if(command=="clearBridge"){if(bridge_loaded){
                    clear_road();controller.clear_model();
                    if(scene.terrain_preset()==native_viewer::TerrainPreset::Bridge)controller.set_bridge_view(float(width)/height,true);
                }}
                else if(command=="listTreeTypes"){
                    if(!tree_catalogue)throw std::runtime_error("Tree catalogue is not enabled; start with --trees or --tree-catalogue");
                    auto values=Json::Array();for(const auto& tree:tree_catalogue->types){auto value=Json::Object();value.set("id",Json::Integer(tree.id));value.set("type",Json::String(tree.internal_name));value.set("name",Json::String(tree.name));values.push(std::move(value));}response.set("types",std::move(values));
                }
                else if(command=="replaceTrees"){
                    if(!forest)throw std::runtime_error("Tree catalogue is not enabled; start with --trees or --tree-catalogue");
                    const auto& values=request.at("trees");
                    if(!values.is_array()||values.items().size()>native_viewer::forest_instance_limit)
                        throw std::runtime_error("trees must be an array of at most "+std::to_string(native_viewer::forest_instance_limit)+" entries");
                    std::vector<native_viewer::TreeInstanceState> candidate;candidate.reserve(values.items().size());
                    for(const auto& value:values.items()){
                        native_viewer::TreeInstanceState tree;tree.id=value.string_at("id");const auto& type=value.at("type");
                        if(type.is_integer()){
                            const auto id=type.as_int64();const auto found=std::find_if(tree_catalogue->types.begin(),tree_catalogue->types.end(),[&](const auto& item){return item.id==id;});
                            if(found==tree_catalogue->types.end())throw std::runtime_error("Unknown tree catalogue id: "+std::to_string(id));tree.type=found->internal_name;
                        }else tree.type=type.as_string();
                        tree.position=vector_value(value.at("position"));candidate.push_back(std::move(tree));
                    }
                    auto all=candidate;all.insert(all.end(),road_trees.begin(),road_trees.end());
                    forest->replace_instances(all);tree_instances=std::move(candidate);response.set("treeCount",Json::Integer(all.size()));
                    scene.fixture_hosts_changed();
                    if(asset_preview_revision==road_scene_revision)++road_scene_revision;
                }
                else if(command=="clearTrees"){
                    if(!forest)throw std::runtime_error("Tree catalogue is not enabled; start with --trees or --tree-catalogue");
                    forest->replace_instances(road_trees);tree_instances.clear();
                    scene.fixture_hosts_changed();
                    if(asset_preview_revision==road_scene_revision)++road_scene_revision;
                }
                else if(command=="loadModel"){
                    const auto profile=request.find("shaderProfile")?native_viewer::parse_model_shader_profile(request.string_at("shaderProfile")):
                        preview_profile(std::filesystem::u8path(request.string_at("model")),std::nullopt);
                    scene.load_model(request.string_at("model"),request.string_at("material"),profile);
                    scene.clear_vehicle_motion();
                    if(surface_preview_active()||asset_preview_revision==road_scene_revision)++road_scene_revision;
                    if(!request.find("preserveView")||!request.at("preserveView").as_bool())frame_model();
                }
                else if(command=="replaceAssetScene"||command=="setFactoryConnectionPreview"||command=="setBridgeAssetPreview"){
                    std::vector<std::string> framing_models;
                    if(const auto* values=request.find("framingModels");values&&!values->is_null()){
                        if(!values->is_array()||values->items().size()>4096)throw std::invalid_argument("Invalid asset framing model list");
                        for(const auto& value:values->items())framing_models.push_back(value.as_string());
                    }
                    const bool factory=command=="setFactoryConnectionPreview";
                    const bool electricity_line=command=="replaceAssetScene"&&request.find("electricityLine")&&request.at("electricityLine").as_bool();
                    const bool underground_line=electricity_line&&request.find("undergroundElectricityLine")&&request.at("undergroundElectricityLine").as_bool();
                    std::optional<native_viewer::BridgeAssetTerrain> bridge_site;
                    std::vector<native_viewer::ModelInstanceState> instances;
                    std::vector<native_viewer::RoadPreviewLayer> layers;
                    std::vector<native_viewer::PrimitiveState> primitives;
                    std::vector<native_viewer::BillboardState> lights;
                    if(command=="setBridgeAssetPreview"){
                        auto placement=bridge_asset_value(request);
                        bridge_site=native_viewer::BridgeAssetTerrain{placement.half_length,placement.bank_elevation};
                        instances=native_viewer::place_road_bridge_asset(placement,billboard_constants,
                            [&](float x,float z){return native_viewer::bridge_asset_height(*bridge_site,x,z);});
                        if(instances.empty())throw std::invalid_argument("The selected bridge alignment has no drawable deck.");
                    }else if(factory){
                        native_viewer::FactoryConnectionPreview preview;
                        preview.width=number(request,"width");
                        preview.vertical_offset=number(request,"verticalOffset");
                        if(request.find("length"))preview.length=number(request,"length");
                        if(request.find("sampleDistance"))preview.sample_distance=number(request,"sampleDistance");
                        if(request.find("selectedRole"))preview.selected_role=request.string_at("selectedRole");
                        const auto& materials=request.at("materials");
                        if(!materials.is_object())throw std::invalid_argument("Factory connection materials must be an object.");
                        for(const auto role:native_viewer::factory_connection_material_roles){
                            const auto* material=materials.find(std::string(role));
                            if(material&&!material->is_null())
                                preview.materials.emplace(role,std::filesystem::u8path(material->as_string()));
                        }
                        layers=native_viewer::factory_connection_layers(preview);
                        response.set("empty",Json::Bool(layers.empty()));
                    }else{
                        const auto& values=request.at("instances");
                        if(!values.is_array()||values.items().size()>4096)throw std::runtime_error("instances must be an array of at most 4096 models");
                        for(const auto& value:values.items())instances.push_back(model_instance_value(value));
                        layers=surface_layers_value(request.at("layers"),visuals);
                        const auto& primitive_values=request.at("primitives");const auto& billboard_values=request.at("billboards");
                        if(!primitive_values.is_array()||primitive_values.items().size()>1024||!billboard_values.is_array()||billboard_values.items().size()>1024)
                            throw std::runtime_error("primitives and billboards must be arrays of at most 1024 entries");
                        std::set<std::string> ids;
                        for(const auto& value:primitive_values.items()){auto p=primitive_value(value);if(!ids.insert(p.id).second)throw std::runtime_error("Duplicate scene object ID");primitives.push_back(std::move(p));}
                        for(const auto& value:billboard_values.items()){auto p=billboard_value(value);if(!ids.insert(p.id).second)throw std::runtime_error("Duplicate scene object ID");lights.push_back(std::move(p));}
                    }
                    const bool preserve=request.find("preserveView")?request.at("preserveView").as_bool():!factory&&!bridge_site;
                    const auto previous_site=scene.bridge_asset_terrain();
                    const auto previous_rail_bridge_terrain=scene.rail_bridge_terrain();
                    const bool previous_underground=scene.underground();
                    const auto previous_terrain=scene.terrain_preset();
                    const auto previous_water=scene.water();
                    const auto old_instances=scene.model_instances();const auto old_layers=roads->layers();
                    const auto old_primitives=scene.primitives();const auto old_lights=billboards.entries();
                    const auto old_trees=forest?forest->instances():std::vector<native_viewer::TreeInstanceState>{};
                    // Commands execute between frames. Each collection prepares before
                    // publishing; restore earlier collections if a later load rejects.
                    try{
                        if(electricity_line||previous_terrain==native_viewer::TerrainPreset::ElectricityLine)
                            scene.set_underground(underground_line);
                        if(bridge_site){
                            scene.set_bridge_asset_terrain(*bridge_site);
                            if(previous_terrain!=native_viewer::TerrainPreset::BridgeAsset)switch_terrain(native_viewer::TerrainPreset::BridgeAsset);
                        }else if(electricity_line){
                            if(previous_terrain!=native_viewer::TerrainPreset::ElectricityLine)switch_terrain(native_viewer::TerrainPreset::ElectricityLine);
                        }else if(previous_terrain==native_viewer::TerrainPreset::ElectricityLine){
                            switch_terrain(electricity_return_terrain.value_or(native_viewer::TerrainPreset::Flat));
                        }
                        scene.set_rail_bridge_terrain({});
                        scene.replace_primitives(primitives);billboards.replace(lights);scene.replace_model_instances(instances);roads->replace(layers);if(forest&&!old_trees.empty())forest->replace_instances({});
                    }
                    catch(...){const auto failure=std::current_exception();
                        try{
                            scene.set_underground(previous_underground);
                            if(scene.terrain_preset()!=previous_terrain)switch_terrain(previous_terrain);
                            scene.set_rail_bridge_terrain(previous_rail_bridge_terrain);
                            if(bridge_site){
                                scene.set_bridge_asset_terrain(previous_site);
                            }
                            scene.set_water(previous_water);
                            scene.replace_primitives(old_primitives);billboards.replace(old_lights);scene.replace_model_instances(old_instances);roads->replace(old_layers);if(forest&&!old_trees.empty())forest->replace_instances(old_trees);
                        }
                        catch(...){running=false;throw std::runtime_error("Asset scene failed and its previous scene could not be restored");}
                        std::rethrow_exception(failure);
                    }
                    if(electricity_line&&previous_terrain!=native_viewer::TerrainPreset::ElectricityLine)electricity_return_terrain=previous_terrain;
                    else if(!electricity_line)electricity_return_terrain.reset();
                    scene.clear_model();clear_edit_targets();++road_scene_revision;forget_network();rail_loaded=false;bridge_loaded=false;road_surface_bounds.reset();clear_scene_zoom_limits();
                    road_base_instances.clear();for(auto& season:road_citizen_instances)season.clear();road_lights.clear();road_light_states.clear();road_light_factor=-1;
                    tree_instances.clear();road_trees.clear();
                    asset_light_states.clear();asset_light_factor=-1;
                    for(const auto& b:lights)if(b.style==native_viewer::BillboardStyle::LampGlow||b.style==native_viewer::BillboardStyle::GroundLight)asset_light_states.push_back(b);
                    auto bounds=scene.model_instances_bounds();
                    const auto include=[&](native_viewer::SceneVector point){
                        if(!bounds)bounds=native_viewer::ModelBounds{point,point};
                        else{auto& b=*bounds;b.minimum={std::min(b.minimum.x,point.x),std::min(b.minimum.y,point.y),std::min(b.minimum.z,point.z)};b.maximum={std::max(b.maximum.x,point.x),std::max(b.maximum.y,point.y),std::max(b.maximum.z,point.z)};}
                    };
                    for(const auto& layer:layers)for(const auto& v:layer.vertices)include({v.x,v.y,v.z});
                    if(!framing_models.empty()){
                        if(const auto subject=scene.model_instances_bounds(framing_models))bounds=subject;
                    }
                    if(bounds)asset_preview_revision=road_scene_revision;
                    response.set("roadSceneRevision",Json::Integer(road_scene_revision));
                    // Markers must not enlarge otherwise well-defined asset framing.
                    if(!bounds)for(const auto& p:primitives)if(p.visible)include(p.position);
                    if(bounds&&electricity_line){
                        const bool retain_view=preserve&&electricity_line_revision&&*electricity_line_revision+1==road_scene_revision;
                        electricity_line_bounds=*bounds;electricity_line_revision=road_scene_revision;
                        auto fitted=controller;
                        if(ground_mode||editor_mode)fitted.set_mode("center-orbit");
                        fitted.set_electricity_line_view(*bounds,float(width)/height);
                        reset_camera=fitted.camera();
                        if(retain_view)controller.set_electricity_line_view(*bounds,float(width)/height,true);
                        else {if(ground_mode||editor_mode)change_camera_mode("center-orbit");controller=fitted;}
                        scene.set_camera(controller.camera());
                    }else if(bounds&&(bridge_site||scene.terrain_preset()==native_viewer::TerrainPreset::Bridge) && asset_preview_revision==road_scene_revision){
                        bridge_asset_bounds=*bounds;bridge_asset_revision=road_scene_revision;
                        auto fitted=controller;
                        fitted.set_bridge_asset_view(*bounds,float(width)/height);
                        reset_camera=fitted.camera();
                        if(preserve)controller.set_bridge_asset_view(*bounds,float(width)/height,true);
                        else controller=fitted;
                        scene.set_camera(controller.camera());
                    }else if(bounds){const float low[]{bounds->minimum.x,bounds->minimum.y,bounds->minimum.z},high[]{bounds->maximum.x,bounds->maximum.y,bounds->maximum.z};
                        controller.set_model_bounds(low,high,float(width)/height,!preserve,preserve);if(initial_top&&!preserve)controller.set_top_view();scene.set_camera(controller.camera());
                        auto fitted=controller;fitted.set_model_bounds(low,high,float(width)/height,true);if(initial_top)fitted.set_top_view();reset_camera=fitted.camera();
                    }else controller.clear_model();
                    reset_input();
                }
                else if(command=="refreshTrees"){
                    const auto& values=request.at("trees");
                    if(!values.is_array()||values.items().size()>native_viewer::forest_instance_limit)
                        throw std::runtime_error("trees must be an array of at most "+std::to_string(native_viewer::forest_instance_limit)+" entries");
                    std::vector<native_viewer::TreeInstanceState> candidate;candidate.reserve(values.items().size());
                    for(const auto& value:values.items()){native_viewer::TreeInstanceState tree;tree.id=value.string_at("id");tree.type=value.string_at("type");tree.position=vector_value(value.at("position"));candidate.push_back(std::move(tree));}
                    const bool preserve=request.find("preserveView")?request.at("preserveView").as_bool():true;
                    const auto previous_path=tree_catalogue_path;
                    if(request.find("catalogue"))tree_catalogue_path=std::filesystem::u8path(existing_asset(request,"catalogue"));
                    auto all=candidate;
                    try{replace_forest_instances(all,true);}catch(...){tree_catalogue_path=previous_path;throw;}
                    tree_instances=std::move(candidate);response.set("treeCount",Json::Integer(all.size()));
                    scene.clear_model();scene.clear_model_instances();scene.replace_primitives({});roads->clear();billboards.replace({});
                    scene.set_rail_bridge_terrain({});road_trees.clear();clear_edit_targets();++road_scene_revision;forget_network();rail_loaded=false;bridge_loaded=false;road_surface_bounds.reset();clear_scene_zoom_limits();
                    road_base_instances.clear();for(auto& season:road_citizen_instances)season.clear();road_lights.clear();road_light_states.clear();road_light_factor=-1;
                    asset_light_states.clear();asset_light_factor=-1;
                    if(!tree_instances.empty()){
                        asset_preview_revision=road_scene_revision;
                        float low[]{1000000,1000000,1000000},high[]{-1000000,-1000000,-1000000};
                        for(const auto& tree:tree_instances){
                            const auto type=std::find_if(tree_catalogue->types.begin(),tree_catalogue->types.end(),[&](const auto& t){return t.internal_name==tree.type;});
                            const float height=type==tree_catalogue->types.end()?20:type->preview_height;
                            const float ground=scene.terrain_height(tree.position.x,tree.position.z),radius=height*.6f;
                            low[0]=std::min(low[0],tree.position.x-radius);low[1]=std::min(low[1],ground);low[2]=std::min(low[2],tree.position.z-radius);
                            high[0]=std::max(high[0],tree.position.x+radius);high[1]=std::max(high[1],ground+height);high[2]=std::max(high[2],tree.position.z+radius);
                        }
                        controller.set_model_bounds(low,high,float(width)/height,!preserve,preserve);scene.set_camera(controller.camera());
                        auto fitted=controller;fitted.set_model_bounds(low,high,float(width)/height,true);reset_camera=fitted.camera();
                    }
                    response.set("roadSceneRevision",Json::Integer(road_scene_revision));
                }
                else if(command=="replaceWorldLights"){
                    scene.replace_world_lights(native_viewer::read_fixture_scene(request));
                }
                else if(command=="setFixtureTurn"||command=="setWorldLightGroup"||command=="setWorldLightPower"){
                    response.set("changed",Json::Integer(scene.edit_world_lights(request)));
                }
                else if(command=="replaceModelInstances"){
                    const auto& values=request.at("instances");if(!values.is_array()||values.items().size()>4096)throw std::runtime_error("instances must be an array of at most 4096 models");
                    std::vector<native_viewer::ModelInstanceState> candidate;candidate.reserve(values.items().size());
                    for(const auto& value:values.items())candidate.push_back(model_instance_value(value));
                    scene.replace_model_instances(candidate);scene.set_rail_bridge_terrain({});clear_edit_targets();++road_scene_revision;forget_network();rail_loaded=false;bridge_loaded=false;road_surface_bounds.reset();clear_scene_zoom_limits();
                }
                else if(command=="clearModelInstances"){scene.set_rail_bridge_terrain({});scene.clear_model_instances();clear_edit_targets();++road_scene_revision;forget_network();rail_loaded=false;bridge_loaded=false;road_surface_bounds.reset();clear_scene_zoom_limits();}
                else if(command=="replaceSurfaceLayers"){
                    auto candidate=surface_layers_value(request.at("layers"),visuals);roads->replace(candidate);scene.set_rail_bridge_terrain({});clear_edit_targets();++road_scene_revision;forget_network();rail_loaded=false;bridge_loaded=false;road_surface_bounds.reset();clear_scene_zoom_limits();
                }
                else if(command=="clearSurfaceLayers"){scene.set_rail_bridge_terrain({});roads->clear();clear_edit_targets();++road_scene_revision;forget_network();rail_loaded=false;bridge_loaded=false;road_surface_bounds.reset();clear_scene_zoom_limits();}
                else if(command=="clearModel"){scene.clear_vehicle_motion();scene.clear_model();controller.clear_model();if(surface_preview_active()||asset_preview_revision==road_scene_revision)++road_scene_revision;}
                else if(command=="pickBuildingTerrain"){
                    const auto hit=scene.pick_building_terrain(
                        {number(request,"x"),number(request,"y"),number(request,"z")},
                        {number(request,"dx"),number(request,"dy"),number(request,"dz")},number(request,"radius",true));
                    response.set("hit",Json::Bool(hit.has_value()));
                    if(hit){
                        response.set("x",Json::Number(hit->position.x));
                        response.set("y",Json::Number(hit->position.y));
                        response.set("z",Json::Number(hit->position.z));
                        response.set("nx",Json::Number(hit->normal.x));
                        response.set("ny",Json::Number(hit->normal.y));
                        response.set("nz",Json::Number(hit->normal.z));
                    }
                }
                else if(command=="getBuildingSite")get_building_site(scene,request,response);
                else if(command=="getTerrainHeight"){
                    const float x=number(request,"x"),z=number(request,"z");
                    if(!std::isfinite(x)||!std::isfinite(z)||std::max(std::abs(x),std::abs(z))>scene.terrain_extent()*.5f)
                        throw std::invalid_argument("Terrain sample lies outside the world");
                    response.set("y",Json::Number(scene.terrain_preset()==native_viewer::TerrainPreset::Scene?
                        scene.scene_ground(x,z):scene.terrain_height(x,z)));
                }
                else if(command=="setTerrainPreset"){
                    const auto preset=native_viewer::parse_terrain_preset(request.string_at("preset"));switch_terrain(preset);
                    controller.set_camera(scene.camera());scene.set_camera(controller.camera());reset_input();
                    response.set("groundElevation",Json::Number(preview_site_elevation(preset)));
                }
                else if(command=="digTerrain"){
                    const float x=number(request,"x"),y=number(request,"y");
                    const float radius=number(request,"radius"),depth=number(request,"depth");
                    response.set("changed",Json::Bool(scene.dig_terrain(x,y,radius,depth)));
                }
                else if(command=="resetTerrainEdits"){
                    response.set("changed",Json::Bool(scene.reset_terrain_edits()));
                }
                else if(command=="setWater"){
                    const auto prior=scene.water();
                    auto water=prior;if(auto v=request.find("enabled"))water.enabled=v->as_bool();
                    if(request.find("level"))water.level=number(request,"level");
                    scene.set_water(water);
                    if(active_scene&&active_scene->flowing_water&&scene.terrain_preset()==native_viewer::TerrainPreset::Scene&&
                       (water.enabled!=prior.enabled||water.level!=prior.level)){
                        try{scene.prepare_flowing_water(active_scene->flowing_water)();}
                        catch(...){scene.set_water(prior);throw;}
                    }
                }
                else if(command=="setUnderground")scene.set_underground(request.at("enabled").as_bool());
                else if(command=="setDaylight")scene.set_daylight(number(request,"value"));
                else if(command=="setPhase")scene.set_phase(native_viewer::parse_game_phase(request.string_at("phase")));
                else if(command=="setTime"){
                    const auto hour=number(request,"hour");
                    if(request.at("hour").as_number()<0||request.at("hour").as_number()>24)throw std::runtime_error("Time must be within 0..24 hours");
                    scene.set_time_of_day(hour);
                }
                else if(command=="setSeason"){
                    const auto value=request.string_at("season");
                    native_viewer::SceneSeason season;
                    if(value=="grow")season=native_viewer::SceneSeason::Grow;
                    else if(value=="harvest")season=native_viewer::SceneSeason::Harvest;
                    else if(value=="winter")season=native_viewer::SceneSeason::Winter;
                    else throw std::runtime_error("Season must be grow, harvest or winter");
                    if(season!=selected_season&&!road_path.empty()) {
                        auto instances=road_base_instances;
                        const auto& citizens=road_citizen_instances[static_cast<std::size_t>(season)];
                        instances.insert(instances.end(),citizens.begin(),citizens.end());
                        scene.replace_model_instances(instances);
                    }
                    if(active_scene&&season!=selected_season)
                        scene.set_citizens(active_scene->citizens,root/"media_soviet",content_root.empty()?root/"WorldOverhaul":content_root,season);
                    scene.set_season(season);if(forest)forest->set_season(season);selected_season=season;
                }
                else if(command=="setInteractive"){interactive=request.at("enabled").as_bool();reset_input();if(!interactive)clear_hover();}
                else if(command=="setVisible"){hidden=!request.at("visible").as_bool();if(hidden){scene.effects().pause();reset_input();clear_hover();}ShowWindow(window.value,hidden?SW_HIDE:SW_SHOW);}
                else if(command=="setFrameStream"){
                    const std::string name=request.string_at("name");
                    if(name.empty())frame_stream.reset();
                    else {
                        if(!hidden || dimension(request,"width")!=width || dimension(request,"height")!=height)
                            throw std::invalid_argument("Editor frame mapping requires a hidden viewer at its current dimensions");
                        frame_stream=std::make_unique<native_viewer::FrameStream>(name,width,height,scene.frame_device_resource());
                    }
                    frame_stream_name=name;
                }
                else if(command=="captureFootpathIcon"){
                    capture_footpath_icon(request,candidate.as_int64(),response);
                }
                else if(command=="captureRoadSurfacePreview"||command=="captureAssetPreview"||command=="captureRailDefinitionPreview"||command=="captureLightSide"||command=="captureLightTop"||command=="captureModelSide"){
                    capture_catalogue_preview(request,candidate.as_int64(),response,command);
                }
                else if(command=="captureEditorFrame"){
                    if(!frame_stream)throw std::runtime_error("Set an editor frame mapping before capturing");
                    const auto& t=scene.playback().state();
                    if(film_audio&&(!t.controlled||t.playing||t.fps!=audio_fps||t.frame!=audio_next_frame))
                        throw std::invalid_argument("Audio expects paused frame "+std::to_string(audio_next_frame)+" at "+std::to_string(audio_fps)+" fps");
                    const auto* include_lighting=request.find("includeLighting");
                    const bool capture_metadata=include_lighting && include_lighting->as_bool();
                    draw_scene(0.f);
                    const auto sequence=frame_stream->publish(candidate.as_int64());
                    response.set("playback",playback_state(scene.preview_time()));
                    if(!scene.preview_time().controlled){
                        if(const auto delay=engine.world_lights().next_blink_seconds())
                            response.set("nextBlinkSeconds",Json::Number(*delay));
                    }
                    response.set("vehicleMotion",scene.vehicle_motion_status());
                    response.set("effects",scene.effects().status(scene.preview_time()));
                    if(capture_metadata)response.set("captureMetadata",native_viewer::capture_frame_metadata(scene));
                    engine.end_frame();
                    ++rendered_frames;
                    if(film_audio){
                        scene.append_scene_audio(*film_audio);
                        ++audio_next_frame;++audio_frames;
                    }
                    response.set("frameSequence",Json::Integer(sequence));
                }
                else if(command=="renderFrame"){
                    if(requested_frames>=16)throw std::runtime_error("At most 16 explicit frames may be queued");
                    ++requested_frames;
                }
                else if(command=="addPrimitive"){auto p=primitive_value(request.at("primitive"));for(const auto& b:billboards.entries())if(b.id==p.id)throw std::runtime_error("Object ID already exists");scene.add_primitive(p);}
                else if(command=="addBillboard"){auto b=billboard_value(request.at("billboard"));for(const auto& p:scene.primitives())if(p.id==b.id)throw std::runtime_error("Object ID already exists");billboards.add(b);}
                else if(command=="updateBillboard"){auto b=billboard_value(request.at("billboard"));billboards.update(b);for(auto& original:asset_light_states)if(original.id==b.id){original=b;asset_light_factor=-1;}}
                else if(command=="removeBillboard"){const auto id=request.string_at("objectId");billboards.remove(id);std::erase_if(asset_light_states,[&](const auto& b){return b.id==id;});}
                else if(command=="updatePrimitive")scene.update_primitive(primitive_value(request.at("primitive")));
                else if(command=="removePrimitive")scene.remove_primitive(request.string_at("objectId"));
                else if(command=="moveCamera"){scene.move_camera(number(request,"forward",true),number(request,"right",true),number(request,"up",true),number(request,"yaw",true),number(request,"pitch",true));scene.set_scene_camera(nullptr);controller.set_camera(scene.camera());scene.set_camera(controller.camera());explicit_camera=true;}
                else if(command=="setEnvironment"){
                    auto environment=scene.environment();
                    if(auto v=request.find("terrain"))environment.terrain=v->as_bool();
                    if(auto v=request.find("sky"))environment.sky=v->as_bool();
                    if(auto v=request.find("shadows"))environment.shadows=v->as_bool();
                    if(auto v=request.find("weather"))environment.weather=v->as_string();
                    scene.set_environment(environment);
                    if(request.find("weather"))scene.set_daylight(environment.weather=="night"?1.f:environment.weather=="sunset"?.5f:0.f);
                }else if(command=="setPreviewFog") {
                    auto state=scene.preview_fog();state.enabled=request.at("enabled").as_bool();
                    if(request.find("length"))state.length=number(request,"length");
                    if(request.find("width"))state.width=number(request,"width");
                    scene.set_preview_fog(state);
                }else if(command=="setInput"){
                    const auto* enabled=request.find("enabled");
                    const auto* inset=request.find("groundControlInset");
                    const auto* suspended=request.find("suspended");
                    if(!enabled&&!inset&&!suspended)throw std::runtime_error("setInput requires enabled, suspended or groundControlInset");
                    int next_inset=ground_control_inset;
                    if(inset){
                        if(!inset->is_integer()||inset->as_int64()<0||inset->as_int64()>8192)
                            throw std::runtime_error("groundControlInset must be an integer from 0 to 8192");
                        next_inset=static_cast<int>(inset->as_int64());
                    }
                    if(enabled)change_camera_mode(enabled->as_bool()?"Free":"Off");
                    if(suspended){input_suspended=suspended->as_bool();reset_input();clear_hover();refresh_viewer_cursor(window.value);}
                    if(next_inset!=ground_control_inset){ground_control_inset=next_inset;reset_input();refresh_viewer_cursor(window.value);}
                }
                else if(command=="resize"){
                    const auto w=dimension(request,"width"),h=dimension(request,"height");
                    if(w!=width||h!=height){
                        const auto prior_camera=controller.camera();
                        const bool at_reset=((!ground_mode&&!editor_mode)||(rail_loaded&&rail_class_preview_revision!=road_scene_revision))&&
                            std::abs(prior_camera.x-reset_camera.x)<.001f&&std::abs(prior_camera.y-reset_camera.y)<.001f&&
                            std::abs(prior_camera.z-reset_camera.z)<.001f&&std::abs(prior_camera.yaw-reset_camera.yaw)<.00001f&&
                            std::abs(prior_camera.pitch-reset_camera.pitch)<.00001f;
                        // This C3D version has no verified resize export. Recreate
                        // owned render targets while the scene retains API state.
                        frame_stream_name.clear(); // The editor supplies a mapping at the new dimensions.
                        release_renderer();
                        RECT new_bounds{0,0,static_cast<LONG>(w),static_cast<LONG>(h)};
                        if(!embedded)AdjustWindowRect(&new_bounds,style,FALSE);
                        SetWindowPos(window.value,nullptr,0,0,new_bounds.right-new_bounds.left,new_bounds.bottom-new_bounds.top,SWP_NOMOVE|SWP_NOZORDER|SWP_NOACTIVATE);
                        try{initialize_renderer(w,h);}
                        catch(...){running=false;throw;}
                        width=w;height=h;controller.set_aspect_ratio(float(width)/height);
                        if(basic_class_view&&rail_class_preview_revision==road_scene_revision&&road_surface_bounds){
                            auto fitted=controller;
                            fitted.set_rail_class_view(*road_surface_bounds,float(width)/height);
                            reset_camera=fitted.camera();
                            if(at_reset)controller=fitted;
                        }else if(rail_loaded&&rail_class_preview_revision!=road_scene_revision&&road_surface_bounds){
                            auto fitted=controller;
                            if(ground_mode||editor_mode)fitted.set_mode("center-orbit");
                            if(bridge_loaded)fitted.set_bridge_asset_view(*road_surface_bounds,float(width)/height,false,guideway_zoom);
                            else if(rail_tunnel_loaded)fitted.set_rail_tunnel_view(*road_surface_bounds,float(width)/height);
                            else fitted.set_rail_definition_view(*road_surface_bounds,float(width)/height);
                            reset_camera=fitted.camera();
                            if(at_reset)controller=fitted;
                        }else if(electricity_line_active()){
                            auto fitted=controller;
                            if(ground_mode||editor_mode)fitted.set_mode("center-orbit");
                            fitted.set_electricity_line_view(*electricity_line_bounds,float(width)/height);
                            reset_camera=fitted.camera();
                            if(at_reset)controller=fitted;
                        }else if(bridge_asset_active()){
                            auto fitted=controller;
                            fitted.set_bridge_asset_view(*bridge_asset_bounds,float(width)/height);
                            reset_camera=fitted.camera();
                            if(at_reset)controller=fitted;
                        }else if(scene.terrain_preset()==native_viewer::TerrainPreset::Bridge){
                            auto fitted=controller;
                            if(ground_mode||editor_mode)fitted.set_mode("center-orbit");
                            fitted.set_bridge_view(float(width)/height);reset_camera=fitted.camera();
                            if(at_reset)controller.set_camera(reset_camera);
                        }else if(!rail_loaded&&!road_path.empty()&&road_surface_bounds&&initial_top){
                            const auto& b=*road_surface_bounds;
                            const float low[]{b.minimum.x,b.minimum.y,b.minimum.z},high[]{b.maximum.x,b.maximum.y,b.maximum.z};
                            auto fitted=controller;
                            if(ground_mode||editor_mode)fitted.set_mode("center-orbit");
                            fitted.set_top_road_view(low,high);reset_camera=fitted.camera();
                            if(at_reset)controller.set_camera(reset_camera);
                        }
                        scene.set_camera(controller.camera());
                    }
                }else if(command=="shutdown")running=false;
                else throw std::runtime_error("Unknown command: "+command);
                if(command=="getState"||command=="setAudioZoom")
                    response.set("audioZoom",Json::Bool(scene.audio_zoom()));
                if(command=="ping"||command=="getState"||command=="startRecording"||command=="stopRecording")
                    response.set("recording",recording.status());
                if(command=="getState"||command=="loadScene"||command=="captureEditorFrame"||command=="setVehicleSound") {
                    if(command!="getState")response.set("camera",camera_json(scene.camera()));
                    response.set("sceneCamera",Json::String(scene.scene_camera_id()));
                    if(active_scene)response.set("scene",native_viewer::scene_summary(*active_scene,scene));
                    response.set("traffic",scene.traffic_status());
                    response.set("citizens",scene.citizen_status());
                }
                if(command=="getState"||command=="loadScene"||command=="loadRoad"||command=="loadRail"||
                   command=="setRailClassPreview"||command=="loadBridge")
                    response.set("motionRoutes",native_viewer::motion_route_list(motion_routes));
            }catch(const std::exception& error){
                response=Json::Object();response.set("id",id);response.set("ok",Json::Bool(false));response.set("error",Json::String(error.what()));
                if(commands)commands->send(response.dump());
                if(startup_command)throw;
                return;
            }
            if(commands)commands->send(response.dump());
        };
        if(!startup.empty()){
            if(std::filesystem::file_size(startup)>1024*1024)throw std::runtime_error("Startup commands exceed 1 MiB");
            std::ifstream stream(startup,std::ios::binary);if(!stream)throw std::runtime_error("Cannot open startup commands");
            std::string line;unsigned count=0;
            while(std::getline(stream,line)){
                if(line.size()>65536||++count>1024)throw std::runtime_error("Startup command limit exceeded");
                if(!line.empty()&&line.back()=='\r')line.pop_back();
                if(!line.empty())execute(line,true);
                if(!running)break;
            }
        }
        if(!editor_mode)reset_camera=controller.camera();
        if(!hidden)ShowWindow(window.value,embedded?SW_SHOW:show);
        if(commands && running){
            auto ready=Json::Object();ready.set("event",Json::String("ready"));ready.set("protocol",Json::Integer(1));
            ready.set("hwnd",Json::String(std::to_string(reinterpret_cast<std::uintptr_t>(window.value))));
            auto capabilities=Json::Array();for(auto name:{"ping","getState","setCamera","moveCamera","resetView","setEnvironment","resize","setInput","shutdown","setCameraMode","loadModel","clearModel","replaceModelInstances","clearModelInstances","replaceSurfaceLayers","clearSurfaceLayers","setTerrainPreset","setWater","setUnderground","setDaylight","setTime","setSeason","setPreviewFog","setInteractive","setVisible","renderFrame","addPrimitive","updatePrimitive","removePrimitive","addBillboard","updateBillboard","removeBillboard","loadRoad","setRoadEra","clearRoad","loadRail","setRailClassPreview","focusRailClassSection","setRailEra","clearRail","loadBridge","setBridgeEra","clearBridge","replaceAssetScene","focusAssetModel","setFactoryConnectionPreview","refreshTrees","listTreeTypes","replaceTrees","clearTrees"})capabilities.push(Json::String(name));
            capabilities.push(Json::String("setPhase"));
            capabilities.push(Json::String("loadScene"));
            for(const auto* name:{"replaceWorldLights","setFixtureTurn","setWorldLightGroup","setWorldLightPower"})
                capabilities.push(Json::String(name));
            capabilities.push(Json::String("setEditorCamera"));
            for(auto name:{"setSceneCamera","startSceneAudio","finishSceneAudio","startRecording","stopRecording","setAudioZoom"})capabilities.push(Json::String(name));
            capabilities.push(Json::String("setFrameStream"));
            capabilities.push(Json::String("digTerrain"));
            capabilities.push(Json::String("flowingWater"));
            capabilities.push(Json::String("pickBuildingTerrain"));
            capabilities.push(Json::String("getBuildingSite"));
            capabilities.push(Json::String("getTerrainHeight"));
            capabilities.push(Json::String("resetTerrainEdits"));
            capabilities.push(Json::String("setBridgeAssetPreview"));
            capabilities.push(Json::String("captureEditorFrame"));
            capabilities.push(Json::String("loadVehicle"));
            capabilities.push(Json::String("setVehicleMotion"));
            capabilities.push(Json::String("setVehicleSound"));
            capabilities.push(Json::String("clearVehicleMotion"));
            for(auto name:{"setPlaybackClock","play","pause","seek","step","resetPlaybackClock",
                           "loadAnimatedModel","setParticlePreview","getVehicleScript","getVehicleSounds","setSoundPreview","clearPreviewEffects","setRunningGear"})
                capabilities.push(Json::String(name));
            capabilities.push(Json::String("captureFootpathIcon"));
            capabilities.push(Json::String("setRoadSurfacePreview"));
            capabilities.push(Json::String("captureRoadSurfacePreview"));
            capabilities.push(Json::String("setJunctionPreview"));
            capabilities.push(Json::String("focusJunctionElement"));
            capabilities.push(Json::String("setJunctionSignalPhase"));
            capabilities.push(Json::String("captureAssetPreview"));
            capabilities.push(Json::String("captureRailDefinitionPreview"));
            capabilities.push(Json::String("captureLightSide"));
            capabilities.push(Json::String("captureLightTop"));
            capabilities.push(Json::String("captureModelSide"));
            ready.set("capabilities",std::move(capabilities));commands->send(ready.dump());
        }
        auto previous=std::chrono::steady_clock::now();unsigned frames=0;
        while(running){
            MSG msg{};while(PeekMessageW(&msg,nullptr,0,0,PM_REMOVE)){
                if(msg.message==WM_QUIT)running=false;
                if(msg.hwnd==window.value&&msg.message==WM_KEYDOWN&&(msg.wParam==VK_F8||msg.wParam==VK_F9)
                   &&!embedded&&!hidden&&!input_suspended){
                    if(!(msg.lParam&(1L<<30))){
                        if(msg.wParam==VK_F9)toggle_recording();
                        else {scene.set_audio_zoom(!scene.audio_zoom());refresh_title();}
                    }
                    continue;
                }
                TranslateMessage(&msg);DispatchMessageW(&msg);
            }
            if(parent && (!IsWindow(parent)||WaitForSingleObject(parent_process.value,0)!=WAIT_TIMEOUT))break;
            if(commands){for(const auto& line:commands->poll()){execute(line,false);if(!running)break;}if(commands->disconnected())break;}
            if(!running)break;
            const auto now=std::chrono::steady_clock::now();float dt=std::chrono::duration<float>(now-previous).count();previous=now;if(dt>0.1f)dt=0.1f;
            if(recording.active())dt=1.f/native_viewer::PreviewClock::recording_fps;
            const bool owner_active=GetForegroundWindow()==GetAncestor(window.value,GA_ROOT);
            const bool scene_active=input_enabled&&owner_active&&scene_hovered(window.value);
            const auto held=[](int code){return (GetAsyncKeyState(code)&0x8000)?1.f:0.f;};
            const bool escape_down=(GetAsyncKeyState(VK_ESCAPE)&0x8000)!=0;
            if(!input_suspended&&(ground_mode||editor_mode)&&(input.ground_exit_requested||(owner_active&&escape_down&&!ground_escape_down)))change_camera_mode("center-orbit");
            ground_escape_down=escape_down;
            if(scene_active){
                const bool orbit_content_ready=controller.mode()!=native_viewer::CameraMode::CenterOrbit||!road_path.empty()||surface_preview_active()||scene.model_bounds().has_value();
                if(mouse_orbit_mode&&!orbit_tip_sent&&orbit_content_ready){send_control_tip("orbit");orbit_tip_sent=true;}
                if((ground_mode||editor_mode)&&startup_ground_tip_pending){send_control_tip(editor_mode?"FirstPersonEditor":"ground");startup_ground_tip_pending=false;}
            }
            if(input.point_orbit_pick_pending&&mouse_orbit_mode&&scene_active){
                if(controller.mode()==native_viewer::CameraMode::PointOrbit){
                    const auto pivot=pick_surface(float(input.point_orbit_press_x),float(input.point_orbit_press_y));
                    controller.clear_point_orbit_pivot();
                    input.point_orbit_pivot_valid=pivot&&controller.set_point_orbit_pivot(*pivot);
                }
                input.point_orbit_pick_pending=false;
            }
            if(scene_active&&!ground_mode&&!editor_mode){
                controller.update(held('W')-held('S'),held('D')-held('A'),dt,held(VK_SHIFT)?40.f:10.f);
                if(controller.mode()==native_viewer::CameraMode::Free)controller.zoom_lens(input.lens_wheel);
                else input.wheel+=input.lens_wheel;
                const auto before_wheel=controller.camera();
                controller.wheel(input.wheel);
                const auto after_wheel=controller.camera();
                if(!slide_tip_sent&&controller.mode()==native_viewer::CameraMode::CenterOrbit&&input.wheel>0&&
                    (before_wheel.x!=after_wheel.x||before_wheel.y!=after_wheel.y||before_wheel.z!=after_wheel.z)){
                    send_control_tip("slide");slide_tip_sent=true;
                }
                if(mouse_orbit_mode){
                    if(input.point_orbit_gesture&&input.dragged){
                        if(controller.mode()==native_viewer::CameraMode::CenterOrbit)controller.drag(input.dx,input.dy);
                        else if(input.point_orbit_pivot_valid)controller.point_orbit_drag(input.dx,input.dy);
                    }
                }else if(!ground_mode)controller.drag(input.dx,input.dy);
                scene.set_camera(controller.camera());
            }
            // Both modes poll the active hovered scene, independent of which
            // input queue last owned keyboard focus. The control band is idle.
            if(scene_active&&(ground_mode||editor_mode)){
                controller.update(held('W')-held('S'),held('D')-held('A'),dt,held(VK_SHIFT)?8.f:3.f);
                if(ground_mode&&input.ground_look_pending)
                    controller.drag(input.dx,(controller.camera().pitch-input.ground_pitch)/.005f);
                if(editor_mode&&input.middle)controller.drag(input.dx,input.dy);
                scene.set_camera(controller.camera());
            }
            input.ground_look_pending=false;
            input.wheel=input.lens_wheel=input.dx=input.dy=0;
            if(editor_mode&&edit_marker_selection_limited){
                const auto eye=controller.camera();const float dx=eye.x-edit_marker_selection_eye.x,dz=eye.z-edit_marker_selection_eye.z;
                if(dx*dx+dz*dz>=25.f)show_edit_markers();
            }
            if(commands&&interactive&&scene_active)for(const auto& click:input.clicks){
                const auto hit=pick_scene(float(click.x),float(click.y));
                send_pick_event("click",click.x,click.y,hit,click.button);
            }
            input.clicks.clear();
            if(hover_clear_requested||!editor_mode||!interactive||!scene_active||hidden)clear_hover();
            if(commands&&editor_mode&&interactive&&scene_active&&!hidden&&now>=next_hover){
                POINT cursor{};
                if(GetCursorPos(&cursor)&&ScreenToClient(window.value,&cursor)&&scene_input_point(window.value,cursor.x,cursor.y)){
                    send_pick_event("hover",cursor.x,cursor.y,pick_scene(float(cursor.x),float(cursor.y)));
                    hover_published=true;next_hover=now+std::chrono::milliseconds(100);
                }
            }
            if(!input.pressed){input.point_orbit_gesture=false;input.point_orbit_pivot_valid=false;}
            if(!road_light_states.empty()){
                const float factor=scene.clock_lighting().darkness;
                if(factor!=road_light_factor){for(auto b:road_light_states){b.strength*=factor;billboards.update(b);}road_light_factor=factor;}
            }
            if(!asset_light_states.empty()){
                const float factor=scene.clock_lighting().darkness;
                if(factor!=asset_light_factor){for(auto b:asset_light_states){b.strength*=factor;billboards.update(b);}asset_light_factor=factor;}
            }
            // A hidden helper stays idle unless bounded-frame mode explicitly
            // requests rendering. This supports preload and smoke work without
            // displaying or continuously drawing a window.
            if(!hidden||frame_limit||requested_frames||recording.active()){
                draw_scene(dt);
                if(!capture_frame_path.empty() && frames+1>=frame_limit) {
                    const auto metadata=native_viewer::capture_frame_metadata(scene,capture_frame_path);
                    native_viewer::save_capture_with_metadata(capture_frame_path,metadata,[&]{
                        engine.capture_frame(capture_frame_path,scene.frame_device_resource());
                    });
                }
                const auto& clock=scene.playback().state();
                std::exception_ptr capture_error;
                if(recording.active()){
                    try{recording.capture();}
                    catch(...){capture_error=std::current_exception();}
                }
                engine.end_frame(recording.active()||(active_scene&&clock.playing&&clock.realtime));
                try{
                    if(capture_error)std::rethrow_exception(capture_error);
                    if(recording.active()){
                        if(recording.at_limit())stop_recording();
                        else if(recording.frames()%native_viewer::PreviewClock::recording_fps==0)refresh_title();
                    }
                }catch(const std::exception& e){recording_error(e);}
                ++rendered_frames;if(requested_frames)--requested_frames;
                if(frame_limit && ++frames>=frame_limit)break;
            }
            // A timed wait can cost a complete refresh on a coarse Windows clock.
            if(recording.active())recording.wait_for_tick();
            else if(!active_scene||!scene.playback().state().playing||!scene.playback().state().realtime)
                Sleep(hidden?10:1);
            else if(hidden&&!frame_limit&&!requested_frames)Sleep(10);
            else if(!hidden&&(IsIconic(window.value)||!IsWindowVisible(window.value)))Sleep(16);
            else Sleep(0);
        }
        if(recording.active()){
            try{stop_recording();}
            catch(const std::exception& e){recording_error(e);}
        }
        frame_stream.reset();roads->shutdown();if(forest)forest->shutdown();billboards.shutdown();scene.shutdown();engine.shutdown();if(commands)commands->flush();return 0;
    }catch(const std::exception& error){
        if(argv)LocalFree(argv);
        if(!diagnostic_path.empty())std::ofstream(diagnostic_path,std::ios::app)<<error.what()<<'\n';
        if(sheet_mode)write_cli_line(STD_ERROR_HANDLE,error.what());
        else if(commands){auto message=Json::Object();message.set("event",Json::String("error"));message.set("error",Json::String(error.what()));commands->send(message.dump());commands->flush();}
        else if(!automatic) {
            // IPC and translated messages use UTF-8; the Windows ANSI code page
            // cannot display Cyrillic reliably. Keep malformed diagnostics readable.
            const char* text=error.what();
            const int count=MultiByteToWideChar(CP_UTF8,MB_ERR_INVALID_CHARS,text,-1,nullptr,0);
            std::wstring message;
            if(count>0) {
                message.resize(static_cast<std::size_t>(count));
                if(!MultiByteToWideChar(CP_UTF8,MB_ERR_INVALID_CHARS,text,-1,message.data(),count))message.clear();
            }
            if(message.empty())for(const unsigned char* c=reinterpret_cast<const unsigned char*>(text);*c;++c)
                message.push_back(*c<128?static_cast<wchar_t>(*c):L'?');
            MessageBoxW(nullptr,message.c_str(),L"Native viewer could not start",MB_OK|MB_ICONERROR);
        }
        return 1;
    }
}
