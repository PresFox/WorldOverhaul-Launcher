#pragma once

// Manifest parsing and validation for the injector package feed.
//
// Only the documented operations exist. Unknown operation kinds, unknown
// members, traversal and ADS syntax are rejected here. Preflight also checks
// the actual installation paths for links and conflicts before signalling ready.

#include <string>
#include <string_view>
#include <vector>

namespace updater {

struct Options;
inline constexpr char kMigrationFile[] = "migrate.json";
inline constexpr char kMigrationRecord[] = "include/migrate.json";
inline constexpr char kMigrationMarker[] = ".migrated";

enum class OperationKind {
    Copy,
    Compare,
    Remove,
    CreateDir,
    RemoveDir,
    AppendSetting,
    // Updater-internal only. Neither can be requested by either JSON document.
    MigrationMarker,
    Receipt,
};

constexpr bool IsDirectoryOperation(OperationKind kind) {
    return kind == OperationKind::CreateDir || kind == OperationKind::RemoveDir;
}

struct Operation {
    OperationKind kind = OperationKind::Copy;
    std::string source;       // copy/compare: package-relative source path
    std::string destination;  // install-root-relative file or directory
    std::string sha256;       // copy/compare: expected lowercase hex digest of the payload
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
    // Set by LoadPackageManifest only, never accepted as a JSON field.
    std::string migration_sha256;
};

// Parses the manifest and cross-checks it against the values the launcher passed
// on the command line. Returns false with an operator-readable message.
bool ParseManifest(const std::string& text, std::string_view expected_branch, std::string_view expected_version,
                   Manifest& manifest, std::string& error);

// Authenticate the published manifest, then select exactly one set of instructions.
bool LoadPackageManifest(const Options& options, Manifest& manifest, std::string& error);

// A manifest path must be a plain relative path: no drive, no UNC prefix, no
// absolute root, no '.'/'..' segment, no empty segment, no alternate data
// stream, no wildcard and no control character.
bool ValidateRelativePath(std::string_view utf8, std::string& error);

// A manifest may name files and directories anywhere under WorldOverhaul, apart
// from the updater, migration marker and the installer's and updater's own version records.
bool ValidateManifestDestination(std::string_view utf8, std::string& error, bool directory = false);

const char* OperationKindName(OperationKind kind);

}  // namespace updater
