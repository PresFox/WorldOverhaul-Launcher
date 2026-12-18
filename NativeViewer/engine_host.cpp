#include "engine_host.h"
#include "core_effects.h"
#include "world_light_renderer.h"
#include "capture_png.h"
#include "frame_stream.h"
#include "graphics_settings.h"
#include <objbase.h>
#include <array>
#include <cstddef>
#include <cstring>
#include <iostream>

namespace native_viewer {
namespace {
using VoidMethod = void(*)(void*);
using IntMethod = int(*)(void*);
constexpr const char* managers[] = {"Shaders", "Texture", "VertexFormat", "Mesh", "Material", "Font"};
std::string manager_export(const char* operation, const char* manager) {
    return std::string("?") + operation + manager + "Manager@C3D_MIDDLEPOINT@@QEAAXXZ";
}
template<class T> void store(void* object, std::size_t offset, T value) {
    std::memcpy(static_cast<std::byte*>(object) + offset, &value, sizeof(value));
}
std::string native_path(const std::filesystem::path& path) {
    auto result = path.generic_string();
    // C3DPath prefix buffers are 512 bytes and copy without a length argument.
    if (result.size() >= 480) throw std::runtime_error("Native C3D path is too long: " + result);
    return result;
}
}
struct EngineHost::Impl {
    HMODULE dll{};
    GraphicsSettings graphics;
    CoreEffects effects;
    std::unique_ptr<WorldLightRenderer> lamps;
    // x64 C3D_MIDDLEPOINT copy ctor 18001B140 ends at +0x69EB8 (8 bytes).
    // Default ctor 1800AFE30 initializes this exact layout. No x86 offsets used.
    alignas(16) std::array<std::byte, 0x69EC0> middlepoint{};
    void* device{};
    void (*set_default_target)(void*,int){};
    void (*clear_target)(void*,unsigned long,unsigned long,int){};
    VoidMethod display{},destroy_mesh_batch{};
    unsigned initialized_managers{};
    bool device_ready{}, log_ready{}, com_ready{};
    std::filesystem::path private_log, published_log;
    bool live_log{};
    std::filesystem::path previous_directory;
    bool directory_changed{};
};
EngineHost::EngineHost(const std::filesystem::path& private_directory, const std::filesystem::path& log_path)
    : impl_(std::make_unique<Impl>()) {
    impl_->private_log = private_directory / "engine.log";
    impl_->published_log = log_path;
}
EngineHost::~EngineHost() { shutdown(); }
void* EngineHost::middlepoint() const noexcept { return impl_->middlepoint.data(); }
HMODULE EngineHost::module() const noexcept { return impl_->dll; }
std::filesystem::path EngineHost::private_directory() const { return impl_->private_log.parent_path(); }
const GraphicsSettings& EngineHost::graphics_settings() const noexcept { return impl_->graphics; }
WorldLightRenderer& EngineHost::world_lights() const { return *impl_->lamps; }

void EngineHost::initialize(HWND window, const std::filesystem::path& game_root,
                            std::uint32_t width, std::uint32_t height) {
    if (impl_->dll) throw std::runtime_error("C3D host is already initialized");
    if (!window || !width || !height) throw std::runtime_error("Invalid native viewer window dimensions");
    const auto root = std::filesystem::canonical(game_root);
    const auto dll_path = root / L"C3DDLL64.dll";
    impl_->dll = LoadLibraryExW(dll_path.c_str(), nullptr,
        LOAD_LIBRARY_SEARCH_DLL_LOAD_DIR | LOAD_LIBRARY_SEARCH_SYSTEM32);
    if (!impl_->dll) throw std::runtime_error("Cannot load C3DDLL64.dll from " + root.string() +
        " (Windows error " + std::to_string(GetLastError()) + ")");
    try {
        // Native LoadQuadtree uses a 128-byte path buffer. Follow ModelViewer's
        // short logical prefixes, rather than expanding every asset to an
        // absolute installation path. This helper has its own process/CWD.
        impl_->previous_directory = std::filesystem::current_path();
        std::filesystem::current_path(root);
        impl_->directory_changed = true;
        const HRESULT hr = CoInitializeEx(nullptr, COINIT_MULTITHREADED);
        if (FAILED(hr) && hr != RPC_E_CHANGED_MODE) throw std::runtime_error("COM initialization failed");
        impl_->com_ready = SUCCEEDED(hr);
        const auto log = native_path(impl_->private_log);
        resolve<void(*)(int,const char*)>("?C3DLog_Start@@YAXW4C3DLOG_FORMAT@@PEBD@Z")(1, log.c_str());
        impl_->log_ready = true;
        // C3D reopens its path for each write. Publish a link to this session's
        // file so an older viewer cannot append to the new viewer's HTML.
        const auto link = impl_->private_log.parent_path() / "engine.link";
        impl_->live_log = CreateHardLinkW(link.c_str(), impl_->private_log.c_str(), nullptr) &&
            MoveFileExW(link.c_str(), impl_->published_log.c_str(), MOVEFILE_REPLACE_EXISTING);
        resolve<void(*)(const char*)>("?C3DPath_SetPathPrefix@@YAXPEBD@Z")("media_soviet/");
        resolve<void(*)(const char*)>("?C3DPath_SetShaderPathPrefix@@YAXPEBD@Z")("media_soviet/shaders_d3d11/");
        impl_->graphics = GraphicsSettings::load(root / L"media_soviet");
        impl_->effects.initialize(root,impl_->private_log.parent_path());
        impl_->lamps=std::make_unique<WorldLightRenderer>(*this, root / "WorldOverhaul");
        for(const auto& name : impl_->effects.rejected()) impl_->lamps->reject_shader(name);
        resolve<void(*)(bool)>("?Optimization_EnableLowMTLTextures@@YAX_N@Z")(impl_->graphics.save_vram_textures != 0);
        resolve<void*(*)(void*)>("??0C3D_MIDDLEPOINT@@QEAA@XZ")(middlepoint());
        impl_->device = resolve<void*(*)(void*,int)>(
            "?CreateDevice@C3D_MIDDLEPOINT@@QEAAPEAVC3DAPI_DEVICE@@W4_C3DAPI_DEVICE_TYPE@@@Z")(middlepoint(),2);
        if (!impl_->device) throw std::runtime_error("C3D could not create its D3D11 device wrapper");
        // Verified x64 game setup 140103CB0 and C3D Initialize 1800145C0.
        store(impl_->device, 0x10, width);
        store(impl_->device, 0x14, height);
        store(impl_->device, 0x20, std::uint8_t{1}); // windowed
        store(impl_->device, 0x21, static_cast<std::uint8_t>(impl_->graphics.vsync == 1));
        store(impl_->device, 0x24, std::uint32_t{0}); // output index
        store(impl_->device, 0x28, std::uint32_t{0}); // adapter index
        store(impl_->device, 0x30, window);
        const int result = resolve<IntMethod>("?Initialize@C3DAPI_D3D11_DEVICE@@UEAAHXZ")(impl_->device);
        if (result != 0) throw std::runtime_error("C3D D3D11 initialization failed, code " + std::to_string(result));
        impl_->device_ready = true;
        impl_->set_default_target = resolve<void(*)(void*,int)>(
            "?SetRenderTargetsDefault@C3DAPI_D3D11_DEVICE@@UEAAXH@Z");
        impl_->clear_target = resolve<void(*)(void*,unsigned long,unsigned long,int)>(
            "?ClearRenderTarget@C3DAPI_D3D11_DEVICE@@UEAAXKKH@Z");
        impl_->display = resolve<VoidMethod>("?Display@C3DAPI_D3D11_DEVICE@@UEAAXXZ");
        for (const auto manager : managers) {
            resolve<VoidMethod>(manager_export("Initialize",manager).c_str())(middlepoint());
            ++impl_->initialized_managers;
        }
        const auto destroy_batch=resolve<VoidMethod>("?DestroyMeshBatchRender@C3D_MIDDLEPOINT@@QEAAXXZ");
        resolve<VoidMethod>("?InitializeMeshBatchRender@C3D_MIDDLEPOINT@@QEAAXXZ")(middlepoint());
        impl_->destroy_mesh_batch=destroy_batch;
    } catch (...) { shutdown(); throw; }
}
void EngineHost::begin_frame(std::uint32_t clear_color) {
    impl_->set_default_target(impl_->device,-1);
    impl_->clear_target(impl_->device,3,clear_color,-1);
}
void EngineHost::end_frame(bool realtime_scene) {
    // Display (1800153D0) reads the sync interval from the device for each
    // Present. Real-time XML previews run on the playback clock. Waiting for
    // the desktop here can add several refreshes when the editor has focus.
    const bool unsync=realtime_scene&&impl_->graphics.vsync==1;
    if(unsync)store(impl_->device,0x21,std::uint8_t{0});
    impl_->display(impl_->device);
    if(unsync)store(impl_->device,0x21,std::uint8_t{1});
}
void EngineHost::capture_frame(const std::filesystem::path& filename, ID3D11Resource* device_resource) {
    if (!filename.is_absolute() || std::filesystem::exists(filename))
        throw std::runtime_error("Frame capture requires a new absolute filename");
    FrameReadback reader(device_resource);
    auto pixels = std::make_unique_for_overwrite<std::uint32_t[]>(size_t(reader.width()) * reader.height());
    reader.map().copy_bgra(pixels.get(), reader.width());
    auto factory = create_capture_imaging_factory();
    auto bitmap = bitmap_from_pixels(factory.Get(), pixels.get(), reader.width(), reader.height());
    save_capture_png(factory.Get(), bitmap.Get(), filename);
}
void* EngineHost::create_shader(const char* relative_name) {
    const auto load = [&](const std::string& path) -> void* {
        auto* shader = resolve<void*(*)(void*,const char*)>(
            "?CreateManagedShaders@C3D_MIDDLEPOINT@@QEAAPEAVC3DAPI_SHADERS@@PEBD@Z")(middlepoint(),path.c_str());
        if (!shader) return nullptr;
        const int result = resolve<int(*)(void*,const char*)>(
            "?CreateShaders@C3DAPI_D3D11_SHADERS@@UEAAHPEBD@Z")(shader,path.c_str());
        return result==0 || result==3 ? shader : nullptr; // 3 means already loaded.
    };
    auto& effects=impl_->effects;
    if (effects.lit(relative_name)) {
        const auto path=effects.resolve(relative_name);
        // Hold the existing binary open while C3D reads it. Never compile into Core's cache.
        const auto binary=std::filesystem::path("media_soviet/shaders_d3d11")/(path+"x");
        const HANDLE guard=CreateFileW(binary.c_str(),GENERIC_READ,FILE_SHARE_READ,nullptr,OPEN_EXISTING,0,nullptr);
        if (guard!=INVALID_HANDLE_VALUE) {
            struct Close { HANDLE h; ~Close(){CloseHandle(h);} } close{guard};
            if (effects.lit(relative_name)) {
                if (auto* shader=load(path); shader && impl_->lamps->attach(relative_name,shader)) return shader;
            }
        }
        impl_->lamps->reject_shader(relative_name);
        std::cerr << "Core lighting unavailable for " << relative_name << ", using an unlit effect\n";
    } else if (effects.selected(relative_name)) {
        // A selected shader can become stale before its first draw.
        impl_->lamps->reject_shader(relative_name);
    }
    const auto fallback=effects.fallback(relative_name);
    if (auto* shader=load(fallback)) return shader;
    if (std::string_view(relative_name)=="world_overhaul_road.ini" && fallback!="default_road.ini")
        if (auto* shader=load("default_road.ini")) return shader;
    throw std::runtime_error(std::string("Could not load native shader: ") + relative_name);
}
void EngineHost::shutdown() noexcept {
    if (!impl_ || !impl_->dll) return;
    impl_->lamps.reset();
    if(impl_->destroy_mesh_batch){
        impl_->destroy_mesh_batch(middlepoint());
        impl_->destroy_mesh_batch=nullptr;
    }
    // ModelViewer's native cleanup order: mesh, shaders, textures, vertex formats,
    // materials, fonts. Scene resources must already have been destroyed.
    constexpr unsigned order[] = {3,0,1,2,4,5};
    for (auto index : order) if (index < impl_->initialized_managers) {
        auto fn = GetProcAddress(impl_->dll,manager_export("Reset",managers[index]).c_str());
        if (fn) reinterpret_cast<VoidMethod>(fn)(middlepoint());
    }
    impl_->initialized_managers = 0;
    if (impl_->device_ready) {
        auto fn = GetProcAddress(impl_->dll,"?Destroy@C3DAPI_D3D11_DEVICE@@UEAAHXZ");
        if (fn) reinterpret_cast<IntMethod>(fn)(impl_->device);
        impl_->device_ready = false;
    }
    // CreateDevice allocates with the engine's VC11 CRT; never delete using ours.
    if (impl_->device) {
        if (auto crt = GetModuleHandleW(L"msvcr110.dll")) {
            if (auto release = GetProcAddress(crt,"??3@YAXPEAX@Z"))
                reinterpret_cast<VoidMethod>(release)(impl_->device);
        }
        impl_->device = nullptr;
    }
    if (impl_->log_ready) {
        if (auto fn = GetProcAddress(impl_->dll,"?C3DLog_End@@YAXXZ")) reinterpret_cast<void(*)()>(fn)();
        impl_->log_ready = false;
        // Cross-volume builds and filesystems without hard links publish on close.
        if (!impl_->live_log && !MoveFileExW(impl_->private_log.c_str(), impl_->published_log.c_str(),
                                            MOVEFILE_REPLACE_EXISTING | MOVEFILE_COPY_ALLOWED))
            std::cerr << "Could not publish c3d-viewer.html (Windows error " << GetLastError() << ")\n";
    }
    FreeLibrary(impl_->dll);
    impl_->dll = nullptr;
    if (impl_->com_ready) { CoUninitialize(); impl_->com_ready = false; }
    if (impl_->directory_changed) {
        std::error_code error;
        std::filesystem::current_path(impl_->previous_directory,error);
        impl_->directory_changed = false;
        if (error) std::cerr << "Could not restore viewer working directory: " << error.message() << '\n';
    }
}
}
