#include "proton_shortcut.h"

#include <bit>
#include <stdexcept>
#include <string_view>

#include "log.h"
#include "util.h"

namespace updater {
namespace {

// Exact tail of the installer's single-quoted Protontricks -c argument.
// The prefix checks immediately above it must still run. Do not shift the
// rest of an active Bash script or lose its Unix mode by replacing the file.
constexpr std::string_view kOriginal = R"sh(winebin=${WO_WINE:-wine}
winepathbin=${WO_WINEPATH:-winepath}

cd -- "$(dirname -- "$WO_INJECTOR")"
exec "$winebin" start /wait /unix "$WO_INJECTOR")sh";
constexpr std::string_view kWait = R"sh(cd -- "$(dirname -- "$WO_INJECTOR")"
launcher_rc=0
wine ./worldOverhaul.exe || launcher_rc=$?
"${WINESERVER:-wineserver}" -w
exit "$launcher_rc")sh";
static_assert(kWait.size() <= kOriginal.size());

std::string Environment(const wchar_t* name) {
    const DWORD size = GetEnvironmentVariableW(name, nullptr, 0);
    if (!size) return {};
    std::wstring value(size, L'\0');
    const DWORD count = GetEnvironmentVariableW(name, value.data(), size);
    if (!count || count >= size) return {};
    value.resize(count);
    return ToUtf8(value);
}

// Wine prefixes Unix HOME and XDG_* with WINE_HOST_ on recent versions.
std::string DataHome() {
    auto data = Environment(L"WINE_HOST_XDG_DATA_HOME");
    if (data.empty()) data = Environment(L"XDG_DATA_HOME");
    // The installer runs on the host. A Flatpak runner's private data
    // directory belongs to Protontricks, not the host desktop.
    if (data.empty() || data.ends_with("/.var/app/com.github.Matoking.protontricks/data")) {
        auto home = Environment(L"WINE_HOST_HOME");
        if (home.empty()) home = Environment(L"HOME");
        if (home.empty()) return {};
        data = home + "/.local/share";
    }
    while (data.ends_with('/')) data.pop_back();
    return data;
}

// Match shlex.quote literally. Never interpret or execute text from a shortcut.
std::string Export(const std::string& name, const std::string& path) {
    std::string line = "export " + name + "=";
    constexpr auto safe = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789_@%+=:,./-";
    if (path.find_first_not_of(safe) == std::string::npos) return line + path + "\n";
    line += '\'';
    for (char c : path) {
        if (c == '\'') line += "'\"'\"'";
        else line += c;
    }
    return line + "'\n";
}

bool WriteBlock(HANDLE file, std::size_t offset, std::string_view bytes) {
    LARGE_INTEGER position{};
    position.QuadPart = static_cast<LONGLONG>(offset);
    DWORD written = 0;
    return SetFilePointerEx(file, position, nullptr, FILE_BEGIN) &&
           WriteFile(file, bytes.data(), static_cast<DWORD>(bytes.size()), &written, nullptr) &&
           written == bytes.size() && FlushFileBuffers(file);
}

// Both Wine path conversion exports return process-heap allocations.
template<typename Char>
std::basic_string<Char> TakeWinePath(Char* path) {
    if (!path) return {};
    std::basic_string<Char> result(path);
    HeapFree(GetProcessHeap(), 0, path);
    return result;
}

}  // namespace

std::string ProtonShortcut::Key() const {
    return Sha256HexOfBuffer(game + "\nproton\n" + app_id + "\n\n").substr(0, 16);
}

