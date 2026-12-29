#include "flow_simulation.h"
#include "flow/water_points.h"

#include <algorithm>
#include <cmath>
#include <cstdint>
#include <stdexcept>
#include <utility>

namespace native_viewer {
namespace {
using namespace world_overhaul::water;

void check_ground(const std::vector<float>& ground) {
    if (ground.size() != CellCount ||
        !std::all_of(ground.begin(), ground.end(), [](float y) { return std::isfinite(y); }))
        throw std::invalid_argument("Flowing water needs a complete grid of finite ground heights");
}

float cell_width(float size) {
    if (!(size >= 64 && size <= 4000)) throw std::invalid_argument("Invalid water scene size");
    return size / Cells;
}

std::vector<CellIndex> spring_cells(const FlowSpring& spring, float width) {
    if (!std::isfinite(spring.x) || !std::isfinite(spring.z) || !std::isfinite(spring.flow) ||
        !std::isfinite(spring.radius) || spring.radius < 0 || spring.flow <= 0 ||
        std::max(std::abs(spring.x), std::abs(spring.z)) + double(spring.radius) > width * Cells / 2)
        throw std::invalid_argument("Invalid spring position, radius or flow");
    // Edges drain. A point source or a sub-cell radius should always reach
    // at least one interior cell, including on the positive edge of a map.
    const float x = spring.x / width + Cells / 2;
    const float z = spring.z / width + Cells / 2;
    const float radius = spring.radius / width;
    const auto interior = [](float v) { return std::clamp(static_cast<int>(std::lround(v)), 1, Cells - 2); };
    std::vector<CellIndex> cells;
    for (int r = interior(z - radius); r <= interior(z + radius); ++r)
        for (int c = interior(x - radius); c <= interior(x + radius); ++c)
            if ((c - x) * (c - x) + (r - z) * (r - z) <= radius * radius)
                cells.push_back(At(c, r));
    if (cells.empty()) cells.push_back(At(interior(x), interior(z)));
    return cells;
}
} // namespace

struct FlowSimulation::Impl {
    FlowSettings settings;
    std::optional<float> sea;
    std::vector<float> ground;
    Flow flow;
    std::vector<FlowPixel> picture;
    std::size_t wet{};
    std::uint64_t step{};

    Impl(const FlowSettings& options, float size, std::optional<float> seaLevel, std::vector<float> heights)
        : settings(options), sea(seaLevel), ground(std::move(heights)), flow(cell_width(size)) {
        check_ground(ground);
        if ((sea && !std::isfinite(*sea)) || !(settings.speed > 0) || !(settings.warmup >= 0))
            throw std::invalid_argument("Invalid water level, speed or warmup");
        reset();
        wet = DrawPicture(flow, picture);
    }

    // Every cell under the native water plane is already sea. In a scene
    // without that plane even land below engine height zero may be dry.
    bool outside(CellIndex cell) const {
        return Column(cell) == 0 || Row(cell) == 0 || Column(cell) == Cells - 1 || Row(cell) == Cells - 1 ||
               (sea && ground[cell] < *sea);
    }

    void own(const std::vector<CellIndex>& cells) {
        // A dry edge has no depth to supply. Flow clamps its level to its bed.
        if (!cells.empty()) flow.SetOwner(cells.data(), cells.size(), Outside, sea.value_or(-1.0e6f));
    }

    void reset() {
        step = 0;
        flow.Reset(ground.data());
        std::vector<CellIndex> boundary;
        for (CellIndex cell = 0; cell < CellCount; ++cell)
            if (outside(cell)) boundary.push_back(cell);
        own(boundary);
        std::uint32_t id = 0;
        for (const auto& spring : settings.springs)
            flow.SetSource(++id, spring_cells(spring, flow.CellMetres), spring.flow);
    }

    void edit(const std::vector<float>& heights) {
        check_ground(heights);
        // Flow keeps ground.data(). Modify in place so unedited water retains
        // both its depth and horizontal momentum between brush strokes.
        std::vector<CellIndex> submerged;
        for (CellIndex cell = 0; cell < CellCount; ++cell) {
            if (ground[cell] == heights[cell]) continue;
            ground[cell] = heights[cell];
            flow.Dug(cell);
            if (outside(cell)) {
                if (flow.OwnerOf(cell) == Nobody) submerged.push_back(cell);
            } else if (flow.OwnerOf(cell) == Outside) {
                flow.Free(cell, 0);
            }
        }
        own(submerged);
        wet = DrawPicture(flow, picture);
    }

    void advance(double seconds, std::stop_token stop) {
        // Quantize the absolute time once, never a delta per video frame.
        // Keep the 0.05 s/m conversion in double for exact frame boundaries.
        const double target = std::floor((settings.warmup + seconds * settings.speed) * 20.0 / flow.CellMetres + 1.e-8);
        const double start = target < double(step) ? 0.0 : double(step);
        if (!(seconds >= 0) || !std::isfinite(target) || target - start > flow_step_limit)
            throw std::invalid_argument("Flowing water seek must be nonnegative and take at most 500000 steps");
        if (target == double(step)) return;
        if (target < double(step)) reset();
        const auto end = static_cast<std::uint64_t>(target);
        while (step < end && !flow.Asleep()) {
            if (stop.stop_requested()) return;
            flow.Step();
            ++step;
        }
        step = end;
        wet = DrawPicture(flow, picture);
    }
};

FlowSimulation::FlowSimulation(const FlowSettings& settings, float size, std::optional<float> seaLevel, std::vector<float> ground)
    : impl_(std::make_unique<Impl>(settings, size, seaLevel, std::move(ground))) {}
FlowSimulation::~FlowSimulation() = default;
void FlowSimulation::set_ground(std::vector<float> ground) { impl_->edit(ground); }
void FlowSimulation::advance(double seconds, std::stop_token stop) { impl_->advance(seconds, stop); }
const std::vector<FlowPixel>& FlowSimulation::pixels() const { return impl_->picture; }
double FlowSimulation::simulated_seconds() const { return double(impl_->step) * impl_->flow.CellMetres / 20.; }
std::size_t FlowSimulation::wet_cells() const { return impl_->wet; }

} // namespace native_viewer
