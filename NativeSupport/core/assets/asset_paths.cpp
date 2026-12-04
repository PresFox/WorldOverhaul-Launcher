#include "asset_paths.h"

#include <Windows.h>

#include <system_error>
#include <vector>

namespace world_overhaul::core::assets {
namespace {
namespace fs = std::filesystem;

[[nodiscard]] char Lower(const char character) noexcept {
    return character >= 'A' && character <= 'Z' ? static_cast<char>(character - 'A' + 'a') : character;
}

void SetReason(const char** reason, const char* text) noexcept {
    if (reason) *reason = text;
}

constexpr const char* NoSegments = "the path names no file or folder";

// The segment rules of CanonicalEnginePath without the length limits.
[[nodiscard]] bool Canonicalize(const std::string_view input, std::string& out, const char** reason) {
    out.clear();
    if (input.empty()) {
        SetReason(reason, "the path is empty");
        return false;
    }
    if (input.front() == '/' || input.front() == '\\') {
        SetReason(reason, "the path starts with a separator (an absolute path)");
        return false;
    }
    std::vector<std::string_view> segments;
    std::size_t start = 0;
    std::string converted(input);
    for (auto& character : converted) {
        const auto byte = static_cast<unsigned char>(character);
        if (byte < 0x20 || byte > 0x7e) {
            SetReason(reason, "the path is not plain printable ASCII");
            return false;
        }
        if (character == ':') {
            SetReason(reason, "the path contains ':' (a drive or absolute path)");
            return false;
        }
        if (character == '\\') character = '/';
    }
    const std::string_view text(converted);
    while (start <= text.size()) {
        auto end = text.find('/', start);
        if (end == std::string_view::npos) end = text.size();
        const auto segment = text.substr(start, end - start);
        start = end + 1;
        if (segment.empty() || segment == ".") continue;
        if (segment == "..") {
            if (!segments.empty() && segments.back() != "..") {
                segments.pop_back();
            } else {
                segments.push_back(segment);
            }
            continue;
        }
        segments.push_back(segment);
    }
    if (segments.empty()) {
        SetReason(reason, NoSegments);
        return false;
    }
    for (std::size_t index = 0; index < segments.size(); ++index) {
        if (index) out.push_back('/');
        out.append(segments[index]);
    }
    return true;
}

[[nodiscard]] bool SameName(const std::wstring& left, const std::wstring& right) noexcept {
    if (left.size() > 0x7fffffff || right.size() > 0x7fffffff) return false;
    return CompareStringOrdinal(left.c_str(), static_cast<int>(left.size()), right.c_str(),
        static_cast<int>(right.size()), TRUE) == CSTR_EQUAL;
}

// path relative to base, both absolute and lexically normal; components are
// compared without case (Windows file names), so a differently cased spelling
// of the same root still gives a short relative path.
[[nodiscard]] fs::path RelativeTo(const fs::path& path, const fs::path& base) {
    std::vector<std::wstring> left;
    std::vector<std::wstring> right;
    for (const auto& part : path) {
        if (!part.empty()) left.push_back(part.native());
    }
    for (const auto& part : base) {
        if (!part.empty()) right.push_back(part.native());
    }
    // Different root names (drives or shares) have no relative form.
    if (left.empty() || right.empty() || !SameName(left.front(), right.front())) return {};
    std::size_t common = 0;
    while (common < left.size() && common < right.size() && SameName(left[common], right[common]))
        ++common;
    fs::path relative;
    for (std::size_t index = common; index < right.size(); ++index) {
        if (right[index] == L"\\" || right[index] == L"/") continue;
        relative /= L"..";
    }
    for (std::size_t index = common; index < left.size(); ++index) {
        if (left[index] == L"\\" || left[index] == L"/") continue;
        relative /= left[index];
    }
    return relative;
}

[[nodiscard]] bool Narrow(const std::wstring& wide, std::string& narrow) {
    narrow.clear();
    narrow.reserve(wide.size());
    for (const wchar_t character : wide) {
        if (character < 0x20 || character > 0x7e) return false;
        narrow.push_back(static_cast<char>(character));
    }
    return true;
}

[[nodiscard]] bool IsAbsoluteNative(const std::wstring_view directory) {
    if (directory.size() >= 2 && (directory[0] == L'\\' || directory[0] == L'/') &&
        (directory[1] == L'\\' || directory[1] == L'/'))
        return true;
    return fs::path(directory).is_absolute();
}

[[nodiscard]] bool ExistingFile(const fs::path& path) noexcept {
    std::error_code error;
    return fs::is_regular_file(path, error);
}

}  // namespace

bool HasExtension(const std::string_view fileName, const std::string_view lowerExtension) noexcept {
    if (fileName.size() <= lowerExtension.size()) return false;
    for (std::size_t index = 0; index < lowerExtension.size(); ++index) {
        if (Lower(fileName[fileName.size() - lowerExtension.size() + index]) != lowerExtension[index])
            return false;
    }
    return true;
}

AssetFileType FileTypeOf(const std::string_view fileName) noexcept {
    if (HasExtension(fileName, ".dds") || HasExtension(fileName, ".png")) return AssetFileType::Texture;
    if (HasExtension(fileName, ".mtl")) return AssetFileType::Material;
    if (HasExtension(fileName, ".nmf")) return AssetFileType::Mesh;
    if (HasExtension(fileName, ".naf")) return AssetFileType::Animation;
    return AssetFileType::Unknown;
}

bool ValidAssetFileName(const std::string_view fileName, const char** const reason) noexcept {
    if (!ValidBareFileName(fileName, reason)) return false;
    if (FileTypeOf(fileName) == AssetFileType::Unknown) {
        SetReason(reason, "the extension is not .dds, .png, .mtl, .nmf or .naf");
        return false;
    }
    return true;
}

bool ValidBareFileName(const std::string_view fileName, const char** const reason) noexcept {
    if (fileName.empty()) {
        SetReason(reason, "the file name is empty");
        return false;
    }
    if (fileName.size() > MaxAssetFileNameLength) {
        SetReason(reason, "the file name is longer than 96 characters");
        return false;
    }
    if (fileName.find("..") != std::string_view::npos) {
        SetReason(reason, "the file name contains '..'");
        return false;
    }
    for (const char character : fileName) {
        const auto byte = static_cast<unsigned char>(character);
        if (byte < 0x20 || byte > 0x7e) {
            SetReason(reason, "the file name is not plain printable ASCII");
            return false;
        }
        switch (character) {
        case '/': case '\\':
            SetReason(reason, "a file name only: folders and separators are not allowed");
            return false;
        case ':':
            SetReason(reason, "a file name only: drive or absolute paths are not allowed");
            return false;
        case '<': case '>': case '"': case '|': case '?': case '*':
            SetReason(reason, "the file name contains a character Windows refuses");
            return false;
        default:
            break;
        }
    }
    if (fileName.front() == ' ' || fileName.back() == ' ' || fileName.back() == '.') {
        SetReason(reason, "the file name starts or ends with a space, or ends with a dot");
        return false;
    }
    return true;
}

// Moved here from core/public_api/assets_service.cpp (2026-11-02) unchanged in
// behaviour, so gif names, mesh instance names and asset tags share one rule.
bool ValidInstanceName(const char* const name) noexcept {
    if (!name) return false;
    std::size_t length = 0;
    for (; length <= MaxInstanceNameBytes && name[length]; ++length) {
        const char c = name[length];
        const bool ok = (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') ||
            c == '_' || c == '.' || c == '-';
        if (!ok) return false;
    }
    if (length == 0 || length > MaxInstanceNameBytes) return false;
    return !(length == 1 && name[0] == '.') && !(length == 2 && name[0] == '.' && name[1] == '.');
}

bool OwnedName(const wchar_t* const componentId, const char* const name, std::string& out) {
    out.clear();
    if (!componentId || !*componentId || !ValidInstanceName(name)) return false;
    for (const wchar_t* c = componentId; *c; ++c) {
        if (*c < 0x21 || *c > 0x7e || *c == L'/' || *c == L'\\' || *c == L':') {
            out.clear();
            return false;
        }
        out.push_back(Lower(static_cast<char>(*c)));
    }
    out.push_back('.');
    out.append(name);
    return true;
}

bool CanonicalEnginePath(const std::string_view input, std::string& out, const char** const reason) {
    if (!Canonicalize(input, out, reason)) return false;
    const auto slash = out.rfind('/');
    if (std::string_view(out).substr(slash == std::string::npos ? 0 : slash + 1) == "..") {
        out.clear();
        SetReason(reason, "the path names a parent folder, not a file");
        return false;
    }
    if (out.size() + 1 >= EngineKeyLimitBytes) {
        out.clear();
        SetReason(reason, "the engine path is 128 bytes or longer (C3D manager key limit)");
        return false;
    }
    if (out.size() + 1 >= EnginePathLimitBytes) {
        out.clear();
        SetReason(reason, "the engine path is 208 bytes or longer (C3D GetFullPath limit)");
        return false;
    }
    return true;
}

bool EngineDirectory(const std::wstring_view nativeDirectory, const fs::path& mediaRoot, std::string& out) {
    out.clear();
    try {
        std::string narrow;
        if (IsAbsoluteNative(nativeDirectory)) {
            if (mediaRoot.empty() || !mediaRoot.is_absolute()) return false;
            const auto relative = RelativeTo(fs::path(nativeDirectory).lexically_normal(),
                mediaRoot.lexically_normal());
            if (relative.empty()) return false;
            if (!Narrow(relative.generic_wstring(), narrow)) return false;
        } else {
            if (!Narrow(std::wstring(nativeDirectory), narrow)) return false;
        }
        if (narrow.empty()) return true;  // the media root itself
        std::string canonical;
        const char* why = nullptr;
        if (!Canonicalize(narrow, canonical, &why)) {
            // "." or "a/..": the media root itself; anything else is refused.
            return why == NoSegments;
        }
        out = std::move(canonical);
        return true;
    } catch (...) {
        out.clear();
        return false;
    }
}

ResolveResult ResolveAssetFile(const AssetSearch& search, const std::string_view fileName,
    ResolvedAsset& resolved, const char** const reason) {
    resolved = {};
    if (!ValidAssetFileName(fileName, reason)) return ResolveResult::InvalidName;
    if (search.mediaRoot.empty() || !search.mediaRoot.is_absolute()) {
        SetReason(reason, "the media root is unavailable");
        return ResolveResult::InvalidSearch;
    }
    struct Candidate {
        fs::path folder;
        std::string engineDirectory;
    };
    std::vector<Candidate> candidates;
    if (!search.definitionFolder.empty()) {
        if (!search.definitionFolder.is_absolute()) {
            SetReason(reason, "the definition folder is not absolute");
            return ResolveResult::InvalidSearch;
        }
        std::string directory = search.definitionEngineDirectory;
        if (directory.empty() &&
            !EngineDirectory(search.definitionFolder.native(), search.mediaRoot, directory)) {
            SetReason(reason, "the definition folder cannot be expressed relative to media_soviet");
            return ResolveResult::InvalidSearch;
        }
        candidates.push_back({search.definitionFolder, std::move(directory)});
    }
    if (!search.vfxRoot.empty()) {
        std::string directory;
        if (!search.vfxRoot.is_absolute() ||
            !EngineDirectory(search.vfxRoot.native(), search.mediaRoot, directory)) {
            SetReason(reason, "the component vfx root cannot be expressed relative to media_soviet");
            return ResolveResult::InvalidSearch;
        }
        candidates.push_back({search.vfxRoot, std::move(directory)});
    }
    // ValidAssetFileName checked plain ASCII.
    const fs::path name(std::wstring(fileName.begin(), fileName.end()));
    for (const auto& candidate : candidates) {
        const auto physical = candidate.folder / name;
        if (!ExistingFile(physical)) continue;
        const auto onDisk = OnDiskFileName(physical, fileName);
        std::string engine = candidate.engineDirectory;
        if (!engine.empty()) engine.push_back('/');
        engine.append(onDisk);
        std::string canonical;
        const char* why = nullptr;
        if (!CanonicalEnginePath(engine, canonical, &why)) {
            SetReason(reason, why);
            return ResolveResult::TooLong;
        }
        resolved.physical = physical;
        resolved.enginePath = std::move(canonical);
        return ResolveResult::Found;
    }
    SetReason(reason, "the file is neither in the definition folder nor in the component vfx folder");
    return ResolveResult::NotFound;
}

bool MediaRelativePath(const fs::path& physical, const fs::path& mediaRoot, std::string& out,
    const char** const reason) {
    out.clear();
    try {
        if (physical.empty() || !physical.is_absolute() || mediaRoot.empty() || !mediaRoot.is_absolute()) {
            SetReason(reason, "the path or the media root is not absolute");
            return false;
        }
        const auto path = physical.lexically_normal();
        const auto base = mediaRoot.lexically_normal();
        // RelativeTo answers empty both for another root and for the root itself.
        if (!SameName(path.root_name().native(), base.root_name().native())) {
            SetReason(reason, "the path lies on another drive or share than media_soviet");
            return false;
        }
        std::string narrow;
        if (!Narrow(RelativeTo(path, base).generic_wstring(), narrow)) {
            SetReason(reason, "the path is not plain printable ASCII");
            return false;
        }
        if (narrow.empty()) return true;  // the media root itself
        std::string canonical;
        const char* why = nullptr;
        if (!Canonicalize(narrow, canonical, &why)) {
            if (why == NoSegments) return true;
            SetReason(reason, why);
            return false;
        }
        out = std::move(canonical);
        return true;
    } catch (...) {
        out.clear();
        SetReason(reason, "out of memory");
        return false;
    }
}

std::string OnDiskFileName(const fs::path& physical, const std::string_view supplied) {
    WIN32_FIND_DATAW data{};
    const HANDLE find = FindFirstFileW(physical.c_str(), &data);
    if (find == INVALID_HANDLE_VALUE) return std::string(supplied);
    FindClose(find);
    std::string narrow;
    if (!Narrow(data.cFileName, narrow) || narrow.empty()) return std::string(supplied);
    // The same file in another case only; anything else (a short 8.3 match)
    // keeps the supplied spelling.
    if (narrow.size() != supplied.size()) return std::string(supplied);
    for (std::size_t index = 0; index < narrow.size(); ++index) {
        if (Lower(narrow[index]) != Lower(supplied[index])) return std::string(supplied);
    }
    return narrow;
}

// Moved here from the vehicle parser's ResolveSoundProfilePath (2026-10-21)
// unchanged, so the sound profiles and the particle textures share one vfx
// tree search.
VfxTreeResult FindInVfxTree(const fs::path& vfxTree, const fs::path& fileName, fs::path& match) {
    match.clear();
    std::error_code error;
    if (!fs::is_directory(vfxTree, error)) return VfxTreeResult::NotFound;
    const auto root = fs::canonical(vfxTree);
    const auto safeFile = [&](const fs::path& candidate) {
        std::error_code statusError;
        if (!fs::is_regular_file(candidate, statusError)) return false;
        const auto physical = fs::canonical(candidate);
        const auto relative = physical.lexically_relative(root);
        return !relative.empty() && !relative.is_absolute() && *relative.begin() != L"..";
    };
    if (safeFile(root / fileName)) {
        match = root / fileName;
        return VfxTreeResult::Found;
    }
    for (const auto& entry : fs::recursive_directory_iterator(root)) {
        if (!SameName(entry.path().filename().native(), fileName.native()) || !safeFile(entry.path())) continue;
        if (!match.empty()) {
            match.clear();
            return VfxTreeResult::Ambiguous;
        }
        match = entry.path();
    }
    return match.empty() ? VfxTreeResult::NotFound : VfxTreeResult::Found;
}

}  // namespace world_overhaul::core::assets
