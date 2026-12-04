#include "manifest.h"

#include "json.h"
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
        {"remove", {"operation", "destination"}},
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

std::string FileNameOf(std::string_view utf8) {
    const std::size_t separator = utf8.find_last_of("/\\");
    return separator == std::string_view::npos ? std::string(utf8) : std::string(utf8.substr(separator + 1));
}

bool EqualsAsciiIgnoreCase(std::string_view left, std::string_view right) {
    if (left.size() != right.size()) {
        return false;
    }
    return ToLowerAscii(left) == ToLowerAscii(right);
}

}  // namespace

const char* OperationKindName(OperationKind kind) {
    switch (kind) {
        case OperationKind::Copy: return "copy";
        case OperationKind::Remove: return "remove";
        case OperationKind::AppendSetting: return "appendSetting";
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

namespace {

// Splits on both separators after ValidateRelativePath accepted the text.
std::vector<std::string> SplitPath(std::string_view utf8) {
    std::vector<std::string> segments;
    std::size_t position = 0;
    while (position <= utf8.size()) {
        const std::size_t separator = utf8.find_first_of("/\\", position);
        const std::size_t end = separator == std::string_view::npos ? utf8.size() : separator;
        segments.emplace_back(utf8.substr(position, end - position));
        if (separator == std::string_view::npos) {
            break;
        }
        position = separator + 1;
    }
    return segments;
}

}  // namespace

bool IsLauncherOwnedDestination(std::string_view utf8, std::string& error) {
    if (!ValidateRelativePath(utf8, error)) {
        return false;
    }
    const std::vector<std::string> segments = SplitPath(utf8);
    if (segments.size() == 1) {
        if (EqualsAsciiIgnoreCase(segments[0], "worldOverhaul.exe")) {
            return true;
        }
        if (EqualsAsciiIgnoreCase(segments[0], "navigation.ini")) {
            return true;
        }
        error = "'" + std::string(utf8) +
                "' is outside launcher ownership (worldOverhaul.exe, navigation.ini, include/**)";
        return false;
    }
    if (EqualsAsciiIgnoreCase(segments[0], "include") && segments.size() >= 2) {
        return true;
    }
    error = "'" + std::string(utf8) +
            "' is outside launcher ownership (worldOverhaul.exe, navigation.ini, include/**)";
    return false;
}

bool IsSettingsDestination(std::string_view utf8, std::string& error) {
    if (!ValidateRelativePath(utf8, error)) {
        return false;
    }
    if (!EqualsAsciiIgnoreCase(utf8, "config/launcher/settings.ini")) {
        error = "settings may only be appended to config/launcher/settings.ini, not '" + std::string(utf8) + "'";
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
    std::set<std::string> destinations;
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
        if (*kind_name == "copy") {
            operation.kind = OperationKind::Copy;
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
            if (!IsLauncherOwnedDestination(operation.destination, error)) {
                error = prefix + " destination is invalid: " + error;
                return false;
            }
            if (!IsHexDigest(operation.sha256)) {
                error = prefix + " sha256 must be 64 hexadecimal characters";
                return false;
            }
            operation.sha256 = ToLowerAscii(operation.sha256);
        } else if (*kind_name == "remove") {
            operation.kind = OperationKind::Remove;
            if (!entry.has("destination")) {
                error = prefix + " is missing 'destination'";
                return false;
            }
            if (!entry.at("destination").is_string()) {
                error = prefix + " destination must be a string";
                return false;
            }
            operation.destination = entry.at("destination").as_string();
            if (!IsLauncherOwnedDestination(operation.destination, error)) {
                error = prefix + " destination is invalid: " + error;
                return false;
            }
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
            if (!IsSettingsDestination(operation.destination, error)) {
                error = prefix + " path is invalid: " + error;
                return false;
            }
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
                error = prefix + " section must be empty; launcher settings are flat key=value entries";
                return false;
            }
        }

        if (operation.kind != OperationKind::AppendSetting) {
            const std::string key = ToLowerAscii(operation.destination);
            if (destinations.find(key) != destinations.end()) {
                error = prefix + " repeats destination '" + operation.destination + "'";
                return false;
            }
            destinations.insert(key);
            if (EqualsAsciiIgnoreCase(FileNameOf(operation.destination), "worldoverhaul_updater.exe")) {
                error = prefix + " would replace the updater itself; self replacement is not supported";
                return false;
            }
        }
        manifest.operations.push_back(std::move(operation));
    }
    return true;
}

}  // namespace updater
