#pragma once

#include <cstddef>
#include <cstdint>
#include <string>
#include <string_view>
#include <vector>

// The composer of the forest's tree types from vfx/core/trees/trees.json
// (docs/LOADER_CORE_API_SPEC.md 9.11.7; Martijn, 2026-10-29: trees.json is the
// one source when it is installed, the game's trees/treetypes.ini the fallback;
// it replaced config/core/trees.ini). File system only, no engine call: the
// hook on C3D_FOREST::Import (tree_types.h) runs it at every world start and
// has the forest import its text instead of the game's file.
//
// Native facts (C3DDLL64 SHA-256 65fcb684...231516; research
// soviet-republic-research analysis/c3d_engine/
// TREE_TYPES_CLIMATES_AND_PLANTING_API.md "Tree types" and "Own tree types"):
// - Import (1800598B0) reads the types file as fscanf "%s" tokens. At the top
//   level it compares only "$TYPE" and "$TYPE_SEASONS" (byte for byte) and
//   "$END"; an entry is then read by position: the name, then the values of 14
//   lines ($TYPE) or 16 ($TYPE_SEASONS: MATERIAL_FALL and MATERIAL_WINTER after
//   MATERIAL), each line's label read and ignored (1800598B0.c:214-354).
//   Without a closing $END the engine parses one extra, garbage type
//   (Supported inference, :212-232). The composed text has the game's own
//   layout: " LABEL value" lines, numbers as "%f" writes them.
// - Types are pushed in file order. A tree's type byte is a u8 (instance
//   +0x18), so 256 types at most (Supported inference).
// - The name goes to the type record's char[0x40] at +0 and to a growing tree's
//   record's char[32]: 31 bytes at most. Maps and saves store trees by it; the
//   first type of a name wins at every lookup by name (180058760).
// - MODEL and the MATERIAL paths are C3D manager keys relative to media_soviet
//   (128-byte keys). A MODEL path another type loaded already reloads that
//   shared mesh and overwrites its material (1800598B0.c:246-254, 322). An .mtl
//   names its textures relative to its own folder.
// - Billboards: GenerateOrLoadBillboards (18005B3E0.c:186-250) loads
//   "<folder>/<name>_diffuse[<n>]<season>.dds", _alpha and _bump likewise, and
//   "<name>_light[<n>].dds", from the types file's folder, and renders and
//   saves the ones that are missing. BILLBOARDVARIATIONS has 5 slots per
//   season.
//
// The file (Martijn, 2026-10-29): {"trees": [...]}. Each tree is an object
// with these members: "id" (integer 0..999999, unique), "internal_name" (the
// engine's type name), "location" ("native" or "local", without case),
// "model", "material", "seasons" ({"seasons": bool, and when true
// "material_fall" and "material_winter"}), "scale" [2 numbers], "color" [2],
// "billboard_distance", "clip_offset_high", "clip_offset_billboard",
// "clip_offset_shot_diff", "clip_offset_shot_bump", "optimization_clip_x",
// "optimization_clip_y", "billboard_variations" (integer 1..5),
// "color_variation" [3] and "wind_factor". Numbers are finite. Every other
// member, of the file, a tree or its seasons, is ignored without a log line
// ("eraSupported", "name" and the data the launcher, the registry and
// Infrastructure keep there; Martijn, 2026-10-29).
// - native: model and materials are paths relative to media_soviet, spelled as
//   CanonicalEnginePath (asset_paths.h) spells them, e.g. "trees/pine1.nmf";
//   its ready-made billboards are the game's, in media_soviet/trees.
// - local: model and materials are bare file names in
//   vfx/core/trees/<internal_name>_<id>/; billboards found there are used.
// - internal_name has 1..31 bytes, no byte <= 0x20 or 0x7F, is a valid bare
//   file name (it names the billboards) and is unique without regard to case
//   (every type's billboards share the composed file's folder).
// - Every file exists (`exists`) and its engine path is below 128 bytes with
//   its NUL; the MODEL path is unique (ASCII without case).
// - 256 types at most.
// A tree that breaks a rule is skipped and logged once (severity 2) with its
// position and the reason; the others go on. The composition is usable only
// when the file is a JSON
// object with a "trees" array and at least one tree is accepted: otherwise the
// game's own file loads ("trees.json is exact": a type it does not declare is
// not loaded, and its trees are dropped from maps and saves).
namespace world_overhaul::core::assets::tree_types {

// Tree types in all (a tree's type byte).
inline constexpr std::size_t MaxTypes = 256;
// A type name without its NUL (a growing tree's record name is char[32]).
inline constexpr std::size_t MaxNameBytes = 31;
inline constexpr std::size_t MaxBillboardVariations = 5;
inline constexpr std::int64_t MaxId = 999999;
// A trees.json larger than this is not read.
inline constexpr std::uintmax_t MaxFileBytes = 1u << 20;
// The types path of the game's call (140005920) and of Economy's terrain
// loader, relative to media_soviet; its folder holds the game's billboards.
inline constexpr char GameTypesPath[] = "trees/treetypes.ini";
inline constexpr char GameTreesFolder[] = "trees";
// vfx/core/trees: trees.json and the local trees' folders.
inline constexpr wchar_t VfxFolderName[] = L"trees";
inline constexpr wchar_t SourceFileName[] = L"trees.json";
// cache/core/trees: the composed file, white.dds and every type's billboards.
inline constexpr wchar_t CacheFolderName[] = L"trees";
inline constexpr wchar_t ComposedFileName[] = L"treetypes.ini";
// The billboard fallback the engine looks for in the composed file's folder.
inline constexpr wchar_t WhiteTextureName[] = L"white.dds";

// True when the file at mediaRelativePath (canonical, relative to
// media_soviet) exists. Required: a null callback rejects every path.
using ExistsFn = bool (*)(void* context, std::string_view mediaRelativePath) noexcept;
// severity as the Loader logging contract (2 failure, 1 debug). May be null.
using LogFn = void (*)(int severity, const wchar_t* message) noexcept;

// Where an accepted type's ready-made billboards are: the folder relative to
// media_soviet whose "<name>_..." billboard files Core copies next to the
// composed file.
struct BillboardSource final {
    std::string name;
    std::string folder;
};

struct Composition final {
    bool usable{};                          // a "trees" array with at least one accepted tree
    std::string text;                       // the accepted trees in the engine's format, then "$END\n"
    std::size_t accepted{};
    std::size_t rejected{};
    std::vector<BillboardSource> billboards;  // one per accepted tree, in order
};

// jsonText: vfx/core/trees/trees.json as read. localFolder: vfx/core/trees
// relative to media_soviet ("../WorldOverhaul/vfx/core/trees"). Never throws;
// on an unexpected failure it logs and answers an unusable composition.
[[nodiscard]] Composition Compose(std::string_view jsonText, std::string_view localFolder, ExistsFn exists,
    void* existsContext, LogFn log) noexcept;

// The type name a billboard file belongs to ("pine1_diffuse2_fall.dds" ->
// "pine1"): <name>_ then diffuse, alpha, bump, light or top, optional digits,
// an optional _fall or _winter and .dds (without case). Empty when fileName is
// no billboard file.
[[nodiscard]] std::string_view BillboardOwner(std::string_view fileName) noexcept;

}  // namespace world_overhaul::core::assets::tree_types
