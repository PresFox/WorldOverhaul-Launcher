// Picture rules from miningOverhaul 4d7898c, water_points.cpp and water_copy.*.
// The viewer owns its flow on one thread. Sample it directly into float
// pixels instead of publishing an atomic game-wide copy and packing halves.
#include "water_points.h"

#include <algorithm>
#include <array>
#include <cmath>
#include <utility>

namespace world_overhaul::water {
namespace {

constexpr float LeastWater = 0.05f;
constexpr float MostSpeed = 6.0f;

struct Speed { float x{}, z{}; };
Speed SpeedOf(const float west, const float east, const float north, const float south, const float depth) noexcept {
    if (depth < LeastWater) return {};
    Speed speed{(west + east) / (2 * depth), (north + south) / (2 * depth)};
    const float together = std::hypot(speed.x, speed.z);
    if (together > MostSpeed) speed.x *= MostSpeed / together, speed.z *= MostSpeed / together;
    return speed;
}

constexpr float FarFromWater = -100.0f;
constexpr float UnderGround = -0.05f;            // a dry cell beside water shows none, however high that stands
constexpr float DeepestShown = 1000.0f;

// ---- The cells around a dry one, the nearest first ----

constexpr int ShoreReach = 3;                    // cells that carry the level of the water beside them
constexpr int WindowSide = TileCells + 2 * ShoreReach;
struct Beside {
    int column, row, squared;                    // squared: of the distance
};
constexpr int BesideCount = (2 * ShoreReach + 1) * (2 * ShoreReach + 1) - 1;
constexpr std::array<Beside, BesideCount> Around = [] {
    std::array<Beside, BesideCount> around{};
    std::size_t count = 0;
    for (int row = -ShoreReach; row <= ShoreReach; ++row)
        for (int column = -ShoreReach; column <= ShoreReach; ++column)
            if (row != 0 || column != 0) around[count++] = {column, row, column * column + row * row};
    std::sort(around.begin(), around.end(), [](const Beside& a, const Beside& b) { return a.squared < b.squared; });
    return around;
}();
constexpr int TouchingSquared = 2;               // the eight cells right beside it

// ---- White water ----
// Looked at offline on the finished rivers of Austria, Poland, the Czech lands and the USA: half of all river cells run below 0.2 m/s, 99 of 100
// below 2.6 m/s and with a Froude number (the speed over that of the water's own waves) below 0.75. With these limits 0.5 to 3.5 cells in 100 show
// some white, all of them at the steps of a river, and one in 100 or less is nearly all white.
constexpr float RapidFrom = 0.45f, RapidFull = 0.9f;             // Froude number
constexpr float RapidSpeedFrom = 0.8f, RapidSpeedFull = 1.8f;    // m/s
constexpr float FallFrom = 0.03f, FallFull = 0.12f;              // metres down per metre: a step in the river
constexpr float FallSpeedFrom = 0.2f, FallSpeedFull = 0.8f;

float Ramp(const float value, const float from, const float to) { return std::clamp((value - from) / (to - from), 0.0f, 1.0f); }

float White(const float speed, const float depth, const float slope) {
    const float rapid = Ramp(speed / std::sqrt(9.81f * depth), RapidFrom, RapidFull) * Ramp(speed, RapidSpeedFrom, RapidSpeedFull);
    const float fall = Ramp(slope, FallFrom, FallFull) * Ramp(speed, FallSpeedFrom, FallSpeedFull);
    return std::max(rapid, fall);
}

// A tile and the cells around it, as far as the shore carries the level of the water.
struct Window {
    std::array<float, WindowSide * WindowSide> surface;          // only right where it is wet
    std::array<std::uint32_t, WindowSide> wet{};                 // one bit per column, from the lowest
    static int Index(const int column, const int row) { return (row + ShoreReach) * WindowSide + column + ShoreReach; }
    bool Wet(const int column, const int row) const { return wet[static_cast<std::size_t>(row + ShoreReach)] >> (column + ShoreReach) & 1u; }
    float Surface(const int column, const int row) const { return surface[static_cast<std::size_t>(Index(column, row))]; }
    bool WaterWithinReach(const int column, const int row) const {
        std::uint32_t any = 0;
        for (int n = 0; n <= 2 * ShoreReach; ++n) any |= wet[static_cast<std::size_t>(row + n)];
        return (any >> column & ((1u << (2 * ShoreReach + 1)) - 1)) != 0;
    }
};

// What a dry cell carries: the level of the nearest water less its own ground. Among cells at the same distance the highest water counts.
float Shore(const Window& window, const int column, const int row, const float ground, const bool wall) {
    for (std::size_t n = 0; n < Around.size();) {
        const int squared = Around[n].squared;
        if (wall && squared > TouchingSquared) break;            // the inside of a thick wall stays empty, so that no level reaches its other side
        float level = -1.0e6f;
        for (; n < Around.size() && Around[n].squared == squared; ++n) {
            const int besideColumn = column + Around[n].column, besideRow = row + Around[n].row;
            if (window.Wet(besideColumn, besideRow)) level = std::max(level, window.Surface(besideColumn, besideRow));
        }
        if (level < -1.0e5f) continue;
        if (wall) return level - ground;
        // Low land behind a dam or a bank does not belong to the water on the other side, unless that lies right beside it.
        if (level > ground && squared > TouchingSquared) continue;
        return std::min(level - ground, UnderGround);
    }
    return FarFromWater;
}

std::size_t DrawTile(const Flow& flow, const int tile, std::vector<native_viewer::FlowPixel>& pixels) {
    const int left = tile % Tiles * TileCells, top = tile / Tiles * TileCells;
    Window window;
    for (int row = -ShoreReach; row < TileCells + ShoreReach; ++row)
        for (int column = -ShoreReach; column < TileCells + ShoreReach; ++column) {
            if (!Inside(left + column, top + row)) continue;
            const CellIndex cell = At(left + column, top + row);
            const float depth = flow.Depth(cell);
            if (depth < LeastWater) continue;
            window.surface[static_cast<std::size_t>(Window::Index(column, row))] = flow.Bed(cell) + depth;
            window.wet[static_cast<std::size_t>(row + ShoreReach)] |= 1u << (column + ShoreReach);
        }

    std::size_t wet = 0;
    for (int row = 0; row < TileCells; ++row) {
        for (int column = 0; column < TileCells; ++column) {
            const CellIndex cell = At(left + column, top + row);
            auto& out = pixels[cell];
            out = {FarFromWater, 0, 0, 0};
            if (!window.Wet(column, row)) {
                if (window.WaterWithinReach(column, row))
                    out.depth = Shore(window, column, row, flow.Ground(cell), flow.Walled(cell));
                continue;
            }
            const float surface = window.Surface(column, row);
            out.depth = std::min(surface - flow.Ground(cell), DeepestShown);
            // A cut through a river fixes its edge level, not its current.
            if (flow.OwnerOf(cell) == Outside || flow.OwnerOf(cell) == DryEdge) continue;
            ++wet;
            const float west = left + column > 0 ? flow.FlowEast(cell - 1) : 0.0f;
            const float north = top + row > 0 ? flow.FlowSouth(cell - Cells) : 0.0f;
            const float depth = flow.Depth(cell);
            const Speed speed = SpeedOf(west, flow.FlowEast(cell), north, flow.FlowSouth(cell), depth);
            float slope = 0;
            for (const auto& [x, z] : {std::pair{-1, 0}, {1, 0}, {0, -1}, {0, 1}})
                if (window.Wet(column + x, row + z))
                    slope = std::max(slope, std::fabs(window.Surface(column + x, row + z) - surface) / flow.CellMetres);
            out.vx = speed.x;
            out.vz = speed.z;
            out.foam = White(std::hypot(speed.x, speed.z), depth, slope);
        }
    }
    return wet;
}

} // namespace

std::size_t DrawPicture(const Flow& flow, std::vector<native_viewer::FlowPixel>& pixels) {
    pixels.resize(CellCount);
    std::size_t wet = 0;
    for (int tile = 0; tile < TileCount; ++tile) wet += DrawTile(flow, tile, pixels);
    return wet;
}

} // namespace world_overhaul::water
