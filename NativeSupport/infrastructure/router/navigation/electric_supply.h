#pragma once
#include <cstdint>
#include <memory>
#include <unordered_set>

namespace wo_infrastructure::traffic {
// Route-time power rule (user 2026-10-19: an electric vehicle's route uses
// only electrified wiring). The single switch for the power half; the track
// and wire rules do not depend on it.
inline constexpr bool kElectricRoutesRequirePower = true;
// Which native road power flood reaches a native road identity
// (140551B10, SOVIET64 296644a9: mode 0 trolley, mode 1 tram).
enum class NativeWireFlood : std::uint8_t { None, Trolley, Tram };
[[nodiscard]] constexpr NativeWireFlood FloodFamilyOf(std::int32_t manager,
    std::int32_t mainType, std::int32_t subType) noexcept {
  if (manager != 0) return NativeWireFlood::None;
  if (mainType == 3) return NativeWireFlood::Trolley;
  if (mainType == 4) return NativeWireFlood::Tram;
  if (mainType == 10)
    return subType >= 100 ? NativeWireFlood::Tram
         : subType >= 20 ? NativeWireFlood::Trolley : NativeWireFlood::None;
  if (mainType == 20)
    return subType == 1 ? NativeWireFlood::Tram : NativeWireFlood::Trolley;
  return NativeWireFlood::None;
}
// Game-thread sample of native road power. A segment is listed only when its
// identity is floodable, it is complete and not planned, and its provider
// vector (+0x1A0..+0x1A8) is empty. Every segment not listed is energized.
struct ElectricSupplySnapshot {
  std::uint64_t serial{};
  std::unordered_set<std::uint64_t> unpoweredSegments;
};
} // namespace wo_infrastructure::traffic