ProtonShortcut::Result ProtonShortcut::Repair(const std::wstring& wrapper) const {
    const auto key = Key();
    if (GetFileName(wrapper) != ToWide("launch-" + key + ".sh") ||
        IsReparsePoint(GetDirectoryName(wrapper)) || IsReparsePoint(wrapper)) return Result::Skipped;

    UniqueHandle file(CreateFileW(wrapper.c_str(), GENERIC_READ | GENERIC_WRITE, FILE_SHARE_READ,
                                  nullptr, OPEN_EXISTING, FILE_FLAG_OPEN_REPARSE_POINT, nullptr));
    if (!file) throw std::runtime_error("cannot open shortcut: " + FormatLastError());
    BY_HANDLE_FILE_INFORMATION info{};
    if (GetFileType(file.get()) != FILE_TYPE_DISK || !GetFileInformationByHandle(file.get(), &info) ||
        info.dwFileAttributes & (FILE_ATTRIBUTE_DIRECTORY | FILE_ATTRIBUTE_REPARSE_POINT | FILE_ATTRIBUTE_READONLY) ||
        info.nNumberOfLinks != 1 || info.nFileSizeHigh || info.nFileSizeLow > 65536) return Result::Skipped;

    std::string script(info.nFileSizeLow, '\0');
    DWORD read = 0;
    if (!ReadFile(file.get(), script.data(), info.nFileSizeLow, &read, nullptr) || read != script.size())
        throw std::runtime_error("cannot read complete shortcut");

    const auto launcher = game.substr(0, game.rfind('/')) + "/WorldOverhaul/worldOverhaul.exe";
    const auto exports = "\n" + Export("WO_EXPECTED_PREFIX", prefix) + Export("WO_GAME_EXE", game) +
                         Export("WO_INJECTOR", launcher) + "export STEAM_DIR=";
    const auto compat = "\n" + Export("STEAM_COMPAT_DATA_PATH", prefix.substr(0, prefix.rfind('/')));
    const auto end = "\n' " + app_id + " >\"$log\" 2>&1\n";
    const auto command = script.find(" -c '\nset -eu\n");
    const auto tail = script.find(end);
    if (!script.starts_with("#!/usr/bin/env bash\n# WorldOverhaul installer integration " + key + "\n") ||
        script.find('\0') != std::string::npos || command == std::string::npos || tail == std::string::npos ||
        tail < kOriginal.size() || command >= tail - kOriginal.size() ||
        script.find(end, tail + 1) != std::string::npos) return Result::Skipped;
    const auto runner = std::string_view(script).substr(0, command);
    if ((!runner.ends_with("protontricks") && !runner.ends_with("protontricks'")) ||
        runner.find(exports) == std::string::npos || runner.find(compat) == std::string::npos)
        return Result::Skipped;

    std::string replacement(kWait);
    replacement.resize(kOriginal.size(), ' ');
    const auto offset = tail - kOriginal.size();
    const auto block = std::string_view(script).substr(offset, kOriginal.size());
    if (block == replacement) return Result::Current;
    if (block != kOriginal || script[offset - 1] != '\n' || script.find(kOriginal) != offset)
        return Result::Skipped;
    if (!WriteBlock(file.get(), offset, replacement)) {
        const auto error = FormatLastError();
        const bool restored = WriteBlock(file.get(), offset, kOriginal);
        throw std::runtime_error("shortcut repair failed: " + error +
                                 (restored ? " (original restored)" : " (restore failed)"));
    }
    return Result::Repaired;
}

void RepairProtonShortcut(const std::wstring& install_root, Logger& logger) {
    if (!GetProcAddress(GetModuleHandleW(L"ntdll.dll"), "wine_get_version")) return;
    try {
        if (Environment(L"PROTONTRICKS_STEAM_RUNTIME").empty() &&
            (Environment(L"WO_EXPECTED_PREFIX").empty() || Environment(L"STEAM_COMPAT_DATA_PATH").empty())) return;
        const auto kernel = GetModuleHandleW(L"kernel32.dll");
        const auto unix_path = std::bit_cast<char* (__cdecl*)(const wchar_t*)>(
            GetProcAddress(kernel, "wine_get_unix_file_name"));
        const auto dos_path = std::bit_cast<wchar_t* (__cdecl*)(const char*)>(
            GetProcAddress(kernel, "wine_get_dos_file_name"));
        if (!unix_path || !dos_path) throw std::runtime_error("Wine path conversion unavailable");

        const auto data = DataHome();
        auto prefix = Environment(L"WINEPREFIX");
        if (prefix.empty()) prefix = Environment(L"WO_EXPECTED_PREFIX");
        if (prefix.empty() && !Environment(L"STEAM_COMPAT_DATA_PATH").empty())
            prefix = Environment(L"STEAM_COMPAT_DATA_PATH") + "/pfx";
        while (prefix.ends_with('/')) prefix.pop_back();
        auto app_id = Environment(L"STEAM_APPID");
        if (app_id.empty()) app_id = "784150";
        const auto game = TakeWinePath(unix_path(CombinePath(GetDirectoryName(install_root), L"SOVIET64.exe").c_str()));
        const auto launcher = TakeWinePath(unix_path(CombinePath(install_root, L"worldOverhaul.exe").c_str()));
        if (!data.starts_with('/') || !game.starts_with('/') || !prefix.starts_with('/') ||
            launcher != game.substr(0, game.rfind('/')) + "/WorldOverhaul/worldOverhaul.exe" ||
            app_id.find_first_not_of("0123456789") != std::string::npos ||
            HasControlCharacter(data) || HasControlCharacter(prefix) || HasControlCharacter(game))
            throw std::runtime_error("cannot identify the Proton installation");

        const ProtonShortcut shortcut{game, prefix, app_id};
        const auto target = data + "/worldoverhaul/launch-" + shortcut.Key() + ".sh";
        const auto wrapper = TakeWinePath(dos_path(target.c_str()));
        // A Unix symlink to a regular file need not appear as a Win32 reparse
        // point. Require Wine's resolved Unix path to match the original.
        if (wrapper.empty() || !FileExists(wrapper) || TakeWinePath(unix_path(wrapper.c_str())) != target)
            throw std::runtime_error("installer shortcut absent, linked or inaccessible");

        switch (shortcut.Repair(wrapper)) {
            case ProtonShortcut::Result::Repaired:
                logger.Info("Proton shortcut repaired for the next launch: " + target);
                break;
            case ProtonShortcut::Result::Current:
                logger.Info("Proton shortcut already waits for Wine");
                break;
            case ProtonShortcut::Result::Skipped:
                logger.Warn("Proton shortcut left unchanged: unrecognized or unsafe wrapper");
                break;
        }
    } catch (const std::exception& failure) {
        logger.Warn(std::string("Proton shortcut repair skipped: ") + failure.what());
    }
}

}  // namespace updater
