#include "construction_registry.h"

#include <Windows.h>

#include <algorithm>
#include <array>
#include <atomic>
#include <charconv>
#include <cmath>
#include <functional>
#include <limits>
#include <map>
#include <set>
#include <sstream>
#include <stdexcept>

namespace world_overhaul::core::construction {
namespace {
std::atomic<std::shared_ptr<const Registry>> current;
// The ledger code (names, numbers, the state files' reading and atomic
// writing) is shared with the component building types (persistent_ledger.h).
using ledger::Canonical;
using ledger::Identifier;
using ledger::LedgerName;
using Failure = ledger::Failure;
// A failure attributed to one registration or Core INI source.
struct SourceFailure { std::wstring source; std::size_t line; std::string reason; };
void Require(bool value, std::size_t line, std::string reason) {
    if (!value) throw Failure{line, std::move(reason)};
}

std::string Name(std::string_view text) {
    auto value = Canonical(text);
    if (!value.empty() && value.front() == '$') value.erase(0, 1);
    if (value.starts_with("SKILL_")) value.erase(0, 6);
    // Explicit aliases in the original authoring template.
    if (value == "CONSTRUCTION_GRAVEL_MINING" || value == "GRAVELMINING") value = "GRAVEL_MINING";
    if (value == "WOODCARRING") value = "WOOD_CARRYING";
    if (value == "PERSONAL") value = "PERSONAL_CAR";
    return value;
}
std::string Narrow(std::wstring_view text) {
    std::string value;
    for (const auto c : text) value += c < 128 ? static_cast<char>(c) : '?';
    return value;
}
std::string OwnerPrefix(std::wstring_view owner) { return Canonical(Narrow(owner)); }
std::wstring OwnerId(std::string_view text) {
    std::wstring value;
    for (const auto c : text) value += static_cast<wchar_t>(c >= 'A' && c <= 'Z' ? c - 'A' + 'a' : c);
    return value;
}

// ---- Line reader -------------------------------------------------------------
struct Line { std::size_t number; std::vector<std::string> words; };
std::vector<Line> Lines(std::string_view source) {
    if (source.starts_with("\xEF\xBB\xBF")) source.remove_prefix(3);
    std::istringstream input{std::string(source)};
    std::vector<Line> result;
    std::string line;
    std::size_t number{};
    while (std::getline(input, line)) {
        ++number;
        const auto start = line.find_first_not_of(" \t\r");
        if (start == std::string::npos || line[start] == '#') continue;
        std::istringstream fields(line);
        Line parsed{number, {}};
        std::string word;
        fields >> word;
        parsed.words.push_back(Canonical(word));
        if (parsed.words.front() == "$NAME_STR" || parsed.words.front() == "$CATEGORY_STR") {
            const auto field = parsed.words.front().substr(1);
            std::string value;
            std::getline(fields, value);
            const auto first = value.find_first_not_of(" \t\r");
            const auto last = value.find_last_not_of(" \t\r");
            Require(first != std::string::npos && last > first &&
                value[first] == '"' && value[last] == '"', number,
                field + " requires one quoted label");
            value = value.substr(first + 1, last - first - 1);
            Require(value.find_first_not_of(" \t\r") != std::string::npos &&
                value.find('"') == std::string::npos && value.find('\0') == std::string::npos,
                number, field + " must be a nonempty quoted label without embedded quotes or NUL");
            parsed.words.push_back(std::move(value));
        } else while (fields >> word) parsed.words.push_back(Canonical(word));
        result.push_back(std::move(parsed));
    }
    return result;
}

// A block: opener line ($SKILL <NAME>), field lines, closer line.
struct Block {
    std::string opener;
    std::string name;
    std::size_t start{};
    std::size_t end{};
    std::vector<const Line*> fields;
};
struct BlockGrammar { std::string_view opener, closer; };
constexpr BlockGrammar SkillBlock{"$SKILL", "$SKILL_ADD"};
constexpr BlockGrammar PhaseBlock{"$PHASE", "$ADD_PHASE"};
constexpr BlockGrammar RoutineBlock{"$ROUTINE", "$ROUTINE_ADD"};
// Splits a text into blocks of the given kinds. Every line belongs to a
// block; nesting, a stray closer and an unterminated block are refused.
// The blocks point into `lines`.
std::vector<Block> Blocks(const std::vector<Line>& lines, std::span<const BlockGrammar> grammar) {
    std::vector<Block> blocks;
    const BlockGrammar* open{};
    for (const auto& line : lines) {
        const auto& word = line.words.front();
        const auto opener = std::find_if(grammar.begin(), grammar.end(),
            [&](const BlockGrammar& g) { return g.opener == word; });
        const auto closer = std::find_if(grammar.begin(), grammar.end(),
            [&](const BlockGrammar& g) { return g.closer == word; });
        if (open) {
            if (word == open->closer) {
                Require(line.words.size() == 1, line.number, word + " takes no value");
                blocks.back().end = line.number;
                open = nullptr;
                continue;
            }
            Require(opener == grammar.end() && closer == grammar.end(), line.number,
                "expected " + std::string(open->closer) + " before " + word);
            blocks.back().fields.push_back(&line);
        } else {
            Require(opener != grammar.end(), line.number, word + " is not valid outside a block here");
            Require(line.words.size() == 2, line.number, "expected one name after " + word);
            open = &*opener;
            blocks.push_back({word, line.words[1], line.number, 0, {}});
        }
    }
    Require(!open, blocks.empty() ? 0 : blocks.back().start, "unterminated block");
    return blocks;
}
// A block's field lines by token: singletons at most once, repeatables in
// order, anything else refuses the block (and with it the source).
struct Fields {
    std::map<std::string, const Line*, std::less<>> single;
    std::map<std::string, std::vector<const Line*>, std::less<>> repeated;
    const Line* Single(std::string_view token) const {
        const auto found = single.find(token);
        return found == single.end() ? nullptr : found->second;
    }
    std::span<const Line* const> Repeated(std::string_view token) const {
        const auto found = repeated.find(token);
        return found == repeated.end() ? std::span<const Line* const>{} : std::span<const Line* const>(found->second);
    }
};
// Martijn, 2026-11-10: $COPY_SKILL (skills) and $PHASE_LIKE (phases) replace $NATIVE_BEHAVIOR.
// The old word is still read, as the old spelling of the block's new token (existing user and
// Workshop files carry it); the new and the old word in one block are the same field given twice.
constexpr std::string_view LegacyNativeBehavior = "$NATIVE_BEHAVIOR";
Fields Collect(const Block& block, std::span<const std::string_view> singletons,
    std::span<const std::string_view> repeatables, std::string_view kind, std::string_view legacyFor = {}) {
    Fields fields;
    for (const auto* line : block.fields) {
        const bool legacy = !legacyFor.empty() && line->words.front() == LegacyNativeBehavior;
        const std::string token = legacy ? std::string(legacyFor) : std::string(line->words.front());
        if (std::find(singletons.begin(), singletons.end(), token) != singletons.end()) {
            const auto [slot, inserted] = fields.single.emplace(token, line);
            if (!inserted) {
                const bool oldSpelling = legacy || slot->second->words.front() == LegacyNativeBehavior;
                Require(false, line->number, "repeated " + std::string(kind) + " field " + token +
                    (oldSpelling ? " ($NATIVE_BEHAVIOR is its old spelling)" : ""));
            }
        } else if (std::find(repeatables.begin(), repeatables.end(), token) != repeatables.end()) {
            fields.repeated[token].push_back(line);
        } else Require(false, line->number, "unknown " + std::string(kind) + " field " + token);
    }
    return fields;
}
void Arity(const Line& line, std::size_t words) {
    Require(line.words.size() == words, line.number, line.words.front() + " expects " +
        std::to_string(words - 1) + (words == 2 ? " value" : " values"));
}

// ---- Values ------------------------------------------------------------------
int Integer(std::string_view text, std::size_t line) {
    int value{};
    const auto [end, code] = std::from_chars(text.data(), text.data() + text.size(), value);
    Require(code == std::errc{} && end == text.data() + text.size() && value >= 0,
        line, "invalid nonnegative ID");
    return value;
}
std::optional<float> Float(std::string_view text) noexcept {
    float value{};
    const auto [end, code] = std::from_chars(text.data(), text.data() + text.size(), value);
    if (code != std::errc{} || end != text.data() + text.size() || !std::isfinite(value)) return std::nullopt;
    return value;
}
float Finite(std::string_view text, std::size_t line, std::string_view what) {
    const auto value = Float(text);
    Require(value.has_value(), line, std::string(what) + " must be a finite number");
    return *value;
}
float Multiplier(std::string_view text, std::size_t line) {
    const auto value = Float(text);
    Require(value && *value > 0, line, "skill multiplier must be finite and positive");
    return *value;
}
int SlotCount(std::string_view text, std::size_t line, std::string_view what) {
    int value{};
    const auto [end, code] = std::from_chars(text.data(), text.data() + text.size(), value);
    Require(code == std::errc{} && end == text.data() + text.size() && value >= 0 &&
        value <= MaxMachineSlots, line, std::string(what) + " must be 0 to 8");
    return value;
}
// Shortest text that reads back as the same float.
std::string FormatFloat(float value) {
    char buffer[64];
    const auto [end, code] = std::to_chars(buffer, buffer + sizeof(buffer), value);
    return code == std::errc{} ? std::string(buffer, end) : std::string("0");
}
std::string ScriptToken(std::string value) {
    if (!value.starts_with('$')) value.insert(value.begin(), '$');
    return value;
}

template <typename T> struct Word { T value; std::string_view text; };
template <typename T, std::size_t N>
std::optional<T> FromWord(const std::array<Word<T>, N>& words, std::string_view text) noexcept {
    for (const auto& word : words) if (word.text == text) return word.value;
    return std::nullopt;
}
template <typename T, std::size_t N>
std::string_view ToWord(const std::array<Word<T>, N>& words, T value) noexcept {
    for (const auto& word : words) if (word.value == value) return word.text;
    return {};
}
constexpr std::array<Word<Machine>, 10> MachineWords{{
    {Machine::None, "NONE"}, {Machine::Excavator, "EXCAVATOR"}, {Machine::Bulldozer, "BULLDOZER"},
    {Machine::Crane, "CRANE"}, {Machine::Paver, "PAVER"}, {Machine::Roller, "ROLLER"},
    {Machine::RailCrane, "RAIL_CRANE"}, {Machine::RailCrane2, "RAIL_CRANE2"},
    {Machine::TrackLayer, "TRACK_LAYER"}, {Machine::Borer, "BORER"}}};
constexpr std::array<Word<std::uint8_t>, 3> OfficeWords{{
    {OfficeRoad, "ROAD"}, {OfficeRail, "RAIL"}, {OfficeDemolition, "DEMOLITION"}}};
constexpr std::array<Word<DispatchClass>, 6> DispatchWords{{
    {DispatchClass::Excavator, "EXCAVATOR"}, {DispatchClass::Earthmover, "EARTHMOVER"},
    {DispatchClass::Crane, "CRANE"}, {DispatchClass::Paver, "PAVER"},
    {DispatchClass::Roller, "ROLLER"}, {DispatchClass::Own, "OWN"}}};
constexpr std::array<Word<NativeRoutine>, 5> RoutineWords{{
    {NativeRoutine::None, "NONE"}, {NativeRoutine::Earthmover, "EARTHMOVER"},
    {NativeRoutine::Crane, "CRANE"}, {NativeRoutine::Paver, "PAVER"}, {NativeRoutine::Roller, "ROLLER"}}};
constexpr std::array<Word<RoutineSite>, 3> SiteWords{{
    {RoutineSite::Any, "ANY"}, {RoutineSite::Building, "BUILDING"},
    {RoutineSite::Infrastructure, "INFRASTRUCTURE"}}};
constexpr std::array<Word<Anchor>, 6> AnchorWords{{
    {Anchor::StationRecords, "STATION_RECORDS"}, {Anchor::GroundworkNodes, "GROUNDWORK_NODES"},
    {Anchor::SegmentProgress, "SEGMENT_PROGRESS"}, {Anchor::SegmentSpread, "SEGMENT_SPREAD"},
    {Anchor::BuildingPoints, "BUILDING_POINTS"}, {Anchor::BuildingCenter, "BUILDING_CENTER"}}};
constexpr std::array<Word<Heading>, 4> HeadingWords{{
    {Heading::Anchor, "ANCHOR"}, {Heading::Reverse, "REVERSE"},
    {Heading::ToCenter, "TO_CENTER"}, {Heading::Fixed, "FIXED"}}};
constexpr std::array<Word<Placer>, 2> PlacerWords{{
    {Placer::Surface, "SURFACE"}, {Placer::AlongSegment, "ALONG_SEGMENT"}}};
constexpr std::string_view TunnelingCondition = "TARGET_ALLOWS_RAIL_CRANE_TUNNELING";

// Native construction skills (Appendix A.1); every other native skill is not editable.
bool ConstructionSkill(int id) noexcept { return id == 3 || id == 19 || (id >= 21 && id <= 28); }
// Families a custom phase may take (plan 2.2): not groundworks (0) nor the internal kinds.
bool CustomFamily(int kind) noexcept { return kind >= 1 && kind <= 16 && kind != 7; }
// Rail machines need the parameter count of their native skill (plan 2.6).
unsigned RailParameters(Machine machine) noexcept {
    return machine == Machine::TrackLayer || machine == Machine::RailCrane2 ? 3u :
        machine == Machine::RailCrane ? 2u : 1u;
}

const SkillType* FindSkill(const std::vector<SkillType>& skills, std::string_view text) {
    const auto normalized = Name(text);
    for (const auto& skill : skills)
        if (skill.name == normalized || Name(skill.token) == normalized) return &skill;
    return nullptr;
}
const PhaseType* FindPhase(const std::vector<PhaseType>& phases, std::string_view text) {
    const auto normalized = Canonical(text);
    for (const auto& phase : phases)
        if (phase.name == normalized || phase.token == normalized) return &phase;
    return nullptr;
}
// $COPY_SKILL and $PHASE_LIKE (the old $NATIVE_BEHAVIOR) name one of the game's own skills or
// phases: by name, by token, or by its number (Martijn, 2026-11-08).
template <typename Entry>
const Entry* NativeNumber(const std::vector<Entry>& natives, std::string_view text) {
    int value{};
    const auto [end, code] = std::from_chars(text.data(), text.data() + text.size(), value);
    if (code != std::errc{} || end != text.data() + text.size()) return nullptr;
    for (const auto& entry : natives)
        if (entry.id == value) return &entry;
    return nullptr;
}
const SkillType* NativeSkillBehavior(std::string_view text) {
    const auto* found = FindSkill(NativeSkills(), text);
    return found ? found : NativeNumber(NativeSkills(), text);
}
const PhaseType* NativePhaseBehavior(std::string_view text) {
    const auto* found = FindPhase(NativePhases(), text);
    return found ? found : NativeNumber(NativePhases(), text);
}
// Registration-provided entries supersede Core INI blocks of the same name.
bool Registered(const std::wstring& owner, bool native) {
    return !native && owner != CoreOwner;
}
std::wstring DecodeLabel(const std::string& text, std::size_t line, std::string_view field = "NAME_STR") {
    Require(text.size() <= static_cast<std::size_t>(std::numeric_limits<int>::max()),
        line, std::string(field) + " is too long");
    const auto size = static_cast<int>(text.size());
    const auto count = MultiByteToWideChar(CP_UTF8, MB_ERR_INVALID_CHARS, text.data(), size, nullptr, 0);
    Require(count > 0, line, std::string(field) + " must contain valid UTF-8");
    std::wstring value(static_cast<std::size_t>(count), L'\0');
    Require(MultiByteToWideChar(CP_UTF8, MB_ERR_INVALID_CHARS, text.data(), size, value.data(), count) == count,
        line, "cannot decode " + std::string(field));
    return value;
}
// Same rules regardless of order.
bool SameRules(const std::vector<SkillRule>& left, const std::vector<SkillRule>& right) {
    return left.size() == right.size() && std::all_of(left.begin(), left.end(), [&](const SkillRule& rule) {
        return std::find(right.begin(), right.end(), rule) != right.end();
    });
}
std::string Read(const std::filesystem::path& file) { return ledger::ReadFile(file); }
void WriteAtomic(const std::filesystem::path& file, std::string_view text) { ledger::WriteFileAtomic(file, text); }

// Martijn, 2026-11-10: custom vehicle purchase categories. A word (already upper case) that
// matches a native category name case-insensitively is that native category.
const NativeVehicleCategory* NativeCategory(std::string_view word) noexcept {
    for (const auto& native : NativeVehicleCategories())
        if (Canonical(native.name) == word) return &native;
    return nullptr;
}
// Native names with native semantics that a skill must never join: road depots refuse
// trainbox (1403E2900:174-185), the rest are rail, tram, metro and horse vehicles.
bool NativeSemanticsCategory(std::string_view name) noexcept {
    return name == "trainbox" || name == "metro" || name == "tram" || name == "horse" ||
        name == "motorvagon" || name == "trainset" || name == "trackbuilder" ||
        name.starts_with("locomotive_") || name.starts_with("vagon_");
}
// The placeholder prefix the catalogue gives unused ledger slots.
constexpr std::string_view ReservedCategoryPrefix = "RESERVED_VEHICLE_CATEGORY_";
// A ledger or $CATEGORY custom name: canonical upper case.
bool CustomCategoryName(std::string_view name) noexcept {
    return Identifier(name) && name.size() <= MaxCategoryNameBytes && !name.starts_with(ReservedCategoryPrefix) &&
        NativeCategory(name) == nullptr;
}

// Plan 2.6: a definition that breaks one of these is refused.
void ValidateSkill(const SkillType& skill, std::size_t line) {
    Require(skill.parameters >= 1 && skill.parameters <= 3, line, "PARAMETERS must be 1 to 3");
    Require(std::isfinite(skill.defaultC), line, "DEFAULT_C must be a finite number");
    Require(skill.dispatch.size() <= MaxDispatchEntries, line, "a skill has at most 4 DISPATCH entries");
    for (std::size_t i = 0; i < skill.dispatch.size(); ++i) {
        const auto& entry = skill.dispatch[i];
        for (std::size_t j = i + 1; j < skill.dispatch.size(); ++j)
            Require(skill.dispatch[j].cls != entry.cls, line, "repeated DISPATCH class");
        Require(entry.cls != DispatchClass::Crane || skill.machine == Machine::Crane, line,
            "a CRANE dispatch entry needs MACHINE CRANE");
        Require(std::isfinite(entry.rate) && entry.rate > 0 && std::isfinite(entry.minimum) &&
            entry.minimum >= 0, line, "invalid DISPATCH rate or minimum");
    }
    if (IsRailMachine(skill.machine)) {
        Require(skill.dispatch.empty(), line, "a rail machine takes no DISPATCH entry");
        Require(skill.pose.native == NativeRoutine::None && skill.pose.routine < 0, line,
            "a rail machine takes no POSE");
        Require(skill.parameters >= RailParameters(skill.machine), line,
            "MACHINE " + std::string(MachineName(skill.machine)) + " needs " +
            std::to_string(RailParameters(skill.machine)) + " PARAMETERS");
    }
}
}  // namespace

bool IsRailMachine(Machine machine) noexcept {
    return machine == Machine::RailCrane || machine == Machine::RailCrane2 ||
        machine == Machine::TrackLayer || machine == Machine::Borer;
}
std::string_view MachineName(Machine machine) noexcept { return ToWord(MachineWords, machine); }

// 1403E69F0 InitializeVehiclePurchaseCategories, id order (analysis/vehicles/VEHICLE_GUI_CATEGORY_SYSTEM.md,
// "Native catalogue, in ID order"). The spellings are the game's own, misspellings included.
std::span<const NativeVehicleCategory> NativeVehicleCategories() noexcept {
    static constexpr NativeVehicleCategory values[] = {
        {"bus", 0x776}, {"vagon_cargo", 0x790}, {"vagon_pasanger", 0x791}, {"locomotive_diesel", 0x78E},
        {"locomotive_eletric", 0x78F}, {"covered", 0x6F4}, {"open", 0x6F5}, {"dumper", 0x6F6},
        {"oiltank", 0x6F7}, {"cementtank", 0xBEA}, {"refrigeration", 0x6F9}, {"tram", 0x777},
        {"trainset", 0x778}, {"harvesting", 0x779}, {"seeding", 0x77A}, {"exvacator", 0x77B},
        {"bulldozer", 0x77C}, {"paver", 0x77D}, {"roller", 0x77E}, {"wood", 0x77F},
        {"roadcrane", 0x780}, {"towercrane", 0x781}, {"livestock", 0x6FC}, {"mixer", 0x6FD},
        {"trackbuilder", 0x782}, {"firetruck", 0x783}, {"personal", 0x792}, {"fireladder", 0x784},
        {"ambulance", 0x785}, {"motorvagon", 0x786}, {"trolleybus", 0x76B}, {"cabins_cargo", 0xB0C},
        {"cabins_passanger", 0xB08}, {"ships_cargo", 0x7C4}, {"ships_passanger", 0x7C3}, {"forklifts", 0x87A},
        {"snowplows", 0x6F3}, {"airpassenger", 0xBDB}, {"aircargo", 0xBDC}, {"helipassenger", 0xBE6},
        {"helicargo", 0xBE7}, {"police", 0xBF4}, {"policebus", 0xBE8}, {"containers", 0x888},
        {"water", 0xC13}, {"sewage", 0xC14}, {"waste", 0xC12}, {"trainbox", 0xBFE},
        {"metro", 0xC00}, {"locomotive_steam", 0x793}, {"horse", 0x79D}};
    static_assert(std::size(values) == 51);
    return values;
}

bool ValidOwner(std::wstring_view owner) noexcept {
    return !owner.empty() && owner.size() <= 64 && std::all_of(owner.begin(), owner.end(), [](wchar_t c) {
        return (c >= L'a' && c <= L'z') || (c >= L'0' && c <= L'9') || c == L'_';
    });
}

// Appendix A.1. Offices: census table 1c (ROAD {3,0x15,0x16,0x1C,0x17,0x18,0x19}
// for both construction office subtypes, RAIL {0x16,0x1C,0x1A,0x15,3,0x1B},
// DEMOLITION {3,0x16,0x1C}). Dispatch: 140155290 / 140151570 / 140153380
// (census table 1a: skill 3 is category 1 and category 2 tested as 0x17 at
// rate 0.6, threshold 1.0 at 1401515E4). Pose: 140668CA0 (census table 1d).
const std::vector<SkillType>& NativeSkills() {
    static const std::vector<SkillType> values = [] {
        std::vector<SkillType> result;
        const auto add = [&](int id, const char* name, const char* token, unsigned parameters = 1, float c = 0,
                             Machine machine = Machine::None, std::uint8_t offices = 0,
                             std::vector<DispatchEntry> dispatch = {}, NativeRoutine pose = NativeRoutine::None) {
            SkillType skill;
            skill.id = id; skill.name = name; skill.token = token;
            skill.parameters = parameters; skill.defaultC = c;
            skill.machine = machine; skill.offices = offices; skill.dispatch = std::move(dispatch);
            skill.pose.native = pose; skill.native = true;
            result.push_back(std::move(skill));
        };
        constexpr auto road = static_cast<std::uint8_t>(OfficeRoad);
        constexpr auto rail = static_cast<std::uint8_t>(OfficeRail);
        constexpr auto roadRail = static_cast<std::uint8_t>(OfficeRoad | OfficeRail);
        constexpr auto all = static_cast<std::uint8_t>(OfficeRoad | OfficeRail | OfficeDemolition);
        add(0, "HARVESTING", "$SKILL_HARVESTING");
        add(1, "SEEDING", "$SKILL_SEEDING");
        add(2, "WOOD_CARRYING", "$SKILL_WOODCARRING");
        add(3, "GRAVEL_MINING", "$SKILL_GRAVELMINING", 1, 0, Machine::Excavator, all,
            {{DispatchClass::Excavator, -1, 1.f, 1.f}, {DispatchClass::Earthmover, 23, 0.6f, 1.f}},
            NativeRoutine::Earthmover);
        add(19, "CONSTRUCTION_GROUNDWORKS", "$SKILL_CONSTRUCTION_GROUNDWORKS");
        add(21, "CONSTRUCTION_CRANE", "$SKILL_CONSTRUCTION_CRANE", 1, 0, Machine::Crane, roadRail,
            {{DispatchClass::Crane, -1, 1.f, 1.f}}, NativeRoutine::Crane);
        add(22, "CONSTRUCTION_RAIL_CRANE", "$SKILL_CONSTRUCTION_RAIL_CRANE", 2, 1, Machine::RailCrane, all);
        add(23, "CONSTRUCTION_BULLDOZER", "$SKILL_CONSTRUCTION_BULLDOZER", 1, 0, Machine::Bulldozer, road,
            {{DispatchClass::Earthmover, -1, 1.f, 1.f}}, NativeRoutine::Earthmover);
        add(24, "CONSTRUCTION_ASPHALT_LAYING", "$SKILL_CONSTRUCTION_ASPHALT_LAYING", 1, 0, Machine::Paver, road,
            {{DispatchClass::Paver, -1, 1.f, 1.f}}, NativeRoutine::Paver);
        add(25, "CONSTRUCTION_ROLLING", "$SKILL_CONSTRUCTION_ROLLING", 1, 0, Machine::Roller, road,
            {{DispatchClass::Roller, -1, 1.f, 1.f}}, NativeRoutine::Roller);
        add(26, "CONSTRUCTION_RAIL_TRACK_LAYER", "$SKILL_CONSTRUCTION_RAIL_TRACK_LAYER", 3, 0,
            Machine::TrackLayer, rail);
        add(27, "CONSTRUCTION_RAIL_TUNNEL_BORING", "$SKILL_CONSTRUCTION_RAIL_TUNNEL_BORING", 1, 0,
            Machine::Borer, rail);
        add(28, "CONSTRUCTION_RAIL_CRANE2", "$SKILL_CONSTRUCTION_RAIL_CRANE2", 3, 0, Machine::RailCrane2, all);
        add(30, "AMBULANCE", "$SKILL_AMBULANCE");
        add(31, "FIRETRUCK", "$SKILL_FIRETRUCK");
        add(32, "FIRELADDER", "$SKILL_FIRELADDER");
        add(33, "PERSONAL_CAR", "$SKILL_PERSONAL");
        add(34, "FORKLIFT", "$SKILL_FORKLIFT");
        add(35, "SNOWPLOW", "$SKILL_SNOWPLOW");
        add(36, "POLICECAR", "$SKILL_POLICECAR");
        add(37, "POLICEBUS", "$SKILL_POLICEBUS");
        add(38, "WASTE_CONTAINER_BIG", "$SKILL_WASTE_CONTAINER_BIG");
        add(39, "WASTE_CONTAINER_SMALL", "$SKILL_WASTE_CONTAINER_SMALL");
        return result;
    }();
    return values;
}

// Appendix A.2. Matrix: 14010C2B0 as Core's previous NativePhases(); slots:
// 1402D8480 sets 1 for kinds {0,1,2,3,6,8,9,11,12,13,14,16} (census table 2,
// correction 16); labels: 14010C200 (research 14010C200.c; 0x5A7 unused,
// 11 -> 0x5AE and 14 -> 0x5AB). Kind 19 (0x13) is the second internal
// maintenance kind (1401A7D50): no rules, no label, no slots.
const std::vector<PhaseType>& NativePhases() {
    static const std::vector<PhaseType> values = [] {
        constexpr const char* names[] = {"GROUNDWORKS", "BRICKS_LAYING", "PANELS_LAYING", "SKELETON_CASTING",
            "ROOFTOP_BUILDING", "INTERIOR_WORKS", "GRAVEL_LAYING", "INTERNAL_PHASE_7", "ASPHALT_LAYING",
            "ASPHALT_ROLLING", "RAILWAY_LAYING", "BOARDS_LAYING", "TUNNELING", "BRIDGE_BUILDING",
            "STEEL_LAYING", "UNKNOWN_TOKEN_FALLBACK", "WIRE_LAYING", "UNMAPPED_PHASE_17", "INTERNAL_PHASE_18",
            "INTERNAL_PHASE_19"};
        constexpr int labels[] = {0x5A0, 0x5A1, 0x5A2, 0x5A3, 0x5A4, 0x5A5, 0x5A6, 0, 0x5A8, 0x5A9,
            0x5AA, 0x5AE, 0x5AC, 0x5AD, 0x5AB, 0, 0x5AF, 0, 0, 0};
        constexpr bool slotted[] = {true, true, true, true, false, false, true, false, true, true,
            false, true, true, true, true, false, true, false, false, false};
        std::vector<PhaseType> result;
        for (int id = 0; id < 20; ++id) {
            PhaseType phase;
            phase.id = id;
            phase.name = names[id];
            phase.token = "SOVIET_CONSTRUCTION_" + std::string(names[id]);
            if (id == 7) phase.token = "INTERNAL_CONSTRUCTION_PHASE_7";
            if (id == 15) phase.token = "INTERNAL_UNKNOWN_TOKEN_FALLBACK";
            if (id == 17) phase.token = "INTERNAL_UNMAPPED_CONSTRUCTION_PHASE_17";
            if (id == 18) phase.token = "INTERNAL_CONSTRUCTION_PHASE_18";
            if (id == 19) phase.token = "INTERNAL_CONSTRUCTION_PHASE_19";
            phase.family = id;
            phase.machineSlots = slotted[id] ? 1 : 0;
            phase.buildingMachineSlots = AuthoredSlots;
            phase.native = true;
            phase.nativeLabel = labels[id];
            result.push_back(std::move(phase));
        }
        auto rule = [&](int phase, int skill, float multiplier = 1,
                        Condition condition = Condition::Always) {
            result[static_cast<std::size_t>(phase)].skills.push_back({skill, multiplier, condition});
        };
        for (int phase : {0, 7, 12}) rule(phase, 3);
        rule(6, 3, 0.6f);
        for (int phase : {1, 2, 3, 4, 11, 13, 14, 16, 18}) rule(phase, 21);
        for (int skill : {22, 28}) {
            for (int phase : {1, 2, 3, 4, 7, 10, 13, 14, 16}) rule(phase, skill);
            rule(12, skill, 1, Condition::TargetAllowsRailCraneTunneling);
        }
        rule(10, 26); rule(12, 27); rule(6, 23); rule(8, 24); rule(9, 25);
        return result;
    }();
    return values;
}

const SkillType* Registry::Skill(int id) const noexcept {
    for (const auto& value : skills_) if (value.id == id) return &value;
    return nullptr;
}
const SkillType* Registry::Skill(std::string_view text) const { return FindSkill(skills_, text); }
const PhaseType* Registry::Phase(int id) const noexcept {
    for (const auto& value : phases_) if (value.id == id) return &value;
    return nullptr;
}
const PhaseType* Registry::Phase(std::string_view text) const { return FindPhase(phases_, text); }
const Routine* Registry::RoutineByName(std::string_view text) const {
    const auto normalized = Canonical(text);
    for (const auto& routine : routines_) if (routine.name == normalized) return &routine;
    return nullptr;
}

// ---- Default files -------------------------------------------------------------
std::string DefaultSkillConfiguration() {
    return "# Extra vehicle skills only. The game's own skills are in native_vehicle_skills.ini,\n"
        "# and component skills (such as the narrow gauge track layer) are registered by\n"
        "# their component. Read at every map load. Numbers are kept in\n"
        "# state/core/vehicle_skills.state across reorder or removal. Work routines for\n"
        "# $POSE are in construction_routines.ini. Words are not case sensitive; # starts a\n"
        "# comment line. A field is allowed once per block, except $OFFICE, $DISPATCH and\n"
        "# $HELPS_PHASE. A block that breaks a rule below skips this whole file (logged).\n"
        "# $NATIVE_BEHAVIOR is still read as the old spelling of $COPY_SKILL.\n"
        "#\n"
        "# $SKILL <NAME>                 (A-Z, 0-9, _; not a game skill's name)\n"
        "# $NAME SKILL_<TOKEN>           (required: the vehicle INI token $SKILL_<TOKEN>)\n"
        "# $COPY_SKILL <SKILL>           (optional: copies every field of that game skill, by\n"
        "#                                name, token or number, but not its phase links; the\n"
        "#                                tokens below override single fields wherever they\n"
        "#                                stand. Without it: MACHINE NONE, DISPATCH OWN\n"
        "#                                (unless it is a rail machine), no office, no\n"
        "#                                pose, 1 parameter)\n"
        "# $PARAMETERS <1..3>            (optional, default 1: floats after the vehicle token)\n"
        "# $DEFAULT_C <NUMBER>           (optional, default 0: parameter C when the token carries\n"
        "#                                fewer than 3 floats)\n"
        "# $MACHINE <MACHINE>            (optional, default NONE; EXCAVATOR, BULLDOZER, CRANE,\n"
        "#                                PAVER, ROLLER, RAIL_CRANE, RAIL_CRANE2, TRACK_LAYER,\n"
        "#                                BORER). The one identity the game's \"is this the ...\"\n"
        "#                                tests ask. A rail machine (the last four) needs\n"
        "#                                PARAMETERS 3 (TRACK_LAYER, RAIL_CRANE2) or 2 (RAIL_CRANE),\n"
        "#                                takes no DISPATCH and no POSE, and must be the\n"
        "#                                vehicle's first skill.\n"
        "# $OFFICE <ROAD|RAIL|DEMOLITION|NONE>                     (optional, repeatable: the\n"
        "#                                offices that admit and buy the vehicle)\n"
        "# $DISPATCH <CLASS> [<SKILL>|SELF [<RATE> [<MINIMUM>]]]   (optional, repeatable, at\n"
        "#                                most 4, one per class; class EXCAVATOR, EARTHMOVER,\n"
        "#                                CRANE, PAVER, ROLLER, OWN, or NONE for no entry.\n"
        "#                                Default OWN SELF 1 0, unless the skill is a rail\n"
        "#                                machine (then none). SKILL is the skill whose phase\n"
        "#                                multiplier is tested, RATE (above 0) scales the work\n"
        "#                                rate, MINIMUM (at least 0; 0 = any non-zero) is the\n"
        "#                                multiplier needed. Native classes default to rate 1,\n"
        "#                                minimum 1. CRANE needs MACHINE CRANE.)\n"
        "# $POSE <NONE|EARTHMOVER|CRANE|PAVER|ROLLER|<ROUTINE>>   (optional, default NONE: the\n"
        "#                                work routine of a resident machine)\n"
        "# $CATEGORY <NAME>              (optional: the purchase category the skill's vehicles are\n"
        "#                                listed under in the buy lists, road vehicle types 1 and\n"
        "#                                2 only. A game category's internal name (exvacator,\n"
        "#                                bulldozer, roadcrane, towercrane, paver, roller, open,\n"
        "#                                ...) joins that category, any other name (A-Z, 0-9, _,\n"
        "#                                up to 63 bytes) creates a custom one; case does not\n"
        "#                                matter and names are global, not namespaced. Refused:\n"
        "#                                a rail machine skill, and the game's trainbox, metro,\n"
        "#                                tram, horse, motorvagon, trainset, trackbuilder,\n"
        "#                                locomotive_* and vagon_* categories. Game skills\n"
        "#                                (native_vehicle_skills.ini) keep their categories.\n"
        "#                                A custom category keeps its number in\n"
        "#                                state/core/vehicle_categories.state)\n"
        "# $CATEGORY_STR \"Label\"         (optional, only with a custom $CATEGORY: the label the\n"
        "#                                game shows; UTF-8, default = the name. All skills that\n"
        "#                                name the category must give the same label or none)\n"
        "# $HELPS_PHASE <PHASE> <MULTIPLIER>                       (optional, repeatable: the\n"
        "#                                phase accepts this skill at that multiplier, above 0;\n"
        "#                                an unknown phase or a duplicate rule drops the link\n"
        "#                                and keeps the skill)\n"
        "# $SKILL_ADD\n";
}
std::string DefaultPhaseConfiguration() {
    return "# Extra construction phases only. The game's own phases are in\n"
        "# native_construction_phases.ini, and component phases (such as narrow gauge track\n"
        "# laying) are registered by their component. Read at every map load. Numbers (from\n"
        "# 4096) are kept in state/core/construction_phases.state. Words are not case\n"
        "# sensitive; # starts a comment line. A field is allowed once per block, except\n"
        "# $SKILL and $SKILL_CONDITION. A block that breaks a rule below skips this whole file\n"
        "# (logged). $NATIVE_BEHAVIOR is still read as the old spelling of $PHASE_LIKE.\n"
        "#\n"
        "# $PHASE <NAME>                          (A-Z, 0-9, _; not a game phase's name)\n"
        "# $NAME <TOKEN>                          (required: the token building INIs use)\n"
        "# $NAME_STR \"Label\"                     (optional: the label the game shows; UTF-8,\n"
        "#                                         no quotes inside)\n"
        "# $PHASE_LIKE <PHASE>                    (optional family, default UNKNOWN_TOKEN_FALLBACK\n"
        "#                                         (15, generic); the game phase whose kind tests\n"
        "#                                         this phase passes, by name, token or number:\n"
        "#                                         1-6, 8-14, 15 or 16. Not 0, 7, 17, 18, 19)\n"
        "# $SKILL <SKILL> <MULTIPLIER>            (optional, repeatable, once per skill: the skill\n"
        "#                                         works this phase at that multiplier, above 0)\n"
        "# $SKILL_CONDITION <SKILL> TARGET_ALLOWS_RAIL_CRANE_TUNNELING   (optional: that skill's\n"
        "#                                         $SKILL rule holds only where the target allows\n"
        "#                                         rail crane tunneling)\n"
        "# $MACHINE_SLOTS <0..8>                  (optional, default 0: machines of an\n"
        "#                                         infrastructure site)\n"
        "# $BUILDING_MACHINE_SLOTS <AUTHORED|0..8> (optional, default AUTHORED: buildings keep the\n"
        "#                                         number of $COST_WORK_VEHICLE_STATION lines\n"
        "#                                         their INI has)\n"
        "# $ADD_PHASE\n";
}
std::string DefaultRoutineConfiguration() {
    return "# Custom construction work routines. A skill uses one with $POSE <NAME>. The game's\n"
        "# own routines EARTHMOVER, CRANE, PAVER and ROLLER are not data and cannot be\n"
        "# redefined here. Read at every map load. Words are not case sensitive; # starts a\n"
        "# comment line. A field is allowed once per block. A block that breaks a rule below\n"
        "# skips this whole file (logged). A routine of a component registration is named\n"
        "# <OWNER>.<NAME>; a bare name also resolves inside the component's own namespace.\n"
        "#\n"
        "# $ROUTINE <NAME>                        (A-Z, 0-9, _; unique; not a game routine's name)\n"
        "# $SITE <ANY|BUILDING|INFRASTRUCTURE>    (optional, default ANY: where it may run)\n"
        "# $ANCHOR <STATION_RECORDS|GROUNDWORK_NODES|SEGMENT_PROGRESS|SEGMENT_SPREAD|\n"
        "#          BUILDING_POINTS|BUILDING_CENTER>   (required: the position the machine\n"
        "#                                         works at; with no data on a site it falls\n"
        "#                                         back to the building centre, or the\n"
        "#                                         segment's start)\n"
        "# $OFFSET <ALONG> <LATERAL> <UP>         (optional, metres in the anchor's frame,\n"
        "#                                         default 0 0 0)\n"
        "# $RANK_SPACING <METRES>                 (optional, default 0: extra distance per\n"
        "#                                         machine ahead on the same site)\n"
        "# $HEADING <ANCHOR|REVERSE|TO_CENTER>, or $HEADING FIXED <RADIANS>  (optional, default\n"
        "#                                         ANCHOR; no effect with ALONG_SEGMENT)\n"
        "# $PLACE <SURFACE|ALONG_SEGMENT>         (optional, default SURFACE;\n"
        "#                                         ALONG_SEGMENT needs $SITE INFRASTRUCTURE)\n"
        "# $WORK_FRAMES <NATIVE|NONE>             (optional, default NATIVE: advance the working\n"
        "#                                         mesh frames while the site works)\n"
        "# $ROUTINE_ADD\n";
}
namespace {
constexpr std::string_view NativeSkillExtraEditable =
    kNativeInfrastructureFieldsEditable ? ", $MACHINE and $POSE" : "";
constexpr std::string_view NativePhaseExtraEditable = kNativeInfrastructureFieldsEditable ? ", $MACHINE_SLOTS" : "";
std::string NativeSkillNameOf(int id) {
    for (const auto& skill : NativeSkills()) if (skill.id == id) return skill.name;
    return std::to_string(id);
}
}  // namespace
std::string NativeSkillConfiguration() {
    std::ostringstream output;
    output << "# The game's own vehicle skills, every field spelled out. Core reads it at every\n"
        "# map load and writes it only when it is missing. A missing block or a missing\n"
        "# single field keeps the\n"
        "# compiled default; a present block is authoritative for its $OFFICE, $DISPATCH\n"
        "# and $HELPS_PHASE rows (a removed row is removed).\n"
        "# Editable on construction skills: $OFFICE, $DISPATCH, $HELPS_PHASE"
           << NativeSkillExtraEditable << ".\n"
        "# Never editable: $NAME, $PARAMETERS and $DEFAULT_C.\n";
    if constexpr (!kNativeInfrastructureFieldsEditable)
        output << "# $MACHINE and $POSE keep their compiled defaults.\n";
    for (const auto& skill : NativeSkills()) {
        output << '\n';
        if (!ConstructionSkill(skill.id)) output << "# Not a construction skill: not editable.\n";
        output << "$SKILL " << skill.name << '\n'
               << "$NAME " << skill.token.substr(1) << '\n'
               << "$PARAMETERS " << skill.parameters << '\n'
               << "$DEFAULT_C " << FormatFloat(skill.defaultC) << '\n'
               << "$MACHINE " << MachineName(skill.machine) << '\n';
        if (!skill.offices) output << "$OFFICE NONE\n";
        for (const auto& office : OfficeWords)
            if (skill.offices & office.value) output << "$OFFICE " << office.text << '\n';
        if (skill.dispatch.empty()) output << "$DISPATCH NONE\n";
        for (const auto& entry : skill.dispatch)
            output << "$DISPATCH " << ToWord(DispatchWords, entry.cls) << ' '
                   << (entry.testSkill < 0 ? std::string("SELF") : NativeSkillNameOf(entry.testSkill)) << ' '
                   << FormatFloat(entry.rate) << ' ' << FormatFloat(entry.minimum) << '\n';
        output << "$POSE " << ToWord(RoutineWords, skill.pose.native) << '\n'
               << "$SKILL_ADD\n";
    }
    return output.str();
}
std::string NativePhaseConfiguration() {
    std::ostringstream output;
    output << "# The game's own construction phases, every field spelled out. Core reads it at\n"
        "# every map load and writes it only when it is missing. A missing block or a\n"
        "# missing single field keeps the\n"
        "# compiled default; a present block is authoritative for its $SKILL rows (a removed\n"
        "# row is removed).\n"
        "# Editable: $SKILL, $SKILL_CONDITION, $BUILDING_MACHINE_SLOTS and $NAME_STR"
           << NativePhaseExtraEditable << ".\n"
        "# Never editable: $NAME and $PHASE_LIKE (a game phase is its own family).\n";
    if constexpr (!kNativeInfrastructureFieldsEditable)
        output << "# $MACHINE_SLOTS keeps its compiled default.\n";
    for (const auto& phase : NativePhases()) {
        output << "\n$PHASE " << phase.name << '\n'
               << "$NAME " << phase.token << '\n';
        if (phase.nativeLabel) {
            char hex[16];
            const auto [end, code] = std::to_chars(hex, hex + sizeof(hex), phase.nativeLabel, 16);
            std::string text = code == std::errc{} ? std::string(hex, end) : std::string{};
            for (auto& c : text) if (c >= 'a' && c <= 'f') c = static_cast<char>(c - 'a' + 'A');
            output << "# Label: the game's string 0x" << text << "; a $NAME_STR line replaces it.\n";
        } else output << "# Label: none (internal phase); a $NAME_STR line adds one.\n";
        output << "$PHASE_LIKE " << phase.name << '\n';
        for (const auto& rule : phase.skills)
            output << "$SKILL " << NativeSkillNameOf(rule.skill) << ' ' << FormatFloat(rule.multiplier) << '\n';
        for (const auto& rule : phase.skills)
            if (rule.condition == Condition::TargetAllowsRailCraneTunneling)
                output << "$SKILL_CONDITION " << NativeSkillNameOf(rule.skill) << ' ' << TunnelingCondition << '\n';
        output << "$MACHINE_SLOTS " << phase.machineSlots << '\n'
               << "$BUILDING_MACHINE_SLOTS AUTHORED\n"
               << "$ADD_PHASE\n";
    }
    return output.str();
}

// Builds one registry generation from natives and ordered sources. Each source
// applies as a transaction over the draft entries, routines, number
// assignments, owner claims and pending $HELPS_PHASE links.
struct RegistryBuilder {
    enum class Kind { Routines, NativeSkills, NativePhases, Registration, CoreSkills, CorePhases };
    struct Source {
        Kind kind{};
        std::wstring owner;
        std::wstring label;
        bool IsRegistration() const noexcept { return kind == Kind::Registration; }
    };
    struct Owners {
        std::map<std::string, std::wstring> skills;
        std::map<std::string, std::wstring> phases;
    };
    struct Link {
        int skill{};
        std::string phase;
        float multiplier{};
        std::string prefix;
        std::wstring source;
        std::size_t line{};
    };

