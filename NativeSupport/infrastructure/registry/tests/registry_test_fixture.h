#pragma once

#include "registry/infrastructure_registry.h"
#include "registry/assets/catalogue_asset_registry.h"
#include <Windows.h>
#include <atomic>
#include <filesystem>
#include <fstream>
#include <stdexcept>
#include <string>

namespace wo_infrastructure::registry::testing {

// No production parser bypass: offline fixtures build the same mandatory
// catalogue snapshot as the component, substituting only the GPU boundary.
inline RegistryNativeAssetLoader FixtureAssetLoader() {
    RegistryNativeAssetLoader loader{};
    loader.loadDefinition = [](void*, std::wstring_view,
        std::vector<LoadedAsset>& assets, std::wstring&) {
        static std::uintptr_t next = 0x100000;
        for (auto& asset : assets) {
            if (asset.createNativeObject) asset.nativeObject = reinterpret_cast<void*>(next += 0x100);
            if (asset.queryMeshLocalBounds)
                asset.meshLocalBounds = MeshLocalBounds{{-0.5f, 0.0f, -0.25f}, {2.0f, 6.0f, 0.25f}};
            if (asset.kind == AssetKind::Texture && !asset.textureWidth) {
                asset.textureWidth = 128;
                asset.textureHeight = 512;
            }
        }
        return true;
    };
    loader.registerLocalization = [](void*, std::wstring_view, std::wstring_view,
        std::int32_t& id, std::wstring&) { id = -17; return true; };
    return loader;
}

inline RegistryBuildResult BuildFixtureRegistry(const RegistryBuildPaths& paths,
    bool writeIdentityLedgers = false, const RegistryNativeAssetLoader* native = nullptr) {
    auto fallback = FixtureAssetLoader();
    const auto& loader = native ? *native : fallback;
    auto catalogue = BuildCatalogueAssetRegistry(paths, loader, 1);
    auto result = BuildInfrastructureRegistry(paths, writeIdentityLedgers, &loader, catalogue.registry);
    result.issues.insert(result.issues.begin(), catalogue.issues.begin(), catalogue.issues.end());
    return result;
}

// Exact-value tests own their inputs. Never copy editable installed content as
// the baseline for an expectation about a particular name, width, cost or ID.
class RegistryFixture {
public:
    inline static std::atomic<std::uint64_t> nextFixture{};
    std::filesystem::path root = std::filesystem::temp_directory_path() /
        (L"wo_registry_fixture_" + std::to_wstring(GetCurrentProcessId()) + L"_" +
            std::to_wstring(GetTickCount64()) + L"_" + std::to_wstring(++nextFixture));

