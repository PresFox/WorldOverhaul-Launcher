#pragma once
#include "router/traffic/traffic_policy_types.h"
namespace wo_infrastructure::builder::surface_state {
inline traffic::SurfaceState Resolve(bool blueprint, bool completed,
                                     traffic::SurfaceState previous,
                                     bool beganUpgrade = false) noexcept {
  if (blueprint)
    return traffic::SurfaceState::Impassable;
  if (completed)
    return traffic::SurfaceState::Finished;
  if (beganUpgrade || previous == traffic::SurfaceState::Upgrade)
    return traffic::SurfaceState::Upgrade;
  return traffic::SurfaceState::NewConstruction;
}
// Native completion/blueprint truth takes precedence. Only an active
// construction can recover its otherwise absent upgrade provenance.
inline traffic::SurfaceState Restore(traffic::SurfaceState currentNativeDerived,
                                     traffic::SurfaceState saved) noexcept {
  if (currentNativeDerived == traffic::SurfaceState::NewConstruction &&
      saved == traffic::SurfaceState::Upgrade)
    return saved;
  return currentNativeDerived;
}
} // namespace wo_infrastructure::builder::surface_state
