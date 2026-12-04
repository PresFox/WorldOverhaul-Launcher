#include "log.h"

#include <cstdio>

namespace updater {
namespace {
#ifdef INJECTOR_UPDATER_DIAGNOSTICS
HANDLE crash_log = INVALID_HANDLE_VALUE;
LONG WINAPI RecordCrash(EXCEPTION_POINTERS* info) {
    char line[512];
    const int length = std::snprintf(line, sizeof(line),
        "FATAL pid=%lu tid=%lu exception=0x%08lx address=%p RIP=0x%llx RSP=0x%llx\n",
        GetCurrentProcessId(), GetCurrentThreadId(), info->ExceptionRecord->ExceptionCode,
        info->ExceptionRecord->ExceptionAddress,
        static_cast<unsigned long long>(info->ContextRecord->Rip),
        static_cast<unsigned long long>(info->ContextRecord->Rsp));
    if (crash_log != INVALID_HANDLE_VALUE && length > 0) {
        DWORD written = 0;
        WriteFile(crash_log, line, static_cast<DWORD>(length), &written, nullptr);
        FlushFileBuffers(crash_log);
    }
    return EXCEPTION_CONTINUE_SEARCH;
}
#endif

std::wstring FallbackPath(std::wstring_view base_name) {
    const std::wstring directory = TemporaryDirectory();
    std::wstring name(base_name);
    for (wchar_t& character : name) {
        if (character == L'\\' || character == L'/' || character == L':') {
            character = L'_';
        }
    }
    return CombinePath(directory, name);
}

}  // namespace

Logger::~Logger() {
#ifdef INJECTOR_UPDATER_DIAGNOSTICS
    Trace("logger closing normally");
    crash_log = INVALID_HANDLE_VALUE;
#endif
}

void Logger::Open(const std::wstring& path) {
    file_.reset();
    path_.clear();
    const std::wstring full = GetFullPath(path);
    CreateDirectories(GetDirectoryName(full));
    HANDLE handle = CreateFileW(full.c_str(), FILE_APPEND_DATA, FILE_SHARE_READ | FILE_SHARE_WRITE, nullptr,
                                OPEN_ALWAYS, FILE_ATTRIBUTE_NORMAL, nullptr);
    if (handle == INVALID_HANDLE_VALUE) {
        const std::string message = FormatLastError();
        file_.reset();
        OpenFallback(GetFileName(full));
        Warn("could not open '" + ToUtf8(full) + "' (" + message + "); logging to '" + ToUtf8(path_) + "'");
        return;
    }
    file_.reset(handle);
    path_ = full;
}

void Logger::OpenFallback(std::wstring_view base_name) {
    file_.reset();
    const std::wstring full = FallbackPath(base_name);
    HANDLE handle = CreateFileW(full.c_str(), FILE_APPEND_DATA, FILE_SHARE_READ | FILE_SHARE_WRITE, nullptr,
                                OPEN_ALWAYS, FILE_ATTRIBUTE_NORMAL, nullptr);
    if (handle == INVALID_HANDLE_VALUE) {
        path_.clear();
        return;
    }
    file_.reset(handle);
    path_ = full;
}

void Logger::Write(const char* level, std::string_view message) {
#ifdef INJECTOR_UPDATER_DIAGNOSTICS
    crash_log = file_ ? file_.get() : INVALID_HANDLE_VALUE;
    SetUnhandledExceptionFilter(RecordCrash);
#endif
    const std::string line =
        FormatSystemTimeUtc() + " [" + level + "] pid=" + std::to_string(GetCurrentProcessId()) + " " +
        std::string(message) + "\n";
    if (file_) {
        DWORD written = 0;
        WriteFile(file_.get(), line.data(), static_cast<DWORD>(line.size()), &written, nullptr);
#ifdef INJECTOR_UPDATER_DIAGNOSTICS
        FlushFileBuffers(file_.get());
#endif
    }
#ifndef INJECTOR_UPDATER_DIAGNOSTICS
    std::fwrite(line.data(), 1, line.size(), stderr);
    std::fflush(stderr);
#endif
}

void Logger::Info(std::string_view message) { Write("info", message); }
void Logger::Warn(std::string_view message) { Write("warn", message); }
void Logger::Error(std::string_view message) { Write("error", message); }
void Logger::Trace(std::string_view message) {
#ifdef INJECTOR_UPDATER_DIAGNOSTICS
    Write("diagnostic", message);
#else
    (void)message;
#endif
}

}  // namespace updater
