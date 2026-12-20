#pragma once

// Shared primitives for the injector updater: text conversion, version ordering,
// hashing and Win32 file/path helpers.

#ifndef WIN32_LEAN_AND_MEAN
#define WIN32_LEAN_AND_MEAN
#endif
#ifndef NOMINMAX
#define NOMINMAX
#endif
#include <windows.h>

#include <cstdint>
#include <string>
#include <string_view>

namespace updater {

// ---------------------------------------------------------------------------
// Handles
// ---------------------------------------------------------------------------

// Owns a Win32 handle; INVALID_HANDLE_VALUE and nullptr both mean "empty".
class UniqueHandle final {
public:
    UniqueHandle() = default;
    explicit UniqueHandle(HANDLE handle) : handle_(IsValid(handle) ? handle : nullptr) {}
    ~UniqueHandle() { reset(); }

    UniqueHandle(const UniqueHandle&) = delete;
    UniqueHandle& operator=(const UniqueHandle&) = delete;
    UniqueHandle(UniqueHandle&& other) noexcept : handle_(other.handle_) { other.handle_ = nullptr; }
    UniqueHandle& operator=(UniqueHandle&& other) noexcept {
        if (this != &other) {
            reset();
            handle_ = other.handle_;
            other.handle_ = nullptr;
        }
        return *this;
    }

    HANDLE get() const { return handle_; }
    explicit operator bool() const { return handle_ != nullptr; }

    void reset(HANDLE handle = nullptr) {
        if (handle_ != nullptr) {
            CloseHandle(handle_);
        }
        handle_ = IsValid(handle) ? handle : nullptr;
    }

    HANDLE release() {
        HANDLE handle = handle_;
        handle_ = nullptr;
        return handle;
    }

private:
    static bool IsValid(HANDLE handle) { return handle != nullptr && handle != INVALID_HANDLE_VALUE; }

    HANDLE handle_ = nullptr;
};

// ---------------------------------------------------------------------------
// Text
// ---------------------------------------------------------------------------

std::wstring ToWide(std::string_view utf8);
std::string ToUtf8(std::wstring_view wide);
std::wstring ToLower(std::wstring_view text);
std::string ToLowerAscii(std::string_view text);
bool EqualsIgnoreCase(std::wstring_view left, std::wstring_view right);
std::string TrimAscii(std::string_view text);
bool HasControlCharacter(std::string_view text);

std::string FormatWindowsError(unsigned long code);
std::string FormatLastError();

// ---------------------------------------------------------------------------
// Versions (major.minor.patch, numeric, no leading zeroes)
// ---------------------------------------------------------------------------

struct Version {
    int major = 0;
    int minor = 0;
    int patch = 0;
};

bool ParseVersion(std::string_view text, Version& version);
int CompareVersions(const Version& left, const Version& right);
std::string FormatVersion(const Version& version);

// Exactly 64 hexadecimal characters.
bool IsHexDigest(std::string_view text);

// ---------------------------------------------------------------------------
// Hashing (BCrypt SHA-256)
// ---------------------------------------------------------------------------

std::string Sha256HexOfBytes(const void* data, std::size_t size);
std::string Sha256HexOfBuffer(const std::string& buffer);
std::string Sha256HexOfFile(const std::wstring& path);  // throws std::runtime_error

// ---------------------------------------------------------------------------
// Files and paths
// ---------------------------------------------------------------------------

struct FileInfo {
    bool exists = false;
    bool is_directory = false;
    bool is_reparse_point = false;
    std::uint64_t size = 0;
    DWORD query_error = ERROR_SUCCESS;  // Distinguish an absent optional file from an unreadable one.
};

FileInfo QueryFileInfo(const std::wstring& path);
bool IsReparsePoint(const std::wstring& path);
bool DirectoryExists(const std::wstring& path);
bool FileExists(const std::wstring& path);

std::wstring GetFullPath(const std::wstring& path);
std::wstring GetFinalPath(const std::wstring& path);
std::wstring GetFileName(const std::wstring& path);
std::wstring GetDirectoryName(const std::wstring& path);
std::wstring CombinePath(const std::wstring& directory, const std::wstring& name);
bool IsPathWithin(const std::wstring& candidate, const std::wstring& parent);
std::wstring NormalizeForComparison(const std::wstring& path);

// True when `path` or any existing ancestor between it and the volume root is a
// reparse point. The updater writes below the install root and, when elevated,
// runs with administrator rights, so a junction or symlink planted in an
// ancestor could silently redirect the work, journal or handshake files.
bool HasReparsePointAncestor(const std::wstring& path);

// Walks an already-validated install-root-relative path and refuses any existing
// component below `root` that is a reparse point, so a junction planted inside
// the install root cannot redirect an update elsewhere. An existing leaf
// must have the requested type. Preflight never creates a directory.
bool RevalidateLinkFreeRelativePath(const std::wstring& root, const std::string& relative, bool final_is_directory,
                                    std::string& error);
// Apply a validated create-dir, checking each new directory before descending.
bool CreateRelativeDirectories(const std::wstring& root, const std::string& relative, std::string& error);

std::string ReadFileBytes(const std::wstring& path);  // throws std::runtime_error
void WriteFileBytes(const std::wstring& path, const std::string& bytes);
// Creates a new sibling exclusively. The caller must move or remove it.
std::wstring WriteTemporarySibling(const std::wstring& destination, const std::string& bytes);
void WriteFileBytesAtomic(const std::wstring& path, const std::string& bytes, const std::string* expected = nullptr);
bool MoveFileIfAbsent(const std::wstring& source, const std::wstring& destination);
bool CopyFileReplace(const std::wstring& source, const std::wstring& destination);
bool CreateDirectories(const std::wstring& directory);
bool DeleteFileIfExists(const std::wstring& path);
// Check delete access only after the launcher releases its own DLLs.
enum class DirectoryRemoval { Inspect, CheckAccess, Apply };
bool ProcessDirectoryRemoval(const std::wstring& root, const std::string& relative, DirectoryRemoval mode,
                             std::string& error);
bool DeleteDirectoryRecursively(const std::wstring& directory);

// Creates and removes a probe file inside an existing directory.
bool ProbeDirectoryWritable(const std::wstring& directory, std::string& error);

std::wstring TemporaryDirectory();
std::string FormatSystemTimeUtc();

}  // namespace updater
