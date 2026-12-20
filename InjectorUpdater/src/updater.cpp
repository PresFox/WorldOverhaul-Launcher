#include "updater.h"

#include <cstdio>
#include <cstdlib>
#include <cwchar>
#include <string>
#include <vector>

#include "json.h"
#include "log.h"
#include "manifest.h"
#include "proton_shortcut.h"
#include "settings.h"
#include "transaction.h"
#include "util.h"
#include <shellapi.h>
#include <tlhelp32.h>

namespace updater {
namespace {

// .NET DateTime ticks (100 ns since 0001-01-01) - the FILETIME epoch difference.
constexpr std::uint64_t kDotNetTicksAtFileTimeEpoch = 504911232000000000ull;
constexpr std::uint64_t kMaxPayloadBytes = 2ull * 1024ull * 1024ull * 1024ull;

const char* ExitCodeName(int code) {
    switch (code) {
        case kExitSuccess: return "success";
        case kExitUsage: return "usage error";
        case kExitParentIdentity: return "parent identity rejected";
        case kExitConcurrentUpdate: return "concurrent update rejected";
        case kExitPreflight: return "preflight rejected";
        case kExitParentExitTimeout: return "parent exit timeout";
        case kExitApplyFailed: return "apply failed; retry the update";
        case kExitRestartFailed: return "applied but the launcher could not be restarted";
        case kExitSelfTestFailed: return "self-test failed";
        default: return "unknown";
    }
}

bool ParseUnsigned(const std::wstring& text, std::uint64_t& value) {
    if (text.empty()) {
        return false;
    }
    wchar_t* end = nullptr;
    errno = 0;
    const unsigned long long parsed = std::wcstoull(text.c_str(), &end, 10);
    if (errno != 0 || end == text.c_str() || *end != L'\0') {
        return false;
    }
    value = static_cast<std::uint64_t>(parsed);
    return true;
}

std::string UtcTicksText(std::uint64_t ticks) {
    if (ticks < kDotNetTicksAtFileTimeEpoch) {
        return "ticks=" + std::to_string(ticks);
    }
    FILETIME time{};
    const std::uint64_t raw = ticks - kDotNetTicksAtFileTimeEpoch;
    time.dwLowDateTime = static_cast<DWORD>(raw & 0xFFFFFFFFull);
    time.dwHighDateTime = static_cast<DWORD>(raw >> 32);
    SYSTEMTIME system{};
    if (!FileTimeToSystemTime(&time, &system)) {
        return "ticks=" + std::to_string(ticks);
    }
    char buffer[64];
    std::snprintf(buffer, sizeof(buffer), "%04u-%02u-%02uT%02u:%02u:%02uZ", system.wYear, system.wMonth, system.wDay,
                  system.wHour, system.wMinute, system.wSecond);
    return std::string(buffer) + " (ticks=" + std::to_string(ticks) + ")";
}

std::wstring PathToInstallRoot(const Options& options, const char* name) {
    return CombinePath(options.install_root, ToWide(name));
}

std::wstring UpdaterStateDirectory(const Options& options) {
    return CombinePath(CombinePath(options.install_root, L"logs"), L"updater");
}

std::wstring ExecuteUpdaterMutexName(const std::wstring& install_root) {
    const std::string key = ToUtf8(ToLower(GetFullPath(install_root)));
    const std::string digest = Sha256HexOfBuffer(key);
    std::string name = "WorldOverhaul.InjectorUpdater.";
    for (const char c : digest) {
        name.push_back(static_cast<char>(c >= 'a' && c <= 'f' ? (c - 'a' + 'A') : c));
    }
    return ToWide(name);
}
// ---------------------------------------------------------------------------
// Parent process identity
// ---------------------------------------------------------------------------

bool VerifyParentIdentity(const Options& options, UniqueHandle& parent, std::string& error) {
    parent.reset();
    UniqueHandle process(OpenProcess(SYNCHRONIZE | PROCESS_QUERY_LIMITED_INFORMATION, FALSE, options.parent_pid));
    if (!process) {
        error = "the launcher process " + std::to_string(options.parent_pid) +
                " is no longer running; refusing to continue without an identity-checked parent";
        return false;
    }
    FILETIME creation{}, exit_time{}, kernel{}, user{};
    if (!GetProcessTimes(process.get(), &creation, &exit_time, &kernel, &user)) {
        error = "cannot read the creation time of process " + std::to_string(options.parent_pid) + ": " +
                FormatLastError();
        return false;
    }
    const std::uint64_t raw_ticks = (static_cast<std::uint64_t>(creation.dwHighDateTime) << 32) |
                                    static_cast<std::uint64_t>(creation.dwLowDateTime);
    const std::uint64_t start_ticks = raw_ticks + kDotNetTicksAtFileTimeEpoch;
    if (start_ticks != options.parent_start_ticks) {
        error = "process " + std::to_string(options.parent_pid) +
                " is not the launcher that started the updater (creation stamp mismatch: expected " +
                UtcTicksText(options.parent_start_ticks) + ", found " + UtcTicksText(start_ticks) + ")";
        return false;
    }
    std::wstring buffer(MAX_PATH, L'\0');
    DWORD size = static_cast<DWORD>(buffer.size());
    std::wstring image;
    for (int attempt = 0; attempt < 8; ++attempt) {
        if (QueryFullProcessImageNameW(process.get(), 0, buffer.data(), &size)) {
            image.assign(buffer.data(), size);
            break;
        }
        if (GetLastError() != ERROR_INSUFFICIENT_BUFFER) {
            error = "cannot read the image path of process " + std::to_string(options.parent_pid) + ": " +
                    FormatLastError();
            return false;
        }
        buffer.resize(buffer.size() * 2);
        size = static_cast<DWORD>(buffer.size());
    }
    if (image.empty()) {
        error = "cannot read the image path of process " + std::to_string(options.parent_pid);
        return false;
    }
    const std::wstring expected = PathToInstallRoot(options, kLauncherExecutableName);
    if (NormalizeForComparison(image) != NormalizeForComparison(expected)) {
        error = "process " + std::to_string(options.parent_pid) + " is running '" + ToUtf8(image) +
                "', but this update must be driven by '" + ToUtf8(expected) + "'";
        return false;
    }
    parent = std::move(process);
    return true;
}

// Toolhelp/Win32 process handles also operate inside the active Wine/Proton
// prefix. Never kill by basename alone or terminate an entire wineserver.
bool StopOtherLaunchers(const Options& options, Logger& logger, std::string& error) {
    const auto expected = NormalizeForComparison(PathToInstallRoot(options, kLauncherExecutableName));
    UniqueHandle snapshot(CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0));
    if (!snapshot) {
        error = "cannot enumerate remaining launchers: " + FormatLastError();
        return false;
    }
    PROCESSENTRY32W entry{};
    entry.dwSize = sizeof(entry);
    if (!Process32FirstW(snapshot.get(), &entry)) {
        if (GetLastError() == ERROR_NO_MORE_FILES) return true;
        error = "cannot read process snapshot: " + FormatLastError();
        return false;
    }
    do {
        if (_wcsicmp(entry.szExeFile, ToWide(kLauncherExecutableName).c_str()) != 0) continue;
        UniqueHandle process(OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION | SYNCHRONIZE | PROCESS_TERMINATE,
                                         FALSE, entry.th32ProcessID));
        if (!process) {
            if (GetLastError() == ERROR_INVALID_PARAMETER) continue; // Already exited.
            error = "cannot inspect/stop launcher PID " + std::to_string(entry.th32ProcessID) + ": " + FormatLastError();
            return false;
        }
        if (WaitForSingleObject(process.get(), 0) == WAIT_OBJECT_0) continue;
        std::wstring image(32768, L'\0');
        DWORD size = static_cast<DWORD>(image.size());
        if (!QueryFullProcessImageNameW(process.get(), 0, image.data(), &size)) {
            if (WaitForSingleObject(process.get(), 0) == WAIT_OBJECT_0) continue;
            error = "cannot identify launcher PID " + std::to_string(entry.th32ProcessID) + ": " + FormatLastError();
            return false;
        }
        image.resize(size);
        if (NormalizeForComparison(image) != expected) continue;
        logger.Info("stopping additional launcher PID " + std::to_string(entry.th32ProcessID) + " at " + ToUtf8(image));
        // Keep the identity-checked handle: do not reopen a potentially reused PID.
        if (!TerminateProcess(process.get(), 0) && WaitForSingleObject(process.get(), 0) != WAIT_OBJECT_0) {
            error = "cannot stop additional launcher: " + FormatLastError();
            return false;
        }
        if (WaitForSingleObject(process.get(), 10000) != WAIT_OBJECT_0) {
            error = "additional launcher did not exit; refusing to replace files";
            return false;
        }
    } while (Process32NextW(snapshot.get(), &entry));
    if (GetLastError() != ERROR_NO_MORE_FILES) {
        error = "process enumeration failed: " + FormatLastError();
        return false;
    }
    return true;
}

