// From miningOverhaul 4d7898c, grid.h. Scenes share a tile count, not a physical size.
#pragma once

#include "../flow_settings.h"
#include <cstdint>

namespace world_overhaul::water {

constexpr int Cells = native_viewer::flow_cells;
constexpr int CellCount = Cells * Cells;
constexpr int TileCells = 16;
static_assert(Cells % TileCells == 0);
constexpr int Tiles = Cells / TileCells;
constexpr int TileCount = Tiles * Tiles;
constexpr int TileArea = TileCells * TileCells;

using CellIndex = std::uint32_t;

inline int Column(const CellIndex cell) { return static_cast<int>(cell % Cells); }
inline int Row(const CellIndex cell) { return static_cast<int>(cell / Cells); }
inline CellIndex At(const int column, const int row) { return static_cast<CellIndex>(row * Cells + column); }
inline bool Inside(const int column, const int row) { return column >= 0 && row >= 0 && column < Cells && row < Cells; }
inline int TileOf(const int column, const int row) { return row / TileCells * Tiles + column / TileCells; }
inline int TileOf(const CellIndex cell) { return TileOf(Column(cell), Row(cell)); }
inline int InTile(const int column, const int row) { return row % TileCells * TileCells + column % TileCells; }

} // namespace world_overhaul::water
