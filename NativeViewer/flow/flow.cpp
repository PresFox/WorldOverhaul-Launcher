#include "flow.h"

#include "flow_kernel.h"
#include "helpers.h"

#include <Windows.h>

#include <algorithm>
#include <cmath>
#include <cstring>
#include <utility>

namespace world_overhaul::water {
namespace {

using kernel::Side;
using kernel::Stride;

constexpr float Gravity = 9.81f;
constexpr float Roughness = 0.035f;           // Manning, a natural bed
// How much of a flow stays its own; the rest is the mean of the flows before and after it, which keeps the surface calm. The mixing brakes a river that
// runs slanting over the net or round a bend: with 0.92 the water in Warsaw stood 45 cm above the sea, 13 km away, with 0.98 15 cm. Its surface is
// calmer than before.
constexpr float OwnPart = 0.98f;
// With so little mixing the water in long pools would swing to and fro for days. This brake takes hold of what differs from the mean flow of the last
// while, so it calms a swing and leaves a steady river alone.
constexpr float SwingSeconds = 3000.0f;
constexpr float MeanSeconds = 3600.0f;
constexpr float WaveDepth = 12.0f;            // sqrt(9.81 * 12) * 0.5 s is 0.55 of a cell
constexpr float WetDepth = 0.005f;
constexpr float ChangeDepth = 0.001f;         // a millimetre
constexpr float WakeDepth = 0.005f;           // a tile that sleeps already wakes for no less, or sleeping tiles wake each other with ripples for ever

const kernel::Kernel& TheKernel() {
    static const kernel::Kernel& chosen = IsProcessorFeaturePresent(PF_AVX2_INSTRUCTIONS_AVAILABLE) ? kernel::Avx2 : kernel::Sse2;
    return chosen;
}

}  // namespace

Flow::Flow(const float cellMetres)
    : CellMetres(cellMetres), CellArea(cellMetres * cellMetres), StepSeconds(0.05f * cellMetres),
      QuietLooks(static_cast<int>(std::ceil(1024.0f / (StepsPerLook * StepSeconds)))),
      Rule{Gravity * StepSeconds / CellMetres, Gravity * StepSeconds * Roughness * Roughness,
           StepSeconds / SwingSeconds, StepSeconds / MeanSeconds,
           (1.0f - OwnPart) / 2.0f, CellMetres / (4.0f * StepSeconds),
           WaveDepth, WetDepth, StepSeconds / CellMetres},
      tiles_(TileCount), owners_(CellCount, Nobody), ownedCells_(TileCount, 0), changed_(TileCount, 0) {}
Flow::~Flow() = default;

void Flow::Reset(const float* const ground) {
    ground_ = ground;
    for (std::unique_ptr<Tile>& tile : tiles_) tile.reset();
    std::fill(owners_.begin(), owners_.end(), Nobody);
    std::fill(ownedCells_.begin(), ownedCells_.end(), std::uint16_t{0});
    walls_.clear();
    culverts_.clear();
    working_.clear();
    sources_.clear();
    std::fill(changed_.begin(), changed_.end(), std::uint8_t{0});
    levels_.fill(0.0f);
    stepsSinceLook_ = 0;
}

float Flow::Bed(const CellIndex cell) const {
    if (Walled(cell)) return std::max(ground_[cell], walls_[cell]);
    return culverts_.empty() ? ground_[cell] : std::min(ground_[cell], culverts_[cell]);
}

float Flow::Depth(const CellIndex cell) const {
    if (owners_[cell] != Nobody) return FixedDepth(cell);
    const Tile* const tile = tiles_[TileOf(cell)].get();
    return tile ? tile->depth[InTile(Column(cell), Row(cell))] : 0.0f;
}

float Flow::FlowEast(const CellIndex cell) const {
    const Tile* const tile = tiles_[TileOf(cell)].get();
    return tile ? tile->flowX[InTile(Column(cell), Row(cell))] : 0.0f;
}

float Flow::FlowSouth(const CellIndex cell) const {
    const Tile* const tile = tiles_[TileOf(cell)].get();
    return tile ? tile->flowZ[InTile(Column(cell), Row(cell))] : 0.0f;
}

// ---- Tiles ----

Tile& Flow::Need(const int index) {
    if (tiles_[index]) return *tiles_[index];
    tiles_[index] = std::make_unique<Tile>();
    Tile& tile = *tiles_[index];
    std::memset(tile.flowX, 0, sizeof tile.flowX);
    std::memset(tile.flowZ, 0, sizeof tile.flowZ);
    std::memset(tile.meanX, 0, sizeof tile.meanX);
    std::memset(tile.meanZ, 0, sizeof tile.meanZ);
    const int left = index % Tiles * TileCells, top = index / Tiles * TileCells;
    for (int i = 0; i < TileArea; ++i) {
        const CellIndex cell = At(left + i % TileCells, top + i / TileCells);
        tile.bed[i] = Bed(cell);
        tile.depth[i] = owners_[cell] == Nobody ? 0.0f : FixedDepth(cell);
        tile.seen[i] = tile.depth[i];
    }
    tile.quiet = QuietLooks;
    return tile;
}

void Flow::Wake(const int index) {
    Tile* const tile = tiles_[index].get();
    if (!tile || AllOwned(index)) return;
    tile->quiet = 0;
    if (!tile->working) {
        tile->working = true;
        working_.push_back(index);
    }
}

void Flow::WakeAround(const CellIndex cell) {
    const int column = Column(cell), row = Row(cell);
    for (const auto& [x, z] : {std::pair{0, 0}, {-1, 0}, {1, 0}, {0, -1}, {0, 1}})
        if (Inside(column + x, row + z)) Wake(TileOf(column + x, row + z));
}

void Flow::WakeAll() {
    for (int index = 0; index < TileCount; ++index) Wake(index);
}

// ---- What the map and the player give ----

double Flow::SetOwner(const CellIndex* const cells, const std::size_t count, const Owner owner, const double level) {
    levels_[owner] = level;
    double had = 0.0;
    for (std::size_t n = 0; n < count; ++n) {
        const CellIndex cell = cells[n];
        const int index = TileOf(cell);
        if (owners_[cell] == Nobody) {
            had += Depth(cell);
            ++ownedCells_[index];
        }
        owners_[cell] = owner;
        if (Tile* const tile = tiles_[index].get()) {
            const int i = InTile(Column(cell), Row(cell));
            tile->depth[i] = tile->seen[i] = FixedDepth(cell);
        }
        changed_[index] = 1;
    }
    for (std::size_t n = 0; n < count; ++n) WakeAround(cells[n]);
    return had * CellArea;
}

void Flow::SetLevel(const Owner owner, const float level, const std::vector<int>& tiles) {
    levels_[owner] = level;
    for (const int index : tiles) {
        changed_[index] = 1;
        Tile* const tile = tiles_[index].get();
        if (!tile || !Owned(index)) continue;
        const int left = index % Tiles * TileCells, top = index / Tiles * TileCells;
        for (int i = 0; i < TileArea; ++i)
            if (owners_[At(left + i % TileCells, top + i / TileCells)] == owner) tile->depth[i] = tile->seen[i] = std::max(0.0f, level - tile->bed[i]);
        Wake(index);
        const int column = index % Tiles, row = index / Tiles;   // a neighbour may have a free cell right at the border
        if (column > 0) Wake(index - 1);
        if (column + 1 < Tiles) Wake(index + 1);
        if (row > 0) Wake(index - Tiles);
        if (row + 1 < Tiles) Wake(index + Tiles);
    }
}

void Flow::Free(const CellIndex cell, const float depth) {
    const int index = TileOf(cell);
    Tile& tile = Need(index);
    if (owners_[cell] != Nobody) --ownedCells_[index];
    owners_[cell] = Nobody;
    tile.depth[InTile(Column(cell), Row(cell))] = depth;
    WakeAround(cell);
    changed_[index] = 1;
}

void Flow::SetWall(const CellIndex cell, const float top) {
    if (walls_.empty()) walls_.assign(CellCount, NoWall);
    walls_[cell] = top;
    Dug(cell);
}

void Flow::ClearWall(const CellIndex cell) {
    if (!Walled(cell)) return;
    walls_[cell] = NoWall;
    Dug(cell);
}

void Flow::SetCulvert(const CellIndex cell, const float bed) {
    if (culverts_.empty()) culverts_.assign(CellCount, NoCulvert);
    culverts_[cell] = bed;
    Dug(cell);
}

void Flow::Dug(const CellIndex cell) {
    if (Tile* const tile = tiles_[TileOf(cell)].get()) {
        const int i = InTile(Column(cell), Row(cell));
        const float bed = Bed(cell);
        const float surface = tile->bed[i] + tile->depth[i];
        if (owners_[cell] != Nobody) tile->depth[i] = FixedDepth(cell);
        else if (tile->depth[i] > WetDepth) tile->depth[i] = std::max(0.0f, surface - bed);
        tile->bed[i] = bed;
    }
    WakeAround(cell);
    changed_[TileOf(cell)] = 1;
}

void Flow::SetSource(const std::uint32_t id, const std::vector<CellIndex>& cells, const float flow) {
    // Imported sources may cover thousands of individual grid points.
    // Maintain id order so each new one need not search all earlier ones.
    const auto found = std::lower_bound(sources_.begin(), sources_.end(), id,
        [](const Source& source, std::uint32_t value) { return source.id < value; });
    const bool present = found != sources_.end() && found->id == id;
    if (flow <= 0.0f || cells.empty()) {
        if (!present) return;
        for (const CellIndex cell : found->cells) WakeAround(cell);
        sources_.erase(found);
        return;
    }
    Source& source = present ? *found : *sources_.emplace(found);
    source = {id, flow * StepSeconds / (CellArea * static_cast<float>(cells.size())), cells};
    for (const CellIndex cell : cells) {
        Need(TileOf(cell));
        WakeAround(cell);
    }
}

void Flow::SetWater(const CellIndex cell, const float depth, const float flowX, const float flowZ) {
    const int index = TileOf(cell);
    Tile& tile = Need(index);
    const int i = InTile(Column(cell), Row(cell));
    if (owners_[cell] == Nobody) tile.depth[i] = tile.seen[i] = depth;
    tile.flowX[i] = tile.meanX[i] = flowX;
    tile.flowZ[i] = tile.meanZ[i] = flowZ;
    tile.wet = true;
    changed_[index] = 1;
}

// ---- Working ----

void Flow::SetHelpers(const int count) { helpers_ = count > 0 ? std::make_unique<Helpers>(count) : nullptr; }

void Flow::Flows(const int index) {
    Tile& tile = *tiles_[index];
    const Tile* const east = index % Tiles + 1 < Tiles ? tiles_[index + 1].get() : nullptr;
    const Tile* const south = index + Tiles < TileCount ? tiles_[index + Tiles].get() : nullptr;
    kernel::FlowInput in;
    constexpr float Rock = 1.0e6f;            // no tile there: nothing flows
    for (int row = 0; row < Side; ++row) {
        const int from = row * Side, to = row * Stride;
        std::memcpy(in.bed + to, tile.bed + from, sizeof(float) * Side);
        std::memcpy(in.depth + to, tile.depth + from, sizeof(float) * Side);
        in.bed[to + Side] = east ? east->bed[from] : Rock;
        in.depth[to + Side] = east ? east->depth[from] : 0.0f;
        std::memcpy(in.oldX + to + 1, tile.flowX + from, sizeof(float) * Side);
        in.oldX[to] = in.oldX[to + 1];        // the faces beside, in another tile, may just be worked on by another thread
        in.oldX[to + Side + 1] = in.oldX[to + Side];
        std::memcpy(in.oldZ + from + Side, tile.flowZ + from, sizeof(float) * Side);
    }
    std::memcpy(in.oldZ, tile.flowZ, sizeof(float) * Side);
    std::memcpy(in.oldZ + (Side + 1) * Side, tile.flowZ + (Side - 1) * Side, sizeof(float) * Side);
    for (int column = 0; column < Side; ++column) {
        in.bed[Side * Stride + column] = south ? south->bed[column] : Rock;
        in.depth[Side * Stride + column] = south ? south->depth[column] : 0.0f;
    }
    TheKernel().flows(in, Rule, tile.flowX, tile.flowZ, tile.meanX, tile.meanZ);
    if (!Owned(index)) return;
    // Nothing flows between two cells of the outside or of a lake: their height is given.
    const int left = index % Tiles * TileCells, top = index / Tiles * TileCells;
    for (int i = 0; i < TileArea; ++i) {
        const int column = left + i % TileCells, row = top + i / TileCells;
        if (owners_[At(column, row)] == Nobody) continue;
        if (column + 1 < Cells && owners_[At(column + 1, row)] != Nobody) tile.flowX[i] = 0.0f;
        if (row + 1 < Cells && owners_[At(column, row + 1)] != Nobody) tile.flowZ[i] = 0.0f;
    }
}

void Flow::Depths(const int index) {
    Tile& tile = *tiles_[index];
    const Tile* const west = index % Tiles > 0 ? tiles_[index - 1].get() : nullptr;
    const Tile* const north = index >= Tiles ? tiles_[index - Tiles].get() : nullptr;
    alignas(32) float westX[Side]{};
    alignas(32) float northZ[Side]{};
    if (west)
        for (int row = 0; row < Side; ++row) westX[row] = west->flowX[row * Side + Side - 1];
    if (north) std::memcpy(northZ, north->flowZ + (Side - 1) * Side, sizeof northZ);
    if (!Owned(index)) return TheKernel().depths(tile.flowX, tile.flowZ, westX, northZ, Rule.depthStep, tile.depth);

    float before[TileArea];
    std::memcpy(before, tile.depth, sizeof before);
    TheKernel().depths(tile.flowX, tile.flowZ, westX, northZ, Rule.depthStep, tile.depth);
    const int left = index % Tiles * TileCells, top = index / Tiles * TileCells;
    for (int i = 0; i < TileArea; ++i)
        if (owners_[At(left + i % TileCells, top + i / TileCells)] != Nobody) tile.depth[i] = before[i];
}

void Flow::Step() {
    if (stepsSinceLook_ == 0) Look();
    stepsSinceLook_ = (stepsSinceLook_ + 1) % StepsPerLook;
    const int count = static_cast<int>(working_.size());
    const std::function<void(int)> flows = [this](const int i) { Flows(working_[i]); };
    const std::function<void(int)> depths = [this](const int i) { Depths(working_[i]); };
    if (helpers_) {
        helpers_->Run(count, flows);
        helpers_->Run(count, depths);
    } else {
        for (int i = 0; i < count; ++i) Flows(working_[i]);
        for (int i = 0; i < count; ++i) Depths(working_[i]);
    }
    // A source in a sleeping tile gives nothing: what it gives runs off through the flows that stay as they are.
    for (const Source& source : sources_)
        for (const CellIndex cell : source.cells) {
            Tile& tile = *tiles_[TileOf(cell)];
            if (tile.working && owners_[cell] == Nobody) tile.depth[InTile(Column(cell), Row(cell))] += source.depthPerStep;
        }
}

// Which tiles work until the next look: those in which something changed lately, and their neighbours. A tile that is only a neighbour goes back to
// sleep unless its own water starts to change.
void Flow::Look() {
    std::vector<int> busy;
    for (const int index : working_) {
        Tile& tile = *tiles_[index];
        tile.working = false;
        float change = 0.0f, deepest = 0.0f;
        for (int i = 0; i < TileArea; ++i) {
            change = std::max(change, std::fabs(tile.depth[i] - tile.seen[i]));
            deepest = std::max(deepest, tile.depth[i]);
        }
        tile.wet = deepest > WetDepth;
        if (change > (tile.quiet < QuietLooks ? ChangeDepth : WakeDepth)) {
            std::memcpy(tile.seen, tile.depth, sizeof tile.seen);
            tile.quiet = 0;
            changed_[index] = 1;
        } else if (tile.quiet < QuietLooks) {
            ++tile.quiet;
        }
        if (tile.quiet < QuietLooks) busy.push_back(index);
    }
    working_.clear();
    const auto work = [this](const int index) {
        Tile& tile = Need(index);
        if (tile.working || AllOwned(index)) return;
        tile.working = true;
        working_.push_back(index);
    };
    for (const int index : busy) {
        work(index);
        if (!tiles_[index]->wet) continue;
        const int column = index % Tiles, row = index / Tiles;
        if (column > 0) work(index - 1);
        if (column + 1 < Tiles) work(index + 1);
        if (row > 0) work(index - Tiles);
        if (row + 1 < Tiles) work(index + Tiles);
    }
}

double Flow::Inflow(const Owner owner, const std::vector<int>& tiles) const {
    double sum = 0.0;                         // m2/s through faces of one cell wide
    for (const int index : tiles) {
        const int across = index % Tiles, down = index / Tiles;
        if (AllOwned(index) && (across == 0 || AllOwned(index - 1)) && (across + 1 == Tiles || AllOwned(index + 1)) &&
            (down == 0 || AllOwned(index - Tiles)) && (down + 1 == Tiles || AllOwned(index + Tiles))) continue;   // far from any shore
        const int left = across * TileCells, top = down * TileCells;
        for (int i = 0; i < TileArea; ++i) {
            const int column = left + i % TileCells, row = top + i / TileCells;
            const CellIndex cell = At(column, row);
            if (owners_[cell] != owner) continue;
            if (column > 0 && owners_[cell - 1] == Nobody) sum += FlowEast(cell - 1);
            if (column + 1 < Cells && owners_[cell + 1] == Nobody) sum -= FlowEast(cell);
            if (row > 0 && owners_[cell - Cells] == Nobody) sum += FlowSouth(cell - Cells);
            if (row + 1 < Cells && owners_[cell + Cells] == Nobody) sum -= FlowSouth(cell);
        }
    }
    sum *= CellMetres;
    for (const Source& source : sources_)     // a spring that the lake has drowned
        for (const CellIndex cell : source.cells)
            if (owners_[cell] == owner) sum += static_cast<double>(source.depthPerStep) * CellArea / StepSeconds;
    return sum;
}

std::vector<int> Flow::TakeChanged() {
    std::vector<int> result;
    for (int index = 0; index < TileCount; ++index)
        if (changed_[index]) {
            changed_[index] = 0;
            result.push_back(index);
        }
    return result;
}

}  // namespace world_overhaul::water