// ---------------------------------------------------------------------------
// Baseline marker
// ---------------------------------------------------------------------------

bool ReadBaselineVersion(const std::wstring& install_root, Version& version, std::string& error) {
    const std::wstring marker = CombinePath(install_root, ToWide(kBaselineMarkerName));
    if (!FileExists(marker)) {
        error = "the launcher baseline marker '" + std::string(kBaselineMarkerName) +
                "' is missing; install the current WorldOverhaul package once before updating";
        return false;
    }
    std::string text;
    try {
        text = ReadFileBytes(marker);
    } catch (const std::exception& failure) {
        error = std::string("cannot read '") + std::string(kBaselineMarkerName) + "': " + failure.what();
        return false;
    }
    try {
        const Json root = Json::Parse(text);
        if (!root.is_object()) {
            error = std::string(kBaselineMarkerName) + " must be a JSON object";
            return false;
        }
        if (root.at("schemaVersion").as_int64() != 1) {
            error = std::string(kBaselineMarkerName) + " schemaVersion must be 1";
            return false;
        }
        const std::string value = root.string_at("version");
        if (!ParseVersion(value, version)) {
            error = std::string(kBaselineMarkerName) + " version '" + value + "' is not major.minor.patch";
            return false;
        }
    } catch (const std::exception& failure) {
        error = std::string(kBaselineMarkerName) + " is not valid: " + failure.what();
        return false;
    }
    return true;
}
// ---------------------------------------------------------------------------
// Plan building (preflight)
// ---------------------------------------------------------------------------

