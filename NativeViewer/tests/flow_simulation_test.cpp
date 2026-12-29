#include "flow_simulation.h"
#include "flow/flow.h"
#include "flow/water_points.h"

#include <chrono>
#include <cmath>
#include <fstream>
#include <iostream>
#include <limits>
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

void uniform_channel(float depth, float slope) {
    using namespace world_overhaul::water;
    // At Manning's speed gravity balances bed friction. The middle of a
    // long uniform channel should retain that speed until an end wave arrives.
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

void bend_and_mean_flow() {
    using namespace world_overhaul::water;
    constexpr float depth = 18.f;
    constexpr int col = 133, row = 133;
    const auto cell = At(col, row);
    const auto local = InTile(col, row);
    std::vector<float> ground(CellCount, -depth);
    Flow flow(2500.f / Cells);
    flow.Reset(ground.data());
    for (int z = row - 3; z <= row + 3; ++z)
        for (int x = col - 3; x <= col + 3; ++x)
            flow.SetWater(At(x, z), depth, 0, 0);
    flow.SetWater(cell, depth, -12, 6);
    flow.WakeAll();
    const auto& tile = *flow.TileAt(TileOf(cell));
    require(tile.meanX[local] == -12 && tile.meanZ[local] == 6, "restored current must seed the mean");
    // Both neighbouring flows are zero. Above 12 m mixing and friction
    // weaken in the same proportion as the pressure term.
    const auto first = [&](float q) {
        const float part = 12.f / depth;
        const float friction = 9.81f * flow.StepSeconds * .035f * .035f * std::abs(q) * part;
        return q * (1 - .02f * part) / (1 + friction / std::pow(depth, 7.f / 3.f));
    };
    flow.Step();
    const auto x = flow.FlowEast(cell), z = flow.FlowSouth(cell);
    require(std::abs(x - first(-12)) < .00001f && std::abs(z - first(6)) < .00001f, "deep bend braking");
    flow.Step();
    require(std::abs(tile.meanX[local] - (-12 + (x + 12) * flow.StepSeconds / 3600)) < 1.e-6f &&
            std::abs(tile.meanZ[local] - (6 + (z - 6) * flow.StepSeconds / 3600)) < 1.e-6f,
            "mean current must follow the previous flow on both axes");
}

void imported_window() {
    struct File {
        std::filesystem::path path = std::filesystem::temp_directory_path() /
            ("viewer-water-" + std::to_string(std::chrono::steady_clock::now().time_since_epoch().count()) + ".flow");
        ~File() {
            std::error_code ignored;
            std::filesystem::remove(path, ignored);
        }
    } file;
    struct Record { float depth, east, south, bed; std::uint32_t flags; float source; };
    static_assert(sizeof(Record) == 24);
    std::vector<Record> cells(cell_count);
    std::vector<float> ground(cell_count, 15);
    cells[centre] = {2, -4, 6, 0, 0, 0};
    cells[centre + 10] = {2, 0, 0, 11, 2, 0}; // under a culvert, surface at 13
    cells[centre + 30].source = 25;
    cells[centre + 50].flags = 1;
    ground[centre + 50] = ground[centre + 60] = 8; // sea and a dry pit at the same height
    // More than 256 independent imported edge levels, including neighbouring
    // river crossings. Ground under the sea plane need not be open sea.
    for (int i = 0; i < flow_cells; ++i) {
        cells[i].depth = 1.f + i / 128.f;
        cells[cell_count - flow_cells + i].depth = 3.f + i / 128.f;
    }
    // Packed 5 cm is slightly below .05f, even at the edge of a map.
    cells[3].depth = cells[centre + 3].depth = 5 * .01f;
    const auto write = [&](const char* magic = "WOFLOW01", std::uint32_t side = flow_cells, int extra = 0) {
        std::ofstream out(file.path, std::ios::binary);
        out.write(magic, 8);
        out.write(reinterpret_cast<const char*>(&side), sizeof side);
        out.write(reinterpret_cast<const char*>(cells.data()), cell_count * sizeof(Record) + std::min(extra, 0));
        if (extra > 0) out.put('x');
        require(bool(out), "failed to write test water");
    };
    FlowSettings settings;
    settings.initial = file.path;
    write();
    FlowSimulation river(settings, 2500, 10.f, ground);
    const auto first = river.pixels();
    require(first[3].depth < 0 && first[centre + 3].depth < 0, "edge rounded above the wet threshold");
    require(first[centre].depth == 2 && first[centre].vx == -1 && first[centre].vz == 1.5f,
            "signed face flows or row order lost");
    require(first[centre + 10].depth == -2, "water beneath a culvert was drawn over it");
    require(first[centre + 50].depth == 2 && first[centre + 60].depth == -100, "sea mask lost");
    const auto rejected = [&](float size = 2500) {
        try { FlowSimulation bad(settings, size, 10.f, ground); }
        catch (const std::invalid_argument&) { return true; }
        return false;
    };
    require(rejected(2499), "invalid initial map extent accepted");
    write("WOFAIL01");
    require(rejected(), "invalid initial map magic accepted");
    write("WOFLOW01", 1024);
    require(rejected(), "invalid initial map dimensions accepted");
    for (int offset : {-1, 1}) {
        write("WOFLOW01", flow_cells, offset);
        require(rejected(), "short or oversized initial map accepted");
    }
    for (Record invalid : {Record{0, 0, 0, 0, 4, 0}, Record{1, 0, 0, 1, 0, 0},
                           Record{0, 0, 0, 0, 0, -1}, Record{-1, 0, 0, 0, 0, 0},
                           Record{0, std::numeric_limits<float>::quiet_NaN(), 0, 0, 0, 0}}) {
        cells[centre] = invalid;
        write();
        require(rejected(), "invalid initial record accepted");
    }
    // The original file is now corrupt. No further read should be needed.
    river.advance(flow_step_seconds(2500));
    require(std::abs(river.pixels()[centre + 30].depth - .128f) < .00001f, "exact per-cell spring flow lost");
    river.advance(10);
    require(river.pixels()[17].depth == first[17].depth &&
            river.pixels()[cell_count - 1].depth == first[cell_count - 1].depth,
            "river boundary coalesced with sea or another crossing");
    river.advance(0);
    require(river.pixels()[centre].vx == first[centre].vx && river.pixels()[centre + 30].depth == -100,
            "rewind failed to restore cached state");
    ground[centre] -= 1;
    ground[17] -= 1;
    river.set_ground(ground);
    river.advance(5);
    river.advance(0);
    require(river.pixels()[centre].depth == 3 && river.pixels()[17].depth == first[17].depth + 1,
            "rewind after a terrain edit lost the original surface");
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
        uniform_channel(3, .001f);
        uniform_channel(18, .0001f);
        bend_and_mean_flow();
        imported_window();
        playback();
        std::cout << "Flow simulation tests passed\n";
        return 0;
    } catch (const std::exception& error) {
        std::cerr << error.what() << '\n';
        return 1;
    }
}
