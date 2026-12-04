#include "enhanced_visuals.h"

#include <chrono>
#include <filesystem>
#include <fstream>
#include <iostream>
#include <iterator>
#include <map>
#include <sstream>
#include <stdexcept>
#include <string>
#include <string_view>

namespace {
namespace fs = std::filesystem;
using native_viewer::EnhancedVisuals;

void require(bool condition, const char* message) {
    if (!condition) throw std::runtime_error(message);
}

void write_file(const fs::path& path, std::string_view bytes) {
    fs::create_directories(path.parent_path());
    std::ofstream file(path, std::ios::binary);
    file.write(bytes.data(), static_cast<std::streamsize>(bytes.size()));
    file.close();
    require(file.good(), "Cannot write fixture");
}

std::string read_file(const fs::path& path) {
    std::ifstream file(path, std::ios::binary);
    if (!file) throw std::runtime_error("Cannot read " + path.string());
    return {std::istreambuf_iterator<char>(file), std::istreambuf_iterator<char>()};
}

// Include directory names too: creating an empty cache in installed content is a write.
auto snapshot(const fs::path& root) {
    std::map<fs::path, std::string> contents;
    for (const auto& entry : fs::recursive_directory_iterator(root)) {
        contents[entry.path().lexically_relative(root)] =
            entry.is_directory() ? "dir" : "file:" + read_file(entry.path());
    }
    return contents;
}

struct Fixture {
    fs::path root = fs::temp_directory_path() / ("wo-enhanced-" + std::to_string(
        std::chrono::steady_clock::now().time_since_epoch().count()));
    fs::path game = root / "game";
    fs::path media = game / "media_soviet";
    fs::path enhanced = game / "WorldOverhaul/vfx/core/enhanced";
    fs::path settings = game / "WorldOverhaul/config/core/settings.ini";
    fs::path staging = root / "staging";
    Fixture() {
        require(fs::create_directory(root), "Temporary fixture already exists");
        fs::create_directory(staging);
    }
    ~Fixture() {
        std::error_code ignored;
        fs::remove_all(root, ignored);
    }
};

constexpr auto tile = "tiles_normal/grass2.dds";
constexpr auto grass = "grass/grassalpha.dds";
constexpr auto day = "weathers/day1.ini";
constexpr auto sunset = "weathers/sunset2.ini";
constexpr auto night = "weathers/night.ini";
constexpr auto stock_sky = "weathers/day1.dds";
constexpr auto enhanced_sky = "../WorldOverhaul/vfx/core/enhanced/weathers/day1.dds";
// Native C3D directives from the campaign terrain MTL and day weather preset.
constexpr auto material = "$SUBMATERIAL terrain1\r\n$TEXTURE 5 tiles_normal/grass2.dds\r\n"
    "$TEXTURE 6 tiles_normal/grass2bump.dds\r\n$SPECULARPOWER 2.000000\r\n$END\r\n";
std::string weather_preset(std::string_view sky, std::string_view diffuse) {
    return "$TEXTURE_NOMIP SKY -1 " + std::string(sky) + "\r\n"
        "$TEXTURE LENS1 -1 weathers/lens1.dds\r\n$SUNDIFFUSE " + std::string(diffuse) +
        "\r\n$FOGDENSITY 0.00020\r\n$END\r\n";
}

void expect_stock(const Fixture& fixture) {
    const auto before = snapshot(fixture.game);
    EnhancedVisuals visuals(fixture.game, fixture.staging);
    require(!visuals.enabled(), "Missing or disabled setting enabled enhanced visuals");
    require(visuals.texture(tile) == tile && visuals.texture_path(fixture.media / tile) == fixture.media / tile,
            "Disabled policy redirected a terrain texture");
    require(visuals.weather(day, false) == day && visuals.weather(day, true) == day,
            "Disabled policy redirected a weather preset");
    require(fs::is_empty(fixture.staging) && before == snapshot(fixture.game), "Disabled policy wrote files");
}

bool inside(const fs::path& directory, const fs::path& path) {
    const auto relative = fs::canonical(path).lexically_relative(fs::canonical(directory));
    return !relative.empty() && !relative.is_absolute() && *relative.begin() != "..";
}

void check_sky(const Fixture& fixture, const fs::path& preset, const std::string& authored,
               const std::string& sky_bytes) {
    require(inside(fixture.staging, preset), "Rewritten weather INI must be in private staging");
    auto contents = read_file(preset);
    std::istringstream tokens(contents);
    std::string directive, role, logical;
    int slot;
    require(bool(tokens >> directive >> role >> slot >> logical) &&
            directive == "$TEXTURE_NOMIP" && role == "SKY" && slot == -1, "SKY directive lost");
    require(fs::path(logical).extension() == ".dds", "C3D needs the SKY token without its automatic x suffix");
    const fs::path opened_by_engine = fixture.media / (logical + "x");
    require(inside(fixture.staging, opened_by_engine), "DDSX alias escaped private staging");
    require(read_file(opened_by_engine) == sky_bytes, "SKY alias bytes differ from the shipped DDS");
    contents.replace(contents.find(logical), logical.size(), enhanced_sky);
    require(contents == authored, "Rewriting the SKY path also changed other weather data");
}

void run() {
    Fixture fixture;
    write_file(fixture.media / "campaign1/material.mtl", material);
    write_file(fixture.media / tile, "stock tile");
    write_file(fixture.media / grass, "stock grass mask");
    write_file(fixture.media / stock_sky, "stock sky");
    write_file(fixture.media / day, weather_preset(stock_sky, "1.541667 1.236111 0.930556 1.000000"));
    write_file(fixture.media / sunset, weather_preset("weathers/sunset2.dds", "1 0.7 0.5 1"));
    write_file(fixture.media / night, weather_preset("weathers/night.dds", "0.370556 0.383333 0.715556 1"));
    const auto workshop_tile = fixture.game / "workshop/mod/media_soviet" / tile;
    write_file(workshop_tile, "user-authored texture with matching name");
    write_file(fixture.media / "tiles_normal/grass2bump.dds", "unreplaced terrain normal");

    // Missing enhanced files must fall through even when the setting is enabled.
    write_file(fixture.settings, "enhancedVisuals=1\n");
    {
        EnhancedVisuals visuals(fixture.game, fixture.staging);
        require(!visuals.enabled() && visuals.texture(tile) == tile && visuals.weather(day, true) == day,
                "Missing package redirected assets");
    }
    fs::remove(fixture.settings);
    write_file(fixture.enhanced / tile, "enhanced terrain diffuse");
    write_file(fixture.enhanced / grass, "enhanced grass mask");
    const std::string sky_bytes{"DDS \0\x1a\r\n\xff\x80", 10};
    write_file(fixture.enhanced / stock_sky, sky_bytes);
    const auto summer = weather_preset(enhanced_sky, "1.2 1 0.8 1");
    const auto winter = weather_preset(enhanced_sky, "0.8 0.9 1.1 1");
    const auto normal_only = weather_preset("weathers/night.dds", "0.3 0.4 0.8 1");
    const auto winter_only = weather_preset("weathers/sunset2.dds", "0.6 0.6 0.9 1");
    write_file(fixture.enhanced / day, summer);
    write_file(fixture.enhanced / "weathers/day1_winter.ini", winter);
    write_file(fixture.enhanced / night, normal_only);
    write_file(fixture.enhanced / "weathers/sunset2_winter.ini", winter_only);

    expect_stock(fixture);
    write_file(fixture.settings, "loadEditorBuildings=1\n");
    expect_stock(fixture);
    write_file(fixture.settings, "enhancedVisuals=0\n");
    expect_stock(fixture);
    write_file(fixture.settings, "enhancedVisuals=1\n");
    const auto installed = snapshot(fixture.game);
    {
        EnhancedVisuals visuals(fixture.game, fixture.staging);
        require(visuals.enabled(), "Explicit enable with installed replacements was ignored");
        require(fs::equivalent(fixture.media / visuals.texture("Tiles_Normal\\GRASS2.DDS"), fixture.enhanced / tile),
                "Media-relative lookup did not redirect the terrain diffuse");
        require(fs::equivalent(fixture.media / visuals.texture(grass), fixture.enhanced / grass),
                "Grass mask was not redirected");
        std::istringstream terrain_mtl(read_file(fixture.media / "campaign1/material.mtl"));
        std::string directive, name, texture_token;
        int slot;
        require(bool(terrain_mtl >> directive >> name) && directive == "$SUBMATERIAL" &&
                bool(terrain_mtl >> directive >> slot >> texture_token) && directive == "$TEXTURE" && slot == 5,
                "Terrain material fixture has no native slot 5 texture");
        require(fs::equivalent(visuals.texture_path(fixture.media / texture_token), fixture.enhanced / tile),
                "Direct native material lookup did not redirect the installed texture");
        require(visuals.texture_path(workshop_tile) == workshop_tile, "External material's matching basename was redirected");
        require(visuals.texture("tiles_normal/grass2bump.dds") == "tiles_normal/grass2bump.dds" &&
                visuals.texture(stock_sky) == stock_sky, "Unmatched or stock sky path was redirected");
        require(visuals.weather("weathers/underground.ini", true) == "weathers/underground.ini",
                "Unmatched weather did not retain its original name");

        const auto summer_ini = fixture.media / visuals.weather(day, false);
        const auto winter_ini = fixture.media / visuals.weather(day, true);
        check_sky(fixture, summer_ini, summer, sky_bytes);
        check_sky(fixture, winter_ini, winter, sky_bytes);
        require(read_file(fixture.media / visuals.weather(night, true)) == normal_only,
                "Winter did not fall back to the enhanced normal weather");
        require(visuals.weather(sunset, false) == sunset, "Winter-only preset applied outside winter");
        require(read_file(fixture.media / visuals.weather(sunset, true)) == winter_only,
                "Winter-only preset was not selected in winter");
    }
    require(installed == snapshot(fixture.game), "Viewer changed the configuration, game or package files");
}
}

int main() {
    try {
        run();
        std::cout << "PASS enhanced visual settings, names, winter weather and private sky staging\n";
        return 0;
    } catch (const std::exception& error) {
        std::cerr << error.what() << '\n';
        return 1;
    }
}