std::wstring NearestExistingDirectory(const std::wstring& path) {
    std::wstring current = GetFullPath(path);
    for (int depth = 0; depth < 64; ++depth) {
        if (DirectoryExists(current)) {
            return current;
        }
        const std::wstring parent = GetDirectoryName(current);
        if (parent.empty() || parent == current) {
            return std::wstring();
        }
        current = parent;
    }
    return std::wstring();
}

// The launcher passes the handshake path it watches. The updater writes that
// file before it does anything else, so the path is pinned to the launcher's own
// handshake folder: an arbitrary --ready-file would let a caller have a file at
// any location overwritten with launcher privileges.
bool ValidateReadyFilePath(const std::wstring& install_root, const std::wstring& ready_file, std::string& error) {
    const std::wstring full = GetFullPath(ready_file);
    const std::wstring directory = GetDirectoryName(full);
    const std::wstring expected = CombinePath(CombinePath(GetFullPath(install_root), L"cache"), L"gui_injector");
    if (NormalizeForComparison(directory) != NormalizeForComparison(expected)) {
        error = "--ready-file must be inside '" + ToUtf8(expected) + "', not '" + ToUtf8(directory) + "'";
        return false;
    }
    const std::wstring name = GetFileName(full);
    if (name.size() < 7 || !EqualsIgnoreCase(name.substr(name.size() - 6), L".ready")) {
        error = "--ready-file must name a '.ready' handshake file, not '" + ToUtf8(name) + "'";
        return false;
    }
    for (const wchar_t character : name) {
        const bool safe = (character >= L'0' && character <= L'9') || (character >= L'A' && character <= L'Z') ||
                          (character >= L'a' && character <= L'z') || character == L'.' || character == L'-' ||
                          character == L'_';
        if (!safe) {
            error = "--ready-file name '" + ToUtf8(name) + "' contains a character that is not allowed";
            return false;
        }
    }
    return true;
}

// Everything the updater writes, and everything it deletes recursively, must
// live below a real directory chain. A junction planted in an ancestor would
// redirect the work, journal or handshake files, and the recursive cleanup could
// then empty the directory the link points at.
bool ValidateRootPaths(const Options& options, std::string& error) {
    const std::wstring install_root = GetFullPath(options.install_root);
    if (!ValidateReadyFilePath(install_root, options.ready_file, error)) {
        return false;
    }
    const auto reject_linked = [&error](const std::wstring& path, const char* label) {
        if (HasReparsePointAncestor(path)) {
            error = std::string(label) + " '" + ToUtf8(path) +
                    "' is or is below a reparse point; refusing to follow a junction";
            return false;
        }
        return true;
    };
    const auto reject_linked_relative = [&error, &install_root](const std::string& relative, bool directory,
                                                                const char* label) {
        std::string reason;
        if (!RevalidateLinkFreeRelativePath(install_root, relative, directory, reason)) {
            error = std::string(label) + " is unsafe: " + reason;
            return false;
        }
        return true;
    };
    if (!reject_linked(install_root, "the install root")) {
        return false;
    }
    if (!reject_linked(GetFullPath(options.package), "the package folder")) {
        return false;
    }
    if (!reject_linked_relative("cache/gui_injector", true, "the handshake folder")) {
        return false;
    }
    if (!reject_linked_relative("logs/updater", true, "the updater state directory")) {
        return false;
    }
    const std::string ready_relative = "cache/gui_injector/" + ToUtf8(GetFileName(GetFullPath(options.ready_file)));
    if (!reject_linked_relative(ready_relative, false, "the ready handshake file")) {
        return false;
    }
    return true;
}

