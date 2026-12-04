#pragma once

#include <filesystem>
#include <memory>
#include <string_view>

namespace updater { class Json; }
namespace native_viewer {
enum class GamePhase;
std::filesystem::path road_comparison_frame_name(unsigned column, GamePhase phase);

class RoadComparison {
public:
    RoadComparison(const std::filesystem::path& game_root, std::wstring_view name);
    ~RoadComparison();
    RoadComparison(const RoadComparison&) = delete;
    RoadComparison& operator=(const RoadComparison&) = delete;

    const std::filesystem::path& staging_directory() const noexcept { return staging_; }
    const std::filesystem::path& sheet_path() const noexcept { return sheet_; }
    void write_reports(const updater::Json& material, const updater::Json& frames,
                       const std::filesystem::path& runtime_root, unsigned width, unsigned height) const;
    void publish();

private:
    struct CloseLock { void operator()(void* handle) const noexcept; };
    std::unique_ptr<void, CloseLock> lock_;
    std::filesystem::path game_root_, staging_, sheet_;
    bool preserve_staging_ = false;
};
}
