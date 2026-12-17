#pragma once

#include <cstdint>
#include <filesystem>
#include <memory>
#include <vector>

namespace native_viewer {

class SceneHeightmap final {
public:
    static std::shared_ptr<const SceneHeightmap> load(
        const std::filesystem::path& path, float size, float min_height, float max_height);

    float offset(float x, float z) const noexcept;
    std::uint32_t width() const noexcept { return width_; }
    std::uint32_t height() const noexcept { return height_; }
    float min_height() const noexcept { return min_height_; }
    float max_height() const noexcept { return max_height_; }

private:
    SceneHeightmap(std::uint32_t width, std::uint32_t height, float size,
                   float min_height, float max_height, std::uint32_t sample_max,
                   std::vector<std::uint16_t> samples);

    std::uint32_t width_{};
    std::uint32_t height_{};
    float size_{};
    float min_height_{};
    float max_height_{};
    std::uint32_t sample_max_{};
    std::vector<std::uint16_t> samples_;
};

} // namespace native_viewer
