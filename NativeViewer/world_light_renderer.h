#pragma once
#include "world_light_layout.h"
#include "world_light_depth.h"
#include <filesystem>
#include <optional>
#include <string>

struct ID3D11Resource;
namespace updater { class Json; }

namespace native_viewer {
enum class SceneSeason;
struct PreviewTime;
// One set of receiver bindings per native device. C3D owns the effect pointers.
class WorldLightRenderer {
public:
    WorldLightRenderer(EngineHost& host, const std::filesystem::path& mod);
    ~WorldLightRenderer();
    bool attach(const std::string& name, void* effect);
    void reject_shader(const std::string& name);
    void set_forest(void* native, SceneSeason season);
    void detach_forest(void* native);
    void replace(std::vector<WorldLight> lights, std::vector<WorldLightCaster> casters);
    // Sample before animating fixtures. The subsequent begin() uses this exact instant for all lamps.
    double sample_seconds(const PreviewTime& time);
    void begin(ID3D11Resource* frame, void* terrain, float camera_x, float camera_z, float darkness,
               const PreviewTime& time, bool enabled);
    void detach_terrain();
    void vehicle(bool enable);
    void end();
    float blink_seconds() const;
    std::span<const WorldLight> visible_bulbs() const;
    std::optional<double> next_blink_seconds() const;
    updater::Json status() const;
private:
    struct Impl;
    std::unique_ptr<Impl> impl_;
};
}
