#include "world_light_height.h"

#include <chrono>
#include <iostream>
#include <limits>
#include <stdexcept>

namespace {

using namespace native_viewer;

void check(bool condition, const char* message) {
    if (!condition) throw std::runtime_error(message);
}

bool near(float actual, float expected) {
    return std::abs(actual - expected) < 0.000001f;
}

void check_settings() {
    namespace fs = std::filesystem;
    const auto mod = fs::temp_directory_path() / ("wo-height-test-" + std::to_string(
        std::chrono::steady_clock::now().time_since_epoch().count()));
    check(fs::create_directory(mod), "cannot reserve settings fixture");
    struct Cleanup {
        fs::path dir;
        ~Cleanup() { std::error_code ignored; fs::remove_all(dir, ignored); }
    } cleanup{mod};
    const WorldLightHeightSettings missing(mod);
    check(missing.mode == 1 && missing.taps == 8, "wrong missing-file defaults");
    fs::create_directories(mod / "config/core");
    const auto verify = [&](std::string_view text, int mode, int taps) {
        std::ofstream file(mod / "config/core/settings.ini", std::ios::binary);
        file << text;
        file.close();
        check(file.good(), "cannot write settings fixture");
        const WorldLightHeightSettings settings(mod);
        check(settings.mode == mode && settings.taps == taps, "wrong terrain settings");
    };
    verify("\xEF\xBB\xBFworldLightTerrainBlock = \"0\"\r\nworldLightTerrainTaps=12\r\n", 0, 12);
    verify("WORLDLIGHTTERRAINBLOCK=2\nworldLightTerrainTaps=99", 2, 16);
    verify("worldLightTerrainBlock=7\nworldLightTerrainTaps=-1", 1, 2);
    verify("worldLightTerrainBlock=yes\nworldLightTerrainTaps=5.5", 1, 8);
    verify("worldLightTerrainBlock=0\nworldlightterrainblock=2\nworldLightTerrainTaps=4", 1, 4);
}

void check_map_coordinates() {
    const WorldLightHeightMap map{{-120.0f, -4.5f, 85.0f}, {2000.0f, 1200.0f}, 37.0f, {512, 1024}, {512, 1024}};
    WorldLightHeightConstants out;
    check(make_world_light_height_constants(map, world_light_default_height_taps, out), "rectangular map was rejected");
    check(out.height == std::array{-120.0f, 85.0f, 1.0f / 2000.0f, 1.0f / 1200.0f},
        "wrong X/Z map origin or inverse size");
    check(out.height2 == std::array{37.0f, -4.5f, 0.5f / 512.0f, 0.5f / 1024.0f},
        "wrong height scale, Y offset, or half-texel coordinates");
    check(near(out.height3[0], 1024.0f / 1200.0f) && out.height3[1] == 8.0f &&
        out.height3[2] == 0.20f && out.height3[3] == 0.12f, "wrong rectangular-map ray constants");
}

void check_tolerances() {
    WorldLightHeightMap map{{-10000, 0, -10000}, {20000, 20000}, 100, {2048, 2048}, {2048, 2048}};
    WorldLightHeightConstants out;
    check(make_world_light_height_constants(map, 99, out), "standard terrain map was rejected");
    check(near(out.height3[0], 0.1024f) && out.height3[1] == 16 &&
        near(out.height3[2], 0.3515625f) && near(out.height3[3], 0.244140625f),
        "wrong standard terrain precision, tolerance, or tap cap");

    map.size = {640, 800};
    map.texels = {16, 16};
    map.api_texels = {16, 16};
    check(make_world_light_height_constants(map, -99, out), "valid lower texture limit was rejected");
    check(out.height3 == std::array{0.025f, 2.0f, 0.60f, 0.40f}, "wrong ceiling for a coarse height map");

    check(clamp_world_light_height_taps(std::numeric_limits<std::int64_t>::min()) == 2 &&
        clamp_world_light_height_taps(std::numeric_limits<std::int64_t>::max()) == 16 &&
        clamp_world_light_height_taps(12) == 12, "invalid signed tap range");
}

void check_invalid_map_inputs() {
    const WorldLightHeightMap valid{{-500, 10, -500}, {1000, 1000}, 80, {512, 512}, {512, 512}};
    const auto rejected = [&valid](const auto& change) {
        WorldLightHeightMap map = valid;
        WorldLightHeightConstants out;
        check(make_world_light_height_constants(valid, 8, out), "valid preview map was rejected");
        change(map);
        check(!make_world_light_height_constants(map, 8, out), "invalid preview map was accepted");
        check(out == WorldLightHeightConstants{}, "invalid map left stale receiver constants");
    };
    rejected([](auto& map) { map.size[0] = 0; });
    rejected([](auto& map) { map.size[1] = -1; });
    rejected([](auto& map) { map.size[0] = 1000001; });
    rejected([](auto& map) { map.size[0] = std::numeric_limits<float>::min(); });
    rejected([](auto& map) { map.size[1] = std::numeric_limits<float>::infinity(); });
    rejected([](auto& map) { map.offset[2] = std::numeric_limits<float>::quiet_NaN(); });
    rejected([](auto& map) { map.height_scale = 0; });
    rejected([](auto& map) { map.height_scale = std::numeric_limits<float>::infinity(); });
    rejected([](auto& map) { map.texels[0] = map.api_texels[0] = 15; });
    rejected([](auto& map) { map.texels[1] = map.api_texels[1] = 16385; });
    rejected([](auto& map) { map.api_texels[0] = 1024; });
    rejected([](auto& map) { map.api_texels[1] = -512; });
}

} // namespace

int main() {
    try {
        check_settings();
        check_map_coordinates();
        check_tolerances();
        check_invalid_map_inputs();
    } catch (const std::exception& error) {
        std::cerr << error.what() << '\n';
        return 1;
    }
    return 0;
}
