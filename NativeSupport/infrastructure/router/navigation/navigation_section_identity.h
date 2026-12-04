#pragma once
#include <cstdint>
#include <limits>

namespace wo_infrastructure::traffic {
// Numeric slots are an implementation convenience only. A reference crossing
// a publication boundary always includes the world and immutable section version.
struct NavigationReference {
    std::uint64_t section{}, version{};
    std::uint32_t local{std::numeric_limits<std::uint32_t>::max()};
    std::uint64_t generation{};
    bool operator==(const NavigationReference&) const = default;
    explicit operator bool() const noexcept {
        return section && version && generation && local != std::numeric_limits<std::uint32_t>::max();
    }
};
}
