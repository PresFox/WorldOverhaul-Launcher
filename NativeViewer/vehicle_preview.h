#pragma once
#include <cstdint>
#include <filesystem>
#include <memory>
#include <optional>
#include <string>
#include <vector>

namespace native_viewer {
// True when the model's sibling script.ini declares a VEHICLETYPE_* $TYPE.
// Missing or invalid scripts are treated as generic models.
bool is_vehicle_model(const std::filesystem::path& model);

enum class VehiclePreviewKind { Truck, Tram, Trolley };
struct VehiclePreviewLight {
    float x{}, y{}, z{};
    bool rear{};
};
struct VehiclePreviewPart {
    std::filesystem::path mesh_path, material_path;
    bool mirror_x{true};
    float scale{1}, x{}, y{}, z{}, yaw_degrees{};
    // A straight native JOINT sits at joint_offset + body.min.z - joint.max.z.
    // The caller already reads NMF bounds to place and fit the complete assembly.
    std::optional<float> joint_offset;
    std::vector<VehiclePreviewLight> lights;
};
struct VehiclePreviewAssembly {
    std::string id;
    int start_year{};
    std::vector<VehiclePreviewPart> parts;
};

// Launcher EPS P30 and its Workshop trailers in authored order, centred on local Z=0.
std::optional<VehiclePreviewAssembly> load_eps_p30_preview(const std::filesystem::path& head, const std::filesystem::path& media_root);

// Read-only editor examples, not a second native vehicle registry. Discovery is
// bounded to shipped truck families, powered trams and native trolley families.
// No newer-era fallback is made. The Default view uses the configured Mid range.
class VehiclePreviewCatalogue {
public:
    VehiclePreviewCatalogue(const std::filesystem::path& media_root,
        const std::filesystem::path& worldoverhaul_root);
    std::optional<VehiclePreviewAssembly> select(VehiclePreviewKind kind,
        const std::wstring& era, std::uint64_t stable_seed) const;
    std::vector<VehiclePreviewAssembly> candidates(VehiclePreviewKind kind,
        const std::wstring& era) const;
    const std::vector<std::string>& diagnostics() const noexcept { return diagnostics_; }
    // Explicit invalidation is useful after native asset editing and in fixtures.
    static void clear_cache();
private:
    struct Data;
    std::shared_ptr<const Data> data_;
    std::optional<int> old_before_, mid_first_, mid_last_, late_from_;
    std::vector<std::string> diagnostics_;
};
}
