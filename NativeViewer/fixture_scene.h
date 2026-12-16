#pragma once

#include "fixture_transform.h"
#include "world_light_layout.h"
#include <filesystem>
#include <map>
#include <optional>
#include <string>
#include <vector>

namespace updater { class Json; }

namespace native_viewer {

using FixtureMatrix = std::array<float, 16>;
inline constexpr FixtureMatrix fixture_identity{1,0,0,0, 0,1,0,0, 0,0,1,0, 0,0,0,1};

struct PreviewLamp {
    WorldLight light;
    std::string group, part;
    bool off{}, needs_power{true};
};

struct FixturePart {
    std::string id, model, material, node;
    FixturePose pose;
    int parent{-1};
    bool shadow{};
    std::size_t resource{}; // Index in the scene's prepared rows. Identity is this index plus one.
};

struct Fixture {
    std::string id, building;
    FixturePose placement;
    bool mirrored{};
    std::vector<FixturePart> parts;
    std::vector<PreviewLamp> lamps;
};

struct FixtureAnchor {
    FixtureMatrix building{fixture_identity};
    bool mirrored{};
};

struct FixtureDraw {
    std::size_t resource;
    FixtureMatrix matrix;
    bool mirrored, shadow;
};

struct FixtureFrame {
    std::vector<FixtureDraw> draws;
    std::vector<WorldLight> lights;
    std::size_t missing_bindings{};
};

struct FixtureScene {
    bool replace_authored{}, powered{true};
    std::map<std::string, bool> building_power;
    std::vector<PreviewLamp> free_lights;
    std::vector<Fixture> fixtures;
    std::size_t part_count{};

    [[nodiscard]] bool has_power(const std::string& building, bool dark) const;
    [[nodiscard]] FixtureFrame place(const std::map<std::string, FixtureAnchor>& anchors, bool dark) const;
    std::size_t edit(const updater::Json& request);
};

// Paths in a CLI file are relative to that file. Live edits use absolute asset paths.
[[nodiscard]] FixtureScene read_fixture_scene(const updater::Json& input,
    const std::filesystem::path& directory = {});

} // namespace native_viewer