    explicit RegistryFixture(bool seedCatalogues = true) {
        if (!std::filesystem::create_directory(root)) throw std::runtime_error("unique fixture root");
        if (seedCatalogues) SeedCatalogues();
        SeedConnectionIcons();
    }
    RegistryFixture(const RegistryFixture&) = delete;
    RegistryFixture& operator=(const RegistryFixture&) = delete;
    ~RegistryFixture() {
        std::error_code ignored;
        if (root.parent_path() == std::filesystem::temp_directory_path() &&
            root.filename().wstring().starts_with(L"wo_registry_fixture_"))
            std::filesystem::remove_all(root, ignored);
    }
    RegistryBuildPaths Paths() const {
        return {root / "config", root / "state", root / "vfx", root / "media", root / "cache"};
    }
    void Write(const std::filesystem::path& relative, std::string_view text) const {
        const auto path = root / relative;
        std::filesystem::create_directories(path.parent_path());
        std::ofstream out(path, std::ios::binary);
        out << text;
        if (!out.good()) throw std::runtime_error("fixture write");
    }
    void Assets(const std::filesystem::path& directory) const {
        for (const auto* file : {"icon.png", "surface.dds", "primary.nmf", "secondary.nmf", "pillar.nmf"})
            Write(directory / file, "offline parser fixture");
        Write(directory / "mesh.mtl", "$SUBMATERIAL fixture\n$TEXTURE_MTL 0 surface.dds\n"
            "$TEXTURE_MTL 1 surface.dds\n$TEXTURE_MTL 2 surface.dds\n$END\n");
    }
    void SeedConnectionIcons() const {
        // Native connection paths are a binary contract; these are synthetic
        // files for the injected loader, not a copy of the installed artwork.
        for (const auto* file : {"roadconnection3.png", "roadconnection2.png", "roadconnection.png",
                "railconnection3.png", "railconnection2.png", "railconnection.png",
                "pedestrianconnection.png", "factoryconnection.png", "pipe_input.png", "pipe_output.png",
                "conveyor_input.png", "conveyor_output.png", "eletric_input2.png", "eletric_output2.png",
                "eletric_output.png", "cablewayconnection.png", "airconnection.png", "heating_small.png",
                "heating_big.png", "steam_input.png", "steam_output.png", "bulk_input.png", "bulk_output.png",
                "fence.png", "water_input.png", "water_output.png", "sewage_input.png", "sewage_output.png"})
            Write(std::filesystem::path("media/editor/screenmarks") / file, "synthetic icon");
    }
    void SeedCatalogues() const {
        const auto entry = [](unsigned id, std::string_view name, const std::string& data) {
            std::string category;
            const std::string marker = "\"category\":\"";
            if (const auto found = data.find(marker); found != std::string::npos) {
                const auto start = found + marker.size();
                category = data.substr(start, data.find('"', start) - start) + "_";
            }
            const auto directory = category + std::string(name) + "_" + std::to_string(id);
            return "{\"id\":" + std::to_string(id) + ",\"internal_name\":\"" + std::string(name) +
                "\",\"asset_directory\":\"" + directory + "\"," + data + "}";
        };
        const auto era = [](const std::string& data) {
            std::string result = "\"era\":{";
            for (const auto* name : {"default", "old", "mid", "late"}) {
                if (result.back() != '{') result += ',';
                result += "\"" + std::string(name) + "\":{" + data + "}";
            }
            return result + "}";
        };
        const auto physicalFamily = [](std::string_view family) -> std::string_view {
            if (family == "ballast" || family == "rail_materials" || family == "sleeper_models" ||
                family == "sleeper_materials" || family == "rail_wires") return "rails";
            if (family == "tram_poles" || family == "trolley_poles" || family == "rail_catenary") return "poles";
            return family;
        };
        const auto json = [&](std::string_view family, const std::string& records, bool eras = false,
                              std::string_view fallback = {}) {
            const auto folder = std::filesystem::path("vfx/content") / physicalFamily(family);
            const std::string marker = "\"asset_directory\":\"";
            for (std::size_t cursor{}; (cursor = records.find(marker, cursor)) != std::string::npos;) {
                cursor += marker.size();
                const auto end = records.find('"', cursor);
                Assets(folder / records.substr(cursor, end - cursor));
                cursor = end;
            }
            Write(folder / (std::string(family) + ".json"), "{\"eraSupported\":" +
                std::string(eras ? "1" : "0") + (fallback.empty() ? "" : ",\"fallback\":\"" + std::string(fallback) + "\"") +
                ",\"" + std::string(family) + "\":[" + records + "]}");
        };
        json("surfaces", entry(1, "fixture_surface", "\"texture\":\"surface.dds\",\"blueprint\":\"surface.dds\""));
        json("lights", entry(1, "fixture_lamp", era("\"model\":\"primary.nmf\",\"material\":\"mesh.mtl\","
            "\"lamps\":[{\"offset_x\":1,\"offset_y\":5,\"offset_z\":0,\"radius\":4}],\"construction_phases\":[]")), true);
        json("props", entry(1, "fixture_prop", era("\"model\":\"primary.nmf\",\"material\":\"mesh.mtl\",\"construction_phases\":[]")), true);
        json("tree_holes", entry(5, "native", "\"category\":\"tree_hole\"," +
            era("\"model\":\"primary.nmf\",\"material\":\"mesh.mtl\",\"verticalOffset\":-0.012,\"construction_phases\":[]")) + "," +
            entry(6, "plain", "\"category\":\"tree_hole\"," +
            era("\"model\":\"primary.nmf\",\"material\":\"mesh.mtl\",\"verticalOffset\":-0.012,\"construction_phases\":[]")), true);
        json("tram_poles", entry(1, "fixture_tram", "\"category\":\"tram\"," +
            era("\"model\":\"primary.nmf\",\"material\":\"mesh.mtl\",\"construction_phases\":[]")), true,
            "tram_fixture_tram_1");
        json("trolley_poles", entry(2, "fixture_trolley", "\"category\":\"trolley\"," +
            era("\"model\":\"primary.nmf\",\"material\":\"mesh.mtl\",\"construction_phases\":[]")), true,
            "trolley_fixture_trolley_2");
        json("rail_catenary", entry(3, "fixture_pole", "\"category\":\"rail_catenary\"," +
            era("\"model\":\"primary.nmf\",\"material\":\"mesh.mtl\",\"construction_phases\":[]")), true,
            "rail_catenary_fixture_pole_3");
        json("overlays", entry(1, "tram", "\"lane_token\":\"$LANE_SPECIAL_TRAM\","
            "\"textures\":{\"primary\":\"surface.dds\",\"secondary\":\"surface.dds\"},\"blueprint_texture\":\"surface.dds\"") + "," +
            entry(2, "trolley", "\"lane_token\":\"$LANE_SPECIAL_TROLLEY\","
            "\"textures\":{\"primary\":\"surface.dds\"},\"blueprint_texture\":\"surface.dds\""));
        json("ballast", entry(1, "fixture_ballast", "\"category\":\"ballast\",\"material\":\"mesh.mtl\""), false,
            "ballast_fixture_ballast_1");
        json("rail_materials", entry(2, "fixture_rail", "\"category\":\"rails\",\"material\":\"mesh.mtl\""), false,
            "rails_fixture_rail_2");
        json("sleeper_models", entry(3, "fixture_sleeper", "\"category\":\"sleepers\",\"type\":\"model\",\"model\":\"primary.nmf\",\"material\":\"mesh.mtl\""), false,
            "sleepers_fixture_sleeper_3");
        json("sleeper_materials", entry(4, "fixture_sleeper_appearance", "\"category\":\"sleepers\",\"type\":\"material\",\"material\":\"mesh.mtl\",\"materials\":{\"flat\":{\"file\":\"mesh.mtl\"}}"), false,
            "sleepers_fixture_sleeper_appearance_4");
        json("rail_wires", entry(5, "fixture_wire", "\"category\":\"wires\",\"type\":\"material\",\"material\":\"mesh.mtl\""), false,
            "wires_fixture_wire_5");
        json("fences", entry(1, "fixture_fence", "\"models\":{\"primary\":\"primary.nmf\",\"secondary\":\"secondary.nmf\"},\"material\":\"mesh.mtl\""));
        std::string parts;
        unsigned partId{};
        for (const auto* name : {"primary", "secondary", "pillar"}) {
            if (!parts.empty()) parts += ',';
            parts += entry(++partId, "fixture", "\"category\":\"" + std::string(name) + "\",\"model\":\"" + name +
                ".nmf\",\"material\":\"mesh.mtl\"");
        }
        json("foot_bridges", parts);
        parts.clear();
        partId = 0;
        for (const auto* name : {"pipe", "pipe_end", "pillar", "channel", "portal"}) {
            if (!parts.empty()) parts += ',';
            parts += entry(++partId, name, "\"type\":\"" + std::string(name) +
                "\",\"model\":\"primary.nmf\",\"material\":\"mesh.mtl\"");
        }
        json("plumbing", parts);
        json("heating", entry(1, "fixture_heat", "\"models\":{\"primary\":\"primary.nmf\",\"secondary\":\"secondary.nmf\",\"pillar\":\"pillar.nmf\"},\"material\":\"mesh.mtl\"") + "," +
            entry(2, "fixture_heat_underground", "\"models\":{\"primary\":\"primary.nmf\",\"portal\":\"secondary.nmf\"},\"material\":\"mesh.mtl\""));
        const std::string fullRecipe = ",\"construction_phases\":[{\"phase\":\"SOVIET_CONSTRUCTION_GROUNDWORKS\","
            "\"amount_basis\":\"SEGMENT_LENGTH\",\"cost\":{\"workers\":1}}]";
        json("conveyors", entry(1, "fixture_conveyor", era("\"models\":{\"primary\":\"primary.nmf\",\"secondary\":\"secondary.nmf\",\"pillar\":\"pillar.nmf\"},"
            "\"material\":\"mesh.mtl\"" + fullRecipe)), true);
        json("industrial_pipes", entry(1, "fixture_industrial_pipe", "\"models\":{\"primary\":\"primary.nmf\",\"portal\":\"secondary.nmf\"},\"material\":\"mesh.mtl\""));
        parts.clear();
        for (const auto* role : {"foundation", "gravel", "surface", "edge", "arrows", "arrows_forward", "arrows_reverse",
                "edge_blueprint", "surface_blueprint", "arrows_blueprint"}) {
            if (!parts.empty()) parts += ',';
            parts += "\"" + std::string(role) + "\":{\"file\":\"mesh.mtl\"}";
        }
        json("factory_connections", entry(1, "fixture_factory", era(
            "\"geometry\":\"procedural_ribbon\",\"models\":{},\"materials\":{" + parts + "}" + fullRecipe)), true);
        Write("config/rails/profiles/fixture_flat.dds", "offline flat rail DDS");
    }
    static std::string RailClassAssets() {
        return "$RAIL_TEXTURE fixture_flat.dds\n$BALLAST_MATERIAL ballast_fixture_ballast_1\n"
            "$RAIL_MATERIAL rails_fixture_rail_2\n$SLEEPER_MODEL sleepers_fixture_sleeper_3\n"
            "$SLEEPER_MATERIAL sleepers_fixture_sleeper_appearance_4\n$WIRE_MATERIAL wires_fixture_wire_5\n"
            "$CATANARY_SET rail_catenary_fixture_pole_3\n$SLEEPER_DISTANCE 0.8\n";
    }
    void RailClasses() const {
        std::string text = R"ini($RAIL_CLASS_PROFILE CONVENTIONAL
$GAUGE 1.435
$TRACK_WIDTH 3
$MINIMUM_RADIUS 40
$MAXIMUM_GRADE 8
$VEHICLE_GROUP CONVENTIONAL
$SERVICE_GROUP RAIL_SERVICE
$PLACEMENT_MODE STANDARD
$REQUIRED_PHASE SOVIET_CONSTRUCTION_RAILWAY_LAYING
$RAIL_CLASS_PROFILE_ADD
$RAIL_CLASS_PROFILE NARROW_GAUGE
$GAUGE 0.76
$TRACK_WIDTH 1.8
$MINIMUM_RADIUS 12
$MAXIMUM_GRADE 12
$VEHICLE_GROUP NARROW_GAUGE
$SERVICE_GROUP RAIL_SERVICE
$PLACEMENT_MODE STANDARD
$REQUIRED_PHASE SOVIET_CONSTRUCTION_NGRAIL_LAYING
$RAIL_CLASS_PROFILE_ADD
)ini";
        const std::string marker = "$RAIL_CLASS_PROFILE_ADD";
        for (std::size_t cursor = 0; (cursor = text.find(marker, cursor)) != std::string::npos;) {
            text.insert(cursor, RailClassAssets());
            cursor += RailClassAssets().size() + marker.size();
        }
        Write("config/rails/profiles/rail_classes.ini", text);
        Write("state/rails/type_ids.state", "$RAIL_TYPE reserved 1 0 0\n");
    }
    std::filesystem::path Rail(std::string name, bool narrow = false, bool bridge = false,
        std::string extra = {}, bool native = false) const {
        const auto directory = std::filesystem::path("config") /
            (bridge ? "rail_bridges" : "rails") / (native ? "native" : "custom") / name;
        Assets(directory);
        std::string text = "$INTERNAL_NAME " + name + "\n$NAME_STR \"Rail fixture\"\n"
            "$CATEGORY_RAIL_CONVENTIONAL\n$SUBCATEGORY_FUEL\n$ICON icon.png\n"
            "$MAX_SPEED 70\n$POWER_MODE NONE\n"
            "$BLUEPRINT_TEXTURE surface.dds\n"
            "$RAIL_CLASS " + std::string(narrow ? "NARROW_GAUGE" : "CONVENTIONAL") + "\n";
        if (native) text += "$IS_NATIVE\n";
        if (bridge) text += "$PRIMARY_MODEL primary.nmf\n$SECONDARY_MODEL secondary.nmf\n"
            "$PILLAR_MODEL pillar.nmf\n$PRIMARY_MATERIAL mesh.mtl\n$SECONDARY_MATERIAL mesh.mtl\n"
            "$PILLAR_MATERIAL mesh.mtl\n";
        text += "$PHASE " + std::string(narrow ? "SOVIET_CONSTRUCTION_NGRAIL_LAYING" :
            "SOVIET_CONSTRUCTION_RAILWAY_LAYING") + "\n$COST_RESOURCE workers 0.5\n" + extra;
        const auto relative = directory / (name + ".ini");
        Write(relative, text);
        return root / relative;
    }
};

// Only call on a test-owned temporary root. No production/installed content is
// created or edited by BuildFixtureRegistry itself.
inline void SeedFixtureCatalogues(const RegistryBuildPaths& paths) {
    RegistryFixture donor;
    std::filesystem::create_directories(paths.mediaRoot);
    std::filesystem::copy(donor.Paths().mediaRoot, paths.mediaRoot,
        std::filesystem::copy_options::recursive | std::filesystem::copy_options::skip_existing);
    std::filesystem::create_directories(paths.vfxRoot);
    std::filesystem::copy(donor.Paths().vfxRoot, paths.vfxRoot,
        std::filesystem::copy_options::recursive | std::filesystem::copy_options::skip_existing);
    std::filesystem::create_directories(paths.configRoot / "rails/profiles");
    const auto destination = paths.configRoot / "rails/profiles/fixture_flat.dds";
    if (!std::filesystem::exists(destination))
        std::filesystem::copy_file(donor.Paths().configRoot / "rails/profiles/fixture_flat.dds", destination);
}

} // namespace wo_infrastructure::registry::testing
