#pragma once
// Core's construction registry (REPLACEMENT_PLAN.md sections 2, 3 and 6): the
// game's own skills and phases as data rows beside custom ones, custom work
// routines, the INI grammar, validation and the persistent number ledgers.
// Main-thread C++ inside Core only: detours read the flat tables (tables.h),
// never this registry or Snapshot().
#include "persistent_ledger.h"

#include <cstdint>
#include <filesystem>
#include <memory>
#include <optional>
#include <span>
#include <string>
#include <string_view>
#include <vector>

namespace world_overhaul::core::construction {

// Owner recorded for entries defined by Core's own config/core INI files.
inline constexpr std::wstring_view CoreOwner = L"core";
// Ledger minimums: native skills are 0-39, native phase kinds 0-19.
inline constexpr int FirstCustomSkill = 40;
inline constexpr int FirstCustomPhase = 0x1000;
// The native reader's station buffer (plan 4.8).
inline constexpr int MaxMachineSlots = 8;
// SkillRow::dispatch holds four entries (tables.h).
inline constexpr std::size_t MaxDispatchEntries = 4;
// Plan 2.5: a native field is editable when every native reader of it is under
// Core's control. Infrastructure's lane, special-service and rail-group code
// reads Core's construction info queries (WP11), which are answered from the
// tables Core publishes at its own initialization and at each world load, so
// $MACHINE and $POSE on native construction skills and $MACHINE_SLOTS on native
// phases are editable. Custom rows are not affected.
inline constexpr bool kNativeInfrastructureFieldsEditable = true;

// One identity per skill for the game's identity tests (plan 2.1).
enum class Machine : std::uint8_t { None, Excavator, Bulldozer, Crane, Paver, Roller,
                                    RailCrane, RailCrane2, TrackLayer, Borer };
// $OFFICE: the admission sets of 1403E2900 (census table 1c).
enum OfficeBits : std::uint8_t { OfficeRoad = 1, OfficeRail = 2, OfficeDemolition = 4 };
// Cooperative category numbers of 140155290 (crane 3 or 4 by definition +0x8624);
// Own is 7 and up per vehicle (plan 4.4).
enum class DispatchClass : std::uint8_t { Excavator = 1, Earthmover = 2, Crane = 3, Paver = 5,
                                          Roller = 6, Own = 7 };
struct DispatchEntry {
    DispatchClass cls{};
    int testSkill{-1};   // -1 = the skill itself
    float rate{1};       // factor on parameter A (native 0.6 for skill 3 as earthmover)
    float minimum{1};    // matrix threshold; 0 = any non-zero
    bool operator==(const DispatchEntry&) const = default;
};
// The game's four work routines (plan 2.8): 14066A260 / 14066C940, 140669760,
// 140669E20, 14066A050.
enum class NativeRoutine : std::uint8_t { None, Earthmover, Crane, Paver, Roller };
enum class RoutineSite : std::uint8_t { Any, Building, Infrastructure };
enum class Anchor : std::uint8_t { StationRecords, GroundworkNodes, SegmentProgress,
                                   SegmentSpread, BuildingPoints, BuildingCenter };
enum class Heading : std::uint8_t { Anchor, Reverse, ToCenter, Fixed };
enum class Placer : std::uint8_t { Surface, AlongSegment };
// A custom work routine ($ROUTINE ... $ROUTINE_ADD, plan 2.8). name is the
// ledger-style name (<OWNER>.<NAME> for a registration).
struct Routine {
    std::string name;
    std::wstring owner;
    RoutineSite site{};
    Anchor anchor{};
    float offset[3]{};      // along, lateral, up (metres)
    float rankSpacing{};
    Heading heading{};
    float fixedHeading{};   // radians, Heading::Fixed only
    Placer placer{};
    bool nativeWorkFrames{true};
};
struct Pose {
    NativeRoutine native{NativeRoutine::None};
    int routine{-1};   // index into Registry::Routines()
    bool operator==(const Pose&) const = default;
};
// The game's purchase categories in id order (1403E69F0 InitializeVehiclePurchaseCategories:
// 51 records; the names keep the game's own spellings, misspellings included).
// Martijn, 2026-11-10: skills may name one with $CATEGORY.
struct NativeVehicleCategory { std::string_view name; int localization; };
[[nodiscard]] std::span<const NativeVehicleCategory> NativeVehicleCategories() noexcept;
// A catalogue record's name holds at most this many bytes plus its NUL (char name[0x40]).
inline constexpr std::size_t MaxCategoryNameBytes = 0x3F;
// One custom purchase category of the ledger (state/core/vehicle_categories.state), ordinal order.
struct VehicleCategory {
    std::string name;    // canonical custom name: A-Z 0-9 _ (upper case); also the catalogue record's name
    int ordinal{};       // ledger number from 0, never reused
    std::wstring label;  // $CATEGORY_STR (UTF-8 decoded) or the name widened when none was given
    bool used{};         // a skill of this build names it; false = keep its slot with a placeholder record
};

struct SkillType {
    int id{};
    // Ledger name: bare, or <OWNER>.<NAME> for a namespaced registration.
    std::string name;
    std::string token;          // "$SKILL_..."
    unsigned parameters{1};     // floats after the vehicle token (1-3)
    float defaultC{};
    Machine machine{};
    std::uint8_t offices{};     // OfficeBits
    std::vector<DispatchEntry> dispatch;
    Pose pose;
    std::optional<int> bundle;  // the native skill $COPY_SKILL copied
    // $CATEGORY: empty = none; else a native category name in its exact lower-case game
    // spelling (e.g. "exvacator") or a custom name (canonical upper case).
    std::string category;
    bool native{};
    // Empty for native entries, CoreOwner for Core INI entries, otherwise the
    // registering component's ID.
    std::wstring owner;
};
enum class Condition { Always, TargetAllowsRailCraneTunneling };
struct SkillRule {
    int skill{};
    float multiplier{};
    Condition condition{Condition::Always};
    bool operator==(const SkillRule&) const = default;
};
// $BUILDING_MACHINE_SLOTS AUTHORED: keep the building INI's station count.
inline constexpr int AuthoredSlots = -1;
struct PhaseType {
    int id{};
    std::string name;
    std::string token;
    int family{15};             // the native kind whose literal tests this phase passes
    std::vector<SkillRule> skills;
    int machineSlots{};         // infrastructure work objects (1402D8480), 0-8
    int buildingMachineSlots{AuthoredSlots};
    std::wstring displayName;   // authored $NAME_STR
    bool native{};
    std::wstring owner;         // as SkillType::owner
    // Native rows: the game's label ID (14010C200; 0 = none). Custom rows: 0.
    int nativeLabel{};
};

// The ledger code is shared with the component building types
// (persistent_ledger.h).
using Identity = ledger::Identity;
struct PersistentIds {
    std::vector<Identity> skills;
    std::vector<Identity> phases;
    std::vector<Identity> categories;   // custom vehicle categories, ledger minimum 0
};
struct Diagnostic {
    std::filesystem::path file;
    std::size_t line{};
    std::string reason;
};
// One record of the definition's skill vector (+0x85E0, 16 bytes).
struct NativeSkillRecord {
    std::int32_t kind{};
    float parameterA{};
    float parameterB{};
    float parameterC{};
};
static_assert(sizeof(NativeSkillRecord) == 16);

// Content a component registers through Core. The text uses Core's INI block
// grammar ($SKILL ... $SKILL_ADD and $ROUTINE ... $ROUTINE_ADD in skills,
// $PHASE ... $ADD_PHASE in phases); owner is the registering component's
// canonical ID. Skill and phase names are namespaced as <OWNER>.<NAME> unless
// a block declares $LEGACY_NAME; routine names always are.
struct Registration {
    std::wstring owner;
    std::string skills;
    std::string phases;
};
// A non-fatal build outcome. Failures are skipped sources, refused native-row
// edits, dropped $HELPS_PHASE links and owner-ledger recovery; the rest are
// informational (superseded blocks, absent native rows, state migration).
struct Notice {
    std::wstring source;
    std::size_t line{};
    std::string reason;
    bool failure{};
};
struct BuildReport {
    std::vector<Notice> notices;
    // Parallel to the registrations passed to Parse or Load.
    std::vector<bool> registrationApplied;
};

class Registry final {
public:
    std::uint64_t Generation() const noexcept { return generation_; }
    const std::vector<SkillType>& Skills() const noexcept { return skills_; }
    const std::vector<PhaseType>& Phases() const noexcept { return phases_; }
    const std::vector<Routine>& Routines() const noexcept { return routines_; }
    const SkillType* Skill(int id) const noexcept;
    const SkillType* Skill(std::string_view nameOrToken) const;
    const PhaseType* Phase(int id) const noexcept;
    const PhaseType* Phase(std::string_view nameOrToken) const;
    const Routine* RoutineByName(std::string_view name) const;
    // EVERY ledger entry of the custom vehicle categories, sorted by ordinal.
    const std::vector<VehicleCategory>& Categories() const noexcept { return categories_; }
private:
    friend struct RegistryBuilder;
    std::uint64_t generation_{};
    std::vector<SkillType> skills_;
    std::vector<PhaseType> phases_;
    std::vector<Routine> routines_;
    std::vector<VehicleCategory> categories_;
};

// The 23 native skills; construction fields per plan Appendix A.1.
const std::vector<SkillType>& NativeSkills();
// Native kinds 0..19 (19 = 0x13, internal); plan Appendix A.2.
const std::vector<PhaseType>& NativePhases();
[[nodiscard]] bool IsRailMachine(Machine) noexcept;
// The $MACHINE word ("TRACK_LAYER"), empty for an invalid value.
[[nodiscard]] std::string_view MachineName(Machine) noexcept;
// Lowercase snake case component ID.
[[nodiscard]] bool ValidOwner(std::wstring_view owner) noexcept;

// Files Core writes when missing (plan 3.1): comment-only templates for the
// custom files, every native row with all fields for the native files.
std::string DefaultSkillConfiguration();    // vehicle_skills.ini
std::string DefaultPhaseConfiguration();    // construction_phases.ini
std::string DefaultRoutineConfiguration();  // construction_routines.ini
std::string NativeSkillConfiguration();     // native_vehicle_skills.ini
std::string NativePhaseConfiguration();     // native_construction_phases.ini

// Core's own texts for one build. A native text that is nullopt means its
// file is absent: the compiled defaults apply unchanged.
struct CoreTexts {
    std::optional<std::string_view> nativeSkills;
    std::optional<std::string_view> nativePhases;
    std::string_view routines;
    std::string_view skills;
    std::string_view phases;
};

// Strict parsing: every source must apply. Order: compiled natives, routines,
// native skills, native phases, each registration, Core's custom skills and
// phases, then the $HELPS_PHASE links. Identity allocation is transactional;
// ids and result change only on success. Refused native-row edits, dropped
// links and superseded Core blocks are reported in the optional report.
bool Parse(std::string_view skills, std::string_view phases, PersistentIds& ids,
    std::uint64_t generation, std::shared_ptr<const Registry>& result,
    Diagnostic& error);
bool Parse(std::span<const Registration> registrations, std::string_view skills,
    std::string_view phases, PersistentIds& ids, std::uint64_t generation,
    std::shared_ptr<const Registry>& result, Diagnostic& error,
    BuildReport* report = nullptr);
bool Parse(std::span<const Registration> registrations, const CoreTexts& texts,
    PersistentIds& ids, std::uint64_t generation,
    std::shared_ptr<const Registry>& result, Diagnostic& error,
    BuildReport* report = nullptr);
// Builds in the order of Parse from configRoot's five files (missing ones
// are written: templates, and the native files from the compiled defaults).
// Every source applies transactionally; a failing source is skipped and
// reported. Load itself fails only for an unreadable or corrupt number ledger
// or a failed file write, and then publishes nothing.
bool Load(const std::filesystem::path& configRoot,
    const std::filesystem::path& stateRoot,
    const std::filesystem::path& legacyConfigRoot, std::uint64_t generation,
    std::shared_ptr<const Registry>& result, Diagnostic& error);
bool Load(const std::filesystem::path& configRoot,
    const std::filesystem::path& stateRoot,
    const std::filesystem::path& legacyConfigRoot, std::uint64_t generation,
    std::span<const Registration> registrations,
    std::shared_ptr<const Registry>& result, Diagnostic& error,
    BuildReport* report = nullptr);

// Publication is explicit and intended only at a world-generation boundary.
// Main thread only (parsers, the public API, logging); never from a detour.
std::shared_ptr<const Registry> Snapshot() noexcept;
void Publish(std::shared_ptr<const Registry>) noexcept;
void Invalidate() noexcept;

} // namespace world_overhaul::core::construction