    std::shared_ptr<Registry> registry = std::make_shared<Registry>();
    PersistentIds ids;
    Owners owners;
    std::vector<Link> links;
    std::vector<Notice>* notices{};
    // Custom purchase categories of this build: the explicit $CATEGORY_STR labels by name, and the
    // names some applied skill uses. Transactional with the sources like ids.
    std::map<std::string, std::wstring> categoryLabels;
    std::set<std::string> usedCategories;

    RegistryBuilder(PersistentIds assigned, Owners claimed, std::uint64_t generation,
        std::vector<Notice>* output)
        : ids(std::move(assigned)), owners(std::move(claimed)), notices(output) {
        registry->generation_ = generation;
        registry->skills_ = NativeSkills();
        registry->phases_ = NativePhases();
        ledger::ValidateIdentities(ids.skills, FirstCustomSkill);
        ledger::ValidateIdentities(ids.phases, FirstCustomPhase);
        ledger::ValidateIdentities(ids.categories, 0);
        for (const auto& id : ids.categories)
            Require(CustomCategoryName(id.name), 0, "invalid or native category in custom assignments");
        for (const auto& id : ids.skills) Require(!FindSkill(NativeSkills(), id.name), 0, "native skill in custom assignments");
        for (const auto& id : ids.phases) Require(!FindPhase(NativePhases(), id.name), 0, "native phase in custom assignments");
    }

