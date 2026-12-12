#include "clean_release.hpp"
#include <windows.h>
#include <algorithm>
#include <cstddef>
#include <deque>
#include <memory>
#include <stdexcept>
#include <string>
#include <system_error>
#include <vector>

namespace fs = std::filesystem;
namespace {
struct close_handle { void operator()(void* h) const { if (h) CloseHandle(h); } };
using handle = std::unique_ptr<void, close_handle>;

[[noreturn]] void failure(const fs::path& path, DWORD code = GetLastError()) {
    throw std::runtime_error("Clean release could not access or remove " + path.u8string() +
        " (Windows error " + std::to_string(code) + "). Close programs using this folder and check its permissions.");
}

struct entry {
    fs::path path;
    handle file;
    BY_HANDLE_FILE_INFORMATION info{};
};

void reject_link(const fs::path& path, DWORD attributes) {
    if (attributes & FILE_ATTRIBUTE_REPARSE_POINT)
        throw std::runtime_error("Clean release refuses junctions and symbolic links: " + path.u8string());
}

entry open_entry(const fs::path& path, DWORD attributes, bool deleting) {
    // Wine can report a directory symlink by name, but only report its target
    // on the open handle. Check both views before traversing any directory.
    if (attributes == INVALID_FILE_ATTRIBUTES) failure(path);
    reject_link(path, attributes);
    DWORD access = FILE_READ_ATTRIBUTES;
    if (deleting) access |= DELETE | FILE_WRITE_ATTRIBUTES;
    if (deleting && (attributes & FILE_ATTRIBUTE_DIRECTORY)) access |= FILE_LIST_DIRECTORY;
    HANDLE h = CreateFileW(path.c_str(), access, FILE_SHARE_READ | FILE_SHARE_WRITE, nullptr,
        OPEN_EXISTING, FILE_FLAG_BACKUP_SEMANTICS | FILE_FLAG_OPEN_REPARSE_POINT, nullptr);
    if (h == INVALID_HANDLE_VALUE) failure(path);
    entry result{path, handle(h)};
    if (!GetFileInformationByHandle(h, &result.info)) failure(path);
    reject_link(path, result.info.dwFileAttributes);
    if ((attributes ^ result.info.dwFileAttributes) & FILE_ATTRIBUTE_DIRECTORY) failure(path, ERROR_DIRECTORY);
    if (deleting && (result.info.dwFileAttributes & FILE_ATTRIBUTE_READONLY) && result.info.nNumberOfLinks > 1)
        throw std::runtime_error("Clean release cannot change a read-only file shared through hard links: " + path.u8string());
    return result;
}

void collect_batch(const fs::path& parent, const BYTE* buffer, size_t remaining, std::deque<entry>& entries) {
    constexpr auto header = offsetof(FILE_ID_BOTH_DIR_INFO, FileName);
    for (;;) {
        if (remaining < sizeof(FILE_ID_BOTH_DIR_INFO)) failure(parent, ERROR_INVALID_DATA);
        const auto* record = reinterpret_cast<const FILE_ID_BOTH_DIR_INFO*>(buffer);
        const auto bytes = record->FileNameLength;
        const auto next = record->NextEntryOffset;
        if (!bytes || bytes % sizeof(wchar_t) || bytes > remaining - header ||
            (next && (next % alignof(FILE_ID_BOTH_DIR_INFO) || next < header + bytes || next > remaining)))
            failure(parent, ERROR_INVALID_DATA);
        const std::wstring name(record->FileName, bytes / sizeof(wchar_t));
        if (name != L"." && name != L"..") {
            // Only append a single literal child name. Win32 trims trailing dots and spaces.
            if (name.find_first_of(L"\\/:") != std::wstring::npos || name.find(L'\0') != std::wstring::npos ||
                name.back() == L'.' || name.back() == L' ')
                failure(parent, ERROR_INVALID_NAME);
            entries.push_back(open_entry(parent / name, record->FileAttributes, true));
        }
        if (!next) return;
        buffer += next;
        remaining -= next;
    }
}

std::deque<entry> collect(const fs::path& target, DWORD attributes) {
    // Keep every parent pinned until its children are removed. FindFirstFile
    // reopens the directory without delete sharing on Wine and conflicts with
    // our own DELETE access, so enumerate through the pinned handle instead.
    std::deque<entry> entries;
    entries.push_back(open_entry(target, attributes, true));
    alignas(FILE_ID_BOTH_DIR_INFO) BYTE buffer[16384];
    for (size_t i = 0; i < entries.size(); ++i) {
        const auto& parent = entries[i]; // deque keeps references valid across push_back.
        if (!(parent.info.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY)) continue;
        while (GetFileInformationByHandleEx(parent.file.get(), FileIdBothDirectoryInfo, buffer, sizeof(buffer)))
            collect_batch(parent.path, buffer, sizeof(buffer), entries);
        const DWORD error = GetLastError();
        if (error != ERROR_NO_MORE_FILES) failure(parent.path, error);
    }
    return entries;
}
}

