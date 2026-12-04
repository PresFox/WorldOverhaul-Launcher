#include "router/network/managed_segment_traffic.h"

#include <algorithm>
#include <cmath>

namespace wo_infrastructure::builder::segment_ownership {

struct ManagedSegmentTrafficStateSlot::State final {
    std::atomic<ManagedSegmentTrafficStatePtr> active;
};

ManagedLaneTrafficState::ManagedLaneTrafficState(
    const WorldLaneId laneIdValue,
    const std::uint32_t definitionLaneIndexValue,
    const ManagedLaneDirection directionValue,
    const float maximumSpeedKmhValue,
    const float initialEffectiveSpeedKmh) noexcept
    : laneId(laneIdValue),
      definitionLaneIndex(definitionLaneIndexValue),
      direction(directionValue),
      maximumSpeedKmh(std::isfinite(maximumSpeedKmhValue)
          ? std::max(0.0f, maximumSpeedKmhValue) : 0.0f),
      effectiveSpeedKmh_(std::isfinite(initialEffectiveSpeedKmh)
          ? std::clamp(initialEffectiveSpeedKmh, 0.0f, maximumSpeedKmh)
          : maximumSpeedKmh) {
}

float ManagedLaneTrafficState::EffectiveSpeedKmh() const noexcept {
    return effectiveSpeedKmh_.load(std::memory_order_relaxed);
}

void ManagedLaneTrafficState::SetEffectiveSpeedKmh(
    const float value) noexcept {
    const float clamped = std::isfinite(value)
        ? std::clamp(value, 0.0f, maximumSpeedKmh)
        : 0.0f;
    effectiveSpeedKmh_.store(clamped, std::memory_order_relaxed);
}

ManagedSegmentTrafficStateSlot::ManagedSegmentTrafficStateSlot() noexcept =
    default;
ManagedSegmentTrafficStateSlot::~ManagedSegmentTrafficStateSlot() noexcept =
    default;

bool ManagedSegmentTrafficStateSlot::Initialize() noexcept {
    if (state_) return true;
    try {
        state_ = std::make_unique<State>();
        return true;
    } catch (...) {
        return false;
    }
}

ManagedSegmentTrafficStatePtr
ManagedSegmentTrafficStateSlot::Snapshot() const noexcept {
    if (!state_) return {};
    return state_->active.load(std::memory_order_acquire);
}

bool ManagedSegmentTrafficStateSlot::Publish(
    ManagedSegmentTrafficStatePtr state) noexcept {
    if (!state_) return false;
    state_->active.store(std::move(state), std::memory_order_release);
    return true;
}

void ManagedSegmentTrafficStateSlot::Clear() noexcept {
    if (state_) state_->active.store({}, std::memory_order_release);
}

}  // namespace wo_infrastructure::builder::segment_ownership
