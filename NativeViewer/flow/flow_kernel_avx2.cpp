// The water calculation eight cells at a time. This file is compiled with /arch:AVX2 and only used on a processor that has it (flow.cpp).
#include "flow_kernel.h"

#include <immintrin.h>

namespace world_overhaul::water::kernel {
namespace {

struct Eight {
    static constexpr int Width = 8;
    __m256 v;
    Eight(const __m256 value) : v(value) {}
    explicit Eight(const float value) : v(_mm256_set1_ps(value)) {}
    static Eight Load(const float* const from) { return _mm256_loadu_ps(from); }
    void Store(float* const to) const { _mm256_storeu_ps(to, v); }
};
inline Eight operator+(const Eight a, const Eight b) { return _mm256_add_ps(a.v, b.v); }
inline Eight operator-(const Eight a, const Eight b) { return _mm256_sub_ps(a.v, b.v); }
inline Eight operator*(const Eight a, const Eight b) { return _mm256_mul_ps(a.v, b.v); }
inline Eight operator/(const Eight a, const Eight b) { return _mm256_div_ps(a.v, b.v); }
inline Eight Min(const Eight a, const Eight b) { return _mm256_min_ps(a.v, b.v); }
inline Eight Max(const Eight a, const Eight b) { return _mm256_max_ps(a.v, b.v); }
inline Eight Greater(const Eight a, const Eight b) { return _mm256_cmp_ps(a.v, b.v, _CMP_GT_OQ); }
inline Eight And(const Eight a, const Eight b) { return _mm256_and_ps(a.v, b.v); }
inline Eight Abs(const Eight a) { return _mm256_andnot_ps(_mm256_set1_ps(-0.0f), a.v); }
inline Eight SquareRoot(const Eight a) { return _mm256_sqrt_ps(a.v); }
inline Eight CubeRoot(const Eight a) { return _mm256_cbrt_ps(a.v); }

#include "flow_kernel.inl"

}  // namespace

extern const Kernel Avx2 = {&Flows<Eight>, &Depths<Eight>};

}  // namespace world_overhaul::water::kernel
