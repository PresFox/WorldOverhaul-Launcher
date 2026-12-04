#pragma once

#include <array>
#include <cstddef>
#include <cstdint>
#include <string>
#include <string_view>
#include <utility>
#include <vector>

// Citizen looks: the data of vfx/core/citizens/citizens.json and the trees a
// pick walks (docs/PROPOSAL_CORE_CITIZEN_LOOKS.md, agreed by Martijn on
// 2026-11-01). Pure logic: no Windows, no engine, no file system.
//
// The file is a JSON object with three members (every other member, at any
// level, is ignored without a log line):
//   "models":   [{"id", "location", "mesh", "clips": {purpose: file},
//                 "shareClips": id, "folder", "component"}]
//   "purposes": [{"name", "location", "clip", "folder", "tree", "component"}]
//   "tree":     the day tree: the outfit worn for the day, Core's own.
// A purpose is a work commitment (Martijn 2026-11-01). It is known only by
// its name, never by a number. Its own "tree" gives what is worn and played
// while doing it; without a tree, or where its tree finds no outfit, the
// citizen keeps the day outfit.
//
// A node holds "looks" (outfits: [{"model", "materials": [files] | "day",
// "weight"}]; "day", the day outfit's material on this model, only in a
// purpose tree), in a purpose tree a "clip" (with its own "location" and
// "folder"), and branches on the levels, in this order (each optional in any
// node; Martijn 2026-11-01):
//   "era"         {"OLD"|"MID"|"LATE": node}             core.config getEra
//   "season"      {"GROW"|"HARVEST"|"WINTER": node}       world info season
//                 ("SUMMER": GROW and HARVEST)
//   "temperature" [{"min", "max", ...node}]               degrees Celsius
//   "weather"     {"DRY"|"WET": node}                     WET: snowing or the
//                                                         overcast preset
//   "gender"      {"MALE"|"FEMALE": node}                 name id > 30049
//   "age"         [{"min", "max", ...node}]               citizen +0xD4
//   "education"   [{"min", "max", ...node}]               citizen +0xA8
//   "workplace"   {building type name: node}              the workplace's
//                                                         type (citizen +0x80)
// Branch keys are compared without ASCII case. A range is [min, max); an
// absent min or max is open. A range branch's own members (besides min and
// max) are its node.
//
// Files: "location" "native" (a path relative to media_soviet, the default),
// "local" (a path relative to vfx/core/citizens, the file's own folder) or
// "folder" (a path relative to "folder", which is relative to the
// WorldOverhaul root: what Core writes for a component's entries). Paths use
// '/', have no "..", no drive and no leading '/'. The loader resolves them
// (citizen_looks.h); this module only checks their spelling.
//
// "component" tags a model or a purpose Core wrote for a component (spec
// "Components register; Core writes"). A tagged entry whose component is not
// running is skipped without a log line; its files may not be installed. A
// component adds only purposes of its own, named "<component>.<name>", and
// each must dress both a man and a woman (Martijn 2026-11-01: "We can demand
// male and female models"): its tree gives each an outfit with every other
// level unmatched (dry weather).
//
// An entry that breaks a rule is skipped and logged once (severity 2) with its
// place and the reason; the others go on. The data is usable when the day
// tree's root has at least one outfit with a known model: every citizen then
// always resolves to an outfit.
namespace world_overhaul::core::citizens::looks {

// The game's activity numbers 0..7 as purpose names, for the one place that
// translates them: Core's picker, where the game's own calls arrive (research
// "Writers, readers and activity numbers"). Nothing else uses the numbers.
inline constexpr std::array<std::string_view, 8> GameActivities{
    "walk", "idle", "dig", "build", "sow", "harvest", "roll", "stand"};

inline constexpr std::uint32_t NoNode = 0xFFFFFFFFu;
// A citizen leaves a temperature branch only this far past its bounds (D7).
inline constexpr float TemperatureHysteresis = 2.0f;
// A citizens.json larger than this is not read.
inline constexpr std::uintmax_t MaxFileBytes = 16u << 20;
// The tree's depth: the root and one node per level.
inline constexpr std::size_t MaxPathNodes = 9;

enum class Location : std::uint8_t { Native, Local, Folder };

// A file as the data names it; the loader turns it into an engine path.
struct FileRef final {
    Location location{};
    std::string folder;  // Folder only: relative to the WorldOverhaul root
    std::string path;    // relative to media_soviet, vfx/core/citizens or folder; empty: none
};

struct Model final {
    std::string id;
    FileRef mesh;
    std::vector<std::pair<std::string, FileRef>> clips;  // purpose name -> .naf
    std::string shareClips;                              // a model id; empty: none
    std::string component;                               // empty: Core's base set
    std::uint32_t clipOwner{NoNode};  // the model whose clips it plays: itself, or its shareClips (set by Parse)
};

// A pick takes an outfit of the node by weight, then one of its materials
// evenly. So an outfit weighing as many as it has materials makes every
// (model, material) pair as likely as an entry of the game's own pools.
struct Outfit final {
    std::uint32_t model{};          // into Data::models
    std::vector<FileRef> materials;  // one variant per material; empty with dayMaterials
    bool dayMaterials{};            // "materials": "day" (purpose trees only)
    double weight{1.0};
};

enum class Level : std::uint8_t { Era, Season, Temperature, Weather, Gender, Age, Education, Workplace, Count };

struct Range final {
    float min{};  // -infinity when absent
    float max{};  // +infinity when absent
    std::uint32_t node{NoNode};
};

struct Node final {
    std::vector<Outfit> looks;
    FileRef clip;  // purpose trees only; path empty: none at this node
    std::array<std::uint32_t, 3> era{NoNode, NoNode, NoNode};        // OLD, MID, LATE
    std::array<std::uint32_t, 3> season{NoNode, NoNode, NoNode};     // GROW, HARVEST, WINTER
    std::vector<Range> temperature;
    std::array<std::uint32_t, 2> weather{NoNode, NoNode};            // DRY, WET
    std::array<std::uint32_t, 2> gender{NoNode, NoNode};             // MALE, FEMALE
    std::vector<Range> age;
    std::vector<Range> education;
    std::vector<std::pair<std::int32_t, std::uint32_t>> workplace;    // building type id -> node
};

struct Purpose final {
    std::string name;
    FileRef clip;               // path empty: none of its own
    std::uint32_t tree{NoNode};  // its tree's root; NoNode: no tree (the day outfit)
    std::string component;
};

struct Data final {
    bool usable{};
    std::vector<Model> models;
    std::vector<Purpose> purposes;  // found by name (FindPurpose); the game's eight always exist
    std::vector<Node> nodes;        // every tree's nodes
    std::uint32_t dayTree{NoNode};  // the day tree's root
    std::size_t rejected{};
};

// severity as the Loader logging contract (2 failure, 1 debug). May be null.
using LogFn = void (*)(int severity, const wchar_t* message) noexcept;
// True when that component runs. Null: every tagged entry is kept.
using RunningFn = bool (*)(void* context, std::string_view componentId) noexcept;
// A building type name (as Core's buildingTypeId takes it: "POLICE_STATION",
// "$TYPE_POLICE_STATION", "OWNER.NAME") to its type id. Null: every workplace
// branch is refused.
using TypeIdFn = bool (*)(void* context, std::string_view name, std::int32_t& typeId) noexcept;

struct ParseHooks final {
    RunningFn running{};
    void* runningContext{};
    TypeIdFn typeId{};
    void* typeIdContext{};
    LogFn log{};
};

// Never throws; on an unexpected failure it logs and answers unusable data.
[[nodiscard]] Data Parse(std::string_view jsonText, const ParseHooks& hooks) noexcept;

// Lookups by name, for loading: a pick never searches. A purpose by its name
// (without ASCII case), or null; the pointer lives as long as the data. A
// model by its id, or NoNode.
[[nodiscard]] const Purpose* FindPurpose(const Data& data, std::string_view name) noexcept;
[[nodiscard]] std::uint32_t FindModel(const Data& data, std::string_view id) noexcept;

// The game's eight purposes, in the game's activity order (GameActivities),
// resolved once when a world loads so a pick needs no name. Never null on
// parsed data.
[[nodiscard]] std::array<const Purpose*, 8> GamePurposes(const Data& data) noexcept;

// What a pick knows about the citizen and the world.
struct Facts final {
    std::uint8_t era{};      // WoCoreEra: 0 off, 1 old, 2 mid, 3 late
    std::uint8_t season{};   // WO_CORE_SEASON_*: 1 grow, 2 harvest, 3 winter; 0 unknown
    float temperature{};     // NaN: matches no range
    bool wet{};
    bool female{};
    float age{};             // NaN: matches no range
    float education{};       // NaN: matches no range
    std::int32_t workplaceType{-1};  // -1: no workplace
};

struct Path final {
    std::array<std::uint32_t, MaxPathNodes> nodes{};
    std::uint8_t length{};  // nodes[0] is the tree's root when length > 0
    bool operator==(const Path& other) const noexcept;
};

// The walk of the day tree, or of a purpose's tree (an empty path when it has
// none). previous (may be null) is the citizen's last path in that same tree:
// a temperature branch on it is kept while the temperature stays within
// TemperatureHysteresis of its bounds.
[[nodiscard]] Path ResolveDay(const Data& data, const Facts& facts, const Path* previous) noexcept;
[[nodiscard]] Path ResolvePurpose(const Data& data, const Purpose& purpose, const Facts& facts,
    const Path* previous) noexcept;

// The deepest node on the path with outfits, or null. On a usable day tree's
// path never null; on a purpose's path null means: wear the day outfit.
[[nodiscard]] const std::vector<Outfit>* DeepestLooks(const Data& data, const Path& path) noexcept;
// The deepest node on a purpose's path with a clip, or null.
[[nodiscard]] const FileRef* DeepestClip(const Data& data, const Path& path) noexcept;

// The clips a model may play for a purpose, best first: the purpose path's
// clip (the most specific situation, e.g. an umbrella walk while wet), the
// model's own (or the model it shares from), the purpose's own. Entries may be
// null. The caller takes the first one the model's skeleton can play (a child
// model cannot play an adult clip: the loader's rig check).
struct ClipCandidates final {
    std::array<const FileRef*, 3> files{};
};
[[nodiscard]] ClipCandidates ClipsFor(const Data& data, std::uint32_t model, const Purpose& purpose,
    const FileRef* pathClip) noexcept;

}  // namespace world_overhaul::core::citizens::looks
