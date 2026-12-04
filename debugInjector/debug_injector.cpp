#include <Windows.h>
#include <TlHelp32.h>

#include <filesystem>
#include <fstream>
#include <string>
#include <vector>

namespace fs = std::filesystem;

namespace {

void Log(const fs::path& path, const std::wstring& message) {
    std::error_code error;
    if (!path.parent_path().empty()) {
        fs::create_directories(path.parent_path(), error);
    }
    std::wofstream stream(path, std::ios::app);
    if (stream) stream << message << L'\n';
}

fs::path ExecutablePath() {
    std::vector<wchar_t> buffer(1024);
    for (;;) {
        const DWORD length = GetModuleFileNameW(nullptr, buffer.data(),
            static_cast<DWORD>(buffer.size()));
        if (length == 0) return {};
        if (length < buffer.size() - 1) {
            return fs::path(buffer.data(), buffer.data() + length);
        }
        if (buffer.size() >= 32768) return {};
        buffer.resize(buffer.size() * 2);
    }
}

bool IsExpectedImage(HANDLE process,const fs::path& expected) {
    wchar_t buffer[32768];DWORD count=32768;
    return QueryFullProcessImageNameW(process,0,buffer,&count) &&
        _wcsicmp(buffer,expected.c_str())==0;
}
DWORD FindProcess(const std::wstring& name,const fs::path& expected) {
    const HANDLE snapshot = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
    if (snapshot == INVALID_HANDLE_VALUE) return 0;

    PROCESSENTRY32W entry{};
    entry.dwSize = sizeof(entry);
    DWORD processId = 0;
    if (Process32FirstW(snapshot, &entry)) {
        do {
            if (_wcsicmp(entry.szExeFile, name.c_str()) == 0) {
                const HANDLE candidate=OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION,FALSE,entry.th32ProcessID);
                if(candidate) {
                    if(IsExpectedImage(candidate,expected))processId=entry.th32ProcessID;
                    CloseHandle(candidate);
                }
                if(processId)break;
            }
        } while (Process32NextW(snapshot, &entry));
    }
    CloseHandle(snapshot);
    return processId;
}

bool IsModuleLoaded(const DWORD processId, const fs::path& dllPath) {
    const HANDLE snapshot = CreateToolhelp32Snapshot(
        TH32CS_SNAPMODULE | TH32CS_SNAPMODULE32, processId);
    if (snapshot == INVALID_HANDLE_VALUE) return false;

    const fs::path expected = fs::absolute(dllPath).lexically_normal();
    MODULEENTRY32W entry{};
    entry.dwSize = sizeof(entry);
    bool found = false;
    if (Module32FirstW(snapshot, &entry)) {
        do {
            const fs::path loaded = fs::path(entry.szExePath).lexically_normal();
            if (_wcsicmp(loaded.c_str(), expected.c_str()) == 0) {
                found = true;
                break;
            }
        } while (Module32NextW(snapshot, &entry));
    }
    CloseHandle(snapshot);
    return found;
}

