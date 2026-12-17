#pragma once
#include <windows.h>
#include <cstdint>
#include <filesystem>
#include <memory>
#include <stdexcept>
#include <string>

struct ID3D11Resource;

namespace native_viewer {
struct GraphicsSettings;
class WorldLightRenderer;

// One native device per helper process. Scenes borrow the engine and must be
// destroyed before shutdown; the launcher never owns C3D objects across IPC.
class EngineHost {
public:
    EngineHost(const std::filesystem::path& private_directory, const std::filesystem::path& log_path);
    ~EngineHost();
    EngineHost(const EngineHost&) = delete;
    EngineHost& operator=(const EngineHost&) = delete;
    void initialize(HWND window, const std::filesystem::path& game_root,
                    std::uint32_t width, std::uint32_t height);
    void shutdown() noexcept;
    void begin_frame(std::uint32_t clear_color = 0xff8099b3);
    void end_frame(bool realtime_scene=false);
    // Save the completed backbuffer as lossless RGB before presentation.
    void capture_frame(const std::filesystem::path& filename, ID3D11Resource* device_resource);
    void* middlepoint() const noexcept;
    HMODULE module() const noexcept;
    std::filesystem::path private_directory() const;
    const GraphicsSettings& graphics_settings() const noexcept;
    void* create_shader(const char* relative_name);
    WorldLightRenderer& world_lights() const;
    template<class Fn> Fn resolve(const char* decorated_name) const {
        const auto fn = GetProcAddress(module(), decorated_name);
        if (!fn) throw std::runtime_error(std::string("Missing C3D export: ") + decorated_name);
        return reinterpret_cast<Fn>(fn);
    }
private:
    struct Impl;
    std::unique_ptr<Impl> impl_;
};
}
