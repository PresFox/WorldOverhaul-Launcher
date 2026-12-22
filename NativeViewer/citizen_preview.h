#pragma once

#include <cstdint>
#include <filesystem>
#include <memory>
#include <optional>
#include <string>
#include <vector>

namespace native_viewer {

struct CitizenPreviewLook {
    std::filesystem::path mesh_path, material_path;
    std::string model_id;
    // Static preview scale for native-unit citizen geometry. The game's near
    // mesh shader varies ScaleFactorWorker from 0.08 to 0.1; this preview keeps
    // the established 0.1 scale rather than changing size with camera height.
    // See CITIZEN_WORKER_ANIMATION_UPDATE.md, "Per-pass global scale".
    // The catalogue supplies no per-model scale.
    float scale{0.1f};
    bool material_is_texture{};
    std::filesystem::path walk_clip_path, idle_clip_path;
};

// Read-only adapter over Core's production looks_data + looks_pick. It never
// registers citizens, generates materials, writes a catalogue or calls C3D.
class CitizenPreviewCatalogue {
public:
    CitizenPreviewCatalogue(const std::filesystem::path& media_root,
        const std::filesystem::path& worldoverhaul_root,
        const std::filesystem::path& source_file = {});

    bool usable() const noexcept;
    const std::vector<std::string>& diagnostics() const noexcept;
    std::size_t diagnostic_count() const noexcept;
    // Era default means Core's eras-off root (normally Mid). Season is
    // 1 Grow, 2 Harvest, 3 Winter. The seed gives stable age, sex and education
    // and reproduces the same weighted outfit/material choice on every call.
    std::optional<CitizenPreviewLook> select(const std::wstring& era, int season,
        std::uint64_t stable_seed, bool resolve_clips=false) const noexcept;

    // Explicit actors keep the requested mesh. Missing MTLs or compatible clips
    // leave the corresponding paths empty for a scene-supplied override.
    std::optional<CitizenPreviewLook> named(const std::string& id, std::uint64_t seed) const noexcept;
    std::optional<CitizenPreviewLook> named(const std::filesystem::path& mesh, std::uint64_t seed) const noexcept;
    // Resolve string literals as catalogue IDs without overload ambiguity.
    std::optional<CitizenPreviewLook> named(const char* id, std::uint64_t seed) const noexcept;

private:
    struct Impl;
    std::shared_ptr<Impl> impl_;
};

} // namespace native_viewer
