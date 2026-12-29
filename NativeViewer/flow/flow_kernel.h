// The two passes of the water calculation over one tile, on plain arrays. flow_kernel_avx2.cpp and flow_kernel_sse2.cpp hold the same code for
// two kinds of processor; flow.cpp picks one. No header of the standard library here: the AVX2 file is compiled with other settings, and a shared
// inline function from it could end up in the rest of the program.
#pragma once

namespace world_overhaul::water::kernel {

constexpr int Side = 16;                 // cells along a tile
constexpr int Stride = Side + 8;         // of the rows below: one neighbour on each side, and room for a full load behind the last

struct Constants {
    float gravityStep;                   // g * dt / cell
    float frictionStep;                  // g * dt * n * n
    float swingStep;                     // dt / the time in which a swinging flow is braked
    float meanStep;                      // dt / the time over which the mean flow is taken
    float sidePart;                      // of the flows before and after a face in the line, that mixes into its own
    float outflowSpeed;                  // no face may take more than a quarter of the water of a cell in one step
    float waveDepth;                     // deeper water pushes no harder than this, so that the step stays stable
    float leastDepth;                    // thinner water does not flow
    float depthStep;                     // dt / cell
};

// Column 0 and row 0 are the tile's own first cell; index -1 is the neighbour to the west or the north.
struct FlowInput {
    alignas(32) float bed[(Side + 1) * Stride];        // rows 0..16, columns 0..16
    alignas(32) float depth[(Side + 1) * Stride];
    alignas(32) float oldX[Side * Stride];             // columns -1..16, so cell c is at c + 1
    alignas(32) float oldZ[(Side + 2) * Side];         // rows -1..16, so row r is at r + 1
};

// The new flow through the east and the south face of every cell, in m2/s. meanX and meanZ: the mean flow of the last while, which goes on with it.
struct Kernel {
    void (*flows)(const FlowInput& in, const Constants& constants, float* flowX, float* flowZ, float* meanX, float* meanZ);
    // The depth after the step. westX: the flow through the west face of the first column, one per row. northZ: the same for the first row.
    void (*depths)(const float* flowX, const float* flowZ, const float* westX, const float* northZ, float depthStep, float* depth);
};

extern const Kernel Avx2;
extern const Kernel Sse2;

}  // namespace world_overhaul::water::kernel
