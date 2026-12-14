#include "core_effects.h"

#include <chrono>
#include <fstream>
#include <iostream>
#include <iterator>
#include <stdexcept>

namespace {

namespace fs = std::filesystem;
using native_viewer::CoreEffects;
using namespace std::chrono_literals;

constexpr std::string_view road = "world_overhaul_road.ini";
constexpr std::string_view stock_road = "default_road.ini";
constexpr std::string_view water = "default_water.ini";
constexpr auto staged_water = "WorldOverhaul/cache/core/shaders/core/wo_default_water.ini";
constexpr std::string_view stock_effects[] = {
    "default_perpixel.ini", "default_perpixel2.ini", "default_trees.ini",
    "default_grass.ini", "default_terrain.ini", "default_terrain_old.ini"
};
constexpr auto installed_road = "WorldOverhaul/vfx/infrastructure/shaders/world_overhaul_road.ini";
constexpr auto staged_road = "WorldOverhaul/cache/core/shaders/infrastructure/world_overhaul_road.ini";
constexpr auto staged_road_binary = "WorldOverhaul/cache/core/shaders/infrastructure/world_overhaul_road.inix";

void check(bool condition, const char* message) {
    if (!condition) throw std::runtime_error(message);
}

struct Fixture {
    fs::path root = fs::temp_directory_path() / ("wo-core-effects-test-" + std::to_string(
        std::chrono::steady_clock::now().time_since_epoch().count()));

    Fixture() { check(fs::create_directory(root), "Could not reserve temporary test directory"); }
    ~Fixture() { std::error_code ignored; fs::remove_all(root, ignored); }
};

void write(const fs::path& path, std::string_view bytes) {
    fs::create_directories(path.parent_path());
    std::ofstream output(path, std::ios::binary);
    output.write(bytes.data(), static_cast<std::streamsize>(bytes.size()));
    output.close();
    check(static_cast<bool>(output), "Could not write temporary test file");
}

void copy(const fs::path& root, const fs::path& fixture, const fs::path& relative) {
    const auto destination = fixture / relative;
    fs::create_directories(destination.parent_path());
    fs::copy_file(root / relative, destination, fs::copy_options::overwrite_existing);
}

void test_fallback(const fs::path& root) {
    const auto staging = root / "private";
    fs::create_directories(staging);
    CoreEffects effects;
    effects.initialize(root, staging);
    for (const auto name : stock_effects)
        check(!effects.lit(name) && effects.resolve(name) == name, "Missing cache should leave stock effects unchanged");
    check(effects.resolve("default_sky.ini") == "default_sky.ini", "Unrelated effect name changed");
    check(!effects.lit(water) && effects.resolve(water) == water, "Missing water effect did not select stock water");
    check(!effects.lit(road) && effects.resolve(road) == stock_road, "Absent Infrastructure source should select the stock road");
    check(!fs::exists(root / "WorldOverhaul/cache/core") && fs::is_empty(staging), "Missing cache was written to");

    write(root / "C3DDLL64.dll", "unsupported C3D fingerprint");
    write(root / installed_road, "malformed input for the effect compiler");
    write(root / staged_road, "invalid staged text");
    write(root / staged_road_binary, "invalid staged bytecode");
    effects.initialize(root, staging);
    check(!effects.lit(road) && effects.resolve(road) == stock_road, "Malformed road effect should select the stock road");
    check(fs::is_empty(staging), "Failed road compilation left a staged file");
}

void test_installed_selection(const fs::path& game, const fs::path& root) {
    CoreEffects effects;
    // The supplied installation is only read. Any fallback staging must go in the test fixture.
    const auto staging = root / "private";
    fs::create_directories(staging);
    effects.initialize(game, staging);
    for (const auto name : stock_effects) {
        check(effects.lit(name), "The supplied installation is missing a supported Core effect");
        check(effects.resolve(name) == "../../WorldOverhaul/cache/core/shaders/core/wo_" + std::string(name),
              "Core effect returned an unexpected C3D token");
    }
    check(effects.lit(road) && effects.resolve(road) == std::string("../../") + staged_road,
          "Core's staged Infrastructure road was not selected");
    check(fs::is_empty(staging), "Selecting a staged Core effect created a private copy");
    if (fs::exists(game / staged_water)) {
        check(effects.lit(water) && effects.resolve(water) == std::string("../../") + staged_water,
              "Core's staged water was not selected");
        for (const auto file : {"C3DDLL64.dll", "media_soviet/shaders_d3d11/default_water.inix",
                               "WorldOverhaul/cache/core/world_light/wo_default_water.ini", staged_water,
                               "WorldOverhaul/cache/core/shaders/core/wo_default_water.inix"}) copy(game, root, file);
        effects.initialize(root, staging);
        check(effects.lit(water), "The disposable Core water pair was not accepted");
        write(root / "WorldOverhaul/cache/core/world_light/wo_default_water.ini", "mismatched composition");
        effects.initialize(root, staging);
        check(!effects.lit(water) && effects.resolve(water) == water, "Mismatched Core water was accepted");
    } else {
        check(!effects.lit(water) && effects.resolve(water) == water, "Legacy cache did not keep stock water");
    }

    // Copy only the files needed to test bytecode invalidation. The production
    // selector can validate the copies without loading the game DLL.
    for (const auto file : {"C3DDLL64.dll", installed_road, staged_road, staged_road_binary}) copy(game, root, file);
    const auto text = root / staged_road;
    const auto binary = root / staged_road_binary;
    const auto text_time = fs::last_write_time(text);
    fs::last_write_time(binary, text_time + 2s);
    effects.initialize(root, staging);
    check(effects.lit(road), "The fresh disposable Core road pair was not accepted");

    fs::last_write_time(binary, text_time - 2s);
    check(!effects.lit(road), "A cache change after initialization was missed");
    effects.initialize(root, staging);
    check(!effects.lit(road), "An older compiled effect was accepted at initialization");
    const auto fallback = effects.resolve(road);
    check(fallback.starts_with("../../private/") && fallback.ends_with(".ini"),
          "Stale Core road did not fall back to compiled installed Infrastructure source");
    const auto fallback_binary = (root / "media_soviet/shaders_d3d11" / (fallback + "x")).lexically_normal();
    std::ifstream input(fallback_binary, std::ios::binary);
    const std::string effect{std::istreambuf_iterator<char>(input), std::istreambuf_iterator<char>()};
    check(effect.starts_with("\x01\x20\xff\xfe") && effect.find("WL_State") == std::string::npos,
          "The fallback file is missing or is not an unlit compiled effect");

    write(binary, "invalid effect container");
    fs::last_write_time(binary, text_time + 2s);
    effects.initialize(root, staging);
    check(!effects.lit(road), "Current timestamps hid malformed compiled bytecode");

    fs::remove(binary);
    effects.initialize(root, staging);
    check(!effects.lit(road), "Text without compiled bytecode was accepted");
}

} // namespace

int wmain(int argc, wchar_t** argv) {
    try {
        check(argc <= 2, "Usage: core_effects_test [game-root-with-Core-cache]");
        const Fixture fixture;
        test_fallback(fixture.root / "fallback");
        if (argc == 2) test_installed_selection(fs::canonical(argv[1]), fixture.root / "installed");
        std::cout << "NativeViewer Core effects checks passed\n";
        return 0;
    } catch (const std::exception& error) {
        std::cerr << "NativeViewer Core effects test failed: " << error.what() << '\n';
        return 1;
    }
}