bool BuildPlan(const Options& options, Plan& plan, std::string& error, Logger& logger, bool launcher_closed) {
    plan = Plan();
    plan.install_root = GetFullPath(options.install_root);
    plan.package_root = GetFullPath(options.package);
    plan.branch = options.branch;
    plan.version = options.version;
    plan.manifest_sha256 = ToLowerAscii(options.manifest_sha256);

    if (!DirectoryExists(plan.install_root)) {
        error = "install root '" + ToUtf8(plan.install_root) + "' is not a directory";
        return false;
    }
    if (!DirectoryExists(plan.package_root)) {
        error = "package folder '" + ToUtf8(plan.package_root) + "' is not a directory";
        return false;
    }

    Manifest manifest;
    if (!LoadPackageManifest(options, manifest, error)) {
        return false;
    }
    if (!manifest.migration_sha256.empty()) {
        plan.migration_sha256 = manifest.migration_sha256;
        logger.Info("using migrate.json in place of manifest.json; sha256=" + manifest.migration_sha256);
        // Commit once all migration commands succeed, before either launcher completion
        // signal. If bookkeeping is interrupted, a normal repair can finish it.
        Operation marker;
        marker.kind = OperationKind::MigrationMarker;
        marker.destination = kMigrationMarker;
        manifest.operations.push_back(std::move(marker));
        // The launcher checks this installed copy's hash on restart. Generate the
        // record here so migrate.json need not contain its own hash.
        Operation record;
        record.kind = OperationKind::Copy;
        record.source = kMigrationFile;
        record.destination = kMigrationRecord;
        record.sha256 = manifest.migration_sha256;
        manifest.operations.push_back(std::move(record));
    } else {
        logger.Info("using manifest.json for a normal update");
    }

    Version baseline;
    if (!ReadBaselineVersion(plan.install_root, baseline, error)) {
        return false;
    }
    Version minimum;
    if (!ParseVersion(manifest.minimum_installer_version, minimum)) {
        error = "manifest minimumInstallerVersion is not major.minor.patch";
        return false;
    }
    if (CompareVersions(baseline, minimum) < 0) {
        error = "the installed launcher baseline " + FormatVersion(baseline) + " is older than the required " +
                FormatVersion(minimum) + "; install the current WorldOverhaul package once before updating";
        return false;
    }
    logger.Info("launcher baseline " + FormatVersion(baseline) + " satisfies minimum " +
                FormatVersion(minimum) + " with " + std::to_string(manifest.operations.size()) + " operations");

    logger.Trace("diagnostic build " __DATE__ " " __TIME__ "; executable=" + ToUtf8(options.self_path) + "; file-only logging; stderr disabled");
    const auto self = NormalizeForComparison(options.self_path);
    const auto ready = NormalizeForComparison(options.ready_file);
    const auto log_path = NormalizeForComparison(logger.path());
    std::uint64_t total_bytes = 0;
    std::vector<std::wstring> cleared_trees;
    std::vector<std::wstring> probe_directories;
    const auto add_probe = [&probe_directories](const std::wstring& directory) {
        const std::wstring key = NormalizeForComparison(directory);
        for (const std::wstring& existing : probe_directories) {
            if (NormalizeForComparison(existing) == key) {
                return;
            }
        }
        probe_directories.push_back(directory);
    };

    for (const Operation& operation : manifest.operations) {
        logger.Trace("verify begin: " + operation.destination + "; source=" + operation.source);
        PlanEntry entry;
        entry.kind = operation.kind;
        entry.relative_source = operation.source;
        entry.relative_destination = operation.destination;
        entry.sha256 = operation.sha256;
        entry.section = operation.section;
        entry.key = operation.key;
        entry.has_value = operation.has_value;
        entry.value = operation.value;
        entry.destination = CombinePath(plan.install_root, ToWide(operation.destination));

        if (operation.kind == OperationKind::Copy || operation.kind == OperationKind::Compare) {
            if (!RevalidateLinkFreeRelativePath(plan.package_root, operation.source, false, error)) {
                error = "unsafe package source '" + operation.source + "': " + error;
                return false;
            }
            entry.source = CombinePath(plan.package_root, ToWide(operation.source));
            logger.Trace("source path accepted; querying file: " + ToUtf8(entry.source));
            const FileInfo source = QueryFileInfo(entry.source);
            if (!source.exists || source.is_directory) {
                error = "package payload '" + operation.source + "' is missing";
                return false;
            }
            if (source.is_reparse_point) {
                error = "package payload '" + operation.source + "' is a reparse point";
                return false;
            }
            total_bytes += source.size;
            if (total_bytes > kMaxPayloadBytes) {
                error = "the package payload is larger than the supported 2 GiB";
                return false;
            }
            // Compare authenticates the exact bytes it parses after checking the destination.
            if (operation.kind == OperationKind::Copy) {
                try {
                    logger.Trace("hash begin: " + ToUtf8(entry.source));
                    const auto actual = ToLowerAscii(Sha256HexOfFile(entry.source));
                    logger.Trace("hash complete: " + actual);
                    if (actual != entry.sha256) {
                        error = "package payload '" + operation.source + "' does not match the manifest SHA-256";
                        return false;
                    }
                } catch (const std::exception& failure) {
                    error = std::string("cannot hash package payload '") + operation.source + "': " + failure.what();
                    return false;
                }
            }
        }

        logger.Trace("validate destination: " + operation.destination);
        std::string reason;
        const auto target = NormalizeForComparison(entry.destination);
        if (target == self || target == ready || target == log_path || target == NormalizeForComparison(logger.path())) {
            error = "operation targets a file used by the running updater ('" + operation.destination + "')";
            return false;
        }

        // Later operations see a clean tree. Its old contents may even have a
        // different file/directory layout. Apply rechecks each actual path.
        bool cleared = false;
        for (const auto& tree : cleared_trees) {
            if (target == tree || target.starts_with(tree + L"\\")) {
                cleared = true;
                break;
            }
        }
        const bool removing = operation.kind == OperationKind::RemoveDir;
        if (removing && !cleared) {
            if (IsPathWithin(self, target) || target == NormalizeForComparison(plan.package_root) ||
                IsPathWithin(plan.package_root, target) || IsPathWithin(target, plan.package_root)) {
                error = "remove-dir overlaps the running updater or Workshop package: " + operation.destination;
                return false;
            }
            // The ready file is consumed before apply. A live log, however, must
            // remain writable even when the update explicitly resets logs/.
            if (IsPathWithin(logger.path(), target)) {
                logger.OpenFallback(L"worldoverhaul-updater-" + std::to_wstring(GetCurrentProcessId()) + L".log");
                if (!logger.opened() || IsPathWithin(logger.path(), target)) {
                    error = "cannot move the active updater log outside " + operation.destination;
                    return false;
                }
                logger.Info("using a temporary log during removal of " + operation.destination);
            }
            const auto check = launcher_closed ? DirectoryRemoval::CheckAccess : DirectoryRemoval::Inspect;
            if (!ProcessDirectoryRemoval(plan.install_root, operation.destination, check, error)) return false;
            cleared_trees.push_back(target);
        } else if (!cleared && !RevalidateLinkFreeRelativePath(plan.install_root, operation.destination,
                                                               IsDirectoryOperation(operation.kind), reason)) {
            error = "destination '" + operation.destination + "' is unsafe: " + reason;
            return false;
        }
        if (operation.kind == OperationKind::Compare &&
            !CompareSettingsFile(entry.source, entry.destination, entry.sha256, CompareMode::Inspect, reason)) {
            error = "cannot compare '" + operation.destination + "': " + reason;
            return false;
        }
        // Probe the surviving parent for a deletion, never a directory it removes.
        const bool no_change = IsDirectoryOperation(operation.kind) &&
                               (removing ? !DirectoryExists(entry.destination) : DirectoryExists(entry.destination));
        if (!cleared && !no_change) {
            const std::wstring parent = NearestExistingDirectory(GetDirectoryName(entry.destination));
            if (parent.empty()) {
                error = "destination '" + operation.destination + "' has no writable parent directory";
                return false;
            }
            add_probe(parent);
        }
        plan.entries.push_back(std::move(entry));
        logger.Trace("verify complete: " + operation.destination);
    }

    // The manifest parser reserves this path. Commit the receipt last.
    PlanEntry receipt;
    receipt.kind = OperationKind::Receipt;
    receipt.relative_destination = kReceiptRelativePath;
    receipt.destination = CombinePath(plan.install_root, ToWide(kReceiptRelativePath));
    receipt.content = BuildReceiptText(plan);
    std::string receipt_reason;
    if (!RevalidateLinkFreeRelativePath(plan.install_root, receipt.relative_destination, false, receipt_reason)) {
        error = "the installed-version receipt path is unsafe: " + receipt_reason;
        return false;
    }
    const std::wstring receipt_parent = NearestExistingDirectory(GetDirectoryName(receipt.destination));
    if (receipt_parent.empty()) {
        error = "destination '" + std::string(kReceiptRelativePath) + "' has no writable parent directory";
        return false;
    }
    add_probe(receipt_parent);
    plan.entries.push_back(std::move(receipt));

    std::string probe_error;
    logger.Trace("write probe begin: " + ToUtf8(plan.install_root));
    if (!ProbeDirectoryWritable(plan.install_root, probe_error)) {
        error = probe_error;
        return false;
    }
    for (const std::wstring& directory : probe_directories) {
        logger.Trace("write probe begin: " + ToUtf8(directory));
        if (!ProbeDirectoryWritable(directory, probe_error)) {
            error = probe_error;
            return false;
        }
    }
    logger.Info("preflight accepted " + std::to_string(plan.entries.size()) + " operations against '" +
                ToUtf8(plan.install_root) + "'");
    return true;
}
// ---------------------------------------------------------------------------
// Ready handshake and restart
// ---------------------------------------------------------------------------

