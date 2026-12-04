#include <windows.h>
#include <tlhelp32.h>
#include <cstdio>
#include <string>
#include <cwchar>

// Read-only: return the Windows PID and exact .NET creation ticks required by
// the updater. Linux PIDs and rounded WMI creation timestamps are insufficient.
int wmain(int argc, wchar_t** argv) {
    const bool stop = argc == 5 && std::wcscmp(argv[2], L"--stop") == 0;
    if (argc != 2 && !stop) return 2;
    wchar_t expected[32768];
    if (!GetFullPathNameW(argv[1], 32768, expected, nullptr)) return 2;
    if (stop) {
        const DWORD pid = std::wcstoul(argv[3], nullptr, 10);
        const auto expected_ticks = std::wcstoull(argv[4], nullptr, 10);
        HANDLE process = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION | PROCESS_TERMINATE, FALSE, pid);
        if (!process) return 4;
        wchar_t path[32768]; DWORD length = 32768;
        FILETIME created{}, exited{}, kernel{}, user{};
        bool matches = QueryFullProcessImageNameW(process, 0, path, &length) &&
            _wcsicmp(path, expected) == 0 && GetProcessTimes(process, &created, &exited, &kernel, &user);
        const auto ticks = ((static_cast<unsigned long long>(created.dwHighDateTime) << 32) |
            created.dwLowDateTime) + 504911232000000000ULL;
        matches = matches && ticks == expected_ticks;
        const bool stopped = matches && TerminateProcess(process, 0);
        CloseHandle(process);
        if (!stopped) std::fprintf(stderr, "Refused or failed to terminate the exact launcher instance.\n");
        return stopped ? 0 : 4;
    }
    HANDLE snapshot = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
    if (snapshot == INVALID_HANDLE_VALUE) return 2;
    PROCESSENTRY32W entry{}; entry.dwSize = sizeof(entry);
    DWORD found = 0; unsigned long long ticks = 0; unsigned count = 0;
    for (BOOL ok = Process32FirstW(snapshot, &entry); ok; ok = Process32NextW(snapshot, &entry)) {
        HANDLE process = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, FALSE, entry.th32ProcessID);
        if (!process) continue;
        wchar_t path[32768]; DWORD length = 32768;
        FILETIME created{}, exited{}, kernel{}, user{};
        if (QueryFullProcessImageNameW(process, 0, path, &length) &&
            _wcsicmp(path, expected) == 0 && GetProcessTimes(process, &created, &exited, &kernel, &user)) {
            ++count; found = entry.th32ProcessID;
            ticks = (static_cast<unsigned long long>(created.dwHighDateTime) << 32) |
                created.dwLowDateTime;
            ticks += 504911232000000000ULL;
        }
        CloseHandle(process);
    }
    CloseHandle(snapshot);
    if (count != 1) {
        std::fprintf(stderr, "Expected one running launcher at the recorded installation; found %u. Check the Wine prefix and installation.\n", count);
        return 3;
    }
    std::printf("%lu\n%llu\n", found, ticks);
    return 0;
}
