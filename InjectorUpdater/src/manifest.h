#pragma once

// Manifest parsing and validation for the injector package feed.
//
// Only the three documented operations exist. Unknown operation kinds, unknown
// members, traversal, ADS syntax, links and destinations outside launcher
// ownership are all rejected here, before the ready handshake lets the launcher
// close: a rejected manifest must not be able to change anything.

#include <string>
#include <string_view>
#include <vector>

namespace updater {

enum class OperationKind {
    Copy,
    Remove,
    AppendSetting,
    // Updater-internal only. Every plan ends with one receipt operation that
    // records the branch/version this updater actually installed; a manifest
    // can never name it (ParseManifest rejects unknown operation names).
    Receipt,
};

struct Operation {
    OperationKind kind = OperationKind::Copy;
    std::string source;       // copy: package-relative source path
    std::string destination;  // copy/remove: install-root-relative destination
    std::string sha256;       // copy: expected lowercase hex digest of the payload
    std::string section;      // appendSetting: must be empty (flat settings)
    std::string key;          // appendSetting: INI key
    bool has_value = false;   // appendSetting: must be true, empty string allowed
    std::string value;        // appendSetting: value text
};

struct Manifest {
    std::string branch;
    std::string version;
    std::string minimum_installer_version;
    std::vector<Operation> operations;
};

// Parses the manifest and cross-checks it against the values the launcher passed
// on the command line. Returns false with an operator-readable message.
bool ParseManifest(const std::string& text, std::string_view expected_branch, std::string_view expected_version,
                   Manifest& manifest, std::string& error);

// A manifest path must be a plain relative path: no drive, no UNC prefix, no
// absolute root, no '.'/'..' segment, no empty segment, no alternate data
// stream, no wildcard and no control character.
bool ValidateRelativePath(std::string_view utf8, std::string& error);

// The launcher owns exactly these install-root entries: worldOverhaul.exe,
// navigation.ini, and files below include/. config/launcher/settings.ini is
// launcher owned but may only be modified through appendSetting, never replaced
// wholesale, so a feed package cannot overwrite user settings.
bool IsLauncherOwnedDestination(std::string_view utf8, std::string& error);
bool IsSettingsDestination(std::string_view utf8, std::string& error);

const char* OperationKindName(OperationKind kind);

}  // namespace updater