bool WriteReadyFile(const Options& options, const Plan& plan, std::string& error) {
    try {
        WriteFileBytesAtomic(options.ready_file, BuildReadyText(options, plan));
    } catch (const std::exception& failure) {
        error = std::string("cannot write the ready handshake file: ") + failure.what();
        return false;
    }
    return true;
}

bool WaitForExit(HANDLE process, int timeout_seconds, bool& exited) {
    const DWORD milliseconds = timeout_seconds <= 0 ? 0u : static_cast<DWORD>(timeout_seconds) * 1000u;
    const DWORD result = WaitForSingleObject(process, milliseconds);
    exited = result == WAIT_OBJECT_0;
    return result == WAIT_OBJECT_0 || result == WAIT_TIMEOUT;
}

bool RestartLauncher(const std::wstring& install_root, std::string& error) {
    const std::wstring executable = CombinePath(install_root, ToWide(kLauncherExecutableName));
    if (!FileExists(executable)) {
        error = "'" + ToUtf8(executable) + "' does not exist";
        return false;
    }
    STARTUPINFOW startup{};
    startup.cb = sizeof(startup);
    PROCESS_INFORMATION process{};
    std::wstring command = L"\"" + executable + L"\"";
    if (!CreateProcessW(executable.c_str(), command.data(), nullptr, nullptr, FALSE, 0, nullptr, install_root.c_str(),
                        &startup, &process)) {
        error = "cannot start '" + ToUtf8(executable) + "': " + FormatLastError();
        return false;
    }
    CloseHandle(process.hThread);
    CloseHandle(process.hProcess);
    return true;
}

// ---------------------------------------------------------------------------
// Elevation
// ---------------------------------------------------------------------------

