#pragma once

// Managed road builder: the derived road surface (PLAN.md §3.2 "Lane surface
// is derived"; P3_CONTRACT.md §4). Owner: P3 worker A.
//
// surface = f(native +0x140 planned, +0x141 completed, upgradeInProgress,
// state), through the existing rule surface_state::Resolve
// (managed_surface_state.h). The +0x140/+0x141 meaning is a supported
// inference (PLAN §3.2, not re-verified here). Pure, header-only.

#include "builder/network/managed_surface_state.h"
#include "builder/roads/network_model.h"
#include "router/traffic/traffic_policy_types.h"

namespace wo_infrastructure::builder::road_builder {

// PendingDemolition -> Demolishing; otherwise planned -> Impassable,
// completed -> Finished, upgradeInProgress -> Upgrade, else NewConstruction.
[[nodiscard]] inline RoadSurface DeriveRoadSurface(const SurfaceInputs inputs, const bool upgradeInProgress,
    const RoadState state) noexcept {
    if (state == RoadState::PendingDemolition) return RoadSurface::Demolishing;
    switch (surface_state::Resolve(inputs.planned, inputs.completed, traffic::SurfaceState::Finished, upgradeInProgress)) {
    case traffic::SurfaceState::Impassable: return RoadSurface::Impassable;
    case traffic::SurfaceState::NewConstruction: return RoadSurface::NewConstruction;
    case traffic::SurfaceState::Upgrade: return RoadSurface::Upgrade;
    case traffic::SurfaceState::Finished: return RoadSurface::Finished;
    }
    return RoadSurface::Impassable;
}

// Lane conditions surface; Demolishing closes lanes like NewConstruction.
[[nodiscard]] inline traffic::SurfaceState ToLaneSurface(const RoadSurface surface) noexcept {
    switch (surface) {
    case RoadSurface::Impassable: return traffic::SurfaceState::Impassable;
    case RoadSurface::NewConstruction: return traffic::SurfaceState::NewConstruction;
    case RoadSurface::Upgrade: return traffic::SurfaceState::Upgrade;
    case RoadSurface::Finished: return traffic::SurfaceState::Finished;
    case RoadSurface::Demolishing: return traffic::SurfaceState::NewConstruction;
    }
    return traffic::SurfaceState::Impassable;
}

}  // namespace wo_infrastructure::builder::road_builder
