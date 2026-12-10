#pragma once
#include <array>
#include <filesystem>
#include <memory>
#include <string>
#include <string_view>

struct ID3D11Resource;
struct ID3D11Texture2D;
namespace updater { class Json; }

namespace native_viewer {
class SurfaceSheetImage {
public:
    SurfaceSheetImage(unsigned width, unsigned height, ID3D11Resource* resource,
                      std::wstring_view title, const std::array<std::wstring, 4>& material_settings,
                      bool comparison = false, bool model_sheet = false);
    ~SurfaceSheetImage();
    float frame_aspect() const noexcept;
    // Zero-based render row and column, independent of the source map row.
    // Model sheets reserve the last cell for capture luminance.
    void add_render(unsigned row, unsigned col, std::wstring_view time_label, std::wstring_view angle_label,
                    const std::filesystem::path& screenshot = {});
    void add_source_maps(const std::array<std::filesystem::path, 3>& paths,
                         const std::array<ID3D11Texture2D*, 3>& textures);
    void add_details(const updater::Json& material, const updater::Json& frames);
    // Encode captured frames and the sheet after every view exists. Each PNG
    // is published only if its destination is free.
    void save(const std::filesystem::path& output);
private:
    struct Impl;
    std::unique_ptr<Impl> impl_;
};
}
