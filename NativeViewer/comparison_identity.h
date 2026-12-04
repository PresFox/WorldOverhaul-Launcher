#pragma once
#include "comparison_material.h"
#include <filesystem>
#include <optional>
#include <string>

namespace native_viewer {
// runtime_root is the selected WorldOverhaul directory containing state/infrastructure.
std::optional<ComparisonToolIdentity> comparison_road_identity(const std::filesystem::path& runtime_root,
                                                              const std::wstring& card);
}
