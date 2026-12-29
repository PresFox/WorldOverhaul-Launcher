#include "flow_simulation.h"
#include "flow/flow.h"
#include "flow/water_points.h"

#include <cmath>
#include <iostream>
#include <stdexcept>

namespace {
using namespace native_viewer;
constexpr int cell_count = flow_cells * flow_cells;
constexpr int centre = (flow_cells / 2) * (flow_cells + 1);

void require(bool condition, const char* message) {
    if (!condition) throw std::runtime_error(message);
}

void spring_and_shore() {
    const FlowSettings settings{1, 0, {{0, 0, 10, 0}}};
    std::vector<float> ground(cell_count, -2);
    ground[centre + 1] = -1;
    FlowSimulation one(settings, 256, std::nullopt, ground);
    FlowSimulation two(settings, 512, std::nullopt, ground);
    require(one.wet_cells() == 0 && one.pixels()[centre].depth == -100, "dry scene flooded");
    one.advance(.05);
    two.advance(.1);
    require(one.wet_cells() == 1 && one.pixels()[centre].depth == .5f, "one metre cells");
    require(two.wet_cells() == 1 && two.pixels()[centre].depth == .25f, "two metre cells");
    require(one.pixels()[centre + 1].depth == -.5f && one.pixels()[centre - 1].depth == -.05f &&
            one.pixels()[centre + 4].depth == -100, "shore height and reach");
    ground[centre] -= .25f;
    one.set_ground(ground);
    one.advance(.05);
    require(one.pixels()[centre].depth == .75f, "digging under a river should keep its surface");
    ground[centre] += 2;
    one.set_ground(ground);
    require(one.wet_cells() == 0, "raising the bed above water leaves a wet cell");

    FlowSimulation spread({1, 0, {{-4, 22, 10, 1}}}, 256, std::nullopt, ground);
    spread.advance(.05);
    const int origin = centre - 4 + 22 * flow_cells;
    require(spread.wet_cells() == 5 && std::abs(spread.pixels()[origin].depth - .1f) < 1.e-6f,
            "radius must share the total flow, with Z increasing by row");
}

void sea_and_edge() {
    const FlowSettings settings{1, 0, {{0, 0, 10, 0}}};
    std::vector<float> ground(cell_count, 12);
    ground[centre] = 8;
    FlowSimulation river(settings, 256, 10.f, ground);
    river.advance(.5);
    require(river.wet_cells() == 0 && river.pixels()[centre].depth == 2, "submerged spring should drain to sea");
    ground[centre] = 12;
    river.set_ground(ground);
    river.advance(.55);
    require(river.wet_cells() == 1, "raised ground should leave the sea");
    ground[centre] = 8;
    river.set_ground(ground);
    require(river.wet_cells() == 0 && river.pixels()[centre].depth == 2, "excavation should rejoin the sea");

    // At the positive map edge the nearest valid spring lies on the last
    // interior column. The boundary beside it remains a dry sink.
    FlowSimulation edge({1, 0, {{128, 0, 10, 0}}}, 256, std::nullopt, ground);
    edge.advance(.5);
    require(edge.pixels()[centre + 126].depth > 0 && edge.pixels()[centre + 127].depth < 0,
            "spring on edge did not drain");
}

void uniform_channel() {
    using namespace world_overhaul::water;
    // At Manning's speed gravity balances bed friction. The middle of a
    // long uniform channel should retain that speed until an end wave arrives.
    constexpr float depth = 3, slope = .001f;
    const float speed = std::pow(depth, 2.f / 3.f) * std::sqrt(slope) / .035f;
    for (float width : {.25f, 2.f, 15.625f}) {
        std::vector<float> ground(CellCount);
        for (CellIndex c = 0; c < CellCount; ++c) ground[c] = (Cells / 2 - Column(c)) * width * slope;
        Flow flow(width);
        flow.Reset(ground.data());
        for (CellIndex c = 0; c < CellCount; ++c) flow.SetWater(c, depth, speed * depth, 0);
        flow.WakeAll();
        for (int i = 0; i < 50; ++i) flow.Step();
        std::vector<FlowPixel> picture;
        DrawPicture(flow, picture);
        require(std::abs(picture[centre].vx - speed) < .001f &&
                std::abs(picture[centre].depth - depth) < .001f &&
                std::abs(picture[centre].vz) < .001f, "uniform channel diverged from Manning's speed");
    }
}

void playback() {
    std::vector<float> ground(cell_count, 10);
    for (int i = 0; i < cell_count; ++i) ground[i] += .04f * (i % flow_cells);
    const FlowSettings settings{4, 3, {{0, 0, 24, 1}}};
    FlowSimulation river(settings, 256, std::nullopt, ground);
    river.advance(0);
    require(river.simulated_seconds() == 3 && river.wet_cells() > 5, "warmup did not run");
    river.advance(.5);
    river.advance(1);
    require(river.simulated_seconds() == 7, "speed multiplier applied to warmup");
    const auto first = river.pixels();
    require(first[centre - 6].vx < 0 && first[centre - 6].depth > 0, "no downhill current");
    river.advance(1);
    river.advance(0);
    river.advance(1);
    for (int i = 0; i < cell_count; ++i) {
        const auto& a = first[i];
        const auto& b = river.pixels()[i];
        require(a.depth == b.depth && a.vx == b.vx && a.vz == b.vz && a.foam == b.foam,
                "replay and frame stepping diverged");
        require(std::hypot(a.vx, a.vz) <= 6.001f && a.foam >= 0 && a.foam <= 1, "invalid flow picture");
    }
    bool rejected = false;
    try { river.advance(1.e12); } catch (const std::invalid_argument&) { rejected = true; }
    require(rejected && river.simulated_seconds() == 7, "excessive seek must fail without advancing");
    std::stop_source stop;
    stop.request_stop();
    river.advance(200, stop.get_token());
    require(river.simulated_seconds() == 7, "worker cancellation ignored");
}
} // namespace

int main() {
    try {
        spring_and_shore();
        sea_and_edge();
        uniform_channel();
        playback();
        std::cout << "Flow simulation tests passed\n";
        return 0;
    } catch (const std::exception& error) {
        std::cerr << error.what() << '\n';
        return 1;
    }
}
