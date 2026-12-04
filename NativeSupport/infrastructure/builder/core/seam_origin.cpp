#include "builder/core/seam_origin.h"

#include <mutex>
#include <unordered_map>

// The index of seam_origin.h. One mutex; no native call, no callback under it.

namespace wo_infrastructure::builder::builder_core::seam_origin {
namespace {

std::mutex g_mutex;
std::unordered_map<std::uint64_t, std::uint8_t> g_sides;

}  // namespace

void Set(const std::uint64_t worldSegmentId, const std::uint8_t sides) noexcept {
    if (!worldSegmentId) return;
    try {
        const std::lock_guard lock(g_mutex);
        const auto mask = static_cast<std::uint8_t>(sides & (SideA | SideB));
        if (!mask) g_sides.erase(worldSegmentId);
        else g_sides.insert_or_assign(worldSegmentId, mask);
    } catch (...) {
    }
}

std::uint8_t SidesOf(const std::uint64_t worldSegmentId) noexcept {
    if (!worldSegmentId) return 0;
    try {
        const std::lock_guard lock(g_mutex);
        const auto found = g_sides.find(worldSegmentId);
        return found == g_sides.end() ? std::uint8_t{0} : found->second;
    } catch (...) {
        return 0;
    }
}

void Clear() noexcept {
    try {
        const std::lock_guard lock(g_mutex);
        g_sides.clear();
    } catch (...) {
    }
}

}  // namespace wo_infrastructure::builder::builder_core::seam_origin