    static Source ForRegistration(const Registration& registration) {
        return {Kind::Registration, registration.owner, registration.owner + L" registration"};
    }
    static Source ForCore(Kind kind, std::wstring label) {
        return {kind, std::wstring(CoreOwner), std::move(label)};
    }

    // Applies one source. A failing source leaves nothing behind; strict
    // callers receive the failure, others record it and continue.
    bool Apply(const Source& source, std::string_view skillText, std::string_view phaseText, bool strict) {
        const auto skills = registry->skills_;
        const auto phases = registry->phases_;
        const auto routines = registry->routines_;
        const auto assigned = ids;
        const auto claimed = owners;
        const auto labels = categoryLabels;
        const auto usedNames = usedCategories;
        const auto linkCount = links.size();
        const auto noticeCount = notices ? notices->size() : 0;
        auto part = source.label;
        try {
            switch (source.kind) {
            case Kind::Routines: ApplyRoutines(source, skillText); break;
            case Kind::NativeSkills: ApplyNativeSkills(source, skillText); break;
            case Kind::NativePhases: ApplyNativePhases(source, phaseText); break;
            case Kind::CoreSkills: ApplySkills(source, skillText); break;
            case Kind::CorePhases: ApplyPhases(source, phaseText); break;
            case Kind::Registration:
                Require(ValidOwner(source.owner), 0, "invalid owner component ID");
                part = source.label + L" skills";
                ApplySkills(source, skillText);
                part = source.label + L" phases";
                ApplyPhases(source, phaseText);
                break;
            }
            return true;
        } catch (const Failure& failure) {
            registry->skills_ = skills;
            registry->phases_ = phases;
            registry->routines_ = routines;
            ids = assigned;
            owners = claimed;
            categoryLabels = labels;
            usedCategories = usedNames;
            links.resize(linkCount);
            if (notices) notices->resize(noticeCount);
            if (strict) throw SourceFailure{part, failure.line, failure.reason};
            if (notices) notices->push_back({part, failure.line, failure.reason + "; source skipped", true});
        }
        return false;
    }

