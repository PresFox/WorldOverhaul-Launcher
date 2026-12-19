#pragma once

#include <string>

namespace updater {

class Logger;

// Best effort, only from the verified update flow. Never starts a shell.
void RepairProtonShortcut(const std::wstring& install_root, Logger& logger);

// Mirrors shortcut_paths() in GuiInjector/installer/linux_installer.py.
// Keep the file operation separate so self-tests only touch temporary copies.
struct ProtonShortcut {
    std::string game;
    std::string prefix;
    std::string app_id;

    std::string Key() const;
    enum class Result { Repaired, Current, Skipped };
    Result Repair(const std::wstring& wrapper) const;
};

}  // namespace updater