std::wstring QuoteArgument(const std::wstring& argument) {
    return L"\"" + argument + L"\"";
}

std::wstring SupervisorArguments(const Options& options) {
    std::wstring arguments;
    const auto append = [&arguments](const wchar_t* name, const std::wstring& value) {
        if (!arguments.empty()) {
            arguments.push_back(L' ');
        }
        arguments += name;
        arguments += L" ";
        arguments += QuoteArgument(value);
    };
    append(L"--package", options.package);
    append(L"--install-root", options.install_root);
    append(L"--ready-file", options.ready_file);
    append(L"--manifest-sha256", ToWide(options.manifest_sha256));
    append(L"--branch", ToWide(options.branch));
    append(L"--version", ToWide(options.version));
    append(L"--parent-pid", std::to_wstring(options.parent_pid));
    append(L"--parent-start-ticks", std::to_wstring(options.parent_start_ticks));
#ifdef INJECTOR_UPDATER_TEST_HOOKS
    append(L"--timeout-seconds", std::to_wstring(options.timeout_seconds));
#endif
    arguments += L" --elevated";
    return arguments;
}

int RunElevatedSupervisor(const Options& options, Logger& logger) {
    std::wstring arguments = SupervisorArguments(options);
    std::vector<wchar_t> mutable_arguments(arguments.begin(), arguments.end());
    mutable_arguments.push_back(L'\0');
    SHELLEXECUTEINFOW info{};
    info.cbSize = sizeof(info);
    info.fMask = SEE_MASK_NOCLOSEPROCESS | SEE_MASK_NOASYNC;
    info.lpVerb = L"runas";
    info.lpFile = options.self_path.c_str();
    info.lpParameters = mutable_arguments.data();
    info.lpDirectory = options.install_root.c_str();
    info.nShow = SW_SHOWNORMAL;
    if (!ShellExecuteExW(&info)) {
        const DWORD failure = GetLastError();
        if (failure == ERROR_CANCELLED) {
            logger.Error("administrator approval was declined; the update was not applied");
        } else {
            logger.Error("cannot restart the updater with administrator rights: " + FormatWindowsError(failure));
        }
        return kExitPreflight;
    }
    logger.Info("waiting for the elevated updater to finish");
    UniqueHandle process(info.hProcess);
    WaitForSingleObject(process.get(), INFINITE);
    DWORD code = kExitPreflight;
    if (!GetExitCodeProcess(process.get(), &code)) {
        logger.Error("cannot read the elevated updater's exit code: " + FormatLastError());
        return kExitPreflight;
    }
    logger.Info("elevated updater finished with " + std::to_string(code) + " (" +
                ExitCodeName(static_cast<int>(code)) + ")");
    return static_cast<int>(code);
}
// ---------------------------------------------------------------------------
// Worker
// ---------------------------------------------------------------------------

std::string ExitSummary(int code) {
    return "exit " + std::to_string(code) + " (" + ExitCodeName(code) + ")";
}

int RunWorker(const Options& options, Logger& logger) {
    // No-ops in shipping builds; a test build can force a deterministic
    // interruption so the automated process tests exercise direct retries.
    SetTestCrashAfterMutations(options.test_crash_after_mutations);
    const std::wstring mutex_name = ExecuteUpdaterMutexName(options.install_root);
    UniqueHandle mutex(CreateMutexW(nullptr, FALSE, mutex_name.c_str()));
    if (!mutex) {
        logger.Error("cannot create the per-target update mutex: " + FormatLastError());
        return kExitConcurrentUpdate;
    }
    const DWORD wait = WaitForSingleObject(mutex.get(), 0);
    if (wait != WAIT_OBJECT_0 && wait != WAIT_ABANDONED) {
        logger.Error("another update for '" + ToUtf8(options.install_root) + "' is already running");
        return kExitConcurrentUpdate;
    }

    // Only the installed launcher instance may initiate this update.
    UniqueHandle parent;
    std::string error;
    if (!VerifyParentIdentity(options, parent, error)) {
        logger.Error(error);
        return kExitParentIdentity;
    }
    logger.Info("verified the launcher process " + std::to_string(options.parent_pid) + " (" +
                UtcTicksText(options.parent_start_ticks) + ")");

    if (FileExists(options.ready_file) && !DeleteFileIfExists(options.ready_file)) {
        logger.Warn("could not remove a stale ready file '" + ToUtf8(options.ready_file) + "'");
    }

    // Old transaction journals and backups are deliberately left untouched.
    Plan plan;
    if (!BuildPlan(options, plan, error, logger, false)) {
        logger.Error("preflight failed: " + error);
        return kExitPreflight;
    }

    // The old Protontricks wrapper can close the runtime as soon as the
    // parent exits. Repair its next invocation while the parent is alive.
    if (!options.elevated) RepairProtonShortcut(options.install_root, logger);

    if (!WriteReadyFile(options, plan, error)) {
        logger.Error(error);
        return kExitPreflight;
    }
    logger.Info("ready handshake written to " + ToUtf8(options.ready_file) + "; waiting for the launcher to exit");

    bool exited = false;
    if (!WaitForExit(parent.get(), options.timeout_seconds, exited)) {
        logger.Error("cannot wait for the launcher to exit: " + FormatLastError());
        return kExitParentExitTimeout;
    }
    if (!exited) {
        logger.Error("the launcher did not exit within " + std::to_string(options.timeout_seconds) +
                     " seconds; nothing was applied and the launcher was not terminated");
        return kExitParentExitTimeout;
    }
    logger.Info("launcher exited; verifying and applying directly from Workshop");
    // A marker created or removed while waiting must not switch the accepted instructions.
    const auto accepted_migration = plan.migration_sha256;
    bool verified = BuildPlan(options, plan, error, logger, true);
    if (verified && plan.migration_sha256 != accepted_migration) {
        error = "migration selection changed while waiting for the launcher to close; retry the update";
        verified = false;
    }
    if (!verified || !StopOtherLaunchers(options, logger, error) || !ApplyDirect(plan, logger, error)) {
        logger.Error("update failed: " + error);
#ifndef INJECTOR_UPDATER_TEST_HOOKS
        const auto message = ToWide("The launcher update failed.\n\n" + error +
            "\n\nRetry the update or reinstall the launcher. Details: " + ToUtf8(logger.path()));
        MessageBoxW(nullptr, message.c_str(), L"WorldOverhaul update failed", MB_OK | MB_ICONERROR);
#endif
        return kExitApplyFailed;
    }
    logger.Info("update applied successfully");

    std::string restart_error;
    logger.Trace("launcher restart begin");
    if (!RestartLauncher(options.install_root, restart_error)) {
        logger.Error("the update was applied but the launcher could not be restarted: " + restart_error);
#ifndef INJECTOR_UPDATER_TEST_HOOKS
        MessageBoxW(nullptr, ToWide("The update succeeded, but the launcher could not restart.\n\n" + restart_error).c_str(),
                    L"WorldOverhaul update", MB_OK | MB_ICONERROR);
#endif
        return kExitRestartFailed;
    }
    logger.Info("launcher restarted");
    return kExitSuccess;
}

}  // namespace

