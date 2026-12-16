#include "../scene_citizen.h"

#include <cassert>
#include <chrono>
#include <cmath>
#include <filesystem>
#include <fstream>
#include <iostream>
#include <stdexcept>
#include <string>
#include <vector>

namespace fs = std::filesystem;

namespace {

void require(bool condition, const char* message) {
    if (!condition) throw std::runtime_error(message);
}

void write(const fs::path& path, const std::string& value) {
    fs::create_directories(path.parent_path());
    std::ofstream output(path, std::ios::binary);
    output << value;
    if (!output) throw std::runtime_error("Unable to write test fixture: " + path.string());
}

void copy_test_asset(const fs::path& source, const fs::path& destination) {
    fs::create_directories(destination.parent_path());
    fs::copy_file(source, destination, fs::copy_options::overwrite_existing);
}

void near(float actual, float expected, float tolerance = 0.0001f) {
    require(std::abs(actual - expected) <= tolerance, "scene citizen sample differs from expected value");
}

void test_straight_and_returning_path() {
    native_viewer::SceneCitizen citizen{"walker", L"mid", 12, 0, 0, 10, 0, 5, true};
    native_viewer::SceneCitizenAsset asset;
    asset.walk_frame_count = 20;
    asset.walk_source_fps = 10;
    asset.idle_frame_count = 30;
    asset.idle_source_fps = 15;

    const auto halfway = native_viewer::sample_scene_citizen(asset, citizen, 1.0);
    near(halfway.position.x, 5);
    near(halfway.position.y, native_viewer::preview_ground_elevation);
    near(halfway.position.z, 0);
    near(halfway.heading_radians, 1.57079633f);
    // At 5 m/s the authored 1.4 m/s stride cycles more than once per second.
    near(halfway.source_frame, static_cast<float>(std::fmod(50.0 / 1.4, 20.0)));
    require(halfway.walking, "nonzero speed did not select the walk path");

    const auto returning = native_viewer::sample_scene_citizen(asset, citizen, 3.0);
    near(returning.position.x, 5);
    near(returning.heading_radians, -1.57079633f);
    near(returning.source_frame, static_cast<float>(std::fmod(150.0 / 1.4, 20.0)));

    citizen.speed = 2.8f;
    const auto faster = native_viewer::sample_scene_citizen(asset, citizen, 0.5);
    near(faster.source_frame, 10);
}

void test_one_way_and_stationary_paths() {
    native_viewer::SceneCitizen one_way{"outbound", L"mid", 20, 2, 4, 7, 4, 2.5f, false};
    native_viewer::SceneCitizenAsset walk;
    walk.walk_frame_count = 24;
    walk.walk_source_fps = 12;
    walk.idle_frame_count = 30;
    walk.idle_source_fps = 15;
    const auto arrived = native_viewer::sample_scene_citizen(walk, one_way, 2.0);
    near(arrived.position.x, 7);
    near(arrived.position.z, 4);
    near(arrived.source_frame, 0);
    require(!arrived.walking, "completed one-way path did not switch to idle");

    native_viewer::SceneCitizen standing{"standing", L"late", 21, 3, 5, 0, 0, 0, false};
    native_viewer::SceneCitizenAsset idle;
    idle.walk_frame_count = 24;
    idle.walk_source_fps = 12;
    idle.idle_frame_count = 30;
    idle.idle_source_fps = 15;
    const auto pose = native_viewer::sample_scene_citizen(idle, standing, 1.0);
    near(pose.position.x, 3);
    near(pose.position.z, 5);
    near(pose.heading_radians, 0);
    near(pose.source_frame, 15);
    require(!pose.walking, "zero speed should remain standing");
}

void test_invalid_timing_and_speed() {
    native_viewer::SceneCitizen citizen{"invalid", L"mid", 0, 0, 0, 1, 0, -1, false};
    native_viewer::SceneCitizenAsset asset;
    asset.walk_frame_count = 10;
    asset.walk_source_fps = 10;
    asset.idle_frame_count = 10;
    asset.idle_source_fps = 10;
    bool threw = false;
    try { (void)native_viewer::sample_scene_citizen(asset, citizen, 0.0); }
    catch (const std::invalid_argument&) { threw = true; }
    require(threw, "negative speed should be rejected");

    citizen.speed = 1;
    asset.walk_frame_count = 0;
    threw = false;
    try { (void)native_viewer::sample_scene_citizen(asset, citizen, 0.0); }
    catch (const std::invalid_argument&) { threw = true; }
    require(threw, "missing native clip timing should be rejected");
}

void test_stock_worker_look_and_walk_clip(const fs::path& source_game, const fs::path& fixture_parent) {
    const auto suffix = std::chrono::steady_clock::now().time_since_epoch().count();
    const auto fixture_root = fixture_parent / ("scene-citizen-" + std::to_string(suffix));
    fs::create_directories(fixture_root);
    std::error_code ec;
    const auto source_media = source_game / "media_soviet";
    const auto media = fixture_root / "media_soviet";
    const auto world = fixture_root / "WorldOverhaul";
    const auto local = world / "vfx/core/citizens";
    for (const auto* path : {
        "workers2/worker1.nmf", "workers2/man1_walk.naf", "workers2/man1_iddle.naf"})
        copy_test_asset(source_media / path, media / path);
    copy_test_asset(source_media / "workers2/worker1.dds", local / "skin.dds");
    const auto source_json = local / "citizens.json";
    write(local / "root.mtl", "$SUBMATERIAL citizen\n$TEXTURE_MTL 0 skin.dds\n$END\n");
    write(local / "old.mtl", "$SUBMATERIAL citizen\n$TEXTURE_MTL 0 skin.dds\n$END\n");
    write(local / "winter.mtl", "$SUBMATERIAL citizen\n$TEXTURE_MTL 0 skin.dds\n$END\n");
    write(source_json, R"({
      "models":[{"id":"worker1","mesh":"workers2/worker1.nmf",
        "clips":{"walk":"workers2/man1_walk.naf","idle":"workers2/man1_iddle.naf"}},
        {"id":"worker1_old","mesh":"workers2/worker1.nmf","shareClips":"worker1"}],
      "purposes":[{"name":"walk"}],
      "tree":{"looks":[{"model":"worker1","location":"local","materials":["root.mtl"]}],
        "era":{"OLD":{"looks":[{"model":"worker1_old","location":"local","materials":["old.mtl"]}],
          "season":{"WINTER":{"looks":[{"model":"worker1_old","location":"local","materials":["winter.mtl"]}]}}}}}
    })");

