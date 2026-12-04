#include "builder/roads/lane_alignment.h"

#include <algorithm>
#include <cmath>
#include <cstddef>
#include <limits>
#include <utility>

// SEAM_ROUND.md D1, F10-F12. See the header for the port notes.

namespace wo_infrastructure::builder::road_builder::lane_alignment {
namespace {

constexpr float WidthToleranceMeters = 0.001f;   // requireSameProfile: |dw| (old:lane_attachment_selector.cpp:470)

std::size_t VehicleCount(const std::vector<Strip>& strips) noexcept {
    return static_cast<std::size_t>(
        std::count_if(strips.begin(), strips.end(), [](const Strip& strip) { return !strip.divider; }));
}

bool AllFinite(const std::vector<Strip>& strips) noexcept {
    for (const Strip& strip : strips)
        if (!std::isfinite(strip.centre) || !std::isfinite(strip.width) || strip.width <= 0.0f) return false;
    return true;
}

bool Finite3(const builder_core::Vec3& v) noexcept {
    return std::isfinite(v.x) && std::isfinite(v.y) && std::isfinite(v.z);
}

}  // namespace

std::vector<Strip> EndStrips(const RoadProfile& profile, const float sign) {
    std::vector<Strip> strips;
    if (!std::isfinite(sign)) return strips;
    try {
        for (const LaneProfile& lane : profile.lanes) {
            const bool divider = lane.kind == LaneKind::Divider;
            if (!divider && lane.kind != LaneKind::Vehicle) continue;
            if (!std::isfinite(lane.centreOffsetMeters) || !std::isfinite(lane.widthMeters) || !(lane.widthMeters > 0.0f))
                return {};
            strips.push_back({divider, lane.definitionLaneIndex, sign * lane.centreOffsetMeters, lane.widthMeters});
        }
        // Ascending in the outward frame; equal centres keep the lower lane first (deterministic).
        std::stable_sort(strips.begin(), strips.end(), [](const Strip& a, const Strip& b) {
            return a.centre != b.centre ? a.centre < b.centre : a.lane < b.lane;
        });
    } catch (...) {
        strips.clear();
    }
    return strips;
}

std::vector<Alignment> FindAlignments(const std::vector<Strip>& existing, const std::vector<Strip>& selected,
    const std::vector<std::uint32_t>& unavailable, const bool requireSameProfile) {
    std::vector<Alignment> result;
    if (existing.empty() || selected.empty()) return result;
    if (!AllFinite(existing) || !AllFinite(selected)) return result;
    try {
        const std::size_t existingVehicles = VehicleCount(existing);
        const std::size_t selectedVehicles = VehicleCount(selected);
        std::size_t best{};
        for (int shift = 1 - static_cast<int>(selected.size()); shift < static_cast<int>(existing.size()); ++shift) {
            Alignment candidate;
            bool valid = true;
            float eMin = std::numeric_limits<float>::max(), eMax = -eMin;
            float sMin = eMin, sMax = -eMin;
            for (int j = 0; j < static_cast<int>(selected.size()); ++j) {
                const int i = j + shift;
                if (i < 0 || i >= static_cast<int>(existing.size())) continue;
                const Strip& e = existing[static_cast<std::size_t>(i)];
                const Strip& s = selected[static_cast<std::size_t>(j)];
                if (e.divider != s.divider) {   // a divider meets a divider only
                    valid = false;
                    break;
                }
                if (e.divider) continue;
                // Attachment pairs physical lanes. Conflicting travel directions stay player-editable policies; the
                // derivation marks the dead lanes, it never hides an otherwise usable road end (F21).
                if (requireSameProfile && std::fabs(e.width - s.width) > WidthToleranceMeters) {
                    valid = false;
                    break;
                }
                if (std::find(unavailable.begin(), unavailable.end(), e.lane) != unavailable.end()) {   // a bound lane
                    valid = false;
                    break;
                }
                candidate.existingLanes.push_back(e.lane);
                candidate.newLanes.push_back(s.lane);
                eMin = std::min(eMin, e.centre - e.width * 0.5f);
                eMax = std::max(eMax, e.centre + e.width * 0.5f);
                sMin = std::min(sMin, s.centre - s.width * 0.5f);
                sMax = std::max(sMax, s.centre + s.width * 0.5f);
            }
            const std::size_t overlap = candidate.existingLanes.size();
            if (requireSameProfile && (overlap != existingVehicles || overlap != selectedVehicles)) continue;
            if (!valid || !overlap || overlap < best) continue;
            if (overlap > best) {   // only the maximal overlap is kept
                result.clear();
                best = overlap;
            }
            candidate.originOffsetMeters = (eMin + eMax - sMin - sMax) * 0.5f;
            result.push_back(std::move(candidate));
        }
    } catch (...) {
        result.clear();
    }
    return result;
}

std::vector<std::uint32_t> BoundLanes(const Junction& junction, const std::uint32_t arm) {
    std::vector<std::uint32_t> lanes;
    try {
        for (const LanePairing& pairing : junction.pairings) {
            if (pairing.firstArm == arm && pairing.firstLane != NoLane) lanes.push_back(pairing.firstLane);
            if (pairing.secondArm == arm && pairing.secondLane != NoLane) lanes.push_back(pairing.secondLane);
        }
        std::sort(lanes.begin(), lanes.end());
        lanes.erase(std::unique(lanes.begin(), lanes.end()), lanes.end());
    } catch (...) {
        lanes.clear();
    }
    return lanes;
}

std::vector<ArmFrame> HubSideFrames(const Junction& junction, const std::span<const ArmFrame> frames) {
    std::vector<ArmFrame> result;
    try {
        if (junction.junctionClass != JunctionClass::ThroughPartition) {
            result.assign(frames.begin(), frames.end());
            return result;
        }
        const ArmFrame* partner = nullptr;
        for (const ArmFrame& frame : frames) {
            if (std::isfinite(frame.seamOffsetMeters) && std::fabs(frame.seamOffsetMeters) > ThroughCoincideMeters) {
                partner = &frame;
                break;
            }
        }
        for (const ArmFrame& frame : frames) {
            if (partner) {
                const bool plain = !std::isfinite(frame.seamOffsetMeters) ||
                    std::fabs(frame.seamOffsetMeters) <= ThroughCoincideMeters;
                const float dot = frame.outward.x * partner->outward.x + frame.outward.z * partner->outward.z;
                if (plain && dot < 0.0f) result.push_back(frame);
            } else if (junction.through && frame.arm == junction.through->first) {
                result.push_back(frame);
            }
        }
    } catch (...) {
        result.clear();
    }
    return result;
}

std::vector<Candidate> BuildCandidates(const Junction& junction, const std::span<const ArmFrame> arms,
    const RoadProfile& own, const bool finish, const builder_core::Vec3& endPoint) {
    std::vector<Candidate> candidates;
    if (junction.junctionClass != JunctionClass::DeadEnd && junction.junctionClass != JunctionClass::ThroughPartition)
        return candidates;
    if (!Finite3(endPoint)) return candidates;
    try {
        const bool deadEnd = junction.junctionClass == JunctionClass::DeadEnd;
        const std::vector<Strip> selected = EndStrips(own, finish ? -1.0f : 1.0f);
        if (selected.empty()) return candidates;
        const std::size_t selectedVehicles = VehicleCount(selected);
        for (const ArmFrame& frame : arms) {
            if (!frame.profile || frame.arm == NoArm || !Finite3(frame.origin) || !Finite3(frame.outward)) continue;
            const std::vector<Strip> existing = EndStrips(*frame.profile, frame.end == 0 ? -1.0f : 1.0f);
            if (existing.empty()) continue;
            const std::size_t existingVehicles = VehicleCount(existing);
            const std::vector<Alignment> found = FindAlignments(existing, selected, BoundLanes(junction, frame.arm),
                frame.sameDefinition && deadEnd);
            const Vec3 lateral = LateralOf(Vec3{frame.outward.x, 0.0f, frame.outward.z});
            for (std::size_t k = 0; k < found.size(); ++k) {
                const Alignment& alignment = found[k];
                const float o = alignment.originOffsetMeters;
                const bool full = alignment.existingLanes.size() == existingVehicles &&
                    alignment.newLanes.size() == selectedVehicles;
                builder_core::Vec3 origin{frame.origin.x + lateral.x * o, endPoint.y, frame.origin.z + lateral.z * o};
                float s = (origin.x - endPoint.x) * lateral.x + (origin.z - endPoint.z) * lateral.z;
                if (!std::isfinite(s) || !Finite3(origin)) continue;
                // The one full alignment without an offset is today's plain road end (Default -> Through), but only
                // when that end really is E_J: an offset DeadEnd arm (origin P != E_J, SEAM_ROUND R6) needs the dot at P.
                if (deadEnd && full && std::fabs(o) <= ThroughCoincideMeters && std::fabs(s) <= ThroughCoincideMeters)
                    continue;
                if (std::fabs(s) <= ThroughCoincideMeters) {   // no origin: the course starts at E_J
                    s = 0.0f;
                    origin = endPoint;
                }
                Candidate candidate;
                candidate.ordinal = static_cast<std::uint32_t>(k);
                candidate.arm = frame.arm;
                candidate.armRoad = frame.road;
                candidate.armEnd = frame.end;
                candidate.alignment = alignment;
                candidate.origin = origin;
                candidate.outward = frame.outward;
                candidate.endOffsetMeters = s;
                candidates.push_back(std::move(candidate));
            }
        }
    } catch (...) {
        candidates.clear();
    }
    return candidates;
}

}  // namespace wo_infrastructure::builder::road_builder::lane_alignment
