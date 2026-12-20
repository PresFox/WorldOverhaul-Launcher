#include "transaction.h"
#include "log.h"
#include "settings.h"
#include "util.h"
#include <algorithm>
#include <cstdlib>
namespace updater {
namespace {
#ifdef INJECTOR_UPDATER_TEST_HOOKS
int crash_after = -1;
#endif
}
void SetTestCrashAfterMutations(int count) {
#ifdef INJECTOR_UPDATER_TEST_HOOKS
    crash_after = count;
#else
    (void)count;
#endif
}
bool ApplyDirect(const Plan& plan, Logger& logger, std::string& error) {
    int mutations = 0;
    // Carry preferences forward before an earlier manifest operation can
    // replace or remove their legacy source. Other settings never trigger it.
    const auto launcher_settings = NormalizeForComparison(CombinePath(plan.install_root, ToWide(kLauncherSettingsPath)));
    const bool migrate = std::any_of(plan.entries.begin(), plan.entries.end(), [&](const PlanEntry& entry) {
        return (entry.kind == OperationKind::AppendSetting || entry.kind == OperationKind::Compare) &&
               NormalizeForComparison(CombinePath(plan.install_root, ToWide(entry.relative_destination))) == launcher_settings;
    });
    if (migrate && !MigrateLauncherSettings(plan.install_root, error)) {
        error = "cannot carry forward launcher settings: " + error;
        return false;
    }
    for (const auto& entry : plan.entries) {
        logger.Trace("apply begin: " + entry.relative_destination);
        std::string reason;
        if (!IsDirectoryOperation(entry.kind) &&
            !RevalidateLinkFreeRelativePath(plan.install_root, entry.relative_destination, false, reason)) {
            error = "cannot update '" + entry.relative_destination + "': " + reason;
            return false;
        }
        const auto destination = CombinePath(plan.install_root, ToWide(entry.relative_destination));
        try {
            switch (entry.kind) {
            case OperationKind::Compare:
            case OperationKind::Copy: {
                if (!RevalidateLinkFreeRelativePath(plan.package_root, entry.relative_source, false, reason)) {
                    error = "unsafe source '" + entry.relative_source + "': " + reason;
                    return false;
                }
                const auto source = CombinePath(plan.package_root, ToWide(entry.relative_source));
                if (entry.kind == OperationKind::Compare) {
                    if (!CompareSettingsFile(source, destination, entry.sha256, CompareMode::Apply, reason)) {
                        error = "cannot compare '" + entry.relative_destination + "': " + reason;
                        return false;
                    }
                    break;
                }
                logger.Trace("apply source hash begin: " + entry.relative_source);
                if (ToLowerAscii(Sha256HexOfFile(source)) != entry.sha256) {
                    error = "package payload '" + entry.relative_source + "' changed after verification";
                    return false;
                }
                logger.Trace("copy begin: " + entry.relative_source + " -> " + entry.relative_destination);
                if (!CopyFileReplace(source, destination)) {
                    error = "cannot replace '" + entry.relative_destination + "': " + FormatLastError();
                    return false;
                }
                logger.Trace("copy complete; destination hash begin: " + entry.relative_destination);
                if (ToLowerAscii(Sha256HexOfFile(destination)) != entry.sha256) {
                    error = "copied file '" + entry.relative_destination + "' does not match the manifest SHA-256; retry the update";
                    return false;
                }
                break;
            }
            case OperationKind::CreateDir:
                if (!CreateRelativeDirectories(plan.install_root, entry.relative_destination, reason)) {
                    error = "cannot create directory '" + entry.relative_destination + "': " + reason;
                    return false;
                }
                break;
            case OperationKind::RemoveDir:
                // This executes only after the parent launcher has exited.
                if (!ProcessDirectoryRemoval(plan.install_root, entry.relative_destination, DirectoryRemoval::Apply, error)) {
                    return false;
                }
                break;
            case OperationKind::Remove:
                if (!DeleteFileIfExists(destination)) {
                    error = "cannot remove '" + entry.relative_destination + "': " + FormatLastError();
                    return false;
                }
                break;
            case OperationKind::AppendSetting: {
                logger.Trace("append setting begin: " + entry.key);
                SettingsResult result;
                if (!ApplyAppendSetting(destination, entry.section, entry.key, entry.has_value, entry.value, result, reason)) {
                    error = "cannot append setting to '" + entry.relative_destination + "': " + reason;
                    return false;
                }
                break;
            }
            case OperationKind::MigrationMarker: {
                const auto temporary = WriteTemporarySibling(destination, plan.migration_sha256 + "\n");
                if (!MoveFileIfAbsent(temporary, destination)) {
                    const auto failure = GetLastError();
                    DeleteFileIfExists(temporary);
                    error = "cannot commit .migrated: " + FormatWindowsError(failure);
                    return false;
                }
                break;
            }
            case OperationKind::Receipt:
                logger.Trace("receipt write begin");
                WriteFileBytesAtomic(destination, entry.content);
                break;
            }
        } catch (const std::exception& failure) {
            error = "cannot update '" + entry.relative_destination + "': " + failure.what();
            return false;
        }
        logger.Info("applied " + entry.relative_destination);
        ++mutations;
#ifdef INJECTOR_UPDATER_TEST_HOOKS
        if (crash_after >= 0 && mutations >= crash_after) std::_Exit(70);
#endif
    }
    return true;
}
} // namespace updater
