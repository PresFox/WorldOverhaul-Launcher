// In-process self-test: deterministic unit coverage for the pieces that are hard
// to isolate in a process test (JSON strictness, version ordering, path safety,
// settings preservation, hashing and direct retries). Everything it touches
// lives in a unique temporary directory and is removed afterwards, so the
// self-test never touches a live installation or the game.

#include <cstdio>
#include <string>
#include <vector>

#include "json.h"
#include "log.h"
#include "manifest.h"
#include "proton_shortcut.h"
#include "settings.h"
#include "transaction.h"
#include "updater.h"
#include "util.h"

namespace updater {
namespace {

int g_failures = 0;
int g_checks = 0;

void Check(bool condition, const std::string& what) {
    ++g_checks;
    if (condition) {
        return;
    }
    ++g_failures;
    std::printf("FAIL %s\n", what.c_str());
}

void CheckThrows(const std::string& text, const std::string& what) {
    try {
        (void)Json::Parse(text);
        Check(false, what + " (parsed instead of failing)");
    } catch (const JsonError&) {
        ++g_checks;
    }
}

class TempDirectory final {
public:
    TempDirectory() {
        static int counter = 0;
        path_ = CombinePath(TemporaryDirectory(),
                            L"worldoverhaul-updater-selftest-" + std::to_wstring(GetCurrentProcessId()) + L"-" +
                                std::to_wstring(++counter));
        DeleteDirectoryRecursively(path_);
        CreateDirectories(path_);
    }
    ~TempDirectory() { DeleteDirectoryRecursively(path_); }
    const std::wstring& path() const { return path_; }

private:
    std::wstring path_;
};

// Directory helpers: nested parent creation, and recursive removal of a tree
// that mixes files and subdirectories. The removal path used to release the
// FindFirstFileW handle with CloseHandle, which fails with STATUS_INVALID_HANDLE
// and took the whole process down under a fail-fast abort.
void TestDirectoryHelpers() {
    TempDirectory temp;
    const std::wstring nested = CombinePath(CombinePath(CombinePath(temp.path(), L"a"), L"b"), L"c");
    Check(CreateDirectories(nested) && DirectoryExists(nested), "dirs: nested parents created");
    const auto empty = CombinePath(temp.path(), L"reports\\empty");
    std::string error;
    Check(RevalidateLinkFreeRelativePath(temp.path(), "reports/empty", true, error) && !DirectoryExists(empty),
          "create-dir: preflight does not create directories");
    Check(CreateRelativeDirectories(temp.path(), "reports/empty", error) && DirectoryExists(empty),
          "create-dir: creates an empty directory and missing parents");
    WriteFileBytes(CombinePath(empty, L"keep.txt"), "keep");
    Check(CreateRelativeDirectories(temp.path(), "reports/empty", error) &&
          ReadFileBytes(CombinePath(empty, L"keep.txt")) == "keep", "create-dir: retry preserves contents");
    Check(!RevalidateLinkFreeRelativePath(temp.path(), "reports/empty/keep.txt", true, error) &&
          !CreateRelativeDirectories(temp.path(), "reports/empty/keep.txt", error),
          "create-dir: existing file is rejected before and during apply");
    Check(!ProcessDirectoryRemoval(temp.path(), "reports/empty/keep.txt", DirectoryRemoval::Inspect, error),
          "remove-dir: reject regular file target");
    Check(ProcessDirectoryRemoval(temp.path(), "reports/empty", DirectoryRemoval::Inspect, error) &&
          ReadFileBytes(CombinePath(empty, L"keep.txt")) == "keep", "remove-dir: preflight is read-only");
    {
        UniqueHandle locked(CreateFileW(CombinePath(empty, L"keep.txt").c_str(), GENERIC_READ, FILE_SHARE_READ,
                                        nullptr, OPEN_EXISTING, 0, nullptr));
        Check(locked && !ProcessDirectoryRemoval(temp.path(), "reports/empty", DirectoryRemoval::CheckAccess, error),
              "remove-dir: detect a locked child before mutation");
    }
    Check(ProcessDirectoryRemoval(temp.path(), "reports/empty", DirectoryRemoval::CheckAccess, error),
          "remove-dir: delete access check succeeds after lock release");
    Check(ProcessDirectoryRemoval(temp.path(), "reports/empty", DirectoryRemoval::Apply, error) &&
          !DirectoryExists(empty) && DirectoryExists(CombinePath(temp.path(), L"reports")),
          "remove-dir: preserve parent directory");
    Check(ProcessDirectoryRemoval(temp.path(), "reports/empty", DirectoryRemoval::Apply, error),
          "remove-dir: missing directory is a successful retry");

    const std::wstring tree = CombinePath(temp.path(), L"tree");
    const std::wstring sub = CombinePath(tree, L"sub");
    CreateDirectories(sub);
    WriteFileBytes(CombinePath(tree, L"one.bin"), "1");
    WriteFileBytes(CombinePath(sub, L"two.bin"), "2");
    Check(DeleteDirectoryRecursively(tree), "dirs: recursive removal succeeded");
    Check(!FileExists(CombinePath(tree, L"one.bin")) && !DirectoryExists(tree),
          "dirs: recursive removal left nothing behind");
    Check(DeleteDirectoryRecursively(tree), "dirs: removing a missing directory is a no-op");
}

void TestProtonShortcut() {
    TempDirectory temp;
    using Result = ProtonShortcut::Result;
    // Installer fixture with a quoted path and a prefix outside the game library.
    const ProtonShortcut shortcut{"/games/My Library/SOVIET64.exe", "/steam/compatdata/784150/pfx", "784150"};
    Check(shortcut.Key() == "a1a5cee396354b63", "shortcut: Linux installer key");
    const auto path = CombinePath(temp.path(), ToWide("launch-" + shortcut.Key() + ".sh"));
    const auto header = "#!/usr/bin/env bash\n# WorldOverhaul installer integration " + shortcut.Key() +
        "\nset -eu\nexport WO_EXPECTED_PREFIX=/steam/compatdata/784150/pfx\n"
        "export WO_GAME_EXE='/games/My Library/SOVIET64.exe'\n"
        "export WO_INJECTOR='/games/My Library/WorldOverhaul/worldOverhaul.exe'\n"
        "export STEAM_DIR=/steam\nexport STEAM_COMPAT_DATA_PATH=/steam/compatdata/784150\n"
        "protontricks -c '\nset -eu\n";
    const std::string launch = R"sh(winebin=${WO_WINE:-wine}
winepathbin=${WO_WINEPATH:-winepath}

cd -- "$(dirname -- "$WO_INJECTOR")"
exec "$winebin" start /wait /unix "$WO_INJECTOR")sh";
    const std::string suffix = "\n' 784150 >\"$log\" 2>&1\n\ncode=$?\nexit \"$code\"\n";
    const auto script = header + launch + suffix;
    WriteFileBytes(path, script);
    Check(shortcut.Repair(path) == Result::Repaired, "shortcut: recognized Proton wrapper");
    const auto repaired = ReadFileBytes(path);
    Check(repaired.starts_with(header) && repaired.ends_with(suffix) && repaired.size() == script.size() &&
          repaired.find("wine ./worldOverhaul.exe || launcher_rc=$?\n\"${WINESERVER:-wineserver}\" -w\n"
                        "exit \"$launcher_rc\"") != std::string::npos,
          "shortcut: wait in the same command, preserving the launch status and wrapper offsets");
    Check(shortcut.Repair(path) == Result::Current && ReadFileBytes(path) == repaired,
          "shortcut: a second pass leaves the repaired file alone");
    auto skipped = [&](const std::string& input, const char* reason) {
        WriteFileBytes(path, input);
        Check(shortcut.Repair(path) == Result::Skipped && ReadFileBytes(path) == input, reason);
    };
    skipped(script.substr(script.find("set -eu")), "shortcut: foreign wrapper");
    skipped(std::string(script).replace(script.find("/pfx"), 4, "/other"), "shortcut: other prefix");
    skipped(std::string(script).replace(script.find("My Library"), 10, "Other"), "shortcut: other game");
    skipped(std::string(script).replace(script.find("worldOverhaul.exe"), 17, "other.exe"), "shortcut: other launcher");
    skipped(std::string(script).replace(script.find("protontricks"), 12, "bash"), "shortcut: plain Wine");
    skipped(header + "wine ./custom.exe" + suffix, "shortcut: customized command");
    skipped(header + launch + "\n" + launch + suffix, "shortcut: ambiguous launch commands");
    skipped(header + launch + "\n' 1234\n", "shortcut: wrong Steam app");
    WriteFileBytes(path, script);
    const auto link = CombinePath(temp.path(), L"alias.sh");
    if (CreateHardLinkW(link.c_str(), path.c_str(), nullptr)) {
        Check(shortcut.Repair(path) == Result::Skipped && ReadFileBytes(link) == script,
              "shortcut: shared file is untouched");
    }
}

void TestReadyText() {
    Options options;
    options.parent_pid = 4321;
    options.parent_start_ticks = 638900000000000000ull;
    Plan plan;
    plan.install_root = L"C:\\install root";
    plan.package_root = L"C:\\staging\\package";
    plan.branch = "stable";
    plan.version = "0.1.8";
    plan.manifest_sha256 = std::string(64, 'a');

    const Json ready = Json::Parse(BuildReadyText(options, plan));
    Check(ready.at("schemaVersion").as_int64() == kReadyFileSchemaVersion, "ready: schemaVersion 1");
    Check(ready.string_at("status") == "ready", "ready: status is ready");
    Check(ready.at("updaterPid").as_int64() == static_cast<std::int64_t>(GetCurrentProcessId()),
          "ready: names the running updater process");
    Check(ready.at("parentPid").as_int64() == 4321, "ready: names the parent process");
    Check(ready.at("parentStartTicks").as_int64() == 638900000000000000LL,
          "ready: names the parent creation stamp");
    Check(ready.string_at("installRoot") == "C:\\install root", "ready: install root");
    Check(ready.string_at("packageRoot") == "C:\\staging\\package", "ready: package root");
    Check(ready.string_at("branch") == "stable", "ready: branch");
    Check(ready.string_at("version") == "0.1.8", "ready: version");
    Check(ready.string_at("manifestSha256") == std::string(64, 'a'), "ready: manifest digest");
    Check(!ready.string_at("readyUtc").empty(), "ready: timestamp");
    Check(ready.members().size() == 11, "ready: no unexpected members");
}

void TestJson() {
    Check(Json::Parse("{\"a\":1}").at("a").as_int64() == 1, "json: integer member");
    Check(Json::Parse("[true,false,null]").items().size() == 3, "json: array");
    Check(Json::Parse("\"a\\u00e9b\"").as_string() == "a\xC3\xA9" "b", "json: \\u escape is UTF-8");
    Check(Json::Parse("\"a\\n\\t\\\"\"").as_string() == "a\n\t\"", "json: simple escapes");
    Check(Json::Parse("1e2").as_number() == 100.0, "json: exponent");
    Check(Json::Parse("-0.5").as_number() == -0.5, "json: negative fraction");
    Json object = Json::Object();
    object.set("k", Json::String("v"));
    Check(Json::Parse(object.dump()).at("k").as_string() == "v", "json: dump/parse round trip");
    Check(Json::Parse("\"\\uD83D\\uDE00\"").as_string() == "\xF0\x9F\x98\x80", "json: surrogate pair");

    CheckThrows("{\"a\":1,}", "json: trailing comma");
    CheckThrows("{\"a\":1}{\"b\":2}", "json: trailing content");
    CheckThrows("{\"a\":1,\"a\":2}", "json: duplicate member");
    CheckThrows("{a:1}", "json: bare member name");
    CheckThrows("01", "json: leading zero");
    CheckThrows("\"\\uD800\"", "json: lone high surrogate");
    CheckThrows("\"unterminated", "json: unterminated string");
    CheckThrows("", "json: empty document");
    std::string deep;
    for (int index = 0; index < 200; ++index) {
        deep += "[";
    }
    CheckThrows(deep, "json: depth limit");
}

void TestVersions() {
    Version version;
    Check(ParseVersion("0.1.8", version) && version.major == 0 && version.minor == 1 && version.patch == 8,
          "version: parse");
    Check(!ParseVersion("0.1", version), "version: two components rejected");
    Check(!ParseVersion("0.1.8.0", version), "version: four components rejected");
    Check(!ParseVersion("01.1.8", version), "version: leading zero rejected");
    Check(!ParseVersion("0.1.x", version), "version: non numeric rejected");
    Version older{0, 1, 7};
    Version newer{0, 1, 8};
    Check(CompareVersions(older, newer) < 0 && CompareVersions(newer, older) > 0, "version: ordering");
    Check(CompareVersions(newer, newer) == 0, "version: equality");
    Check(IsHexDigest(std::string(64, 'a')), "version: 64 hex characters accepted");
    Check(!IsHexDigest(std::string(63, 'a')), "version: 63 hex characters rejected");
    Check(!IsHexDigest(std::string(64, 'z')), "version: non hex rejected");
}

void TestPathSafety() {
    std::string error;
    Check(ValidateRelativePath("include/WorldOverhaul.Injector.dll", error), "path: include file accepted");
    Check(!ValidateRelativePath("../escape.dll", error), "path: traversal rejected");
    Check(!ValidateRelativePath("include/../../escape.dll", error), "path: nested traversal rejected");
    Check(!ValidateRelativePath("/absolute.dll", error), "path: rooted rejected");
    Check(!ValidateRelativePath("C:/windows/system32/evil.dll", error), "path: drive rejected");
    Check(!ValidateRelativePath("include/a.dll:stream", error), "path: alternate data stream rejected");
    Check(!ValidateRelativePath("include/*.dll", error), "path: wildcard rejected");
    Check(!ValidateRelativePath("include/a.dll ", error), "path: trailing space rejected");
    Check(!ValidateRelativePath("include//a.dll", error), "path: empty segment rejected");
    Check(!ValidateRelativePath("include/a.dll.", error), "path: trailing dot rejected");
    Check(!ValidateRelativePath("", error), "path: empty rejected");

    for (const char* path : {"worldOverhaul.exe", "navigation.ini", "include/sub/dir/file.dll",
                             "WorldOverhaulLoader.dll", "bin/WorldOverhaul.dll", "config/core/settings.ini",
                             "config/launcher/settings.ini", "vfx/launcher/trainmodels/rail.nmf",
                             "tutorials/launcher/start.txt", "state/gui_injector/other.json", "plain-file"}) {
        Check(ValidateManifestDestination(path, error), std::string("destination allowed: ") + path);
    }
    for (const char* path : {kReceiptRelativePath, "STATE\\Gui_Injector\\Injector-Update-Receipt.JSON",
                             "state/gui_injector", "launcher-baseline.json", "launcher-baseline.json/child",
                             "WorldOverhaul_Updater.exe",
                             "bin/../x.dll", "vfx\\..\\x", "config/nul.txt", "aux/config.ini", "COM1"}) {
        Check(!ValidateManifestDestination(path, error), std::string("destination rejected: ") + path);
    }
}

void TestManifest() {
    const std::string valid =
        R"({"schemaVersion":1,"type":"injector","branch":"stable","version":"0.1.8",)"
        R"("minimumInstallerVersion":"0.1.8","operations":[{"operation":"copy","source":"payload/a.dll",)"
        R"("destination":"include/a.dll","sha256":")" + std::string(64, 'a') + R"("}]})";
    Manifest manifest;
    std::string error;
    Check(ParseManifest(valid, "stable", "0.1.8", manifest, error), "manifest: valid document accepted: " + error);
    Check(manifest.operations.size() == 1, "manifest: one operation");
    Check(!ParseManifest(valid, "beta", "0.1.8", manifest, error), "manifest: branch mismatch rejected");
    Check(!ParseManifest(valid, "stable", "0.1.9", manifest, error), "manifest: version mismatch rejected");
    Check(!ParseManifest(R"({"schemaVersion":2,"type":"injector","branch":"stable","version":"0.1.8",)"
                         R"("minimumInstallerVersion":"0.1.8","operations":[]})",
                         "stable", "0.1.8", manifest, error),
          "manifest: schema version rejected");
    Check(!ParseManifest(R"({"schemaVersion":1,"type":"injector","branch":"stable","version":"0.1.8",)"
                         R"("minimumInstallerVersion":"0.1.8","operations":[{"operation":"exec",)"
                         R"("command":"calc.exe"}]})",
                         "stable", "0.1.8", manifest, error),
          "manifest: arbitrary operation rejected");
    Check(!ParseManifest(R"({"schemaVersion":1,"type":"injector","branch":"stable","version":"0.1.8",)"
                         R"("minimumInstallerVersion":"0.1.8","operations":[{"operation":"copy","source":"a",)"
                         R"("destination":"../escape.dll","sha256":")" + std::string(64, 'a') + R"("}]})",
                         "stable", "0.1.8", manifest, error),
          "manifest: traversal destination rejected");
    Check(!ParseManifest(R"({"schemaVersion":1,"type":"injector","branch":"stable","version":"0.1.8",)"
                         R"("minimumInstallerVersion":"0.1.8","operations":[{"operation":"remove",)"
                         R"("destination":"include/**"}]})",
                         "stable", "0.1.8", manifest, error),
          "manifest: recursive remove rejected");
    Check(!ParseManifest(R"({"schemaVersion":1,"type":"injector","branch":"stable","version":"0.1.8",)"
                         R"("minimumInstallerVersion":"0.1.8","operations":[{"operation":"copy","source":"a",)"
                         R"("destination":"worldoverhaul_updater.exe","sha256":")" + std::string(64, 'a') +
                         R"("}]})",
                         "stable", "0.1.8", manifest, error),
          "manifest: self replacement rejected");
    Check(!ParseManifest(R"({"schemaVersion":1,"type":"injector","branch":"stable","version":"0.1.8",)"
                         R"("minimumInstallerVersion":"0.1.8","operations":[{"operation":"remove",)"
                         R"("destination":"worldoverhaul_updater.exe"}]})",
                         "stable", "0.1.8", manifest, error), "manifest: updater removal rejected");
    Check(!ParseManifest(R"({"schemaVersion":1,"type":"injector","branch":"stable","version":"0.1.8",)"
                         R"("minimumInstallerVersion":"0.1.8","operations":[{"operation":"copy","source":"a",)"
                         R"("destination":"include/worldoverhaul_updater.exe","sha256":")" + std::string(64, 'a') + R"("}]})",
                         "stable", "0.1.8", manifest, error), "manifest: nested updater copy rejected");
    Check(!ParseManifest(R"({"schemaVersion":1,"type":"injector","branch":"stable","version":"0.1.8",)"
                         R"("minimumInstallerVersion":"0.1.8","operations":[{"operation":"receipt",)"
                         R"("destination":"state/gui_injector/injector-update-receipt.json"}]})",
                         "stable", "0.1.8", manifest, error),
          "manifest: the updater-only receipt operation is rejected");
    Check(!ParseManifest(R"({"schemaVersion":1,"type":"injector","branch":"stable","version":"0.1.8",)"
                         R"("minimumInstallerVersion":"0.1.8","operations":[{"operation":"copy","source":"a",)"
                         R"("destination":"state/gui_injector/injector-update-receipt.json","sha256":")" +
                             std::string(64, 'a') + R"("}]})",
                         "stable", "0.1.8", manifest, error),
          "manifest: the updater receipt cannot be supplied by a package");
    Check(!ParseManifest(R"({"schemaVersion":1,"type":"injector","branch":"stable","version":"0.1.8",)"
                         R"("minimumInstallerVersion":"0.1.8","operations":[{"operation":"copy","source":"a",)"
                         R"("destination":"include/a.dll","sha256":")" + std::string(64, 'a') +
                         R"(","comment":"hi"}]})",
                         "stable", "0.1.8", manifest, error),
          "manifest: unknown operation member rejected");
    Check(!ParseManifest(R"({"schemaVersion":1,"type":"injector","branch":"stable","version":"0.1.8",)"
                         R"("minimumInstallerVersion":"0.1.8","operations":[],"extra":1})",
                         "stable", "0.1.8", manifest, error),
          "manifest: unknown top-level member rejected");

    const auto appendManifest = [](const std::string& path, const std::string& section,
                                   const std::string& key, const std::string& json_value) {
        return R"({"schemaVersion":1,"type":"injector","branch":"stable","version":"0.1.8",)"
               R"("minimumInstallerVersion":"0.1.8","operations":[{"operation":"appendSetting","path":")" + path +
               R"(","section":")" + section + R"(","key":")" + key + R"(","value":)" + json_value + "}]}";
    };
    manifest = Manifest{};
    Check(ParseManifest(appendManifest("config/launcher/settings.ini", "", "LANGUAGE", "\"en\""),
                        "stable", "0.1.8", manifest, error), "manifest: launcher language setting accepted");
    Check(manifest.operations.size() == 1 && manifest.operations[0].key == "language" && manifest.operations[0].has_value,
          "manifest: appended setting key normalized");
    Check(ParseManifest(appendManifest("config/launcher/settings.ini", "", "discord_username", "\"\""),
                        "stable", "0.1.8", manifest, error), "manifest: empty string value accepted");
    Check(ParseManifest(appendManifest("config/core/settings.ini", "", "hints", "\"1\""),
                        "stable", "0.1.8", manifest, error), "manifest: component settings accepted");
    Check(!ParseManifest(appendManifest(kReceiptRelativePath, "", "hints", "\"1\""),
                         "stable", "0.1.8", manifest, error), "manifest: append to receipt rejected");
    Check(!ParseManifest(appendManifest("../settings.ini", "", "hints", "\"1\""),
                         "stable", "0.1.8", manifest, error), "manifest: append traversal rejected");
    const auto parse_ops = [&](const std::string& operations) {
        Manifest parsed;
        return ParseManifest(R"({"schemaVersion":1,"type":"injector","branch":"stable","version":"0.1.8",)"
                             R"("minimumInstallerVersion":"0.1.8","operations":[)" + operations + "]}",
                             "stable", "0.1.8", parsed, error);
    };
    Check(parse_ops(R"({"operation":"copy","source":"payload/x","destination":"vfx/launcher/x","sha256":")" +
                    std::string(64, 'b') + R"("},{"operation":"remove","destination":"obsolete.ini"})"),
          "manifest: asset copy and root cleanup accepted");
    Check(!parse_ops(R"({"operation":"remove","destination":"VFX\\Old"},{"operation":"remove","destination":"vfx/old"})"),
          "manifest: case and separator aliases rejected");
    Check(!parse_ops(R"({"operation":"remove","destination":"x/y"},{"operation":"remove","destination":"x"})"),
          "manifest: file cannot also be a parent directory");
    const std::string mkdir = R"({"operation":"create-dir","destination":"vfx/launcher"})";
    const std::string child = R"({"operation":"create-dir","destination":"vfx/launcher/empty"})";
    const std::string file = R"({"operation":"remove","destination":"vfx/launcher/item"})";
    Check(parse_ops(mkdir + "," + child + "," + file) && parse_ops(file + "," + child + "," + mkdir),
          "create-dir: explicit parents work before and after child operations");
    Check(!parse_ops(mkdir + R"(,{"operation":"remove","destination":"VFX\\Launcher"})") &&
          !parse_ops(R"({"operation":"remove","destination":"vfx"},)" + mkdir),
          "create-dir: rejects file and directory conflicts");
    Check(!parse_ops(R"({"operation":"create-dir","destination":"../escape"})") &&
          !parse_ops(R"({"operation":"create-dir","destination":".migrated"})") &&
          !parse_ops(R"({"operation":"create-dir","destination":"x","source":"y"})"),
          "create-dir: rejects unsafe paths, reserved records and unexpected fields");
    const std::string reset = R"({"operation":"remove-dir","destination":"vfx/launcher"})";
    Check(parse_ops(reset + "," + mkdir + "," + child) &&
          parse_ops(R"({"operation":"remove-dir","destination":"include"})"),
          "remove-dir: root-level and nested directory resets accepted");
    Check(!parse_ops(R"({"operation":"remove-dir","destination":"."})") &&
          !parse_ops(R"({"operation":"remove-dir","destination":"../outside"})") &&
          !parse_ops(R"({"operation":"remove-dir","destination":"C:/outside"})") &&
          !parse_ops(R"({"operation":"remove-dir","destination":"vfx/*"})") &&
          !parse_ops(R"({"operation":"remove-dir","destination":".migrated"})"),
          "remove-dir: root, traversal, absolute paths, wildcards and marker rejected");
    Check(parse_ops(R"({"operation":"appendSetting","path":"cfg.ini","section":"","key":"a","value":"1"},)"
                    R"({"operation":"appendSetting","path":"cfg.ini","section":"","key":"b","value":"0"})"),
          "manifest: distinct settings in one file accepted");
    Check(!parse_ops(R"({"operation":"remove","destination":"cfg.ini"},)"
                     R"({"operation":"appendSetting","path":"cfg.ini","section":"","key":"b","value":"0"})"),
          "manifest: competing file and setting operations rejected");
    const auto compare = [](const std::string& path) {
        return R"({"operation":"compare","source":"payload/defaults","destination":")" + path +
            R"(","sha256":")" + std::string(64, 'c') + R"("})";
    };
    const auto settings = compare("config/launcher/settings.ini");
    const std::string clear = R"({"operation":"remove-dir","destination":"CONFIG"})";
    Check(parse_ops(settings), "compare: file with source digest accepted");
    Check(!parse_ops(settings + "," + clear) && !parse_ops(clear + "," + settings),
          "compare: reject a reset in either order");
    Check(!parse_ops(settings + "," + settings) && !parse_ops(compare("bin/test.DLL")) &&
          !parse_ops(compare("tool.exe")) && !parse_ops(compare("config/../outside")),
          "compare: reject multiple writers, executables and traversal");
    Check(!parse_ops(R"({"operation":"compare","source":"defaults","destination":"settings.ini"})"),
          "compare: missing digest rejected");
    Check(!ParseManifest(appendManifest("config/launcher/settings.ini", "", "$LANGUAGE", "\"en\""),
                         "stable", "0.1.8", manifest, error), "manifest: token setting rejected");
    Check(!ParseManifest(appendManifest("config/launcher/settings.ini", "", "dll_allowed", "null"),
                         "stable", "0.1.8", manifest, error), "manifest: bare presence flag rejected");
    Check(!ParseManifest(appendManifest("config/launcher/settings.ini", "general", "language", "\"en\""),
                         "stable", "0.1.8", manifest, error), "manifest: nonempty settings section rejected");
}

void TestHashAndSettings() {
    Check(Sha256HexOfBuffer("") == "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855",
          "sha256: empty vector");
    Check(Sha256HexOfBuffer("abc") == "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad",
          "sha256: abc vector");

    TempDirectory temp;
    const std::wstring ini = CombinePath(temp.path(), L"config/launcher/settings.ini");
    const std::string original = "release_branch=stable\n\n# comment stays\nsteam_timeout_seconds=30\n";
    WriteFileBytes(ini, original);
    SettingsResult result = SettingsResult::AlreadyPresent;
    std::string error;
    Check(ApplyAppendSetting(ini, "", "LANGUAGE", true, "en", result, error) && result == SettingsResult::Appended,
          "settings: appended new key: " + error);
    std::string updated = ReadFileBytes(ini);
    Check(updated.compare(0, original.size(), original) == 0, "settings: existing bytes preserved");
    Check(SettingsContainsKey(updated, "", "language"), "settings: new key present");
    Check(updated.find("language=en\n") != std::string::npos, "settings: lowercase key=value written");
    Check(ApplyAppendSetting(ini, "", "Language", true, "ru", result, error) &&
              result == SettingsResult::AlreadyPresent,
          "settings: case-insensitive idempotence");
    Check(ReadFileBytes(ini) == updated, "settings: second call did not rewrite the file");
    Check(ApplyAppendSetting(ini, "", "dll_allowed", true, "0", result, error) &&
              result == SettingsResult::Appended,
          "settings: explicit false appended");
    Check(ReadFileBytes(ini).find("dll_allowed=0\n") != std::string::npos, "settings: false value is its own line");
    ApplyAppendSetting(ini, "", "spaced", true, "two words", result, error);
    Check(ReadFileBytes(ini).find("spaced=two words\n") != std::string::npos, "settings: spaces remain unquoted");
    ApplyAppendSetting(ini, "", "empty", true, "", result, error);
    Check(ReadFileBytes(ini).find("empty=\n") != std::string::npos, "settings: empty value retained");
    WriteFileBytes(ini, "\xEF\xBB\xBF# comment\r\na=1\r\n");
    ApplyAppendSetting(ini, "", "b", true, "2", result, error);
    Check(ReadFileBytes(ini) == "\xEF\xBB\xBF# comment\r\na=1\r\nb=2\r\n", "settings: BOM and CRLF preserved");

    // Key whitespace and comments are recognised, while old tokens are not.
    WriteFileBytes(ini, "; leading comment\n\t$TABBED\t1\nName = Value\n");
    Check(!SettingsContainsKey(ReadFileBytes(ini), "", "$TABBED"), "settings: token syntax is not recognised");
    Check(SettingsContainsKey(ReadFileBytes(ini), "", "Name"), "settings: 'Name = Value' reads as the key Name");
    Check(SettingsContainsKey(ReadFileBytes(ini), "", "name"), "settings: key matching is case-insensitive");
    Check(ApplyAppendSetting(ini, "", "NAME", true, "Other", result, error) &&
              result == SettingsResult::AlreadyPresent,
          "settings: a spaced key=value already counts as present");
    Check(ReadFileBytes(ini).find("Name = Value") != std::string::npos,
          "settings: an existing entry is never reformatted");

    // Invalid additions never mutate the file.
    updated = ReadFileBytes(ini);
    Check(!ApplyAppendSetting(ini, "alpha", "new_key", true, "3", result, error),
          "settings: sections are refused");
    Check(!ApplyAppendSetting(ini, "", "$NEW", true, "1", result, error),
          "settings: tokens are refused");
    Check(!ApplyAppendSetting(ini, "", "bare", false, "", result, error),
          "settings: missing values are refused");
    Check(!ApplyAppendSetting(ini, "", "newline", true, "1\nother=2", result, error),
          "settings: multiline values are refused");
    Check(!ApplyAppendSetting(ini, "", "Bad Key", true, "1", result, error),
          "settings: a key with a space is refused");
    Check(!ApplyAppendSetting(ini, "", "Semi;colon", true, "1", result, error),
          "settings: a key with ';' is refused");
    Check(ReadFileBytes(ini) == updated, "settings: invalid additions preserve file bytes");
}

void TestSettingsComparison() {
    TempDirectory temp;
    Plan plan;
    plan.package_root = CombinePath(temp.path(), L"package");
    plan.install_root = CombinePath(temp.path(), L"install");
    CreateDirectories(plan.install_root);
    const auto source = CombinePath(plan.package_root, L"defaults");
    const auto target = CombinePath(plan.install_root, ToWide(kLauncherSettingsPath));
    const std::string defaults = "# package\nui_mode=\ndiscord_username=\nrequired_workshop_id=\nlanguage=en\n";
    const auto digest = Sha256HexOfBuffer(defaults);
    WriteFileBytes(source, defaults);
    std::string error;
    const auto apply = [&] { return CompareSettingsFile(source, target, digest, CompareMode::Apply, error); };
    Check(CompareSettingsFile(source, target, digest, CompareMode::Inspect, error) && !FileExists(target),
          "compare: inspection never installs defaults");
    Check(apply() && ReadFileBytes(target) == defaults, "compare: missing file gets exact defaults");
    const std::string local = "\xef\xbb\xbf# player\r\nUI_MODE = player\r\nold=1\r\ndiscord_username=\r\n"
                              "required_workshop_id=42 CONTENT\r\nrequired_workshop_id=43 CONTENT\r\nold=2";
    const std::string expected = "\xef\xbb\xbf# player\r\nUI_MODE = player\r\ndiscord_username=\r\n"
                                 "required_workshop_id=42 CONTENT\r\nrequired_workshop_id=43 CONTENT\r\nlanguage=en\r\n";
    WriteFileBytes(target, local);
    Check(CompareSettingsFile(source, target, digest, CompareMode::Inspect, error) && ReadFileBytes(target) == local,
          "compare: preflight leaves installed preferences alone");
    Check(apply() && ReadFileBytes(target) == expected, "compare: keep BOM, CRLF, repeated values and empty settings");
    Check(apply() && ReadFileBytes(target) == expected, "compare: retry is idempotent");
    WriteFileBytes(source, "tampered=1\n");
    Check(!apply() && ReadFileBytes(target) == expected, "compare: changed source leaves settings untouched");
    WriteFileBytes(source, defaults);
    WriteFileBytes(target, std::string("bad\0data", 8));
    Check(!apply() && ReadFileBytes(target) == std::string("bad\0data", 8), "compare: binary local file rejected");
    const auto utf16 = [](const std::wstring& text) {
        return std::string("\xff\xfe") + std::string(reinterpret_cast<const char*>(text.data()), text.size() * sizeof(wchar_t));
    };
    WriteFileBytes(target, utf16(L"language=ru\nold=1\n"));
    Check(apply() && ReadFileBytes(target) == utf16(L"language=ru\nui_mode=\ndiscord_username=\nrequired_workshop_id=\n"),
          "compare: retain an existing Unicode encoding");
    DeleteFileIfExists(target);
    WriteFileBytes(CombinePath(plan.install_root, L"injector.ini"), "$UI_MODE asset_creator\n$DISCORD_USERNAME player\n");
    PlanEntry setting;
    setting.kind = OperationKind::Compare;
    setting.relative_source = "defaults";
    setting.relative_destination = kLauncherSettingsPath;
    setting.sha256 = digest;
    plan.entries = {setting};
    Logger logger;
    Check(ApplyDirect(plan, logger, error) && ReadFileBytes(target) ==
          "ui_mode=asset_creator\ndiscord_username=player\nrequired_workshop_id=\nlanguage=en\n",
          "compare: migrate legacy preferences before merging defaults");
}

// Staging verifies every payload file against the manifest digest before a single
// byte is backed up or replaced, so a package whose bytes do not match its own
// manifest is refused with the install root untouched.
void TestDirectApply() {
    TempDirectory temp;
    Plan plan;
    plan.install_root = CombinePath(temp.path(), L"install");
    plan.package_root = CombinePath(temp.path(), L"package");
    CreateDirectories(plan.install_root);
    CreateDirectories(plan.package_root);
    WriteFileBytes(CombinePath(plan.package_root, L"a"), "new");
    WriteFileBytes(CombinePath(plan.install_root, L"old"), "old");
    const std::string legacy = "\xEF\xBB\xBF# saved preferences\r\n$UI_MODE asset_creator\r\n$DISCORD_USERNAME \"two words\"\r\n$START\r\n$launchDebug\r\n$IS_DEV\r\n$DLL_ALLOWED\r\n$STEAM_TIMEOUT_SECONDS 42\r\n";
    WriteFileBytes(CombinePath(plan.install_root, L"injector.ini"), legacy);
    PlanEntry copy;
    copy.relative_source = "a"; copy.relative_destination = "include/a.dll";
    copy.sha256 = Sha256HexOfBuffer("new");
    PlanEntry remove; remove.kind = OperationKind::Remove; remove.relative_destination = "old";
    PlanEntry setting; setting.kind = OperationKind::AppendSetting; setting.relative_destination = "config/launcher/settings.ini";
    setting.key = "language"; setting.has_value = true; setting.value = "en";
    PlanEntry receipt; receipt.kind = OperationKind::Receipt; receipt.relative_destination = kReceiptRelativePath;
    receipt.content = "success";
    PlanEntry component = setting;
    component.relative_destination = "config/core/settings.ini";
    component.key = "hints"; component.value = "1";
    plan.entries = {component};
    Logger logger; std::string error;
    Check(ApplyDirect(plan, logger, error), "direct append to component settings");
    Check(ReadFileBytes(CombinePath(plan.install_root, L"config/core/settings.ini")) == "hints=1\n",
          "component settings contain just the missing key");
    Check(!FileExists(CombinePath(plan.install_root, ToWide(kLauncherSettingsPath))),
          "component settings do not migrate launcher preferences");
    Plan cleanup;
    cleanup.install_root = CombinePath(temp.path(), L"cleanup");
    WriteFileBytes(CombinePath(cleanup.install_root, L"injector.ini"), "$UI_MODE player\n");
    auto retire = remove;
    retire.relative_destination = "injector.ini";
    cleanup.entries = {retire, setting};
    Check(ApplyDirect(cleanup, logger, error) &&
          !FileExists(CombinePath(cleanup.install_root, L"injector.ini")) &&
          ReadFileBytes(CombinePath(cleanup.install_root, ToWide(kLauncherSettingsPath))) == "ui_mode=player\nlanguage=en\n",
          "launcher preferences survive a removal before appendSetting");
    plan.entries = {copy, remove, setting, receipt};
    Check(ApplyDirect(plan, logger, error), "direct apply copy/remove/setting/receipt: " + error);
    Check(ReadFileBytes(CombinePath(plan.install_root, L"include/a.dll")) == "new", "direct copied source");
    Check(!FileExists(CombinePath(plan.install_root, L"old")), "direct removed file");
    Check(ReadFileBytes(CombinePath(plan.install_root, L"config/launcher/settings.ini")).find("language=en") != std::string::npos, "direct appended setting");
    const auto migrated = ReadFileBytes(CombinePath(plan.install_root, L"config/launcher/settings.ini"));
    Check(migrated == "\xEF\xBB\xBF# saved preferences\r\nui_mode=asset_creator\r\ndiscord_username=\"two words\"\r\nauto_start=1\r\nlaunch_debug=1\r\nis_dev=1\r\ndll_allowed=1\r\nsteam_timeout_seconds=42\r\nlanguage=en\r\n",
          "direct migrates saved choices before adding defaults");
    Check(ReadFileBytes(CombinePath(plan.install_root, L"injector.ini")) == legacy,
          "direct preserves legacy source bytes");
    Check(ApplyDirect(plan, logger, error), "direct retry is idempotent: " + error);
    Check(ReadFileBytes(CombinePath(plan.install_root, L"config/launcher/settings.ini")) == migrated,
          "direct retry never remigrates or duplicates settings");
    WriteFileBytes(CombinePath(plan.install_root, L"injector.ini"), "$UI_MODE player\n");
    Check(MigrateLauncherSettings(plan.install_root, error) && ReadFileBytes(CombinePath(plan.install_root, L"config/launcher/settings.ini")) == migrated,
          "existing new settings win over changed legacy source");

    const auto fallback = CombinePath(temp.path(), L"fallback");
    WriteFileBytes(CombinePath(fallback, L"config/gui_injector/injector.ini"), "$RELEASE_BRANCH beta\n");
    Check(MigrateLauncherSettings(fallback, error) && ReadFileBytes(CombinePath(fallback, L"config/launcher/settings.ini")) == "release_branch=beta\n",
          "migration supports earlier config directory without adding defaults");
    const auto malformed = CombinePath(temp.path(), L"malformed");
    WriteFileBytes(CombinePath(malformed, L"injector.ini"), "$IS_DEV 1\n");
    Check(!MigrateLauncherSettings(malformed, error) && !FileExists(CombinePath(malformed, L"config/launcher/settings.ini")),
          "invalid legacy flag never seeds a partial new file");
    WriteFileBytes(CombinePath(plan.package_root, L"a"), "tampered");
    DeleteFileIfExists(CombinePath(plan.install_root, ToWide(kReceiptRelativePath)));
    Check(!ApplyDirect(plan, logger, error), "direct rejects changed source");
    Check(!FileExists(CombinePath(plan.install_root, ToWide(kReceiptRelativePath))), "direct failure has no receipt");
}

void TestReadOnlyReplacement() {
    wchar_t temp[MAX_PATH]; GetTempPathW(MAX_PATH, temp);
    const auto root = CombinePath(temp, L"wo-readonly-" + std::to_wstring(GetCurrentProcessId()));
    CreateDirectories(root);
    const auto source = CombinePath(root, L"source");
    const auto dest = CombinePath(root, L"dest");
    WriteFileBytes(source, "new"); WriteFileBytes(dest, "old");
    WriteFileBytes(dest + L".tmp", "untouched");
    WriteFileBytes(dest + L".updater-new", "untouched");
    WriteFileBytes(CombinePath(root, L".updater-write-probe"), "untouched");
    SetFileAttributesW(source.c_str(), FILE_ATTRIBUTE_READONLY);
    SetFileAttributesW(dest.c_str(), FILE_ATTRIBUTE_READONLY | FILE_ATTRIBUTE_HIDDEN);
    Check(CopyFileReplace(source, dest), "replace read-only destination from read-only source");
    Check(ReadFileBytes(dest) == "new", "read-only replacement content");
    Check((GetFileAttributesW(dest.c_str()) & (FILE_ATTRIBUTE_READONLY | FILE_ATTRIBUTE_HIDDEN)) == FILE_ATTRIBUTE_HIDDEN,
          "replacement clears read-only but preserves hidden flag");
    SetFileAttributesW(dest.c_str(), FILE_ATTRIBUTE_READONLY);
    WriteFileBytesAtomic(dest, "settings");
    Check(ReadFileBytes(dest) == "settings", "atomic settings write replaces read-only file");
    SetFileAttributesW(dest.c_str(), FILE_ATTRIBUTE_READONLY | FILE_ATTRIBUTE_HIDDEN);
    {
        UniqueHandle lock(CreateFileW(dest.c_str(), GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE,
                                     nullptr, OPEN_EXISTING, 0, nullptr));
        Check(static_cast<bool>(lock), "hold destination against deletion");
        Check(!CopyFileReplace(source, dest), "locked replacement fails");
        const DWORD failure = GetLastError();
        Check(failure == ERROR_SHARING_VIOLATION || failure == ERROR_ACCESS_DENIED, "replacement retains lock failure after cleanup");
        Check(ReadFileBytes(dest) == "settings", "failed replacement retains original content");
        Check(GetFileAttributesW(dest.c_str()) == (FILE_ATTRIBUTE_READONLY | FILE_ATTRIBUTE_HIDDEN),
              "failed replacement restores original attributes");
        Check(!DeleteFileIfExists(dest), "locked removal fails");
        Check((GetFileAttributesW(dest.c_str()) & FILE_ATTRIBUTE_READONLY) != 0, "failed removal restores read-only");
    }
    std::string probe_error;
    Check(ProbeDirectoryWritable(root, probe_error), "probe destination directory");
    Check(ReadFileBytes(dest + L".tmp") == "untouched" &&
          ReadFileBytes(dest + L".updater-new") == "untouched" &&
          ReadFileBytes(CombinePath(root, L".updater-write-probe")) == "untouched",
          "staging and write probes preserve unrelated files");
    Check(DeleteFileIfExists(dest), "remove read-only file");
    DeleteDirectoryRecursively(root);
}

}  // namespace

int RunSelfTests() {
    g_failures = 0;
    g_checks = 0;
    // Unbuffered so a failing assertion message survives a fail-fast abort.
    (void)std::setvbuf(stdout, nullptr, _IONBF, 0);
    TestDirectoryHelpers();
    TestReadOnlyReplacement();
    TestDirectApply();
    TestProtonShortcut();
    TestReadyText();
    TestJson();
    TestVersions();
    TestPathSafety();
    TestManifest();
    TestHashAndSettings();
    TestSettingsComparison();
    return g_failures;
}

int SelfTestCheckCount() {
    return g_checks;
}

}  // namespace updater
