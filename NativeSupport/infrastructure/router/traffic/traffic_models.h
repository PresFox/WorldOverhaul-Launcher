#pragma once

#include <limits>

namespace wo_infrastructure::traffic {

struct DriverParameters {
  bool operator==(const DriverParameters&) const = default;
  double desiredSpeed{13.8888889}; // metres/second
  double acceleration{1.4};
  double comfortableBraking{2.0};
  double emergencyBraking{8.0};
  double timeHeadway{1.5};
  double minimumGap{2.0};
  double politeness{0.3};
  double safeLaneChangeBraking{4.0};
  double laneChangeThreshold{0.2};
  // Traffic drives on the right: a discretionary MOBIL change toward the right
  // gains this incentive and one toward the left loses it ($KEEP_RIGHT_BIAS).
  double keepRightBias{0.3};
  // A lane preference move (keep-right, not overtaking) needs the target lane
  // free ahead by max(DISTANCE, minimumGap + HEADWAY x own speed) and behind by
  // the same headway on the follower's speed, and must not slow the actor:
  // nobody brakes for an optional change ($KEEP_RIGHT_CLEAR_*).
  double keepRightClearDistance{40.0};
  double keepRightClearHeadway{4.0};
  double laneChangeSeconds{3.0};
  double laneChangeCooldown{4.0};
  // Overtaking: a same-lane leader slower than overtakeSlowRatio x the
  // follower's own target speed for overtakeDelaySeconds lets the follower
  // look for a free same-direction lane. Pulling out (any discretionary change)
  // needs bumper gaps of at least overtakeMinimumGap + headway x speed in the
  // target lane: ahead by the actor's own speed, behind by the approaching
  // follower's speed plus its closing-speed stopping distance.
  double overtakeSlowRatio{0.5};
  double overtakeDelaySeconds{3.0};
  double overtakeMinimumGap{2.0};
  double overtakeFrontHeadway{1.0};
  double overtakeRearHeadway{1.8};
};

struct Leader {
  double gap{std::numeric_limits<double>::infinity()}; // bumper clearance
  double speed{};
};

struct MotionStep {
  double distance{}, speed{};
};

[[nodiscard]] bool Valid(const DriverParameters &) noexcept;
// Treiber's IDM, with a finite physical braking limit and no reverse velocity.
[[nodiscard]] double IdmAcceleration(const DriverParameters &, double speed,
                                     double speedLimit,
                                     Leader leader = {},
                                     double physicalAcceleration = std::numeric_limits<double>::infinity(),
                                     double physicalBraking = std::numeric_limits<double>::infinity()) noexcept;
[[nodiscard]] MotionStep Integrate(double speed, double acceleration,
                                   double seconds) noexcept;

struct LaneChangeEvaluation {
  double ownBefore{}, ownAfter{};
  double oldFollowerBefore{}, oldFollowerAfter{};
  double newFollowerBefore{}, newFollowerAfter{};
  double frontGap{}, rearGap{};
  double routeBias{};
  bool towardLeft{}, permitted{}, corridorClear{};
  // Negative defaults retain the caller's legacy homogeneous-driver limits.
  double newFollowerSafeBraking{-1}, newFollowerMinimumGap{-1};
};
struct LaneChangeDecision {
  bool safe{}, worthwhile{};
  double incentive{};
};
// Full MOBIL includes the acceleration change of both affected followers.
[[nodiscard]] LaneChangeDecision Mobil(const DriverParameters &,
                                       const LaneChangeEvaluation &) noexcept;

} // namespace wo_infrastructure::traffic
