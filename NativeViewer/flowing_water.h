#pragma once

#include "flow_settings.h"
#include <array>
#include <memory>
#include <optional>

namespace updater { class Json; }
namespace native_viewer {
class EngineHost;
struct PreviewTime;

// CPU state survives a device resize. All C3D and D3D calls stay on the render thread.
class FlowingWater final {
public:
    FlowingWater(const FlowSettings& settings, float size, std::optional<float> sea,
                 std::vector<float> ground);
    ~FlowingWater();
    void set_ground(std::vector<float> ground);
    void attach(EngineHost& host, void* terrain, const std::array<void*,3>& textures);
    void detach();
    void validate_seek(const PreviewTime& time) const;
    void draw(const PreviewTime& time, bool recording, void* node, bool twilight);
    updater::Json status() const;
private:
    struct Impl;
    std::unique_ptr<Impl> impl_;
};
}
