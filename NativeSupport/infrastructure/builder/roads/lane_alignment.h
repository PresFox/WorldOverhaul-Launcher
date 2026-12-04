#pragma once
// SEAM_ROUND.md D1 (lane-count seams): which lanes of an existing road end a new road can continue, and where the new
// road's origin then lies. Pure and dependency-free (network_model.h and builder_types.h only), so the player-rule snap
// (core/snapping.cpp), the target model and the offline tests share one rule. Nothing here is stored (one source of
// truth, FIX_ROUND_2.md rules).
//
// Port of old:lane_attachment_selector.cpp:400-490 (BuildAlignmentStrips, FindEndpointAlignments). Differences from the
// stable code, all by the experimental data model: strips come from the registry RoadProfile (centreOffsetMeters,
// widthMeters) instead of an accumulated layout; the lane id is the definitionLaneIndex; the tram/trolleybus flags of the
// stable AlignmentStrip are not carried (requireSameProfile compares vehicle sets and widths only); and the frame is the
// seam's outward unit u (below), not "selected side", so one signed centre serves both ends.

#include "builder/core/builder_types.h"
#include "builder/roads/network_model.h"

#include <cstdint>
#include <span>
#include <vector>

namespace wo_infrastructure::builder::road_builder::lane_alignment {

struct Strip final {
    bool divider{};
    std::uint32_t lane{};   // definitionLaneIndex
    float centre{};         // along LateralOf(u), metres
    float width{};
};
struct Alignment final {
    std::vector<std::uint32_t> existingLanes, newLanes;   // pairwise, ascending in the strip order
    float originOffsetMeters{};                           // o: the new road's centre minus the existing one's
};

// Vehicle and Divider lanes in the outward frame u of the seam: centre = sign * centreOffsetMeters, sign = -1 for an
// existing road meeting J at its A end, +1 at B; for the new road +1 when its seam end is A, -1 when B. Ascending.
// Empty when any value is not finite or a width <= 0.
[[nodiscard]] std::vector<Strip> EndStrips(const RoadProfile& profile, float sign);
// F10 verbatim; requireSameProfile: full overlap of both vehicle sets and equal widths (|dw| <= 0.001).
[[nodiscard]] std::vector<Alignment> FindAlignments(const std::vector<Strip>& existing,
    const std::vector<Strip>& selected, const std::vector<std::uint32_t>& unavailable, bool requireSameProfile);
// The lanes of `arm` named by any stored pairing of the junction (ascending, unique): D1 "unavailable".
[[nodiscard]] std::vector<std::uint32_t> BoundLanes(const Junction& junction, std::uint32_t arm);

// ---- the candidates of one junction (D1: dots, picking) ----

// One End arm X of J as the live gather reads it.
struct ArmFrame final {
    std::uint32_t arm{NoArm};
    RoadKey road{NoRoad};
    std::uint8_t end{};                   // X's end at J: 0 A, 1 B
    const RoadProfile* profile{};         // X's registry profile; null skips the arm
    bool sameDefinition{};                // X's definition == the new piece's (requireSameProfile at a DeadEnd)
    builder_core::Vec3 origin{};          // O_X: X's origin at J (E_J, or sample 0 / last for an offset arm)
    builder_core::Vec3 outward{};         // u: plan unit out of J away from X
    float seamOffsetMeters{};             // X's Arm::seamOffsetMeters (HubSideFrames); appended last
};
// SEAM_ROUND R6 (FillSeam): the frames that may offer dots. A DeadEnd: all of them. A ThroughPartition: only the hub-side
// arms. A partner's outward points back into the hub's body, so a dot there would send the new road along the hub; the
// hub-side arms are the ones with seamOffsetMeters == 0 whose outward has a negative plan dot product with an offset
// partner's outward. Without any offset partner (a centred s = 0 partnership) only the junction's through.first arm
// qualifies. Order kept.
[[nodiscard]] std::vector<ArmFrame> HubSideFrames(const Junction& junction, std::span<const ArmFrame> frames);
// One alignment dot: the seam of the new piece with X's lane group, at P.
struct Candidate final {
    std::uint32_t ordinal{};              // index in the arm's FindAlignments result (the deterministic tie order)
    std::uint32_t arm{NoArm};
    RoadKey armRoad{NoRoad};
    std::uint8_t armEnd{};
    Alignment alignment;
    builder_core::Vec3 origin{};          // P = O_X + LateralOf(u) * o, at E_J's height (= E_J when |s| <= 0.01 m)
    builder_core::Vec3 outward{};         // u
    float endOffsetMeters{};              // s = PlanDot(P - E_J, LateralOf(u)); 0 when |s| <= ThroughCoincideMeters
};

// D1. Only for a junction of class DeadEnd or ThroughPartition; empty otherwise (a Through offers no dots, F11). Per arm:
// EndStrips of X (sign by its end) against EndStrips of the new piece (sign +1 for its A end, -1 when `finish`), the
// arm's BoundLanes unavailable, requireSameProfile = arm.sameDefinition at a DeadEnd. At a DeadEnd the one FULL
// alignment of offset 0 (every vehicle lane of both pairs, no origin) is not a dot: it stays today's plain road-end
// target (Default -> Through). Order: arms as given, then FindAlignments order.
[[nodiscard]] std::vector<Candidate> BuildCandidates(const Junction& junction, std::span<const ArmFrame> arms,
    const RoadProfile& own, bool finish, const builder_core::Vec3& endPoint);

}  // namespace wo_infrastructure::builder::road_builder::lane_alignment
