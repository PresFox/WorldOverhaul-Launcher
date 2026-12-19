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
constexpr auto composed_water = "WorldOverhaul/cache/core/world_light/wo_default_water.ini";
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

void copy_fixture(const fs::path& root, const fs::path& fixture, const fs::path& relative) {
    const auto destination = fixture / relative;
    fs::create_directories(destination.parent_path());
    fs::copy_file(root / relative, destination, fs::copy_options::overwrite_existing);
}

std::string read(const fs::path& file) {
    std::ifstream input(file, std::ios::binary);
    check(input.is_open(), "Missing installed effect");
    return {std::istreambuf_iterator<char>(input), std::istreambuf_iterator<char>()};
}

// Exercise the selector on disposable copies only. These versions change the
// declaration without executing the shader or testing its compiled behaviour.
void stage_contract(const fs::path& game, const fs::path& root, const fs::path& relative, std::string_view version) {
    auto source = read(game / relative);
    constexpr std::string_view prefix = "#define WO_WORLD_LIGHT_CONTRACT ";
    const auto marker = source.find(prefix);
    check(marker != std::string::npos, "Missing installed contract marker");
    const auto end = source.find('\n', marker);
    check(end != std::string::npos, "Missing end of contract line");
    source.replace(marker, end + 1 - marker, version.empty() ? "" : std::string(prefix) + std::string(version) + "\r\n");
    const auto text = root / relative;
    write(text, source);
    if (relative != staged_road) write(root / "WorldOverhaul/cache/core/world_light" / relative.filename(), source);
    auto binary = text;
    binary += "x";
    fs::last_write_time(binary, fs::last_write_time(text) + 2s);
}

void test_contract() {
    using native_viewer::world_light_shader_contract;
    check(world_light_shader_contract("#define WO_WORLD_LIGHT 1\r\n#define WO_WORLD_LIGHT_GLINT 1\r\n") == 1,
          "Unversioned road effects must use contract 1");
    check(world_light_shader_contract("// #define WO_WORLD_LIGHT_CONTRACT 2\n") == 1,
          "A comment changed the shader contract");
    check(world_light_shader_contract("header\n#define WO_WORLD_LIGHT_CONTRACT 2\nblock") == 2,
          "Core receiver contract without a road define was missed");
    check(world_light_shader_contract("header\n#define WO_WORLD_LIGHT_CONTRACT 3\nblock") == 3,
          "Core contract for lamps without pictures was missed");
    check(world_light_shader_contract("#define WO_WORLD_LIGHT 1\r\n#define WO_WORLD_LIGHT_CONTRACT 4\r\n"
                                      "#define WO_WORLD_LIGHT_GLINT 1\r\n") == 4,
          "Versioned Infrastructure contract was missed");
    check(world_light_shader_contract(" \t# define WO_WORLD_LIGHT_CONTRACT\t17") == 17,
          "Future shader contract was missed");
    for (const auto invalid : {"", "two", "2x", "1 2", "4294967296", "1\n#define WO_WORLD_LIGHT_CONTRACT 2"})
        check(!world_light_shader_contract(std::string("#define WO_WORLD_LIGHT_CONTRACT ") + invalid),
              "Ambiguous contract accepted");
}