    // After every phase is known, each $HELPS_PHASE link becomes an Always
    // rule. An unknown or duplicate link is dropped; its skill remains.
    void ResolveLinks() {
        for (const auto& link : links) {
            auto phase = PhaseIndex(link.phase);
            if (!phase && !link.prefix.empty()) phase = PhaseIndex(link.prefix + "." + link.phase);
            const auto* skill = registry->Skill(link.skill);
            const auto skillName = skill ? skill->name : std::to_string(link.skill);
            if (!phase) {
                Drop(link, "HELPS_PHASE from skill " + skillName + " names unknown phase " + link.phase);
                continue;
            }
            auto& target = registry->phases_[*phase];
            if (std::any_of(target.skills.begin(), target.skills.end(),
                    [&](const SkillRule& rule) { return rule.skill == link.skill; })) {
                Drop(link, "HELPS_PHASE from skill " + skillName + " duplicates the rule phase " +
                    target.name + " already has for it");
                continue;
            }
            target.skills.push_back({link.skill, link.multiplier, Condition::Always});
        }
        links.clear();
    }

    // Call before the ledgers are taken out of `ids`: lists every category ledger entry.
    std::shared_ptr<const Registry> Finish() {
        auto sorted = ids.categories;
        std::sort(sorted.begin(), sorted.end(), [](const Identity& a, const Identity& b) { return a.id < b.id; });
        registry->categories_.clear();
        for (const auto& id : sorted) {
            VehicleCategory category;
            category.name = id.name;
            category.ordinal = id.id;
            category.used = usedCategories.count(id.name) != 0;
            const auto label = categoryLabels.find(id.name);
            if (label != categoryLabels.end()) category.label = label->second;
            else category.label.assign(id.name.begin(), id.name.end());
            registry->categories_.push_back(std::move(category));
        }
        return std::move(registry);
    }

private:
    // One skill block's explicit tokens (plan 2.1, 3.2).
    template <typename T> struct Edit { T value{}; std::size_t line{}; };
    struct SkillEdits {
        std::optional<std::string> token;
        std::optional<Edit<const SkillType*>> bundle;
        bool legacy{};
        std::optional<Edit<unsigned>> parameters;
        std::optional<Edit<float>> defaultC;
        std::optional<Edit<Machine>> machine;
        std::optional<Edit<Pose>> pose;
        std::optional<Edit<std::uint8_t>> offices;
        std::optional<Edit<std::vector<DispatchEntry>>> dispatch;
        std::optional<Edit<std::string>> category;   // canonical: a native name in lower case, else upper case
        bool categoryNative{};
        std::optional<Edit<std::wstring>> categoryLabel;
        std::vector<Link> links;
    };
    struct PhaseEdits {
        std::optional<std::string> token;
        bool legacy{};
        std::optional<Edit<std::wstring>> label;
        std::optional<Edit<int>> family;
        std::optional<Edit<int>> machineSlots;
        std::optional<Edit<int>> buildingSlots;
        std::vector<SkillRule> rules;
    };
    static constexpr std::array<std::string_view, 9> SkillSingletons{"$NAME", "$COPY_SKILL", "$LEGACY_NAME",
        "$PARAMETERS", "$DEFAULT_C", "$MACHINE", "$POSE", "$CATEGORY", "$CATEGORY_STR"};
    static constexpr std::array<std::string_view, 3> SkillRepeatables{"$OFFICE", "$DISPATCH", "$HELPS_PHASE"};
    static constexpr std::array<std::string_view, 6> PhaseSingletons{"$NAME", "$NAME_STR", "$PHASE_LIKE",
        "$LEGACY_NAME", "$MACHINE_SLOTS", "$BUILDING_MACHINE_SLOTS"};
    static constexpr std::array<std::string_view, 2> PhaseRepeatables{"$SKILL", "$SKILL_CONDITION"};
    static constexpr std::array<std::string_view, 7> RoutineSingletons{"$SITE", "$ANCHOR", "$OFFSET",
        "$RANK_SPACING", "$HEADING", "$PLACE", "$WORK_FRAMES"};

