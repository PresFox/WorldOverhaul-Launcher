#pragma once

// appendSetting adds individual defaults to flat key=value files.
//
// The file is line oriented and the updater never rewrites, reorders or
// reformats an existing line, so user settings and comments survive
// byte-for-byte. A package may add one setting at a time and the addition is
// recognised again on later runs:
//
//   * a comment starts with '#' or ';' after optional leading whitespace;
//   * settings are flat `key=value` entries, matched on the text before the
//     first '=' regardless of surrounding whitespace and letter case;
//   * keys start with an ASCII letter and contain letters, digits or underscores;
//   * additions have explicit string values, including an empty string; values
//     are preserved as supplied, without introducing quotes around spaces;
//   * section names and token/presence-flag syntax are not accepted.
//
// New keys are written lowercase. An existing key keeps its value and bytes.

#include <string>

namespace updater {

inline constexpr const char* kLauncherSettingsPath = "config/launcher/settings.ini";

enum class SettingsResult { Appended, AlreadyPresent };

// compare uses the authenticated file as the full set of supported settings.
// Inspect has no side effects. Apply reads the latest player values again.
enum class CompareMode { Inspect, Apply };
bool CompareSettingsFile(const std::wstring& source, const std::wstring& destination, const std::string& sha256,
                         CompareMode mode, std::string& error);

// Before an update creates the new settings file, carry forward an older
// launcher's settings so the appended defaults cannot hide existing choices.
// Existing new settings win; old source files remain unchanged.
bool MigrateLauncherSettings(const std::wstring& runtime_root, std::string& error);

// Adds the setting when the same key is not present. `section` must be empty
// and `has_value` must be true. Existing bytes, including the BOM, comments,
// blank lines and line endings, are preserved.
bool ApplyAppendSetting(const std::wstring& path, const std::string& section, const std::string& key, bool has_value,
                        const std::string& value, SettingsResult& result, std::string& error);

// True when `key` already appears; `section` must be empty.
bool SettingsContainsKey(const std::string& text, const std::string& section, const std::string& key);

}  // namespace updater
