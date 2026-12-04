#pragma once

// Lane merge / split joins (user decisions 2026-10-07). A one-lane, one-way
// road or road bridge attached to the side of a host road becomes a lane
// taper instead of a junction when its course stays shallow near the join.
// The decision is taken once at placement and stored on the junction
// approach (ManagedJunctionApproach::laneMerge); rebuilds never re-derive it.
// Pure geometry: shared by the placement preview (predicted course) and the
// commit (the committed centreline), and by the offline tests.
//
// Decision rule (Gap 1, 2026-10-08): EvaluateJoinPair below. An eligible end
// qualifies for a taper when the last ROAD_MERGE_APPROACH_WINDOW metres of the road reach
// the host at ROAD_MERGE_MAX_APPROACH_ANGLE degrees or less (undirected: wrong-way ramps are
// allowed) from the socket side; a qualifying end whose along-host run cannot
// hold its taper is TooShort (red preview).

#include "builder/core/builder_constants.h"
#include "builder/network/managed_segment_tail.h"

#include <algorithm>
#include <array>
#include <cmath>
#include <cstdint>
#include <limits>
#include <optional>
#include <span>
#include <vector>

namespace wo_infrastructure::builder::lane_merge {

using segment_ownership::ManagedFloat3;

// The rule values are builder constants (builder_constants.ini, RB-J): ROAD_MERGE_MAX_APPROACH_ANGLE (strict: above it
// is a junction), ROAD_MERGE_APPROACH_WINDOW (heading chord from the join), ROAD_MERGE_TAPER_* / _BRIDGE_TAPER_*,
// ROAD_MERGE_CONTACT_MARGIN, ROAD_MERGE_SIDE_BY_SIDE_*, ROAD_MERGE_MAX_HOST_HEIGHT_CHANGE and ROAD_MERGE_MAXIMUM_GRADE
// (the levelling grade of a ground road, read by the caller of LevelMergeParts). A missing key is reported by the
// constants helper and the function fails closed as documented at each one: a taper length is NaN, a frame is invalid,
// a verdict is Ineligible, a contact is unmeasured, a height difference refuses.
namespace detail {
inline constexpr const char* ConstantsSite = "lane_merge_policy";
[[nodiscard]] inline std::optional<float> Const(const builder_core::constants::Key key) noexcept {
    return builder_core::constants::RequireFloat(key, ConstantsSite);
}
}  // namespace detail

// Gap 1 evaluator tolerances (algorithm tolerances, not rule values).
inline constexpr float BendToleranceDegrees = 10.0f;    // drawn 2 m tangent against h
inline constexpr float AnchorToleranceMeters = 0.05f;   // drawn end against the join
inline constexpr float TooShortToleranceMeters = 1e-3f;

// Drawn-bend tangent chord (VerifyTaperBend): native centrelines can hold
// near-duplicate samples whose tiny step has an arbitrary direction.
inline constexpr float HeadingChordMeters = 2.0f;
// L = clamp(v * ROAD_MERGE_TAPER_SECONDS, ROAD_MERGE_TAPER_MIN, ROAD_MERGE_TAPER_MAX), v = the speed limit of the
// receiving (host) road in m/s (user decisions 2026-10-07: host speed only; short tapers). Bridge joins (a bridge host
// or a bridge ramp) use ROAD_MERGE_BRIDGE_TAPER_SECONDS and ROAD_MERGE_BRIDGE_TAPER_MAX (user decision 2026-10-08: 30 m
// was too long for bridge ramps).
// The native preview consumes only the direction of a guide point
// (1404FCAF0 normalises end-minus-guide); any positive distance works.
inline constexpr float GuideDistanceMeters = 4.0f;
// Samples of the predicted preview course.
inline constexpr unsigned PredictedCourseSamples = 48;

// NaN when a constant is missing (callers refuse; MakeJoinHostFrame then yields an invalid frame).
[[nodiscard]] inline float TaperLengthMeters(float hostSpeedKmh, bool bridge = false) noexcept {
    using builder_core::constants::Key;
    const float kmh = std::isfinite(hostSpeedKmh) && hostSpeedKmh > 0 ? hostSpeedKmh : 0.0f;
    const auto seconds = detail::Const(bridge ? Key::ROAD_MERGE_BRIDGE_TAPER_SECONDS : Key::ROAD_MERGE_TAPER_SECONDS);
    const auto minimum = detail::Const(Key::ROAD_MERGE_TAPER_MIN);
    const auto maximum = detail::Const(bridge ? Key::ROAD_MERGE_BRIDGE_TAPER_MAX : Key::ROAD_MERGE_TAPER_MAX);
    if (!seconds || !minimum || !maximum || *minimum > *maximum) return std::numeric_limits<float>::quiet_NaN();
    return std::clamp(kmh / 3.6f * *seconds, *minimum, *maximum);
}

[[nodiscard]] inline bool Finite(const ManagedFloat3& p) noexcept {
    return std::isfinite(p.x) && std::isfinite(p.y) && std::isfinite(p.z);
}

[[nodiscard]] inline std::optional<ManagedFloat3> Horizontal(ManagedFloat3 v) noexcept {
    const float length = std::hypot(v.x, v.z);
    if (!std::isfinite(length) || length < 1e-5f) return std::nullopt;
    return ManagedFloat3{v.x / length, 0.0f, v.z / length};
}

// Distance along the host line from the join to a point.
[[nodiscard]] inline float AlongHostMeters(ManagedFloat3 join, ManagedFloat3 point,
    ManagedFloat3 hostDirection) noexcept {
    const auto d = Horizontal(hostDirection);
    if (!d) return 0.0f;
    return std::abs((point.x - join.x) * d->x + (point.z - join.z) * d->z);
}

// Outward direction (from the join into the new road) of a shaped taper: the
// host direction in the orientation that points toward the far end.
[[nodiscard]] inline std::optional<ManagedFloat3> TaperOutward(ManagedFloat3 join,
    ManagedFloat3 farEnd, ManagedFloat3 hostDirection) noexcept {
    const auto d = Horizontal(hostDirection);
    if (!d || !Finite(join) || !Finite(farEnd)) return std::nullopt;
    const float along = (farEnd.x - join.x) * d->x + (farEnd.z - join.z) * d->z;
    if (std::abs(along) < 1e-3f) return std::nullopt;
    return along > 0 ? *d : ManagedFloat3{-d->x, 0.0f, -d->z};
}

// Course the native preview draws once the join end is given the taper guide:
// a cubic Hermite from the join (tangent `outward`) to the far end. The far
// end keeps its own guide direction when it has one (farOutward points from
// the far end into the road); otherwise native heads along the chord.
// This approximates the native arc; the committed centreline decides at commit.
[[nodiscard]] inline std::vector<ManagedFloat3> PredictTaperCourse(ManagedFloat3 join,
    ManagedFloat3 outward, ManagedFloat3 farEnd, std::optional<ManagedFloat3> farOutward) {
    std::vector<ManagedFloat3> course;
    const auto t0 = Horizontal(outward);
    const float length = std::hypot(farEnd.x - join.x, farEnd.z - join.z);
    if (!t0 || !Finite(join) || !Finite(farEnd) || !std::isfinite(length) || length < 1e-3f)
        return course;
    std::optional<ManagedFloat3> t1;
    if (farOutward) if (const auto f = Horizontal(*farOutward)) t1 = ManagedFloat3{-f->x, 0, -f->z};
    if (!t1) t1 = Horizontal({farEnd.x - join.x, 0, farEnd.z - join.z});
    if (!t1) return course;
    course.reserve(PredictedCourseSamples + 1);
    for (unsigned i = 0; i <= PredictedCourseSamples; ++i) {
        const float u = static_cast<float>(i) / static_cast<float>(PredictedCourseSamples);
        const float u2 = u * u, u3 = u2 * u;
        const float h00 = 2 * u3 - 3 * u2 + 1, h10 = u3 - 2 * u2 + u;
        const float h01 = -2 * u3 + 3 * u2, h11 = u3 - u2;
        course.push_back({
            h00 * join.x + h10 * t0->x * length + h01 * farEnd.x + h11 * t1->x * length,
            join.y + (farEnd.y - join.y) * u,
            h00 * join.z + h10 * t0->z * length + h01 * farEnd.z + h11 * t1->z * length});
    }
    return course;
}

// Guide point for the native placement guide slots (+328 start, +334
// finish): native uses end-minus-guide as the outward direction.
[[nodiscard]] inline ManagedFloat3 TaperGuidePoint(ManagedFloat3 join, ManagedFloat3 outward) noexcept {
    return {join.x - outward.x * GuideDistanceMeters, join.y,
        join.z - outward.z * GuideDistanceMeters};
}

// Distance along a course (from its first point) at which it is laterally
// clear of a strip of the given half width centred on `hostPoint` along
// `hostDirection`. Used for the overlap zone of a taper (deck pieces and the
// host roadside opening). Returns the full course length when never clear.
[[nodiscard]] inline float OverlapLengthMeters(std::span<const ManagedFloat3> course,
    ManagedFloat3 hostPoint, ManagedFloat3 hostDirection, float clearHalfWidthMeters) noexcept {
    const auto d = Horizontal(hostDirection);
    if (!d || course.size() < 2 || !std::isfinite(clearHalfWidthMeters)) return 0.0f;
    float travelled{};
    for (std::size_t i = 1; i < course.size(); ++i) {
        const auto& p = course[i];
        travelled += std::hypot(p.x - course[i - 1].x, p.z - course[i - 1].z);
        const float lateral = std::abs((p.x - hostPoint.x) * d->z - (p.z - hostPoint.z) * d->x);
        if (lateral >= clearHalfWidthMeters) return travelled;
    }
    return travelled;
}

// Contact zone of a taper with its host (live 2026-10-07 round 3: the host
// edge line must go along the whole stretch where the branch pavement touches
// or overlaps the host, not only up to an approximate overlap). Inputs are
// physical: `hostCentre` is the host centreline point at the join (never a
// lane port: a road end without an explicit origin uses its first port as
// physicalOrigin, which put the lateral reference on the joined outer lane),
// `towardBranch` the unit horizontal lateral pointing to the branch's side,
// and the edges are distances from the host centre on that side.
// The branch pavement counts as clear of the host pavement ROAD_MERGE_CONTACT_MARGIN beyond its edge.
// Lanes count as side by side (a dashed lane line between them is right)
// while the branch's inner driving edge lies within the band ROAD_MERGE_SIDE_BY_SIDE_INSIDE /
// _OUTSIDE around the host driving edge: slightly inside it (still merging) up to a narrow gap.

struct TaperContact final {
    float overlapMeters{};      // along the branch course to the end of contact
    float hostOverlapMeters{};  // the same point, along the host from the join
    float dashBeginMeters{};    // along-host range where lanes are side by side
    float dashEndMeters{};
    bool reachesEnd{};          // the branch never leaves the host's footprint
    // Along the host from the join to where the branch's outer pavement edge
    // first passes the host pavement edge (no margin): the host railing
    // opens from here. 0 when already past at the join; hostOverlapMeters
    // when it never passes.
    float railingBeginMeters{};
};

[[nodiscard]] inline TaperContact MeasureTaperContact(std::span<const ManagedFloat3> course,
    ManagedFloat3 hostCentre, ManagedFloat3 towardBranch, float hostPavementEdgeMeters,
    float hostDrivingEdgeMeters, float branchPavementHalfMeters, float branchDrivingHalfMeters) noexcept {
    TaperContact result;
    const auto n = Horizontal(towardBranch);
    using builder_core::constants::Key;
    const auto contactMargin = detail::Const(Key::ROAD_MERGE_CONTACT_MARGIN);
    const auto sideBySideInside = detail::Const(Key::ROAD_MERGE_SIDE_BY_SIDE_INSIDE);
    const auto sideBySideOutside = detail::Const(Key::ROAD_MERGE_SIDE_BY_SIDE_OUTSIDE);
    if (!n || course.size() < 2 || !Finite(hostCentre) ||
        !std::isfinite(hostPavementEdgeMeters) || !std::isfinite(hostDrivingEdgeMeters) ||
        !std::isfinite(branchPavementHalfMeters) || !std::isfinite(branchDrivingHalfMeters) ||
        !contactMargin || !sideBySideInside || !sideBySideOutside)
        return result;
    // Host axis oriented along the course (away from the join).
    ManagedFloat3 u{n->z, 0, -n->x};
    const auto& last = course.back();
    if ((last.x - course.front().x) * u.x + (last.z - course.front().z) * u.z < 0) u = {-u.x, 0, -u.z};
    const auto along = [&](const ManagedFloat3& p) {
        return (p.x - course.front().x) * u.x + (p.z - course.front().z) * u.z;
    };
    const auto lateral = [&](const ManagedFloat3& p) {
        return (p.x - hostCentre.x) * n->x + (p.z - hostCentre.z) * n->z;
    };
    // Positive once the branch pavement has cleared the host pavement.
    const auto clearance = [&](const ManagedFloat3& p) {
        return lateral(p) - branchPavementHalfMeters - (hostPavementEdgeMeters + *contactMargin);
    };
    // Positive once the branch's outer pavement edge passes the host's.
    const auto railing = [&](const ManagedFloat3& p) {
        return lateral(p) + branchPavementHalfMeters - hostPavementEdgeMeters;
    };
    float travelled{};
    bool dashOpen{}, dashDone{}, railingSet{};
    result.reachesEnd = true;
    for (std::size_t i = 0; i < course.size(); ++i) {
        const auto& p = course[i];
        const float step = i ? std::hypot(p.x - course[i - 1].x, p.z - course[i - 1].z) : 0.0f;
        travelled += step;
        const float at = std::max(0.0f, along(p));
        if (!railingSet) {
            if (const float r1 = railing(p); r1 > 0) {
                railingSet = true;
                if (i) {
                    const float r0 = railing(course[i - 1]);
                    const float t = r1 - r0 > 1e-6f ? std::clamp(-r0 / (r1 - r0), 0.0f, 1.0f) : 1.0f;
                    const float previousAt = std::max(0.0f, along(course[i - 1]));
                    result.railingBeginMeters = previousAt + (at - previousAt) * t;
                }
            }
        }
        const float innerDriving = lateral(p) - branchDrivingHalfMeters;
        const bool sideBySide = innerDriving >= hostDrivingEdgeMeters - *sideBySideInside &&
            innerDriving <= hostDrivingEdgeMeters + *sideBySideOutside;
        if (!dashDone) {
            if (sideBySide) {
                if (!dashOpen) { dashOpen = true; result.dashBeginMeters = at; }
                result.dashEndMeters = at;
            } else if (dashOpen) dashDone = true;
        }
        if (const float g1 = clearance(p); g1 >= 0) {
            // Interpolate the crossing inside the last chord (native samples
            // can be several metres apart).
            float t = 1.0f;
            if (i) {
                const float g0 = clearance(course[i - 1]);
                if (g0 < 0 && g1 - g0 > 1e-6f) t = std::clamp(-g0 / (g1 - g0), 0.0f, 1.0f);
            }
            const float previousAt = i ? std::max(0.0f, along(course[i - 1])) : at;
            result.overlapMeters = travelled - step * (1.0f - t);
            result.hostOverlapMeters = previousAt + (at - previousAt) * t;
            result.reachesEnd = false;
            result.railingBeginMeters = railingSet ?
                std::min(result.railingBeginMeters, result.hostOverlapMeters) : result.hostOverlapMeters;
            return result;
        }
    }
    result.overlapMeters = travelled;
    result.hostOverlapMeters = std::max(0.0f, along(course.back()));
    result.railingBeginMeters = railingSet ?
        std::min(result.railingBeginMeters, result.hostOverlapMeters) : result.hostOverlapMeters;
    return result;
}

// Horizontal unit vector across a road at a centreline sample, oriented so
// that each lane's centreline lies at +centerOffsetMeters along it (the
// authored lateral frame that render layers, roadside objects and cut ranges
// use). The orientation comes from the lanes themselves, as in
// lane_attachment_selector (projection times offset). nullopt when no lane
// is off the centreline or the samples are degenerate.
[[nodiscard]] inline std::optional<ManagedFloat3> AuthoredLateral(
    const segment_ownership::ManagedSegmentContent& content, std::size_t sample) noexcept {
    const auto& c = content.centerline;
    if (c.size() < 2 || sample >= c.size()) return std::nullopt;
    const auto& a = c[sample == 0 ? 0 : sample - 1];
    const auto& b = c[sample + 1 < c.size() ? sample + 1 : sample];
    const auto along = Horizontal({b.x - a.x, 0.0f, b.z - a.z});
    if (!along) return std::nullopt;
    ManagedFloat3 normal{-along->z, 0.0f, along->x};
    double orientation{};
    for (const auto& lane : content.lanes) {
        if (sample >= lane.centerline.size() || !std::isfinite(lane.centerOffsetMeters) ||
            std::abs(lane.centerOffsetMeters) < 0.001f || !Finite(lane.centerline[sample])) continue;
        const float dx = lane.centerline[sample].x - c[sample].x, dz = lane.centerline[sample].z - c[sample].z;
        orientation += double(dx * normal.x + dz * normal.z) * lane.centerOffsetMeters;
    }
    if (!(std::abs(orientation) > 1.0e-6)) return std::nullopt;
    if (orientation < 0) normal = {-normal.x, 0.0f, -normal.z};
    return normal;
}

// ---- Gap 1: shared 45 deg / 10 m evaluator ---------------------------------

// Result of evaluating one end. TooShort is never stored: it refuses the
// placement (red preview, "Merge lane too short"). NotLevel likewise refuses
// (red preview, "Merge lane not level"); it is set after the native preview
// call on a Taper end whose host leaves its own steady grade over the contact
// stretch (HostContactGradeDeviation below; the ramp's merge part follows the host).
enum class JoinVerdict : std::uint8_t { Ineligible, Junction, Taper, TooShort, NotLevel };
// The decision stored per end at placement and consumed at commit.
enum class JoinDecision : std::uint8_t { Undecided, Junction, Taper };

[[nodiscard]] inline const char* JoinVerdictName(JoinVerdict verdict) noexcept {
    switch (verdict) {
    case JoinVerdict::Ineligible: return "ineligible";
    case JoinVerdict::Junction: return "junction";
    case JoinVerdict::Taper: return "taper";
    case JoinVerdict::TooShort: return "too short";
    case JoinVerdict::NotLevel: return "not level";
    }
    return "unknown";
}

// Horizontal length of a course.
[[nodiscard]] inline float CourseLengthMeters(std::span<const ManagedFloat3> course) noexcept {
    float length{};
    for (std::size_t i = 1; i < course.size(); ++i)
        length += std::hypot(course[i].x - course[i - 1].x, course[i].z - course[i - 1].z);
    return length;
}

// Point at horizontal arc length `meters` from course[0], clamped to the
// course ends. nullopt for an empty course or a non-finite distance.
[[nodiscard]] inline std::optional<ManagedFloat3> PointAtArcMeters(std::span<const ManagedFloat3> course,
    float meters) noexcept {
    if (course.empty() || !std::isfinite(meters)) return std::nullopt;
    if (meters <= 0) return course.front();
    float travelled{};
    for (std::size_t i = 1; i < course.size(); ++i) {
        const auto& a = course[i - 1];
        const auto& b = course[i];
        const float step = std::hypot(b.x - a.x, b.z - a.z);
        if (step > 1e-6f && travelled + step >= meters) {
            const float t = std::clamp((meters - travelled) / step, 0.0f, 1.0f);
            return ManagedFloat3{std::lerp(a.x, b.x, t), std::lerp(a.y, b.y, t), std::lerp(a.z, b.z, t)};
        }
        travelled += step;
    }
    return course.back();
}

// Host frame at a side join. hostDirection follows the host centreline at the
// join sample (i = min(sampleInterval, size-2), the preview rule);
// sideNormal points from the host centreline toward the socket side;
// taperMeters is L of the RECEIVING host (the bridge rule when the host or
// the placed ramp is a road bridge).
struct JoinHostFrame final {
    ManagedFloat3 join{};
    ManagedFloat3 hostDirection{};
    ManagedFloat3 sideNormal{};
    float laneWidth{};
    float hostSpeedKmh{};
    float taperMeters{};
    bool valid{};
};

[[nodiscard]] inline JoinHostFrame MakeJoinHostFrame(std::span<const ManagedFloat3> hostCentreline,
    std::uint32_t sampleInterval, ManagedFloat3 join, ManagedFloat3 socketSidePoint, float laneWidth,
    float hostSpeedKmh, bool bridge = false) noexcept {
    JoinHostFrame frame;
    frame.join = join;
    frame.laneWidth = laneWidth;
    frame.hostSpeedKmh = hostSpeedKmh;
    frame.taperMeters = TaperLengthMeters(hostSpeedKmh, bridge);
    if (!std::isfinite(frame.taperMeters)) return frame;   // a taper constant is missing
    if (hostCentreline.size() < 2 || !Finite(join) || !Finite(socketSidePoint) ||
        !std::isfinite(laneWidth) || !(laneWidth > 0) || !std::isfinite(hostSpeedKmh) || !(hostSpeedKmh > 0))
        return frame;
    const std::size_t i = std::min<std::size_t>(sampleInterval, hostCentreline.size() - 2);
    const auto& a = hostCentreline[i];
    const auto& b = hostCentreline[i + 1];
    if (!Finite(a) || !Finite(b)) return frame;
    const auto d = Horizontal({b.x - a.x, 0.0f, b.z - a.z});
    if (!d) return frame;
    const ManagedFloat3 normal{-d->z, 0.0f, d->x};
    const float offset = (socketSidePoint.x - a.x) * normal.x + (socketSidePoint.z - a.z) * normal.z;
    if (!std::isfinite(offset) || std::abs(offset) < 1e-3f) return frame;
    frame.hostDirection = *d;
    frame.sideNormal = offset > 0 ? normal : ManagedFloat3{-normal.x, 0.0f, -normal.z};
    frame.valid = true;
    return frame;
}

// Chord from the join (course[0]) to the course point at
// min(ROAD_MERGE_APPROACH_WINDOW, course length). nullopt when degenerate or the constant is missing.
[[nodiscard]] inline std::optional<ManagedFloat3> ApproachChord(
    std::span<const ManagedFloat3> courseFromJoin) noexcept {
    const auto window = detail::Const(builder_core::constants::Key::ROAD_MERGE_APPROACH_WINDOW);
    if (!window || courseFromJoin.size() < 2 ||
        std::any_of(courseFromJoin.begin(), courseFromJoin.end(), [](const auto& p) { return !Finite(p); }))
        return std::nullopt;
    const auto p = PointAtArcMeters(courseFromJoin,
        std::min(*window, CourseLengthMeters(courseFromJoin)));
    if (!p) return std::nullopt;
    const ManagedFloat3 c{p->x - courseFromJoin.front().x, 0.0f, p->z - courseFromJoin.front().z};
    if (!(std::hypot(c.x, c.z) >= 1e-3f)) return std::nullopt;
    return c;
}

// Undirected angle between the 10 m approach chord and the host direction,
// in degrees (wrong-way ramps are allowed, so 150 reports 30). 90 when the
// chord is degenerate (a junction). Same metric as the live heading_10m log.
[[nodiscard]] inline float ApproachHeadingDegrees(std::span<const ManagedFloat3> courseFromJoin,
    ManagedFloat3 hostDirection) noexcept {
    const auto d = Horizontal(hostDirection);
    const auto c = ApproachChord(courseFromJoin);
    if (!d || !c) return 90.0f;
    const float length = std::hypot(c->x, c->z);
    const float cosine = std::clamp(std::abs(c->x * d->x + c->z * d->z) / length, 0.0f, 1.0f);
    return std::acos(cosine) * 57.29578f;
}

// The last 10 m reach the join from the socket side of the host.
[[nodiscard]] inline bool ArrivesFromSocketSide(std::span<const ManagedFloat3> courseFromJoin,
    const JoinHostFrame& frame) noexcept {
    const auto c = ApproachChord(courseFromJoin);
    return c && c->x * frame.sideNormal.x + c->z * frame.sideNormal.z >= 0;
}

// h: the host direction oriented toward the far end (equals TaperOutward).
[[nodiscard]] inline std::optional<ManagedFloat3> TaperDirection(ManagedFloat3 join, ManagedFloat3 farEnd,
    ManagedFloat3 hostDirection) noexcept {
    return TaperOutward(join, farEnd, hostDirection);
}

// a: run along the host from the join to the far end's projection.
[[nodiscard]] inline float AlongHostRun(ManagedFloat3 join, ManagedFloat3 farEnd,
    ManagedFloat3 hostDirection) noexcept {
    return AlongHostMeters(join, farEnd, hostDirection);
}

// required_e = L_e + (other end also a taper ? L_o * |h_e . h_o| : 0).
[[nodiscard]] inline float RequiredRunMeters(float taperMeters, std::optional<float> otherTaperMeters,
    ManagedFloat3 taperDirection, ManagedFloat3 otherTaperDirection) noexcept {
    if (!otherTaperMeters) return taperMeters;
    const auto h = Horizontal(taperDirection);
    const auto o = Horizontal(otherTaperDirection);
    if (!h || !o) return taperMeters;
    return taperMeters + *otherTaperMeters * std::abs(h->x * o->x + h->z * o->z);
}

struct EndInput final {
    bool eligible{};
    JoinHostFrame frame{};
    std::span<const ManagedFloat3> naturalCourseFromJoin;  // course[0] is the join
    ManagedFloat3 farEnd{};
};

struct EndVerdict final {
    JoinVerdict verdict{JoinVerdict::Ineligible};
    float heading10Deg{90.0f};
    float alongHostMeters{};
    float requiredMeters{};
    float taperMeters{};
    ManagedFloat3 taperDirection{};
};

// Evaluates both ends of a placed road (index 0 = start, 1 = finish). A
// missing end is Ineligible. Callers treat any TooShort end as a TooShort
// placement. Thresholds are strict, without hysteresis.
[[nodiscard]] inline std::array<EndVerdict, 2> EvaluateJoinPair(const std::optional<EndInput>& start,
    const std::optional<EndInput>& finish) noexcept {
    std::array<EndVerdict, 2> result{};
    // ROAD_MERGE_MAX_APPROACH_ANGLE; a missing key leaves both ends Ineligible (no taper, an ordinary junction).
    const auto maximumApproach = detail::Const(builder_core::constants::Key::ROAD_MERGE_MAX_APPROACH_ANGLE);
    if (!maximumApproach) return result;
    std::array<bool, 2> candidate{};
    const std::array<const std::optional<EndInput>*, 2> ends{&start, &finish};
    for (std::size_t e = 0; e < 2; ++e) {
        const auto& input = *ends[e];
        auto& out = result[e];
        if (!input || !input->eligible || !input->frame.valid) continue;
        const auto& frame = input->frame;
        out.taperMeters = frame.taperMeters;
        out.heading10Deg = ApproachHeadingDegrees(input->naturalCourseFromJoin, frame.hostDirection);
        if (out.heading10Deg > *maximumApproach ||
            !ArrivesFromSocketSide(input->naturalCourseFromJoin, frame)) {
            out.verdict = JoinVerdict::Junction;
            continue;
        }
        out.alongHostMeters = AlongHostRun(frame.join, input->farEnd, frame.hostDirection);
        if (const auto h = TaperDirection(frame.join, input->farEnd, frame.hostDirection))
            out.taperDirection = *h;
        else {
            // The far end projects onto the join: orient h by the approach
            // chord; the zero run then reports TooShort.
            const auto c = ApproachChord(input->naturalCourseFromJoin);
            const auto& d = frame.hostDirection;
            const bool forward = c && c->x * d.x + c->z * d.z >= 0;
            out.taperDirection = forward ? d : ManagedFloat3{-d.x, 0.0f, -d.z};
        }
        candidate[e] = true;
    }
    for (std::size_t e = 0; e < 2; ++e) {
        if (!candidate[e]) continue;
        auto& out = result[e];
        const auto& other = result[1 - e];
        out.requiredMeters = RequiredRunMeters(out.taperMeters,
            candidate[1 - e] ? std::optional<float>(other.taperMeters) : std::nullopt,
            out.taperDirection, other.taperDirection);
        out.verdict = out.alongHostMeters - out.requiredMeters < -TooShortToleranceMeters ?
            JoinVerdict::TooShort : JoinVerdict::Taper;
    }
    return result;
}

// Post-call check of the drawn course (drawn[0] is the end at the join):
// the end stays on the join and leaves it along h.
struct TaperBendCheck final {
    bool anchorOk{};
    bool tangentOk{};
};

[[nodiscard]] inline TaperBendCheck VerifyTaperBend(std::span<const ManagedFloat3> drawnFromJoin,
    ManagedFloat3 join, ManagedFloat3 taperDirection) noexcept {
    TaperBendCheck check;
    if (drawnFromJoin.empty() || !Finite(drawnFromJoin.front()) || !Finite(join)) return check;
    const auto& first = drawnFromJoin.front();
    check.anchorOk = std::hypot(first.x - join.x, first.z - join.z) <= AnchorToleranceMeters;
    const auto h = Horizontal(taperDirection);
    if (!h || drawnFromJoin.size() < 2 ||
        std::any_of(drawnFromJoin.begin(), drawnFromJoin.end(), [](const auto& p) { return !Finite(p); }))
        return check;
    const auto p = PointAtArcMeters(drawnFromJoin,
        std::min(HeadingChordMeters, CourseLengthMeters(drawnFromJoin)));
    if (!p) return check;
    const auto chord = Horizontal({p->x - first.x, 0.0f, p->z - first.z});
    check.tangentOk = chord &&
        chord->x * h->x + chord->z * h->z >= std::cos(BendToleranceDegrees * 0.017453292f);
    return check;
}

// merge_arrows "clear point": the first arc distance d in [from, to] (steps
// of `step`) from course[0] at which paint `paintWidth` wide centred on the
// course lies wholly beyond the host driving edge: lateral(p) - w/2 >=
// hostDrivingEdge, lateral measured from hostCentre along towardBranch. No
// tolerance, so ramp paint never lies on a host driving lane. nullopt when
// the course never clears within the range (or within its length).
[[nodiscard]] inline std::optional<float> ClearDistance(std::span<const ManagedFloat3> courseFromJoin,
    ManagedFloat3 hostCentre, ManagedFloat3 towardBranch, float hostDrivingEdge, float paintWidth,
    float from, float to, float step = 0.25f) noexcept {
    const auto n = Horizontal(towardBranch);
    if (!n || courseFromJoin.size() < 2 || !Finite(hostCentre) || !std::isfinite(hostDrivingEdge) ||
        !std::isfinite(paintWidth) || !std::isfinite(from) || !std::isfinite(to) ||
        !std::isfinite(step) || !(step > 0))
        return std::nullopt;
    const float end = std::min(to, CourseLengthMeters(courseFromJoin));
    for (unsigned k = 0;; ++k) {
        const float d = from + step * static_cast<float>(k);
        if (d > end + 1e-3f || k > 1000000u) break;
        const auto p = PointAtArcMeters(courseFromJoin, d);
        if (!p) break;
        if ((p->x - hostCentre.x) * n->x + (p->z - hostCentre.z) * n->z - paintWidth * 0.5f >= hostDrivingEdge)
            return d;
    }
    return std::nullopt;
}

// ---- Merge lane not level (user decision 2026-10-08) -----------------------
// A taper ramp that still rises or drops where its pavement overlaps the host
// cannot be built: the narrowed deck pieces stand above the host surface and
// the host railing stays closed. The builder therefore levels the merge part
// (the contact stretch: course arc from the join to
// TaperContact::overlapMeters, MeasureTaperContact) to the host surface
// (LevelMergeParts below, release list 2/5), the same way it forces the
// taper's course. The merge part follows the host surface, so a host on a
// steady grade is level (user 2026-10-26: the test is slope-relative). Only a
// host that leaves its own steady grade along that stretch (by more than
// ROAD_MERGE_MAX_HOST_HEIGHT_CHANGE, HostContactGradeDeviation) refuses the
// placement (red preview, "Merge lane not level").
inline constexpr float ContactHeightStepMeters = 0.5f;
inline constexpr unsigned MaximumContactHeightSteps = 4096;

// The host surface below a point: the host centreline height and station (arc
// from hostCentreline[0]) at the point's horizontal projection onto the
// nearest centreline chord. nullopt for fewer than two or non-finite samples.
struct HostSurfacePoint final {
    float station{};
    float height{};
};
[[nodiscard]] inline std::optional<HostSurfacePoint> HostSurfaceAt(std::span<const ManagedFloat3> hostCentreline,
    ManagedFloat3 point) noexcept {
    if (hostCentreline.size() < 2 || !Finite(point)) return std::nullopt;
    std::optional<HostSurfacePoint> surface;
    float best{}, arc{};
    for (std::size_t i = 1; i < hostCentreline.size(); ++i) {
        const auto& a = hostCentreline[i - 1];
        const auto& b = hostCentreline[i];
        if (!Finite(a) || !Finite(b)) return std::nullopt;
        const float dx = b.x - a.x, dz = b.z - a.z;
        const float squared = dx * dx + dz * dz;
        const float length = std::sqrt(squared);
        const float t = squared > 1e-8f ?
            std::clamp(((point.x - a.x) * dx + (point.z - a.z) * dz) / squared, 0.0f, 1.0f) : 0.0f;
        const float qx = a.x + dx * t - point.x, qz = a.z + dz * t - point.z;
        const float distance = qx * qx + qz * qz;
        if (!surface || distance < best) {
            best = distance;
            surface = HostSurfacePoint{arc + length * t, std::lerp(a.y, b.y, t)};
        }
        arc += length;
    }
    return surface && std::isfinite(surface->height) && std::isfinite(surface->station) ? surface : std::nullopt;
}

// Host surface height below a point (HostSurfaceAt).
[[nodiscard]] inline std::optional<float> HostSurfaceHeight(std::span<const ManagedFloat3> hostCentreline,
    ManagedFloat3 point) noexcept {
    const auto surface = HostSurfaceAt(hostCentreline, point);
    return surface ? std::optional<float>(surface->height) : std::nullopt;
}

// Signed course-minus-host height difference of the largest magnitude over
// the first contactMeters of the course (arc from course[0], the join; clamped
// to the course length), sampled every ContactHeightStepMeters and at the end
// of the stretch. nullopt when a height is unavailable: too few or non-finite
// samples on either line, or an invalid stretch (callers fail open).
[[nodiscard]] inline std::optional<float> ContactHeightDifference(std::span<const ManagedFloat3> courseFromJoin,
    std::span<const ManagedFloat3> hostCentreline, float contactMeters) noexcept {
    if (courseFromJoin.size() < 2 || hostCentreline.size() < 2 || !std::isfinite(contactMeters) ||
        contactMeters < 0 ||
        std::any_of(courseFromJoin.begin(), courseFromJoin.end(), [](const auto& p) { return !Finite(p); }))
        return std::nullopt;
    const float end = std::min(contactMeters, CourseLengthMeters(courseFromJoin));
    std::optional<float> worst;
    const auto measure = [&](float at) {
        const auto p = PointAtArcMeters(courseFromJoin, at);
        const auto host = p ? HostSurfaceHeight(hostCentreline, *p) : std::nullopt;
        if (!host) return false;
        const float dy = p->y - *host;
        if (!std::isfinite(dy)) return false;
        if (!worst || std::abs(dy) > std::abs(*worst)) worst = dy;
        return true;
    };
    for (unsigned k = 0; k < MaximumContactHeightSteps; ++k) {
        const float at = ContactHeightStepMeters * static_cast<float>(k);
        if (at >= end) break;
        if (!measure(at)) return std::nullopt;
    }
    if (!measure(end)) return std::nullopt;
    return worst;
}

// True when a measured difference refuses the taper. A non-finite value is
// no measurement and never refuses (fail open); a missing ROAD_MERGE_MAX_HOST_HEIGHT_CHANGE refuses (fail closed).
[[nodiscard]] inline bool ContactNotLevel(float heightDifferenceMeters) noexcept {
    if (!std::isfinite(heightDifferenceMeters)) return false;
    const auto maximum = detail::Const(builder_core::constants::Key::ROAD_MERGE_MAX_HOST_HEIGHT_CHANGE);
    return !maximum || std::abs(heightDifferenceMeters) > *maximum;
}

// Signed deviation of the HOST surface from its own steady grade along the
// merge part: the host surface height under the course minus the straight
// grade through the host surface under the join and under the end of the
// contact stretch (linear in host station, so a bending taper course sees a
// steady grade as one), of the largest magnitude over the first contactMeters
// of the course (sampled like ContactHeightDifference). A host on a steady
// grade deviates 0; a stretch with no run along the host has no grade and
// measures the plain change. The ramp's own heights do not count: its merge
// part follows the host (LevelMergeParts). nullopt when a height is
// unavailable (callers fail open).
[[nodiscard]] inline std::optional<float> HostContactGradeDeviation(std::span<const ManagedFloat3> courseFromJoin,
    std::span<const ManagedFloat3> hostCentreline, float contactMeters) noexcept {
    if (courseFromJoin.size() < 2 || hostCentreline.size() < 2 || !std::isfinite(contactMeters) ||
        contactMeters < 0 ||
        std::any_of(courseFromJoin.begin(), courseFromJoin.end(), [](const auto& p) { return !Finite(p); }))
        return std::nullopt;
    const float end = std::min(contactMeters, CourseLengthMeters(courseFromJoin));
    const auto surfaceAt = [&](float at) -> std::optional<HostSurfacePoint> {
        const auto p = PointAtArcMeters(courseFromJoin, at);
        return p ? HostSurfaceAt(hostCentreline, *p) : std::nullopt;
    };
    const auto base = HostSurfaceAt(hostCentreline, courseFromJoin.front());
    const auto last = surfaceAt(end);
    if (!base || !last) return std::nullopt;
    const float run = last->station - base->station;
    const float grade = std::abs(run) > 1e-3f ? (last->height - base->height) / run : 0.0f;
    std::optional<float> worst;
    const auto measure = [&](float at) {
        const auto host = surfaceAt(at);
        if (!host) return false;
        const float dy = host->height - (base->height + grade * (host->station - base->station));
        if (!std::isfinite(dy)) return false;
        if (!worst || std::abs(dy) > std::abs(*worst)) worst = dy;
        return true;
    };
    for (unsigned k = 0; k < MaximumContactHeightSteps; ++k) {
        const float at = ContactHeightStepMeters * static_cast<float>(k);
        if (at >= end) break;
        if (!measure(at)) return std::nullopt;
    }
    if (!measure(end)) return std::nullopt;
    return worst;
}

// ---- Merge part levelling (release list 2/5, user decision 2026-10-08) -----
// One end of a placed road whose merge part is levelled: a Taper end, its
// join, its contact stretch measured on the drawn course (MeasureTaperContact
// overlapMeters, arc from the join) and the host centreline (heights).
struct MergeLevelEnd final {
    bool active{};
    ManagedFloat3 join{};
    float contactMeters{};
    // Shortest merge part the grade limit may leave levelled (the taper
    // length L; the contact stretch when that is shorter).
    float minimumMeters{};
    std::span<const ManagedFloat3> hostCentreline;
};

// The builder's levelling limit for the merge parts of a GROUND road is the builder constant ROAD_MERGE_MAXIMUM_GRADE
// (no registry token: RA group B, RA_CONTRACT.md §7.1; the caller reads it). A bridge piece levels to its registry
// `$BRIDGE_MAXIMUM_GRADE` (maximumEndpointSlopePercent / 100) instead; the caller passes the limit to LevelMergeParts,
// which has no default. The shipped value equals the native bridge/tunnel slope limit (ValidateInfrastructurePlacement
// 14051D160): |normalized endpoint direction Y| <= 0.19, i.e. a rise of 0.19 / sqrt(1 - 0.19^2) metres per horizontal
// metre. Native judges only the endpoint chord, before the merge parts are levelled; LevelMergeParts keeps the
// levelled ramp within the limit (user 2026-10-08: a split-to-merge ramp became a rollercoaster).
// Above this many samples the grade limit is skipped (preview cost bound).
inline constexpr std::size_t MaximumGradeLimitedSamples = 2048;

struct MergeLevelResult final {
    std::size_t moved{};                    // samples moved by more than 1 mm
    std::array<float, 2> levelledMeters{};  // applied merge part per end, arc from its join (0 = none)
    float steepestGrade{};                  // signed, start to finish: levelled profile, or the refusing chord
    bool tooSteep{};                        // refused: samples untouched
};

// Levels the merge parts of a drawn road in place. samples are the native
// preview samples in start-to-finish order (ends[0] is the start, ends[1] the
// finish). Every sample within an active end's merge part takes the join
// height plus the host surface change since the join (HostSurfaceHeight; a
// level host gives a flat merge part); an end that is not levelled keeps its
// native height at its terminal sample; every other sample takes the height
// change (target minus native height) interpolated by arc length between
// those anchors, so the rest of the road takes the height change before the
// taper and a linear bridge ramp stays one straight grade from its merge part
// to its far end. X/Z never change.
// The merge part starts as the whole contact stretch. While a chord of the
// levelled profile is steeper than maximumGrade and than its native chord,
// the merge part next to that chord gives up its farthest sample, never below
// its minimumMeters. When it cannot give way the result is tooSteep and the
// samples stay native (the caller refuses the placement). An infinite
// maximumGrade levels the whole contact stretch unconditionally.
[[nodiscard]] inline MergeLevelResult LevelMergeParts(std::span<ManagedFloat3> samples,
    const std::array<MergeLevelEnd, 2>& ends, float maximumGrade) {
    MergeLevelResult result;
    const std::size_t n = samples.size();
    if (n < 2 || std::any_of(samples.begin(), samples.end(), [](const auto& p) { return !Finite(p); }))
        return result;
    std::vector<float> arc(n, 0.0f);
    for (std::size_t i = 1; i < n; ++i)
        arc[i] = arc[i - 1] + std::hypot(samples[i].x - samples[i - 1].x, samples[i].z - samples[i - 1].z);
    const float total = arc.back();
    if (!std::isfinite(total)) return result;
    struct EndData {
        bool active{};
        float base{};
        float stretch{};
        float minimum{};
        std::vector<float> fromJoin;
        std::vector<std::optional<float>> host;
    };
    std::array<EndData, 2> data{};
    bool anyActive{};
    for (std::size_t e = 0; e < 2; ++e) {
        const auto& end = ends[e];
        if (!end.active || !Finite(end.join) || !std::isfinite(end.contactMeters) || !(end.contactMeters > 0) ||
            end.hostCentreline.size() < 2) continue;
        // Heights follow the host surface relative to the join, so the merge
        // part meets the join (socket) height exactly.
        const auto base = HostSurfaceHeight(end.hostCentreline, end.join);
        if (!base) continue;
        auto& d = data[e];
        d.base = *base;
        d.stretch = end.contactMeters;
        d.minimum = std::isfinite(end.minimumMeters) ?
            std::clamp(end.minimumMeters, 0.0f, end.contactMeters) : end.contactMeters;
        const auto& terminal = e == 0 ? samples[0] : samples[n - 1];
        const float lead = std::hypot(terminal.x - end.join.x, terminal.z - end.join.z);
        d.fromJoin.resize(n);
        d.host.resize(n);
        for (std::size_t i = 0; i < n; ++i) {
            d.fromJoin[i] = lead + (e == 0 ? arc[i] : total - arc[i]);
            d.host[i] = HostSurfaceHeight(end.hostCentreline, samples[i]);
        }
        d.active = anyActive = true;
    }
    if (!anyActive) return result;
    std::vector<float> delta(n, 0.0f);
    // 0 = free, 1 = start merge part, 2 = finish merge part, 3 = fixed native end.
    std::vector<std::uint8_t> anchor(n, 0);
    const auto build = [&]() {
        std::fill(delta.begin(), delta.end(), 0.0f);
        std::fill(anchor.begin(), anchor.end(), std::uint8_t{});
        bool levelled{};
        for (std::size_t e = 0; e < 2; ++e) {
            const auto& d = data[e];
            if (!d.active) continue;
            for (std::size_t i = 0; i < n; ++i) {
                if (!(d.fromJoin[i] <= d.stretch) || anchor[i] || !d.host[i]) continue;
                delta[i] = *d.host[i] - d.base + ends[e].join.y - samples[i].y;
                anchor[i] = static_cast<std::uint8_t>(e + 1);
                levelled = true;
            }
        }
        if (!levelled) return false;
        // A terminal sample not levelled by its own end keeps its native
        // height (it meets that end's endpoint).
        for (std::size_t e = 0; e < 2; ++e) {
            const std::size_t i = e == 0 ? 0 : n - 1;
            if (anchor[i] == static_cast<std::uint8_t>(e + 1)) continue;
            delta[i] = 0.0f;
            anchor[i] = 3;
        }
        std::size_t previous = 0;
        for (std::size_t i = 1; i < n; ++i) {
            if (!anchor[i]) continue;
            const float span = arc[i] - arc[previous];
            for (std::size_t k = previous + 1; k < i; ++k) {
                const float t = span > 1e-6f ? std::clamp((arc[k] - arc[previous]) / span, 0.0f, 1.0f) : 0.0f;
                delta[k] = std::lerp(delta[previous], delta[i], t);
            }
            previous = i;
        }
        return true;
    };
    const auto grade = [&](std::size_t k, bool levelled) {
        const float run = arc[k] - arc[k - 1];
        if (!(run > 1e-3f)) return 0.0f;
        const float rise = samples[k].y - samples[k - 1].y + (levelled ? delta[k] - delta[k - 1] : 0.0f);
        return std::isfinite(rise) ? rise / run : 0.0f;
    };
    if (!build()) return result;
    const bool limited = std::isfinite(maximumGrade) && maximumGrade > 0 && n <= MaximumGradeLimitedSamples;
    for (std::size_t step = 0; limited; ++step) {
        // The steepest chord the levelling made too steep (native's own shape
        // never counts against it).
        std::size_t at = n;
        float worst{};
        for (std::size_t k = 1; k < n; ++k) {
            const float g = grade(k, true);
            if (std::abs(g) <= maximumGrade || std::abs(g) <= std::abs(grade(k, false)) + 1e-3f) continue;
            if (std::abs(g) > std::abs(worst)) { worst = g; at = k; }
        }
        if (at == n) break;
        // The merge parts bounding that chord's free run may give way.
        std::size_t lo = at - 1, hi = at;
        while (lo > 0 && !anchor[lo]) --lo;
        while (hi + 1 < n && !anchor[hi]) ++hi;
        const auto excess = [&](std::size_t e) -> std::optional<float> {
            const auto& d = data[e];
            const auto tag = static_cast<std::uint8_t>(e + 1);
            if (!d.active || (anchor[lo] != tag && anchor[hi] != tag)) return std::nullopt;
            for (std::size_t i = 0; i < n; ++i)
                if (anchor[i] == tag && d.fromJoin[i] > d.minimum) return d.stretch - d.minimum;
            return std::nullopt;
        };
        const auto a = excess(0), b = excess(1);
        if ((!a && !b) || step > 2 * n) {
            result.tooSteep = true;
            result.steepestGrade = worst;
            return result;
        }
        const std::size_t shrink = a && (!b || *a >= *b) ? 0 : 1;
        auto& d = data[shrink];
        const auto tag = static_cast<std::uint8_t>(shrink + 1);
        float farthest{}, next = d.minimum;
        for (std::size_t i = 0; i < n; ++i)
            if (anchor[i] == tag) farthest = std::max(farthest, d.fromJoin[i]);
        for (std::size_t i = 0; i < n; ++i)
            if (anchor[i] == tag && d.fromJoin[i] < farthest) next = std::max(next, d.fromJoin[i]);
        d.stretch = next;
        if (!build()) return result;
    }
    for (std::size_t e = 0; e < 2; ++e) {
        for (std::size_t i = 0; i < n; ++i)
            if (anchor[i] == static_cast<std::uint8_t>(e + 1))
                result.levelledMeters[e] = std::max(result.levelledMeters[e], data[e].fromJoin[i]);
    }
    for (std::size_t k = 1; k < n; ++k) {
        const float g = grade(k, true);
        if (std::abs(g) > std::abs(result.steepestGrade)) result.steepestGrade = g;
    }
    for (std::size_t i = 0; i < n; ++i) {
        if (!std::isfinite(delta[i]) || delta[i] == 0.0f) continue;
        samples[i].y += delta[i];
        if (std::abs(delta[i]) > 1e-3f) ++result.moved;
    }
    return result;
}

}  // namespace wo_infrastructure::builder::lane_merge