    void Note(const Source& source, std::size_t line, std::string reason, bool failure) {
        if (notices) notices->push_back({source.label, line, std::move(reason), failure});
    }
    void Drop(const Link& link, const std::string& reason) {
        if (notices) notices->push_back({link.source, link.line, reason + "; link dropped, skill retained", true});
    }
    // Plan 5.7: an edit of a field that is not editable on a native row is
    // refused with its line; the row keeps its compiled default.
    void Refuse(const Source& source, std::size_t line, const std::string& entry, std::string_view field) {
        Note(source, line, "native " + entry + ": " + std::string(field) +
            " is not editable on this row; compiled default kept", true);
    }
    std::optional<std::size_t> PhaseIndex(std::string_view text) const {
        const auto normalized = Canonical(text);
        for (std::size_t index = 0; index < registry->phases_.size(); ++index) {
            const auto& phase = registry->phases_[index];
            if (phase.name == normalized || phase.token == normalized) return index;
        }
        return std::nullopt;
    }
    SkillType& SkillEntry(int id) {
        for (auto& skill : registry->skills_) if (skill.id == id) return skill;
        throw Failure{0, "native skill row missing"};
    }
    PhaseType& PhaseEntry(int id) {
        for (auto& phase : registry->phases_) if (phase.id == id) return phase;
        throw Failure{0, "native phase row missing"};
    }
    static std::string LedgerFor(const Source& source, const std::string& name, bool legacy) {
        return source.IsRegistration() && !legacy ? OwnerPrefix(source.owner) + "." + name : name;
    }
    // A registration's bare references also resolve inside its own namespace.
    // Numbers name any skill already defined.
    const SkillType* ResolveSkill(const Source& source, std::string_view text) const {
        if (const auto* skill = FindSkill(registry->skills_, text)) return skill;
        if (source.IsRegistration())
            if (const auto* skill = FindSkill(registry->skills_, OwnerPrefix(source.owner) + "." + Name(text)))
                return skill;
        return NativeNumber(registry->skills_, text);
    }
    std::optional<int> ResolveRoutine(const Source& source, std::string_view text) const {
        const auto normalized = Canonical(text);
        const auto find = [&](const std::string& name) -> std::optional<int> {
            for (std::size_t index = 0; index < registry->routines_.size(); ++index)
                if (registry->routines_[index].name == name) return static_cast<int>(index);
            return std::nullopt;
        };
        if (const auto found = find(normalized)) return found;
        if (source.IsRegistration()) return find(OwnerPrefix(source.owner) + "." + normalized);
        return std::nullopt;
    }
    // Only registrations claim names. Core INI entries never block a component.
    void Claim(std::map<std::string, std::wstring>& claims, const Source& source,
        const std::string& name, std::size_t line, const char* kind) {
        if (!source.IsRegistration()) return;
        const auto found = claims.find(name);
        Require(found == claims.end() || found->second == source.owner, line,
            std::string(kind) + " " + name + " is owned by component " +
            (found == claims.end() ? std::string{} : Narrow(found->second)));
        claims[name] = source.owner;
    }
    // Core INI blocks naming an entry that a registration now provides are
    // ignored, so installed files that predate the registration keep working.
    bool Superseded(const Source& source, const Block& block, const Fields& fields, bool skill) {
        if (source.kind != Kind::CoreSkills && source.kind != Kind::CorePhases) return false;
        const auto* tokenLine = fields.Single("$NAME");
        const std::string token = tokenLine && tokenLine->words.size() == 2 ? tokenLine->words[1] : std::string{};
        const std::wstring* owner{};
        if (skill) {
            const auto* found = FindSkill(registry->skills_, block.name);
            if (!found && !token.empty()) found = FindSkill(registry->skills_, ScriptToken(token));
            if (found && Registered(found->owner, found->native)) owner = &found->owner;
        } else {
            const auto* found = FindPhase(registry->phases_, block.name);
            if (!found && !token.empty()) found = FindPhase(registry->phases_, token);
            if (found && Registered(found->owner, found->native)) owner = &found->owner;
        }
        if (!owner) return false;
        Note(source, block.start, std::string(skill ? "skill " : "phase ") + block.name +
            " is now provided by " + Narrow(*owner) + "; block ignored", false);
        return true;
    }

    // ---- Skills ----------------------------------------------------------------
    // selfId: the native row's ID, or -1 for a custom block (not yet defined).
    int TestSkill(const Source& source, const std::string& word, const std::vector<std::string>& selfNames,
        int selfId, std::size_t line) const {
        if (word == "SELF") return -1;
        const auto normalized = Name(word);
        for (const auto& self : selfNames) if (!self.empty() && Name(self) == normalized) return -1;
        const auto* skill = ResolveSkill(source, word);
        Require(skill != nullptr, line, "DISPATCH names unknown skill " + word);
        return skill->id == selfId ? -1 : skill->id;
    }
    Pose ParsePose(const Source& source, const std::string& word, std::size_t line) const {
        if (const auto native = FromWord(RoutineWords, word)) return {*native, -1};
        const auto routine = ResolveRoutine(source, word);
        Require(routine.has_value(), line, "POSE names neither a native routine nor a defined routine: " + word);
        return {NativeRoutine::None, *routine};
    }
    SkillEdits ParseSkill(const Source& source, const Fields& fields,
        const std::vector<std::string>& selfNames, int selfId) const {
        SkillEdits edits;
        if (const auto* line = fields.Single("$NAME")) {
            Arity(*line, 2);
            edits.token = ScriptToken(line->words[1]);
            Require(Identifier(edits.token->substr(1)) && edits.token->starts_with("$SKILL_"), line->number,
                "invalid skill script token");
        }
        if (const auto* line = fields.Single("$LEGACY_NAME")) {
            Arity(*line, 1);
            Require(source.IsRegistration(), line->number, "$LEGACY_NAME is valid only in component registrations");
            edits.legacy = true;
        }
        if (const auto* line = fields.Single("$COPY_SKILL")) {
            Arity(*line, 2);
            const auto* behavior = NativeSkillBehavior(line->words[1]);
            Require(behavior != nullptr, line->number, "$COPY_SKILL names no game skill: " + line->words[1]);
            edits.bundle = Edit<const SkillType*>{behavior, line->number};
        }
        if (const auto* line = fields.Single("$PARAMETERS")) {
            Arity(*line, 2);
            const auto value = Integer(line->words[1], line->number);
            Require(value >= 1 && value <= 3, line->number, "PARAMETERS must be 1 to 3");
            edits.parameters = Edit<unsigned>{static_cast<unsigned>(value), line->number};
        }
        if (const auto* line = fields.Single("$DEFAULT_C")) {
            Arity(*line, 2);
            edits.defaultC = Edit<float>{Finite(line->words[1], line->number, "DEFAULT_C"), line->number};
        }
        if (const auto* line = fields.Single("$MACHINE")) {
            Arity(*line, 2);
            const auto machine = FromWord(MachineWords, line->words[1]);
            Require(machine.has_value(), line->number, "unknown MACHINE " + line->words[1]);
            edits.machine = Edit<Machine>{*machine, line->number};
        }
        if (const auto* line = fields.Single("$POSE")) {
            Arity(*line, 2);
            edits.pose = Edit<Pose>{ParsePose(source, line->words[1], line->number), line->number};
        }
        // Martijn, 2026-11-10: $CATEGORY names a game purchase category (joined, in its exact
        // lower-case spelling) or a custom one (created). Names are global, never namespaced.
        const auto* categoryLabel = fields.Single("$CATEGORY_STR");
        if (const auto* line = fields.Single("$CATEGORY")) {
            Arity(*line, 2);
            const auto& word = line->words[1];
            if (const auto* native = NativeCategory(word)) {
                Require(!NativeSemanticsCategory(native->name), line->number, "$CATEGORY " + std::string(native->name) +
                    " has native rail, tram, metro or depot semantics and cannot be joined");
                Require(!categoryLabel, categoryLabel ? categoryLabel->number : 0,
                    "$CATEGORY_STR is not valid with the game category " + std::string(native->name));
                edits.category = Edit<std::string>{std::string(native->name), line->number};
                edits.categoryNative = true;
            } else {
                Require(Identifier(word), line->number, "$CATEGORY must use only A-Z, 0-9 and _");
                Require(word.size() <= MaxCategoryNameBytes, line->number,
                    "$CATEGORY is longer than " + std::to_string(MaxCategoryNameBytes) + " bytes");
                Require(!word.starts_with(ReservedCategoryPrefix), line->number,
                    "$CATEGORY must not start with " + std::string(ReservedCategoryPrefix));
                edits.category = Edit<std::string>{word, line->number};
            }
        }
        if (categoryLabel) {
            Arity(*categoryLabel, 2);
            Require(edits.category.has_value(), categoryLabel->number, "$CATEGORY_STR requires $CATEGORY");
            edits.categoryLabel = Edit<std::wstring>{
                DecodeLabel(categoryLabel->words[1], categoryLabel->number, "CATEGORY_STR"), categoryLabel->number};
        }
        if (const auto rows = fields.Repeated("$OFFICE"); !rows.empty()) {
            std::uint8_t offices{};
            for (const auto* line : rows) {
                Arity(*line, 2);
                if (line->words[1] == "NONE") {
                    Require(rows.size() == 1, line->number, "OFFICE NONE must be the only OFFICE row");
                    continue;
                }
                const auto office = FromWord(OfficeWords, line->words[1]);
                Require(office.has_value(), line->number, "unknown OFFICE " + line->words[1]);
                Require(!(offices & *office), line->number, "repeated OFFICE " + line->words[1]);
                offices = static_cast<std::uint8_t>(offices | *office);
            }
            edits.offices = Edit<std::uint8_t>{offices, rows.front()->number};
        }
        if (const auto rows = fields.Repeated("$DISPATCH"); !rows.empty()) {
            std::vector<DispatchEntry> dispatch;
            for (const auto* line : rows) {
                const auto& w = line->words;
                Require(w.size() >= 2 && w.size() <= 5, line->number,
                    "DISPATCH expects a class, then optional skill, rate and minimum");
                if (w[1] == "NONE") {
                    Require(rows.size() == 1 && w.size() == 2, line->number,
                        "DISPATCH NONE must be the only DISPATCH row");
                    continue;
                }
                const auto cls = FromWord(DispatchWords, w[1]);
                Require(cls.has_value(), line->number, "unknown DISPATCH class " + w[1]);
                DispatchEntry entry{*cls, -1, 1.f, *cls == DispatchClass::Own ? 0.f : 1.f};
                if (w.size() > 2) entry.testSkill = TestSkill(source, w[2], selfNames, selfId, line->number);
                if (w.size() > 3) {
                    const auto rate = Float(w[3]);
                    Require(rate && *rate > 0, line->number, "DISPATCH rate must be finite and positive");
                    entry.rate = *rate;
                }
                if (w.size() > 4) {
                    const auto minimum = Float(w[4]);
                    Require(minimum && *minimum >= 0, line->number, "DISPATCH minimum must be finite and at least 0");
                    entry.minimum = *minimum;
                }
                dispatch.push_back(entry);
            }
            edits.dispatch = Edit<std::vector<DispatchEntry>>{std::move(dispatch), rows.front()->number};
        }
        for (const auto* line : fields.Repeated("$HELPS_PHASE")) {
            Arity(*line, 3);
            edits.links.push_back({0, line->words[1], Multiplier(line->words[2], line->number),
                source.IsRegistration() ? OwnerPrefix(source.owner) : std::string{}, source.label, line->number});
        }
        return edits;
    }

