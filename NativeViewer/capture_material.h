#pragma once
#include "../InjectorUpdater/src/json.h"
#include <array>
#include <filesystem>
#include <set>
#include <string>

namespace native_viewer {
class EngineHost;
// C3D_MATERIAL::InitSubMaterial (18009CD50) initializes 41 texture pointers.
inline constexpr unsigned material_texture_slots = 41;

struct MaterialSlotSource {
    std::filesystem::path source_file;
    std::string authored_token, authored_reference, loader_reference;
    bool fallback{};
};
struct MaterialCaptureSources {
    std::array<MaterialSlotSource, material_texture_slots> slots;
    std::set<std::string> custom_floats, custom_vectors;
};

updater::Json capture_material(const EngineHost& host, void* material,
    const std::filesystem::path& source_file, const MaterialCaptureSources& sources);
}