    {
        native_viewer::CitizenPreviewCatalogue catalogue(media, world, source_json);
        require(catalogue.usable(), "isolated citizen look catalogue is unusable");
        native_viewer::SceneCitizen walker{"walker", L"old", 7, 1, 3, 5, 3, 1, true};
        const auto prepared = native_viewer::prepare_scene_citizen(catalogue, media, walker,
            native_viewer::SceneSeason::Winter);
        require(prepared.has_value(), "stock worker look did not prepare");
        require(prepared->look.model_id == "worker1_old", "selected era skin model changed");
        require(prepared->look.material_path.filename() == "winter.mtl", "era or winter skin selection was lost");
        require(prepared->look.scale == 0.1f, "native citizen preview scale changed");
        require(prepared->walk_animation_path == media / "workers2/man1_walk.naf", "wrong native worker walk clip selected");
        require(prepared->idle_animation_path == media / "workers2/man1_iddle.naf", "wrong native worker idle clip selected");
        const auto pose = native_viewer::sample_scene_citizen(*prepared, walker, 1.0);
        near(pose.position.x, 2);
        near(pose.position.z, 3);
        near(pose.source_frame, static_cast<float>(std::fmod(prepared->walk_source_fps / 1.4, prepared->walk_frame_count)));

        walker.speed = 0;
        const auto idle = native_viewer::prepare_scene_citizen(catalogue, media, walker,
            native_viewer::SceneSeason::Winter);
        require(idle.has_value(), "standing citizen did not prepare");
        require(idle->idle_animation_path == media / "workers2/man1_iddle.naf", "wrong native idle clip selected");
    }
    fs::remove_all(fixture_root, ec);
}

} // namespace

int wmain(int argc, wchar_t** argv) {
    try {
        require(argc == 3, "usage: scene_citizen_test <source-game-root> <isolated-fixture-root>");
        test_straight_and_returning_path();
        test_one_way_and_stationary_paths();
        test_invalid_timing_and_speed();
        test_stock_worker_look_and_walk_clip(fs::canonical(argv[1]), fs::absolute(argv[2]));
        std::cout << "NativeViewer scene citizen tests passed\n";
    } catch (const std::exception& error) {
        std::cerr << error.what() << '\n';
        return 1;
    }
    return 0;
}
