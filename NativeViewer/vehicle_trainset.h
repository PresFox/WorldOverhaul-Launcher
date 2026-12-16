#pragma once

#include <filesystem>
#include <string>

namespace native_viewer {

// Resolves one authored trainset operand to an existing script.ini. The caller owns entry order and reversal.
[[nodiscard]] std::filesystem::path resolve_train_member(const std::filesystem::path& head_script,
    const std::filesystem::path& media_root, const std::string& reference);

// Resolve legacy trains/<member>/<file> paths and shared local DDS slots
// within the same DLC only when normal texture lookup fails.
std::filesystem::path vehicle_pack_texture(const std::filesystem::path& material,
    const std::filesystem::path& reference);

} // namespace native_viewer