LPTHREAD_START_ROUTINE ResolveRemoteLoadLibrary(HANDLE process,DWORD pid) {
    const auto local=GetProcAddress(GetModuleHandleW(L"kernel32.dll"),"LoadLibraryW");
    HMODULE owner{};wchar_t ownerPath[32768];
    if(!local || !GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS|GET_MODULE_HANDLE_EX_FLAG_UNCHANGED_REFCOUNT,
        reinterpret_cast<LPCWSTR>(local),&owner) || !GetModuleFileNameW(owner,ownerPath,32768))return nullptr;
    const auto offset=reinterpret_cast<const std::byte*>(local)-reinterpret_cast<const std::byte*>(owner);
    const auto deadline=GetTickCount64()+10000;
    do {
        if(WaitForSingleObject(process,0)!=WAIT_TIMEOUT)return nullptr;
        const HANDLE snapshot=CreateToolhelp32Snapshot(TH32CS_SNAPMODULE|TH32CS_SNAPMODULE32,pid);
        if(snapshot!=INVALID_HANDLE_VALUE) {
            MODULEENTRY32W entry{};entry.dwSize=sizeof(entry);
            LPTHREAD_START_ROUTINE target{};
            if(Module32FirstW(snapshot,&entry)) do {
                if(_wcsicmp(entry.szExePath,ownerPath)==0 && offset>=0 && static_cast<SIZE_T>(offset)<entry.modBaseSize) {
                    target=reinterpret_cast<LPTHREAD_START_ROUTINE>(entry.modBaseAddr+offset);break;
                }
            } while(Module32NextW(snapshot,&entry));
            CloseHandle(snapshot);if(target)return target;
        } else if(GetLastError()!=ERROR_BAD_LENGTH && GetLastError()!=ERROR_PARTIAL_COPY)return nullptr;
        Sleep(10); // Wait only while the required system module is unavailable.
    } while(GetTickCount64()<deadline);
    return nullptr;
}
bool Inject(const DWORD processId, const fs::path& dllPath,
    const fs::path& logPath) {
    const HANDLE process = OpenProcess(
        PROCESS_CREATE_THREAD | PROCESS_QUERY_INFORMATION |
        PROCESS_VM_OPERATION | PROCESS_VM_WRITE | PROCESS_VM_READ | SYNCHRONIZE,
        FALSE, processId);
    if (!process) {
        Log(logPath, L"OpenProcess failed: " + std::to_wstring(GetLastError()));
        return false;
    }

    const auto expected=dllPath.parent_path().parent_path()/L"SOVIET64.exe";
    if(!IsExpectedImage(process,expected)) {
        Log(logPath,L"Selected process no longer matches this development installation.");
        CloseHandle(process);return false;
    }
    if (IsModuleLoaded(processId, dllPath)) {
        Log(logPath, dllPath.filename().wstring() + L" is already loaded.");
        CloseHandle(process);return true;
    }

    const auto loadLibrary=ResolveRemoteLoadLibrary(process,processId);
    if(!loadLibrary) {Log(logPath,L"Target LoadLibraryW module unavailable within the bounded startup wait.");CloseHandle(process);return false;}
    const std::wstring path = fs::absolute(dllPath).wstring();
    const SIZE_T bytes = (path.size() + 1) * sizeof(wchar_t);
    void* const remote = VirtualAllocEx(process, nullptr, bytes,
        MEM_COMMIT | MEM_RESERVE, PAGE_READWRITE);
    if (!remote) {
        Log(logPath, L"VirtualAllocEx failed: " +
            std::to_wstring(GetLastError()));
        CloseHandle(process);
        return false;
    }

    bool completed = false;
    if (!WriteProcessMemory(process, remote, path.c_str(), bytes, nullptr)) {
        Log(logPath, L"WriteProcessMemory failed: " +
            std::to_wstring(GetLastError()));
    } else {
        if (!loadLibrary) {
            Log(logPath, L"Could not resolve LoadLibraryW.");
        } else {
            const HANDLE thread = CreateRemoteThread(process, nullptr, 0,
                loadLibrary, remote, 0, nullptr);
            if (!thread) {
                Log(logPath, L"CreateRemoteThread failed: " +
                    std::to_wstring(GetLastError()));
            } else {
                const DWORD waitResult = WaitForSingleObject(thread, 30'000);
                completed = waitResult == WAIT_OBJECT_0;
                if (!completed) {
                    Log(logPath, L"Timed out waiting for remote LoadLibraryW.");
                }
                CloseHandle(thread);
            }
        }
    }

    if (completed) VirtualFreeEx(process, remote, 0, MEM_RELEASE);
    CloseHandle(process);

    const bool loaded = completed && IsModuleLoaded(processId, dllPath);
    Log(logPath, loaded
        ? dllPath.filename().wstring() + L" injected successfully."
        : L"LoadLibraryW completed without loading the requested DLL.");
    return loaded;
}

}  // namespace

int wmain() {
    constexpr wchar_t ProcessName[] = L"SOVIET64.exe";
    constexpr unsigned long TimeoutSeconds = 60;

    const fs::path executablePath = ExecutablePath();
    if (executablePath.empty()) return 2;
    const fs::path worldOverhaulRoot = executablePath.parent_path();
    const fs::path dllPath =
        worldOverhaulRoot / L"WorldOverhaulLoader.dll";
    const fs::path logPath =
        worldOverhaulRoot / L"logs" / L"debug_injector.log";

    std::error_code error;
    if (!fs::is_regular_file(dllPath, error) || error ||
        _wcsicmp(dllPath.extension().c_str(), L".dll") != 0) {
        Log(logPath, L"Loader DLL does not exist: " + dllPath.wstring());
        return 3;
    }

    const fs::path configurationPath =
        dllPath.parent_path() / L"configuration.ini";
    if (!fs::is_regular_file(configurationPath, error) || error) {
        Log(logPath, L"Component configuration does not exist: " +
            configurationPath.wstring());
        return 6;
    }

    Log(logPath, L"Using component configuration: " +
        configurationPath.wstring());
    Log(logPath, L"Waiting for " + std::wstring(ProcessName) + L"...");
    const ULONGLONG deadline = GetTickCount64() +
        static_cast<ULONGLONG>(TimeoutSeconds) * 1000;
    DWORD processId = 0;
    while (GetTickCount64() < deadline && processId == 0) {
        processId = FindProcess(ProcessName,worldOverhaulRoot.parent_path()/ProcessName);
        if (!processId) Sleep(50);
    }
    if (!processId) {
        Log(logPath, L"Timed out waiting for game process.");
        return 4;
    }

    Log(logPath, L"Found process " + std::to_wstring(processId) +
        L"; injecting WorldOverhaulLoader immediately.");
    return Inject(processId, dllPath, logPath) ? 0 : 5;
}
