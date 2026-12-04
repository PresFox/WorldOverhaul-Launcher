#pragma once

// Shared P1 builder types (P1_CONTRACT.md §3). FROZEN by the architect: change
// only through the integrator. Pure C++20 with no Windows, Host API, native or
// registry headers, so the offline tests link it. Native pointers are borrowed
// game-thread pointers, valid only inside the call that received them.

#include <array>
#include <cmath>
#include <compare>
#include <cstddef>
#include <cstdint>
#include <optional>
#include <span>
#include <string>
#include <utility>
#include <vector>

namespace wo_infrastructure::builder::builder_core {

struct Vec3 {
    float x{};
    float y{};
    float z{};
};

// Native 0x18-byte path record (segment +0x8 vector, stride 0x18): position,
// horizontal lateral unit vector (+0xC/+0x10), cumulative distance (+0x14,
// written by the generator). R1, R13, §3.10.4.
struct NativeSample {
    float x{};
    float y{};
    float z{};
    float lateralX{};
    float lateralZ{};
    float distance{};
};
static_assert(sizeof(NativeSample) == 0x18);

// manager:main:sub, the registry identity (wo_infrastructure::registry::InfrastructureIdentity).
struct PieceIdentity {
    std::int32_t manager{};
    std::int32_t main{};
    std::int32_t sub{};
    auto operator<=>(const PieceIdentity&) const = default;
};

enum class EndKind : std::uint8_t {
    Free,      // a new end point at `position`
    Endpoint,  // an existing published end point, shared (case 2)
    Split,     // native sample `hostSample` of registry piece `host` becomes the hub (case 3, OD-2)
    Piece,     // P6: the end point pieces[end.piece] of this ChangeSet creates on side end.pieceSide
};

// SEAM_ROUND.md D1-D3: the lane-alignment pick of a seam end (a road continuing a 3-lane end as a 2-lane and a 1-lane
// road). The player rule's snap fills it on an Endpoint end; the end point is J's shared native end point E_J and the
// course starts at the offset origin P.
struct SeamPick final {
    std::uint64_t junction{};                 // JunctionKey of J at pick time
    std::uint32_t arm{UINT32_MAX};            // index of the aligned End arm X in J
    std::uint64_t armRoad{};                  // X's RoadKey (revalidated with arm)
    std::uint8_t armEnd{};                    // X's end at J: 0 A, 1 B
    std::vector<std::pair<std::uint32_t, std::uint32_t>> lanes;  // (X definitionLaneIndex, new definitionLaneIndex), X ascending
    float originOffsetMeters{};               // o: the alignment's offset from O_X along LateralOf(u)
    float endOffsetMeters{};                  // s = PlanDot(P - E_J, LateralOf(u)); |s| <= 0.01 m: no origin
    Vec3 outward{};                           // u, plan unit
    Vec3 origin{};                            // P (= E_J when |s| <= 0.01 m)
};

struct PieceEnd {
    EndKind kind{EndKind::Free};
    Vec3 position{};               // Endpoint: ep+4; Split: the host sample position
    void* endpoint{};              // Endpoint only
    void* host{};                  // Split only
    std::uint32_t hostSample{};    // Split only: 1 <= k <= n-2
    // P5b: a Free end bound to a building connector (E5 connector writes, R3).
    void* building{};                        // borrowed native building
    std::uint32_t connector{UINT32_MAX};     // record index at building+0xA10 (stride 0x60)
    // P6, EndKind::Piece: an earlier piece of the same ChangeSet (index < this one) whose
    // end on that side is Free; positions coincide (x/z 0.01 m, y 0.05 m).
    std::uint32_t piece{UINT32_MAX};
    std::uint8_t pieceSide{};                // 0: A (+0x20), 1: B (+0x28)
    // FIX_ROUND_2.md C1: a Split end the routed player picked on a lane socket: that lane's
    // LaneProfile::definitionLaneIndex on the host's profile. UINT32_MAX: none (the intent's hostLane, else
    // DefaultHostLane, decides as before).
    std::uint32_t lane{UINT32_MAX};
    // SEAM_ROUND.md D1-D3: only on Endpoint ends (end.position = E_J).
    std::optional<SeamPick> seam;
    // T tail (user 2026-10-27): the visible road's origin P for a Split end (the lane dot) or an Endpoint end picked at
    // a hub dot. Absolute; y == E_J.y. end.position stays E_J (the native hub / end point); the span P -> E_J is a hidden
    // native-only stub. nullopt: none. Never together with `seam`. Set only inside snapping::AttachMouth.
    std::optional<Vec3> mouth;
    // The hub dot the player picked on an existing junction (Target::dot of a hub pick); only a candidate: AttachMouth
    // (road and bridge intents) promotes it to `mouth`. nullopt: none. On a footpath card's Endpoint end it is the outermost
    // pedestrian lane dot of a FootpathCrossing hub (FOOTPATH_ROUND A1): the footpath ends there, `lane` is that lane.
    std::optional<Vec3> hubDot;
    // FOOTPATH_ROUND A1: a pedestrian hub-dot pick found the hub end point's native link slot (+0xD0) free at resolve
    // time; only then is the native Endpoint link written.
    bool slotFree{};
};

struct NewPiece {
    PieceIdentity identity{};
    std::vector<NativeSample> samples;  // >= 2, finite; first == a.position, last == b.position
    PieceEnd a{};                       // segment +0x20 side
    PieceEnd b{};                       // segment +0x28 side
    std::int32_t direction{};           // segment +0x1BC (OD-14); 0 in P1
    float width{};                      // registry total width (GetRoadProfile), metres
    float heightOffset{};               // manager +0x24 (0.38 for roads)
    bool steep{};                       // E2 gate, the builder's analogue of manager +0x312 (R13)
    // P8a: arc length (m) from end A / end B within which the validator's road-vs-road
    // probe is skipped: a lane-merge taper lying on its host (managed rule 1).
    std::array<float, 2> contactMeters{};
    // The lane-merge host of end A / end B (borrowed native segment; nullptr: none). Past contactMeters the
    // road-vs-road probe exempts the samples that hit only that host, up to the first that does not (live J9).
    std::array<void*, 2> contactHosts{};
};

struct SplitOp {
    void* host{};                // registry piece; re-found by pointer at E3, never by a cached index
    std::uint32_t sample{};      // k
    void* endpoint{};   // EDIT_HOOKS_ROUND.md C7: an existing end point the split adopts as its hub (1405446D0's fourth
                        // argument); nullptr: native allocates one
    std::uint8_t edge{};   // SEAM_ROUND.md D4: 0 none (E0: 1 <= k <= n-2); 1 A (k == 0); 2 B (k == n-1). The seam re-home
                           // only; edge ops need >= 2 interior samples; the player never gets one
};

// P6: an existing registry piece, or the half that splits[split] of the same ChangeSet allocates.
struct PieceRef {
    void* segment{};                         // nullptr: the half of splits[split]
    std::uint32_t split{UINT32_MAX};
};
// P6, E10a: definition change of one piece (convert or upgrade; R15).
struct ConvertOp {
    PieceRef piece;
    PieceIdentity identity{};                // new manager:main:sub; manager unchanged
};
// P6, E12a: removal inside the transaction (range and crossing delete).
struct RemoveOp {
    PieceRef piece;
    bool immediate{};                        // 1405434C0 forceImmediate
};

// P7 (E10, OD-3b ii): one end of pieces[piece] linked to the ROAD manager by the
// reciprocal +0xD0. The footpath side is the piece's own end (Free or Endpoint in
// `manager`); the road side is an existing road end point, or the hub of a split of
// a road registry piece (split in roadManager, E3).
struct RoadLink {
    std::uint32_t piece{};            // index into ChangeSet::pieces
    std::uint8_t side{};              // 0: a (+0x20), 1: b (+0x28)
    void* roadManager{};
    EndKind kind{EndKind::Endpoint};  // Endpoint or Split
    void* roadEndpoint{};             // Endpoint: its +0xD0 must be null
    void* roadHost{};                 // Split: road registry piece
    std::uint32_t roadSample{};       // Split: 1 <= k <= n-2 of roadHost's +0x8
};

struct ChangeSet {
    void* manager{};
    std::int32_t managerType{};
    std::vector<SplitOp> splits;    // any order; the emitter runs them in descending k per host
    std::vector<NewPiece> pieces;
    std::string gesture;            // the script line, for log lines only
    std::vector<ConvertOp> conversions;      // P6, applied in this order
    std::vector<RemoveOp> removals;          // P6, applied in this order
    std::vector<RoadLink> links;    // P7: footpath ChangeSets only; at most one per piece end
};

// A builder refusal. `reason` is a static token (P1_CONTRACT.md §6); the
// native class and message id are -1 when no native rule corresponds.
// `detail` is a short value the panel words into the token's text (rail_connection_type: the connection type names);
// empty for most refusals, cut to fit.
struct Refusal {
    const char* reason{"internal"};
    std::int32_t nativeClass{-1};
    std::int32_t text{-1};
    std::array<char, 48> detail{};
};

struct PricePhase {
    std::int32_t nativeType{-1};
    std::array<std::int32_t, 3> visualChannels{-1, -1, -1};
    std::vector<std::pair<std::wstring, float>> resources;  // registry internal name, final amount
};

// The registry-recipe price (OD-37). The same quote fills the site (OD-38),
// so preview equals site by construction; `totals` are the three floats the
// site stores at +0x628..+0x630 (R58, defined in sites.cpp).
struct PriceQuote {
    std::vector<PricePhase> phases;
    std::array<float, 3> totals{};
    float totalWork{};
};

// The one length rule shared by the generator (+0x118 and +0x11C) and the
// price (ConstructionMetrics::segmentLength). Sum of 3D sample distances.
// If L-G1 shows a native difference, the integrator corrects it here only.
[[nodiscard]] inline float PieceLength(std::span<const NativeSample> samples) noexcept {
    float length{};
    for (std::size_t i = 1; i < samples.size(); ++i) {
        const float dx = samples[i].x - samples[i - 1].x;
        const float dy = samples[i].y - samples[i - 1].y;
        const float dz = samples[i].z - samples[i - 1].z;
        length += std::sqrt(dx * dx + dy * dy + dz * dz);
    }
    return length;
}

}  // namespace wo_infrastructure::builder::builder_core
