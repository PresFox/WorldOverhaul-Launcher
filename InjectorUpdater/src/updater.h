#pragma once

// Command-line contract, exit codes and the end-to-end update flow of
// worldoverhaul_updater.exe.
//
//   worldoverhaul_updater.exe --package <absolute Workshop package folder>
//       --install-root <absolute WorldOverhaul folder> --parent-pid <id>
//       --parent-start-ticks <UTC DateTime ticks> --manifest-sha256 <expected digest>
//       --branch <stable|beta> --version <expected> --ready-file <absolute handshake file>
//
// The handshake file is pinned to <install-root>\cache\gui_injector\<name>.ready:
// the package cannot select a handshake location. After preflight the updater
// may repair the matching installer-owned Proton wrapper before signalling
// readiness. That path is independent of the manifest and command line.
//
// The launcher waits until the ready file appears or the updater exits, and only
// then closes itself. The updater writes the ready file only after process
// identity, manifest, payload, path safety and write access were verified, then
// waits for the exact parent instance to exit, terminates remaining launchers
// from this installation (also under Wine), applies files, and restarts the launcher.

#include <cstdint>
#include <string>

namespace updater {

enum ExitCode {
    kExitSuccess = 0,
    kExitUsage = 2,
    kExitParentIdentity = 3,
    kExitConcurrentUpdate = 4,
    kExitPreflight = 5,
    kExitParentExitTimeout = 6,
    kExitApplyFailed = 7,
    kExitRestartFailed = 9,
    kExitSelfTestFailed = 11,
};

// Fixed by the contract; the launcher must not wait forever.
constexpr int kHandshakeTimeoutSeconds = 120;
constexpr int kReadyFileSchemaVersion = 1;
constexpr const char* kLauncherExecutableName = "worldOverhaul.exe";
constexpr const char* kBaselineMarkerName = "launcher-baseline.json";

// Updater-owned installed-version receipt. This is deliberately not a manifest
// destination: the planner appends it to every plan, it is written only after
// the whole payload applied, without a rollback journal. It lets the next launcher start distinguish the branch/version the user
// selected from the package that is really installed.
constexpr const char* kReceiptRelativePath = "state/gui_injector/injector-update-receipt.json";
constexpr int kReceiptSchemaVersion = 1;

struct Options {
    std::wstring package;
    std::wstring install_root;
    std::wstring ready_file;
    std::string manifest_sha256;
    std::string branch;
    std::string version;
    std::uint32_t parent_pid = 0;
    std::uint64_t parent_start_ticks = 0;
    int timeout_seconds = kHandshakeTimeoutSeconds;
    // Test builds only (INJECTOR_UPDATER_TEST_HOOKS): interrupt Apply after this
    // many mutations so the automated tests can exercise direct retries. -1 keeps
    // the shipping behaviour of never interrupting.
    int test_crash_after_mutations = -1;
    bool elevated = false;         // internal: set by the elevation supervisor
    bool self_test = false;
    std::wstring self_path;
};

// Parses argv; returns kExitUsage with a message on malformed input.
int ParseOptions(int argc, wchar_t** argv, Options& options, bool& parsed, std::string& error);

int Run(const Options& options);

// Builds the exact bytes of the installed-version receipt. Exposed for the
// self-test so the asserted schema is the one the updater really writes.
struct Plan;
std::string BuildReceiptText(const Plan& plan);

// Builds the exact bytes of the ready handshake. The launcher must validate the
// structured document field by field (schemaVersion/status/payload identity and
// the parent pid + creation stamp it passed on the command line) instead of
// searching the file for a substring, so the shape is fixed here and asserted by
// the self-test rather than being assembled at the call site.
std::string BuildReadyText(const Options& options, const Plan& plan);

int RunSelfTests();

// Number of assertions the most recent RunSelfTests() call executed: the
// self-test prints it as evidence that the suite really ran.
int SelfTestCheckCount();

}  // namespace updater
