#include "../world_light_source.h"

#include <chrono>
#include <cmath>
#include <filesystem>
#include <fstream>
#include <iostream>
#include <string>
#include <vector>

namespace {
int failures{};
void check(bool value, const char* message) {
    if (!value) { ++failures; std::cerr << "FAILED: " << message << '\n'; }
}
bool near(float a, float b) { return std::abs(a - b) < 1e-5f; }
}

int main() {
    using namespace native_viewer;
    const auto path = std::filesystem::temp_directory_path() / ("native-viewer-world-light-" +
        std::to_string(std::chrono::steady_clock::now().time_since_epoch().count()) + ".ini");
    {
        std::ofstream out(path, std::ios::binary);
        out << "$TYPE_FACTORY\n"
            << "$WORLDLIGHT.LAMP\n"
            << "$SHAPE SPOT\n"
            << "$POSITION 1 2 3\n"
            << "$DIRECTION 0 0 -2\n"
            << "$COLOR 0.4 0.5 0.6 // linear RGB\n"
            << "$STRENGTH 2.5\n"
            << "$RANGE 14\n"
            << "$CONE_ANGLE 50\n"
            << "$MODE ALWAYS\n"
            << "$WORLDLIGHT.LAMP_ADD\n"
            << "$WORLDLIGHT.LAMP\n"
            << "$SHAPE POINT\n$POSITION 0 0 0\n$RANGE 4\n$MODE OFF\n"
            << "$WORLDLIGHT.LAMP_ADD\n"
            << "$WORLDLIGHT.LAMP\n"
            << "$SHAPE RECT\n$POSITION 0 0 0\n$DIRECTION 0 -1 0\n$UP 0 -2 0\n"
            << "$RANGE 3\n$HORIZONTAL_ANGLE 60\n$VERTICAL_ANGLE 45\n"
            << "$WORLDLIGHT.LAMP_ADD\n";
    }
    const auto local = read_building_lights(path);
    std::error_code ec;
    std::filesystem::remove(path, ec);
    check(local.size() == 1, "keeps valid lamp, skips OFF and invalid parallel-axis block");
    if (!local.empty()) {
        check(local[0].shape == WorldLightShape::Spot && local[0].always, "shape and ALWAYS mode parsed");
        check(near(local[0].position[0], 1) && near(local[0].position[1], 2) && near(local[0].position[2], 3),
              "model-space position parsed");
        check(near(local[0].color[0], .4f) && near(local[0].strength, 2.5f) && near(local[0].range, 14) &&
              near(local[0].cone_angle, 50), "lamp values parsed");
    }

    WorldLight sentinel;
    std::vector<WorldLight> placed{sentinel};
    const std::array<float, 16> mirror_translate{1,0,0,0, 0,1,0,0, 0,0,-1,0, 10,20,30,1};
    append_placed_lights(placed, local, mirror_translate);
    check(placed.size() == 2 && placed[0] == sentinel, "append preserves existing output");
    if (placed.size() == 2) {
        const auto& world = placed[1];
        check(near(world.position[0], 11) && near(world.position[1], 22) && near(world.position[2], 27),
              "row-vector transform applies translation and mirror to position");
        check(near(world.direction[0], 0) && near(world.direction[1], 0) && near(world.direction[2], 1),
              "direction transforms without translation and normalizes");
    }
    return failures == 0 ? 0 : 1;
}
