#include "road_shader.h"
#include "engine_host.h"
#include "viewer_road_effect.h"
#include <algorithm>
#include <fstream>

namespace native_viewer {
void* load_road_shader(EngineHost& host, const std::filesystem::path& private_directory) {
    namespace fs = std::filesystem;
    const auto effect = private_directory / "world_overhaul_road.inix";
    // C3D opens a compiled effect by appending 'x' to the requested .ini
    // name, relative to its shader prefix. The managed name field is 128 bytes.
    const auto relative = (private_directory / "world_overhaul_road.ini")
        .lexically_relative(fs::current_path() / "media_soviet/shaders_d3d11");
    const auto name = relative.generic_string();
    if (relative.empty() || relative.is_absolute() || name.size() >= 128 ||
        !std::all_of(name.begin(), name.end(), [](unsigned char ch) { return ch >= 32 && ch < 127; }))
        throw std::runtime_error("Cannot represent the private road shader path in C3D");

    // Road layers and rebuilt devices share this process-private TerrainCache.
    // Only publish the final filename once the complete bytecode is on disk.
    if (!fs::is_regular_file(effect)) {
        const auto temporary = private_directory / "world_overhaul_road.tmp";
        std::ofstream output(temporary, std::ios::binary | std::ios::trunc);
        output.write(reinterpret_cast<const char*>(viewer_road_effect), sizeof(viewer_road_effect));
        output.close();
        if (!output) throw std::runtime_error("Could not stage the embedded WorldOverhaul road shader");
        fs::rename(temporary, effect);
    }
    return host.create_shader(name.c_str());
}
}