// The receipt is updater-owned state, not a manifest destination: the schema is
// fixed here so a package can never widen it.
std::string BuildReceiptText(const Plan& plan) {
    Json receipt = Json::Object();
    receipt.set("schemaVersion", Json::Integer(kReceiptSchemaVersion));
    receipt.set("branch", Json::String(plan.branch));
    receipt.set("version", Json::String(plan.version));
    receipt.set("manifestSha256", Json::String(plan.manifest_sha256));
    return receipt.dump(2) + "\n";
}

// The launcher accepts the handshake only after matching every field of this
// document against the attempt it started, so the whole shape is fixed here:
// the payload identity (branch/version/manifest digest), the process that must
// still be running, the parent instance this updater is waiting for, and the
// roots it actually preflighted.
std::string BuildReadyText(const Options& options, const Plan& plan) {
    Json ready = Json::Object();
    ready.set("schemaVersion", Json::Integer(kReadyFileSchemaVersion));
    ready.set("status", Json::String("ready"));
    ready.set("updaterPid", Json::Integer(static_cast<std::int64_t>(GetCurrentProcessId())));
    ready.set("parentPid", Json::Integer(static_cast<std::int64_t>(options.parent_pid)));
    ready.set("parentStartTicks", Json::Integer(static_cast<std::int64_t>(options.parent_start_ticks)));
    ready.set("installRoot", Json::String(ToUtf8(plan.install_root)));
    ready.set("packageRoot", Json::String(ToUtf8(plan.package_root)));
    ready.set("branch", Json::String(plan.branch));
    ready.set("version", Json::String(plan.version));
    ready.set("manifestSha256", Json::String(plan.manifest_sha256));
    ready.set("readyUtc", Json::String(FormatSystemTimeUtc()));
    return ready.dump(2) + "\n";
}

