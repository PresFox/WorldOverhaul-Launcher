#pragma once
#include <string>
#include <vector>
#include "manifest.h"
namespace updater {
class Logger;
struct PlanEntry {
    OperationKind kind = OperationKind::Copy;
    std::string relative_source;       // copy/compare: package-relative source
    std::string relative_destination;  // install-root-relative file or directory
    std::wstring source;               // copy/compare: absolute package source
    std::wstring destination;          // absolute install-root destination
    std::string sha256;                // copy/compare: expected digest of the payload
    std::string section;               // appendSetting
    std::string key;                   // appendSetting
    bool has_value = false;            // appendSetting
    std::string value;                 // appendSetting
    std::string content;               // receipt: the exact bytes to write


};

struct Plan {
    std::wstring install_root;
    std::wstring package_root;
    std::string branch;
    std::string version;
    std::string manifest_sha256;
    std::string migration_sha256;  // Empty for normal updates, including already migrated installations.
    // Payload operations first; the updater appends its own receipt entry last.
    std::vector<PlanEntry> entries;
};

bool ApplyDirect(const Plan& plan, Logger& logger, std::string& error);
void SetTestCrashAfterMutations(int count);
} // namespace updater
