#include "builder/families/rail/rail_metro_walls.h"

#include "builder/families/rail/rail_constants.h"

#include <cmath>

// F6b worker M: the pure geometry of the two metro wall blocks of 140552090 (see rail_metro_walls.h
// for scope, gates and native addresses). Pure C++20: no Windows or native headers, no allocation,
// deterministic. The native C3D calls (normalize, 140573CD0, 140575720) arrive as callbacks.
//
// The C3DVECTOR3 operators the native calls (C3DDLL64 SHA-256 65fcb684...1516) are per-component SSE
// scalar operations (??D vector * scalar, ??Y +=, ??Z -=, ??H +, ??G negation = sign flip); they are
// written out in the same operation order. Frame slots of the native, for review against the
// disassembly (rbp-relative): block 1 points P0 [+0x280] P1 [+0x2B8] P2 [+0x2F8] P3 [+0x3C0], each a
// 0x30 vertex (position, normal +0xC, tangent +0x18, uvw +0x24); directions [+0x120] and [+0x328]
// (the first, normalized), [+0x1F8] (the second); perpendiculars [+0x5C0] and [+0x5E0]; the ring
// counter [rbp-0x18], the pass counter [rbp-0x38], the crossing result [rbp-0x80], the scratch byte
// [rbp-0x7B]. Block 2 points A [+0x450] A' [+0x4B0] B [+0x3F0] B' [+0x550]; directions [+0x270] and
// [+0x368], [+0x1E8]; perpendiculars [+0x238] and [+0x228]; the ring counter [rbp-0x34], the strip
// counter k [rbp-0x18]. xmm8 = 0, xmm9 = 1, xmm11 = -1 (block 1's down tangent), xmm13 = 0.5 at
// block 2 (the decompile shows the constant arguments).

