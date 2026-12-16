#include "vehicle_cargo.h"

#include <chrono>
#include <fstream>
#include <iostream>
#include <stdexcept>
#include <string_view>

namespace {

namespace fs = std::filesystem;
using native_viewer::read_vehicle_cargo;
using native_viewer::VehicleCargoSlot;
using Vector = std::array<float, 3>;

void check(bool condition, const char* message) {
    if (!condition) throw std::runtime_error(message);
}

struct TestScript {
    fs::path directory;
    fs::path path;

    TestScript() {
        const auto nonce = std::chrono::steady_clock::now().time_since_epoch().count();
        directory = fs::temp_directory_path() / ("wo_vehicle_cargo_" + std::to_string(nonce));
        check(fs::create_directory(directory), "could not create an isolated test directory");
        path = directory / "script.ini";
    }

    ~TestScript() {
        std::error_code error;
        fs::remove(path, error);
        fs::remove(directory, error);
    }

    void write(std::string_view text) const {
        std::ofstream output(path, std::ios::binary);
        output.write(text.data(), static_cast<std::streamsize>(text.size()));
        output.close();
        check(static_cast<bool>(output), "could not write test script");
    }
};

void test_directives(const TestScript& script) {
    // Truck, articulated trailer and animated waste resource followed by two carried-vehicle bounds.
    script.write("\xEF\xBB\xBF$TYPE VEHICLETYPE_ROAD\r\n"
        "$RESOURCE_VISUALIZATION\r\n"
        "rotation 0 +1.25 -2.5e-1 // pitch, yaw, roll\r\n"
        "min\r\n 0.25 1.6343 -1.6698\r\n .669 1 .945\r\n"
        "max\r\n -0.75 2.3719 -1.7967\r\n .726 1.910 1.059\r\n"
        "$Resource_Visualization_Joint rotation 0 0 0 min 0 1 4 1 2 3 max 0 2 -4 1 1 4\r\n"
        "$RESOURCE_VISUALIZATION_BONE\r\n \"Bone.003\" Rotation 0 0 0\r\n"
        "Min 0 1.84 -1.2 .58 .27 .64 Max 0 2.37 -1.2 .58 2.20 .91\r\n"
        "$CARGOVEHICLE_VISUALIZATION min -6.32 5.667 -22.05 max 6.32 15.272 20.255\r\n"
        "$CARGOVEHICLE_VISUALIZATION_JOINT\r\n min 1.68 1.05 2.75 max -1.68 1.05 -5.62\r\n"
        "# $RESOURCE_VISUALIZATION\r\n; $RESOURCE_VISUALIZATION_BONE\r\n"
        "// $CARGOVEHICLE_VISUALIZATION\r\n-$RESOURCE_VISUALIZATION\r\n"
        "$RESOURCE_VISUALIZATION_OTHER unknown variant\r\nend\r\n$CARGOVEHICLE_VISUALIZATION min 1 2 3 max 4 5 6\r\n");

    std::vector<std::string> diagnostics;
    const auto slots = read_vehicle_cargo(script.path, diagnostics);
    check(diagnostics.empty() && slots.size() == 5, "all five cargo variants should parse in script order");
    const auto& truck = slots[0];
    check(!truck.joint && !truck.vehicle && truck.bone.empty(), "plain resource belongs to the vehicle body");
    check(truck.rotation == Vector{0, 1.25f, -.25f}, "C3D angles should retain their authored order and units");
    check(truck.min_position == Vector{.25f, 1.6343f, -1.6698f} &&
        truck.max_position == Vector{-.75f, 2.3719f, -1.7967f}, "fill positions should retain their signs and order");
    check(truck.min_scale == Vector{.669f, 1, .945f} && truck.max_scale == Vector{.726f, 1.910f, 1.059f},
        "min and max scale should stay with their respective endpoints");
    check(slots[1].joint && !slots[1].vehicle && slots[1].max_position[2] == -4, "resource joint variant");
    check(!slots[2].joint && !slots[2].vehicle && slots[2].bone == "Bone.003", "bone variant keeps exact bone name");
    check(!slots[3].joint && slots[3].vehicle && slots[3].min_scale == Vector{}, "vehicle cargo is a bounds-only slot");
    check(slots[4].joint && slots[4].vehicle && slots[4].min_position == Vector{-1.68f, 1.05f, -5.62f} &&
        slots[4].max_position == Vector{1.68f, 1.05f, 2.75f}, "carried vehicle bounds should be sorted on each axis");
}

void test_stock_variants(const TestScript& script) {
    // Open BFV wagons omit rotation, and one container ship repeats the min bounds label.
    script.write("$RESOURCE_VISUALIZATION\nmin 0 1.2 0 1 0,25 1 // low fill\n"
        "max 0 2.2 0 1 2.5 1\n"
        "$CARGOVEHICLE_VISUALIZATION min 6.7439 7.8091 -67.0771 min 6.7439 17.8091 -50.9288\n");
    std::vector<std::string> diagnostics;
    const auto slots = read_vehicle_cargo(script.path, diagnostics);
    check(diagnostics.empty() && slots.size() == 2, "stock variants should parse");
    check(slots[0].rotation == Vector{} && slots[0].min_scale[1] == .25f && slots[0].max_scale[1] == 2.5f,
        "omitted rotation defaults to zero and preserves the fill endpoints");
    check(slots[1].max_position[1] == 17.8091f, "duplicate min label should still produce the second corner");
}

void test_recovery(const TestScript& script) {
    script.write("$RESOURCE_VISUALIZATION\nrotation 0 NaN 0\n"
        "$RESOURCE_VISUALIZATION_JOINT min 0 0 0 1 1 1 max 0 0 0 1 1\n"
        "$CARGOVEHICLE_VISUALIZATION min 0 1e99 0 max 2 3 4\n"
        "$CARGOVEHICLE_VISUALIZATION min 0 0 0 max 1 2000000 3\n"
        "$RESOURCE_VISUALIZATION_BONE \"unterminated\n"
        "$RESOURCE_VISUALIZATION_BONE " + std::string(67, 'b') + " min 0 0 0 1 1 1 max 1 1 1 2 2 2\n"
        "$CARGOVEHICLE_VISUALIZATION\n"
        "$CARGOVEHICLE_VISUALIZATION_JOINT min 0 0 0 max 1 2 3\n"
        "$RESOURCE_VISUALIZATION min 0 0 0 1 1 1 max 0 1 0 1 2 1\n");
    std::vector<std::string> diagnostics{"existing caller diagnostic"};
    const auto slots = read_vehicle_cargo(script.path, diagnostics);
    check(slots.size() == 2 && slots[0].vehicle && slots[0].joint && !slots[1].vehicle,
        "malformed blocks should preserve subsequent directives");
    check(diagnostics.size() == 8 && diagnostics[0] == "existing caller diagnostic" &&
        diagnostics[1].find("script.ini:1: $RESOURCE_VISUALIZATION") != std::string::npos &&
        diagnostics.back().find("script.ini:8: $CARGOVEHICLE_VISUALIZATION") != std::string::npos,
        "errors should name the file, directive and its physical line");
}

void test_bounds(const TestScript& script) {
    std::vector<std::string> diagnostics;
    check(read_vehicle_cargo(script.directory / "missing.ini", diagnostics).empty() && diagnostics.size() == 1,
        "missing file should report one error");
    diagnostics.clear();
    script.write(std::string(512 * 1024 + 1, ' '));
    check(read_vehicle_cargo(script.path, diagnostics).empty() && diagnostics.size() == 1,
        "oversize file should report one error");
    diagnostics.clear();
    script.write(std::string("end\0", 4));
    check(read_vehicle_cargo(script.path, diagnostics).empty() && diagnostics.size() == 1,
        "binary file should report one error");

    diagnostics.clear();
    std::string large_deck;
    for (int i = 0; i < 513; ++i) large_deck += "$CARGOVEHICLE_VISUALIZATION min 0 0 0 max 1 1 1\n";
    script.write(large_deck);
    check(read_vehicle_cargo(script.path, diagnostics).size() == 512 && diagnostics.size() == 1,
        "the slot cap should allow the 146-slot stock ship and bound oversized custom decks");

    diagnostics.clear();
    std::string invalid;
    for (int i = 0; i < 100; ++i) invalid += "$RESOURCE_VISUALIZATION_JOINT\n";
    script.write(invalid);
    check(read_vehicle_cargo(script.path, diagnostics).empty() && diagnostics.size() == 81,
        "too many per-block errors should be summarized");
}

} // namespace

int main() {
    try {
        const TestScript script;
        test_directives(script);
        test_stock_variants(script);
        test_recovery(script);
        test_bounds(script);
    } catch (const std::exception& error) {
        std::cerr << "Vehicle cargo test failed: " << error.what() << '\n';
        return 1;
    }
    return 0;
}