    void CloseCustomSkill(const Source& source, const Block& block) {
        const auto fields = Collect(block, SkillSingletons, SkillRepeatables, "skill", "$COPY_SKILL");
        if (Superseded(source, block, fields, true)) return;
        const auto authored = Name(block.name);
        Require(Identifier(authored), block.start, "invalid skill name");
        const auto* tokenLine = fields.Single("$NAME");
        Require(tokenLine != nullptr, block.end, "skill requires NAME");
        const bool legacy = fields.Single("$LEGACY_NAME") != nullptr;
        const auto name = LedgerFor(source, authored, legacy);
        Require(!FindSkill(registry->skills_, name), block.start, "duplicate or reserved skill name " + name);
        const auto edits = ParseSkill(source, fields,
            {authored, name, tokenLine->words.size() == 2 ? tokenLine->words[1] : std::string{}}, -1);
        Require(!FindSkill(registry->skills_, *edits.token), tokenLine->number,
            "duplicate or reserved skill token " + *edits.token);

        // Plan 3.2: $COPY_SKILL copies every field of that native skill
        // (as configured); explicit tokens override single fields wherever
        // they stand. Without it the custom defaults apply.
        SkillType skill;
        if (edits.bundle) {
            const auto& origin = SkillEntry(edits.bundle->value->id);
            skill.parameters = origin.parameters; skill.defaultC = origin.defaultC;
            skill.machine = origin.machine; skill.offices = origin.offices;
            skill.dispatch = origin.dispatch; skill.pose = origin.pose;
            skill.bundle = origin.id;
        }
        if (edits.parameters) skill.parameters = edits.parameters->value;
        if (edits.defaultC) skill.defaultC = edits.defaultC->value;
        if (edits.machine) skill.machine = edits.machine->value;
        if (edits.offices) skill.offices = edits.offices->value;
        if (edits.dispatch) skill.dispatch = edits.dispatch->value;
        if (edits.pose) skill.pose = edits.pose->value;
        // Custom default class OWN, except for a rail machine (the rail office
        // dispatches those; plan 2.6).
        if (!edits.bundle && !edits.dispatch && !IsRailMachine(skill.machine))
            skill.dispatch.push_back({DispatchClass::Own, -1, 1.f, 0.f});
        ValidateSkill(skill, block.start);
        if (edits.category) {
            Require(!IsRailMachine(skill.machine), edits.category->line,
                "$CATEGORY is not valid on a rail machine skill (rail coupling reads category membership)");
            skill.category = edits.category->value;
            if (!edits.categoryNative) {
                // Global labels: one explicit label per custom name in the whole build.
                if (edits.categoryLabel) {
                    const auto [slot, inserted] = categoryLabels.emplace(skill.category, edits.categoryLabel->value);
                    Require(inserted || slot->second == edits.categoryLabel->value, edits.categoryLabel->line,
                        "$CATEGORY_STR differs from the label already given for category " + skill.category);
                }
                usedCategories.insert(skill.category);
                (void)ledger::Allocate(ids.categories, skill.category, 0);
            }
        }

        Claim(owners.skills, source, name, block.start, "skill");
        skill.name = name;
        skill.token = *edits.token;
        skill.owner = source.owner;
        skill.id = ledger::Allocate(ids.skills, name, FirstCustomSkill);
        for (auto link : edits.links) { link.skill = skill.id; links.push_back(std::move(link)); }
        registry->skills_.push_back(std::move(skill));
    }

    void CloseNativeSkill(const Source& source, const Block& block, std::set<int>& seen) {
        const auto* compiled = FindSkill(NativeSkills(), block.name);
        Require(compiled != nullptr, block.start, "native skill block names no game skill: " + block.name);
        Require(seen.insert(compiled->id).second, block.start, "repeated native skill block " + compiled->name);
        const auto fields = Collect(block, SkillSingletons, SkillRepeatables, "skill", "$COPY_SKILL");
        Require(!fields.Single("$COPY_SKILL"), block.start, "$COPY_SKILL is not valid on a native skill");
        Require(!fields.Single("$LEGACY_NAME"), block.start, "$LEGACY_NAME is valid only in component registrations");
        const auto edits = ParseSkill(source, fields, {}, compiled->id);
        if (edits.token)
            Require(FindSkill(NativeSkills(), *edits.token) == compiled, block.start,
                "native skill name/token identity conflict");
        const auto& entry = compiled->name;
        const bool editable = ConstructionSkill(compiled->id);
        SkillType skill = *compiled;
        if (edits.parameters && edits.parameters->value != compiled->parameters)
            Refuse(source, edits.parameters->line, entry, "$PARAMETERS");
        if (edits.defaultC && edits.defaultC->value != compiled->defaultC)
            Refuse(source, edits.defaultC->line, entry, "$DEFAULT_C");
        // Plan 2.5: machine and pose are editable on construction skills
        // (kNativeInfrastructureFieldsEditable).
        if (edits.machine && edits.machine->value != compiled->machine) {
            bool applied{};
            if constexpr (kNativeInfrastructureFieldsEditable) {
                if (editable) { skill.machine = edits.machine->value; applied = true; }
            }
            if (!applied) Refuse(source, edits.machine->line, entry, "$MACHINE");
        }
        if (edits.pose && edits.pose->value != compiled->pose) {
            bool applied{};
            if constexpr (kNativeInfrastructureFieldsEditable) {
                if (editable) { skill.pose = edits.pose->value; applied = true; }
            }
            if (!applied) Refuse(source, edits.pose->line, entry, "$POSE");
        }
        // Martijn, 2026-11-10: stock skills keep their game categories.
        if (edits.category) Refuse(source, edits.category->line, entry, "$CATEGORY");
        // Plan 2.4: a present block is authoritative for its repeatable rows.
        const std::uint8_t offices = edits.offices ? edits.offices->value : std::uint8_t{};
        if (offices != compiled->offices) {
            if (editable) skill.offices = offices;
            else Refuse(source, edits.offices ? edits.offices->line : block.start, entry, "$OFFICE");
        }
        const auto dispatch = edits.dispatch ? edits.dispatch->value : std::vector<DispatchEntry>{};
        if (dispatch != compiled->dispatch) {
            if (editable) skill.dispatch = dispatch;
            else Refuse(source, edits.dispatch ? edits.dispatch->line : block.start, entry, "$DISPATCH");
        }
        for (auto link : edits.links) {
            if (!editable) { Refuse(source, link.line, entry, "$HELPS_PHASE"); continue; }
            link.skill = compiled->id;
            links.push_back(std::move(link));
        }
        for (const auto& office : OfficeWords)
            if ((compiled->offices & office.value) && !(skill.offices & office.value))
                Note(source, block.start, "native skill " + entry + ": row $OFFICE " + std::string(office.text) +
                    " is not in this block; the block is authoritative", false);
        for (const auto& row : compiled->dispatch)
            if (std::find(skill.dispatch.begin(), skill.dispatch.end(), row) == skill.dispatch.end())
                Note(source, block.start, "native skill " + entry + ": row $DISPATCH " +
                    std::string(ToWord(DispatchWords, row.cls)) + " is not in this block; the block is authoritative",
                    false);
        ValidateSkill(skill, block.start);
        SkillEntry(compiled->id) = std::move(skill);
    }

    void ApplyNativeSkills(const Source& source, std::string_view text) {
        const auto lines = Lines(text);
        constexpr BlockGrammar grammar[]{SkillBlock};
        std::set<int> seen;
        for (const auto& block : Blocks(lines, grammar)) CloseNativeSkill(source, block, seen);
    }

    // Routine blocks of a registration's skills text are defined before its
    // skills, so a $POSE may name a routine anywhere in the same text.
    void ApplySkills(const Source& source, std::string_view text) {
        const auto lines = Lines(text);
        constexpr BlockGrammar both[]{SkillBlock, RoutineBlock};
        constexpr BlockGrammar skillsOnly[]{SkillBlock};
        const auto blocks = source.IsRegistration() ? Blocks(lines, both) : Blocks(lines, skillsOnly);
        for (const auto& block : blocks) if (block.opener == RoutineBlock.opener) CloseRoutine(source, block);
        for (const auto& block : blocks) if (block.opener == SkillBlock.opener) CloseCustomSkill(source, block);
    }

    // ---- Routines (plan 2.8) ------------------------------------------------------
    void ApplyRoutines(const Source& source, std::string_view text) {
        const auto lines = Lines(text);
        constexpr BlockGrammar grammar[]{RoutineBlock};
        for (const auto& block : Blocks(lines, grammar)) CloseRoutine(source, block);
    }
    void CloseRoutine(const Source& source, const Block& block) {
        const auto fields = Collect(block, RoutineSingletons, {}, "routine");
        const auto authored = Canonical(block.name);
        Require(Identifier(authored), block.start, "invalid routine name");
        Require(!FromWord(RoutineWords, authored), block.start,
            "routine name " + authored + " is a native routine's name");
        Routine routine;
        routine.name = LedgerFor(source, authored, false);
        routine.owner = source.owner;
        Require(!std::any_of(registry->routines_.begin(), registry->routines_.end(),
            [&](const Routine& other) { return other.name == routine.name; }), block.start,
            "duplicate routine name " + routine.name);
        Require(registry->routines_.size() < static_cast<std::size_t>(std::numeric_limits<std::int16_t>::max()),
            block.start, "too many routines");
        if (const auto* line = fields.Single("$SITE")) {
            Arity(*line, 2);
            const auto site = FromWord(SiteWords, line->words[1]);
            Require(site.has_value(), line->number, "unknown SITE " + line->words[1]);
            routine.site = *site;
        }
        const auto* anchor = fields.Single("$ANCHOR");
        Require(anchor != nullptr, block.end, "routine requires ANCHOR");
        Arity(*anchor, 2);
        const auto anchorValue = FromWord(AnchorWords, anchor->words[1]);
        Require(anchorValue.has_value(), anchor->number, "unknown ANCHOR " + anchor->words[1]);
        routine.anchor = *anchorValue;
        if (const auto* line = fields.Single("$OFFSET")) {
            Arity(*line, 4);
            for (std::size_t i = 0; i < 3; ++i) routine.offset[i] = Finite(line->words[i + 1], line->number, "OFFSET");
        }
        if (const auto* line = fields.Single("$RANK_SPACING")) {
            Arity(*line, 2);
            routine.rankSpacing = Finite(line->words[1], line->number, "RANK_SPACING");
        }
        if (const auto* line = fields.Single("$HEADING")) {
            Require(line->words.size() >= 2, line->number, "HEADING expects a value");
            const auto heading = FromWord(HeadingWords, line->words[1]);
            Require(heading.has_value(), line->number, "unknown HEADING " + line->words[1]);
            routine.heading = *heading;
            if (*heading == Heading::Fixed) {
                Arity(*line, 3);
                routine.fixedHeading = Finite(line->words[2], line->number, "HEADING FIXED");
            } else Arity(*line, 2);
        }
        if (const auto* line = fields.Single("$PLACE")) {
            Arity(*line, 2);
            const auto placer = FromWord(PlacerWords, line->words[1]);
            Require(placer.has_value(), line->number, "unknown PLACE " + line->words[1]);
            routine.placer = *placer;
            Require(routine.placer != Placer::AlongSegment || routine.site == RoutineSite::Infrastructure,
                line->number, "PLACE ALONG_SEGMENT needs SITE INFRASTRUCTURE");
        }
        if (const auto* line = fields.Single("$WORK_FRAMES")) {
            Arity(*line, 2);
            Require(line->words[1] == "NATIVE" || line->words[1] == "NONE", line->number,
                "WORK_FRAMES must be NATIVE or NONE");
            routine.nativeWorkFrames = line->words[1] == "NATIVE";
        }
        // The along-segment placer (140668F20) derives the heading from the
        // path itself; a $HEADING other than ANCHOR is accepted but has no
        // effect there (informational, the routine stays).
        if (routine.placer == Placer::AlongSegment && routine.heading != Heading::Anchor) {
            const auto* heading = fields.Single("$HEADING");
            Note(source, heading ? heading->number : block.start,
                "routine " + routine.name + ": PLACE ALONG_SEGMENT derives the heading from the segment; HEADING " +
                    std::string(heading && heading->words.size() >= 2 ? heading->words[1] : "") + " has no effect",
                false);
        }
        registry->routines_.push_back(std::move(routine));
    }

    // ---- Phases ----------------------------------------------------------------
    PhaseEdits ParsePhase(const Source& source, const Fields& fields) const {
        PhaseEdits edits;
        if (const auto* line = fields.Single("$NAME")) {
            Arity(*line, 2);
            Require(Identifier(line->words[1]), line->number, "invalid phase token");
            edits.token = line->words[1];
        }
        if (const auto* line = fields.Single("$LEGACY_NAME")) {
            Arity(*line, 1);
            Require(source.IsRegistration(), line->number, "$LEGACY_NAME is valid only in component registrations");
            edits.legacy = true;
        }
        if (const auto* line = fields.Single("$NAME_STR")) {
            Arity(*line, 2);
            edits.label = Edit<std::wstring>{DecodeLabel(line->words[1], line->number), line->number};
        }
        if (const auto* line = fields.Single("$PHASE_LIKE")) {
            Arity(*line, 2);
            const auto* behavior = NativePhaseBehavior(line->words[1]);
            Require(behavior != nullptr, line->number, "$PHASE_LIKE names no game phase: " + line->words[1]);
            edits.family = Edit<int>{behavior->id, line->number};
        }
        if (const auto* line = fields.Single("$MACHINE_SLOTS")) {
            Arity(*line, 2);
            edits.machineSlots = Edit<int>{SlotCount(line->words[1], line->number, "MACHINE_SLOTS"), line->number};
        }
        if (const auto* line = fields.Single("$BUILDING_MACHINE_SLOTS")) {
            Arity(*line, 2);
            edits.buildingSlots = Edit<int>{line->words[1] == "AUTHORED" ? AuthoredSlots :
                SlotCount(line->words[1], line->number, "BUILDING_MACHINE_SLOTS (or AUTHORED)"), line->number};
        }
        for (const auto* line : fields.Repeated("$SKILL")) {
            Require(line->words.size() == 3, line->number, "skill rule requires name and multiplier");
            const auto* target = ResolveSkill(source, line->words[1]);
            Require(target != nullptr, line->number, "unknown skill " + line->words[1]);
            Require(std::none_of(edits.rules.begin(), edits.rules.end(),
                [&](const SkillRule& rule) { return rule.skill == target->id; }), line->number, "duplicate skill rule");
            edits.rules.push_back({target->id, Multiplier(line->words[2], line->number), Condition::Always});
        }
        std::set<int> conditioned;
        for (const auto* line : fields.Repeated("$SKILL_CONDITION")) {
            Require(line->words.size() == 3, line->number, "condition requires skill and condition name");
            const auto* target = ResolveSkill(source, line->words[1]);
            Require(target && line->words[2] == TunnelingCondition, line->number, "unknown skill or condition");
            Require(conditioned.insert(target->id).second, line->number, "duplicate skill condition");
            const auto rule = std::find_if(edits.rules.begin(), edits.rules.end(),
                [&](const SkillRule& candidate) { return candidate.skill == target->id; });
            Require(rule != edits.rules.end(), line->number, "condition references a skill without a rule");
            rule->condition = Condition::TargetAllowsRailCraneTunneling;
        }
        return edits;
    }

