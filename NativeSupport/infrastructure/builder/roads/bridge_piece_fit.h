#pragma once

#include "builder/roads/managed_piece_refit.h"

#include <algorithm>
#include <cmath>
#include <cstddef>
#include <limits>
#include <numbers>
#include <optional>
#include <span>
#include <vector>

// Smooth bridge curves, stage 1 (smooth_curves_research.json "recommended"):
// outer-face refit of the mod's copies of native curved deck spans and their
// side walls. 140552090's curved branch places one rigid piece per sample gap,
// centred on the gap, turned along it in 3D (yaw and pitch, roll 0) and
// stretched to 1.25 x gap, so each bend leaves a notch on the outside and a
// tooth on the inside. Here every piece end at a joint is moved along the
// piece's own axis onto the 3D mitre plane between the two gaps, far enough
// that the piece's outermost box corner reaches it; neighbouring outer faces
// then meet and the inner remainder lies inside the next piece. Only the
// length and the position along the axis change: mesh, rotation and X/Y scale
// stay native. The result is a polygon like the asphalt, not an arc.
// Pure math; the node rebuild lives in c3d_node_runtime (RebuildClonedNode).
namespace wo_infrastructure::builder::segment_ownership::bridge_piece_fit {

inline constexpr std::size_t NoDeck = std::numeric_limits<std::size_t>::max();

struct LocalBox {
    ManagedFloat3 minimum, maximum;
};

// One copied node: T(0) and the scaled axes T(e_k) - T(0) of its PRS, plus
// its mesh part boxes in local coordinates. Decks leave `deck` at NoDeck;
// a side wall names the index of its deck span in the same input.
struct FitPiece {
    ManagedFloat3 origin, axisX, axisY, axisZ;
    std::vector<LocalBox> parts;
    std::size_t deck{NoDeck};
};

struct FitOptions {
    // Deck gap ends closer than this form a joint (orientation-agnostic).
    float pairToleranceMeters{0.02f};
    // Fail closed per joint above this 3D angle between the two gaps.
    float maximumJointDegrees{35.0f};
    // Fail closed when any piece at a joint would be shorter than this part
    // of its deck's gap (each half at least half of it).
    float minimumFittedFraction{0.25f};
    // Extra length past the mitre against hairline cracks.
    float overlapMeters{0.015f};
    // Keep the native end wherever it already reaches the mitre and the
    // leftover tooth ((native - mitre) x sin(angle)) stays below the budget.
    bool toothBudget{true};
    float toothBudgetMeters{0.01f};
    // 140552090 scales each piece to 1.25 x gap / mesh Z extent.
    float nativeStretch{1.25f};
};

struct PieceFit {
    bool changed{};
    float zMin{}, zMax{};  // mesh local Z box (union of parts)
    float lo{}, hi{};      // fitted local Z range, mapped onto [zMin, zMax]
    PieceRefit refit;      // valid when changed
};

struct JointFit {
    std::size_t deckA{NoDeck}, deckB{NoDeck};
    bool fitted{};
    float angleDegrees{};
    ManagedFloat3 point;
};

struct FitReport {
    std::vector<PieceFit> pieces;  // one per input piece, same order
    std::vector<JointFit> joints;
    std::size_t fittedJoints{}, failedJoints{};
};

namespace detail {

struct D3 { double x{}, y{}, z{}; };
inline D3 From(const ManagedFloat3& v) noexcept { return {v.x, v.y, v.z}; }
inline ManagedFloat3 ToFloat(const D3& v) noexcept {
    return {static_cast<float>(v.x), static_cast<float>(v.y), static_cast<float>(v.z)};
}
inline D3 operator+(const D3& a, const D3& b) noexcept { return {a.x+b.x, a.y+b.y, a.z+b.z}; }
inline D3 operator-(const D3& a, const D3& b) noexcept { return {a.x-b.x, a.y-b.y, a.z-b.z}; }
inline D3 operator*(const D3& a, const double s) noexcept { return {a.x*s, a.y*s, a.z*s}; }
inline double Dot(const D3& a, const D3& b) noexcept { return a.x*b.x+a.y*b.y+a.z*b.z; }
inline double Length(const D3& a) noexcept { return std::sqrt(Dot(a, a)); }
inline bool Finite(const D3& a) noexcept {
    return std::isfinite(a.x) && std::isfinite(a.y) && std::isfinite(a.z);
}

struct Geometry {
    bool valid{};
    D3 origin, axisX, axisY, axisZ, unit;
    double length{}, zMin{}, zMax{};
};

// Valid piece: finite values, non-empty part boxes, non-degenerate axes,
// Z orthogonal to X and Y within 1%, Y pointing up (roll 0 pieces) and a
// non-empty local Z range.
inline Geometry Analyse(const FitPiece& piece) noexcept {
    Geometry g;
    g.origin = From(piece.origin);
    g.axisX = From(piece.axisX); g.axisY = From(piece.axisY); g.axisZ = From(piece.axisZ);
    if (!Finite(g.origin) || !Finite(g.axisX) || !Finite(g.axisY) || !Finite(g.axisZ) ||
        piece.parts.empty()) return g;
    double zMin = std::numeric_limits<double>::infinity(), zMax = -zMin;
    for (const auto& part : piece.parts) {
        const D3 low = From(part.minimum), high = From(part.maximum);
        if (!Finite(low) || !Finite(high) || high.x < low.x || high.y < low.y || high.z < low.z)
            return g;
        zMin = std::min(zMin, low.z); zMax = std::max(zMax, high.z);
    }
    const double x = Length(g.axisX), y = Length(g.axisY), z = Length(g.axisZ);
    if (!(x > 0.0001) || !(y > 0.0001) || !(z > 0.0001) || !(zMax - zMin > 0.0001)) return g;
    if (!(std::abs(Dot(g.axisX, g.axisZ)) <= 0.01*x*z) ||
        !(std::abs(Dot(g.axisY, g.axisZ)) <= 0.01*y*z) || !(g.axisY.y > 0.5*y)) return g;
    g.length = z; g.unit = g.axisZ*(1.0/z);
    g.zMin = zMin; g.zMax = zMax;
    g.valid = true;
    return g;
}

inline D3 Corner(const Geometry& g, const LocalBox& part, const unsigned corner) noexcept {
    const double x = corner & 1 ? part.maximum.x : part.minimum.x;
    const double y = corner & 2 ? part.maximum.y : part.minimum.y;
    const double z = corner & 4 ? part.maximum.z : part.minimum.z;
    return g.origin + g.axisX*x + g.axisY*y + g.axisZ*z;
}

struct DeckEnd {
    std::size_t piece{};
    D3 point;      // gap end: origin +/- unit x gap/2
    D3 toward;     // unit direction from the piece towards this end
};

struct PendingEnd {
    std::size_t piece{};
    bool hiSide{};
    double z{};
};

}  // namespace detail

// Rebuild values for a piece whose local Z range [lo, hi] is mapped onto the
// mesh's [zMin, zMax]; lo/hi may lie outside the mesh box (extension):
//   Z' = Z (hi-lo)/(zMax-zMin);  O' = O + Z lo - Z' zMin.
// Rotation and the X/Y scale stay native; forward is the unit local Z.
[[nodiscard]] inline std::optional<PieceRefit> ExtendAlongZ(const FitPiece& piece,
    const float lo, const float hi) noexcept {
    using namespace detail;
    const auto g = Analyse(piece);
    if (!g.valid || !std::isfinite(lo) || !std::isfinite(hi) || !(hi - lo > 0.000001f)) return std::nullopt;
    const D3 refitZ = g.axisZ*((double(hi) - lo)/(g.zMax - g.zMin));
    PieceRefit result;
    const D3 low = g.origin + g.axisZ*lo, high = g.origin + g.axisZ*hi;
    result.expectedLo = ToFloat(low);
    result.expectedHi = ToFloat(high);
    result.position = ToFloat(low - refitZ*g.zMin);
    result.forward = ToFloat(g.unit);
    result.scale = {static_cast<float>(Length(g.axisX)), static_cast<float>(Length(g.axisY)),
        static_cast<float>(Length(refitZ))};
    if (!Finite(From(result.position)) || !Finite(From(result.forward)) || !Finite(From(result.scale)) ||
        !(result.scale.z > 0.000001f)) return std::nullopt;
    return result;
}

// Joint-by-joint outer-face fit (smooth_curves_research.json, steps a-i).
//  a. decks are the input pieces with deck == NoDeck; walls follow their deck;
//  b. a deck's gap is |Z| x zExtent / 1.25 and its gap ends are O -/+ u gap/2;
//  c. two ends of different decks within pairToleranceMeters (and no other
//     candidate) form joint S; an unpaired end is a terminal and stays native;
//  d. with w the unit direction from each deck towards S, the angle between
//     the gaps is acos(-wA.wB) and the mitre plane through S has the normal
//     n = (wA - wB)/|wA - wB| on A's side (and -n on B's side);
//  e. for every piece P at the joint (deck and walls, axis wP) each box
//     corner q reaches the mitre at wP.(q-S) - n.(q-S)/(n.wP) along wP; the
//     end goes to the largest of these plus the overlap (inner walls get a
//     negative value and become shorter), or keeps its native end under the
//     tooth budget;
//  g. the joint fails closed (all its pieces keep their native ends) on a
//     non-finite value, an angle above the limit, an invalid or skewed wall,
//     or a fitted piece half shorter than half the minimum fitted fraction.
// Allocates; callers on noexcept paths catch.
[[nodiscard]] inline FitReport FitBridgePieces(const std::span<const FitPiece> pieces,
    const FitOptions& options = {}) {
    using namespace detail;
    FitReport report;
    const std::size_t count = pieces.size();
    report.pieces.resize(count);
    std::vector<Geometry> geometry(count);
    std::vector<std::vector<std::size_t>> walls(count);
    for (std::size_t i = 0; i < count; ++i) {
        geometry[i] = Analyse(pieces[i]);
        auto& fit = report.pieces[i];
        if (geometry[i].valid) {
            fit.zMin = static_cast<float>(geometry[i].zMin); fit.zMax = static_cast<float>(geometry[i].zMax);
            fit.lo = fit.zMin; fit.hi = fit.zMax;
        }
        const auto deck = pieces[i].deck;
        if (deck != NoDeck && deck < count && deck != i && pieces[deck].deck == NoDeck)
            walls[deck].push_back(i);
    }
    if (!(options.nativeStretch > 0.0f) || !(options.pairToleranceMeters >= 0.0f)) return report;

    std::vector<DeckEnd> ends;
    std::vector<double> gaps(count);
    for (std::size_t i = 0; i < count; ++i) {
        const auto& g = geometry[i];
        if (pieces[i].deck != NoDeck || !g.valid) continue;
        gaps[i] = g.length*(g.zMax - g.zMin)/options.nativeStretch;
        if (!std::isfinite(gaps[i]) || !(gaps[i] > 0.0001)) continue;
        ends.push_back({i, g.origin - g.unit*(gaps[i]*0.5), g.unit*-1.0});
        ends.push_back({i, g.origin + g.unit*(gaps[i]*0.5), g.unit});
    }
    constexpr std::size_t None = std::numeric_limits<std::size_t>::max();
    std::vector<std::size_t> partner(ends.size(), None);
    const double tolerance = options.pairToleranceMeters;
    for (std::size_t e = 0; e < ends.size(); ++e) {
        std::size_t found = None, candidates = 0;
        for (std::size_t f = 0; f < ends.size(); ++f) {
            if (ends[f].piece == ends[e].piece) continue;
            if (Length(ends[f].point - ends[e].point) <= tolerance) { ++candidates; found = f; }
        }
        if (candidates == 1) partner[e] = found;
    }

    const double maximumAngle = double(options.maximumJointDegrees)*std::numbers::pi/180.0;
    for (std::size_t e = 0; e < ends.size(); ++e) {
        const auto f = partner[e];
        if (f == None || f < e || partner[f] != e) continue;
        const auto& endA = ends[e];
        const auto& endB = ends[f];
        JointFit joint;
        joint.deckA = endA.piece; joint.deckB = endB.piece;
        const D3 s = (endA.point + endB.point)*0.5;
        joint.point = ToFloat(s);
        const double cosine = std::clamp(-Dot(endA.toward, endB.toward), -1.0, 1.0);
        const double angle = std::acos(cosine);
        joint.angleDegrees = static_cast<float>(angle*180.0/std::numbers::pi);
        const D3 difference = endA.toward - endB.toward;
        const double differenceLength = Length(difference);
        bool ok = Finite(s) && std::isfinite(angle) && angle <= maximumAngle && differenceLength > 0.000001;
        std::vector<PendingEnd> pending;
        if (ok) {
            const D3 normalA = difference*(1.0/differenceLength);
            const double sine = std::sqrt(std::max(0.0, 1.0 - cosine*cosine));
            for (unsigned side = 0; side < 2 && ok; ++side) {
                const auto& end = side ? endB : endA;
                const D3 normal = side ? normalA*-1.0 : normalA;
                const double minimumHalf = 0.5*double(options.minimumFittedFraction)*gaps[end.piece];
                std::vector<std::size_t> members{end.piece};
                members.insert(members.end(), walls[end.piece].begin(), walls[end.piece].end());
                for (const auto piece : members) {
                    const auto& g = geometry[piece];
                    if (!g.valid) { ok = false; break; }
                    const D3 w = Dot(g.unit, end.toward) >= 0.0 ? g.unit : g.unit*-1.0;
                    const double along = Dot(w, normal);
                    // Walls are offset copies of their deck's node: same axis.
                    if (!(Dot(w, end.toward) >= 0.999) || !(along > 0.1)) { ok = false; break; }
                    double mitre = -std::numeric_limits<double>::infinity();
                    for (const auto& part : pieces[piece].parts) for (unsigned corner = 0; corner < 8; ++corner) {
                        const D3 r = Corner(g, part, corner) - s;
                        mitre = std::max(mitre, Dot(w, r) - Dot(normal, r)/along);
                    }
                    const double wz = Dot(w, g.axisZ);
                    const bool hiSide = wz > 0.0;
                    const double nativeZ = hiSide ? g.zMax : g.zMin;
                    const double base = Dot(w, g.origin - s);
                    const double native = base + wz*nativeZ;
                    const bool keep = options.toothBudget && native >= mitre &&
                        (native - mitre)*sine < options.toothBudgetMeters;
                    const double target = keep ? native : mitre + options.overlapMeters;
                    const double z = keep ? nativeZ : (target - base)/wz;
                    if (!std::isfinite(mitre) || !std::isfinite(target) || !std::isfinite(z) ||
                        std::abs(wz) < 0.000001 || !(target - base >= minimumHalf)) { ok = false; break; }
                    pending.push_back({piece, hiSide, z});
                }
            }
        }
        joint.fitted = ok;
        if (ok) {
            for (const auto& end : pending) {
                auto& fit = report.pieces[end.piece];
                (end.hiSide ? fit.hi : fit.lo) = static_cast<float>(end.z);
            }
            ++report.fittedJoints;
        } else {
            ++report.failedJoints;
        }
        report.joints.push_back(joint);
    }

    for (std::size_t i = 0; i < count; ++i) {
        auto& fit = report.pieces[i];
        if (!geometry[i].valid || (fit.lo == fit.zMin && fit.hi == fit.zMax)) continue;
        const auto refit = ExtendAlongZ(pieces[i], fit.lo, fit.hi);
        if (!refit) { fit.lo = fit.zMin; fit.hi = fit.zMax; continue; }
        fit.refit = *refit;
        fit.changed = true;
    }
    return report;
}

}  // namespace wo_infrastructure::builder::segment_ownership::bridge_piece_fit
