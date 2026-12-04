#pragma once

#include <cstddef>
#include <filesystem>
#include <string>
#include <string_view>

// Core's spelling and search rules for C3D asset files (meshes, materials,
// textures, animations). Pure: no engine call; only ResolveAssetFile and
// OnDiskFileName touch the file system.
//
// Native facts (soviet-republic-research analysis/c3d_engine/
// 2026-10-05_C3D_MESH_MATERIAL_TEXTURE_LOADING_AND_LIFETIME.md):
// - a C3D manager key is compared with strcmp (case- and separator-sensitive)
//   and copied into a 128-byte stack buffer without a length check by
//   AddElement: a key of 128 bytes or more (with its NUL) overflows;
// - every load path goes through C3DPath_GetFullPath, which copies the path
//   into a 208-byte stack buffer without a length check;
// - paths are relative to media_soviet/ with '/' (the Workshop prefix
//   forwarding and the $TEXTURE_MTL directory cut compare '/').
// Core uses the engine path as the manager key, so one physical file has one
// spelling and therefore one shared engine object.
namespace world_overhaul::core::assets {

// Including the terminating NUL: a key or path this long or longer is refused
// before any engine call.
inline constexpr std::size_t EngineKeyLimitBytes = 128;
inline constexpr std::size_t EnginePathLimitBytes = 208;
// An animation's load path: C3D_MESH::AnimationLoadFromFile (C3D 1800AAFB0)
// copies it, after the load, into the slot's 131-byte name field (slot
// +0x01..+0x83) without a length check, so a longer one overwrites the slot's
// header (track count +0x90, frame count +0x9C). Research
// analysis/citizens/CITIZEN_WORKER_ANIMATION_UPDATE.md "More clip slots per model".
inline constexpr std::size_t AnimationNameLimitBytes = 131;
// A file name a component or definition supplies.
inline constexpr std::size_t MaxAssetFileNameLength = 96;

enum class AssetFileType : unsigned {
    Unknown = 0,
    Texture,    // .dds or .png
    Material,   // .mtl
    Mesh,       // .nmf
    Animation,  // .naf
};

// The type implied by the extension (compared without case).
[[nodiscard]] AssetFileType FileTypeOf(std::string_view fileName) noexcept;
[[nodiscard]] bool HasExtension(std::string_view fileName, std::string_view lowerExtension) noexcept;

// A bare file name: 1..96 printable ASCII characters, no path separator,
// drive colon, "..", or character Windows refuses; no leading space, no
// trailing space or dot; a name before a known asset extension.
// reason (optional) receives a static English reason on false.
[[nodiscard]] bool ValidAssetFileName(std::string_view fileName, const char** reason = nullptr) noexcept;
// The same rules without the extension check (ValidAssetFileName is this plus
// a known asset extension); for the .ini files of declareParticles.
[[nodiscard]] bool ValidBareFileName(std::string_view fileName, const char** reason = nullptr) noexcept;

// Core's one spelling of an engine path (relative to media_soviet/):
//   '\' becomes '/'; empty and "." segments are dropped; "name/.." folds;
//   ".." is kept only as a leading segment (../WorldOverhaul/... and the
//   sibling DLC folders); no leading or trailing '/'; printable ASCII only;
//   no ':' (an absolute or drive path).
// Then the length rules: the result must stay below EngineKeyLimitBytes (it
// is the manager key) and below EnginePathLimitBytes (it is the load path).
// On false, out is cleared and reason receives a static English reason.
[[nodiscard]] bool CanonicalEnginePath(std::string_view input, std::string& out,
    const char** reason = nullptr);

// The engine directory of a definition folder:
// - a relative native directory (the game's own spelling, e.g. "media_soviet"
//   relative or "workshop_subscribed/<id>/...") is canonicalized as above,
//   which keeps the native Workshop logical form;
// - an absolute directory is made relative to mediaRoot (our tree becomes
//   ../WorldOverhaul/...).
// The length limits are not applied here (only to complete file paths).
// False (out cleared) when the directory cannot be expressed relative to
// media_soviet in plain ASCII.
[[nodiscard]] bool EngineDirectory(std::wstring_view nativeDirectory,
    const std::filesystem::path& mediaRoot, std::string& out);

// Where Core looks for a file a definition or component names, in order:
// 1. the definition folder (physical folder + its engine directory), when set;
// 2. the owning component's vfx root.
struct AssetSearch final {
    std::filesystem::path definitionFolder;  // physical, absolute; may be empty
    std::string definitionEngineDirectory;   // EngineDirectory of it; may be empty
    std::filesystem::path vfxRoot;           // physical, absolute; may be empty
    std::filesystem::path mediaRoot;         // physical, absolute
};

enum class ResolveResult : unsigned {
    Found = 0,
    InvalidName,     // ValidAssetFileName failed
    InvalidSearch,   // a root that is not absolute or not expressible
    NotFound,        // in neither place
    TooLong,         // the engine path breaks the 128/208 rule
};

struct ResolvedAsset final {
    std::filesystem::path physical;  // the existing file
    std::string enginePath;          // canonical, relative to media_soviet/
};

// reason (optional) receives a static English reason on anything but Found.
[[nodiscard]] ResolveResult ResolveAssetFile(const AssetSearch& search, std::string_view fileName,
    ResolvedAsset& resolved, const char** reason = nullptr);

// An absolute physical file or folder spelled relative to mediaRoot by the
// segment rules of CanonicalEnginePath but WITHOUT its length limits (the
// identity of a core.assets file, asset_sources.h); "" for the media root
// itself. Components of the common prefix are compared without case. False
// (out cleared, reason set when given) for another drive or share, a relative
// input or a name that is not plain printable ASCII.
[[nodiscard]] bool MediaRelativePath(const std::filesystem::path& physical,
    const std::filesystem::path& mediaRoot, std::string& out, const char** reason = nullptr);

// The final component's on-disk spelling (FindFirstFileW), so "Flag.DDS" and
// "flag.dds" in one folder give one key. Best effort: the supplied name when
// the lookup fails or the on-disk name is not plain ASCII.
[[nodiscard]] std::string OnDiskFileName(const std::filesystem::path& physical,
    std::string_view supplied);

// A name a component gives a thing of its own: a gif name or an asset tag
// (2026-11-02, spec 9.11.9). 1..63 bytes of [A-Za-z0-9_.-], not "." or "..".
inline constexpr std::size_t MaxInstanceNameBytes = 63;
// Null is false. Scans at most 64 bytes, so an unterminated buffer is safe.
[[nodiscard]] bool ValidInstanceName(const char* name) noexcept;
// "<component_id lower case>.<name>" (gif names and tags); only the id part is
// lower-cased (ASCII). componentId: non-null, non-empty, every character
// 0x21..0x7e and none of '/', '\\' or ':'; name: ValidInstanceName. False
// (out cleared) otherwise. May throw std::bad_alloc.
[[nodiscard]] bool OwnedName(const wchar_t* componentId, const char* name, std::string& out);

// Core's one search of the whole WorldOverhaul/vfx tree for a file by its leaf
// name (Martijn: "sounds and particles always search all of vfx/",
// docs/stable_port/README.md; the vehicle parser's sound profiles and the
// particle composer's textures): `fileName` (compared without case) directly in
// `vfxTree` first, else anywhere below it, where a second match is Ambiguous.
// Only regular files whose canonical path stays inside the canonical vfxTree
// count; `match` is spelled on the canonical vfxTree. NotFound also when
// vfxTree is not a directory. Throws std::filesystem::filesystem_error when the
// tree cannot be read (callers reject what they were resolving).
enum class VfxTreeResult : unsigned {
    Found = 0,
    NotFound,
    Ambiguous,
};
[[nodiscard]] VfxTreeResult FindInVfxTree(const std::filesystem::path& vfxTree,
    const std::filesystem::path& fileName, std::filesystem::path& match);

}  // namespace world_overhaul::core::assets