    void CloseCustomPhase(const Source& source, const Block& block, std::set<std::string>& declared) {
        const auto fields = Collect(block, PhaseSingletons, PhaseRepeatables, "phase", "$PHASE_LIKE");
        if (Superseded(source, block, fields, false)) return;
        const auto& authored = block.name;
        Require(Identifier(authored) && declared.insert(authored).second, block.start,
            "duplicate, invalid or reserved native phase name; INI accepts additional phases only");
        auto edits = ParsePhase(source, fields);
        Require(edits.token.has_value(), block.end, "phase requires NAME");
        PhaseType phase;
        phase.name = LedgerFor(source, authored, edits.legacy);
        phase.token = *edits.token;
        Require(!FindPhase(registry->phases_, phase.name), block.start,
            "duplicate, invalid or reserved native phase name; INI accepts additional phases only");
        Require(!FindPhase(registry->phases_, phase.token), block.start, "duplicate or reserved native phase token");
        if (edits.family) {
            Require(CustomFamily(edits.family->value), edits.family->line,
                "$PHASE_LIKE of a custom phase must be a game phase 1-6, 8-14, 15 or 16");
            phase.family = edits.family->value;
        }
        phase.skills = std::move(edits.rules);
        if (edits.machineSlots) phase.machineSlots = edits.machineSlots->value;
        if (edits.buildingSlots) phase.buildingMachineSlots = edits.buildingSlots->value;
        if (edits.label) phase.displayName = std::move(edits.label->value);
        Claim(owners.phases, source, phase.name, block.start, "phase");
        phase.owner = source.owner;
        phase.id = ledger::Allocate(ids.phases, phase.name, FirstCustomPhase);
        registry->phases_.push_back(std::move(phase));
    }

    void CloseNativePhase(const Source& source, const Block& block, std::set<int>& seen) {
        const auto* compiled = FindPhase(NativePhases(), block.name);
        Require(compiled != nullptr, block.start, "native phase block names no game phase: " + block.name);
        Require(seen.insert(compiled->id).second, block.start, "repeated native phase block " + compiled->name);
        const auto fields = Collect(block, PhaseSingletons, PhaseRepeatables, "phase", "$PHASE_LIKE");
        Require(!fields.Single("$LEGACY_NAME"), block.start, "$LEGACY_NAME is valid only in component registrations");
        auto edits = ParsePhase(source, fields);
        if (edits.token)
            Require(FindPhase(NativePhases(), *edits.token) == compiled, block.start,
                "native phase name/token identity conflict");
        const auto& entry = compiled->name;
        PhaseType phase = *compiled;
        if (edits.family && edits.family->value != compiled->family)
            Refuse(source, edits.family->line, entry, "$PHASE_LIKE");
        if (edits.label) phase.displayName = std::move(edits.label->value);
        if (edits.machineSlots && edits.machineSlots->value != compiled->machineSlots) {
            bool applied{};
            if constexpr (kNativeInfrastructureFieldsEditable) {
                phase.machineSlots = edits.machineSlots->value;
                applied = true;
            }
            if (!applied) Refuse(source, edits.machineSlots->line, entry, "$MACHINE_SLOTS");
        }
        if (edits.buildingSlots) phase.buildingMachineSlots = edits.buildingSlots->value;
        // Plan 2.4: a present block is authoritative for its $SKILL rows.
        phase.skills = std::move(edits.rules);
        for (const auto& rule : compiled->skills)
            if (std::none_of(phase.skills.begin(), phase.skills.end(),
                    [&](const SkillRule& own) { return own.skill == rule.skill; }))
                Note(source, block.start, "native phase " + entry + ": row $SKILL " + NativeSkillNameOf(rule.skill) +
                    " is not in this block; the block is authoritative", false);
        PhaseEntry(compiled->id) = std::move(phase);
    }

