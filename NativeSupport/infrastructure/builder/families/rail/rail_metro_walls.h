#pragma once

// F6b worker M (F6B_CONTRACT.md §3a): the two metro wall blocks of 140552090
// GenerateInfrastructureSegmentGeometry that F6a left unported, for the managed rail generator.
// Ported from the disassembly of SOVIET64.exe SHA-256 296644a9...6841b8 (the decompile loses the
// scalar of every C3DVECTOR3::operator* and the loop step, so the instructions are the reference);
// G lines are functions/infrastructure/140552090_GenerateInfrastructureSegmentGeometry.c.
//
//   Block 1, "walls":  G:4188-4632 (14055799E..140558B34). Gate: segment family (+0x12C) == 1, a ground
//                      form and the metro flag (seg+0x128; RB: the registry placement mode METRO, no
//                      longer `main == 4`). Two passes (pass 0 and pass 2 of a step-2 counter; the
//                      parity branch G:4407-4487 tests `pass & 1` and is dead in native, so it is not
//                      ported), one wall of two quads on each side of the track: n + 1 rings x 12
//                      vertices per pass into seg+0x278, 6 + 6 vertices per ring (quad A with tangent
//                      (0,-1,0), quad B with (0,1,0)).
//   Block 2, "strips": G:4633-4965 (140558B3B..140559979). Gate: family == 1 and seg+0x128 != 0 (RB: the
//                      flag is Facts::metro of the definition, written by the emitter).
//                      Three strips per ring (k = 0, 1, 2) on one side, 6 vertices each: n + 1 rings x
//                      18 vertices into seg+0x290, or into seg+0x278 for a tunnel form (G:4936-4953).
//   Partner list:      G:4966-4978 (140559979..1405599DA). Both blocks record, once per segment and in
//                      first-seen order, every partner 140573CD0 reported as overlapping; native then
//                      regenerates them last to first (see PartnerRegeneration below).
//
// Forms (who writes what, so the generators never write the same piece; RB: the registry form of the definition,
// supplied by the generator, never the main type):
//   ground form               AppendMetroWalls: a piece with the metro flag gets block 1 and block 2 (+0x290);
//                             without the flag nothing is written (true, nothing written).
//   bridge form               AppendMetroStrip: block 2 into +0x290 when the metro flag is set. Block 1 never applies.
//   tunnel form               AppendMetroStrip: block 2 into +0x278, the deck strip of F6b-B's tunnel.
//   Both entries return true with nothing written for every other family.
//
// RB: every number of the blocks comes from the class (`RailClassDefinition::metroGeometry`: wall offset, wall height,
// wall vertical offset, strip lower / upper height, strip inner / outer offset) and the builder constants
// (METRO_STRIP_TEXTURE_U_MID, METRO_CROSSING_WINDOW), gathered in `Shape`.
//
// Where the call goes (the M21 integrator): in rail_generator.cpp GenerateBody, immediately AFTER
// g.crossings (140548B80, G:4182-4185: the blocks read the crossing list it rebuilds) and BEFORE
// LoadSamples / MetroHolders, replacing the "NOT PORTED" note, inside the same guarded frame:
//     metro_walls::MetroWallCounts walls{};
//     if (!metro_walls::AppendMetroWalls(MetroNatives(), p.mgr, p.seg, walls, step, reason)) return false;
// (the note currently sits before g.crossings; it moves below it). The partner regeneration follows the
// generation's tail (after RailPartners), see PartnerRegeneration.
//
// Scratch: native skips the partner search when its third argument (`scratch`) is set. The builder's
// generator always passes 0, so the search always runs; no parameter carries it.
//
// The pure half (Env, RunWall, RunStrip, RingAt, GateOf, Cross) has no Windows or native headers and is
// linked into the offline tests; the live half (Natives, AppendMetro*) is rail_metro_walls.cpp and runs
// inside the generator's guarded frame (POD locals, no allocation, no logging, no C++ exception).

#include "builder/core/builder_types.h"
#include "builder/core/registry_authority.h"

#include <array>
#include <cstddef>
#include <cstdint>
#include <optional>

