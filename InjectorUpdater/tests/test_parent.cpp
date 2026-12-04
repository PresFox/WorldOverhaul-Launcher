// Test helper: a stand-in for the launcher, used by the updater process tests.
//
// The tests copy this executable into a fixture install root as
// worldOverhaul.exe, which is exactly the identity the updater verifies
// (PID + creation stamp + image path) and restarts. It never touches the game,
// the real launcher or a live installation.

#include <windows.h>

#include <cstdio>
#include <cstdlib>
#include <string>

namespace {

constexpr std::uint64_t kDotNetTicksAtFileTimeEpoch = 504911232000000000ull;

std::string ToUtf8(const std::wstring& text) {
    if (text.empty()) {
        return std::string();
    }
    const int size = WideCharToMultiByte(CP_UTF8, 0, text.c_str(), static_cast<int>(text.size()), nullptr, 0, nullptr,
                                         nullptr);
    std::string out(static_cast<std::size_t>(size), '\0');
    WideCharToMultiByte(CP_UTF8, 0, text.c_str(), static_cast<int>(text.size()), out.data(), size, nullptr, nullptr);
    return out;
}

std::wstring SelfPath() {
    std::wstring buffer(4096, L'\0');
    const DWORD written = GetModuleFileNameW(nullptr, buffer.data(), static_cast<DWORD>(buffer.size()));
    buffer.resize(written);
    return buffer;
}

std::wstring DirectoryOf(const std::wstring& path) {
    const std::size_t position = path.find_last_of(L"\\/");
    return position == std::wstring::npos ? std::wstring() : path.substr(0, position);
}

void AppendLine(const std::wstring& path, const std::string& text) {
    HANDLE file = CreateFileW(path.c_str(), FILE_APPEND_DATA, FILE_SHARE_READ | FILE_SHARE_WRITE, nullptr, OPEN_ALWAYS,
                              FILE_ATTRIBUTE_NORMAL, nullptr);
    if (file == INVALID_HANDLE_VALUE) {
        return;
    }
    DWORD written = 0;
    WriteFile(file, text.data(), static_cast<DWORD>(text.size()), &written, nullptr);
    CloseHandle(file);
}

void WriteTextFile(const std::wstring& path, const std::string& text) {
    HANDLE file = CreateFileW(path.c_str(), GENERIC_WRITE, 0, nullptr, CREATE_ALWAYS, FILE_ATTRIBUTE_NORMAL, nullptr);
    if (file == INVALID_HANDLE_VALUE) {
        return;
    }
    DWORD written = 0;
    WriteFile(file, text.data(), static_cast<DWORD>(text.size()), &written, nullptr);
    CloseHandle(file);
}

bool WaitForFile(const std::wstring& path, int timeout_ms) {
    for (int elapsed = 0; elapsed <= timeout_ms; elapsed += 25) {
        if (GetFileAttributesW(path.c_str()) != INVALID_FILE_ATTRIBUTES) {
            return true;
        }
        Sleep(25);
    }
    return false;
}

std::uint64_t StartTicks() {
    FILETIME creation{}, exit_time{}, kernel{}, user{};
    if (!GetProcessTimes(GetCurrentProcess(), &creation, &exit_time, &kernel, &user)) {
        return 0;
    }
    const std::uint64_t raw = (static_cast<std::uint64_t>(creation.dwHighDateTime) << 32) |
                              static_cast<std::uint64_t>(creation.dwLowDateTime);
    return raw + kDotNetTicksAtFileTimeEpoch;
}

}  // namespace

int wmain(int argc, wchar_t** argv) {
    std::wstring self = SelfPath();
    std::wstring directory = DirectoryOf(self);
    std::wstring identity_file;
    std::wstring lock_file;
    std::wstring wait_ready;
    std::wstring mark_file;
    std::string mark_text;
    int ready_timeout_ms = 5000;
    int hold_ms = 0;
    int exit_code = 0;
    bool delete_self = false;

    std::string arguments_log = "pid=" + std::to_string(GetCurrentProcessId()) + " args=";
    for (int index = 1; index < argc; ++index) {
        const std::wstring argument = argv[index];
        (void)argument;
        arguments_log += ToUtf8(argv[index]);
        arguments_log += " ";
    }
    AppendLine(directory + L"\\updater-parent.log", arguments_log + "\n");

    for (int index = 1; index < argc; ++index) {
        const std::wstring argument = argv[index];
        const auto value = [&](std::wstring& out) {
            if (index + 1 < argc) {
                out = argv[++index];
            }
        };
        if (argument == L"--lock-file") {
            value(lock_file);
        } else if (argument == L"--identity-file") {
            value(identity_file);
        } else if (argument == L"--wait-ready") {
            value(wait_ready);
        } else if (argument == L"--mark-file") {
            value(mark_file);
        } else if (argument == L"--mark-text") {
            std::wstring text;
            value(text);
            mark_text = ToUtf8(text);
        } else if (argument == L"--ready-timeout-ms") {
            ready_timeout_ms = std::wcstol(argv[++index], nullptr, 10);
        } else if (argument == L"--hold-ms") {
            hold_ms = std::wcstol(argv[++index], nullptr, 10);
        } else if (argument == L"--exit-code") {
            exit_code = static_cast<int>(std::wcstol(argv[++index], nullptr, 10));
        } else if (argument == L"--delete-self") {
            delete_self = true;
        }
    }

    HANDLE locked = INVALID_HANDLE_VALUE;
    if (!lock_file.empty()) {
        locked = CreateFileW(lock_file.c_str(), GENERIC_READ, FILE_SHARE_READ, nullptr, OPEN_EXISTING, 0, nullptr);
        if (locked == INVALID_HANDLE_VALUE) return 4;
    }
    if (!identity_file.empty()) {
        WriteTextFile(identity_file, "pid=" + std::to_string(GetCurrentProcessId()) + "\nticks=" +
                                         std::to_string(StartTicks()) + "\n");
    }

    if (!wait_ready.empty()) {
        if (!WaitForFile(wait_ready, ready_timeout_ms)) {
            if (!mark_file.empty()) {
                WriteTextFile(mark_file, "ready-timeout\n");
            }
            return 3;
        }
    }
    if (hold_ms > 0) {
        Sleep(static_cast<DWORD>(hold_ms));
    }
    if (delete_self) {
        DeleteFileW(self.c_str());
    }
    if (!mark_file.empty()) {
        WriteTextFile(mark_file, mark_text.empty() ? "done\n" : mark_text + "\n");
    }
    return exit_code;
}