int ParseOptions(int argc, wchar_t** argv, Options& options, bool& parsed, std::string& error) {
    parsed = false;
    options = Options();
    if (argc > 0 && argv[0] != nullptr) {
        options.self_path = GetFullPath(argv[0]);
    }
    for (int index = 1; index < argc; ++index) {
        const std::wstring argument = argv[index];
        if (argument == L"--self-test") {
            options.self_test = true;
            continue;
        }
        if (argument == L"--elevated") {
            options.elevated = true;
            continue;
        }

        const bool takes_value = argument == L"--package" || argument == L"--install-root" ||
                                 argument == L"--ready-file" || argument == L"--manifest-sha256" ||
                                 argument == L"--branch" || argument == L"--version" || argument == L"--parent-pid" ||
                                 argument == L"--parent-start-ticks" || argument == L"--timeout-seconds" ||
                                 argument == L"--test-crash-after-mutations";
        if (!takes_value) {
            error = "unknown argument '" + ToUtf8(argument) + "'";
            return kExitUsage;
        }
        if (index + 1 >= argc) {
            error = "missing value for " + ToUtf8(argument);
            return kExitUsage;
        }
        const std::wstring value = argv[++index];
        if (argument == L"--package") {
            options.package = GetFullPath(value);
        } else if (argument == L"--install-root") {
            options.install_root = GetFullPath(value);
        } else if (argument == L"--ready-file") {
            options.ready_file = GetFullPath(value);
        } else if (argument == L"--manifest-sha256") {
            options.manifest_sha256 = ToLowerAscii(ToUtf8(value));
        } else if (argument == L"--branch") {
            options.branch = ToUtf8(value);
        } else if (argument == L"--version") {
            options.version = ToUtf8(value);
        } else if (argument == L"--parent-pid") {
            std::uint64_t pid = 0;
            if (!ParseUnsigned(value, pid) || pid == 0 || pid > 0xFFFFFFFFull) {
                error = "--parent-pid must be a positive decimal process id";
                return kExitUsage;
            }
            options.parent_pid = static_cast<std::uint32_t>(pid);
        } else if (argument == L"--parent-start-ticks") {
            if (!ParseUnsigned(value, options.parent_start_ticks) || options.parent_start_ticks == 0) {
                error = "--parent-start-ticks must be a positive decimal UTC DateTime tick count";
                return kExitUsage;
            }
        } else if (argument == L"--timeout-seconds") {
#ifndef INJECTOR_UPDATER_TEST_HOOKS
            error = "--timeout-seconds is only available in test builds";
            return kExitUsage;
#else
            std::uint64_t seconds = 0;
            if (!ParseUnsigned(value, seconds) || seconds == 0 || seconds > 86400) {
                error = "--timeout-seconds must be 1..86400";
                return kExitUsage;
            }
            options.timeout_seconds = static_cast<int>(seconds);
#endif
        } else if (argument == L"--test-crash-after-mutations") {
#ifndef INJECTOR_UPDATER_TEST_HOOKS
            error = "--test-crash-after-mutations is only available in test builds";
            return kExitUsage;
#else
            std::uint64_t count = 0;
            if (!ParseUnsigned(value, count) || count > 1000) {
                error = "--test-crash-after-mutations must be 0..1000";
                return kExitUsage;
            }
            options.test_crash_after_mutations = static_cast<int>(count);
#endif
        }
    }
    if (options.self_test) {
        parsed = true;
        return kExitSuccess;
    }
    if (options.package.empty()) {
        error = "missing required argument --package";
        return kExitUsage;
    }
    if (options.install_root.empty()) {
        error = "missing required argument --install-root";
        return kExitUsage;
    }
    if (options.ready_file.empty()) {
        error = "missing required argument --ready-file";
        return kExitUsage;
    }
    if (!DirectoryExists(options.package)) {
        error = "--package must name an existing folder";
        return kExitUsage;
    }
    if (!DirectoryExists(options.install_root)) {
        error = "--install-root must name an existing folder";
        return kExitUsage;
    }
    if (!IsHexDigest(options.manifest_sha256)) {
        error = "--manifest-sha256 must be the 64 character manifest digest from the trusted feed";
        return kExitUsage;
    }
    if (options.branch != "stable" && options.branch != "beta") {
        error = "--branch must be stable or beta";
        return kExitUsage;
    }
    Version version;
    if (!ParseVersion(options.version, version)) {
        error = "--version must be major.minor.patch";
        return kExitUsage;
    }
    if (options.parent_pid == 0) {
        error = "missing required argument --parent-pid";
        return kExitUsage;
    }
    if (options.parent_start_ticks == 0) {
        error = "missing required argument --parent-start-ticks";
        return kExitUsage;
    }
    if (!ValidateReadyFilePath(options.install_root, options.ready_file, error)) {
        return kExitUsage;
    }
    parsed = true;
    return kExitSuccess;
}

int Run(const Options& options) {
    // Refuse linked roots and handshake paths before writing with elevated rights.
    std::string path_error;
    if (!ValidateRootPaths(options, path_error)) {
        std::fprintf(stderr, "worldoverhaul_updater: %s\n", path_error.c_str());
        return kExitPreflight;
    }

    Logger logger;
    logger.Open(CombinePath(UpdaterStateDirectory(options), L"updater.log"));
    logger.Info("updater started: package='" + ToUtf8(options.package) + "' install-root='" +
                ToUtf8(options.install_root) + "' branch='" + options.branch + "' version='" + options.version +
                "' parent=" + std::to_string(options.parent_pid) + " timeout=" +
                std::to_string(options.timeout_seconds) + "s elevated=" + (options.elevated ? "yes" : "no"));

    std::string probe_error;
    const bool writable = ProbeDirectoryWritable(options.install_root, probe_error);
    if (!writable) {
        if (!options.elevated) {
            logger.Warn("the install root is not writable from this process (" + probe_error +
                        "); requesting elevation");
            // Release the install log while the elevated worker owns the tree.
            logger.OpenFallback(L"worldoverhaul-updater-supervisor-" + std::to_wstring(GetCurrentProcessId()) + L".log");
            const int code = RunElevatedSupervisor(options, logger);
            logger.Info("finished with " + ExitSummary(code));
            return code;
        }
        logger.Error("administrator rights are required to update '" + ToUtf8(options.install_root) + "' (" +
                     probe_error + ")");
        return kExitPreflight;
    }

    const int code = RunWorker(options, logger);
    logger.Info("finished with " + ExitSummary(code));
    return code;
}

}  // namespace updater