namespace wo_infrastructure::builder::builder_core::family::rail::metro_walls {

using Form = registry_authority::Form;           // Ground, Bridge, Tunnel: the registry form of the definition

inline constexpr std::int32_t RailFamily = 1;    // segment +0x12C

// The numbers of both blocks (POD; the live generator fills it outside its native frame). Native values in
// brackets (.rdata addresses in SOVIET64.exe) are the shipped defaults of the class / the constants.
struct Shape final {
    float wallLateral{};           // class wallOffsetMeters [14090A364] block 1: side offset along the ring perpendicular
    float wallLift{};              // class wallHeightMeters [14090A280] block 1: the upper vertices sit this above
    float wallDrop{};              // class wallVerticalOffsetMeters [14090B2D0] block 1: every vertex is then moved by this
    float stripLow{};              // class stripLowerHeightMeters [140909CFC] block 2: lift of k = 0 and 1
    float stripHigh{};             // class stripUpperHeightMeters [140909D94] block 2: lift of k = 2 and of the upper vertices
    float stripOuter{};            // class stripOuterOffsetMeters [14090A268] block 2: outer lateral
    float stripInner{};            // class stripInnerOffsetMeters [14090A180] block 2: inner lateral
    float uHalf{};                 // METRO_STRIP_TEXTURE_U_MID: block 2 u of the middle edge
    std::int32_t crossingWindow{}; // METRO_CROSSING_WINDOW: the 140573CD0 sample window before the first / after the last
};
// `shape` from a rail class and the constants. nullopt: a value that is not finite, or a window below 0 (the caller
// refuses; the constants it reads are reported by the constants reporter).
[[nodiscard]] std::optional<Shape> ShapeOf(float wallOffset, float wallHeight, float wallVerticalOffset,
    float stripLowerHeight, float stripUpperHeight, float stripInnerOffset, float stripOuterOffset,
    const char* site) noexcept;

inline constexpr std::size_t MaximumPartners = 256;
inline constexpr std::size_t MaximumCrossings = 256;
inline constexpr std::int64_t MaximumSamples = 1 << 20;

enum class Stream : std::uint8_t { Deck, Strip };   // seg+0x278, seg+0x290
inline constexpr std::size_t DeckOffset = 0x278;
inline constexpr std::size_t StripOffset = 0x290;

// One native vertex (0x30 bytes: position, normal, tangent, u, v, w); the layout of
// b_native::Vertex, which is what 140575720 AppendVertex takes.
struct Vertex final {
    Vec3 position;
    Vec3 normal;
    Vec3 tangent;
    float u;
    float v;
    float w;
};
static_assert(sizeof(Vertex) == 0x30);

// ---- gate -------------------------------------------------------------------------------------

struct Gate final {
    bool block1{};                  // walls: family 1, a ground form and the metro flag
    bool block2{};                  // strips: family 1 and the metro flag
    Stream block2Stream{Stream::Strip};   // a tunnel form writes the deck stream
};
[[nodiscard]] Gate GateOf(std::int32_t family, Form form, bool metroFlag) noexcept;

// ---- pure core (rail_metro_walls_core.cpp) ---------------------------------------------------

// A crossing record of the segment (+0xA0, stride 0x18) reduced to what the blocks read.
struct Crossing final {
    void* partner{};
    std::int32_t first{};           // record +0xC - 8, argument 5 of 140573CD0
    std::int32_t last{};            // record +0x10 + 8, argument 6
    bool wallPartner{};             // block 1: partner is a ground metro piece (registry form + metro) and != this segment
    bool stripPartner{};            // block 2: partner +0x128 != 0 and partner != this segment
};

// Everything the blocks read. `samples` are the segment's samples after the rings, `start` / `end`
// the positions of its two end points. `crossings` is in record order (the blocks walk it last to
// first). `normalize` is C3DVec3Normalize; `crossingFix` is 140573CD0; `emit` is 140575720.
struct Env final {
    const NativeSample* samples{};
    std::int32_t count{};
    Vec3 start{};
    Vec3 end{};
    const Crossing* crossings{};
    std::int32_t crossingCount{};
    Shape shape{};                  // the class metro geometry and the constants
    bool searchPartners{true};      // native: not `scratch`
    void* context{};
    Vec3 (*normalize)(void* context, const Vec3& value){};
    std::int32_t (*crossingFix)(void* context, void* partner, const Vec3& from, const Vec3& to, Vec3& out,
        std::int32_t first, std::int32_t last){};
    void (*emit)(void* context, Stream stream, const Vertex& vertex){};
};

// What a call wrote and the partners to regenerate.
struct MetroWallCounts final {
    std::uint32_t block1Vertices{};          // appended to seg+0x278
    std::uint32_t block2Vertices{};          // appended to `block2Stream`
    Stream block2Stream{Stream::Strip};
    std::uint32_t partnerCount{};
    std::array<void*, MaximumPartners> partners{};   // first-seen order, no duplicates
};

// The ring points of ring `ring` (-1..count-1): the current and the next point, the raw direction
// next - cur and the raw direction after it (the next point's own direction; the same as the first
// at the last ring and where the sample after next does not exist). G:4207-4317 / G:4650-4740.
struct RingSpan final {
    Vec3 cur;
    Vec3 next;
    Vec3 direction;
    Vec3 following;
};
[[nodiscard]] RingSpan RingAt(const Env& env, std::int32_t ring) noexcept;

// C3DVec3Cross(a, b) = a x b, every input read before any output is written (as tunnel_block).
[[nodiscard]] Vec3 Cross(const Vec3& a, const Vec3& b) noexcept;

// Block 1 / block 2 over a whole segment. False only when the partner list overflows
// (MaximumPartners); the caller then clears the segment. Nothing is emitted for count <= 0.
[[nodiscard]] bool RunWall(const Env& env, MetroWallCounts& counts) noexcept;
[[nodiscard]] bool RunStrip(const Env& env, Stream stream, MetroWallCounts& counts) noexcept;

// ---- live half (rail_metro_walls.cpp) ---------------------------------------------------------

using NormalizeFn = Vec3*(__fastcall*)(Vec3* out, const Vec3* in);                 // C3DVec3Normalize
using AppendVertexFn = void(__fastcall*)(void* vector, const Vertex* vertex);       // 140575720
using CrossingFixFn = std::int32_t(__fastcall*)(void* partner, const Vec3* from, const Vec3* to, Vec3* out,
    std::int32_t first, std::int32_t last);                                          // 140573CD0

// The generator's resolved targets (rail_generator.cpp's `g`: normalize, appendVertex, cast to these
// types) plus the one new signature (rail_metro_targets.h, resolved in ConfigureGenerator).
struct Natives final {
    NormalizeFn normalize{};
    AppendVertexFn appendVertex{};
    CrossingFixFn crossingFix{};
};
[[nodiscard]] bool Usable(const Natives& natives) noexcept;

// Block 1 and block 2 of a ground-form rail segment: the vertices go to seg+0x278 / +0x290 in
// native order. True with nothing written for a segment neither block admits (no metro flag). False: `reason` is
// not_configured, segment_layout or crossing_layout, `step` the native call or block running.
// `counts.partners` is the list native regenerates (PartnerRegeneration). The wall partners are classified by their
// registry definition (FactsOf: a ground metro piece); that is a noexcept registry copy without a native call.
[[nodiscard]] bool AppendMetroWalls(const Natives& natives, const Shape& shape, std::byte* manager, std::byte* segment,
    MetroWallCounts& counts, const char*& step, const char*& reason) noexcept;

// Block 2 only, for a bridge-form or tunnel-form segment with the metro flag (`form` selects the stream): F6b-B's
// generator calls it for those definitions. Same contract as AppendMetroWalls.
[[nodiscard]] bool AppendMetroStrip(const Natives& natives, const Shape& shape, Form form, std::byte* manager,
    std::byte* segment, MetroWallCounts& counts, const char*& step, const char*& reason) noexcept;

// PartnerRegeneration (G:4966-4978, 1405599C8): when the generation's `guard` argument is null and
// `scratch` is 0, native calls 140552090(manager, partner, 0, refreshNeighbours, this segment) for
// each list entry from the last to the first, right after block 2 and before the tube, lamps and
// upload. The managed generator does it once per call after its tail (the partners only read this
// segment's final samples and end points, not its vertices): for each entry in reverse,
//   registry piece (pieces::Classify == Piece): generator::GenerateRegistryPiece{manager, partner,
//     refreshNeighbours = the request's value, guard = this segment, caller = the request's};
//   otherwise the native entry g.generate(manager, partner, 0, refreshNeighbours, this segment).
// With a non-null guard (the call is itself a partner regeneration) the list is ignored.

}  // namespace wo_infrastructure::builder::builder_core::family::rail::metro_walls