void clean_release::remove_existing(const fs::path& input) {
    const auto exe = input.lexically_normal();
    if (!exe.is_absolute() || _wcsicmp(exe.filename().c_str(), L"SOVIET64.exe") ||
        exe.native().find_first_of(L"[]") != std::wstring::npos ||
        exe.native().rfind(L"\\\\", 0) == 0)
        throw std::runtime_error("Clean release requires an absolute local SOVIET64.exe path.");
    const auto target = exe.parent_path() / L"WorldOverhaul";
    if (target.parent_path() != exe.parent_path() || target.filename() != L"WorldOverhaul")
        throw std::runtime_error("Invalid clean release destination.");

    // Lock ancestors top-down without following links; retain these until removal
    // finishes. Wine drive mappings remain drive roots, not links inside the tree.
    std::vector<fs::path> parents;
    for (auto p = target.parent_path(); !p.empty(); p = p.parent_path()) {
        parents.push_back(p);
        if (p == p.parent_path()) break;
    }
    std::reverse(parents.begin(), parents.end());
    std::vector<entry> anchors;
    for (const auto& p : parents) {
        const DWORD attributes = p == p.root_path() ? FILE_ATTRIBUTE_DIRECTORY : GetFileAttributesW(p.c_str());
        anchors.push_back(open_entry(p, attributes, false));
        if (!(attributes & FILE_ATTRIBUTE_DIRECTORY)) failure(p, ERROR_DIRECTORY);
    }
    auto game = open_entry(exe, GetFileAttributesW(exe.c_str()), false);
    if (game.info.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY) failure(exe, ERROR_BAD_EXE_FORMAT);
    HANDLE raw = CreateFileW(exe.c_str(), GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE, nullptr, OPEN_EXISTING, 0, nullptr);
    if (raw == INVALID_HANDLE_VALUE) failure(exe);
    handle reader(raw);
    IMAGE_DOS_HEADER dos{}; IMAGE_NT_HEADERS64 nt{}; DWORD bytes = 0;
    bool valid = ReadFile(raw, &dos, sizeof(dos), &bytes, nullptr) && bytes == sizeof(dos) &&
        dos.e_magic == IMAGE_DOS_SIGNATURE && dos.e_lfanew > 0;
    if (valid) {
        LARGE_INTEGER offset{}; offset.QuadPart = dos.e_lfanew;
        valid = SetFilePointerEx(raw, offset, nullptr, FILE_BEGIN) &&
            ReadFile(raw, &nt, sizeof(nt), &bytes, nullptr) && bytes == sizeof(nt) &&
            nt.Signature == IMAGE_NT_SIGNATURE && nt.FileHeader.Machine == IMAGE_FILE_MACHINE_AMD64 &&
            nt.OptionalHeader.Magic == IMAGE_NT_OPTIONAL_HDR64_MAGIC;
    }
    if (!valid) failure(exe, ERROR_BAD_EXE_FORMAT);

    DWORD attributes = GetFileAttributesW(target.c_str());
    if (attributes == INVALID_FILE_ATTRIBUTES) {
        DWORD code = GetLastError();
        if (code == ERROR_FILE_NOT_FOUND || code == ERROR_PATH_NOT_FOUND) return;
        failure(target, code);
    }
    if (!(attributes & FILE_ATTRIBUTE_DIRECTORY)) failure(target, ERROR_DIRECTORY);
    auto entries = collect(target, attributes); // Complete validation and delete-access checks first.
    for (auto it = entries.rbegin(); it != entries.rend(); ++it) {
        if (it->info.dwFileAttributes & FILE_ATTRIBUTE_READONLY) {
            FILE_BASIC_INFO basic{};
            basic.FileAttributes = it->info.dwFileAttributes & ~FILE_ATTRIBUTE_READONLY;
            if (!basic.FileAttributes) basic.FileAttributes = FILE_ATTRIBUTE_NORMAL;
            if (!SetFileInformationByHandle(it->file.get(), FileBasicInfo, &basic, sizeof(basic))) failure(it->path);
        }
        FILE_DISPOSITION_INFO disposition{TRUE};
        if (!SetFileInformationByHandle(it->file.get(), FileDispositionInfo, &disposition, sizeof(disposition))) failure(it->path);
        it->file.reset(); // Children close before their parent is marked for removal.
    }
    if (GetFileAttributesW(target.c_str()) != INVALID_FILE_ATTRIBUTES)
        throw std::runtime_error("Clean release could not finish removing the existing WorldOverhaul directory.");
}