    void ApplyNativePhases(const Source& source, std::string_view text) {
        const auto lines = Lines(text);
        constexpr BlockGrammar grammar[]{PhaseBlock};
        std::set<int> seen;
        for (const auto& block : Blocks(lines, grammar)) CloseNativePhase(source, block, seen);
    }
    void ApplyPhases(const Source& source, std::string_view text) {
        const auto lines = Lines(text);
        constexpr BlockGrammar grammar[]{PhaseBlock};
        std::set<std::string> declared;
        for (const auto& block : Blocks(lines, grammar)) CloseCustomPhase(source, block, declared);
    }
};

namespace {
using Kind = RegistryBuilder::Kind;
// Order of every build: routines, native files, registrations, Core's custom
// files. Strict callers throw SourceFailure on the first failing source.
void ApplyAll(RegistryBuilder& builder, std::span<const Registration> registrations, const CoreTexts& texts,
    const std::wstring& routinesLabel, const std::wstring& nativeSkillsLabel, const std::wstring& nativePhasesLabel,
    const std::wstring& skillsLabel, const std::wstring& phasesLabel, bool strict, BuildReport& output,
    bool* skillsApplied = nullptr, bool* phasesApplied = nullptr, bool* routinesApplied = nullptr,
    bool* nativeSkillsApplied = nullptr, bool* nativePhasesApplied = nullptr) {
    const auto routines = builder.Apply(RegistryBuilder::ForCore(Kind::Routines, routinesLabel),
        texts.routines, {}, strict);
    if (routinesApplied) *routinesApplied = routines;
    const auto nativeSkills = !texts.nativeSkills || builder.Apply(
        RegistryBuilder::ForCore(Kind::NativeSkills, nativeSkillsLabel), *texts.nativeSkills, {}, strict);
    if (nativeSkillsApplied) *nativeSkillsApplied = nativeSkills;
    const auto nativePhases = !texts.nativePhases || builder.Apply(
        RegistryBuilder::ForCore(Kind::NativePhases, nativePhasesLabel), {}, *texts.nativePhases, strict);
    if (nativePhasesApplied) *nativePhasesApplied = nativePhases;
    for (const auto& registration : registrations)
        output.registrationApplied.push_back(builder.Apply(RegistryBuilder::ForRegistration(registration),
            registration.skills, registration.phases, strict));
    const auto skills = builder.Apply(RegistryBuilder::ForCore(Kind::CoreSkills, skillsLabel),
        texts.skills, {}, strict);
    if (skillsApplied) *skillsApplied = skills;
    const auto phases = builder.Apply(RegistryBuilder::ForCore(Kind::CorePhases, phasesLabel),
        {}, texts.phases, strict);
    if (phasesApplied) *phasesApplied = phases;
    builder.ResolveLinks();
}
}  // namespace

bool Parse(std::string_view skills, std::string_view phases, PersistentIds& ids,
    std::uint64_t generation, std::shared_ptr<const Registry>& result, Diagnostic& error) {
    return Parse(std::span<const Registration>{}, skills, phases, ids, generation, result, error);
}

bool Parse(std::span<const Registration> registrations, std::string_view skills,
    std::string_view phases, PersistentIds& ids, std::uint64_t generation,
    std::shared_ptr<const Registry>& result, Diagnostic& error, BuildReport* report) {
    CoreTexts texts;
    texts.skills = skills;
    texts.phases = phases;
    return Parse(registrations, texts, ids, generation, result, error, report);
}

bool Parse(std::span<const Registration> registrations, const CoreTexts& texts, PersistentIds& ids,
    std::uint64_t generation, std::shared_ptr<const Registry>& result, Diagnostic& error, BuildReport* report) {
    BuildReport local;
    auto& output = report ? *report : local;
    output = {};
    try {
        RegistryBuilder builder(ids, {}, generation, &output.notices);
        ApplyAll(builder, registrations, texts, L"construction_routines.ini", L"native_vehicle_skills.ini",
            L"native_construction_phases.ini", L"vehicle_skills.ini", L"construction_phases.ini", true, output);
        auto parsed = builder.Finish();
        auto assigned = std::move(builder.ids);
        ids = std::move(assigned); result = std::move(parsed); error = {}; return true;
    } catch (const SourceFailure& failure) {
        error.file = failure.source; error.line = failure.line; error.reason = failure.reason;
    } catch (const Failure& failure) { error.line = failure.line; error.reason = failure.reason; }
    catch (const std::exception& exception) { error.reason = exception.what(); }
    return false;
}

namespace {
// Phase ledger format 3 adds native kind 19 (plan 6); format 2 had 0..18,
// format 1 no native rows.
constexpr int PhaseStateFormat = 3;
std::string ExportState(const PersistentIds& ids, bool skills) {
    std::ostringstream output;
    output << ledger::StateHeader << "\n$FORMAT_VERSION " << (skills ? 1 : PhaseStateFormat) << '\n';
    if (skills) for (const auto& value : NativeSkills())
        output << "$NATIVE " << value.name << ' ' << value.id << ' ' << value.token << ' '
            << value.parameters << ' ' << FormatFloat(value.defaultC) << '\n';
    if (!skills) for (const auto& value : NativePhases())
        output << "$NATIVE " << value.name << ' ' << value.id << ' ' << value.token << '\n';
    for (const auto& id : skills ? ids.skills : ids.phases)
        output << "$ASSIGN " << id.name << ' ' << id.id << '\n';
    return output.str();
}
// Returns the file's format version. The generated $NATIVE rows must equal the
// compiled table of that format; the caller rewrites an older phase ledger.
int ImportState(std::string_view text, std::vector<Identity>& output, bool skills) {
    int version{};
    std::set<int> nativeRows;
    for (const auto& line : Lines(text)) {
        const auto& w = line.words;
        if (w[0] == "$FORMAT_VERSION") {
            Require(!version && w.size() == 2 && (w[1] == "1" || (!skills && (w[1] == "2" || w[1] == "3"))),
                line.number, "unsupported or repeated state version");
            version = Integer(w[1], line.number);
        } else if (w[0] == "$ASSIGN") {
            Require(version && w.size() == 3, line.number, "invalid persistent assignment");
            output.push_back({w[1], Integer(w[2], line.number)});
        } else if (w[0] == "$NATIVE") {
            Require(version && w.size() == (skills ? 6u : 4u) && (skills || version >= 2),
                line.number, "invalid generated native row");
            if (skills) {
                const auto* native = FindSkill(NativeSkills(), w[1]);
                Require(native && native->name == w[1] && native->id == Integer(w[2], line.number) &&
                    native->token == w[3] && native->parameters == static_cast<unsigned>(Integer(w[4], line.number)) &&
                    w[5] == FormatFloat(native->defaultC) && nativeRows.insert(native->id).second,
                    line.number, "generated native row conflicts with compiled identity");
            } else {
                const auto* native = FindPhase(NativePhases(), w[1]);
                Require(native && native->name == w[1] && native->id == Integer(w[2], line.number) &&
                    native->token == w[3] && (version == PhaseStateFormat || native->id < 19) &&
                    nativeRows.insert(native->id).second,
                    line.number, "generated native phase row conflicts with compiled identity");
            }
        } else Require(false, line.number, "unknown state field");
    }
    Require(version && (skills ? nativeRows.size() == NativeSkills().size() :
        version == 1 || nativeRows.size() == (version == 2 ? 19u : NativePhases().size())),
        0, "incomplete generated state");
    ledger::ValidateIdentities(output, skills ? FirstCustomSkill : FirstCustomPhase);
    return version;
}
// state/core/vehicle_categories.state: the custom purchase categories' ordinals (Martijn, 2026-11-10).
// Stop-control filters save category ids in vehicles.bin, so an ordinal is never reused.
std::string ExportCategories(const PersistentIds& ids) {
    std::ostringstream output;
    output << ledger::StateHeader << "\n$FORMAT_VERSION 1\n";
    for (const auto& id : ids.categories) output << "$ASSIGN " << id.name << ' ' << id.id << '\n';
    return output.str();
}
void ImportCategories(std::string_view text, std::vector<Identity>& output) {
    bool version{};
    for (const auto& line : Lines(text)) {
        const auto& w = line.words;
        if (w[0] == "$FORMAT_VERSION") {
            Require(!version && w.size() == 2 && w[1] == "1", line.number,
                "unsupported or repeated category state version");
            version = true;
        } else if (w[0] == "$ASSIGN") {
            Require(version && w.size() == 3, line.number, "invalid persistent assignment");
            output.push_back({w[1], Integer(w[2], line.number)});
        } else Require(false, line.number, "unknown state field");
    }
    Require(version, 0, "incomplete generated state");
    ledger::ValidateIdentities(output, 0);
}
// Owners are a sibling of the number ledgers, so a build without registration
// support still reads the ledgers themselves unchanged.
std::string ExportOwners(const RegistryBuilder::Owners& owners) {
    std::ostringstream output;
    output << ledger::StateHeader << "\n$FORMAT_VERSION 1\n";
    for (const auto& [name, owner] : owners.skills) output << "$SKILL_OWNER " << name << ' ' << Narrow(owner) << '\n';
    for (const auto& [name, owner] : owners.phases) output << "$PHASE_OWNER " << name << ' ' << Narrow(owner) << '\n';
    return output.str();
}
RegistryBuilder::Owners ImportOwners(std::string_view text) {
    RegistryBuilder::Owners owners;
    bool version{};
    for (const auto& line : Lines(text)) {
        const auto& w = line.words;
        if (w[0] == "$FORMAT_VERSION") {
            Require(!version && w.size() == 2 && w[1] == "1", line.number, "unsupported or repeated owner state version");
            version = true;
        } else if (w[0] == "$SKILL_OWNER" || w[0] == "$PHASE_OWNER") {
            Require(version && w.size() == 3 && LedgerName(w[1]), line.number, "invalid owner row");
            auto owner = OwnerId(w[2]);
            Require(ValidOwner(owner), line.number, "invalid owner component ID");
            auto& claims = w[0] == "$SKILL_OWNER" ? owners.skills : owners.phases;
            Require(claims.emplace(w[1], std::move(owner)).second, line.number, "duplicate owner row");
        } else Require(false, line.number, "unknown owner state field");
    }
    Require(version, 0, "missing owner state version");
    return owners;
}
// One-time import of the user-named root templates (config/<file>): ';'
// comments become '#', and native blocks are dropped only when they are
// unedited (a skill's identity alone; a phase's exact compiled rules).
std::string LegacyComments(std::string text) {
    std::istringstream input(text); std::ostringstream output; std::string line;
    while (std::getline(input, line)) {
        const auto start = line.find_first_not_of(" \t\r");
        if (start != std::string::npos && line[start] == ';') line[start] = '#';
        output << line << '\n';
    }
    return output.str();
}
std::string ImportLegacySkills(std::string text) {
    text = LegacyComments(std::move(text));
    std::ostringstream output; std::ostringstream block; bool inside{}; bool native{};
    for (const auto& line : Lines(text)) {
        const auto& w = line.words;
        if (w[0] == "$SKILL" && w.size() == 2 && !inside) {
            inside = true; native = FindSkill(NativeSkills(), w[1]) != nullptr;
        }
        for (std::size_t i = 0; i < w.size(); ++i) block << (i ? " " : "") << w[i];
        block << '\n';
        if (w[0] == "$SKILL_ADD") {
            if (native) {
                const auto lines = Lines(block.str());
                Require(lines.size() == 3 && lines[0].words.size() == 2 &&
                    lines[1].words.size() == 2 && lines[1].words[0] == "$NAME" &&
                    lines[2].words.size() == 1 &&
                    FindSkill(NativeSkills(), lines[0].words[1]) == FindSkill(NativeSkills(), lines[1].words[1]),
                    line.number, "edited native legacy skill cannot be imported as a custom override");
            } else output << block.str() << '\n';
            block.str(""); block.clear(); inside = false;
        }
    }
    Require(!inside && block.str().empty(), 0, "malformed legacy skill catalogue");
    return output.str();
}
std::string ImportLegacyPhases(std::string text) {
    text = LegacyComments(std::move(text));
    const auto lines = Lines(text);
    constexpr BlockGrammar grammar[]{PhaseBlock};
    for (const auto& block : Blocks(lines, grammar)) {
        const auto* native = FindPhase(NativePhases(), block.name);
        if (!native) continue;
        std::vector<SkillRule> rules;
        std::vector<const Line*> conditions;
        for (const auto* field : block.fields) {
            const auto& w = field->words;
            if (w[0] == "$NAME" && w.size() == 2) {
                Require(FindPhase(NativePhases(), w[1]) == native, field->number, "native phase name/token identity conflict");
            } else if (w[0] == "$SKILL" && w.size() == 3) {
                const auto* skill = FindSkill(NativeSkills(), w[1]);
                Require(skill != nullptr, field->number, "edited native legacy phase cannot be imported as a custom override");
                rules.push_back({skill->id, Multiplier(w[2], field->number), Condition::Always});
            } else if (w[0] == "$SKILL_CONDITION" && w.size() == 3 && w[2] == TunnelingCondition) {
                conditions.push_back(field);
            } else Require(false, field->number, "edited native legacy phase cannot be imported as a custom override");
        }
        for (const auto* field : conditions) {
            const auto* skill = FindSkill(NativeSkills(), field->words[1]);
            const auto rule = std::find_if(rules.begin(), rules.end(),
                [&](const SkillRule& candidate) { return skill && candidate.skill == skill->id; });
            Require(rule != rules.end(), field->number, "condition references a skill without a rule");
            rule->condition = Condition::TargetAllowsRailCraneTunneling;
        }
        Require(SameRules(rules, native->skills), block.start,
            "edited native legacy phase cannot be imported as a custom override");
    }
    std::istringstream input(text); std::ostringstream output; std::string line;
    bool native{};
    while (std::getline(input, line)) {
        const auto parsed = Lines(line);
        if (!parsed.empty()) {
            const auto& words = parsed.front().words;
            if (words[0] == "$PHASE" && words.size() == 2) native = FindPhase(NativePhases(), words[1]) != nullptr;
        }
        if (!native) output << line << '\n';
        if (!parsed.empty() && parsed.front().words[0] == "$ADD_PHASE") native = false;
    }
    return output.str();
}
}  // namespace

bool Load(const std::filesystem::path& configRoot, const std::filesystem::path& stateRoot,
    const std::filesystem::path& legacyConfigRoot, std::uint64_t generation,
    std::shared_ptr<const Registry>& result, Diagnostic& error) {
    return Load(configRoot, stateRoot, legacyConfigRoot, generation,
        std::span<const Registration>{}, result, error);
}

bool Load(const std::filesystem::path& configRoot, const std::filesystem::path& stateRoot,
    const std::filesystem::path& legacyConfigRoot, std::uint64_t generation,
    std::span<const Registration> registrations, std::shared_ptr<const Registry>& result,
    Diagnostic& error, BuildReport* report) {
    BuildReport local;
    auto& output = report ? *report : local;
    output = {};
    try {
        std::filesystem::create_directories(configRoot);
        std::filesystem::create_directories(stateRoot);
        const auto nativeSkillFile = configRoot / "native_vehicle_skills.ini";
        const auto nativePhaseFile = configRoot / "native_construction_phases.ini";
        const auto routineFile = configRoot / "construction_routines.ini";
        const auto skillFile = configRoot / "vehicle_skills.ini";
        const auto phaseFile = configRoot / "construction_phases.ini";
        const auto legacySkills = legacyConfigRoot / "vehicle_skills.ini";
        const auto legacyPhases = legacyConfigRoot / "construction_phases.ini";
        const bool missingNativeSkills = !std::filesystem::exists(nativeSkillFile);
        const bool missingNativePhases = !std::filesystem::exists(nativePhaseFile);
        const bool missingRoutines = !std::filesystem::exists(routineFile);
        const bool missingSkills = !std::filesystem::exists(skillFile);
        const bool missingPhases = !std::filesystem::exists(phaseFile);
        // A Core INI that cannot be read or imported is one skipped source;
        // registrations and the other Core files still publish.
        const auto skipped = [&](const std::filesystem::path& file, std::size_t line, const std::string& reason) {
            output.notices.push_back({file.wstring(), line, reason + "; source skipped", true});
        };
        const auto text = [&](const std::filesystem::path& origin, auto&& produce) -> std::optional<std::string> {
            try { return produce(); }
            catch (const SourceFailure& failure) { skipped(origin, failure.line, failure.reason); }
            catch (const Failure& failure) { skipped(origin, failure.line, failure.reason); }
            catch (const std::exception& exception) { skipped(origin, 0, exception.what()); }
            return std::nullopt;
        };
        const auto nativeSkillText = text(nativeSkillFile, [&] {
            return missingNativeSkills ? NativeSkillConfiguration() : Read(nativeSkillFile);
        });
        const auto nativePhaseText = text(nativePhaseFile, [&] {
            return missingNativePhases ? NativePhaseConfiguration() : Read(nativePhaseFile);
        });
        const auto routineText = text(routineFile, [&] {
            return missingRoutines ? DefaultRoutineConfiguration() : Read(routineFile);
        });
        const auto skillOrigin = missingSkills && std::filesystem::exists(legacySkills) ? legacySkills : skillFile;
        const auto skills = text(skillOrigin, [&] {
            return missingSkills ? (std::filesystem::exists(legacySkills) ?
                ImportLegacySkills(Read(legacySkills)) : DefaultSkillConfiguration()) : Read(skillFile);
        });
        const auto phaseOrigin = missingPhases && std::filesystem::exists(legacyPhases) ? legacyPhases : phaseFile;
        const auto phases = text(phaseOrigin, [&] {
            return missingPhases ? (std::filesystem::exists(legacyPhases) ?
                ImportLegacyPhases(Read(legacyPhases)) : DefaultPhaseConfiguration()) : Read(phaseFile);
        });
        PersistentIds ids;
        const auto skillState = stateRoot / "vehicle_skills.state";
        const auto categoryState = stateRoot / "vehicle_categories.state";
        const auto phaseState = stateRoot / "construction_phases.state";
        const auto ownerState = stateRoot / "construction_owners.state";
        error.file = skillState;
        if (std::filesystem::exists(skillState)) (void)ImportState(Read(skillState), ids.skills, true);
        error.file = categoryState;
        if (std::filesystem::exists(categoryState)) ImportCategories(Read(categoryState), ids.categories);
        error.file = phaseState;
        if (std::filesystem::exists(phaseState)) {
            const auto version = ImportState(Read(phaseState), ids.phases, false);
            if (version != PhaseStateFormat)
                output.notices.push_back({phaseState.wstring(), 0, "format " + std::to_string(version) +
                    " migrated to format " + std::to_string(PhaseStateFormat) +
                    ": assignments kept, native rows regenerated", false});
        }
        // Owners never renumber anything, so an unusable owner ledger is rebuilt
        // from this session's registrations instead of disabling construction.
        RegistryBuilder::Owners owners;
        error.file = ownerState;
        if (!std::filesystem::exists(ownerState)) {
            output.notices.push_back({ownerState.wstring(), 0,
                "owner state missing; generated from this session's registrations", false});
        } else {
            try { owners = ImportOwners(Read(ownerState)); }
            catch (const Failure& failure) {
                output.notices.push_back({ownerState.wstring(), failure.line,
                    failure.reason + "; owner state rebuilt from this session's registrations", true});
            } catch (const std::exception& exception) {
                output.notices.push_back({ownerState.wstring(), 0, std::string(exception.what()) +
                    "; owner state rebuilt from this session's registrations", true});
            }
        }
        error.file = stateRoot;
        RegistryBuilder builder(std::move(ids), std::move(owners), generation, &output.notices);
        // A file that could not be read is a skipped source: an empty custom
        // text applies nothing, an absent native text keeps the compiled rows.
        CoreTexts texts;
        if (nativeSkillText) texts.nativeSkills = *nativeSkillText;
        if (nativePhaseText) texts.nativePhases = *nativePhaseText;
        if (routineText) texts.routines = *routineText;
        if (skills) texts.skills = *skills;
        if (phases) texts.phases = *phases;
        bool skillsApplied{}, phasesApplied{}, routinesApplied{}, nativeSkillsApplied{}, nativePhasesApplied{};
        ApplyAll(builder, registrations, texts, routineFile.wstring(), nativeSkillFile.wstring(),
            nativePhaseFile.wstring(), skillFile.wstring(), phaseFile.wstring(), false, output,
            &skillsApplied, &phasesApplied, &routinesApplied, &nativeSkillsApplied, &nativePhasesApplied);
        // Missing files are written only from a source that applied; a failed
        // legacy import is retried at the next load instead.
        if (missingNativeSkills && nativeSkillText && nativeSkillsApplied) {
            error.file = nativeSkillFile; WriteAtomic(nativeSkillFile, *nativeSkillText);
        }
        if (missingNativePhases && nativePhaseText && nativePhasesApplied) {
            error.file = nativePhaseFile; WriteAtomic(nativePhaseFile, *nativePhaseText);
        }
        if (missingRoutines && routineText && routinesApplied) { error.file = routineFile; WriteAtomic(routineFile, *routineText); }
        if (missingSkills && skills && skillsApplied) { error.file = skillFile; WriteAtomic(skillFile, *skills); }
        if (missingPhases && phases && phasesApplied) { error.file = phaseFile; WriteAtomic(phaseFile, *phases); }
        // Each ledger commits atomically before publication. If a later write
        // fails, earlier ledgers contain only reserved IDs, safely reusable on
        // retry. No registry is published and no assigned ID is lost or reused.
        error.file = skillState;
        WriteAtomic(skillState, ExportState(builder.ids, true));
        error.file = categoryState;
        WriteAtomic(categoryState, ExportCategories(builder.ids));
        error.file = phaseState;
        WriteAtomic(phaseState, ExportState(builder.ids, false));
        error.file = ownerState;
        WriteAtomic(ownerState, ExportOwners(builder.owners));
        result = builder.Finish(); error = {}; return true;
    } catch (const Failure& failure) { error.line = failure.line; error.reason = failure.reason; }
    catch (const std::exception& exception) { error.reason = exception.what(); }
    return false;
}

std::shared_ptr<const Registry> Snapshot() noexcept { return current.load(); }
void Publish(std::shared_ptr<const Registry> value) noexcept { current.store(std::move(value)); }
void Invalidate() noexcept { Publish({}); }
} // namespace world_overhaul::core::construction
