#pragma once
namespace wo_infrastructure::traffic {
constexpr bool IsRoutingManager(int manager) noexcept {return manager == 0 || manager == 4;}
}