namespace wo_infrastructure::builder::builder_core::family::rail::metro_walls {
namespace {

Vec3 Add(const Vec3& a, const Vec3& b) noexcept {
    return Vec3{a.x + b.x, a.y + b.y, a.z + b.z};
}

Vec3 Neg(const Vec3& a) noexcept {
    return Vec3{-a.x, -a.y, -a.z};
}

Vec3 Scale(const Vec3& a, float s) noexcept {
    return Vec3{a.x * s, a.y * s, a.z * s};
}

Vec3 Sample(const Env& env, std::int32_t index) noexcept {
    const NativeSample& s = env.samples[index];
    return Vec3{s.x, s.y, s.z};
}

// std::find over the unique partner vector (14008F430), then push_back (1400B0E90).
bool AddPartner(MetroWallCounts& counts, void* partner) noexcept {
    for (std::uint32_t i = 0; i < counts.partnerCount; ++i)
        if (counts.partners[i] == partner) return true;
    if (counts.partnerCount >= MaximumPartners) return false;
    counts.partners[counts.partnerCount++] = partner;
    return true;
}

bool Usable(const Env& env) noexcept {
    return env.samples && env.normalize && env.emit && (!env.searchPartners || env.crossingFix || env.crossingCount == 0);
}

// ---- block 1 -----------------------------------------------------------------------------------

struct Corner final {
    Vec3 position;
    float u;
    float v;
};

void EmitCorner(const Env& env, Stream stream, const Corner& corner, const Vec3& normal, const Vec3& tangent) noexcept {
    env.emit(env.context, stream, Vertex{corner.position, normal, tangent, corner.u, corner.v, 1.0f});
}

}  // namespace

std::optional<Shape> ShapeOf(float wallOffset, float wallHeight, float wallVerticalOffset, float stripLowerHeight,
    float stripUpperHeight, float stripInnerOffset, float stripOuterOffset, const char* site) noexcept {
    Shape shape;
    shape.wallLateral = wallOffset;
    shape.wallLift = wallHeight;
    shape.wallDrop = wallVerticalOffset;
    shape.stripLow = stripLowerHeight;
    shape.stripHigh = stripUpperHeight;
    shape.stripInner = stripInnerOffset;
    shape.stripOuter = stripOuterOffset;
    constant_reader::Reader reader(site);
    reader.Float(constants::Key::METRO_STRIP_TEXTURE_U_MID, shape.uHalf);
    reader.Int(constants::Key::METRO_CROSSING_WINDOW, shape.crossingWindow, 0, 1 << 16);
    if (!reader.Ok()) return std::nullopt;
    for (const float value : {shape.wallLateral, shape.wallLift, shape.wallDrop, shape.stripLow, shape.stripHigh,
             shape.stripInner, shape.stripOuter})
        if (!std::isfinite(value)) return std::nullopt;
    return shape;
}

Gate GateOf(std::int32_t family, Form form, bool metroFlag) noexcept {
    Gate gate{};
    gate.block1 = family == RailFamily && form == Form::Ground && metroFlag;   // 1405579A5 / 1405579B2
    gate.block2 = family == RailFamily && metroFlag;                          // 140558B3B / 140558B48
    gate.block2Stream = form == Form::Tunnel ? Stream::Deck : Stream::Strip;   // 140559868
    return gate;
}

Vec3 Cross(const Vec3& a, const Vec3& b) noexcept {
    return Vec3{a.y * b.z - a.z * b.y, a.z * b.x - a.x * b.z, a.x * b.y - a.y * b.x};
}

RingSpan RingAt(const Env& env, std::int32_t ring) noexcept {
    RingSpan span{};
    const std::int32_t n = env.count;
    if (ring == -1) {
        // End point 0 -> sample 0; the following direction is sample 0 -> sample 1 (140557B54..140557E16).
        span.cur = env.start;
        span.next = Sample(env, 0);
        span.direction = Add(Neg(span.cur), span.next);
        span.following = n > 1 ? Add(Neg(Sample(env, 0)), Sample(env, 1)) : span.direction;
    } else if (ring == n - 1) {
        // The last sample -> end point 1 (140557BA6..140557CCD): nothing follows.
        span.cur = Sample(env, ring);
        span.next = env.end;
        span.direction = Add(Neg(span.cur), span.next);
        span.following = span.direction;
    } else {
        // Sample i -> sample i + 1; the following direction needs sample i + 2 (140557D84..140557E16).
        span.cur = Sample(env, ring);
        span.next = Sample(env, ring + 1);
        span.direction = Add(Neg(span.cur), span.next);
        span.following = ring + 2 < n ? Add(Neg(Sample(env, ring + 1)), Sample(env, ring + 2)) : span.direction;
    }
    return span;
}

bool RunWall(const Env& env, MetroWallCounts& counts) noexcept {
    if (env.count <= 0 || !Usable(env)) return env.count <= 0;
    const Vec3 down{0.0f, -1.0f, 0.0f};
    const Vec3 up{0.0f, 1.0f, 0.0f};

    // 140557A30..140558B2C: the pass counter runs 0, 2 (step 2, < 4); pass < 2 adds the side offset,
    // pass 2 subtracts it (140557EED).
    for (std::int32_t pass = 0; pass < 4; pass += 2) {
        for (std::int32_t ring = -1; ring < env.count; ++ring) {
            const RingSpan span = RingAt(env, ring);
            Vec3 p0 = span.cur;
            Vec3 p1 = Vec3{span.cur.x, span.cur.y + env.shape.wallLift, span.cur.z};       // 140557AA3 / 140557C22 / 140557D1F
            Vec3 p2 = span.next;
            Vec3 p3 = Vec3{span.next.x, span.next.y + env.shape.wallLift, span.next.z};

            const Vec3 d = env.normalize(env.context, span.direction);           // [rbp+0x120]
            const Vec3 dCopy = env.normalize(env.context, span.direction);       // [rbp+0x328]
            const Vec3 dNext = env.normalize(env.context, span.following);       // [rbp+0x1F8]
            const Vec3 perpCur{dCopy.z, 0.0f, -dCopy.x};                         // [rbp+0x5C0]
            const Vec3 perpNext{dNext.z, 0.0f, -dNext.x};                        // [rbp+0x5E0]
            const Vec3 sideCur = Scale(perpCur, env.shape.wallLateral);
            const Vec3 sideNext = Scale(perpNext, env.shape.wallLateral);
            if (pass < 2) {
                p0 = Add(p0, sideCur);
                p1 = Add(p1, sideCur);
                p2 = Add(p2, sideNext);
                p3 = Add(p3, sideNext);
            } else {
                p0 = Vec3{p0.x - sideCur.x, p0.y - sideCur.y, p0.z - sideCur.z};
                p1 = Vec3{p1.x - sideCur.x, p1.y - sideCur.y, p1.z - sideCur.z};
                p2 = Vec3{p2.x - sideNext.x, p2.y - sideNext.y, p2.z - sideNext.z};
                p3 = Vec3{p3.x - sideNext.x, p3.y - sideNext.y, p3.z - sideNext.z};
            }
            p0.y = p0.y + env.shape.wallDrop;                                    // 140558020
            p1.y = p1.y + env.shape.wallDrop;
            p2.y = p2.y + env.shape.wallDrop;
            p3.y = p3.y + env.shape.wallDrop;

            // The partner search (140558677..140558814; scratch 0): last record first, the first record
            // whose 140573CD0 answers non-zero ends the search. 1 moves the start side to the
            // intersection (x, z of P0 and P1), 2 the end side (P2, P3); anything else drops the ring.
            bool dropRing = false;
            if (env.searchPartners) {
                for (std::int32_t j = env.crossingCount - 1; j >= 0; --j) {
                    const Crossing& crossing = env.crossings[j];
                    if (!crossing.wallPartner) continue;
                    Vec3 out{};
                    const std::int32_t result = env.crossingFix(env.context, crossing.partner, p0, p2, out,
                        crossing.first, crossing.last);
                    if (result == 0) continue;
                    if (!AddPartner(counts, crossing.partner)) return false;
                    if (result == 1) {
                        p0.x = out.x;
                        p0.z = out.z;
                        p1.x = out.x;
                        p1.z = out.z;
                    } else if (result == 2) {
                        p2.x = out.x;
                        p2.z = out.z;
                        p3.x = out.x;
                        p3.z = out.z;
                    } else {
                        dropRing = true;   // 140558B00: no quad for this ring and pass
                    }
                    break;
                }
            }
            if (dropRing) continue;

            // Wall texture coordinates by ring parity (ring -1 counts as odd): 14055811D..1405581D1.
            const bool odd = (ring & 1) != 0;
            const Corner c0{p0, odd ? 0.0f : 1.0f, 1.0f};
            const Corner c2{p2, odd ? 1.0f : 0.0f, 1.0f};
            const Corner c1{p1, odd ? 0.0f : 1.0f, 0.0f};
            const Corner c3{p3, odd ? 1.0f : 0.0f, 0.0f};

            // Quad A, tangent (0,-1,0): P1 P0 P2 P1 P2 P3 (140558814..140558870).
            const Vec3 normalA = Cross(down, d);
            EmitCorner(env, Stream::Deck, c1, normalA, down);
            EmitCorner(env, Stream::Deck, c0, normalA, down);
            EmitCorner(env, Stream::Deck, c2, normalA, down);
            EmitCorner(env, Stream::Deck, c1, normalA, down);
            EmitCorner(env, Stream::Deck, c2, normalA, down);
            EmitCorner(env, Stream::Deck, c3, normalA, down);
            // Quad B, tangent (0,1,0): P0 P1 P2 P1 P3 P2 (140558AA9..140558AF4).
            const Vec3 normalB = Cross(up, d);
            EmitCorner(env, Stream::Deck, c0, normalB, up);
            EmitCorner(env, Stream::Deck, c1, normalB, up);
            EmitCorner(env, Stream::Deck, c2, normalB, up);
            EmitCorner(env, Stream::Deck, c1, normalB, up);
            EmitCorner(env, Stream::Deck, c3, normalB, up);
            EmitCorner(env, Stream::Deck, c2, normalB, up);
            counts.block1Vertices += 12;
        }
    }
    return true;
}

// ---- block 2 -----------------------------------------------------------------------------------

bool RunStrip(const Env& env, Stream stream, MetroWallCounts& counts) noexcept {
    counts.block2Stream = stream;
    if (env.count <= 0 || !Usable(env)) return env.count <= 0;

    for (std::int32_t ring = -1; ring < env.count; ++ring) {
        const bool odd = (ring & 1) != 0;                // test byte [rbp-0x34], 1; ring -1 is odd
        for (std::int32_t k = 0; k < 3; ++k) {           // 140558BE0..140559947: the strip counter
            const RingSpan span = RingAt(env, ring);
            Vec3 a = span.cur;                           // A  [rbp+0x450]
            Vec3 a2 = span.cur;                          // A' [rbp+0x4B0]
            Vec3 b = span.next;                          // B  [rbp+0x3F0]
            Vec3 b2 = span.next;                         // B' [rbp+0x550]

            // 140558F52..140558FB7: k = 0, 1 raise A and B by 0.24, k = 2 by 0.42; A' and B' always 0.42.
            const float lift = k < 2 ? env.shape.stripLow : env.shape.stripHigh;
            a.y = a.y + lift;
            b.y = b.y + lift;
            a2.y = a2.y + env.shape.stripHigh;
            b2.y = b2.y + env.shape.stripHigh;

            const Vec3 d = env.normalize(env.context, span.direction);            // [rbp+0x270]
            const Vec3 dCopy = env.normalize(env.context, span.direction);        // [rbp+0x368]
            const Vec3 dNext = env.normalize(env.context, span.following);        // [rbp+0x1E8]
            const Vec3 perpCur{dCopy.z, 0.0f, -dCopy.x};                          // [rbp+0x238]
            const Vec3 perpNext{dNext.z, 0.0f, -dNext.x};                         // [rbp+0x228]

            // Lateral offsets and normals (140559066..140559444). One side only: the points move
            // against the perpendicular.
            Vec3 nA{};
            Vec3 nA2{};
            Vec3 nB{};
            Vec3 nB2{};
            const auto shift = [](Vec3& point, const Vec3& perpendicular, float amount) noexcept {
                const Vec3 offset = Scale(perpendicular, amount);
                point = Vec3{point.x - offset.x, point.y - offset.y, point.z - offset.z};
            };
            if (k == 0) {
                shift(a, perpCur, env.shape.stripOuter);
                shift(a2, perpCur, env.shape.stripOuter);
                shift(b, perpNext, env.shape.stripOuter);
                shift(b2, perpNext, env.shape.stripOuter);
                nA = Neg(perpCur);
                nA2 = Neg(perpCur);
                nB = Neg(perpNext);
                nB2 = Neg(perpNext);
            } else if (k == 1) {
                shift(a, perpCur, env.shape.stripInner);
                shift(a2, perpCur, env.shape.stripInner);
                shift(b, perpNext, env.shape.stripInner);
                shift(b2, perpNext, env.shape.stripInner);
                nA = perpCur;
                nA2 = perpCur;
                nB = perpNext;
                nB2 = perpNext;
            } else {
                shift(a, perpCur, env.shape.stripInner);
                shift(a2, perpCur, env.shape.stripOuter);
                shift(b, perpNext, env.shape.stripInner);
                shift(b2, perpNext, env.shape.stripOuter);
                nA = nA2 = nB = nB2 = Vec3{0.0f, 1.0f, 0.0f};
            }
            const Vec3 tA = Cross(d, nA);                // 1405593D8..140559429
            const Vec3 tA2 = Cross(d, nA2);
            const Vec3 tB = Cross(d, nB);
            const Vec3 tB2 = Cross(d, nB2);

            // Texture coordinates (140559444..14055968F), v running 0 -> 1 along an odd ring, 1 -> 0 on
            // an even one; u 1 / 0.5 on the vertical strips and 0.5 / 0 on the top.
            const float uA = k < 2 ? 1.0f : env.shape.uHalf;
            const float uA2 = k < 2 ? env.shape.uHalf : 0.0f;
            const float vA = odd ? 0.0f : 1.0f;
            const float vB = odd ? 1.0f : 0.0f;

            // The partner search, once per ring at k = 0 (140559695: test ebx), every record last to
            // first and not stopped by a hit; 1 / 2 move the start / end side, anything else drops the
            // whole ring (140559954).
            if (k == 0 && env.searchPartners) {
                bool dropRing = false;
                for (std::int32_t j = env.crossingCount - 1; j >= 0; --j) {
                    const Crossing& crossing = env.crossings[j];
                    if (!crossing.stripPartner) continue;
                    Vec3 out{};
                    const std::int32_t result = env.crossingFix(env.context, crossing.partner, a, b, out,
                        crossing.first, crossing.last);
                    if (result == 0) continue;
                    if (!AddPartner(counts, crossing.partner)) return false;
                    if (result == 1) {
                        a.x = out.x;
                        a.z = out.z;
                        a2.x = out.x;
                        a2.z = out.z;
                    } else if (result == 2) {
                        b.x = out.x;
                        b.z = out.z;
                        b2.x = out.x;
                        b2.z = out.z;
                    } else {
                        dropRing = true;
                        break;
                    }
                }
                if (dropRing) break;
            }

            const Vertex va{a, nA, tA, uA, vA, 1.0f};
            const Vertex va2{a2, nA2, tA2, uA2, vA, 1.0f};
            const Vertex vb{b, nB, tB, uA, vB, 1.0f};
            const Vertex vb2{b2, nB2, tB2, uA2, vB, 1.0f};
            // A' A B A' B B' (140559868..140559936 for the deck, 1405598D0.. for the strip).
            env.emit(env.context, stream, va2);
            env.emit(env.context, stream, va);
            env.emit(env.context, stream, vb);
            env.emit(env.context, stream, va2);
            env.emit(env.context, stream, vb);
            env.emit(env.context, stream, vb2);
            counts.block2Vertices += 6;
        }
    }
    return true;
}

}  // namespace wo_infrastructure::builder::builder_core::family::rail::metro_walls
