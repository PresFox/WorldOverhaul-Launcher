#include "clean_release.hpp"
#include <windows.h>
#include <algorithm>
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

entry open_entry(const fs::path& path, bool deleting) {
    DWORD access = FILE_READ_ATTRIBUTES;
    if (deleting) access |= DELETE | FILE_WRITE_ATTRIBUTES;
    HANDLE h = CreateFileW(path.c_str(), access, FILE_SHARE_READ | FILE_SHARE_WRITE, nullptr,
        OPEN_EXISTING, FILE_FLAG_BACKUP_SEMANTICS | FILE_FLAG_OPEN_REPARSE_POINT, nullptr);
    if (h == INVALID_HANDLE_VALUE) failure(path);
    entry result{path, handle(h)};
    if (!GetFileInformationByHandle(h, &result.info)) failure(path);
    if (result.info.dwFileAttributes & FILE_ATTRIBUTE_REPARSE_POINT)
        throw std::runtime_error("Clean release refuses junctions and symbolic links: " + path.u8string());
    if (deleting && (result.info.dwFileAttributes & FILE_ATTRIBUTE_READONLY) && result.info.nNumberOfLinks > 1)
        throw std::runtime_error("Clean release cannot change a read-only file shared through hard links: " + path.u8string());
    return result;
}

void collect(const fs::path& path, std::vector<entry>& entries) {
    auto current = open_entry(path, true);
    bool directory = (current.info.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY) != 0;
    entries.push_back(std::move(current));
    if (directory) {
        // The parent handle denies delete-sharing, so this path cannot be replaced
        // with a link between enumeration and opening its children.
        for (const auto& child : fs::directory_iterator(path)) collect(child.path(), entries);
    }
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
        anchors.push_back(open_entry(p, false));
        if (!(anchors.back().info.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY)) failure(p, ERROR_DIRECTORY);
    }
    auto game = open_entry(exe, false);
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
    std::vector<entry> entries;
    collect(target, entries); // Complete validation and delete-access checks first.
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