void test_fallback(const fs::path& root) {
    const auto staging = root / "private";
    fs::create_directories(staging);
    CoreEffects effects;
    effects.initialize(root, staging);
    check(effects.rejected().empty(), "Missing optional cache caused a shader rejection warning");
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
    const auto check_installed = [&](std::string_view name, const std::string& relative) {
        const auto contract = native_viewer::world_light_shader_contract(read(game / relative));
        if (contract == 3 || contract == 4) {
            check(effects.lit(name) && effects.resolve(name) == "../../" + relative,
                  "Compatible installed receiver was not selected");
        } else {
            check(!effects.lit(name), "Incompatible installed receiver accepted");
            check(effects.rejected().contains(std::string(name)), "Unreported contract mismatch");
            if (name != road) check(effects.resolve(name) == name, "Incompatible receiver did not use stock effect");
        }
    };
    copy_fixture(game, root, "C3DDLL64.dll");
    copy_fixture(game, root, "media_soviet/shaders_d3d11/default_perpixel_body.ini");
    for (const auto name : stock_effects) {
        const auto staged = "WorldOverhaul/cache/core/shaders/core/wo_" + std::string(name);
        const auto stock = "media_soviet/shaders_d3d11/" + std::string(name);
        check_installed(name, staged);
        if (fs::exists(game / stock)) copy_fixture(game, root, stock);
        copy_fixture(game, root, stock + "x");
        copy_fixture(game, root, staged + "x");
        stage_contract(game, root, staged, "4");
    }
    check_installed(road, staged_road);
    check(fs::is_empty(staging), "Selecting a staged Core effect created a private copy");
    const bool has_water = fs::exists(game / staged_water);
    if (has_water) {
        check_installed(water, staged_water);
        for (const auto file : {"media_soviet/shaders_d3d11/default_water.inix",
                               "WorldOverhaul/cache/core/shaders/core/wo_default_water.inix"}) copy_fixture(game, root, file);
        stage_contract(game, root, staged_water, "3");
        effects.initialize(root, staging);
        check(effects.lit(water) && effects.resolve(water) == std::string("../../") + staged_water,
              "The disposable contract 3 water pair was not accepted");
        write(root / composed_water, "mismatched composition");
        effects.initialize(root, staging);
        check(!effects.lit(water) && effects.resolve(water) == water, "Mismatched Core water was accepted");
        for (const auto version : {"2", "5"}) {
            stage_contract(game, root, staged_water, version);
            effects.initialize(root, staging);
            check(!effects.lit(water) && effects.resolve(water) == water, "Unsupported Core water was accepted");
        }
        stage_contract(game, root, staged_water, "4");
    } else {
        check(!effects.lit(water) && effects.resolve(water) == water, "Legacy cache did not keep stock water");
    }

    // Copy only the files needed to test bytecode invalidation. The production
    // selector can validate the copies without loading the game DLL.
    for (const auto file : {installed_road, staged_road_binary}) copy_fixture(game, root, file);
    const auto text = root / staged_road;
    const auto binary = root / staged_road_binary;
    stage_contract(game, root, staged_road, "4");
    effects.initialize(root, staging);
    check(effects.lit(road) && effects.resolve(road) == std::string("../../") + staged_road,
          "The fresh contract 4 road pair was not accepted");
    check(effects.rejected().empty(), "Compatible shaders produced a rejection warning");
    for (const auto name : stock_effects)
        check(effects.lit(name) && effects.resolve(name) == "../../WorldOverhaul/cache/core/shaders/core/wo_" + std::string(name),
              "A disposable contract 4 receiver was rejected");

    for (const auto version : {"", "1", "2", "invalid", "5"}) {
        stage_contract(game, root, staged_road, version);
        effects.initialize(root, staging);
        check(!effects.lit(road) && effects.resolve(road).starts_with("../../private/"),
              "Unsupported or invalid road contract did not select the unlit Infrastructure effect");
        check(effects.rejected().size() == 1 && effects.rejected().contains(std::string(road)),
              "Incorrect shader rejection list for partially compatible cache");
        if (has_water) check(effects.lit(water), "Unsupported road contract disabled compatible water");
    }
    stage_contract(game, root, staged_road, "3");
    const auto text_time = fs::last_write_time(text);
    effects.initialize(root, staging);
    check(effects.lit(road), "Restoring the matching Core road did not restore lighting");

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
        test_contract();
        test_fallback(fixture.root / "fallback");
        if (argc == 2) test_installed_selection(fs::canonical(argv[1]), fixture.root / "installed");
        std::cout << "NativeViewer Core effects checks passed\n";
        return 0;
    } catch (const std::exception& error) {
        std::cerr << "NativeViewer Core effects test failed: " << error.what() << '\n';
        return 1;
    }
}
