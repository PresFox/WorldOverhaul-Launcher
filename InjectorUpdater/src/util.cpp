#include "util.h"

#include <bcrypt.h>

#include <chrono>
#include <cstdio>
#include <cstring>
#include <stdexcept>
#include <vector>

namespace updater {
namespace {

constexpr std::wstring_view kLongPathPrefix = L"\\\\?\\";
constexpr std::wstring_view kLongPathUncPrefix = L"\\\\?\\UNC\\";

// Adds the extended-length prefix so paths deeper than MAX_PATH still work.
std::wstring WithLongPathPrefix(const std::wstring& path) {
    if (path.size() >= kLongPathPrefix.size() && path.compare(0, kLongPathPrefix.size(), kLongPathPrefix) == 0) {
        return path;
    }
    if (path.size() >= 2 && path[0] == L'\\' && path[1] == L'\\') {
        return std::wstring(kLongPathUncPrefix) + path.substr(2);
    }
    return std::wstring(kLongPathPrefix) + path;
}

std::wstring StripLongPathPrefix(const std::wstring& path) {
    if (path.size() > kLongPathUncPrefix.size() &&
        path.compare(0, kLongPathUncPrefix.size(), kLongPathUncPrefix) == 0) {
        return L"\\\\" + path.substr(kLongPathUncPrefix.size());
    }
    if (path.size() >= kLongPathPrefix.size() && path.compare(0, kLongPathPrefix.size(), kLongPathPrefix) == 0) {
        return path.substr(kLongPathPrefix.size());
    }
    return path;
}

// FindFirstFileW returns a find handle that must be released with FindClose;
// CloseHandle raises STATUS_INVALID_HANDLE for it on current Windows builds.
class FindHandle final {
public:
    explicit FindHandle(HANDLE handle) : handle_(handle == INVALID_HANDLE_VALUE ? nullptr : handle) {}
    ~FindHandle() {
        if (handle_ != nullptr) {
            FindClose(handle_);
        }
    }
    FindHandle(const FindHandle&) = delete;
    FindHandle& operator=(const FindHandle&) = delete;

