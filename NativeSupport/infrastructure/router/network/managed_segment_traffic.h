#pragma once

#include "builder/network/managed_segment_tail.h"

#include <atomic>
#include <cstdint>
#include <limits>
#include <memory>
#include <vector>

namespace wo_infrastructure::builder::segment_ownership {

inline constexpr std::uint32_t NoLaneTrafficStateIndex =
    std::numeric_limits<std::uint32_t>::max();

// One mutable congestion estimate for one directional road lane. Physical
// bidirectional pedestrian movement is represented by graph edges and does not
// require two speed values in this road-traffic record.
struct ManagedLaneTrafficState final {
    ManagedLaneTrafficState(WorldLaneId laneId,
        std::uint32_t definitionLaneIndex,
        ManagedLaneDirection direction,
        float maximumSpeedKmh,
        float initialEffectiveSpeedKmh) noexcept;

    ManagedLaneTrafficState(const ManagedLaneTrafficState&) = delete;
    ManagedLaneTrafficState& operator=(const ManagedLaneTrafficState&) = delete;

    [[nodiscard]] float EffectiveSpeedKmh() const noexcept;
    void SetEffectiveSpeedKmh(float value) noexcept;

    WorldLaneId laneId{};
    std::uint32_t definitionLaneIndex{NoLaneIndex};
    ManagedLaneDirection direction{ManagedLaneDirection::None};
    float maximumSpeedKmh{};

private:
    std::atomic<float> effectiveSpeedKmh_{};
};

// The lane set is immutable after publication; only each lane's atomic
// effective speed changes. Rebuilding a segment publishes a replacement state
// collection while readers may safely retain the previous collection.
struct ManagedSegmentTrafficState final {
    std::uint64_t revision{};
    std::uint64_t registryGeneration{};
    std::vector<std::unique_ptr<ManagedLaneTrafficState>> lanes;
};

using ManagedSegmentTrafficStatePtr =
    std::shared_ptr<const ManagedSegmentTrafficState>;

struct ManagedSegmentTrafficStateSlot final {
    ManagedSegmentTrafficStateSlot() noexcept;
    ~ManagedSegmentTrafficStateSlot() noexcept;
    ManagedSegmentTrafficStateSlot(const ManagedSegmentTrafficStateSlot&) = delete;
    ManagedSegmentTrafficStateSlot& operator=(
        const ManagedSegmentTrafficStateSlot&) = delete;

    [[nodiscard]] bool Initialize() noexcept;
    [[nodiscard]] ManagedSegmentTrafficStatePtr Snapshot() const noexcept;
    [[nodiscard]] bool Publish(ManagedSegmentTrafficStatePtr state) noexcept;
    void Clear() noexcept;

private:
    struct State;
    std::unique_ptr<State> state_;
};

}  // namespace wo_infrastructure::builder::segment_ownership
