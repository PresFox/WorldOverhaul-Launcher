// The water calculation four cells at a time, for a processor without AVX2 (flow.cpp).
#include "flow_kernel.h"

#include <immintrin.h>

namespace world_overhaul::water::kernel {
namespace {

struct Four {
    static constexpr int Width = 4;
    __m128 v;
    Four(const __m128 value) : v(value) {}
    explicit Four(const float value) : v(_mm_set1_ps(value)) {}
    static Four Load(const float* const from) { return _mm_loadu_ps(from); }
    void Store(float* const to) const { _mm_storeu_ps(to, v); }
};
inline Four operator+(const Four a, const Four b) { return _mm_add_ps(a.v, b.v); }
inline Four operator-(const Four a, const Four b) { return _mm_sub_ps(a.v, b.v); }
inline Four operator*(const Four a, const Four b) { return _mm_mul_ps(a.v, b.v); }
inline Four operator/(const Four a, const Four b) { return _mm_div_ps(a.v, b.v); }
inline Four Min(const Four a, const Four b) { return _mm_min_ps(a.v, b.v); }
inline Four Max(const Four a, const Four b) { return _mm_max_ps(a.v, b.v); }
inline Four Greater(const Four a, const Four b) { return _mm_cmpgt_ps(a.v, b.v); }
inline Four And(const Four a, const Four b) { return _mm_and_ps(a.v, b.v); }
inline Four Abs(const Four a) { return _mm_andnot_ps(_mm_set1_ps(-0.0f), a.v); }
inline Four SquareRoot(const Four a) { return _mm_sqrt_ps(a.v); }
inline Four CubeRoot(const Four a) { return _mm_cbrt_ps(a.v); }

#include "flow_kernel.inl"

}  // namespace

extern const Kernel Sse2 = {&Flows<Four>, &Depths<Four>};

}  // namespace world_overhaul::water::kernel
