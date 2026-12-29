// The solver, flow_kernel.* and helpers.h come from miningOverhaul 1402e4d.
// The viewer keeps each scene's grid spacing, time step and kernel constants in its own Flow.
//
// It keeps tiles only where there is water, and works only on tiles in which something changes and the ones beside them. A river that runs as it
// always runs costs nothing. A cell belongs to somebody: nobody (the water is worked out), the outside (the sea and the edge of the map, which take
// and give at a fixed height), or a lake behind a dam, whose level basin.h and lakes.h work out, because a whole lake has one level.
//
// Everything here belongs to the thread that calls it. Helpers only work inside Step.
#pragma once

#include "grid.h"
#include "flow_kernel.h"

#include <array>
#include <cstddef>
#include <memory>
#include <vector>

namespace world_overhaul::water {

// A 256-square crop can cross a river anywhere on its four sides. Hold each
// wet perimeter cell at its own imported surface, even on a sloping reach.
using Owner = std::uint16_t;
constexpr Owner Nobody = 0;
constexpr Owner Outside = 1;
constexpr Owner DryEdge = 2;
constexpr Owner FirstRiverEdge = 3;
constexpr int MostOwners = FirstRiverEdge + 4 * (Cells - 1);

constexpr int StepsPerLook = 16;              // how often the tiles are looked over: which work, which sleep

struct Tile {
    alignas(32) float bed[TileArea];
    float depth[TileArea];
    float flowX[TileArea];                    // m2/s through the east face
    float flowZ[TileArea];                    // through the south face
    float meanX[TileArea];                    // the mean of flowX over the last while
    float meanZ[TileArea];
    float seen[TileArea];                     // the depth when it last counted as changed
    int quiet = 0;                            // looks since then
    bool working = false;
    bool wet = false;                         // at the last look
};

class Helpers;

class Flow {
public:
    explicit Flow(float cellMetres);
    ~Flow();
    Flow(const Flow&) = delete;
    Flow& operator=(const Flow&) = delete;

    const float CellMetres;
    const float CellArea;
    const float StepSeconds;

    // An empty map: dry everywhere. ground: Cells * Cells heights, which the caller keeps and changes only through Dug.
    void Reset(const float* ground);

    // ---- What the map and the player give ----
    // These cells get an owner, whose water stands at this level. Answers the water that nobody had there, m3.
    double SetOwner(const CellIndex* cells, std::size_t count, Owner owner, double level);
    void SetLevel(Owner owner, float level, const std::vector<int>& tiles);   // the lake stands at a new height; tiles: where it has cells
    void Free(CellIndex cell, float depth);                    // back to nobody, with this much water
    void SetWall(CellIndex cell, float top);                   // a dam or a closed gate stands here
    void ClearWall(CellIndex cell);
    void SetCulvert(CellIndex cell, float bed);                // the water runs under the ground here; after Reset, before any water
    void Dug(CellIndex cell);                                  // the ground here is new; the water keeps its surface where it can
    void SetSource(std::uint32_t id, const std::vector<CellIndex>& cells, float flow);   // m3/s, over all cells; 0 takes the source away
    void SetWater(CellIndex cell, float depth, float flowX, float flowZ);                // what a map or a save brings

    // ---- Working ----
    void SetHelpers(int count);
    void Step();                                               // StepSeconds of water time
    bool Asleep() const { return working_.empty(); }
    std::size_t WorkingTiles() const { return working_.size(); }
    void WakeAll();
    double Inflow(Owner owner, const std::vector<int>& tiles) const;   // m3/s that runs into this owner's cells, less what runs out of them

    // ---- Reading ----
    float Ground(const CellIndex cell) const { return ground_[cell]; }
    float Bed(CellIndex cell) const;                           // the ground, or the wall on it, or the culvert under it
    Owner OwnerOf(const CellIndex cell) const { return owners_[cell]; }
    double LevelOf(const Owner owner) const { return levels_[owner]; }
    float Depth(CellIndex cell) const;
    float FlowEast(CellIndex cell) const;
    float FlowSouth(CellIndex cell) const;
    const Tile* TileAt(const int tile) const { return tiles_[tile].get(); }
    // Tiles whose water changed since the last call by more than a hand sees.
    std::vector<int> TakeChanged();
    bool Walled(const CellIndex cell) const { return !walls_.empty() && walls_[cell] > NoWall; }

private:
    const int QuietLooks;
    const kernel::Constants Rule;
    static constexpr float NoWall = -10000.0f;
    static constexpr float NoCulvert = 10000.0f;
    struct Source {
        std::uint32_t id;
        float depthPerStep;
        std::vector<CellIndex> cells;
    };
    Tile& Need(int tile);                                      // makes it when it is not there
    void Wake(int tile);
    void WakeAround(CellIndex cell);
    void Look();
    void Flows(int tile);
    void Depths(int tile);
    bool Owned(const int tile) const { return ownedCells_[tile] > 0; }
    bool AllOwned(const int tile) const { return ownedCells_[tile] == TileArea; }

    const float* ground_ = nullptr;
    std::vector<std::unique_ptr<Tile>> tiles_;
    std::vector<Owner> owners_;
    std::vector<std::uint16_t> ownedCells_;                    // per tile
    std::vector<float> walls_;                                 // empty until the first wall
    std::vector<float> culverts_;                              // their beds, elsewhere NoCulvert; empty until the first one
    std::vector<int> working_;
    std::vector<Source> sources_;
    std::vector<std::uint8_t> changed_;
    // Keep bed + imported depth exact. Rounding the sum to float can move
    // a perimeter cell across the 5 cm visibility threshold at frame zero.
    std::array<double, MostOwners> levels_{};
    float FixedDepth(CellIndex cell) const {
        const double depth = levels_[owners_[cell]] - Bed(cell);
        return depth > 0 ? static_cast<float>(depth) : 0.f;
    }
    std::unique_ptr<Helpers> helpers_;
    int stepsSinceLook_ = 0;
};

}  // namespace world_overhaul::water
