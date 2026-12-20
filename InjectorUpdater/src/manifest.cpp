#include "manifest.h"

#include "json.h"
#include "updater.h"
#include "util.h"

#include <algorithm>
#include <map>
#include <set>

namespace updater {
namespace {

constexpr int kManifestSchemaVersion = 1;
constexpr std::size_t kMaxOperations = 4096;
constexpr std::size_t kMaxRelativePathBytes = 512;

const std::set<std::string>& KnownManifestMembers() {
    static const std::set<std::string> members{
        "schemaVersion", "type", "branch", "version", "minimumInstallerVersion", "operations"};
    return members;
}

const std::map<std::string, std::set<std::string>>& KnownOperationMembers() {
    static const std::map<std::string, std::set<std::string>> members{
        {"copy", {"operation", "source", "destination", "sha256"}},
        {"compare", {"operation", "source", "destination", "sha256"}},
        {"remove", {"operation", "destination"}},
        {"create-dir", {"operation", "destination"}},
        {"remove-dir", {"operation", "destination"}},
        {"appendSetting", {"operation", "path", "section", "key", "value"}},
    };
    return members;
}

bool RejectUnknownMembers(const Json& object, const std::set<std::string>& known, const std::string& context,
                          std::string& error) {
    for (const auto& member : object.members()) {
        if (known.find(member.first) == known.end()) {
            error = context + " has unsupported member '" + member.first + "'";
            return false;
        }
    }
    return true;
}

// Use the same key for slash variants and case variants on Windows.
std::wstring DestinationKey(std::string_view relative) {
    auto key = ToLower(ToWide(relative));
    std::replace(key.begin(), key.end(), L'\\', L'/');
    return key;
}

bool IsDeviceName(std::string_view segment) {
    auto stem = segment.substr(0, segment.find('.'));
    while (!stem.empty() && stem.back() == ' ') stem.remove_suffix(1);
    const auto name = ToLowerAscii(stem);
    if (name == "con" || name == "prn" || name == "aux" || name == "nul" ||
        name == "conin$" || name == "conout$") return true;
    if (!name.starts_with("com") && !name.starts_with("lpt")) return false;
    const auto number = std::string_view(name).substr(3);
    return (number.size() == 1 && number[0] >= '0' && number[0] <= '9') ||
           number == "\xC2\xB9" || number == "\xC2\xB2" || number == "\xC2\xB3";
}

}  // namespace

const char* OperationKindName(OperationKind kind) {
    switch (kind) {
        case OperationKind::Copy: return "copy";
        case OperationKind::Compare: return "compare";
        case OperationKind::Remove: return "remove";
        case OperationKind::CreateDir: return "create-dir";
        case OperationKind::RemoveDir: return "remove-dir";
        case OperationKind::AppendSetting: return "appendSetting";
        case OperationKind::MigrationMarker: return "migration marker";
        case OperationKind::Receipt: return "receipt";
    }
    return "unknown";
}

bool ValidateRelativePath(std::string_view utf8, std::string& error) {
    if (utf8.empty()) {
        error = "path is empty";
        return false;
    }
    if (utf8.size() > kMaxRelativePathBytes) {
        error = "path is longer than " + std::to_string(kMaxRelativePathBytes) + " bytes";
        return false;
    }
    if (HasControlCharacter(utf8)) {
        error = "path contains a control character";
        return false;
    }
    if (utf8[0] == '/' || utf8[0] == '\\') {
        error = "path must not be rooted";
        return false;
    }
    if (utf8.size() >= 2 && utf8[1] == ':') {
        error = "path must not contain a drive designator";
        return false;
    }
    if (utf8.back() == ' ' || utf8.back() == '.') {
        error = "path must not end with a space or dot";
        return false;
    }
    const std::string_view forbidden = "*?<>|\":";
    if (utf8.find_first_of(forbidden) != std::string_view::npos) {
        error = "path contains a reserved character (wildcard, quote or alternate data stream)";
        return false;
    }
    std::size_t position = 0;
    while (position <= utf8.size()) {
        const std::size_t separator = utf8.find_first_of("/\\", position);
        const std::size_t end = separator == std::string_view::npos ? utf8.size() : separator;
        const std::string_view segment = utf8.substr(position, end - position);
        if (segment.empty()) {
            error = "path contains an empty segment";
            return false;
        }
        if (IsDeviceName(segment)) {
            error = "path contains a reserved Windows device name";
            return false;
        }
        if (segment == "." || segment == "..") {
            error = "path contains a relative segment";
            return false;
        }
        if (segment.back() == ' ' || segment.back() == '.') {
            error = "path segment ends with a space or dot";
            return false;
        }
        if (separator == std::string_view::npos) {
            break;
        }
        position = separator + 1;
    }
    try {
        (void)ToWide(std::string(utf8));
    } catch (const std::exception&) {
        error = "path is not valid UTF-8";
        return false;
    }
    return true;
}

bool ValidateManifestDestination(std::string_view utf8, std::string& error, bool directory) {
    if (!ValidateRelativePath(utf8, error)) return false;
    const auto key = DestinationKey(utf8);
    if (GetFileName(key) == L"worldoverhaul_updater.exe") {
        error = "the updater executable is managed separately";
        return false;
    }
    const auto receipt = ToWide(kReceiptRelativePath);
    const auto baseline = ToWide(kBaselineMarkerName);
    const auto marker = ToWide(kMigrationMarker);
    if (key == marker || key.starts_with(marker + L"/") ||
        key == baseline || key.starts_with(baseline + L"/") ||
        key == receipt || (!directory && receipt.starts_with(key + L"/")) || key.starts_with(receipt + L"/")) {
        error = "destination conflicts with the migration marker, installer baseline or update receipt";
        return false;
    }
    return true;
}

bool ParseManifest(const std::string& text, std::string_view expected_branch, std::string_view expected_version,
                   Manifest& manifest, std::string& error) {
    Json root;
    try {
        root = Json::Parse(text);
    } catch (const JsonError& failure) {
        error = std::string("manifest is not valid JSON: ") + failure.what();
        return false;
    }
    if (!root.is_object()) {
        error = "manifest must be a JSON object";
        return false;
    }
    if (!RejectUnknownMembers(root, KnownManifestMembers(), "manifest", error)) {
        return false;
    }
    for (const char* required : {"schemaVersion", "type", "branch", "version", "minimumInstallerVersion", "operations"}) {
        if (!root.has(required)) {
            error = std::string("manifest is missing '") + required + "'";
            return false;
        }
    }
    std::int64_t schema = 0;
    try {
        schema = root.at("schemaVersion").as_int64();
    } catch (const JsonError&) {
        error = "manifest schemaVersion must be an integer";
        return false;
    }
    if (schema != kManifestSchemaVersion) {
        error = "unsupported manifest schemaVersion " + std::to_string(schema) + " (expected " +
                std::to_string(kManifestSchemaVersion) + ")";
        return false;
    }
    if (!root.at("type").is_string() || root.at("type").as_string() != "injector") {
        error = "manifest type must be \"injector\"";
        return false;
    }
    if (!root.at("branch").is_string() || !root.at("version").is_string() ||
        !root.at("minimumInstallerVersion").is_string()) {
        error = "manifest branch, version and minimumInstallerVersion must be strings";
        return false;
    }
    manifest.branch = root.at("branch").as_string();
    manifest.version = root.at("version").as_string();
    manifest.minimum_installer_version = root.at("minimumInstallerVersion").as_string();
    if (manifest.branch != "stable" && manifest.branch != "beta") {
        error = "manifest branch must be \"stable\" or \"beta\"";
        return false;
    }
    if (manifest.branch != std::string(expected_branch)) {
        error = "manifest branch '" + manifest.branch + "' does not match requested branch '" +
                std::string(expected_branch) + "'";
        return false;
    }
    Version parsed_version;
    if (!ParseVersion(manifest.version, parsed_version)) {
        error = "manifest version '" + manifest.version + "' is not major.minor.patch";
        return false;
    }
    if (manifest.version != std::string(expected_version)) {
        error = "manifest version '" + manifest.version + "' does not match requested version '" +
                std::string(expected_version) + "'";
        return false;
    }
    Version minimum;
    if (!ParseVersion(manifest.minimum_installer_version, minimum)) {
        error = "manifest minimumInstallerVersion '" + manifest.minimum_installer_version +
                "' is not major.minor.patch";
        return false;
    }
    if (!root.at("operations").is_array()) {
        error = "manifest operations must be an array";
        return false;
    }
    const auto& operations = root.at("operations").items();
    if (operations.size() > kMaxOperations) {
        error = "manifest has more than " + std::to_string(kMaxOperations) + " operations";
        return false;
    }
    std::map<std::wstring, OperationKind> destinations;
    std::set<std::wstring> directories;
    std::set<std::wstring> resets;
    for (std::size_t index = 0; index < operations.size(); ++index) {
        const Json& entry = operations[index];
        const std::string prefix = "operations[" + std::to_string(index) + "]";
        if (!entry.is_object()) {
            error = prefix + " must be an object";
            return false;
        }
        const std::string* kind_name = entry.optional_string("operation");
        if (kind_name == nullptr) {
            error = prefix + " must have a string 'operation'";
            return false;
        }
        const auto known = KnownOperationMembers().find(*kind_name);
        if (known == KnownOperationMembers().end()) {
            error = prefix + " uses unsupported operation '" + *kind_name + "'";
            return false;
        }
        if (!RejectUnknownMembers(entry, known->second, prefix, error)) {
            return false;
        }
        Operation operation;
        if (*kind_name == "copy" || *kind_name == "compare") {
            operation.kind = *kind_name == "copy" ? OperationKind::Copy : OperationKind::Compare;
            for (const char* required : {"source", "destination", "sha256"}) {
                if (!entry.has(required)) {
                    error = prefix + " is missing '" + required + "'";
                    return false;
                }
            }
            if (!entry.at("source").is_string() || !entry.at("destination").is_string() ||
                !entry.at("sha256").is_string()) {
                error = prefix + " source, destination and sha256 must be strings";
                return false;
            }
            operation.source = entry.at("source").as_string();
            operation.destination = entry.at("destination").as_string();
            operation.sha256 = entry.at("sha256").as_string();
            if (!ValidateRelativePath(operation.source, error)) {
                error = prefix + " source is invalid: " + error;
                return false;
            }
            if (!IsHexDigest(operation.sha256)) {
                error = prefix + " sha256 must be 64 hexadecimal characters";
                return false;
            }
            operation.sha256 = ToLowerAscii(operation.sha256);
        } else if (*kind_name == "remove" || *kind_name == "create-dir" || *kind_name == "remove-dir") {
            if (*kind_name == "remove-dir") operation.kind = OperationKind::RemoveDir;
            else if (*kind_name == "create-dir") operation.kind = OperationKind::CreateDir;
            else operation.kind = OperationKind::Remove;
            if (!entry.has("destination")) {
                error = prefix + " is missing 'destination'";
                return false;
            }
            if (!entry.at("destination").is_string()) {
                error = prefix + " destination must be a string";
                return false;
            }
            operation.destination = entry.at("destination").as_string();
        } else {
            operation.kind = OperationKind::AppendSetting;
            for (const char* required : {"path", "section", "key", "value"}) {
                if (!entry.has(required)) {
                    error = prefix + " is missing '" + required + "'";
                    return false;
                }
            }
            if (!entry.at("path").is_string() || !entry.at("section").is_string() ||
                !entry.at("key").is_string()) {
                error = prefix + " path, section and key must be strings";
                return false;
            }
            operation.destination = entry.at("path").as_string();
            operation.section = entry.at("section").as_string();
            operation.key = entry.at("key").as_string();
            const Json& value = entry.at("value");
            if (value.is_string()) {
                operation.has_value = true;
                operation.value = value.as_string();
            } else {
                error = prefix + " value must be a string; use an empty string for an empty value";
                return false;
            }
            if (operation.key.empty()) {
                error = prefix + " key must not be empty";
                return false;
            }
            if (HasControlCharacter(operation.section) || HasControlCharacter(operation.key) ||
                HasControlCharacter(operation.value)) {
                error = prefix + " section, key and value must not contain control characters";
                return false;
            }
            const auto letter = [](char c) { return (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z'); };
            if (!letter(operation.key.front()) || operation.key.find_first_not_of(
                    "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789_") != std::string::npos) {
                error = prefix + " key must start with an ASCII letter and contain only letters, digits or underscores";
                return false;
            }
            operation.key = ToLowerAscii(operation.key);
            if (!operation.section.empty()) {
                error = prefix + " section must be empty for flat key=value settings";
                return false;
            }
        }

        const bool directory_target = IsDirectoryOperation(operation.kind);
        if (!ValidateManifestDestination(operation.destination, error, directory_target)) {
            error = prefix + " destination is invalid: " + error;
            return false;
        }
        // A directory can be removed and recreated in order. Never let a file
        // take the place of a directory required by another command.
        const auto key = DestinationKey(operation.destination);
        if (operation.kind == OperationKind::RemoveDir) resets.insert(key);
        if (operation.kind == OperationKind::Compare && (key.ends_with(L".dll") || key.ends_with(L".exe"))) {
            error = prefix + " compare requires a settings file";
            return false;
        }
        const auto [existing, inserted] = destinations.emplace(key, operation.kind);
        const bool repeated_directory = directory_target && IsDirectoryOperation(existing->second);
        const bool repeated_setting = operation.kind == OperationKind::AppendSetting && existing->second == operation.kind;
        if (!inserted && !repeated_directory && !repeated_setting) {
            error = prefix + " repeats destination '" + operation.destination + "'";
            return false;
        }
        if (!directory_target && directories.contains(key)) {
            error = prefix + " targets a directory required by another operation";
            return false;
        }
        for (auto slash = key.find(L'/'); slash != std::wstring::npos; slash = key.find(L'/', slash + 1)) {
            const auto directory = key.substr(0, slash);
            const auto parent = destinations.find(directory);
            if (parent != destinations.end() && !IsDirectoryOperation(parent->second)) {
                error = prefix + " needs a directory targeted as a file by another operation";
                return false;
            }
            directories.insert(directory);
        }
        manifest.operations.push_back(std::move(operation));
    }
    // A recursive reset would discard the settings before or after their merge.
    for (const auto& [key, kind] : destinations) {
        if (kind != OperationKind::Compare) continue;
        for (auto slash = key.find(L'/'); slash != std::wstring::npos; slash = key.find(L'/', slash + 1)) {
            if (resets.contains(key.substr(0, slash))) {
                error = "cannot reset and compare the same settings: " + ToUtf8(key);
                return false;
            }
        }
    }
    return true;
}

bool LoadPackageManifest(const Options& options, Manifest& manifest, std::string& error) {
    const auto read = [&](const std::string& name, const FileInfo& info, const std::string& expected,
                          Manifest& result) {
        if (!info.exists || info.is_directory || info.is_reparse_point) {
            error = "the package requires a regular, unlinked " + name;
            return false;
        }
        try {
            // Hash and parse the same bytes, even if Steam replaces the package during preflight.
            const auto bytes = ReadFileBytes(CombinePath(options.package, ToWide(name)));
            if (ToLowerAscii(Sha256HexOfBuffer(bytes)) != ToLowerAscii(expected)) {
                error = name + " does not match the authenticated SHA-256";
                return false;
            }
            if (!ParseManifest(bytes, options.branch, options.version, result, error)) {
                error = name + ": " + error;
                return false;
            }
            return true;
        } catch (const std::exception& failure) {
            error = "cannot verify " + name + ": " + failure.what();
            return false;
        }
    };

    Manifest published;
    if (!read("manifest.json", QueryFileInfo(CombinePath(options.package, L"manifest.json")),
              options.manifest_sha256, published)) return false;

    // Completion belongs to this installation, independent of branch, version or package.
    // A marked installation needs only the ordinary published instructions.
    const auto marker = QueryFileInfo(CombinePath(options.install_root, ToWide(kMigrationMarker)));
    if (marker.exists) {
        if (marker.is_directory || marker.is_reparse_point) {
            error = "the .migrated marker must be a regular, unlinked file";
            return false;
        }
        manifest = std::move(published);
        return true;
    }
    if (marker.query_error != ERROR_FILE_NOT_FOUND) {
        error = "cannot check for .migrated: " + FormatWindowsError(marker.query_error);
        return false;
    }

    // Older launchers can authenticate a second document as a normal payload file.
    // An unlisted file in the Workshop directory must never supply instructions.
    const auto record = DestinationKey(kMigrationRecord);
    const Operation* declaration = nullptr;
    for (const auto& operation : published.operations) {
        if (operation.kind != OperationKind::Copy || ToLowerAscii(operation.source) != kMigrationFile) continue;
        if (declaration || DestinationKey(operation.destination) != record) {
            error = "manifest.json must declare migrate.json exactly once as a copy to include/migrate.json";
            return false;
        }
        declaration = &operation;
    }

    const auto info = QueryFileInfo(CombinePath(options.package, ToWide(kMigrationFile)));
    if (!declaration) {
        if (info.exists) {
            error = "migrate.json is present but its SHA-256 is not declared in manifest.json";
            return false;
        }
        if (info.query_error != ERROR_FILE_NOT_FOUND) {
            error = "cannot check for migrate.json: " + FormatWindowsError(info.query_error);
            return false;
        }
        manifest = std::move(published);
        return true;
    }

    Manifest migration;
    if (!read(kMigrationFile, info, declaration->sha256, migration)) return false;
    if (migration.minimum_installer_version != published.minimum_installer_version) {
        error = "migrate.json and manifest.json must specify the same minimumInstallerVersion";
        return false;
    }
    for (const auto& operation : migration.operations) {
        const auto key = DestinationKey(operation.destination);
        if (key == record || key.starts_with(record + L"/") ||
            (!IsDirectoryOperation(operation.kind) && record.starts_with(key + L"/"))) {
            error = "migrate.json cannot target its own installation record or a required directory";
            return false;
        }
    }
    migration.migration_sha256 = declaration->sha256;
    manifest = std::move(migration);
    return true;
}

}  // namespace updater
