#pragma once
#include <filesystem>

namespace clean_release {
// Only the WorldOverhaul sibling of an existing x64 SOVIET64.exe is eligible.
// Holds directory handles against replacement and refuses all reparse points.
// Opens the complete tree before deleting anything. No backups are retained.
void remove_existing(const std::filesystem::path& game_exe);
}
