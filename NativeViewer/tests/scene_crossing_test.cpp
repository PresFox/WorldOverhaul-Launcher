#include "../scene_crossing.h"

#include <array>
#include <chrono>
#include <cmath>
#include <cstdint>
#include <cstring>
#include <filesystem>
#include <fstream>
#include <iostream>
#include <limits>
#include <stdexcept>
#include <string>

namespace {
namespace fs = std::filesystem;

struct TestRoot {
    fs::path path = fs::temp_directory_path() / ("wo_scene_crossing_" +
        std::to_string(std::chrono::steady_clock::now().time_since_epoch().count()));
    TestRoot() {
        if (!fs::create_directory(path)) throw std::runtime_error("Unable to create the crossing test folder.");
    }
    ~TestRoot() { std::error_code error; fs::remove_all(path, error); }
};

void check(bool condition, const char* message) {
    if (!condition) throw std::runtime_error(message);
}
bool near(float a, float b) { return std::abs(a - b) < .001f; }

void write_mesh(const fs::path& path, const std::array<float, 6>& bounds) {
    constexpr std::size_t group_count = 20 + 0xe4;
    constexpr std::size_t group = group_count + 4;
    constexpr std::size_t vertices = group + 0x1c;
    std::array<char, vertices + sizeof(bounds)> bytes{};
    const auto set = [&](std::size_t offset, std::uint32_t value) {
        std::memcpy(bytes.data() + offset, &value, sizeof(value));
    };
    std::memcpy(bytes.data(), "B3DMH", 5);
    set(12, 1);          // NMF object count
    set(group_count, 1); // Groups in the mesh object
    set(group + 4, 2);   // Position vertices
    std::memcpy(bytes.data() + vertices, bounds.data(), sizeof(bounds));
    std::ofstream(path, std::ios::binary).write(bytes.data(), bytes.size());
}

void write_assets(const fs::path& path) {
    fs::create_directories(path);
    write_mesh(path / "pole.nmf", {-.2f, 0, -.1f, .4f, 2.f, .1f});
    write_mesh(path / "arm.nmf", {-.1f, 1.f, -.1f, .1f, 5.f, .1f});
    std::array<char, 128> dds{};
    std::memcpy(dds.data(), "DDS ", 4);
    dds[4] = 124;
    dds[12] = dds[16] = 4;
    std::ofstream(path / "test.dds", std::ios::binary).write(dds.data(), dds.size());
    std::ofstream(path / "crossing.mtl") << "$SUBMATERIAL crossing\n"
        "$TEXTURE_MTL 0 test.dds\n$TEXTURE_MTL 1 test.dds\n$TEXTURE_MTL 2 test.dds\n$END\n";
}

void write_catalogue(const fs::path& group) {
    write_assets(group / "native_1");
    write_assets(group / "test_2");
    constexpr auto appearance = R"({
        "pole_model": "pole.nmf", "pole_material": "crossing.mtl",
        "barrier_model": "arm.nmf", "barrier_material": "crossing.mtl",
        "mirror_x": true, "glow": 3,
        "barrier": {"pivot":[0,-2,0], "axis":[0,0,2], "open_angle":0, "closed_angle":1.570796327},
        "lights":[
          {"light":"first", "offset":[0.2,0.6,-0.3], "world_offset_m":[0.3,0,0],
           "emissive":"test.dds", "yaw":3.141592654, "flash_phase":0},
          {"light":"second", "offset":[-0.2,0.6,-0.3],
           "emissive":"test.dds", "yaw":3.141592654, "flash_phase":1}
        ]
    })";
    std::ofstream(group / "rail_crossings.json")
        << R"({"eraSupported":1,"rail_crossings":[{"id":1,"internal_name":"native","asset_directory":"native_1","era":{"default":)"
        << appearance
        << R"(}},{"id":2,"internal_name":"test","asset_directory":"test_2","era":{"default":)"
        << appearance << "}}]}";
}
}

int main() {
    try {
        TestRoot root;
        const auto runtime = root.path / "WorldOverhaul";
        const auto config = runtime / "config/infrastructure";
        fs::create_directories(config);
        std::ofstream(config / "settings.ini") << "level_crossings_id=test_2 # Installed selection\n";
        write_catalogue(runtime / "vfx/infrastructure/content/rail_crossings");

        const auto open = native_viewer::prepare_scene_crossing(root.path, "", 14, 4, false);
        check(open.internal_name == L"test_2", "Uses the installed selection when no ID is supplied.");
        check(open.accessories.size() == 4 && open.lights.empty(), "Open crossing has two posts, two arms and no warning lights.");
        const auto& pole = open.accessories.at(0);
        const auto& arm = open.accessories.at(1);
        check(pole.mirror_x && near(pole.x, 7.55f) && near(pole.z, -3.55f) && near(pole.y, 0),
            "Post clears the authored mirrored bounds and both scene footprints.");
        check(near(arm.axis_scale[1], 7.55f / 4.f) && near(arm.y + arm.axis_scale[1], 1),
            "Width adjustment preserves the open barrier hinge.");

        const auto closed = native_viewer::prepare_scene_crossing(root.path, "NATIVE_1", 14, 4, true);
        check(closed.internal_name == L"native_1", "An explicit catalogue ID overrides installed settings.");
        check(closed.accessories.size() == 4 && closed.lights.size() == 4, "Closed crossing retains equipment and both flash phases.");
        const auto& near_arm = closed.accessories.at(1);
        const auto& far_arm = closed.accessories.at(3);
        check(near(near_arm.roll_degrees, 90) && near(near_arm.x - near_arm.axis_scale[1], pole.x) &&
            near(near_arm.y, 1) && near(near_arm.x, -far_arm.x), "Both closed arms pivot inwards with their hinges fixed.");
        check(closed.lights[0].flash_phase == 0 && closed.lights[1].flash_phase == 1 &&
            near(closed.lights[0].signal_forward[2], -1) && near(closed.lights[2].signal_forward[2], 1),
            "The warning lenses face incoming traffic on both sides and alternate.");
        check(near(closed.lights[0].x, 7.95f) && near(closed.lights[2].x, -7.35f),
            "The world-space lamp offset applies after opposing fixture rotation.");

        bool rejected = false;
        try { (void)native_viewer::prepare_scene_crossing(root.path, "missing_3", 14, 4, false); }
        catch (const std::runtime_error&) { rejected = true; }
        check(rejected, "An unknown explicit ID is rejected.");

        rejected = false;
        try { (void)native_viewer::prepare_scene_crossing(root.path, "", 14, std::numeric_limits<float>::infinity(), false); }
        catch (const std::invalid_argument&) { rejected = true; }
        check(rejected, "Nonfinite dimensions are rejected before catalogue access.");
        return 0;
    } catch (const std::exception& error) {
        std::cerr << "FAIL " << error.what() << '\n';
        return 1;
    }
}
