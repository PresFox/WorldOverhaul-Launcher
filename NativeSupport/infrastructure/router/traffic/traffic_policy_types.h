#pragma once
#include <cstdint>
#include <vector>

namespace wo_infrastructure::traffic {
enum class SurfaceState : std::uint8_t { Finished, Upgrade, NewConstruction, Impassable };
struct LaneConditions {
    SurfaceState surface{SurfaceState::Finished};
    // Physical ability to pass is distinct from access and construction state.
    bool passable{true};
    bool changeAcrossLeft{true};  // authored A->B lane order
    bool changeAcrossRight{true};
    std::uint64_t revision{};
};
enum class PriorityRule : std::uint8_t { Uncontrolled, Priority, Yield, Stop };
enum class SignalAspect : std::uint8_t { Red, Amber, Green };
struct MovementControl {
    std::uint64_t approach{};
    std::uint32_t laneIndex{UINT32_MAX};
    PriorityRule priority{PriorityRule::Uncontrolled};
    std::uint32_t signalGroup{}; // zero = unsignalized
    bool operator==(const MovementControl&) const = default;
};
struct SignalPhase {
    std::vector<std::uint32_t> greenGroups;
    double greenSeconds{20};
    double amberSeconds{3};
    double clearanceSeconds{2};
    bool operator==(const SignalPhase&) const = default;
};
struct JunctionControls {
    std::uint64_t revision{};
    std::vector<MovementControl> incoming;
    std::vector<SignalPhase> phases;
    bool signalsEnabled{};
};
// The revision describes publication, not a change to traffic rules.
inline bool SameControlPolicy(const JunctionControls& a, const JunctionControls& b) noexcept {
    return a.signalsEnabled == b.signalsEnabled && a.incoming == b.incoming && a.phases == b.phases;
}
// Controller-wide signal timing. FIXED runs every phase for its authored
// green/amber/clearance. ACTUATED keeps the authored phase order, amber and
// clearance, but ends a green on gap-out or max-out once another phase has a
// call, skips uncalled phases and rests in green while nobody else calls.
// Phase greenSeconds is then only used to extrapolate retired policies.
enum class SignalMode : std::uint8_t { Fixed, Actuated };
struct SignalTiming {
    SignalMode mode{SignalMode::Fixed};
    double minGreen{7}, maxGreen{45};
    // Seconds without detection on the green groups before the green may end.
    double gap{3};
    // Metres upstream of the stop line in which an occupant places a call.
    double detectorDistance{40};
    bool skipEmptyPhases{true};
    bool operator==(const SignalTiming&) const = default;
};
[[nodiscard]] inline bool ValidSignalTiming(const SignalTiming& t) noexcept {
    const auto positive = [](double v) { return v > 0 && v < 1e9; };
    return (t.mode == SignalMode::Fixed || t.mode == SignalMode::Actuated) &&
        positive(t.minGreen) && positive(t.maxGreen) && t.maxGreen >= t.minGreen &&
        positive(t.gap) && positive(t.detectorDistance);
}
} // namespace wo_infrastructure::traffic