    HANDLE get() const { return handle_; }
    explicit operator bool() const { return handle_ != nullptr; }

private:
    HANDLE handle_ = nullptr;
};

std::string HexDigest(const unsigned char* digest, std::size_t size) {
    static const char digits[] = "0123456789abcdef";
    std::string out;
    out.reserve(size * 2);
    for (std::size_t index = 0; index < size; ++index) {
        out.push_back(digits[(digest[index] >> 4) & 0xFu]);
        out.push_back(digits[digest[index] & 0xFu]);
    }
    return out;
}

}  // namespace

std::wstring ToWide(std::string_view utf8) {
    if (utf8.empty()) {
        return std::wstring();
    }
    const int size = MultiByteToWideChar(CP_UTF8, MB_ERR_INVALID_CHARS, utf8.data(),
                                         static_cast<int>(utf8.size()), nullptr, 0);
    if (size <= 0) {
        throw std::runtime_error("text is not valid UTF-8");
    }
    std::wstring out(static_cast<std::size_t>(size), L'\0');
    MultiByteToWideChar(CP_UTF8, MB_ERR_INVALID_CHARS, utf8.data(), static_cast<int>(utf8.size()), out.data(), size);
    return out;
}

std::string ToUtf8(std::wstring_view wide) {
    if (wide.empty()) {
        return std::string();
    }
    const int size = WideCharToMultiByte(CP_UTF8, 0, wide.data(), static_cast<int>(wide.size()), nullptr, 0,
                                         nullptr, nullptr);
    if (size <= 0) {
        throw std::runtime_error("text could not be converted to UTF-8");
    }
    std::string out(static_cast<std::size_t>(size), '\0');
    WideCharToMultiByte(CP_UTF8, 0, wide.data(), static_cast<int>(wide.size()), out.data(), size, nullptr, nullptr);
    return out;
}

std::wstring ToLower(std::wstring_view text) {
    std::wstring out(text);
    if (!out.empty()) {
        CharLowerBuffW(out.data(), static_cast<DWORD>(out.size()));
    }
    return out;
}

std::string ToLowerAscii(std::string_view text) {
    std::string out(text);
    for (char& character : out) {
        if (character >= 'A' && character <= 'Z') {
            character = static_cast<char>(character - 'A' + 'a');
        }
    }
    return out;
}

bool EqualsIgnoreCase(std::wstring_view left, std::wstring_view right) {
    return left.size() == right.size() && CompareStringOrdinal(left.data(), static_cast<int>(left.size()),
                                                               right.data(), static_cast<int>(right.size()),
                                                               TRUE) == CSTR_EQUAL;
}

std::string TrimAscii(std::string_view text) {
    std::size_t begin = 0;
    std::size_t end = text.size();
    const auto is_space = [](char c) {
        return c == ' ' || c == '\t' || c == '\r' || c == '\n' || c == '\f' || c == '\v';
    };
    while (begin < end && is_space(text[begin])) {
        ++begin;
    }
    while (end > begin && is_space(text[end - 1])) {
        --end;
    }
    return std::string(text.substr(begin, end - begin));
}

bool HasControlCharacter(std::string_view text) {
    for (const char raw : text) {
        const unsigned char c = static_cast<unsigned char>(raw);
        if (c < 0x20u || c == 0x7Fu) {
            return true;
        }
    }
    return false;
}

std::string FormatWindowsError(unsigned long code) {
    LPWSTR buffer = nullptr;
    const DWORD length = FormatMessageW(FORMAT_MESSAGE_ALLOCATE_BUFFER | FORMAT_MESSAGE_FROM_SYSTEM |
                                            FORMAT_MESSAGE_IGNORE_INSERTS,
                                        nullptr, code, 0, reinterpret_cast<LPWSTR>(&buffer), 0, nullptr);
    std::string message = "Win32 error " + std::to_string(code);
    if (length != 0 && buffer != nullptr) {
        std::wstring text(buffer, length);
        while (!text.empty() && (text.back() == L'\r' || text.back() == L'\n' || text.back() == L' ')) {
            text.pop_back();
        }
        LocalFree(buffer);
        try {
            message += ": " + ToUtf8(text);
        } catch (...) {
            message += ": <unprintable>";
        }
    } else if (buffer != nullptr) {
        LocalFree(buffer);
    }
    return message;
}

std::string FormatLastError() {
    return FormatWindowsError(GetLastError());
}

bool ParseVersion(std::string_view text, Version& version) {
    int parts[3] = {0, 0, 0};
    int index = 0;
    std::size_t position = 0;
    while (index < 3) {
        const std::size_t start = position;
        while (position < text.size() && text[position] >= '0' && text[position] <= '9') {
            ++position;
        }
        if (position == start) {
            return false;
        }
        const std::string_view digits = text.substr(start, position - start);
        if (digits.size() > 1 && digits[0] == '0') {
            return false;  // leading zeroes are not part of the version grammar
        }
        if (digits.size() > 6) {
            return false;
        }
        int value = 0;
        for (const char digit : digits) {
            value = value * 10 + (digit - '0');
        }
        if (value > 65535) {
            return false;
        }
        parts[index++] = value;
        if (index == 3) {
            break;
        }
        if (position >= text.size() || text[position] != '.') {
            return false;
        }
        ++position;
    }
    if (position != text.size()) {
        return false;
    }
    version = Version{parts[0], parts[1], parts[2]};
    return true;
}

int CompareVersions(const Version& left, const Version& right) {
    if (left.major != right.major) {
        return left.major < right.major ? -1 : 1;
    }
    if (left.minor != right.minor) {
        return left.minor < right.minor ? -1 : 1;
    }
    if (left.patch != right.patch) {
        return left.patch < right.patch ? -1 : 1;
    }
    return 0;
}

std::string FormatVersion(const Version& version) {
    return std::to_string(version.major) + "." + std::to_string(version.minor) + "." +
           std::to_string(version.patch);
}

bool IsHexDigest(std::string_view text) {
    if (text.size() != 64) {
        return false;
    }
    for (const char c : text) {
        const bool is_digit = c >= '0' && c <= '9';
        const bool is_lower = c >= 'a' && c <= 'f';
        const bool is_upper = c >= 'A' && c <= 'F';
        if (!is_digit && !is_lower && !is_upper) {
            return false;
        }
    }
    return true;
}

std::string Sha256HexOfBytes(const void* data, std::size_t size) {
    BCRYPT_ALG_HANDLE algorithm = nullptr;
    if (BCryptOpenAlgorithmProvider(&algorithm, BCRYPT_SHA256_ALGORITHM, nullptr, 0) != 0) {
        throw std::runtime_error("BCryptOpenAlgorithmProvider(SHA256) failed");
    }
    struct AlgorithmCloser {
        BCRYPT_ALG_HANDLE handle;
        ~AlgorithmCloser() { BCryptCloseAlgorithmProvider(handle, 0); }
    } closer{algorithm};

    DWORD object_size = 0;
    DWORD produced = 0;
    if (BCryptGetProperty(algorithm, BCRYPT_OBJECT_LENGTH, reinterpret_cast<PUCHAR>(&object_size), sizeof(object_size),
                          &produced, 0) != 0) {
        throw std::runtime_error("BCryptGetProperty(OBJECT_LENGTH) failed");
    }
    std::vector<unsigned char> object(object_size);
    BCRYPT_HASH_HANDLE hash = nullptr;
    if (BCryptCreateHash(algorithm, &hash, object.data(), object_size, nullptr, 0, 0) != 0) {
        throw std::runtime_error("BCryptCreateHash failed");
    }
    struct HashCloser {
        BCRYPT_HASH_HANDLE handle;
        ~HashCloser() { BCryptDestroyHash(handle); }
    } hash_closer{hash};

    if (size != 0 && BCryptHashData(hash, static_cast<PUCHAR>(const_cast<void*>(data)), static_cast<ULONG>(size), 0) != 0) {
        throw std::runtime_error("BCryptHashData failed");
    }
    unsigned char digest[32] = {};
    if (BCryptFinishHash(hash, digest, sizeof(digest), 0) != 0) {
        throw std::runtime_error("BCryptFinishHash failed");
    }
    return HexDigest(digest, sizeof(digest));
}

std::string Sha256HexOfBuffer(const std::string& buffer) {
    return Sha256HexOfBytes(buffer.empty() ? nullptr : buffer.data(), buffer.size());
}

std::string Sha256HexOfFile(const std::wstring& path) {
    UniqueHandle file(CreateFileW(WithLongPathPrefix(GetFullPath(path)).c_str(), GENERIC_READ,
                                  FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE, nullptr, OPEN_EXISTING,
                                  FILE_FLAG_SEQUENTIAL_SCAN, nullptr));
    if (!file) {
        throw std::runtime_error("cannot open '" + ToUtf8(path) + "' for hashing: " + FormatLastError());
    }

    BCRYPT_ALG_HANDLE algorithm = nullptr;
    if (BCryptOpenAlgorithmProvider(&algorithm, BCRYPT_SHA256_ALGORITHM, nullptr, 0) != 0) {
        throw std::runtime_error("BCryptOpenAlgorithmProvider(SHA256) failed");
    }
    struct AlgorithmCloser {
        BCRYPT_ALG_HANDLE handle;
        ~AlgorithmCloser() { BCryptCloseAlgorithmProvider(handle, 0); }
    } closer{algorithm};

    DWORD object_size = 0;
    DWORD produced = 0;
    if (BCryptGetProperty(algorithm, BCRYPT_OBJECT_LENGTH, reinterpret_cast<PUCHAR>(&object_size), sizeof(object_size),
                          &produced, 0) != 0) {
        throw std::runtime_error("BCryptGetProperty(OBJECT_LENGTH) failed");
    }
    std::vector<unsigned char> object(object_size);
    BCRYPT_HASH_HANDLE hash = nullptr;
    if (BCryptCreateHash(algorithm, &hash, object.data(), object_size, nullptr, 0, 0) != 0) {
        throw std::runtime_error("BCryptCreateHash failed");
    }
    struct HashCloser {
        BCRYPT_HASH_HANDLE handle;
        ~HashCloser() { BCryptDestroyHash(handle); }
    } hash_closer{hash};

    std::vector<unsigned char> buffer(256u * 1024u);
    for (;;) {
        DWORD read = 0;
        if (!ReadFile(file.get(), buffer.data(), static_cast<DWORD>(buffer.size()), &read, nullptr)) {
            throw std::runtime_error("read failed while hashing '" + ToUtf8(path) + "': " + FormatLastError());
        }
        if (read == 0) {
            break;
        }
        if (BCryptHashData(hash, buffer.data(), read, 0) != 0) {
            throw std::runtime_error("BCryptHashData failed");
        }
    }
    unsigned char digest[32] = {};
    if (BCryptFinishHash(hash, digest, sizeof(digest), 0) != 0) {
        throw std::runtime_error("BCryptFinishHash failed");
    }
    return HexDigest(digest, sizeof(digest));
}

FileInfo QueryFileInfo(const std::wstring& path) {
    FileInfo info;
    const std::wstring full = WithLongPathPrefix(GetFullPath(path));
    const DWORD attributes = GetFileAttributesW(full.c_str());
    if (attributes == INVALID_FILE_ATTRIBUTES) {
        info.query_error = GetLastError();
        return info;
    }
    info.exists = true;
    info.is_directory = (attributes & FILE_ATTRIBUTE_DIRECTORY) != 0;
    info.is_reparse_point = (attributes & FILE_ATTRIBUTE_REPARSE_POINT) != 0;
    if (!info.is_directory) {
        WIN32_FILE_ATTRIBUTE_DATA data{};
        if (GetFileAttributesExW(full.c_str(), GetFileExInfoStandard, &data)) {
            info.size = (static_cast<std::uint64_t>(data.nFileSizeHigh) << 32) | data.nFileSizeLow;
        }
    }
    return info;
}

bool IsReparsePoint(const std::wstring& path) {
    return QueryFileInfo(path).is_reparse_point;
}

bool DirectoryExists(const std::wstring& path) {
    const FileInfo info = QueryFileInfo(path);
    return info.exists && info.is_directory;
}

bool FileExists(const std::wstring& path) {
    const FileInfo info = QueryFileInfo(path);
    return info.exists && !info.is_directory;
}

std::wstring GetFullPath(const std::wstring& path) {
    if (path.empty()) {
        return std::wstring();
    }
    const DWORD needed = GetFullPathNameW(WithLongPathPrefix(path).c_str(), 0, nullptr, nullptr);
    if (needed == 0) {
        return StripLongPathPrefix(path);
    }
    std::wstring buffer(static_cast<std::size_t>(needed), L'\0');
    const DWORD written = GetFullPathNameW(WithLongPathPrefix(path).c_str(), needed, buffer.data(), nullptr);
    if (written == 0 || written >= needed) {
        return StripLongPathPrefix(path);
    }
    buffer.resize(written);
    return StripLongPathPrefix(buffer);
}

std::wstring GetFinalPath(const std::wstring& path) {
    UniqueHandle handle(CreateFileW(WithLongPathPrefix(GetFullPath(path)).c_str(), 0,
                                    FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE, nullptr, OPEN_EXISTING,
                                    FILE_FLAG_BACKUP_SEMANTICS, nullptr));
    if (!handle) {
        return std::wstring();
    }
    // 0 is only a hint: the required length is unknowable up front for long paths.
    std::wstring buffer(512, L'\0');
    for (int attempt = 0; attempt < 8; ++attempt) {
        const DWORD written = GetFinalPathNameByHandleW(handle.get(), buffer.data(),
                                                        static_cast<DWORD>(buffer.size()), FILE_NAME_NORMALIZED);
        if (written == 0) {
            return std::wstring();
        }
        if (written < buffer.size()) {
            buffer.resize(written);
            return StripLongPathPrefix(buffer);
        }
        buffer.resize(written + 1);
    }
    return std::wstring();
}

std::wstring GetFileName(const std::wstring& path) {
    const std::size_t position = path.find_last_of(L"\\/");
    return position == std::wstring::npos ? path : path.substr(position + 1);
}

std::wstring GetDirectoryName(const std::wstring& path) {
    const std::size_t position = path.find_last_of(L"\\/");
    if (position == std::wstring::npos) {
        return std::wstring();
    }
    if (position == 2 && path.size() > 2 && path[1] == L':') {
        return path.substr(0, 3);
    }
    return path.substr(0, position);
}

std::wstring CombinePath(const std::wstring& directory, const std::wstring& name) {
    if (directory.empty()) {
        return name;
    }
    if (!directory.empty() && (directory.back() == L'\\' || directory.back() == L'/')) {
        return directory + name;
    }
    return directory + L"\\" + name;
}

std::wstring NormalizeForComparison(const std::wstring& path) {
    std::wstring out = ToLower(GetFullPath(StripLongPathPrefix(path)));
    while (out.size() > 3 && (out.back() == L'\\' || out.back() == L'/')) {
        out.pop_back();
    }
    for (wchar_t& character : out) {
        if (character == L'/') {
            character = L'\\';
        }
    }
    return out;
}

bool IsPathWithin(const std::wstring& candidate, const std::wstring& parent) {
    const std::wstring child_key = NormalizeForComparison(candidate);
    const std::wstring parent_key = NormalizeForComparison(parent);
    if (child_key.empty() || parent_key.empty()) {
        return false;
    }
    if (child_key.size() <= parent_key.size()) {
        return false;
    }
    if (child_key.compare(0, parent_key.size(), parent_key) != 0) {
        return false;
    }
    return child_key[parent_key.size()] == L'\\';
}

bool HasReparsePointAncestor(const std::wstring& path) {
    std::wstring current = GetFullPath(path);
    for (int depth = 0; depth < 128; ++depth) {
        const FileInfo info = QueryFileInfo(current);
        if (info.exists && info.is_reparse_point) {
            return true;
        }
        const std::wstring parent = GetDirectoryName(current);
        if (parent.empty() || parent == current) {
            return false;
        }
        current = parent;
    }
    return true;  // an unterminated walk is treated as unsafe
}

enum class PathWalk { CheckFile, CheckDirectory, CreateDirectories };

static bool WalkRelativePath(const std::wstring& root, const std::string& relative, PathWalk mode,
                             std::string& error) {
    std::wstring current = GetFullPath(root);
    if (!IsPathWithin(CombinePath(current, ToWide(relative)), current)) {
        error = "path is outside the selected root";
        return false;
    }
    std::size_t position = 0;
    while (position <= relative.size()) {
        std::size_t separator = relative.find_first_of("/\\", position);
        const bool last = separator == std::string::npos;
        if (last) {
            separator = relative.size();
        }
        const std::wstring segment = ToWide(std::string_view(relative).substr(position, separator - position));
        if (segment.empty() || segment == L"." || segment == L"..") {
            error = "invalid relative path segment";
            return false;
        }
        current = CombinePath(current, segment);
        auto info = QueryFileInfo(current);
        if (!info.exists) {
            if (info.query_error != ERROR_FILE_NOT_FOUND && info.query_error != ERROR_PATH_NOT_FOUND) {
                error = "cannot inspect '" + ToUtf8(current) + "': " + FormatWindowsError(info.query_error);
                return false;
            }
            if (mode != PathWalk::CreateDirectories) return true;
            const auto path = WithLongPathPrefix(current);
            if (!CreateDirectoryW(path.c_str(), nullptr)) {
                const auto failure = GetLastError();
                if (failure != ERROR_ALREADY_EXISTS) {
                    error = "cannot create '" + ToUtf8(current) + "': " + FormatWindowsError(failure);
                    return false;
                }
            }
            // Also check a directory supplied concurrently before using it as a parent.
            info = QueryFileInfo(current);
            if (!info.exists) {
                error = "cannot verify '" + ToUtf8(current) + "': " + FormatWindowsError(info.query_error);
                return false;
            }
        }
        if (info.is_reparse_point) {
            error = "'" + ToUtf8(current) + "' is a reparse point; refusing to follow it";
            return false;
        }
        const bool directory = !last || mode != PathWalk::CheckFile;
        if (info.is_directory != directory) {
            error = "'" + ToUtf8(current) + (directory ? "' is not a directory" : "' is a directory, not a file");
            return false;
        }
        if (last) {
            break;
        }
        position = separator + 1;
    }
    return true;
}

bool RevalidateLinkFreeRelativePath(const std::wstring& root, const std::string& relative, bool final_is_directory,
                                    std::string& error) {
    return WalkRelativePath(root, relative, final_is_directory ? PathWalk::CheckDirectory : PathWalk::CheckFile, error);
}

bool CreateRelativeDirectories(const std::wstring& root, const std::string& relative, std::string& error) {
    return WalkRelativePath(root, relative, PathWalk::CreateDirectories, error);
}

std::string ReadFileBytes(const std::wstring& path) {
    UniqueHandle file(CreateFileW(WithLongPathPrefix(GetFullPath(path)).c_str(), GENERIC_READ,
                                  FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE, nullptr, OPEN_EXISTING,
                                  FILE_FLAG_SEQUENTIAL_SCAN, nullptr));
    if (!file) {
        throw std::runtime_error("cannot open '" + ToUtf8(path) + "': " + FormatLastError());
    }
    LARGE_INTEGER size{};
    if (!GetFileSizeEx(file.get(), &size)) {
        throw std::runtime_error("cannot size '" + ToUtf8(path) + "': " + FormatLastError());
    }
    if (size.QuadPart > 64ll * 1024 * 1024) {
        throw std::runtime_error("'" + ToUtf8(path) + "' is larger than the supported 64 MiB");
    }
    std::string bytes(static_cast<std::size_t>(size.QuadPart), '\0');
    std::size_t offset = 0;
    while (offset < bytes.size()) {
        DWORD read = 0;
        const DWORD request = static_cast<DWORD>(bytes.size() - offset);
        if (!ReadFile(file.get(), bytes.data() + offset, request, &read, nullptr)) {
            throw std::runtime_error("read failed for '" + ToUtf8(path) + "': " + FormatLastError());
        }
        if (read == 0) {
            bytes.resize(offset);
            break;
        }
        offset += read;
    }
    return bytes;
}

// Legitimate release files may have .tmp or .updater-new suffixes. Never
// overwrite an existing neighbour when staging a write or probing access.
static std::wstring TemporaryPathIn(const std::wstring& directory) {
    static LONG sequence = 0;
    return CombinePath(directory, L".wo-update-" + std::to_wstring(GetCurrentProcessId()) + L"-" +
                       std::to_wstring(GetTickCount64()) + L"-" + std::to_wstring(InterlockedIncrement(&sequence)));
}

static void WriteBytes(const std::wstring& path, const std::string& bytes, DWORD creation) {
    const std::wstring full = GetFullPath(path);
    CreateDirectories(GetDirectoryName(full));
    UniqueHandle file(CreateFileW(WithLongPathPrefix(full).c_str(), GENERIC_WRITE, 0, nullptr, creation,
                                  FILE_ATTRIBUTE_NORMAL, nullptr));
    if (!file) {
        throw std::runtime_error("cannot create '" + ToUtf8(path) + "': " + FormatLastError());
    }
    try {
        std::size_t offset = 0;
        while (offset < bytes.size()) {
            DWORD written = 0;
            const DWORD request = static_cast<DWORD>(bytes.size() - offset);
            if (!WriteFile(file.get(), bytes.data() + offset, request, &written, nullptr) || !written) {
                throw std::runtime_error("write failed for '" + ToUtf8(path) + "': " + FormatLastError());
            }
            offset += written;
        }
        if (!FlushFileBuffers(file.get())) {
            throw std::runtime_error("flush failed for '" + ToUtf8(path) + "': " + FormatLastError());
        }
    } catch (...) {
        file.reset();
        if (creation == CREATE_NEW) DeleteFileIfExists(full);
        throw;
    }
}

void WriteFileBytes(const std::wstring& path, const std::string& bytes) {
    WriteBytes(path, bytes, CREATE_ALWAYS);
}

std::wstring WriteTemporarySibling(const std::wstring& destination, const std::string& bytes) {
    auto temporary = TemporaryPathIn(GetDirectoryName(GetFullPath(destination)));
    WriteBytes(temporary, bytes, CREATE_NEW);
    return temporary;
}

// Only the read-only flag is relaxed; never change access-control permissions.
// Used by both payload replacement and generated settings/receipt writes.
static bool MoveReplacement(const std::wstring& temporary, const std::wstring& destination) {
    const auto target = WithLongPathPrefix(destination);
    const auto staged = WithLongPathPrefix(temporary);
    const DWORD original = GetFileAttributesW(target.c_str());
    const bool exists = original != INVALID_FILE_ATTRIBUTES;
    if (!exists && GetLastError() != ERROR_FILE_NOT_FOUND && GetLastError() != ERROR_PATH_NOT_FOUND) return false;
    const DWORD staged_attributes = GetFileAttributesW(staged.c_str());
    if (staged_attributes == INVALID_FILE_ATTRIBUTES) return false;
    // CopyFile preserves source flags, including read-only Workshop payloads.
    DWORD replacement_attributes = (exists ? original : staged_attributes) & ~FILE_ATTRIBUTE_READONLY;
    if (!replacement_attributes) replacement_attributes = FILE_ATTRIBUTE_NORMAL;
    if (!SetFileAttributesW(staged.c_str(), replacement_attributes)) return false;
    const bool changed = exists && (original & FILE_ATTRIBUTE_READONLY) != 0;
    if (changed && !SetFileAttributesW(target.c_str(), replacement_attributes)) return false;
    if (MoveFileExW(staged.c_str(), target.c_str(), MOVEFILE_REPLACE_EXISTING | MOVEFILE_WRITE_THROUGH)) return true;
    const DWORD failure = GetLastError();
    if (changed) SetFileAttributesW(target.c_str(), original);
    SetLastError(failure);
    return false;
}

void WriteFileBytesAtomic(const std::wstring& path, const std::string& bytes, const std::string* expected) {
    const std::wstring full = GetFullPath(path);
    const auto temporary = WriteTemporarySibling(full, bytes);
    try {
        if (expected && (IsReparsePoint(full) || ReadFileBytes(full) != *expected))
            throw std::runtime_error("settings changed during the update; retry to keep the latest edits");
        if (!MoveReplacement(temporary, full))
            throw std::runtime_error("cannot replace '" + ToUtf8(path) + "': " + FormatLastError());
    } catch (...) {
        DeleteFileIfExists(temporary);
        throw;
    }
}

bool MoveFileIfAbsent(const std::wstring& source, const std::wstring& destination) {
    return MoveFileExW(WithLongPathPrefix(GetFullPath(source)).c_str(),
                       WithLongPathPrefix(GetFullPath(destination)).c_str(), MOVEFILE_WRITE_THROUGH) != FALSE;
}

bool CopyFileReplace(const std::wstring& source, const std::wstring& destination) {
    const std::wstring destination_full = GetFullPath(destination);
    CreateDirectories(GetDirectoryName(destination_full));
    const auto temporary = TemporaryPathIn(GetDirectoryName(destination_full));
    if (!CopyFileW(WithLongPathPrefix(GetFullPath(source)).c_str(), WithLongPathPrefix(temporary).c_str(), TRUE)) {
        return false;
    }
    if (!MoveReplacement(temporary, destination_full)) {
        const DWORD failure = GetLastError();
        DeleteFileIfExists(temporary);
        SetLastError(failure);
        return false;
    }
    return true;
}

// Creates every missing component of the path, not only the leaf: the updater
// writes below logs/updater/, logs/updater/work/, and state/gui_injector/ where
// the intermediate directories legitimately do not exist yet.
bool CreateDirectories(const std::wstring& directory) {
    const std::wstring full = GetFullPath(directory);
    if (full.empty() || DirectoryExists(full)) {
        return true;
    }
    std::vector<std::wstring> missing;
    std::wstring current = full;
    while (missing.size() < 64 && !DirectoryExists(current)) {
        const std::wstring parent = GetDirectoryName(current);
        if (parent.empty() || parent == current) {
            break;
        }
        missing.push_back(current);
        current = parent;
    }
    for (auto it = missing.rbegin(); it != missing.rend(); ++it) {
        if (CreateDirectoryW(WithLongPathPrefix(*it).c_str(), nullptr)) {
            continue;
        }
        if (GetLastError() != ERROR_ALREADY_EXISTS || !DirectoryExists(*it)) {
            return false;
        }
    }
    return DirectoryExists(full);
}

bool DeleteFileIfExists(const std::wstring& path) {
    const std::wstring full = GetFullPath(path);
    if (!FileExists(full)) {
        return true;
    }
    if (DeleteFileW(WithLongPathPrefix(full).c_str())) {
        return true;
    }
    const DWORD error = GetLastError();
    if (error == ERROR_ACCESS_DENIED) {
        const DWORD attributes = GetFileAttributesW(WithLongPathPrefix(full).c_str());
        if (attributes != INVALID_FILE_ATTRIBUTES && (attributes & FILE_ATTRIBUTE_READONLY) != 0) {
            DWORD writable = attributes & ~FILE_ATTRIBUTE_READONLY;
            if (!SetFileAttributesW(WithLongPathPrefix(full).c_str(), writable ? writable : FILE_ATTRIBUTE_NORMAL)) return false;
            if (DeleteFileW(WithLongPathPrefix(full).c_str())) {
                return true;
            }
            const DWORD failure = GetLastError();
            SetFileAttributesW(WithLongPathPrefix(full).c_str(), attributes);
            SetLastError(failure);
        }
    }
    return false;
}

bool ProcessDirectoryRemoval(const std::wstring& root, const std::string& relative, DirectoryRemoval mode,
                             std::string& error) {
    if (!RevalidateLinkFreeRelativePath(root, relative, true, error)) return false;
    const auto base = GetFullPath(root);
    auto target = CombinePath(base, ToWide(relative));
    for (auto& ch : target) if (ch == L'/') ch = L'\\';
    const auto fail = [&](const std::wstring& path, DWORD code) {
        error = "remove-dir '" + ToUtf8(path) + "': " + FormatWindowsError(code);
        return false;
    };
    const auto info = QueryFileInfo(target);
    if (!info.exists) {
        if (info.query_error == ERROR_FILE_NOT_FOUND || info.query_error == ERROR_PATH_NOT_FOUND) return true;
        return fail(target, info.query_error);
    }

    // Pin each directory without delete sharing, including the path from the
    // installation root to the selected subtree. Never follow a replacement link.
    const auto pin = [&](const std::wstring& path, UniqueHandle& guard, bool directory, bool check_access) {
        const auto extended = WithLongPathPrefix(path);
        const DWORD access = FILE_READ_ATTRIBUTES | (check_access ? DELETE : 0);
        guard.reset(CreateFileW(extended.c_str(), access, FILE_SHARE_READ | FILE_SHARE_WRITE,
                                nullptr, OPEN_EXISTING, FILE_FLAG_BACKUP_SEMANTICS | FILE_FLAG_OPEN_REPARSE_POINT, nullptr));
        if (!guard) return fail(path, GetLastError());
        BY_HANDLE_FILE_INFORMATION attributes{};
        if (!GetFileInformationByHandle(guard.get(), &attributes)) return fail(path, GetLastError());
        const bool actual_directory = (attributes.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY) != 0;
        if (actual_directory != directory || (attributes.dwFileAttributes & FILE_ATTRIBUTE_REPARSE_POINT)) {
            error = "remove-dir refuses a linked entry or changed type at '" + ToUtf8(path) + "'";
            return false;
        }
        return true;
    };
    std::vector<UniqueHandle> ancestors;
    for (auto slash = base.size(); slash != std::wstring::npos; slash = target.find(L'\\', slash + 1)) {
        if (!pin(target.substr(0, slash), ancestors.emplace_back(), true, false)) return false;
    }

    // Use an explicit stack even for deeply nested content.
    struct Directory {
        std::wstring path;
        UniqueHandle guard;
    };
    std::vector<Directory> pending;
    pending.push_back({target, {}});
    while (!pending.empty()) {
        const auto path = pending.back().path;
        const auto extended = WithLongPathPrefix(path);
        if (pending.back().guard) {
            pending.pop_back();
            if (mode == DirectoryRemoval::Apply && !RemoveDirectoryW(extended.c_str())) {
                return fail(path, GetLastError());
            }
            continue;
        }
        if (mode == DirectoryRemoval::CheckAccess) {
            // Release DELETE access before opening the enumeration handle. Its
            // share mode can otherwise conflict with our own access check.
            UniqueHandle probe;
            if (!pin(path, probe, true, true)) return false;
        }
        if (!pin(path, pending.back().guard, true, false)) return false;
        WIN32_FIND_DATAW data{};
        const auto pattern = CombinePath(extended, L"*");
        FindHandle find(FindFirstFileW(pattern.c_str(), &data));
        if (!find) {
            const auto code = GetLastError();
            if (code == ERROR_FILE_NOT_FOUND) continue;
            return fail(path, code);
        }
        for (;;) {
            const std::wstring name = data.cFileName;
            if (name != L"." && name != L"..") {
                const auto child = CombinePath(path, name);
                if (data.dwFileAttributes & FILE_ATTRIBUTE_REPARSE_POINT) {
                    error = "remove-dir refuses a linked entry at '" + ToUtf8(child) + "'";
                    return false;
                }
                if (data.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY) {
                    pending.push_back({child, {}});
                } else if (mode == DirectoryRemoval::CheckAccess) {
                    UniqueHandle file;
                    if (!pin(child, file, false, true)) return false;
                } else if (mode == DirectoryRemoval::Apply && !DeleteFileIfExists(child)) {
                    return fail(child, GetLastError());
                }
            }
            if (!FindNextFileW(find.get(), &data)) {
                const auto code = GetLastError();
                if (code != ERROR_NO_MORE_FILES) return fail(path, code);
                break;
            }
        }
    }
    return true;
}

bool DeleteDirectoryRecursively(const std::wstring& directory) {
    const auto full = GetFullPath(directory);
    std::string error;
    return ProcessDirectoryRemoval(GetDirectoryName(full), ToUtf8(GetFileName(full)), DirectoryRemoval::Apply, error);
}

bool ProbeDirectoryWritable(const std::wstring& directory, std::string& error) {
    if (!DirectoryExists(directory)) {
        error = "'" + ToUtf8(directory) + "' is not a directory";
        return false;
    }
    const auto probe = TemporaryPathIn(directory);
    UniqueHandle file(CreateFileW(WithLongPathPrefix(probe).c_str(), GENERIC_WRITE | DELETE,
                                  FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE, nullptr, CREATE_NEW,
                                  FILE_ATTRIBUTE_TEMPORARY | FILE_FLAG_DELETE_ON_CLOSE, nullptr));
    if (!file) {
        error = "cannot write in '" + ToUtf8(directory) + "': " + FormatLastError();
        return false;
    }
    return true;
}

std::wstring TemporaryDirectory() {
    wchar_t buffer[MAX_PATH + 1] = {};
    const DWORD written = GetTempPathW(MAX_PATH, buffer);
    std::wstring path = written != 0 && written <= MAX_PATH ? std::wstring(buffer, written) : std::wstring(L".\\");
    if (!path.empty() && path.back() == L'\\') {
        path.pop_back();
    }
    return path;
}

std::string FormatSystemTimeUtc() {
    SYSTEMTIME now{};
    GetSystemTime(&now);
    char buffer[64];
    std::snprintf(buffer, sizeof(buffer), "%04u-%02u-%02uT%02u:%02u:%02u.%03uZ", now.wYear, now.wMonth, now.wDay,
                  now.wHour, now.wMinute, now.wSecond, now.wMilliseconds);
    return buffer;
}

}  // namespace updater
