#include "registry/offline_content.h"
#include "registry/assets/catalogue_asset_registry.h"
#include "registry/assets/streetlight_orientation.h"
#include "registry/assets/dds_dimensions.h"

#include <Windows.h>

#include <algorithm>
#include <array>
#include <cerrno>
#include <charconv>
#include <cmath>
#include <cwchar>
#include <fstream>
#include <limits>
#include <iostream>
#include <stdexcept>
#include <map>
#include <set>
#include <sstream>
#include <tuple>
#include <unordered_set>

namespace wo_infrastructure::registry {
namespace {

InfrastructureIcon ConnectionMarker(const char* filename) {
    return {filename ? std::string("editor/screenmarks/") + filename : std::string{}, nullptr};
}

ConnectionTypeIcons ConnectionMarkers(const char* input, const char* output,
    const char* both, const bool swapOnReversedPreview = false) {
    return {ConnectionMarker(input), ConnectionMarker(output), ConnectionMarker(both),
        swapOnReversedPreview};
}

std::vector<ConnectionTypeDefinition> NativeConnectionTypes() {
    // SOVIET64.exe SHA-256:
    // 296644a9f207d609031fc2ae73fed2dcb34619a1d55a35d1c7b51965ce6841b8
    // analysis/buildings/BUILDING_CONNECTION_DEFINITION_RECORDS.md:
    // 14010E1F0 ordinary kinds; 1404029E0 icon paths; 1402BADE0 icon selection.
    // Native kinds seed the same identity namespace used by configured $KIND
    // values; managerId is separate metadata, not part of connection identity.
    // Names retain the native directive-family spelling (including ELETRIC).
    return {
        {L"ROAD", 0, ConnectionMarkers("roadconnection3.png", "roadconnection2.png", "roadconnection.png", true)},
        {L"RAIL", 1, ConnectionMarkers("railconnection3.png", "railconnection2.png", "railconnection.png"), {}, L"rail_concrete", 1},
        {L"PEDESTRIAN", 2, ConnectionMarkers(nullptr, nullptr, "pedestrianconnection.png")},
        {L"CONNECTION", 3, ConnectionMarkers(nullptr, nullptr, "factoryconnection.png")},
        {L"PIPE", 4, ConnectionMarkers("pipe_input.png", "pipe_output.png", nullptr)},
        {L"CONVEYOR", 6, ConnectionMarkers("conveyor_input.png", "conveyor_output.png", nullptr)},
        {L"ELETRIC_HIGH", 7, ConnectionMarkers("eletric_input2.png", "eletric_output2.png", "eletric_output.png")},
        {L"ELETRIC_LOW", 8, ConnectionMarkers("eletric_input2.png", "eletric_output2.png", "eletric_output.png")},
        {L"CABLEWAY", 9, ConnectionMarkers(nullptr, nullptr, "cablewayconnection.png")},
        {L"AIRROAD", 10, ConnectionMarkers(nullptr, nullptr, "airconnection.png")},
        {L"HEATING_SMALL", 11, ConnectionMarkers(nullptr, nullptr, "heating_small.png")},
        {L"HEATING_BIG", 12, ConnectionMarkers(nullptr, nullptr, "heating_big.png")},
        {L"STEAM", 15, ConnectionMarkers("steam_input.png", "steam_output.png", nullptr)},
        {L"BULK", 16, ConnectionMarkers("bulk_input.png", "bulk_output.png", nullptr)},
        {L"FENCE", 17, ConnectionMarkers(nullptr, nullptr, "fence.png")},
        {L"WATERPIPE", 19, ConnectionMarkers("water_input.png", "water_output.png", nullptr)},
        {L"SEWAGE", 20, ConnectionMarkers("sewage_input.png", "sewage_output.png", nullptr)},
    };
}

struct ParsedFile {
    fs::path path;
    std::vector<Directive> directives;
};

// Keep lane recognition, catalogue selection and equipment validation in sync.
struct LaneKind {
    std::wstring_view token;
    bool rails{};
    bool trolleybuses{};
    bool overheadWire{};
};
constexpr std::array<LaneKind, 5> LaneKinds{{
    {L"LANE"},
    {L"LANE_SPECIAL_TRAM", true, false, true},
    {L"LANE_SPECIAL_TRAM_UNWIRED", true, false, false},
    {L"LANE_SPECIAL_TROLLEY", false, true, true},
    {L"LANE_SPECIAL_DIVIDER"},
}};
const LaneKind* FindLaneKind(const std::wstring_view token) noexcept {
    const auto found = std::ranges::find(LaneKinds, token, &LaneKind::token);
    return found == LaneKinds.end() ? nullptr : &*found;
}

struct DefinitionDraft {
    InfrastructureDomain domain{};
    DefinitionSource source{};
    bool isNative{};
    fs::path file;
    fs::path directory;
    // Launcher preview only: generated unsaved bridge assets overlay the logical
    // definition folder without changing installed files or runtime resolution.
    fs::path previewAssetDirectory;
    std::vector<Directive> directives;
    std::vector<Directive> authoredDirectives;
    std::vector<LoadedAsset> catalogueAssets;
    std::unordered_map<std::wstring, CatalogueAssetReference> catalogueReferences;
    std::unordered_map<std::wstring, float> catalogueVerticalOffsets;
    // Selected pole data, indexed before the lowered lane blocks are parsed.
    std::unordered_map<std::size_t, float> catalogueWireHeights;
    std::unordered_map<std::wstring, float> catalogueOverlayWidths;
    // Catalogue lamps (colour and strength) for generated LAMP directives, keyed by
    // their selector's source line. Authored LAMP directives keep white, strength 1.
    std::unordered_map<std::size_t, std::vector<RepeatedObjectLightPoint>> catalogueLamps;
    std::unordered_map<std::size_t, SeasonalMaterialVariants> catalogueSeasonalMaterials;
    std::vector<ConstructionPhase> catalogueConstruction;
    std::optional<std::vector<ConstructionPhase>> catalogueFullConstruction;
    std::unordered_set<std::size_t> catalogueSourceLines;
    std::wstring internalName;
    std::wstring displayName;
    std::wstring category;
    std::wstring subcategory;
    std::wstring researchId;
    std::wstring railClassName;
    std::optional<int> requiredYear;
    std::optional<int> nativeMainType;
    std::optional<int> nativeSubType;
    bool identityRejected{};
    bool disabled{};
    bool placeable{true};
    float costBuildModify{1.0f};
    std::vector<ConstructionPhase> phases;
    struct LaneDraft {
        std::wstring kind;
        float widthMeters{};
        std::wstring direction;
        std::vector<std::wstring> supports;
        std::vector<std::wstring> crossing;
        std::wstring surfaceName;
        std::size_t surfaceLine{};
        std::wstring poleModelName;
        std::wstring polePosition{L"LEFT"};
        bool polePositionSet{};
        std::optional<float> poleRotationDegrees;
        std::optional<float> poleSpacingMeters;
        std::optional<float> poleStartSpacingMeters;
        std::wstring poleMaterialName;
        std::wstring wiresTextureName;
        std::size_t poleModelLine{};
        std::size_t poleMaterialLine{};
        std::size_t wiresTextureLine{};
        bool supportsTrams{};
        bool supportsTrolleybuses{};
        bool overheadWire{};
        bool supportsRoadMarkings{true};
        bool widthSet{};
        bool directionSet{};
        bool surfaceSet{};
        bool supportsSet{};
        bool crossingSet{};
        bool noMarkingsSet{};
        int renderChannel{1};
        bool renderChannelSet{};
    };
    std::vector<LaneDraft> lanes;
    struct RoadLinePlacementDraft {
        std::wstring profileName;
        std::size_t boundaryIndex{};
        std::size_t line{};
    };
    std::vector<RoadLinePlacementDraft> roadLinePlacements;
    std::optional<InfrastructureDomainData> domainData;
    struct RepeatedObjectDraft {
        struct LightPointDraft {
            Float3 offsetMeters;
            float radiusMeters{};
            LampColorRgb color;
            float strength{MinimumLampStrength};
            bool offsetXSet{};
            bool offsetYSet{};
            bool offsetZSet{};
            bool radiusSet{};
        };

        RepeatedObjectKind kind{};
        std::size_t laneIndex{};
        std::size_t sourceLine{};
        std::wstring position;
        float offsetMeters{};
        float spacingMeters{};
        std::optional<float> startSpacingMeters;
        std::optional<float> rotationDegrees;
        std::optional<float> turnRate;
        std::wstring modelName;
        std::wstring materialName;
        std::size_t modelLine{};
        std::size_t materialLine{};
        bool offsetSet{};
        bool spacingSet{};
        std::vector<LightPointDraft> lightPoints;
        std::wstring treeType;
        std::optional<int> size;
        std::optional<int> growth;
    };
    std::vector<RepeatedObjectDraft> repeatedObjects;
};

// The identity is declared in the file, never allocated: every definition in a mod `native` folder, and
// every `$IS_NATIVE` base-game replacement. `$IS_NATIVE` itself only decides edit-vs-add of the base-game
// tool card. Fences keep their own rules (folder-native fences without the token use the custom fence pass).
bool DeclaresFixedIdentity(const DefinitionDraft& draft) noexcept {
    return draft.isNative ||
        (draft.source == DefinitionSource::Native && draft.domain != InfrastructureDomain::Fences);
}

struct Ledger {
    bool valid{true};
    fs::path path;
    std::wstring recordToken;
    bool roadsFormat{};
    std::vector<std::pair<std::wstring, InfrastructureIdentity>> records;
    std::wstring originalText;
    std::vector<std::pair<std::wstring, InfrastructureIdentity>> additions;
    // Explicit custom fence IDs block automatic allocation before asset loading,
    // but are persisted only if their definition is successfully published.
    std::vector<std::pair<std::wstring, InfrastructureIdentity>> reservations;
};

struct IdentityKeyHash {
    std::size_t operator()(const InfrastructureIdentity& value) const noexcept {
        std::size_t hash = static_cast<std::uint32_t>(value.manager);
        hash = hash * 1315423911u + static_cast<std::uint32_t>(value.mainType);
        hash = hash * 1315423911u + static_cast<std::uint32_t>(value.subType);
        return hash;
    }
};

std::wstring Trim(std::wstring_view value) {
    constexpr std::wstring_view whitespace = L" \t\r\n";
    const std::size_t first = value.find_first_not_of(whitespace);
    if (first == std::wstring_view::npos) return {};
    const std::size_t last = value.find_last_not_of(whitespace);
    return std::wstring(value.substr(first, last - first + 1));
}

std::wstring Upper(std::wstring value) {
    for (wchar_t& character : value) {
        if (character >= L'a' && character <= L'z') {
            character = static_cast<wchar_t>(character - L'a' + L'A');
        }
    }
    return value;
}

std::wstring RoadMarkingKey(const std::wstring_view semanticName,
    const std::uint16_t rotationDegrees) {
    return Upper(std::wstring(semanticName)) + L"#" +
        std::to_wstring(rotationDegrees);
}

std::wstring Lower(std::wstring value) {
    for (wchar_t& character : value) {
        if (character >= L'A' && character <= L'Z') {
            character = static_cast<wchar_t>(character - L'A' + L'a');
        }
    }
    return value;
}

std::optional<std::wstring_view> RequiredAssetExtension(
    const std::wstring_view token) {
    if (token == L"PRIMARY_MODEL_SIDE" || token == L"SECONDARY_MODEL_SIDE") return L".nmf";
    if (token == L"PRIMARY_MATERIAL_SIDE" || token == L"SECONDARY_MATERIAL_SIDE") return L".mtl";
    if (token == L"TEXTURE" || token.ends_with(L"_TEXTURE")) return L".dds";
    if (token == L"MATERIAL" || token.ends_with(L"_MATERIAL")) return L".mtl";
    if (token == L"MODEL" || token.ends_with(L"_MODEL")) return L".nmf";
    return std::nullopt;
}

template <std::size_t Size>
bool IsAllowedValue(const std::wstring_view value,
    const std::array<std::wstring_view, Size>& allowed) {
    return std::find(allowed.begin(), allowed.end(), value) != allowed.end();
}

template <std::size_t Size>
bool NormalizeClosedList(const Directive& directive,
    const std::array<std::wstring_view, Size>& allowed,
    std::vector<std::wstring>& output, std::wstring& error) {
    if (directive.arguments.empty()) {
        error = L"expects at least one value";
        return false;
    }
    std::unordered_set<std::wstring> unique;
    output.clear();
    output.reserve(directive.arguments.size());
    for (const auto& argument : directive.arguments) {
        std::wstring value = Upper(argument);
        if (!IsAllowedValue(value, allowed)) {
            error = L"contains unsupported value " + value;
            return false;
        }
        if (!unique.insert(value).second) {
            error = L"contains duplicate value " + value;
            return false;
        }
        output.push_back(std::move(value));
    }
    if (unique.contains(L"NONE") && unique.size() != 1) {
        error = L"cannot combine NONE with another value";
        return false;
    }
    return true;
}

std::optional<std::wstring> ReadUtf8Text(const fs::path& path) {
    std::ifstream stream(path, std::ios::binary);
    if (!stream) return std::nullopt;
    const std::string bytes((std::istreambuf_iterator<char>(stream)), {});
    std::size_t offset = 0;
    if (bytes.size() >= 3 && static_cast<unsigned char>(bytes[0]) == 0xef &&
        static_cast<unsigned char>(bytes[1]) == 0xbb &&
        static_cast<unsigned char>(bytes[2]) == 0xbf) {
        offset = 3;
    }
    if (offset == bytes.size()) return std::wstring{};
    if (bytes.size() - offset > static_cast<std::size_t>((std::numeric_limits<int>::max)())) {
        return std::nullopt;
    }
    const int byteCount = static_cast<int>(bytes.size() - offset);
    const int length = MultiByteToWideChar(CP_UTF8, MB_ERR_INVALID_CHARS,
        bytes.data() + offset, byteCount, nullptr, 0);
    if (length <= 0) return std::nullopt;
    std::wstring result(static_cast<std::size_t>(length), L'\0');
    if (!MultiByteToWideChar(CP_UTF8, MB_ERR_INVALID_CHARS,
            bytes.data() + offset, byteCount, result.data(), length)) {
        return std::nullopt;
    }
    return result;
}

std::string ToUtf8(const std::wstring& value) {
    if (value.empty()) return {};
    const int size = WideCharToMultiByte(CP_UTF8, WC_ERR_INVALID_CHARS,
        value.data(), static_cast<int>(value.size()), nullptr, 0, nullptr, nullptr);
    if (size <= 0) return {};
    std::string result(static_cast<std::size_t>(size), '\0');
    if (!WideCharToMultiByte(CP_UTF8, WC_ERR_INVALID_CHARS, value.data(),
            static_cast<int>(value.size()), result.data(), size, nullptr, nullptr)) {
        return {};
    }
    return result;
}

std::vector<std::wstring> Tokenize(std::wstring_view line, bool& valid) {
    valid = true;
    std::vector<std::wstring> result;
    std::wstring current;
    bool quoted = false;
    for (std::size_t index = 0; index < line.size(); ++index) {
        const wchar_t character = line[index];
        if (character == L'"') {
            quoted = !quoted;
            continue;
        }
        if (!quoted && (character == L' ' || character == L'\t')) {
            if (!current.empty()) {
                result.push_back(std::move(current));
                current.clear();
            }
            continue;
        }
        current.push_back(character);
    }
    if (quoted) valid = false;
    if (!current.empty()) result.push_back(std::move(current));
    return result;
}

void Issue(std::vector<RegistryIssue>& issues, const fs::path& file,
    const std::size_t line, std::wstring message) {
    issues.push_back({file, line, std::move(message)});
}

void DebugIssue(std::vector<RegistryIssue>& issues, const fs::path& file,
    const std::size_t line, std::wstring message) {
    issues.push_back({file, line, std::move(message), RegistryIssueSeverity::Debug});
}

// R15: the native fence factor of the retired FENCE_MESH_QUANTITY basis (1403BED90 manager 15: record count * 0.15).
constexpr float LegacyFenceMeshQuantityScale = 0.15f;

bool ValidateDefinitionAssetExtensions(const ParsedFile& parsed,
    const std::wstring_view internalName, std::vector<RegistryIssue>& issues,
    const std::unordered_set<std::size_t>& catalogueLines = {}) {
    for (const auto& directive : parsed.directives) {
        if (catalogueLines.contains(directive.line)) continue;
        if (directive.token == L"SURFACE_TEXTURE") {
            for (const auto& argument : directive.arguments) {
                const std::wstring actual = Lower(fs::path(argument).extension().wstring());
                if (actual == L".dds" || actual == L".mtl") continue;
                Issue(issues, parsed.path, directive.line,
                    std::wstring(internalName) + L" -> " + directive.token +
                    L" expects a .dds or .mtl file, got " + argument);
                return false;
            }
            continue;
        }
        const auto required = RequiredAssetExtension(directive.token);
        if (!required) continue;
        for (const auto& argument : directive.arguments) {
            const std::wstring actual = Lower(fs::path(argument).extension().wstring());
            if (actual == *required) continue;
            Issue(issues, parsed.path, directive.line,
                std::wstring(internalName) + L" -> " + directive.token +
                L" expects a " + std::wstring(*required) + L" file, got " + argument);
            return false;
        }
    }
    return true;
}

std::optional<ParsedFile> ParseDirectiveFile(const fs::path& path,
    std::vector<RegistryIssue>& issues, const bool recoverMalformedDirectives = false,
    const bool railProfileNameComments = false) {
    const auto content = ReadUtf8Text(path);
    if (!content) {
        Issue(issues, path, 0, L"file is missing, unreadable, or not valid UTF-8");
        return std::nullopt;
    }
    ParsedFile result{path, {}};
    std::wistringstream stream(*content);
    std::wstring raw;
    std::size_t lineNumber = 0;
    while (std::getline(stream, raw)) {
        ++lineNumber;
        std::wstring line = Trim(raw);
        if (line.empty() || line.front() == L'#') continue;
        if (line.front() != L'$') {
            Issue(issues, path, lineNumber, L"expected a $DIRECTIVE or full-line # comment");
            if (recoverMalformedDirectives) {
                result.directives.push_back({{}, {}, lineNumber});
                continue;
            }
            return std::nullopt;
        }
        // Only rail-profile $NAME shares the launcher's lossless setting-line
        // comment syntax. Other definition/profile directives retain their
        // existing grammar; quoted comment characters belong to the label.
        if (railProfileNameComments &&
            Upper(line.substr(0, line.find_first_of(L" \t"))) == L"$NAME") {
            bool quoted = false;
            for (std::size_t index = 0; index < line.size(); ++index) {
                if (line[index] == L'"') quoted = !quoted;
                if (!quoted && (line[index] == L'#' || line[index] == L';' ||
                    (line[index] == L'/' && index + 1 < line.size() && line[index + 1] == L'/'))) {
                    line.resize(index);
                    break;
                }
            }
        }
        bool valid = false;
        auto values = Tokenize(line, valid);
        if (!valid || values.empty() || values.front().size() < 2) {
            Issue(issues, path, lineNumber, L"malformed directive or unterminated quote");
            if (recoverMalformedDirectives) {
                result.directives.push_back({{}, {}, lineNumber});
                continue;
            }
            return std::nullopt;
        }
        Directive directive;
        directive.token = Upper(values.front().substr(1));
        directive.line = lineNumber;
        directive.arguments.assign(std::make_move_iterator(values.begin() + 1),
            std::make_move_iterator(values.end()));
        result.directives.push_back(std::move(directive));
    }
    return result;
}

std::vector<std::wstring> DiscoverDeclaredInternalNames(const fs::path& path) {
    std::vector<std::wstring> result;
    const auto content = ReadUtf8Text(path);
    if (!content) return result;

    std::wistringstream stream(*content);
    std::wstring raw;
    while (std::getline(stream, raw)) {
        const std::wstring line = Trim(raw);
        if (line.empty() || line.front() != L'$') continue;
        bool valid = false;
        const auto values = Tokenize(line, valid);
        if (!valid || values.size() != 2 ||
            Upper(values.front()) != L"$INTERNAL_NAME" || values[1].empty()) {
            continue;
        }
        result.push_back(values[1]);
    }
    return result;
}

std::optional<float> ParseFloat(const std::wstring& value) {
    if (value.empty()) return std::nullopt;
    errno = 0;
    wchar_t* end = nullptr;
    const float parsed = wcstof(value.c_str(), &end);
    if (errno == ERANGE || end == value.c_str() || *end != L'\0' || !std::isfinite(parsed)) {
        return std::nullopt;
    }
    return parsed;
}

void LoadBuilderConstants(const fs::path& path, std::vector<BuilderConstant>& output,
    std::vector<RegistryIssue>& issues) {
    // The file holds optional overrides of the shipped defaults (builder_constants.h): a missing file is not an error,
    // and a malformed or duplicate line is reported and skipped while the other lines still apply. Never rewritten.
    std::error_code error;
    const bool exists = fs::exists(path, error);
    if (error) {
        Issue(issues, path, 0, L"builder constants cannot be inspected; shipped defaults used");
        return;
    }
    if (!exists) {
        DebugIssue(issues, path, 0, L"builder_constants.ini not present; shipped defaults used");
        return;
    }
    // Recovering parse: a line that is not a directive arrives as an empty-token directive (already reported).
    const auto parsed = ParseDirectiveFile(path, issues, true);
    if (!parsed) return;
    std::vector<BuilderConstant> candidate;
    candidate.reserve(parsed->directives.size());
    std::unordered_set<std::wstring> seen;
    for (const auto& directive : parsed->directives) {
        if (directive.token.empty()) continue;
        const auto isLetter = [](wchar_t character) {
            return character >= L'A' && character <= L'Z';
        };
        const auto& key = directive.token;
        const bool validKey = !key.empty() && (isLetter(key.front()) || key.front() == L'_') &&
            std::all_of(key.begin(), key.end(), [&](wchar_t character) {
                return isLetter(character) || character == L'_' ||
                    (character >= L'0' && character <= L'9');
            });
        const auto fail = [&](std::wstring reason) {
            Issue(issues, path, directive.line, L"builder_constants -> $" + key +
                L" " + reason + L"; line skipped");
        };
        if (!validKey) {
            fail(L"key must match [A-Z_][A-Z0-9_]* (case-insensitive)");
            continue;
        }
        if (!seen.insert(key).second) {
            fail(L"is duplicated");
            continue;
        }
        if (directive.arguments.size() != 1 || directive.arguments.front().empty()) {
            fail(L"expects one finite numeric value");
            continue;
        }
        const auto& argument = directive.arguments.front();
        wchar_t* end{};
        errno = 0;
        const double value = wcstod(argument.c_str(), &end);
        if (errno == ERANGE || end == argument.c_str() || *end != L'\0' || !std::isfinite(value)) {
            fail(L"has an invalid finite numeric value: " + argument);
            continue;
        }
        candidate.push_back({key, value});
    }
    output = std::move(candidate);
}

std::optional<int> ParseInt(const std::wstring& value) {
    if (value.empty()) return std::nullopt;
    errno = 0;
    wchar_t* end = nullptr;
    const long parsed = wcstol(value.c_str(), &end, 10);
    if (errno == ERANGE || end == value.c_str() || *end != L'\0' ||
        parsed < (std::numeric_limits<int>::min)() || parsed > (std::numeric_limits<int>::max)()) {
        return std::nullopt;
    }
    return static_cast<int>(parsed);
}

bool IsBareFilename(const std::wstring& value) {
    const fs::path path(value);
    return !value.empty() && !path.is_absolute() && !path.has_root_name() &&
        !path.has_root_directory() && path == path.filename() && value != L"." && value != L"..";
}

void LoadConfiguredConnectionTypes(const RegistryBuildPaths& paths,
    std::vector<ConnectionTypeDefinition>& output, std::vector<RegistryIssue>& issues) {
    const fs::path root = paths.configRoot / L"connections";
    std::error_code ec;
    if (!fs::exists(root, ec) && !ec) return; // Optional, native types remain available.
    if (ec || !fs::is_directory(root, ec)) {
        Issue(issues, root, 0, L"connections -> cannot inspect definition directory");
        return;
    }
    std::vector<fs::path> directories;
    for (fs::directory_iterator it(root, ec), end; !ec && it != end; it.increment(ec)) {
        if (it->is_directory(ec)) directories.push_back(it->path());
        if (ec) break;
    }
    if (ec) {
        Issue(issues, root, 0, L"connections -> definition discovery failed");
        return;
    }
    std::sort(directories.begin(), directories.end());
    std::unordered_set<std::wstring> names;
    std::unordered_set<std::uint32_t> kinds;
    for (const auto& type : output) {
        names.insert(Upper(type.internalName));
        kinds.insert(type.kind);
        if (type.internalName == L"AIRROAD") names.insert(L"AIRPLANE");
    }
    for (const auto& directory : directories) {
        ec.clear();
        std::vector<fs::path> files;
        for (fs::directory_iterator it(directory, ec), end; !ec && it != end; it.increment(ec)) {
            if (it->is_regular_file(ec) && Lower(it->path().extension().wstring()) == L".ini" &&
                Lower(it->path().filename().wstring()) != L"desktop.ini") files.push_back(it->path());
            if (ec) break;
        }
        if (ec || files.size() != 1) {
            Issue(issues, directory, 0, L"connections -> expected exactly one immediate INI file per connection directory");
            continue;
        }
        const auto parsed = ParseDirectiveFile(files.front(), issues);
        if (!parsed) continue;
        ConnectionTypeDefinition candidate;
        candidate.definitionFile = parsed->path;
        std::unordered_set<std::wstring> seen;
        bool valid = true;
        const auto fail = [&](std::size_t line, std::wstring message) {
            Issue(issues, parsed->path, line, L"connection type -> " + message);
            valid = false;
        };
        for (const auto& directive : parsed->directives) {
            const auto& token = directive.token;
            if (token != L"KIND" && token != L"INTERNAL_NAME" && token != L"MANAGER_ID" &&
                token != L"ICON_INPUT" && token != L"ICON_OUTPUT" &&
                token != L"ICON_BOTH" && token != L"INTERNAL_CONNECTION") {
                fail(directive.line, L"unknown token $" + token);
                continue;
            }
            if (!seen.insert(token).second) {
                fail(directive.line, L"duplicate token $" + token);
                continue;
            }
            if (directive.arguments.size() != 1 || directive.arguments.front().empty()) {
                fail(directive.line, L"$" + token + L" expects one non-empty value");
                continue;
            }
            const auto& value = directive.arguments.front();
            if (value.find(L'\0') != std::wstring::npos) {
                fail(directive.line, L"$" + token + L" contains a NUL character");
                continue;
            }
            if (token == L"INTERNAL_NAME") {
                candidate.internalName = Upper(value);
                const auto letter = [](wchar_t c) { return c >= L'A' && c <= L'Z'; };
                if (!(letter(candidate.internalName.front()) || candidate.internalName.front() == L'_') ||
                    !std::all_of(candidate.internalName.begin(), candidate.internalName.end(), [&](wchar_t c) {
                        return letter(c) || (c >= L'0' && c <= L'9') || c == L'_';
                    })) fail(directive.line, L"$INTERNAL_NAME expects [A-Z_][A-Z0-9_]* (case-insensitive)");
            } else if (token == L"INTERNAL_CONNECTION") {
                // This references a definition, not another connection type.
                // Definition lookup preserves case, unlike connection names.
                candidate.internalConnection = value;
            } else if (token == L"KIND" || token == L"MANAGER_ID") {
                const auto number = ParseInt(value);
                if (!number || *number < 0) {
                    fail(directive.line, L"$" + token + L" expects a nonnegative 32-bit signed integer");
                    continue;
                }
                if (token == L"KIND") candidate.kind = static_cast<std::uint32_t>(*number);
                else candidate.managerId = *number;
            } else {
                if (!IsBareFilename(value) || Lower(fs::path(value).extension().wstring()) != L".png") {
                    fail(directive.line, L"$" + token + L" expects a local PNG filename");
                    continue;
                }
                ec.clear();
                const auto canonicalDirectory = fs::weakly_canonical(directory, ec);
                if (ec) {
                    fail(directive.line, L"$" + token + L" cannot resolve its definition directory");
                    continue;
                }
                const auto file = fs::weakly_canonical(directory / value, ec);
                if (ec || file.parent_path() != canonicalDirectory || !fs::is_regular_file(file, ec) || ec ||
                    fs::file_size(file, ec) == 0 || ec) {
                    fail(directive.line, L"$" + token + L" -> missing, empty or nonlocal PNG: " + value);
                    continue;
                }
                const auto relative = file.lexically_relative(paths.mediaRoot);
                if (relative.empty() || relative.is_absolute()) {
                    fail(directive.line, L"$" + token + L" cannot form a MediaRoot-relative path: " + value);
                    continue;
                }
                auto& icon = token == L"ICON_INPUT" ? candidate.icons.input :
                    token == L"ICON_OUTPUT" ? candidate.icons.output : candidate.icons.both;
                icon.relativePath = ToUtf8(relative.generic_wstring());
                if (icon.relativePath.empty()) fail(directive.line, L"$" + token + L" path cannot be encoded as UTF-8");
            }
        }
        for (const auto* required : {L"KIND", L"INTERNAL_NAME"}) {
            if (!seen.contains(required)) fail(0, L"missing required $" + std::wstring(required));
        }
        if (candidate.icons.input.relativePath.empty() && candidate.icons.output.relativePath.empty() &&
            candidate.icons.both.relativePath.empty()) fail(0, L"at least one valid $ICON_INPUT, $ICON_OUTPUT or $ICON_BOTH is required");
        if (!valid) continue;
        if (names.contains(candidate.internalName)) {
            fail(0, L"duplicate internal name: " + candidate.internalName);
        }
        if (kinds.contains(candidate.kind)) fail(0, L"duplicate connection kind: " + std::to_wstring(candidate.kind));
        if (!valid) continue;
        names.insert(candidate.internalName);
        kinds.insert(candidate.kind);
        output.push_back(std::move(candidate));
    }
}

std::optional<InfrastructureDomain> DomainFromRelative(const fs::path& relative) {
    if (relative.empty()) return std::nullopt;
    const std::wstring root = Lower(relative.begin()->wstring());
    if (root == L"roads") return InfrastructureDomain::Roads;
    if (root == L"road_bridges") return InfrastructureDomain::RoadBridges;
    if (root == L"rails") return InfrastructureDomain::Rails;
    if (root == L"rail_bridges") return InfrastructureDomain::RailBridges;
    if (root == L"footpaths") return InfrastructureDomain::Footpaths;
    if (root == L"foot_bridges") return InfrastructureDomain::FootBridges;
    if (root == L"foot_tunnels") return InfrastructureDomain::FootTunnels;
    if (root == L"electricity") return InfrastructureDomain::Electricity;
    if (root == L"pipes") return InfrastructureDomain::WaterSewage;
    if (root == L"heating") return InfrastructureDomain::Heating;
    if (root == L"fences") return InfrastructureDomain::Fences;
    if (root == L"road_tunnels") return InfrastructureDomain::RoadTunnels;
    if (root == L"factory_connections") return InfrastructureDomain::FactoryConnections;
    if (root == L"conveyors") return InfrastructureDomain::Conveyors;
    if (root == L"industrial_pipes") return InfrastructureDomain::IndustrialPipes;
    if (root == L"cableways") return InfrastructureDomain::Cableways;
    if (root == L"airports") return InfrastructureDomain::Airports;
    return std::nullopt;
}

bool ContainsPathPart(const fs::path& path, std::wstring_view wanted) {
    for (const auto& part : path) {
        if (Lower(part.wstring()) == wanted) return true;
    }
    return false;
}

void AppendDefinitionFiles(const fs::path& sourceRoot,
    std::vector<fs::path>& output, std::vector<RegistryIssue>& issues) {
    std::error_code error;
    if (!fs::is_directory(sourceRoot, error)) return;

    std::vector<fs::path> sourceFiles;
    std::vector<fs::path> definitionDirectories;
    for (fs::directory_iterator it(sourceRoot,
             fs::directory_options::skip_permission_denied, error), end;
         it != end; it.increment(error)) {
        if (error) {
            Issue(issues, sourceRoot, 0,
                L"definition discovery encountered a filesystem error");
            error.clear();
            continue;
        }
        if (it->is_regular_file(error) &&
            Lower(it->path().extension().wstring()) == L".ini" &&
            Lower(it->path().filename().wstring()) != L"desktop.ini") {
            sourceFiles.push_back(it->path().lexically_normal());
        } else if (it->is_directory(error)) {
            definitionDirectories.push_back(it->path().lexically_normal());
        }
        error.clear();
    }

    std::sort(sourceFiles.begin(), sourceFiles.end());
    std::sort(definitionDirectories.begin(), definitionDirectories.end());
    output.insert(output.end(), sourceFiles.begin(), sourceFiles.end());

    for (const auto& directory : definitionDirectories) {
        // The immediate child directory is the definition boundary. The INI
        // filename is deliberately not part of the definition contract.
        std::vector<fs::path> iniFiles;
        for (fs::directory_iterator it(directory,
                 fs::directory_options::skip_permission_denied, error), end;
             it != end; it.increment(error)) {
            if (error) {
                Issue(issues, directory, 0,
                    L"definition discovery encountered a filesystem error");
                error.clear();
                continue;
            }
            if (it->is_regular_file(error) &&
                Lower(it->path().extension().wstring()) == L".ini" &&
                Lower(it->path().filename().wstring()) != L"desktop.ini") {
                iniFiles.push_back(it->path().lexically_normal());
            }
            error.clear();
        }
        if (iniFiles.size() == 1) {
            output.push_back(std::move(iniFiles.front()));
        } else if (iniFiles.size() > 1) {
            Issue(issues, directory, 0,
                L"definition directory contains multiple INI files; expected exactly one");
        }
    }
}

std::vector<fs::path> DiscoverDefinitions(const fs::path& configRoot,
    std::vector<RegistryIssue>& issues) {
    std::vector<fs::path> result;
    std::error_code error;
    if (!fs::is_directory(configRoot, error)) {
        Issue(issues, configRoot, 0, L"infrastructure configuration root does not exist");
        return result;
    }

    static constexpr std::array<std::wstring_view, 19> familyRoots{
        L"roads", L"road_bridges", L"rails", L"rail_bridges", L"footpaths",
        L"foot_bridges", L"foot_tunnels",
        L"electricity/high_voltage", L"electricity/low_voltage",
        L"pipes/water", L"pipes/sewage", L"heating", L"fences",
        L"road_tunnels", L"factory_connections", L"conveyors", L"industrial_pipes", L"cableways", L"airports",
    };

    // Source tier is the primary ordering key. A native definition therefore
    // always claims its internal name before any custom definition can do so.
    for (const std::wstring_view source : {L"native", L"custom"}) {
        for (const std::wstring_view family : familyRoots) {
            AppendDefinitionFiles(configRoot / fs::path(family) / fs::path(source),
                result, issues);
        }
    }
    return result;
}

const Directive* First(const std::vector<Directive>& directives, std::wstring_view token) {
    const auto found = std::find_if(directives.begin(), directives.end(),
        [token](const Directive& item) { return item.token == token; });
    return found == directives.end() ? nullptr : &*found;
}

#include "registry/family_profile_parser.inl"

// Return false only for directives handled by the rest of the profile reader.
bool ReadRailDynamics(const Directive& directive, RailDynamicsDefinition& d, bool& invalid,
    const fs::path& path, const std::wstring& className, std::vector<RegistryIssue>& issues) {
    const auto& token = directive.token;
    const auto& args = directive.arguments;
    auto reject = [&](const wchar_t* reason) {
        Issue(issues, path, directive.line, className + L" -> $" + token + L" " + reason);
        invalid = true;
    };
    auto scalar = [&](std::optional<float>& field, bool allowZero, bool fraction = false) {
        const auto value = args.size() == 1 ? ParseFloat(args[0]) : std::nullopt;
        if (field) reject(L"may occur only once");
        else if (!value || (allowZero ? *value < 0 : *value <= 0) || (fraction && *value > 1))
            reject(fraction ? L"expects a number above zero and at most one" :
                allowZero ? L"expects one nonnegative number" : L"expects one positive number");
        else field = *value;
    };
    if (token == L"ADHESION") scalar(d.adhesion, false);
    else if (token == L"AIR_DRAG") scalar(d.airDrag, true);
    else if (token == L"CURVE_TOLERANCE") scalar(d.curveTolerance, false, true);
    else if (token == L"EMERGENCY_BRAKE") scalar(d.emergencyBrake, false);
    else if (token == L"STATION_SPEED") scalar(d.stationSpeedKmh, false);
    else if (token == L"STOP_RELEASE_SPEED") scalar(d.stopReleaseSpeedKmh, false);
    else if (token == L"GRADE_FORCE") scalar(d.gradeForce, true);
    else if (token == L"ROLLING_RESISTANCE") {
        const auto a = args.size() == 2 ? ParseFloat(args[0]) : std::nullopt;
        const auto b = args.size() == 2 ? ParseFloat(args[1]) : std::nullopt;
        if (d.rollingResistanceA) reject(L"may occur only once");
        else if (!a || !b || *a < 0 || *b < 0) reject(L"expects two nonnegative coefficients");
        else { d.rollingResistanceA = *a; d.rollingResistanceB = *b; }
    } else if (token == L"SERVICE_BRAKE") {
        const auto passenger = args.empty() ? std::nullopt : ParseFloat(args[0]);
        const auto freight = args.size() == 2 ? ParseFloat(args[1]) : passenger;
        if (d.servicePassengerBrake) reject(L"may occur only once");
        else if (args.size() > 2 || !passenger || !freight || *passenger <= 0 || *freight <= 0)
            reject(L"expects a positive passenger brake rate and an optional positive freight rate");
        else { d.servicePassengerBrake = *passenger; d.serviceFreightBrake = *freight; }
    } else return false;
    return true;
}

bool LoadRailClasses(const fs::path& path, std::vector<RailClassDefinition>& output,
    std::vector<RegistryIssue>& issues) {
    // Rail profiles are independent blocks. Preserve malformed-line markers so
    // their owner is rejected, while a later class boundary can resynchronize.
    const auto parsed = ParseDirectiveFile(path, issues, true, true);
    if (!parsed) return false;

    struct Draft {
        RailClassDefinition value;
        bool gauge{};
        bool trackWidth{};
        bool minimumRadius{};
        bool maximumGrade{};
        bool vehicleGroup{};
        bool serviceGroup{};
        bool placementMode{};
        bool invalid{};
        std::size_t startLine{};
        std::unordered_set<std::wstring> optionalFields;
    };
    std::optional<Draft> active;
    std::unordered_map<std::wstring, std::size_t> names;
    for (const auto& directive : parsed->directives) {
        if (directive.token == L"RAIL_CLASS_PROFILE") {
            if (active) {
                Issue(issues, path, directive.line,
                    active->value.internalName + L" -> unterminated rail-class block from line " +
                    std::to_wstring(active->startLine) + L"; discarded at next $RAIL_CLASS_PROFILE");
            }
            active.emplace();
            active->startLine = directive.line;
            if (directive.arguments.size() != 1 || directive.arguments.front().empty()) {
                Issue(issues, path, directive.line, L"$RAIL_CLASS_PROFILE expects one non-empty class name; block rejected");
                active->value.internalName = L"<invalid rail class>";
                active->invalid = true;
                continue;
            }
            active->value.internalName = Upper(directive.arguments.front());
            const auto [existing, inserted] = names.emplace(active->value.internalName, directive.line);
            if (!inserted) {
                Issue(issues, path, directive.line,
                    L"ambiguous duplicate rail class: " + active->value.internalName +
                    L"; first declared at line " + std::to_wstring(existing->second) +
                    L"; all declarations of this name suppressed");
                std::erase_if(output, [&](const auto& value) {
                    return value.internalName == active->value.internalName;
                });
                active->invalid = true;
            }
            continue;
        }
        if (directive.token == L"RAIL_CLASS_PROFILE_ADD") {
            if (!active) {
                Issue(issues, path, directive.line, L"$RAIL_CLASS_PROFILE_ADD has no active rail-class block");
                continue;
            }
            if (!directive.arguments.empty()) {
                Issue(issues, path, directive.line, active->value.internalName +
                    L" -> $RAIL_CLASS_PROFILE_ADD takes no arguments; block rejected");
                active->invalid = true;
            }
            if (active->invalid) {
                active.reset();
                continue;
            }
            if (!active->gauge ||
                !active->trackWidth || !active->minimumRadius || !active->maximumGrade ||
                !active->vehicleGroup || !active->serviceGroup || !active->placementMode) {
                std::wstring missing;
                const auto require = [&](bool present, std::wstring_view token) {
                    if (!present) missing += (missing.empty() ? L"" : L", ") + std::wstring(token);
                };
                require(active->gauge, L"GAUGE"); require(active->trackWidth, L"TRACK_WIDTH");
                require(active->minimumRadius, L"MINIMUM_RADIUS"); require(active->maximumGrade, L"MAXIMUM_GRADE");
                require(active->vehicleGroup, L"VEHICLE_GROUP"); require(active->serviceGroup, L"SERVICE_GROUP");
                require(active->placementMode, L"PLACEMENT_MODE");
                Issue(issues, path, directive.line, active->value.internalName +
                    L" -> rail-class block is incomplete; missing " + missing);
                active.reset();
                continue;
            }
            const auto& railClass = active->value;
            if (railClass.minimumCurveRadiusMeters > railClass.maximumSelectableRadiusMeters ||
                railClass.initialCurveRadiusMeters > railClass.maximumSelectableRadiusMeters) {
                Issue(issues, path, directive.line, railClass.internalName +
                    L" -> minimum and initial curve radii must not exceed maximum selectable radius; class rejected");
                active.reset();
                continue;
            }
            const auto& metro = railClass.metroGeometry;
            if (metro.stripLowerHeightMeters >= metro.stripUpperHeightMeters ||
                metro.stripInnerOffsetMeters >= metro.stripOuterOffsetMeters) {
                Issue(issues, path, directive.line, railClass.internalName +
                    L" -> metro strip lower height must be below upper height, and inner offset below outer offset; class rejected");
                active.reset();
                continue;
            }
            output.push_back(std::move(active->value));
            active.reset();
            continue;
        }
        if (directive.token.empty()) {
            if (active) {
                Issue(issues, path, directive.line, active->value.internalName +
                    L" -> malformed directive; class rejected");
                active->invalid = true;
            }
            continue;
        }
        if (active && active->invalid) continue;
        if (active && directive.token == L"NAME") {
            const bool single = active->optionalFields.insert(directive.token).second;
            const auto name = directive.arguments.size() == 1 ? Trim(directive.arguments.front()) : L"";
            if (!single || name.empty()) {
                Issue(issues, path, directive.line, active->value.internalName +
                    L" -> $NAME expects one non-empty label and may occur once; quote names containing spaces");
                active->invalid = true;
            } else active->value.displayName = name;
            continue;
        }
        if (active) {
            float* destination = nullptr;
            bool positive = false, nonnegative = false;
            if (directive.token == L"SAMPLE_DISTANCE") { destination = &active->value.sampleDistanceMeters; positive = true; }
            if (directive.token == L"MAX_SAMPLE_TURN_ANGLE") { destination = &active->value.maximumSampleTurnAngleRadians; nonnegative = true; }
            if (directive.token == L"INITIAL_CURVE_RADIUS") { destination = &active->value.initialCurveRadiusMeters; positive = true; }
            if (directive.token == L"MAXIMUM_SELECTABLE_RADIUS") { destination = &active->value.maximumSelectableRadiusMeters; positive = true; }
            if (directive.token == L"BALLAST_HEIGHT") { destination = &active->value.ballastHeightMeters; nonnegative = true; }
            if (directive.token == L"BALLAST_EDGE_HEIGHT") { destination = &active->value.ballastEdgeHeightMeters; nonnegative = true; }
            if (directive.token == L"SLEEPER_HEIGHT") { destination = &active->value.sleeperHeightMeters; nonnegative = true; }
            // Signed: with $RAIL_PROFILE_HEIGHT it is the course (rail head) above the bridge height. A guideway class
            // whose vehicles wrap the beam (MAGLEV, MONORAIL) runs its course below the beam top, a negative sum.
            if (directive.token == L"RAIL_BASE_HEIGHT") destination = &active->value.railBaseHeightMeters;
            if (directive.token == L"RAIL_PROFILE_HEIGHT") { destination = &active->value.railProfileHeightMeters; positive = true; }
            if (directive.token == L"RAIL_PROFILE_HALF_WIDTH") { destination = &active->value.railProfileHalfWidthMeters; positive = true; }
            auto& metro = active->value.metroGeometry;
            if (directive.token == L"METRO_WALL_OFFSET") { destination = &metro.wallOffsetMeters; nonnegative = true; }
            if (directive.token == L"METRO_WALL_HEIGHT") { destination = &metro.wallHeightMeters; positive = true; }
            if (directive.token == L"METRO_WALL_VERTICAL_OFFSET") destination = &metro.wallVerticalOffsetMeters;
            if (directive.token == L"METRO_STRIP_LOWER_HEIGHT") destination = &metro.stripLowerHeightMeters;
            if (directive.token == L"METRO_STRIP_UPPER_HEIGHT") destination = &metro.stripUpperHeightMeters;
            if (directive.token == L"METRO_STRIP_INNER_OFFSET") { destination = &metro.stripInnerOffsetMeters; nonnegative = true; }
            if (directive.token == L"METRO_STRIP_OUTER_OFFSET") { destination = &metro.stripOuterOffsetMeters; nonnegative = true; }
            if (destination) {
                const auto value = directive.arguments.size() == 1 ? ParseFloat(directive.arguments.front()) : std::nullopt;
                const bool valid = active->optionalFields.insert(directive.token).second && value &&
                    (!positive || *value > 0.0f) && (!nonnegative || *value >= 0.0f);
                if (valid) *destination = *value;
                else {
                    Issue(issues, path, directive.line, active->value.internalName + L" -> $" + directive.token +
                        L" expects one finite value with a valid sign and may occur once (angles in radians, lengths in metres)");
                    active->invalid = true;
                }
                continue;
            }
        }
        if (active && (directive.token == L"CATANARY_DISTANCE" || directive.token == L"CATENARY_OFFSET")) {
            const bool distance = directive.token == L"CATANARY_DISTANCE";
            const auto value = directive.arguments.size() == 1
                ? ParseFloat(directive.arguments.front()) : std::nullopt;
            if (!active->optionalFields.insert(directive.token).second || !value ||
                (distance && *value <= 0.0f)) {
                Issue(issues, path, directive.line, active->value.internalName + L" -> $" + directive.token +
                    (distance ? L" expects one positive finite number in metres and may occur once" :
                        L" expects one finite offset in metres and may occur once"));
                active->invalid = true;
            } else {
                auto& destination = distance ? active->value.catenaryDistanceMeters : active->value.catenaryOffsetMeters;
                destination = *value;
            }
            continue;
        }
        if (active && (directive.token == L"MIN_BRIDGE_HEIGHT" || directive.token == L"BRIDGE_BUILDING_SIDE_CLEARANCE" ||
                directive.token == L"FORM_SUPPORT")) {
            bool valid = active->optionalFields.insert(directive.token).second;
            if (directive.token != L"FORM_SUPPORT") {
                const auto value = directive.arguments.size() == 1 ? ParseFloat(directive.arguments.front()) : std::nullopt;
                valid = valid && value && *value >= 0.0f;
                if (valid) (directive.token == L"MIN_BRIDGE_HEIGHT" ? active->value.minBridgeHeight :
                    active->value.bridgeBuildingSideClearanceMeters) = *value;
            } else {
                valid = valid && !directive.arguments.empty() && directive.arguments.size() <= 3;
                std::vector<RailForm> forms;
                for (const auto& argument : directive.arguments) {
                    const auto name = Upper(argument);
                    const auto form = name == L"SURFACE" ? std::optional{RailForm::Surface} :
                        name == L"BRIDGE" ? std::optional{RailForm::Bridge} :
                        name == L"TUNNEL" ? std::optional{RailForm::Tunnel} : std::nullopt;
                    if (!form || std::find(forms.begin(), forms.end(), *form) != forms.end()) valid = false;
                    else forms.push_back(*form);
                }
                if (valid) active->value.formSupport = std::move(forms);
            }
            if (!valid) {
                Issue(issues, path, directive.line, active->value.internalName + L" -> $" + directive.token +
                    (directive.token != L"FORM_SUPPORT" ? L" expects one finite nonnegative number and may occur once" :
                        L" expects 1-3 distinct SURFACE, BRIDGE or TUNNEL values and may occur once"));
                active->invalid = true;
            }
            continue;
        }
        if (active && directive.token == L"COMPATIBLE_CONNECTION") {
            // The names are checked against the connection types when the registry is built.
            bool valid = active->optionalFields.insert(directive.token).second && !directive.arguments.empty();
            std::vector<std::wstring> connections;
            for (const auto& argument : directive.arguments) {
                const auto name = Upper(argument);
                if (name.empty() || std::find(connections.begin(), connections.end(), name) != connections.end())
                    valid = false;
                else connections.push_back(name);
            }
            if (valid) active->value.compatibleConnections = std::move(connections);
            else {
                Issue(issues, path, directive.line, active->value.internalName +
                    L" -> $COMPATIBLE_CONNECTION expects one or more distinct connection type names and may occur once");
                active->invalid = true;
            }
            continue;
        }
        if (active && (directive.token == L"ALLOW_SPLIT_AND_MERGE" ||
                directive.token == L"CONSTRUCTION_WITHOUT_TRACK_BUILDER" ||
                directive.token == L"BRIDGE_CAN_CROSS_BUILDINGS" || directive.token == L"BADGE")) {
            const bool badge = directive.token == L"BADGE";
            const bool single = active->optionalFields.insert(directive.token).second;
            const bool valid = single && directive.arguments.size() == 1 &&
                (badge ? (IsBareFilename(directive.arguments.front()) &&
                    Lower(fs::path(directive.arguments.front()).extension().wstring()) == L".png") :
                    (directive.arguments.front() == L"0" || directive.arguments.front() == L"1"));
            if (!valid) {
                Issue(issues, path, directive.line, active->value.internalName + L" -> $" + directive.token +
                    (badge ? L" expects one filename-only PNG and may occur once" : L" expects exactly 0 or 1 and may occur once"));
                active->invalid = true;
            } else if (badge) active->value.badgeFilename = directive.arguments.front();
            else {
                const bool enabled = directive.arguments.front() == L"1";
                if (directive.token == L"ALLOW_SPLIT_AND_MERGE") active->value.allowSplitAndMerge = enabled;
                else if (directive.token == L"CONSTRUCTION_WITHOUT_TRACK_BUILDER") active->value.constructionWithoutTrackBuilder = enabled;
                else active->value.bridgeCanCrossBuildings = enabled;
            }
            continue;
        }
        if (active && directive.token == L"TUTORIAL_NAME") {
            const bool single = active->optionalFields.insert(directive.token).second &&
                directive.arguments.size() == 1;
            const auto name = single ? directive.arguments.front() : L"";
            if (name.empty() || name.size() > 63 || name.find_first_not_of(
                L"abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789_.-") != std::wstring::npos) {
                Issue(issues, path, directive.line, active->value.internalName + L" -> invalid $TUTORIAL_NAME");
                active->invalid = true;
            } else active->value.tutorialName = name;
            continue;
        }
        if (active && directive.token == L"MAX_TRACK_SPEED") {
            const auto speed = directive.arguments.size() == 1
                ? ParseFloat(directive.arguments.front()) : std::nullopt;
            if (active->value.maxTrackSpeedKmh || !speed || *speed <= 0.0f) {
                Issue(issues, path, directive.line, active->value.internalName + L" -> invalid $MAX_TRACK_SPEED");
                active->invalid = true;
            } else active->value.maxTrackSpeedKmh = *speed;
            continue;
        }
        if (active && (directive.token == L"SIGNAL_MODEL" || directive.token == L"SIGNAL_POST_LATERAL")) {
            const bool single = active->optionalFields.insert(directive.token).second &&
                directive.arguments.size() == 1;
            bool valid = single;
            if (single && directive.token == L"SIGNAL_MODEL") {
                const auto& id = directive.arguments.front();
                valid = !id.empty() && id.find_first_not_of(
                    L"abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789_-") == std::wstring::npos;
                if (valid) active->value.signalModel = Lower(id);
            } else if (single) {
                const auto offset = ParseFloat(directive.arguments.front());
                valid = offset && *offset >= 0.0f;
                if (valid) active->value.signalPostLateralMeters = *offset;
            }
            if (!valid) {
                Issue(issues, path, directive.line, active->value.internalName + L" -> invalid $" + directive.token);
                active->invalid = true;
            }
            continue;
        }
        if (active && (directive.token == L"RAIL_TEXTURE" ||
                directive.token == L"BALLAST_MATERIAL" || directive.token == L"RAIL_MATERIAL" ||
                directive.token == L"SLEEPER_MODEL" || directive.token == L"SLEEPER_MATERIAL" ||
                directive.token == L"CATANARY_SET" || directive.token == L"WIRE_MATERIAL" ||
                directive.token == L"SLEEPER_DISTANCE")) {
            bool valid = directive.arguments.size() == 1 && !directive.arguments.front().empty() &&
                active->optionalFields.insert(directive.token).second;
            if (valid && directive.token == L"SLEEPER_DISTANCE") {
                const auto number = ParseFloat(directive.arguments.front());
                valid = number && *number > 0;
                if (valid) active->value.sleeperDistanceMeters = *number;
            } else if (valid) {
                if (directive.token == L"RAIL_TEXTURE")
                    valid = IsBareFilename(directive.arguments.front()) &&
                        Lower(fs::path(directive.arguments.front()).extension().wstring()) == L".dds";
                if (valid) active->value.assetSelectors.emplace(directive.token, directive.arguments.front());
            }
            if (!valid) {
                Issue(issues, path, directive.line, active->value.internalName + L" -> $" + directive.token +
                    L" expects one valid value and may occur once");
                active->invalid = true;
            }
            continue;
        }
        if (active && (directive.token == L"VEHICLE_GROUP" || directive.token == L"SERVICE_GROUP")) {
            const bool vehicles = directive.token == L"VEHICLE_GROUP";
            auto& seen = vehicles ? active->vehicleGroup : active->serviceGroup;
            std::vector<std::wstring> groups;
            bool valid = !seen && !directive.arguments.empty();
            for (const auto& argument : directive.arguments) {
                const auto group = Upper(argument);
                if (group.empty() || std::find(groups.begin(), groups.end(), group) != groups.end()) valid = false;
                else groups.push_back(group);
            }
            seen = true;
            if (!valid) {
                Issue(issues, path, directive.line, active->value.internalName + L" -> $" + directive.token +
                    L" expects one or more distinct non-empty values and may occur once; class rejected");
                active->invalid = true;
            } else {
                auto& destination = vehicles ? active->value.vehicleGroups : active->value.serviceGroups;
                destination = std::move(groups);
            }
            continue;
        }
        if (active && ReadRailDynamics(directive, active->value.dynamics, active->invalid,
                path, active->value.internalName, issues)) continue;
        if (!active || directive.arguments.size() != 1) {
            Issue(issues, path, directive.line,
                (active ? active->value.internalName + L" -> " : L"") +
                L"$" + directive.token + L" rail-class property requires an active block and one value");
            if (active) active->invalid = true;
            continue;
        }
        const auto assignPositive = [&](float& destination, bool& present) {
            const auto value = ParseFloat(directive.arguments.front());
            if (!value || *value <= 0.0f || present) {
                Issue(issues, path, directive.line, active->value.internalName + L" -> $" + directive.token +
                    L" expects one positive finite number and may occur once; class rejected");
                active->invalid = true;
                return;
            }
            destination = *value;
            present = true;
        };
        if (directive.token == L"GAUGE") {
            assignPositive(active->value.gaugeMeters, active->gauge);
        } else if (directive.token == L"TRACK_WIDTH") {
            assignPositive(active->value.trackWidthMeters, active->trackWidth);
        } else if (directive.token == L"MINIMUM_RADIUS") {
            assignPositive(active->value.minimumCurveRadiusMeters, active->minimumRadius);
        } else if (directive.token == L"MAXIMUM_GRADE") {
            assignPositive(active->value.maximumSlopePercent, active->maximumGrade);
        } else if (directive.token == L"BRIDGE_MINIMUM_RADIUS" ||
                   directive.token == L"BRIDGE_MAXIMUM_GRADE") {
            const bool radius = directive.token == L"BRIDGE_MINIMUM_RADIUS";
            auto& destination = radius ? active->value.bridgeMinimumCurveRadiusMeters
                : active->value.bridgeMaximumSlopePercent;
            const auto value = ParseFloat(directive.arguments.front());
            if (destination || !value || (radius ? *value <= 0.0f : *value < 0.0f)) {
                Issue(issues, path, directive.line,
                    active->value.internalName + L" -> $" + directive.token +
                    (radius ? L" expects one positive finite radius in metres and may occur once"
                            : L" expects one nonnegative finite grade in percent and may occur once"));
                active->invalid = true;
                continue;
            }
            destination = *value;
        } else if (directive.token == L"UPGRADE_CATEGORY") {
            if (!active->optionalFields.insert(directive.token).second || directive.arguments.front().empty()) {
                Issue(issues, path, directive.line, active->value.internalName +
                    L" -> $UPGRADE_CATEGORY expects one non-empty value and may occur once; class rejected");
                active->invalid = true;
                continue;
            }
            active->value.upgradeCategory = Upper(directive.arguments.front());
        } else if (directive.token == L"REQUIRED_PHASE") {
            const auto token = Upper(directive.arguments.front());
            auto& phases = active->value.requiredPhases;
            if (token.empty() || std::find(phases.begin(), phases.end(), token) != phases.end()) {
                Issue(issues, path, directive.line,
                    L"empty or duplicate $REQUIRED_PHASE in rail class " + active->value.internalName);
                active->invalid = true;
                continue;
            }
            phases.push_back(token);
        } else if (directive.token == L"PLACEMENT_MODE") {
            if (active->placementMode || directive.arguments.front().empty()) {
                Issue(issues, path, directive.line, active->value.internalName +
                    L" -> $PLACEMENT_MODE expects STANDARD or METRO and may occur once; class rejected");
                active->invalid = true;
                continue;
            }
            const std::wstring value = Upper(directive.arguments.front());
            static constexpr std::array<std::wstring_view, 2> allowed{
                L"STANDARD", L"METRO",
            };
            if (!IsAllowedValue(value, allowed)) {
                Issue(issues, path, directive.line,
                    active->value.internalName + L" -> $PLACEMENT_MODE expects STANDARD or METRO; class rejected");
                active->invalid = true;
                continue;
            }
            active->value.placementMode = value == L"METRO" ? RailPlacementMode::Metro : RailPlacementMode::Standard;
            active->placementMode = true;
        } else {
            Issue(issues, path, directive.line,
                active->value.internalName + L" -> unsupported rail-class directive: $" + directive.token + L"; class rejected");
            active->invalid = true;
        }
    }
    if (active) {
        Issue(issues, path, active->startLine,
            active->value.internalName + L" -> unterminated rail-class block; class rejected");
    }
    if (output.empty()) {
        Issue(issues, path, 0, L"rail-class file contains no definitions");
        return false;
    }
    return true;
}

bool RequireDirective(const DefinitionDraft& definition, std::wstring_view token,
    std::vector<RegistryIssue>& issues) {
    if (First(definition.directives, token)) return true;
    Issue(issues, definition.file, 0,
        L"definition requires $" + std::wstring(token));
    return false;
}

bool ValidateRoadBridgeSideDirectives(const DefinitionDraft& definition,
    std::vector<RegistryIssue>& issues) {
    static constexpr std::array<std::wstring_view, 5> mergeFields{
        L"PRIMARY_MODEL_SIDE", L"PRIMARY_MATERIAL_SIDE",
        L"SECONDARY_MODEL_SIDE", L"SECONDARY_MATERIAL_SIDE", L"SIDE_OFFSETS"};
    const Directive* merge = First(definition.directives, L"ALLOW_MERGE");
    std::unordered_set<std::wstring> seen;
    for (const auto& directive : definition.directives) {
        const bool flag = directive.token == L"IS_RAMP" || directive.token == L"ALLOW_MERGE";
        const bool sideField = IsAllowedValue(directive.token, mergeFields);
        if (!flag && !sideField) continue;
        const auto fail = [&](const std::wstring& reason) {
            Issue(issues, definition.file, directive.line,
                definition.internalName + L" -> $" + directive.token + L" " + reason);
            return false;
        };
        // The game also accepts ground ramps. Merge hardware remains bridge-only.
        const bool groundRamp = directive.token == L"IS_RAMP" && definition.domain == InfrastructureDomain::Roads;
        if (definition.domain != InfrastructureDomain::RoadBridges && !groundRamp)
            return fail(directive.token == L"IS_RAMP" ? L"is valid only in road and road-bridge definitions"
                                                      : L"is valid only in road-bridge definitions");
        if (!seen.insert(directive.token).second) return fail(L"may occur once");
        if (flag) {
            if (!directive.arguments.empty()) return fail(L"is a zero-argument presence flag");
        } else {
            if (!merge) return fail(L"requires $ALLOW_MERGE");
            if (directive.token == L"SIDE_OFFSETS") {
                if (directive.arguments.size() != 2)
                    return fail(L"expects two signed X offsets in metres: left then right");
                const auto left = ParseFloat(directive.arguments[0]);
                const auto right = ParseFloat(directive.arguments[1]);
                if (!left || !right || *left > 0.0f || *right < 0.0f)
                    return fail(L"expects finite offsets with left <= 0 and right >= 0");
            } else if (directive.arguments.size() != 1 ||
                !IsBareFilename(directive.arguments.front())) {
                return fail(L"expects one filename without directory components");
            }
        }
    }
    if (merge) {
        for (const auto token : mergeFields) {
            if (!seen.contains(std::wstring(token))) {
                Issue(issues, definition.file, merge->line,
                    definition.internalName + L" -> $ALLOW_MERGE requires $" + std::wstring(token));
                return false;
            }
        }
    }
    return true;
}

bool ValidateDirectiveValues(const DefinitionDraft& definition,
    std::vector<RegistryIssue>& issues) {
    if (!ValidateRoadBridgeSideDirectives(definition, issues)) return false;
    static const std::unordered_set<std::wstring> positiveFloatTokens{
        L"CAPACITY", L"CAPACITY_MW", L"PILLAR_DISTANCE", L"PILLAR_SPACING",
        L"MODEL_EXTENT_FACTOR", L"MAX_DRIVING_SPEED", L"MAX_WALKING_SPEED",
        L"MAX_SPEED", L"SLEEPER_DISTANCE", L"MESH_WIDTH_FACTOR",
        L"EFFECTIVE_RADIUS", L"NOMINAL_FLOW_SCALE", L"TRANSFER_FACTOR",
        L"TIME_BASE", L"TIME_MULTIPLIER", L"PUMP_ENERGY_REFERENCE_RADIUS",
        L"VISUAL_DIAMETER", L"PLACEMENT_WIDTH", L"MAXIMUM_GRADE",
        L"MINIMUM_RADIUS", L"TRACK_WIDTH", L"GAUGE", L"ENDPOINT_WIDTH_FACTOR",
        L"PROFILE_HALF_WIDTH", L"BASE_COST_FACTOR", L"ECOMPONENTS_MODIFIER",
        L"COST_MODIFIER", L"BRIDGE_MINIMUM_RADIUS", L"INITIAL_CURVE_RADIUS",
        L"MAXIMUM_SELECTABLE_RADIUS", L"SAMPLE_DISTANCE", L"MAX_RUN_LENGTH", L"TEXTURE_V_SCALE"};
    static const std::unordered_set<std::wstring> nonNegativeFloatTokens{
        L"MAX_SLOPE_COMPONENT", L"MAX_SAMPLE_TURN_ANGLE",
        L"MAX_ENDPOINT_CONNECTION_ANGLE", L"MIN_ENDPOINT_CONNECTION_ANGLE",
        L"PLACEMENT_CLEARANCE", L"HEAD_LIMIT", L"GRAVITY_HEIGHT_TOLERANCE",
        L"WORK_FACTOR", L"BRIDGE_MAXIMUM_GRADE", L"MAX_END_HEIGHT",
        L"MIN_HEIGHT", L"PILLAR_END_CLEARANCE", L"MAX_CROSS_SLOPE_ANGLE",
        L"EARTHWORK_SLOPE_ANGLE", L"PORTAL_TERRAIN_THRESHOLD", L"CROSSING_HEIGHT_TOLERANCE"};
    static const std::unordered_set<std::wstring> signedFloatTokens{
        L"DECK_VERTICAL_OFFSET", L"SURFACE_VERTICAL_OFFSET", L"UNDERGROUND_OFFSET", L"TRACK_VERTICAL_OFFSET", L"VERTICAL_OFFSET"};
    static const std::unordered_set<std::wstring> integerTokens{
        L"YEAR_REQUIRED", L"LANE_COUNT", L"NATIVE_PHASE_TYPE", L"PILLAR_STACK_LIMIT"};
    static const std::unordered_set<std::wstring> railTunnelCounts{
        L"TUNNEL_MINIMUM_SAMPLES", L"TUNNEL_MINIMUM_SAMPLES_ONE_UNDERGROUND_END",
        L"TUNNEL_MINIMUM_SAMPLES_BOTH_UNDERGROUND_ENDS"};
    static const std::unordered_set<std::wstring> railTunnelScalars{
        L"TUNNEL_MINIMUM_COVER", L"TUNNEL_APPROACH_LENGTH", L"PORTAL_TERRAIN_THRESHOLD",
        L"TUNNEL_BOTTOM_OFFSET", L"TUNNEL_UNDERGROUND_APPROACH_THRESHOLD", L"TUNNEL_UNDERGROUND_APPROACH_LENGTH",
        L"TUNNEL_TUBE_WIDTH", L"TUNNEL_TUBE_HEIGHT", L"TUNNEL_MAXIMUM_GRADE",
        L"TUNNEL_MAXIMUM_END_DEPTH", L"TUNNEL_UNDERGROUND_END_DEPTH", L"TUBE_TEXTURE_U_SCALE"};
    std::unordered_set<std::wstring> scalarOccurrences;
    std::unordered_set<std::wstring> coordinateOccurrences;
    for (const auto& directive : definition.directives) {
        const bool electricity = definition.domain == InfrastructureDomain::Electricity;
        if (directive.token == L"TEXTURE_V_SCALE" &&
            definition.domain != InfrastructureDomain::Roads && definition.domain != InfrastructureDomain::RoadBridges &&
            definition.domain != InfrastructureDomain::Rails && definition.domain != InfrastructureDomain::RailBridges &&
            definition.domain != InfrastructureDomain::Footpaths && definition.domain != InfrastructureDomain::FootBridges &&
            definition.domain != InfrastructureDomain::Fences) {
            Issue(issues, definition.file, directive.line, L"$TEXTURE_V_SCALE is not supported by this definition family");
            return false;
        }
        const bool underground = electricity && definition.subcategory.find(L"UNDERGROUND") != std::wstring::npos;
        const bool heating = definition.domain == InfrastructureDomain::Heating;
        const bool unsupportedLimit =
            (directive.token == L"MAX_CROSS_SLOPE_ANGLE" && definition.domain != InfrastructureDomain::Roads &&
                definition.domain != InfrastructureDomain::Footpaths) ||
            (directive.token == L"EARTHWORK_SLOPE_ANGLE" && definition.domain != InfrastructureDomain::Roads) ||
            ((directive.token == L"PILLAR_STACK_LIMIT" || directive.token == L"MAX_RUN_LENGTH") && !heating) ||
            (directive.token == L"UNDERGROUND_OFFSET" && electricity && !underground);
        if (unsupportedLimit) {
            Issue(issues, definition.file, directive.line, L"$" + directive.token + L" is not supported by this definition family/form");
            return false;
        }
        if (directive.token == L"SAMPLE_DISTANCE" &&
            definition.domain != InfrastructureDomain::Roads && definition.domain != InfrastructureDomain::Footpaths &&
            definition.domain != InfrastructureDomain::WaterSewage && definition.domain != InfrastructureDomain::Heating &&
            !underground) {
            Issue(issues, definition.file, directive.line,
                L"$SAMPLE_DISTANCE is not supported by this definition family/form; rails configure it on their rail class");
            return false;
        }
        if (directive.token == L"VERTICAL_OFFSET" &&
            definition.domain != InfrastructureDomain::Roads && definition.domain != InfrastructureDomain::Footpaths &&
            definition.domain != InfrastructureDomain::Heating && definition.domain != InfrastructureDomain::Fences &&
            !(electricity && !underground)) {
            Issue(issues, definition.file, directive.line, L"$VERTICAL_OFFSET is not supported by this definition family/form");
            return false;
        }
        if (directive.token == L"FENCE_STYLE" && definition.domain != InfrastructureDomain::Fences) {
            Issue(issues, definition.file, directive.line, L"$FENCE_STYLE is valid only for fences");
            return false;
        }
        const bool utilityPortal = directive.token == L"PORTAL_TERRAIN_THRESHOLD" && (heating || underground);
        if (railTunnelCounts.contains(directive.token) || (railTunnelScalars.contains(directive.token) && !utilityPortal)) {
            const auto* form = First(definition.directives, L"FORM");
            if (definition.domain != InfrastructureDomain::Rails || !form ||
                form->arguments.size() != 1 || Upper(form->arguments.front()) != L"TUNNEL" ||
                !scalarOccurrences.insert(directive.token).second || directive.arguments.size() != 1) {
                Issue(issues, definition.file, directive.line,
                    L"$" + directive.token + L" expects one value once in a rail tunnel definition");
                return false;
            }
            if (railTunnelCounts.contains(directive.token)) {
                const auto value = ParseInt(directive.arguments.front());
                if (!value || *value <= 0) {
                    Issue(issues, definition.file, directive.line, L"$" + directive.token + L" expects a positive integer");
                    return false;
                }
            } else {
                const auto value = ParseFloat(directive.arguments.front());
                const bool positive = directive.token == L"TUNNEL_TUBE_WIDTH" || directive.token == L"TUNNEL_TUBE_HEIGHT" ||
                    directive.token == L"TUBE_TEXTURE_U_SCALE";
                if (!value || (positive ? *value <= 0 : (directive.token != L"TUNNEL_BOTTOM_OFFSET" && *value < 0))) {
                    Issue(issues, definition.file, directive.line,
                        L"$" + directive.token + (positive ? L" expects a positive finite value" :
                            L" expects a finite value (nonnegative except bottom offset)"));
                    return false;
                }
            }
            continue;
        }
        if (directive.token == L"PILLARS_INSIDE_BUILDINGS_ONLY" || directive.token == L"MAX_SPAN_LENGTH") {
            const bool flag = directive.token == L"PILLARS_INSIDE_BUILDINGS_ONLY";
            const auto value = !flag && directive.arguments.size() == 1
                ? ParseFloat(directive.arguments.front()) : std::nullopt;
            if (definition.domain != InfrastructureDomain::RailBridges ||
                !scalarOccurrences.insert(directive.token).second ||
                (flag ? !directive.arguments.empty() : (!value || !std::isfinite(*value) || *value < 0))) {
                Issue(issues, definition.file, directive.line,
                    flag ? L"$PILLARS_INSIDE_BUILDINGS_ONLY is a zero-argument flag, once, in rail-bridge definitions only"
                         : L"$MAX_SPAN_LENGTH expects one finite nonnegative length, once, in rail-bridge definitions only");
                return false;
            }
            const auto partner = flag ? L"MAX_SPAN_LENGTH" : L"PILLARS_INSIDE_BUILDINGS_ONLY";
            if (!First(definition.directives, partner)) {
                Issue(issues, definition.file, directive.line, L"$" + directive.token + L" requires $" + partner);
                return false;
            }
            continue;
        }
        if (directive.token == L"CROSSING_HEIGHT_TOLERANCE" &&
            definition.domain != InfrastructureDomain::RoadBridges &&
            definition.domain != InfrastructureDomain::RailBridges &&
            definition.domain != InfrastructureDomain::FootBridges) {
            Issue(issues, definition.file, directive.line,
                L"$CROSSING_HEIGHT_TOLERANCE is valid only in road, rail and foot bridge definitions");
            return false;
        }
        const bool structural = directive.token == L"MAX_END_HEIGHT" ||
            directive.token == L"MIN_HEIGHT" || directive.token == L"OVER_BUILDINGS_ALLOWED" ||
            directive.token == L"PILLAR_END_CLEARANCE";
        if (structural && definition.domain != InfrastructureDomain::RoadBridges &&
            definition.domain != InfrastructureDomain::RailBridges &&
            definition.domain != InfrastructureDomain::FootBridges &&
            definition.domain != InfrastructureDomain::Electricity &&
            definition.domain != InfrastructureDomain::WaterSewage &&
            definition.domain != InfrastructureDomain::Heating) {
            Issue(issues, definition.file, directive.line,
                L"$" + directive.token + L" is valid only for bridge/pillar families");
            return false;
        }
        if (directive.token == L"OVER_BUILDINGS_ALLOWED") {
            const auto value = directive.arguments.size() == 1
                ? ParseFloat(directive.arguments.front()) : std::nullopt;
            if (!value || (*value != 0 && *value != 1) ||
                !scalarOccurrences.insert(directive.token).second) {
                Issue(issues, definition.file, directive.line,
                    L"$OVER_BUILDINGS_ALLOWED expects 0 or 1 and may occur once");
                return false;
            }
            continue;
        }
        if (directive.token == L"TRACK_VERTICAL_OFFSET" &&
            definition.domain != InfrastructureDomain::RailBridges) {
            Issue(issues, definition.file, directive.line,
                L"$TRACK_VERTICAL_OFFSET is valid only in rail-bridge definitions");
            return false;
        }
        if (directive.token == L"SURFACE_VERTICAL_OFFSET" &&
            definition.domain != InfrastructureDomain::RoadBridges) {
            Issue(issues, definition.file, directive.line,
                L"$SURFACE_VERTICAL_OFFSET is valid only in road-bridge definitions");
            return false;
        }
        if (directive.token == L"CURVED_ALIGNMENT") {
            if (definition.domain != InfrastructureDomain::RoadBridges &&
                definition.domain != InfrastructureDomain::RailBridges) {
                Issue(issues, definition.file, directive.line,
                    L"$" + directive.token + L" is valid only in road-bridge and rail-bridge definitions");
                return false;
            }
            if (!directive.arguments.empty() || !scalarOccurrences.insert(directive.token).second) {
                Issue(issues, definition.file, directive.line,
                    L"$" + directive.token + L" is a zero-argument presence flag and may occur once");
                return false;
            }
            continue;
        }
        if ((directive.token == L"BRIDGE_MINIMUM_RADIUS" ||
                directive.token == L"BRIDGE_MAXIMUM_GRADE") &&
            definition.domain != InfrastructureDomain::RoadBridges) {
            Issue(issues, definition.file, directive.line,
                L"$" + directive.token + L" belongs in a road-bridge definition or a rail-class profile, not this definition");
            return false;
        }
        if (directive.token == L"RAIN_SENSITIVE") {
            if (definition.domain != InfrastructureDomain::Roads) {
                Issue(issues, definition.file, directive.line,
                    L"$RAIN_SENSITIVE is valid only for roads");
                return false;
            }
            if (!directive.arguments.empty() ||
                !scalarOccurrences.insert(directive.token).second) {
                Issue(issues, definition.file, directive.line,
                    L"$RAIN_SENSITIVE is a zero-argument presence flag and may occur once");
                return false;
            }
            continue;
        }
        const bool positive = positiveFloatTokens.contains(directive.token);
        const bool nonNegative = nonNegativeFloatTokens.contains(directive.token);
        const bool signedValue = signedFloatTokens.contains(directive.token);
        if (positive || nonNegative || signedValue) {
            const auto value = directive.arguments.size() == 1
                ? ParseFloat(directive.arguments.front()) : std::nullopt;
            if (!value || !scalarOccurrences.insert(directive.token).second) {
                Issue(issues, definition.file, directive.line,
                    L"$" + directive.token +
                    L" expects one finite number and may occur once");
                return false;
            }
            if ((positive && *value <= 0.0f) || (nonNegative && *value < 0.0f)) {
                Issue(issues, definition.file, directive.line,
                    L"$" + directive.token +
                    (positive ? L" must be greater than zero" : L" cannot be negative"));
                return false;
            }
        } else if (integerTokens.contains(directive.token)) {
            const auto value = directive.arguments.size() == 1
                ? ParseInt(directive.arguments.front()) : std::nullopt;
            if (!value || !scalarOccurrences.insert(directive.token).second) {
                Issue(issues, definition.file, directive.line,
                    L"$" + directive.token + L" expects one integer and may occur once");
                return false;
            }
            if ((directive.token == L"LANE_COUNT" || directive.token == L"PILLAR_STACK_LIMIT") && *value <= 0) {
                Issue(issues, definition.file, directive.line,
                    L"$" + directive.token + L" must be greater than zero");
                return false;
            }
        } else if (directive.token == L"WIRE_ENDPOINT_ORDER") {
            const auto count = static_cast<std::size_t>(std::count_if(
                definition.directives.begin(), definition.directives.end(),
                [](const Directive& item) { return item.token == L"WIRE_ATTACHMENT"; }));
            if (definition.domain != InfrastructureDomain::Electricity ||
                definition.subcategory.find(L"UNDERGROUND") != std::wstring::npos ||
                !scalarOccurrences.insert(directive.token).second || count == 0 ||
                directive.arguments.size() != count) {
                Issue(issues, definition.file, directive.line,
                    L"$WIRE_ENDPOINT_ORDER expects one complete zero-based attachment permutation, once, for overhead electricity");
                return false;
            }
            std::unordered_set<int> used;
            for (const auto& argument : directive.arguments) {
                const auto index = ParseInt(argument);
                if (!index || *index < 0 || static_cast<std::size_t>(*index) >= count ||
                    !used.insert(*index).second) {
                    Issue(issues, definition.file, directive.line,
                        L"$WIRE_ENDPOINT_ORDER indices must be unique integers from zero through attachment count minus one");
                    return false;
                }
            }
        } else if (directive.token == L"WIRE_REFERENCE" ||
                   directive.token == L"WIRE_ATTACHMENT") {
            if (directive.arguments.size() != 3 ||
                !ParseFloat(directive.arguments[0]) ||
                !ParseFloat(directive.arguments[1]) ||
                !ParseFloat(directive.arguments[2])) {
                Issue(issues, definition.file, directive.line,
                    L"$" + directive.token + L" expects three finite coordinates");
                return false;
            }
            if (directive.token == L"WIRE_REFERENCE" &&
                !coordinateOccurrences.insert(directive.token).second) {
                Issue(issues, definition.file, directive.line,
                    L"$WIRE_REFERENCE may occur once");
                return false;
            }
        }
    }

    const auto validateSingleClosedValue = [&](const std::wstring_view token,
        const auto& allowed, const std::wstring_view expectation) {
        const Directive* found = nullptr;
        for (const auto& directive : definition.directives) {
            if (directive.token != token) continue;
            if (found || directive.arguments.size() != 1 ||
                !IsAllowedValue(Upper(directive.arguments.front()), allowed)) {
                Issue(issues, definition.file, directive.line,
                    L"$" + std::wstring(token) + L" expects " + std::wstring(expectation) +
                    L" and may occur once");
                return false;
            }
            found = &directive;
        }
        return true;
    };

    static constexpr std::array<std::wstring_view, 2> networkKinds{L"WATER", L"SEWAGE"};
    if (!validateSingleClosedValue(L"NETWORK_KIND", networkKinds, L"WATER or SEWAGE")) {
        return false;
    }

    if (definition.domain == InfrastructureDomain::Rails) {
        static constexpr std::array<std::wstring_view, 2> forms{L"SURFACE", L"TUNNEL"};
        if (!validateSingleClosedValue(L"FORM", forms, L"SURFACE or TUNNEL")) return false;
    } else if (definition.domain == InfrastructureDomain::RoadBridges ||
               definition.domain == InfrastructureDomain::RailBridges ||
               definition.domain == InfrastructureDomain::FootBridges) {
        static constexpr std::array<std::wstring_view, 1> forms{L"BRIDGE"};
        if (!validateSingleClosedValue(L"FORM", forms, L"BRIDGE")) return false;
    } else if (First(definition.directives, L"FORM")) {
        const Directive* form = First(definition.directives, L"FORM");
        Issue(issues, definition.file, form->line,
            L"$FORM is not valid for this infrastructure domain");
        return false;
    }

    if (definition.domain == InfrastructureDomain::Rails ||
        definition.domain == InfrastructureDomain::RailBridges) {
        static constexpr std::array<std::wstring_view, 3> powerModes{
            L"NONE", L"OVERHEAD", L"INTEGRATED"};
        if (!validateSingleClosedValue(L"POWER_MODE", powerModes,
                L"NONE, OVERHEAD, or INTEGRATED")) return false;
    } else if (definition.domain == InfrastructureDomain::RoadBridges) {
        static constexpr std::array<std::wstring_view, 3> powerModes{
            L"NONE", L"TRAM", L"TROLLEY"};
        if (!validateSingleClosedValue(L"POWER_MODE", powerModes,
                L"NONE, TRAM, or TROLLEY")) return false;
    } else if (First(definition.directives, L"POWER_MODE")) {
        const Directive* power = First(definition.directives, L"POWER_MODE");
        Issue(issues, definition.file, power->line,
            L"$POWER_MODE is not valid for this infrastructure domain");
        return false;
    }

    const auto parsedScalar = [&](const std::wstring_view token) -> std::optional<float> {
        const Directive* directive = First(definition.directives, token);
        if (!directive || directive->arguments.size() != 1) return std::nullopt;
        return ParseFloat(directive->arguments.front());
    };
    const auto radiusMin = parsedScalar(L"MINIMUM_RADIUS");
    const auto radiusDefault = parsedScalar(L"INITIAL_CURVE_RADIUS");
    const auto radiusMax = parsedScalar(L"MAXIMUM_SELECTABLE_RADIUS");
    if ((radiusMin && radiusDefault && *radiusMin > *radiusDefault) ||
        (radiusDefault && radiusMax && *radiusDefault > *radiusMax) ||
        (radiusMin && radiusMax && *radiusMin > *radiusMax)) {
        Issue(issues, definition.file, 0, L"curve radii must satisfy minimum <= default <= maximum");
        return false;
    }
    if (const auto minimumHeight = parsedScalar(L"MIN_HEIGHT"); minimumHeight &&
        *minimumHeight > parsedScalar(L"MAX_END_HEIGHT").value_or(35.0f)) {
        Issue(issues, definition.file, 0, L"$MIN_HEIGHT cannot exceed $MAX_END_HEIGHT");
        return false;
    }
    if (const auto minimum = parsedScalar(L"MIN_ENDPOINT_CONNECTION_ANGLE"); minimum) {
        const auto maximum = parsedScalar(L"MAX_ENDPOINT_CONNECTION_ANGLE");
        if (maximum && *minimum > *maximum) {
            const Directive* directive = First(definition.directives,
                L"MIN_ENDPOINT_CONNECTION_ANGLE");
            Issue(issues, definition.file, directive ? directive->line : 0,
                L"$MIN_ENDPOINT_CONNECTION_ANGLE cannot exceed the maximum");
            return false;
        }
    }
    return true;
}

std::optional<float> FloatValue(const DefinitionDraft&, std::wstring_view);
std::wstring StringValue(const DefinitionDraft&, std::wstring_view);
bool ResolveConfiguredCurve(const DefinitionDraft&, NetworkCurveLimits&, std::vector<RegistryIssue>&);
#include "registry/external_domain_schema.inl"

bool ValidateDomainRequirements(const DefinitionDraft& definition,
    std::vector<RegistryIssue>& issues) {
    bool valid = RequireDirective(definition, L"ICON", issues);
    if (IsRegistryOnlyDomain(definition.domain)) return valid && ValidateExternalDomain(definition, issues);
    const auto requireAll = [&](std::initializer_list<std::wstring_view> tokens) {
        for (const auto token : tokens) valid = RequireDirective(definition, token, issues) && valid;
    };
    switch (definition.domain) {
    case InfrastructureDomain::Roads:
        requireAll({L"MAX_DRIVING_SPEED", L"MAX_WALKING_SPEED",
            L"FOUNDATION_TEXTURE"});
        valid = !definition.lanes.empty() && valid;
        if (definition.lanes.empty()) Issue(issues, definition.file, 0, L"road requires at least one lane");
        break;
    case InfrastructureDomain::RoadBridges:
        requireAll({L"MAX_DRIVING_SPEED", L"MAX_WALKING_SPEED", L"PRIMARY_MODEL",
            L"SECONDARY_MODEL", L"PILLAR_MODEL", L"PRIMARY_MATERIAL",
            L"SECONDARY_MATERIAL", L"PILLAR_MATERIAL"});
        valid = !definition.lanes.empty() && valid;
        if (definition.lanes.empty()) Issue(issues, definition.file, 0, L"road bridge requires lanes");
        break;
    case InfrastructureDomain::Rails:
        requireAll({L"MAX_SPEED", L"RAIL_CLASS", L"POWER_MODE"});
        if (const Directive* form = First(definition.directives, L"FORM");
            form && form->arguments.size() == 1 && Upper(form->arguments.front()) == L"TUNNEL") {
            requireAll({L"ENTRANCE_MODEL", L"PORTAL_MATERIAL"});
        }
        break;
    case InfrastructureDomain::RailBridges:
        requireAll({L"MAX_SPEED", L"RAIL_CLASS", L"POWER_MODE",
            L"PRIMARY_MODEL",
            L"SECONDARY_MODEL", L"PILLAR_MODEL", L"PRIMARY_MATERIAL",
            L"SECONDARY_MATERIAL", L"PILLAR_MATERIAL"});
        break;
    case InfrastructureDomain::Footpaths:
        requireAll({L"MAX_DRIVING_SPEED", L"MAX_WALKING_SPEED",
            L"FOUNDATION_TEXTURE"});
        valid = !definition.lanes.empty() && valid;
        if (definition.lanes.empty()) Issue(issues, definition.file, 0, L"footpath requires a lane");
        break;
    case InfrastructureDomain::FootBridges:
        // Footbridge definitions reuse the footpath surface/lane schema and add
        // the native deck, secondary and pillar bindings of a bridge form.
        requireAll({L"MAX_DRIVING_SPEED", L"MAX_WALKING_SPEED",
            L"FOUNDATION_TEXTURE", L"PRIMARY_MODEL", L"SECONDARY_MODEL",
            L"PILLAR_MODEL", L"PRIMARY_MATERIAL", L"SECONDARY_MATERIAL",
            L"PILLAR_MATERIAL"});
        valid = !definition.lanes.empty() && valid;
        if (definition.lanes.empty())
            Issue(issues, definition.file, 0, L"foot bridge requires a lane");
        break;
    case InfrastructureDomain::Electricity:
        requireAll({L"CAPACITY_MW"});
        if (definition.subcategory.find(L"UNDERGROUND") != std::wstring::npos) {
            requireAll({L"CABLE_MODEL", L"CABLE_MATERIAL",
                L"PORTAL_MODEL", L"PORTAL_MATERIAL"});
        } else {
            requireAll({L"PYLON_MODEL", L"PILLAR_MATERIAL", L"WIRES_MATERIAL",
                L"WIRE_REFERENCE", L"WIRE_ATTACHMENT"});
        }
        break;
    case InfrastructureDomain::WaterSewage:
        requireAll({L"NETWORK_KIND", L"EFFECTIVE_RADIUS", L"NOMINAL_FLOW_SCALE",
            L"VISUAL_DIAMETER", L"PLACEMENT_WIDTH", L"PRIMARY_MODEL", L"SECONDARY_MODEL"});
        if (const Directive* network = First(definition.directives, L"NETWORK_KIND");
            network && network->arguments.size() == 1 &&
            Upper(network->arguments.front()) == L"SEWAGE") {
            // Native shaft generation consumes both roles without a null path.
            // Reject before loading assets or allocating a persistent identity.
            requireAll({L"PILLAR_MODEL", L"CHANNEL_MODEL"});
        }
        break;
    case InfrastructureDomain::Heating:
        requireAll({L"CAPACITY", L"PRIMARY_MODEL", L"MATERIAL"});
        if (definition.subcategory.find(L"UNDERGROUND") != std::wstring::npos) {
            requireAll({L"PORTAL_MODEL"});
        } else {
            requireAll({L"SECONDARY_MODEL", L"PILLAR_MODEL"});
        }
        break;
    case InfrastructureDomain::Fences:
        requireAll({L"FENCE_STYLE", L"PRIMARY_MODEL", L"SECONDARY_MODEL", L"PRIMARY_MATERIAL", L"SECONDARY_MATERIAL"});
        break;
    }
    return valid && ValidateDirectiveValues(definition, issues);
}

std::optional<float> FloatValue(const DefinitionDraft& definition,
    const std::wstring_view token) {
    const Directive* directive = First(definition.directives, token);
    if (!directive || directive->arguments.size() != 1) return std::nullopt;
    return ParseFloat(directive->arguments.front());
}

std::wstring StringValue(const DefinitionDraft& definition,
    const std::wstring_view token) {
    const Directive* directive = First(definition.directives, token);
    if (!directive || directive->arguments.size() != 1) return {};
    return Upper(directive->arguments.front());
}

bool ResolveConfiguredCurve(const DefinitionDraft& definition, NetworkCurveLimits& curve,
    std::vector<RegistryIssue>& issues) {
    curve.minimumRadiusMeters = FloatValue(definition, L"MINIMUM_RADIUS").value_or(curve.minimumRadiusMeters);
    curve.defaultRadiusMeters = FloatValue(definition, L"INITIAL_CURVE_RADIUS").value_or(curve.defaultRadiusMeters);
    curve.maximumRadiusMeters = FloatValue(definition, L"MAXIMUM_SELECTABLE_RADIUS").value_or(curve.maximumRadiusMeters);
    if (curve.minimumRadiusMeters > curve.defaultRadiusMeters || curve.defaultRadiusMeters > curve.maximumRadiusMeters) {
        Issue(issues, definition.file, 0, definition.internalName +
            L" -> resolved curve radii require MINIMUM_RADIUS <= INITIAL_CURVE_RADIUS <= MAXIMUM_SELECTABLE_RADIUS (including omitted defaults)");
        return false;
    }
    return true;
}

std::optional<Float3> CoordinateValue(const Directive* const directive) {
    if (!directive || directive->arguments.size() != 3) return std::nullopt;
    const auto x = ParseFloat(directive->arguments[0]);
    const auto y = ParseFloat(directive->arguments[1]);
    const auto z = ParseFloat(directive->arguments[2]);
    if (!x || !y || !z) return std::nullopt;
    return Float3{*x, *y, *z};
}

bool ParseRailConversion(const DefinitionDraft& definition, RailConversionData& output,
    std::vector<RegistryIssue>& issues) {
    for (const auto& token : definition.directives) {
        if (token.token != L"CONVERT_TO" && token.token != L"CONVERSION_GROUP") continue;
        if (token.arguments.size()!=1 || token.arguments[0].empty()) {
            Issue(issues,definition.file,token.line,L"$"+token.token+L" expects one non-empty name");return false;
        }
        const auto& name=token.arguments[0];
        if(token.token==L"CONVERSION_GROUP") {
            if(!output.group.empty()){Issue(issues,definition.file,token.line,L"repeated $CONVERSION_GROUP");return false;}
            output.group=name;
        } else {
            if(name==definition.internalName || std::find(output.targets.begin(),output.targets.end(),name)!=output.targets.end()) {
                Issue(issues,definition.file,token.line,L"self or repeated $CONVERT_TO target");return false;
            }
            output.targets.push_back(name);
        }
    }
    return true;
}
// References are validated while all definitions are still drafts, before
// asset loading, localization, persistent identities and registry publication.
// A conversion requires a shared $VEHICLE_GROUP of rail_classes.ini: the vanilla
// upgrade of wooden track to concrete or electric track changes the class, not
// the trains that run on it. An unknown class matches only itself.
void ValidateRailConversionDrafts(std::vector<DefinitionDraft>& drafts,std::vector<RegistryIssue>& issues,
    const std::vector<RailClassDefinition>& railClasses) {
    const auto groupsOf=[&](const std::wstring& name)->const std::vector<std::wstring>* {
        const std::wstring key=Upper(name);
        for(const auto& railClass:railClasses)if(Upper(railClass.internalName)==key&&!railClass.vehicleGroups.empty())
            return &railClass.vehicleGroups;
        return nullptr;
    };
    const auto sharesGroup=[&](const std::wstring& first,const std::wstring& second) {
        const auto* a=groupsOf(first);const auto* b=groupsOf(second);
        if(!a||!b)return !a&&!b&&Upper(first)==Upper(second);
        return std::any_of(a->begin(),a->end(),[&](const auto& group){
            return std::find(b->begin(),b->end(),group)!=b->end();
        });
    };
    struct View {RailConversionData* conversion{};RailPowerMode power{};int form{};};
    const auto view=[](DefinitionDraft& d)->View {
        if(!d.domainData)return {};
        if(auto* r=std::get_if<RailDefinitionData>(&*d.domainData))return {&r->conversion,r->powerMode,r->tunnel?2:0};
        if(auto* r=std::get_if<RailBridgeDefinitionData>(&*d.domainData))return {&r->conversion,r->powerMode,1};
        return {};
    };
    std::vector<bool> rejected(drafts.size());
    std::unordered_map<std::wstring,std::size_t> names;
    for(std::size_t i=0;i<drafts.size();++i)names.emplace(drafts[i].internalName,i);
    const auto reject=[&](std::size_t i,const std::wstring& why){
        if(!rejected[i])Issue(issues,drafts[i].file,0,drafts[i].internalName+L" -> "+why);rejected[i]=true;
    };
    for(std::size_t i=0;i<drafts.size();++i){
        const auto a=view(drafts[i]);if(!a.conversion)continue;
        if(!a.form&&!a.conversion->group.empty())reject(i,L"CONVERSION_GROUP requires a bridge or tunnel");
        if(drafts[i].disabled||a.conversion->group.empty())continue;
        for(std::size_t j=i+1;j<drafts.size();++j){const auto b=view(drafts[j]);
            if(!b.conversion||drafts[j].disabled)continue;
            if(a.conversion->group==b.conversion->group&&drafts[i].railClassName==drafts[j].railClassName&&a.power==b.power&&a.form==b.form){
                reject(i,L"ambiguous conversion group/power/class member: "+drafts[j].internalName);
                reject(j,L"ambiguous conversion group/power/class member: "+drafts[i].internalName);
            }
        }
    }
    bool changed{};
    do {changed=false;for(std::size_t i=0;i<drafts.size();++i){
        if(rejected[i])continue;const auto a=view(drafts[i]);if(!a.conversion)continue;
        for(const auto& name:a.conversion->targets){const auto found=names.find(name);
            if(found==names.end()||rejected[found->second]){reject(i,L"CONVERT_TO target missing or rejected: "+name);changed=true;break;}
            const auto& target=drafts[found->second];const auto b=view(drafts[found->second]);
            if(!b.conversion||b.form||target.disabled||!target.placeable||!sharesGroup(target.railClassName,drafts[i].railClassName)){
                reject(i,L"CONVERT_TO requires a placeable surface rail of the same vehicle group: "+name);changed=true;break;
            }
            if(a.form&&!a.conversion->group.empty()){
                // The group member of the target's class; without one (a wooden bridge electrified with concrete
                // track) the member that keeps the bridge's own class.
                const auto count=[&](const std::wstring& railClass){
                    std::size_t matches{};
                    for(std::size_t j=0;j<drafts.size();++j){const auto candidate=view(drafts[j]);
                        if(j!=i&&!rejected[j]&&!drafts[j].disabled&&drafts[j].placeable&&candidate.conversion&&candidate.form==a.form&&
                           candidate.power==b.power&&drafts[j].railClassName==railClass&&candidate.conversion->group==a.conversion->group)++matches;
                    }
                    return matches;
                };
                std::size_t matches=count(target.railClassName);
                if(matches==0&&target.railClassName!=drafts[i].railClassName)matches=count(drafts[i].railClassName);
                if(matches!=1){reject(i,L"CONVERT_TO has no unique matching form in group: "+name);changed=true;break;}
            }
        }
    }}while(changed);
    std::size_t index{};std::erase_if(drafts,[&](const DefinitionDraft&){return rejected[index++];});
}

bool ParseRailPowerMode(const DefinitionDraft& definition, RailPowerMode& output,
    std::vector<RegistryIssue>& issues) {
    const Directive* directive = First(definition.directives, L"POWER_MODE");
    const std::wstring value = StringValue(definition, L"POWER_MODE");
    if (value == L"NONE") output = RailPowerMode::None;
    else if (value == L"OVERHEAD") output = RailPowerMode::Overhead;
    else if (value == L"INTEGRATED") output = RailPowerMode::Integrated;
    else {
        Issue(issues, definition.file, directive ? directive->line : 0,
            L"rail $POWER_MODE expects NONE, OVERHEAD, or INTEGRATED");
        return false;
    }
    return true;
}

bool BuildDomainData(DefinitionDraft& definition, std::vector<RegistryIssue>& issues) {
    if (IsRegistryOnlyDomain(definition.domain)) return BuildExternalDomain(definition, issues);
    const auto placement = [&] {
        RoadPlacementProperties value;
        value.maximumSlopeComponent = FloatValue(definition, L"MAX_SLOPE_COMPONENT");
        value.maximumSampleTurnAngle = FloatValue(definition, L"MAX_SAMPLE_TURN_ANGLE");
        value.minimumCurveRadiusMeters = FloatValue(definition, L"MINIMUM_RADIUS");
        value.defaultCurveRadiusMeters = FloatValue(definition, L"INITIAL_CURVE_RADIUS");
        value.maximumCurveRadiusMeters = FloatValue(definition, L"MAXIMUM_SELECTABLE_RADIUS");
        value.placementClearanceMeters = FloatValue(definition, L"PLACEMENT_CLEARANCE");
        return value;
    };
    switch (definition.domain) {
    case InfrastructureDomain::Roads: {
        RoadDefinitionData data;
        data.textureVScale = FloatValue(definition, L"TEXTURE_V_SCALE").value_or(data.textureVScale);
        data.maximumCrossSlopeAngleRadians = FloatValue(definition, L"MAX_CROSS_SLOPE_ANGLE").value_or(data.maximumCrossSlopeAngleRadians);
        data.earthworkSlopeAngleRadians = FloatValue(definition, L"EARTHWORK_SLOPE_ANGLE").value_or(data.earthworkSlopeAngleRadians);
        data.sampleDistanceMeters = FloatValue(definition, L"SAMPLE_DISTANCE").value_or(data.sampleDistanceMeters);
        data.verticalOffsetMeters = FloatValue(definition, L"VERTICAL_OFFSET").value_or(data.verticalOffsetMeters);
        data.maximumDrivingSpeedKmh = *FloatValue(definition, L"MAX_DRIVING_SPEED");
        data.walkingSpeedPercent = *FloatValue(definition, L"MAX_WALKING_SPEED");
        data.rainSensitive = First(definition.directives, L"RAIN_SENSITIVE") != nullptr;
        data.placement = placement();
        definition.domainData = std::move(data);
        return true;
    }
    case InfrastructureDomain::RoadBridges: {
        RoadBridgeDefinitionData data;
        data.textureVScale = FloatValue(definition, L"TEXTURE_V_SCALE").value_or(data.textureVScale);
        data.maximumDrivingSpeedKmh = *FloatValue(definition, L"MAX_DRIVING_SPEED");
        data.walkingSpeedPercent = *FloatValue(definition, L"MAX_WALKING_SPEED");
        data.placement = placement();
        data.placementClearanceMeters = FloatValue(definition, L"PLACEMENT_CLEARANCE");
        data.deckVerticalOffsetMeters = FloatValue(definition, L"DECK_VERTICAL_OFFSET");
        data.surfaceVerticalOffsetMeters = FloatValue(definition, L"SURFACE_VERTICAL_OFFSET").value_or(0.0f);
        data.meshWidthFactor = FloatValue(definition, L"MESH_WIDTH_FACTOR");
        data.pillarDistanceMeters = FloatValue(definition, L"PILLAR_DISTANCE");
        data.pillarSpacingMeters = FloatValue(definition, L"PILLAR_SPACING");
        data.curvedAlignment = First(definition.directives, L"CURVED_ALIGNMENT") != nullptr;
        data.minimumCurveRadiusMeters = FloatValue(definition, L"BRIDGE_MINIMUM_RADIUS");
        data.maximumSlopePercent = FloatValue(definition, L"BRIDGE_MAXIMUM_GRADE");
        data.isRamp = First(definition.directives, L"IS_RAMP") != nullptr;
        data.allowMerge = First(definition.directives, L"ALLOW_MERGE") != nullptr;
        if (data.allowMerge) {
            const auto* offsets = First(definition.directives, L"SIDE_OFFSETS");
            data.sideOffsetsMeters = {*ParseFloat(offsets->arguments[0]),
                *ParseFloat(offsets->arguments[1])};
        }
        definition.domainData = std::move(data);
        return true;
    }
    case InfrastructureDomain::Rails: {
        RailDefinitionData data;
        data.textureVScale = FloatValue(definition, L"TEXTURE_V_SCALE").value_or(data.textureVScale);
        data.maximumSpeedKmh = *FloatValue(definition, L"MAX_SPEED");
        definition.railClassName = StringValue(definition, L"RAIL_CLASS");
        data.tunnel = StringValue(definition, L"FORM") == L"TUNNEL";
        if (data.tunnel) {
            auto& geometry = data.tunnelGeometry;
            geometry.tubeTextureUScale = FloatValue(definition, L"TUBE_TEXTURE_U_SCALE").value_or(geometry.tubeTextureUScale);
            geometry.tubeWidthMeters = FloatValue(definition, L"TUNNEL_TUBE_WIDTH").value_or(geometry.tubeWidthMeters);
            geometry.tubeHeightMeters = FloatValue(definition, L"TUNNEL_TUBE_HEIGHT").value_or(geometry.tubeHeightMeters);
            geometry.maximumEndpointGradePercent = FloatValue(definition, L"TUNNEL_MAXIMUM_GRADE").value_or(geometry.maximumEndpointGradePercent);
            geometry.maximumEndDepthMeters = FloatValue(definition, L"TUNNEL_MAXIMUM_END_DEPTH").value_or(geometry.maximumEndDepthMeters);
            geometry.undergroundEndDepthMeters = FloatValue(definition, L"TUNNEL_UNDERGROUND_END_DEPTH").value_or(geometry.undergroundEndDepthMeters);
            geometry.minimumCoverMeters = FloatValue(definition, L"TUNNEL_MINIMUM_COVER").value_or(geometry.minimumCoverMeters);
            geometry.approachLengthMeters = FloatValue(definition, L"TUNNEL_APPROACH_LENGTH").value_or(geometry.approachLengthMeters);
            geometry.portalTerrainThresholdMeters = FloatValue(definition, L"PORTAL_TERRAIN_THRESHOLD").value_or(geometry.portalTerrainThresholdMeters);
            geometry.bottomOffsetMeters = FloatValue(definition, L"TUNNEL_BOTTOM_OFFSET").value_or(geometry.bottomOffsetMeters);
            geometry.undergroundApproachThresholdMeters = FloatValue(definition, L"TUNNEL_UNDERGROUND_APPROACH_THRESHOLD").value_or(geometry.undergroundApproachThresholdMeters);
            geometry.undergroundApproachLengthMeters = FloatValue(definition, L"TUNNEL_UNDERGROUND_APPROACH_LENGTH").value_or(geometry.undergroundApproachLengthMeters);
            const auto count = [&](std::wstring_view token, std::uint32_t fallback) {
                const auto* directive = First(definition.directives, token);
                return directive ? static_cast<std::uint32_t>(*ParseInt(directive->arguments.front())) : fallback;
            };
            geometry.minimumSampleCount = count(L"TUNNEL_MINIMUM_SAMPLES", geometry.minimumSampleCount);
            geometry.minimumSampleCountOneUndergroundEnd = count(L"TUNNEL_MINIMUM_SAMPLES_ONE_UNDERGROUND_END", geometry.minimumSampleCountOneUndergroundEnd);
            geometry.minimumSampleCountBothUndergroundEnds = count(L"TUNNEL_MINIMUM_SAMPLES_BOTH_UNDERGROUND_ENDS", geometry.minimumSampleCountBothUndergroundEnds);
            if (geometry.minimumSampleCountBothUndergroundEnds > geometry.minimumSampleCountOneUndergroundEnd ||
                geometry.minimumSampleCountOneUndergroundEnd > geometry.minimumSampleCount) {
                Issue(issues, definition.file, 0, L"rail tunnel sample minima require both-underground <= one-underground <= ordinary");
                return false;
            }
        }
        data.sleeperDistanceMeters = FloatValue(definition, L"SLEEPER_DISTANCE");
        data.placementClearanceMeters = FloatValue(definition, L"PLACEMENT_CLEARANCE");
        if (!ParseRailPowerMode(definition, data.powerMode, issues) ||
            !ParseRailConversion(definition, data.conversion, issues)) return false;
        definition.domainData = std::move(data);
        return true;
    }
    case InfrastructureDomain::RailBridges: {
        RailBridgeDefinitionData data;
        data.pillarsInsideBuildingsOnly = First(definition.directives, L"PILLARS_INSIDE_BUILDINGS_ONLY") != nullptr;
        data.maxSpanLengthMeters = FloatValue(definition, L"MAX_SPAN_LENGTH");
        data.textureVScale = FloatValue(definition, L"TEXTURE_V_SCALE").value_or(data.textureVScale);
        data.trackOffset = FloatValue(definition, L"TRACK_VERTICAL_OFFSET").value_or(0.0f);
        data.curvedAlignment = First(definition.directives, L"CURVED_ALIGNMENT") != nullptr;
        data.maximumSpeedKmh = *FloatValue(definition, L"MAX_SPEED");
        definition.railClassName = StringValue(definition, L"RAIL_CLASS");
        data.sleeperDistanceMeters = FloatValue(definition, L"SLEEPER_DISTANCE");
        data.placementClearanceMeters = FloatValue(definition, L"PLACEMENT_CLEARANCE");
        data.deckVerticalOffsetMeters = FloatValue(definition, L"DECK_VERTICAL_OFFSET");
        data.pillarDistanceMeters = FloatValue(definition, L"PILLAR_DISTANCE");
        if (!ParseRailPowerMode(definition, data.powerMode, issues) ||
            !ParseRailConversion(definition, data.conversion, issues)) return false;
        definition.domainData = std::move(data);
        return true;
    }
    case InfrastructureDomain::Footpaths: {
        FootpathDefinitionData data;
        data.textureVScale = FloatValue(definition, L"TEXTURE_V_SCALE").value_or(data.textureVScale);
        data.maximumCrossSlopeAngleRadians = FloatValue(definition, L"MAX_CROSS_SLOPE_ANGLE").value_or(data.maximumCrossSlopeAngleRadians);
        data.sampleDistanceMeters = FloatValue(definition, L"SAMPLE_DISTANCE").value_or(data.sampleDistanceMeters);
        data.verticalOffsetMeters = FloatValue(definition, L"VERTICAL_OFFSET").value_or(data.verticalOffsetMeters);
        data.maximumRoadVehicleSpeedKmh = *FloatValue(definition, L"MAX_DRIVING_SPEED");
        data.walkingSpeedPercent = *FloatValue(definition, L"MAX_WALKING_SPEED");
        data.placement = placement();
        definition.domainData = std::move(data);
        return true;
    }
    case InfrastructureDomain::FootBridges: {
        FootBridgeDefinitionData data;
        data.textureVScale = FloatValue(definition, L"TEXTURE_V_SCALE").value_or(data.textureVScale);
        data.maximumRoadVehicleSpeedKmh = *FloatValue(definition, L"MAX_DRIVING_SPEED");
        data.walkingSpeedPercent = *FloatValue(definition, L"MAX_WALKING_SPEED");
        data.placement = placement();
        definition.domainData = std::move(data);
        return true;
    }
    case InfrastructureDomain::Electricity: {
        ElectricityDefinitionData data;
        const bool lowVoltage = definition.category.find(L"LOW_VOLTAGE") != std::wstring::npos;
        const bool underground = definition.subcategory.find(L"UNDERGROUND") != std::wstring::npos;
        data.curve = lowVoltage ? NetworkCurveLimits{7.0f, 7.0f, 15.0f} : NetworkCurveLimits{10.0f, 10.0f, 15.0f};
        if (!ResolveConfiguredCurve(definition, data.curve, issues)) return false;
        if (underground) {
            data.sampleDistanceMeters = FloatValue(definition, L"SAMPLE_DISTANCE").value_or(2.5f);
            data.undergroundOffsetMeters = FloatValue(definition, L"UNDERGROUND_OFFSET").value_or(-0.9f);
            data.portalTerrainThresholdMeters = FloatValue(definition, L"PORTAL_TERRAIN_THRESHOLD").value_or(1.5f);
        }
        else data.verticalOffsetMeters = FloatValue(definition, L"VERTICAL_OFFSET").value_or(lowVoltage ? 8.0f : 20.0f);
        data.placementClearanceMeters = FloatValue(definition, L"PLACEMENT_CLEARANCE").value_or(lowVoltage ? 2.0f : 10.0f);
        data.capacityMw = *FloatValue(definition, L"CAPACITY_MW");
        data.pillarDistanceMeters = FloatValue(definition, L"PILLAR_DISTANCE");
        if (underground && !data.pillarDistanceMeters) data.pillarDistanceMeters = lowVoltage ? 25.0f : 104.0f;
        data.modelExtentFactor = FloatValue(definition, L"MODEL_EXTENT_FACTOR");
        data.wireReference = CoordinateValue(First(definition.directives, L"WIRE_REFERENCE"));
        for (const auto& directive : definition.directives) {
            if (directive.token != L"WIRE_ATTACHMENT") continue;
            const auto attachment = CoordinateValue(&directive);
            if (attachment) data.wireAttachments.push_back(*attachment);
        }
        if (const auto* order = First(definition.directives, L"WIRE_ENDPOINT_ORDER")) {
            // ValidateDirectiveValues checked the complete permutation before
            // this temporary definition can reach loading or publication.
            for (const auto& argument : order->arguments)
                data.wireEndpointOrder.push_back(static_cast<std::uint32_t>(*ParseInt(argument)));
        }
        definition.domainData = std::move(data);
        return true;
    }
    case InfrastructureDomain::WaterSewage: {
        WaterSewageDefinitionData data;
        if (!ResolveConfiguredCurve(definition, data.curve, issues)) return false;
        data.sampleDistanceMeters = FloatValue(definition, L"SAMPLE_DISTANCE").value_or(data.sampleDistanceMeters);
        const Directive* network = First(definition.directives, L"NETWORK_KIND");
        const std::wstring networkKind = StringValue(definition, L"NETWORK_KIND");
        if (networkKind == L"WATER") data.networkKind = WaterSewageNetworkKind::Water;
        else if (networkKind == L"SEWAGE") data.networkKind = WaterSewageNetworkKind::Sewage;
        else {
            Issue(issues, definition.file, network ? network->line : 0,
                L"$NETWORK_KIND expects WATER or SEWAGE");
            return false;
        }
        data.effectiveRadiusMeters = *FloatValue(definition, L"EFFECTIVE_RADIUS");
        data.nominalFlowScale = *FloatValue(definition, L"NOMINAL_FLOW_SCALE");
        data.visualDiameterMeters = *FloatValue(definition, L"VISUAL_DIAMETER");
        data.placementWidthMeters = *FloatValue(definition, L"PLACEMENT_WIDTH");
        data.undergroundOffsetMeters = FloatValue(definition, L"UNDERGROUND_OFFSET");
        data.headLimit = FloatValue(definition, L"HEAD_LIMIT");
        data.transferFactor = FloatValue(definition, L"TRANSFER_FACTOR");
        data.timeBase = FloatValue(definition, L"TIME_BASE");
        data.timeMultiplier = FloatValue(definition, L"TIME_MULTIPLIER");
        data.gravityHeightTolerance = FloatValue(definition, L"GRAVITY_HEIGHT_TOLERANCE");
        data.pumpEnergyReferenceRadius = FloatValue(definition, L"PUMP_ENERGY_REFERENCE_RADIUS");
        definition.domainData = std::move(data);
        return true;
    }
    case InfrastructureDomain::Heating: {
        HeatingDefinitionData data;
        if (!ResolveConfiguredCurve(definition, data.curve, issues)) return false;
        data.undergroundOffsetMeters = FloatValue(definition, L"UNDERGROUND_OFFSET").value_or(data.undergroundOffsetMeters);
        data.portalTerrainThresholdMeters = FloatValue(definition, L"PORTAL_TERRAIN_THRESHOLD").value_or(data.portalTerrainThresholdMeters);
        data.pillarDistanceMeters = FloatValue(definition, L"PILLAR_DISTANCE").value_or(data.pillarDistanceMeters);
        data.maximumRunLengthMeters = FloatValue(definition, L"MAX_RUN_LENGTH").value_or(data.maximumRunLengthMeters);
        if (const auto* stack = First(definition.directives, L"PILLAR_STACK_LIMIT"))
            data.pillarStackLimit = static_cast<std::uint32_t>(*ParseInt(stack->arguments.front()));
        data.sampleDistanceMeters = FloatValue(definition, L"SAMPLE_DISTANCE").value_or(data.sampleDistanceMeters);
        data.verticalOffsetMeters = FloatValue(definition, L"VERTICAL_OFFSET").value_or(data.verticalOffsetMeters);
        data.placementClearanceMeters = FloatValue(definition, L"PLACEMENT_CLEARANCE").value_or(data.placementClearanceMeters);
        data.capacity = *FloatValue(definition, L"CAPACITY");
        definition.domainData = data;
        return true;
    }
    case InfrastructureDomain::Fences: {
        FenceDefinitionData data;
        data.textureVScale = FloatValue(definition, L"TEXTURE_V_SCALE").value_or(data.textureVScale);
        data.maximumSlopeComponent = FloatValue(definition, L"MAX_SLOPE_COMPONENT").value_or(data.maximumSlopeComponent);
        data.style = StringValue(definition, L"FENCE_STYLE") == L"PANEL" ? 1 : 0;
        data.centerlineSampleSpacingMeters = FloatValue(definition, L"CENTERLINE_SAMPLE_SPACING").value_or(2.0f);
        data.placementClearanceRadiusMeters = FloatValue(definition, L"PLACEMENT_CLEARANCE").value_or(0.5f);
        data.verticalOffsetMeters = FloatValue(definition, L"VERTICAL_OFFSET").value_or(-0.05f);
        data.minimumRadiusMeters = FloatValue(definition, L"MINIMUM_RADIUS").value_or(0.1f);
        data.maximumSelectableRadiusMeters = FloatValue(definition, L"MAXIMUM_SELECTABLE_RADIUS").value_or(200.0f);
        data.initialCurveRadiusMeters = FloatValue(definition, L"INITIAL_CURVE_RADIUS").value_or(10.0f);
        if (data.minimumRadiusMeters > data.maximumSelectableRadiusMeters ||
            data.initialCurveRadiusMeters < data.minimumRadiusMeters ||
            data.initialCurveRadiusMeters > data.maximumSelectableRadiusMeters) {
            Issue(issues, definition.file, 0,
                L"fence radii require MINIMUM_RADIUS <= INITIAL_CURVE_RADIUS <= MAXIMUM_SELECTABLE_RADIUS");
            return false;
        }
        definition.domainData = data;
        return true;
    }
    }
    return false;
}

std::wstring Classification(const std::vector<Directive>& directives,
    std::wstring_view genericToken, std::wstring_view prefix) {
    if (const Directive* direct = First(directives, genericToken);
        direct && direct->arguments.size() == 1) {
        return Upper(direct->arguments.front());
    }
    for (const auto& directive : directives) {
        if (directive.token.starts_with(prefix) && directive.token.size() > prefix.size()) {
            return directive.token.substr(prefix.size());
        }
    }
    return {};
}

bool ValidateFenceDirectives(const DefinitionDraft& definition,
    std::vector<RegistryIssue>& issues) {
    static const std::unordered_set<std::wstring> strings{
        L"INTERNAL_NAME", L"NAME_STR", L"NAME", L"ICON", L"CATEGORY", L"SUBCATEGORY",
        L"RESEARCH_REQUIRED", L"PRIMARY_MODEL", L"SECONDARY_MODEL", L"PRIMARY_MATERIAL", L"SECONDARY_MATERIAL",
        L"BLUEPRINT_TEXTURE", L"FENCE_STYLE"};
    static const std::unordered_set<std::wstring> scalars{
        L"CENTERLINE_SAMPLE_SPACING",
        L"PLACEMENT_CLEARANCE", L"VERTICAL_OFFSET", L"MINIMUM_RADIUS",
        L"MAXIMUM_SELECTABLE_RADIUS", L"INITIAL_CURVE_RADIUS", L"MAX_SLOPE_COMPONENT", L"TEXTURE_V_SCALE"};
    static const std::unordered_set<std::wstring> phaseTokens{
        L"PHASE", L"AMOUNT_BASIS", L"COST_RESOURCE",
        L"SHOW", L"ACTIVE_FROM_YEAR", L"ACTIVE_BEFORE_YEAR"};
    std::unordered_set<std::wstring> seen;
    for (const auto& directive : definition.directives) {
        const auto& token = directive.token;
        if (phaseTokens.contains(token) || token == L"INSTANT_CONSTRUCTION" || token == L"COST_BUILD_MODIFY" ||
            token == L"COLLECTION_STR" || token == L"COLLECTION_ICON") continue;
        const bool classification = token.starts_with(L"CATEGORY_") || token.starts_with(L"SUBCATEGORY_");
        const bool integer = token == L"MAINTYPE" || token == L"SUBTYPE" ||
            token == L"YEAR_REQUIRED";
        const auto fail = [&](const std::wstring& reason) {
            Issue(issues, definition.file, directive.line,
                definition.internalName + L" -> $" + token + L" " + reason);
            return false;
        };
        if (token == L"PLACEMENT_CLEARANCE_RADIUS")
            return fail(L"is no longer supported; use $PLACEMENT_CLEARANCE (the margin in metres, default 0.5)");
        if (!strings.contains(token) && !scalars.contains(token) && !integer &&
            !classification && token != L"DISABLED" && token != L"IS_NATIVE") return fail(L"is not a supported fence directive");
        const std::wstring singleton = classification
            ? (token.starts_with(L"SUBCATEGORY_") ? L"SUBCATEGORY" : L"CATEGORY") : token;
        if (!seen.insert(singleton).second) return fail(L"may occur once");
        if (classification || token == L"DISABLED" || token == L"IS_NATIVE") {
            if (!directive.arguments.empty()) return fail(L"takes no arguments");
        } else if (directive.arguments.size() != 1 || directive.arguments.front().empty()) {
            return fail(L"expects one non-empty value");
        } else if (token == L"FENCE_STYLE") {
            const auto value = Upper(directive.arguments.front());
            if (value != L"PANEL" && value != L"MESH") return fail(L"expects PANEL or MESH");
        } else if (scalars.contains(token)) {
            const auto value = ParseFloat(directive.arguments.front());
            if (token == L"MAX_SLOPE_COMPONENT" || token == L"PLACEMENT_CLEARANCE") {
                if (!value || *value < 0) return fail(L"expects a nonnegative finite number");
            } else if (!value || (token != L"VERTICAL_OFFSET" && *value <= 0))
                return fail(token == L"VERTICAL_OFFSET" ? L"expects a finite number" : L"expects a positive finite number");
        } else if (integer) {
            const auto value = ParseInt(directive.arguments.front());
            if (!value || (token == L"MAINTYPE" && *value != -1 && *value != 10))
                return fail(L"expects an integer (fence main type must be 10 or -1)");
        }
    }
    return true;
}

bool ParseDefinition(const ParsedFile& parsed, const RegistryBuildPaths& paths,
    DefinitionDraft& output, std::vector<RegistryIssue>& issues) {
    const fs::path relative = parsed.path.lexically_relative(paths.configRoot);
    const auto domain = DomainFromRelative(relative);
    if (!domain) return false;
    output.domain = *domain;
    output.source = ContainsPathPart(relative, L"custom")
        ? DefinitionSource::Custom : DefinitionSource::Native;
    output.file = parsed.path;
    output.directory = parsed.path.parent_path();
    output.directives = parsed.directives;

    const Directive* internal = First(parsed.directives, L"INTERNAL_NAME");
    if (!internal || internal->arguments.size() != 1 || internal->arguments.front().empty()) {
        Issue(issues, parsed.path, internal ? internal->line : 0,
            L"definition requires exactly one non-empty $INTERNAL_NAME");
        return false;
    }
    output.internalName = internal->arguments.front();
    bool instantConstructionSeen = false;
    std::unordered_set<std::wstring> collectionTokens;
    for (const auto& directive : parsed.directives) {
        if (directive.token == L"COLLECTION_STR" || directive.token == L"COLLECTION_ICON") {
            if (!collectionTokens.insert(directive.token).second || directive.arguments.size() > 1) {
                Issue(issues, parsed.path, directive.line,
                    L"$" + directive.token + L" expects at most one value and may occur once");
                return false;
            }
            if (directive.token == L"COLLECTION_ICON" && !directive.arguments.empty() &&
                !directive.arguments.front().empty() &&
                (!IsBareFilename(directive.arguments.front()) ||
                 Lower(fs::path(directive.arguments.front()).extension().wstring()) != L".png")) {
                Issue(issues, parsed.path, directive.line, L"$COLLECTION_ICON expects a filename-only .png icon");
                return false;
            }
        }
        if (directive.token == L"INSTANT_CONSTRUCTION") {
            if (instantConstructionSeen || !directive.arguments.empty()) {
                Issue(issues, parsed.path, directive.line,
                    L"$INSTANT_CONSTRUCTION is a singleton zero-argument flag");
                return false;
            }
            instantConstructionSeen = true;
        } else if (directive.token == L"IS_NATIVE") {
            if (output.isNative || !directive.arguments.empty()) {
                Issue(issues, parsed.path, directive.line, L"$IS_NATIVE is a singleton zero-argument flag");
                return false;
            }
            output.isNative = true;
        }
    }
    const bool fence = output.domain == InfrastructureDomain::Fences;
    if (fence && !ValidateFenceDirectives(output, issues)) return false;
    for (const auto& directive : parsed.directives) {
        if (directive.token != L"MAINTYPE" && directive.token != L"SUBTYPE") continue;
        auto& value = directive.token == L"MAINTYPE"
            ? output.nativeMainType : output.nativeSubType;
        if ((!fence && !DeclaresFixedIdentity(output)) || value ||
            directive.arguments.size() != 1 ||
            !(value = ParseInt(directive.arguments.front())) ||
            (directive.token == L"SUBTYPE" && *value < 0)) {
            Issue(issues, parsed.path, directive.line,
                L"$MAINTYPE/$SUBTYPE require one integer each and are allowed only in native folders, on $IS_NATIVE definitions or on fences; subtype must be non-negative");
            return false;
        }
    }
    if ((fence && output.isNative &&
            (!output.nativeMainType || !output.nativeSubType)) ||
        (!fence && output.nativeMainType.has_value() != output.nativeSubType.has_value())) {
        Issue(issues, parsed.path, 0, L"native identity requires both $MAINTYPE and $SUBTYPE");
        return false;
    }
    if (!ValidateDefinitionAssetExtensions(parsed, output.internalName, issues,
            output.catalogueSourceLines)) {
        return false;
    }
    const Directive* display = First(parsed.directives, L"NAME_STR");
    const Directive* localized = First(parsed.directives, L"NAME");
    if (display && display->arguments.size() == 1) output.displayName = display->arguments.front();
    else if (localized && localized->arguments.size() == 1) output.displayName = localized->arguments.front();
    else {
        Issue(issues, parsed.path, 0, L"definition requires $NAME_STR or $NAME");
        return false;
    }
    output.category = Classification(parsed.directives, L"CATEGORY", L"CATEGORY_");
    output.subcategory = Classification(parsed.directives, L"SUBCATEGORY", L"SUBCATEGORY_");
    if (IsRegistryOnlyDomain(output.domain)) {
        if (output.category.empty()) output.category = output.domain == InfrastructureDomain::Cableways ? L"CABLEWAY" : L"INFRASTRUCTURE";
        if (output.subcategory.empty()) output.subcategory = L"DEFAULT";
    }
    if (output.category.empty() || output.subcategory.empty()) {
        Issue(issues, parsed.path, 0, L"definition requires category and subcategory classification");
        return false;
    }
    if (const Directive* research = First(parsed.directives, L"RESEARCH_REQUIRED")) {
        if (research->arguments.size() != 1) {
            Issue(issues, parsed.path, research->line, L"$RESEARCH_REQUIRED expects one internal name");
            return false;
        }
        output.researchId = research->arguments.front();
    }
    if (const Directive* year = First(parsed.directives, L"YEAR_REQUIRED")) {
        if (year->arguments.size() != 1 || !(output.requiredYear = ParseInt(year->arguments.front()))) {
            Issue(issues, parsed.path, year->line, L"$YEAR_REQUIRED expects one integer");
            return false;
        }
    }
    if (const Directive* disabled = First(parsed.directives, L"DISABLED")) {
        if (!disabled->arguments.empty()) {
            Issue(issues, parsed.path, disabled->line, L"$DISABLED is a zero-argument presence flag");
            return false;
        }
        output.disabled = true;
    }

    ConstructionPhase* phase = nullptr;
    DefinitionDraft::LaneDraft* lane = nullptr;
    DefinitionDraft::RepeatedObjectDraft* repeatedObject = nullptr;
    DefinitionDraft::RepeatedObjectDraft::LightPointDraft* lamp = nullptr;
    std::unordered_map<std::size_t, std::size_t> catalogueLampIndices;
    const bool requiresRoadLayout = output.domain == InfrastructureDomain::Roads ||
        output.domain == InfrastructureDomain::RoadBridges;
    const bool roadTunnel = output.domain == InfrastructureDomain::RoadTunnels ||
        output.domain == InfrastructureDomain::FootTunnels;
    // Preserve tube-only tunnel definitions, but validate authored layouts using
    // the same block grammar as roads and road bridges.
    const bool supportsRoadLayout = requiresRoadLayout || roadTunnel;
    bool roadLayoutSeen = false;
    bool roadLayoutOpen = false;
    bool costBuildModifySeen = false;
    // R15: phases that wrote the superseded fence basis $AMOUNT_BASIS FENCE_MESH_QUANTITY (rescaled after the loop).
    std::vector<std::size_t> legacyFencePhases;
    for (const auto& directive : parsed.directives) {
        if (repeatedObject) {
            if (lamp) {
                if (directive.token == L"LAMP_ADD") {
                    if (!directive.arguments.empty() || !lamp->offsetXSet ||
                        !lamp->offsetYSet || !lamp->offsetZSet || !lamp->radiusSet) {
                        Issue(issues, parsed.path, directive.line,
                            L"$LAMP_ADD closes an incomplete lamp block");
                        return false;
                    }
                    lamp = nullptr;
                    continue;
                }
                if (directive.token != L"OFFSET_X" && directive.token != L"OFFSET_Y" &&
                    directive.token != L"OFFSET_Z" && directive.token != L"RADIUS") {
                    Issue(issues, parsed.path, directive.line,
                        L"invalid token $" + directive.token + L" inside lamp block");
                    Issue(issues, parsed.path, directive.line,
                        L"unterminated lamp; expected $LAMP_ADD before $" + directive.token);
                    return false;
                }
                if (directive.arguments.size() != 1) {
                    Issue(issues, parsed.path, directive.line,
                        L"lamp $" + directive.token + L" expects one finite number");
                    return false;
                }
                const auto value = ParseFloat(directive.arguments.front());
                if (!value || (directive.token == L"RADIUS" && *value <= 0.0f)) {
                    Issue(issues, parsed.path, directive.line,
                        directive.token == L"RADIUS"
                            ? L"lamp $RADIUS must be a positive finite number"
                            : L"lamp $" + directive.token + L" must be a finite number");
                    return false;
                }
                float* destination{};
                bool* present{};
                if (directive.token == L"OFFSET_X") {
                    destination = &lamp->offsetMeters.x;
                    present = &lamp->offsetXSet;
                } else if (directive.token == L"OFFSET_Y") {
                    destination = &lamp->offsetMeters.y;
                    present = &lamp->offsetYSet;
                } else if (directive.token == L"OFFSET_Z") {
                    destination = &lamp->offsetMeters.z;
                    present = &lamp->offsetZSet;
                } else {
                    destination = &lamp->radiusMeters;
                    present = &lamp->radiusSet;
                }
                if (*present) {
                    Issue(issues, parsed.path, directive.line,
                        L"lamp $" + directive.token + L" may occur once per lamp block");
                    return false;
                }
                *destination = *value;
                *present = true;
                continue;
            }
            const bool expectedClose =
                (repeatedObject->kind == RepeatedObjectKind::Streetlight &&
                    directive.token == L"LIGHTS_ADD") ||
                (repeatedObject->kind == RepeatedObjectKind::GenericMesh &&
                    directive.token == L"MESH_ADD") ||
                (repeatedObject->kind == RepeatedObjectKind::Tree &&
                    directive.token == L"TREE_ADD");
            if (expectedClose) {
                const bool tree = repeatedObject->kind == RepeatedObjectKind::Tree;
                if (!directive.arguments.empty() || repeatedObject->position.empty() ||
                    (tree && repeatedObject->treeType.empty()) ||
                    repeatedObject->modelName.empty() ||
                    (repeatedObject->materialName.empty() &&
                        !output.catalogueSeasonalMaterials.contains(output.repeatedObjects.size() - 1)) ||
                    (repeatedObject->kind == RepeatedObjectKind::Streetlight &&
                        repeatedObject->lightPoints.empty()) ||
                    (repeatedObject->kind == RepeatedObjectKind::GenericMesh &&
                        (!repeatedObject->spacingSet ||
                            repeatedObject->spacingMeters <= 0.0f))) {
                    Issue(issues, parsed.path, directive.line,
                        L"repeated-object block is incomplete");
                    return false;
                }
                if (!repeatedObject->spacingSet && repeatedObject->kind == RepeatedObjectKind::Streetlight) {
                    if (output.domain == InfrastructureDomain::Roads || output.domain == InfrastructureDomain::RoadBridges)
                        repeatedObject->spacingMeters = 20.0f;
                    else if (output.domain == InfrastructureDomain::Footpaths)
                        repeatedObject->spacingMeters = 14.0f;
                }
                if (!repeatedObject->spacingSet && tree) repeatedObject->spacingMeters = 30.0f;
                repeatedObject = nullptr;
                continue;
            }
            if (directive.token == L"LAMP") {
                if (repeatedObject->kind != RepeatedObjectKind::Streetlight ||
                    !directive.arguments.empty()) {
                    Issue(issues, parsed.path, directive.line,
                        L"$LAMP takes no arguments and is valid only inside a $LIGHTS block");
                    return false;
                }
                repeatedObject->lightPoints.emplace_back();
                lamp = &repeatedObject->lightPoints.back();
                if (const auto lamps = output.catalogueLamps.find(directive.line);
                    lamps != output.catalogueLamps.end()) {
                    auto& index = catalogueLampIndices[directive.line];
                    if (index >= lamps->second.size()) {
                        Issue(issues, parsed.path, directive.line, L"catalogue lamp colour binding is incomplete");
                        return false;
                    }
                    lamp->color = lamps->second[index].color;
                    lamp->strength = lamps->second[index++].strength;
                }
                continue;
            }
            if (directive.token == L"LAMP_ADD" || directive.token == L"OFFSET_X" ||
                directive.token == L"OFFSET_Y" || directive.token == L"OFFSET_Z" ||
                directive.token == L"RADIUS") {
                Issue(issues, parsed.path, directive.line,
                    L"lamp directive has no active $LAMP block");
                return false;
            }
            if (directive.token == L"LIGHTS_ADD" || directive.token == L"MESH_ADD" ||
                directive.token == L"TREE_ADD" || directive.token == L"TREE" ||
                directive.token == L"LIGHTS" || directive.token == L"MESH") {
                Issue(issues, parsed.path, directive.line,
                    L"mismatched or nested repeated-object block directive");
                return false;
            }
            if (repeatedObject->kind == RepeatedObjectKind::Tree &&
                directive.token != L"POSITION" && directive.token != L"OFFSET" &&
                directive.token != L"DISTANCE" && directive.token != L"START_SPACING" &&
                directive.token != L"TREE_TYPE" &&
                directive.token != L"SIZE" && directive.token != L"GROWTH" &&
                directive.token != L"MODEL" && directive.token != L"MATERIAL") {
                Issue(issues, parsed.path, directive.line,
                    L"invalid token $" + directive.token + L" inside tree block");
                return false;
            }
            if (directive.token == L"TREE_TYPE" && repeatedObject->kind == RepeatedObjectKind::Tree) {
                if (directive.arguments.size() != 1 || directive.arguments.front().empty() ||
                    !repeatedObject->treeType.empty()) {
                    Issue(issues, parsed.path, directive.line,
                        L"$TREE_TYPE expects one non-empty type name and may occur once per tree block");
                    return false;
                }
                // Native tree names are case-sensitive; existence is checked by
                // the tree-owning subsystem, not by the infrastructure catalogue.
                repeatedObject->treeType = directive.arguments.front();
            } else if ((directive.token == L"SIZE" || directive.token == L"GROWTH") &&
                       repeatedObject->kind == RepeatedObjectKind::Tree) {
                auto& destination = directive.token == L"SIZE" ? repeatedObject->size : repeatedObject->growth;
                const auto value = directive.arguments.size() == 1
                    ? ParseInt(directive.arguments.front()) : std::optional<int>{};
                const int minimum = directive.token == L"SIZE" ? 1 : 0;
                const int maximum = directive.token == L"SIZE" ? 125 : 1;
                if (!value || *value < minimum || *value > maximum || destination.has_value()) {
                    Issue(issues, parsed.path, directive.line,
                        L"tree $" + directive.token + L" expects one integer in " +
                        std::to_wstring(minimum) + L".." + std::to_wstring(maximum) + L" and may occur once per block");
                    return false;
                }
                destination = *value;
            } else if (directive.token == L"POSITION") {
                if (directive.arguments.size() != 1 || !repeatedObject->position.empty()) {
                    Issue(issues, parsed.path, directive.line,
                        L"$POSITION expects one value and may occur once per repeated object");
                    return false;
                }
                const std::wstring position = Upper(directive.arguments.front());
                if (position != L"LEFT" && position != L"CENTER" && position != L"RIGHT") {
                    Issue(issues, parsed.path, directive.line,
                        L"$POSITION expects LEFT, CENTER, or RIGHT");
                    return false;
                }
                repeatedObject->position = position;
            } else if (directive.token == L"OFFSET") {
                if (directive.arguments.size() != 1 || repeatedObject->offsetSet) {
                    Issue(issues, parsed.path, directive.line,
                        L"repeated-object $OFFSET expects one finite number and may occur once per block");
                    return false;
                }
                const auto value = ParseFloat(directive.arguments.front());
                if (!value) {
                    Issue(issues, parsed.path, directive.line,
                        L"repeated-object $OFFSET is not a finite number");
                    return false;
                }
                repeatedObject->offsetMeters = *value;
                repeatedObject->offsetSet = true;
            } else if (directive.token == L"DISTANCE") {
                if (directive.arguments.size() != 1 || repeatedObject->spacingSet) {
                    Issue(issues, parsed.path, directive.line,
                        L"repeated-object $DISTANCE expects one positive number and may occur once per block");
                    return false;
                }
                const auto value = ParseFloat(directive.arguments.front());
                if (!value || *value <= 0.0f) {
                    Issue(issues, parsed.path, directive.line,
                        L"repeated-object $DISTANCE must be positive");
                    return false;
                }
                repeatedObject->spacingMeters = *value;
                repeatedObject->spacingSet = true;
            } else if (directive.token == L"START_SPACING") {
                const auto value = directive.arguments.size() == 1
                    ? ParseFloat(directive.arguments.front()) : std::optional<float>{};
                if (!value || *value < 0.0f || repeatedObject->startSpacingMeters.has_value()) {
                    Issue(issues, parsed.path, directive.line,
                        L"repeated-object $START_SPACING expects one nonnegative finite number and may occur once per block");
                    return false;
                }
                repeatedObject->startSpacingMeters = *value;
            } else if (directive.token == L"ROTATION" ||
                       directive.token == L"TURNRATE") {
                auto& destination = directive.token == L"ROTATION"
                    ? repeatedObject->rotationDegrees
                    : repeatedObject->turnRate;
                if (directive.arguments.size() != 1 || destination.has_value()) {
                    Issue(issues, parsed.path, directive.line,
                        L"repeated-object $" + directive.token +
                        L" expects one finite number and may occur once per block");
                    return false;
                }
                const auto value = ParseFloat(directive.arguments.front());
                if (!value) {
                    Issue(issues, parsed.path, directive.line,
                        L"repeated-object $" + directive.token +
                        L" is not a finite number");
                    return false;
                }
                destination = *value;
            } else if (directive.token == L"OLD_MODEL" ||
                       directive.token == L"OLD_MATERIAL") {
                // Tolerated legacy input only. Historical repeated-object
                // assets are intentionally absent from the new registry.
                continue;
            } else if (directive.token == L"MODEL" || directive.token == L"MATERIAL") {
                if (directive.token == L"MATERIAL" &&
                    output.catalogueSeasonalMaterials.contains(output.repeatedObjects.size() - 1)) {
                    Issue(issues, parsed.path, directive.line,
                        L"seasonal catalogue props use grow/harvest/winter materials without an ordinary material override");
                    return false;
                }
                if (directive.arguments.size() != 1) {
                    Issue(issues, parsed.path, directive.line,
                        L"repeated-object asset directive expects one filename");
                    return false;
                }
                std::wstring* name = nullptr;
                std::size_t* lineNumber = nullptr;
                if (directive.token == L"MODEL") {
                    name = &repeatedObject->modelName;
                    lineNumber = &repeatedObject->modelLine;
                } else {
                    name = &repeatedObject->materialName;
                    lineNumber = &repeatedObject->materialLine;
                }
                if (!name->empty()) {
                    Issue(issues, parsed.path, directive.line,
                        L"repeated-object asset role may occur only once per block");
                    return false;
                }
                *name = directive.arguments.front();
                *lineNumber = directive.line;
            } else {
                Issue(issues, parsed.path, directive.line,
                    L"invalid token $" + directive.token +
                    (repeatedObject->kind == RepeatedObjectKind::Streetlight
                        ? L" inside lights block"
                        : L" inside mesh block"));
                Issue(issues, parsed.path, directive.line,
                    (repeatedObject->kind == RepeatedObjectKind::Streetlight
                        ? L"unterminated lights block; expected $LIGHTS_ADD before $"
                        : L"unterminated mesh block; expected $MESH_ADD before $") +
                    directive.token);
                return false;
            }
            continue;
        }

        if (lane) {
            const bool laneDirective = directive.token == L"WIDTH" ||
                directive.token == L"DIRECTION" || directive.token == L"SURFACE_TEXTURE" ||
                directive.token == L"POLE_MODEL" || directive.token == L"POLE_MATERIAL" ||
                directive.token == L"POSITION" || directive.token == L"ROTATION" || directive.token == L"DISTANCE" ||
                directive.token == L"START_SPACING" ||
                directive.token == L"WIRES_TEXTURE" || directive.token == L"SUPPORTS" ||
                directive.token == L"CROSSING" || directive.token == L"NO_MARKINGS" ||
                directive.token == L"RENDER_CHANNEL" ||
                directive.token == L"LIGHTS" || directive.token == L"MESH" || directive.token == L"TREE" ||
                directive.token == L"LANE_ADD";
            if (!laneDirective) {
                Issue(issues, parsed.path, directive.line,
                    L"invalid token $" + directive.token + L" inside lane block");
                Issue(issues, parsed.path, directive.line,
                    L"unterminated lane; expected $LANE_ADD before $" + directive.token);
                return false;
            }
        }
        const LaneKind* const laneStart = FindLaneKind(directive.token);
        if (directive.token == L"ROAD_LAYOUT_START") {
            if (!supportsRoadLayout || !directive.arguments.empty() || roadLayoutSeen ||
                roadLayoutOpen) {
                Issue(issues, parsed.path, directive.line,
                    supportsRoadLayout
                        ? L"$ROAD_LAYOUT_START takes no arguments and may occur exactly once"
                        : L"$ROAD_LAYOUT_START is valid only for roads, road bridges and road tunnels");
                return false;
            }
            roadLayoutSeen = true;
            roadLayoutOpen = true;
            phase = nullptr;
            continue;
        }
        if (directive.token == L"ROAD_LAYOUT_END") {
            if (!supportsRoadLayout || !directive.arguments.empty() || !roadLayoutOpen) {
                Issue(issues, parsed.path, directive.line,
                    supportsRoadLayout
                        ? L"$ROAD_LAYOUT_END has no matching open road layout"
                        : L"$ROAD_LAYOUT_END is valid only for roads, road bridges and road tunnels");
                return false;
            }
            roadLayoutOpen = false;
            phase = nullptr;
            continue;
        }
        if (directive.token == L"ADD_LINES_TEXTURE") {
            Issue(issues, parsed.path, directive.line,
                L"$ADD_LINES_TEXTURE is obsolete and unsupported; use $ADD_LINES <profile> inside the road layout");
            return false;
        }
        if (directive.token == L"ADD_LINES") {
            if (!supportsRoadLayout || !roadLayoutOpen ||
                directive.arguments.size() != 1 || directive.arguments.front().empty()) {
                Issue(issues, parsed.path, directive.line,
                    L"$ADD_LINES expects one profile name inside an open road layout");
                return false;
            }
            output.roadLinePlacements.push_back({
                Upper(directive.arguments.front()), output.lanes.size(), directive.line});
            phase = nullptr;
            continue;
        }
        if (supportsRoadLayout && laneStart && !roadLayoutOpen) {
            Issue(issues, parsed.path, directive.line,
                roadTunnel
                    ? L"road-tunnel lanes are valid only inside $ROAD_LAYOUT_START ... $ROAD_LAYOUT_END"
                    : L"road and road-bridge lanes are valid only inside $ROAD_LAYOUT_START ... $ROAD_LAYOUT_END");
            return false;
        }
        const bool roadLaneMember = directive.token == L"WIDTH" ||
            directive.token == L"DIRECTION" || directive.token == L"SURFACE_TEXTURE" ||
            directive.token == L"SUPPORTS" || directive.token == L"CROSSING" ||
            directive.token == L"NO_MARKINGS" || directive.token == L"RENDER_CHANNEL" ||
            directive.token == L"LANE_ADD";
        if (supportsRoadLayout && roadLaneMember && !lane) {
            Issue(issues, parsed.path, directive.line,
                L"$" + directive.token +
                L" requires an active lane inside the road layout");
            return false;
        }
        if (supportsRoadLayout && roadLayoutOpen && !lane && !laneStart) {
            Issue(issues, parsed.path, directive.line,
                L"invalid token $" + directive.token + L" inside road layout");
            Issue(issues, parsed.path, directive.line,
                L"only lane blocks and $ADD_LINES are valid inside a road layout");
            return false;
        }
        if (directive.token == L"PHASE") {
            if (directive.arguments.size() != 1) {
                Issue(issues, parsed.path, directive.line, L"$PHASE expects one phase token");
                return false;
            }
            output.phases.push_back({directive.arguments.front()});
            phase = &output.phases.back();
            lane = nullptr;
        } else if (directive.token == L"COST_BUILD_MODIFY") {
            const auto value = directive.arguments.size() == 1
                ? ParseFloat(directive.arguments.front()) : std::nullopt;
            if (costBuildModifySeen || !value || *value < 0.1f || *value > 2.0f) {
                std::wstring arguments;
                for (const auto& argument : directive.arguments) {
                    if (!arguments.empty()) arguments += L" ";
                    arguments += argument;
                }
                output.costBuildModify = 1.0f;
                DebugIssue(issues, parsed.path, directive.line,
                    L"$COST_BUILD_MODIFY definition=\"" + output.internalName +
                    L"\" value=\"" + arguments + L"\" reason=" +
                    (costBuildModifySeen ? L"duplicate token" :
                        L"expected one finite number between 0.1 and 2 inclusive") +
                    L"; fallback=1; definition retained");
            } else {
                output.costBuildModify = *value;
            }
            // Every subsequent occurrence remains a duplicate, so a later valid
            // value cannot overwrite the fallback selected for this definition.
            costBuildModifySeen = true;
        } else if (directive.token == L"COST_RESOURCE") {
            if (!phase || directive.arguments.size() != 2) {
                Issue(issues, parsed.path, directive.line,
                    L"$COST_RESOURCE requires an active $PHASE and resource plus amount");
                return false;
            }
            const auto amount = ParseFloat(directive.arguments[1]);
            if (!amount || *amount < 0.0f) {
                Issue(issues, parsed.path, directive.line, L"construction resource amount is invalid");
                return false;
            }
            phase->resources.push_back({directive.arguments[0], *amount});
        } else if (directive.token == L"SHOW") {
            if (!phase || directive.arguments.size() != 1 || phase->visualChannels.size() == 3) {
                Issue(issues, parsed.path, directive.line,
                    L"$SHOW requires an active phase and may occur at most three times per phase");
                return false;
            }
            const std::wstring channel = Upper(directive.arguments.front());
            if (channel.empty() || std::find(phase->visualChannels.begin(),
                    phase->visualChannels.end(), channel) != phase->visualChannels.end()) {
                Issue(issues, parsed.path, directive.line,
                    L"$SHOW channel must be non-empty and unique within its phase");
                return false;
            }
            phase->visualChannels.push_back(channel);
        } else if (directive.token == L"AMOUNT_BASIS") {
            if (!phase || directive.arguments.size() != 1 || !phase->amountBasis.empty()) {
                Issue(issues, parsed.path, directive.line,
                    L"$AMOUNT_BASIS requires an active phase and may occur once");
                return false;
            }
            const std::wstring basis = Upper(directive.arguments.front());
            static constexpr std::array<std::wstring_view, 2> allowed{
                L"FIXED", L"SEGMENT_LENGTH",
            };
            const bool tunnelPortalBasis = basis == L"PORTAL_COUNT" &&
                (roadTunnel || (output.domain == InfrastructureDomain::Rails &&
                    StringValue(output, L"FORM") == L"TUNNEL"));
            // Industrial pipes keep the native count bases of 1403BED90 (manager 7): RAW_TAG0_COUNT is the number of
            // tag-0 records of segment +0x2A8 (overhead spans, or underground pieces plus portals); the excavation
            // phase of main 20 sums max(terrain - sample y, 0.2) / 3 over the interior samples. Both are pipe-only;
            // the excavation sum has no meaning for an overhead pipe, which native never prices that way.
            const bool industrialPipe = output.domain == InfrastructureDomain::IndustrialPipes;
            // The same predicate as DefaultManagerAndMain (defined below): $FORM TUNNEL, or a subcategory naming
            // UNDERGROUND, defaults main 20; an explicit native main type wins.
            const bool pipeUndergroundDefault = output.subcategory.find(L"UNDERGROUND") != std::wstring::npos ||
                StringValue(output, L"FORM") == L"TUNNEL";
            const bool pipeUnderground = output.nativeMainType.value_or(pipeUndergroundDefault ? 20 : 10) == 20;
            const bool pipeCountBasis = industrialPipe &&
                (basis == L"RAW_TAG0_COUNT" || (basis == L"PIPE_EXCAVATION_DEPTH_SUM" && pipeUnderground));
            // R15: the retired fence basis (native mesh-record count * 0.15) is still accepted as an alias of the
            // per-metre basis, with a warning; the amounts are converted below (one record per sample spacing).
            const bool legacyFenceBasis = fence && basis == L"FENCE_MESH_QUANTITY";
            if (!IsAllowedValue(basis, allowed) && !tunnelPortalBasis && !pipeCountBasis && !legacyFenceBasis) {
                Issue(issues, parsed.path, directive.line,
                    L"$AMOUNT_BASIS has unsupported value '" + basis +
                    L"'; expected FIXED or SEGMENT_LENGTH; tunnels also support PORTAL_COUNT; industrial pipes also "
                    L"support RAW_TAG0_COUNT and, underground, PIPE_EXCAVATION_DEPTH_SUM");
                return false;
            }
            if (legacyFenceBasis) {
                legacyFencePhases.push_back(static_cast<std::size_t>(phase - output.phases.data()));
                Issue(issues, parsed.path, directive.line,
                    L"$AMOUNT_BASIS FENCE_MESH_QUANTITY is superseded by SEGMENT_LENGTH; accepted as an alias with "
                    L"the phase's $COST_RESOURCE amounts multiplied by 0.15 / $CENTERLINE_SAMPLE_SPACING (per metre); "
                    L"definition retained, please update the file");
                phase->amountBasis = L"SEGMENT_LENGTH";
            } else {
                phase->amountBasis = basis;
            }
        } else if (directive.token == L"ACTIVE_FROM_YEAR" ||
                   directive.token == L"ACTIVE_BEFORE_YEAR") {
            if (!phase || directive.arguments.size() != 1) {
                Issue(issues, parsed.path, directive.line, L"year gate requires an active phase");
                return false;
            }
            const auto value = ParseInt(directive.arguments.front());
            if (!value) {
                Issue(issues, parsed.path, directive.line, L"phase year gate is not an integer");
                return false;
            }
            auto& gate = directive.token == L"ACTIVE_FROM_YEAR"
                ? phase->activeFromYear : phase->activeBeforeYear;
            if (gate) {
                Issue(issues, parsed.path, directive.line,
                    L"phase year gate may occur once per phase");
                return false;
            }
            gate = *value;
        } else if (laneStart) {
            if (!directive.arguments.empty()) {
                Issue(issues, parsed.path, directive.line, L"lane start directive takes no arguments");
                return false;
            }
            output.lanes.push_back({directive.token});
            lane = &output.lanes.back();
            lane->supportsTrams = laneStart->rails;
            lane->supportsTrolleybuses = laneStart->trolleybuses;
            lane->overheadWire = laneStart->overheadWire;
            phase = nullptr;
        } else if (directive.token == L"WIDTH" && lane) {
            if (directive.arguments.size() != 1 || lane->widthSet) {
                Issue(issues, parsed.path, directive.line,
                    L"lane $WIDTH expects one positive number and may occur once per block");
                return false;
            }
            const auto width = ParseFloat(directive.arguments.front());
            if (!width || *width <= 0.0f) {
                Issue(issues, parsed.path, directive.line, L"lane width must be positive");
                return false;
            }
            lane->widthMeters = *width;
            lane->widthSet = true;
        } else if (directive.token == L"RENDER_CHANNEL") {
            if (!lane || (output.domain != InfrastructureDomain::Roads &&
                    output.domain != InfrastructureDomain::RoadBridges &&
                    output.domain != InfrastructureDomain::RoadTunnels &&
                    output.domain != InfrastructureDomain::FootTunnels &&
                    output.domain != InfrastructureDomain::Footpaths &&
                    output.domain != InfrastructureDomain::FootBridges)) {
                Issue(issues, parsed.path, directive.line,
                    L"$RENDER_CHANNEL is valid only inside a road, road-bridge, road-tunnel, footpath or foot-bridge lane block");
                return false;
            }
            const auto value = directive.arguments.size() == 1
                ? ParseInt(directive.arguments.front()) : std::nullopt;
            if (!value || lane->renderChannelSet) {
                Issue(issues, parsed.path, directive.line,
                    L"lane $RENDER_CHANNEL expects one integer and may occur once per block");
                return false;
            }
            lane->renderChannel = *value;
            lane->renderChannelSet = true;
        } else if (directive.token == L"DIRECTION" && lane) {
            if (directive.arguments.size() != 1 || lane->directionSet) {
                Issue(issues, parsed.path, directive.line,
                    L"lane $DIRECTION expects one value and may occur once per block");
                return false;
            }
            const std::wstring direction = Upper(directive.arguments.front());
            if (direction != L"A_TO_B" && direction != L"B_TO_A" &&
                direction != L"BOTH" && direction != L"NONE") {
                Issue(issues, parsed.path, directive.line,
                    L"$DIRECTION expects A_TO_B, B_TO_A, BOTH, or NONE");
                return false;
            }
            lane->direction = direction;
            lane->directionSet = true;
        } else if (directive.token == L"SURFACE_TEXTURE" && lane) {
            if (directive.arguments.size() != 1 || lane->surfaceSet) {
                Issue(issues, parsed.path, directive.line,
                    L"lane $SURFACE_TEXTURE expects one filename");
                return false;
            }
            lane->surfaceName = directive.arguments.front();
            lane->surfaceLine = directive.line;
            lane->surfaceSet = true;
        } else if (directive.token == L"NO_MARKINGS" && lane) {
            if (!directive.arguments.empty() || lane->noMarkingsSet) {
                Issue(issues, parsed.path, directive.line,
                    L"lane $NO_MARKINGS accepts no values and may occur once per block");
                return false;
            }
            lane->supportsRoadMarkings = false;
            lane->noMarkingsSet = true;
        } else if ((directive.token == L"POSITION" || directive.token == L"ROTATION" ||
                    directive.token == L"DISTANCE" || directive.token == L"START_SPACING") && lane) {
            if (!lane->overheadWire) {
                Issue(issues, parsed.path, directive.line,
                    L"$" + directive.token + L" is valid only inside a tram or trolley lane with wire");
                return false;
            }
            if (directive.token == L"POSITION") {
                if (directive.arguments.size() != 1 || lane->polePositionSet) {
                    Issue(issues, parsed.path, directive.line,
                        L"lane $POSITION expects one value and may occur once per block");
                    return false;
                }
                const auto position = Upper(directive.arguments.front());
                if (position != L"LEFT" && position != L"RIGHT") {
                    Issue(issues, parsed.path, directive.line, L"lane $POSITION expects LEFT or RIGHT");
                    return false;
                }
                lane->polePosition = position;
                lane->polePositionSet = true;
            } else if (directive.token == L"DISTANCE") {
                const auto distance = directive.arguments.size() == 1
                    ? ParseFloat(directive.arguments.front()) : std::optional<float>{};
                if (!distance || *distance <= 0.0f || lane->poleSpacingMeters.has_value()) {
                    Issue(issues, parsed.path, directive.line,
                        L"lane $DISTANCE expects one positive finite number and may occur once per block");
                    return false;
                }
                lane->poleSpacingMeters = *distance;
            } else if (directive.token == L"START_SPACING") {
                const auto distance = directive.arguments.size() == 1
                    ? ParseFloat(directive.arguments.front()) : std::optional<float>{};
                if (!distance || *distance < 0.0f || lane->poleStartSpacingMeters.has_value()) {
                    Issue(issues, parsed.path, directive.line,
                        L"lane $START_SPACING expects one nonnegative finite number and may occur once per block");
                    return false;
                }
                lane->poleStartSpacingMeters = *distance;
            } else {
                const auto rotation = directive.arguments.size() == 1
                    ? ParseFloat(directive.arguments.front()) : std::optional<float>{};
                if (!rotation || lane->poleRotationDegrees.has_value()) {
                    Issue(issues, parsed.path, directive.line,
                        L"lane $ROTATION expects one finite number and may occur once per block");
                    return false;
                }
                lane->poleRotationDegrees = *rotation;
            }
        } else if ((directive.token == L"POLE_MODEL" ||
                    directive.token == L"POLE_MATERIAL" ||
                    directive.token == L"WIRES_TEXTURE") && lane) {
            if (!lane->overheadWire) {
                Issue(issues, parsed.path, directive.line,
                    L"$" + directive.token +
                    L" is valid only inside a tram or trolley lane with wire");
                return false;
            }
            if (directive.arguments.size() != 1 || directive.arguments.front().empty()) {
                Issue(issues, parsed.path, directive.line,
                    L"$" + directive.token + L" expects one filename");
                return false;
            }
            std::wstring* name{};
            std::size_t* line{};
            if (directive.token == L"POLE_MODEL") {
                name = &lane->poleModelName;
                line = &lane->poleModelLine;
            } else if (directive.token == L"POLE_MATERIAL") {
                name = &lane->poleMaterialName;
                line = &lane->poleMaterialLine;
            } else {
                name = &lane->wiresTextureName;
                line = &lane->wiresTextureLine;
            }
            if (!name->empty()) {
                Issue(issues, parsed.path, directive.line,
                    L"$" + directive.token + L" may occur once per lane");
                return false;
            }
            *name = directive.arguments.front();
            *line = directive.line;
        } else if (directive.token == L"SUPPORTS" && lane) {
            if (directive.arguments.empty() || lane->supportsSet) {
                Issue(issues, parsed.path, directive.line,
                    L"lane $SUPPORTS expects at least one value and may occur once per block");
                return false;
            }
            static constexpr std::array<std::wstring_view, 9> allowed{
                L"NONE", L"ROAD_VEHICLES", L"PEDESTRIANS", L"BICYLES", L"BICYCLES",
                L"SERVICE_VEHICLES", L"EMERGENCY_VEHICLES", L"TRAMS", L"TROLLEYBUSES",
            };
            std::wstring error;
            if (!NormalizeClosedList(directive, allowed, lane->supports, error)) {
                Issue(issues, parsed.path, directive.line, L"$SUPPORTS " + error);
                return false;
            }
            lane->supportsSet = true;
        } else if (directive.token == L"CROSSING" && lane) {
            // Bridge crossings are fixed policy, not configurable lane data.
            // Foot bridges force NONE as well, so a supplied $CROSSING is
            // ignored exactly like the existing road-bridge behavior.
            if (output.domain == InfrastructureDomain::RoadBridges ||
                output.domain == InfrastructureDomain::FootBridges) continue;
            if (directive.arguments.empty() || lane->crossingSet) {
                Issue(issues, parsed.path, directive.line,
                    L"lane $CROSSING expects at least one value and may occur once per block");
                return false;
            }
            static constexpr std::array<std::wstring_view, 10> allowed{
                L"NONE", L"ROAD_VEHICLES", L"PEDESTRIANS", L"BICYLES", L"BICYCLES",
                L"SERVICE_VEHICLES", L"EMERGENCY_VEHICLES", L"TRAMS", L"TROLLEYBUSES",
                L"ALL",
            };
            std::wstring error;
            if (!NormalizeClosedList(directive, allowed, lane->crossing, error)) {
                Issue(issues, parsed.path, directive.line, L"$CROSSING " + error);
                return false;
            }
            if (lane->crossing.size() != 1 &&
                std::find(lane->crossing.begin(), lane->crossing.end(), L"ALL") !=
                    lane->crossing.end()) {
                Issue(issues, parsed.path, directive.line,
                    L"$CROSSING cannot combine ALL with another value");
                return false;
            }
            lane->crossingSet = true;
        } else if (directive.token == L"LANE_ADD") {
            // Roads, road tunnels, footpaths and foot bridges publish a required lane
            // surface; BindLayout would otherwise silently accept a null
            // surface for a lane that omitted $SURFACE_TEXTURE.
            const bool surfaceRequired = output.domain == InfrastructureDomain::Roads ||
                output.domain == InfrastructureDomain::RoadTunnels ||
                output.domain == InfrastructureDomain::FootTunnels ||
                output.domain == InfrastructureDomain::Footpaths ||
                output.domain == InfrastructureDomain::FootBridges;
            if (lane && lane->kind == L"LANE_SPECIAL_DIVIDER") {
                if (!lane->directionSet) {
                    lane->direction = L"NONE";
                    lane->directionSet = true;
                }
                if (!lane->supportsSet) {
                    lane->supports = {L"NONE"};
                    lane->supportsSet = true;
                }
            }
            if (!lane || !directive.arguments.empty() || !lane->widthSet ||
                !lane->directionSet || !lane->supportsSet ||
                (surfaceRequired && !lane->surfaceSet)) {
                Issue(issues, parsed.path, directive.line, L"$LANE_ADD closes an incomplete lane");
                return false;
            }

            // Validate after the complete lane: SUPPORTS may appear after an
            // object block. Crossing permission does not make a vehicle lane.
            const bool vehicleLane = lane->supportsTrams || lane->supportsTrolleybuses ||
                std::any_of(lane->supports.begin(), lane->supports.end(), [](const auto& category) {
                    return category != L"NONE" && category != L"PEDESTRIANS";
                });
            if (vehicleLane) {
                const bool serviceFootpath = output.domain == InfrastructureDomain::Footpaths &&
                    lane->kind == L"LANE" &&
                    std::find(lane->supports.begin(), lane->supports.end(), L"PEDESTRIANS") != lane->supports.end() &&
                    std::all_of(lane->supports.begin(), lane->supports.end(), [](const auto& category) {
                        return category == L"PEDESTRIANS" || category == L"SERVICE_VEHICLES";
                    });
                for (std::size_t index = 0; index < output.repeatedObjects.size(); ++index) {
                    const auto& object = output.repeatedObjects[index];
                    if (object.laneIndex != output.lanes.size() - 1 ||
                        object.kind == RepeatedObjectKind::Streetlight) continue;
                    // Only catalogue barriers may border a service-access footpath.
                    // Keep raw mesh, furniture and tree rules identical to the game.
                    if (serviceFootpath && object.kind == RepeatedObjectKind::GenericMesh) {
                        const auto model = output.catalogueReferences.find(
                            L"REPEATED_OBJECT_" + std::to_wstring(index) + L"_MODEL");
                        if (model != output.catalogueReferences.end() && model->second.family == L"barriers")
                            continue;
                    }
                    Issue(issues, parsed.path, object.sourceLine,
                        L"$MESH and $TREE are not allowed on vehicle lanes (including tram and trolley lanes)");
                    return false;
                }
            }

            // Bridges always forbid crossings, including supported traffic.
            // Foot bridges follow the same fixed policy as road bridges.
            // Elsewhere crossing permissions are additive overrides of the
            // categories that may use the lane. Omitting $CROSSING means every
            // supported category may also cross it. ALL remains the compact
            // representation of an unrestricted crossing, while NONE is
            // discarded whenever a real category is present.
            if (!lane->crossingSet) lane->crossing.clear();
            if (output.domain == InfrastructureDomain::RoadBridges ||
                output.domain == InfrastructureDomain::FootBridges) {
                lane->crossing = {L"NONE"};
            } else if (std::find(lane->crossing.begin(), lane->crossing.end(), L"ALL") ==
                lane->crossing.end()) {
                lane->crossing.erase(std::remove(lane->crossing.begin(),
                    lane->crossing.end(), L"NONE"), lane->crossing.end());
                for (const auto& category : lane->supports) {
                    if (category == L"NONE" ||
                        std::find(lane->crossing.begin(), lane->crossing.end(), category) !=
                            lane->crossing.end()) {
                        continue;
                    }
                    lane->crossing.push_back(category);
                }
                if (lane->crossing.empty()) lane->crossing.push_back(L"NONE");
            } else {
                lane->crossing = {L"ALL"};
            }
            lane->crossingSet = true;
            lane = nullptr;
        } else if (directive.token == L"LIGHTS" || directive.token == L"MESH" || directive.token == L"TREE") {
            if (directive.token == L"TREE" &&
                (output.domain == InfrastructureDomain::RoadBridges ||
                    output.domain == InfrastructureDomain::FootBridges ||
                    output.domain == InfrastructureDomain::RailBridges)) {
                Issue(issues, parsed.path, directive.line, L"$TREE is not allowed on bridges");
                return false;
            }
            if (!lane || !directive.arguments.empty() ||
                (output.domain != InfrastructureDomain::Roads &&
                    output.domain != InfrastructureDomain::Footpaths &&
                    output.domain != InfrastructureDomain::FootBridges &&
                    output.domain != InfrastructureDomain::RoadBridges)) {
                Issue(issues, parsed.path, directive.line,
                    L"repeated-object blocks take no arguments and require an active lane in roads, footpaths, foot bridges or road bridges");
                return false;
            }
            output.repeatedObjects.push_back({
                directive.token == L"LIGHTS" ? RepeatedObjectKind::Streetlight
                    : directive.token == L"TREE" ? RepeatedObjectKind::Tree : RepeatedObjectKind::GenericMesh});
            repeatedObject = &output.repeatedObjects.back();
            repeatedObject->laneIndex = output.lanes.size() - 1;
            repeatedObject->sourceLine = directive.line;
            phase = nullptr;
        } else if (directive.token == L"LIGHTS_ADD" || directive.token == L"MESH_ADD" || directive.token == L"TREE_ADD") {
            Issue(issues, parsed.path, directive.line,
                L"repeated-object closing directive has no matching opening block");
            return false;
        } else if (directive.token == L"TREE_TYPE" || directive.token == L"SIZE" || directive.token == L"GROWTH") {
            Issue(issues, parsed.path, directive.line,
                L"$" + directive.token + L" is valid only inside a $TREE block");
            return false;
        } else if (directive.token == L"LAMP" || directive.token == L"LAMP_ADD" ||
                   directive.token == L"OFFSET_X" || directive.token == L"OFFSET_Y" ||
                   directive.token == L"OFFSET_Z" || directive.token == L"RADIUS") {
            Issue(issues, parsed.path, directive.line,
                L"lamp directive is valid only inside a $LIGHTS block");
            return false;
        }
    }
    if (repeatedObject) {
        Issue(issues, parsed.path, 0,
            lamp ? L"unterminated lamp; expected $LAMP_ADD"
                 : L"unterminated repeated-object block; expected $LIGHTS_ADD, $MESH_ADD or $TREE_ADD");
        return false;
    }
    if (lane) {
        Issue(issues, parsed.path, 0, L"unterminated lane; expected $LANE_ADD");
        return false;
    }
    if ((requiresRoadLayout && !roadLayoutSeen) || roadLayoutOpen) {
        Issue(issues, parsed.path, 0,
            !roadLayoutSeen
                ? L"road and road-bridge definitions require exactly one $ROAD_LAYOUT_START ... $ROAD_LAYOUT_END block"
                : L"unterminated road layout; expected $ROAD_LAYOUT_END");
        return false;
    }
    if (roadTunnel && roadLayoutSeen && output.lanes.empty()) {
        Issue(issues, parsed.path, 0, L"road-tunnel layout requires at least one lane");
        return false;
    }
    if (!legacyFencePhases.empty()) {
        // Old cost = amount * (mesh records * 0.15), one record per sample spacing; new cost = amount' * length.
        // The shipped native fences were converted this way (e.g. brick: 3.5 * 0.15 / 4 = 0.13125 per metre).
        const float spacing = FloatValue(output, L"CENTERLINE_SAMPLE_SPACING").value_or(2.0f);
        if (!std::isfinite(spacing) || !(spacing > 0.0f)) {
            Issue(issues, parsed.path, 0, L"$AMOUNT_BASIS FENCE_MESH_QUANTITY needs a positive $CENTERLINE_SAMPLE_SPACING");
            return false;
        }
        for (const std::size_t index : legacyFencePhases)
            for (auto& resource : output.phases[index].resources) resource.amount *= LegacyFenceMeshQuantityScale / spacing;
    }
    for (auto& item : output.phases) {
        if (item.amountBasis.empty()) item.amountBasis = L"SEGMENT_LENGTH";
        if (item.resources.empty()) {
            Issue(issues, parsed.path, 0, L"every $PHASE requires at least one $COST_RESOURCE");
            return false;
        }
        if (item.activeFromYear && item.activeBeforeYear &&
            *item.activeFromYear >= *item.activeBeforeYear) {
            Issue(issues, parsed.path, 0,
                L"phase $ACTIVE_FROM_YEAR must be earlier than $ACTIVE_BEFORE_YEAR");
            return false;
        }
    }
    if (output.catalogueFullConstruction) output.phases = *output.catalogueFullConstruction;
    output.phases.insert(output.phases.end(), output.catalogueConstruction.begin(), output.catalogueConstruction.end());
    // Rail classes contribute after their shared assets have been resolved.
    if (output.phases.empty() && !instantConstructionSeen &&
        output.domain != InfrastructureDomain::IndustrialPipes &&
        output.domain != InfrastructureDomain::Rails && output.domain != InfrastructureDomain::RailBridges) {
        Issue(issues, parsed.path, 0,
            L"definition requires construction phases after catalogue composition or $INSTANT_CONSTRUCTION");
        return false;
    }
    return ValidateDomainRequirements(output, issues) && BuildDomainData(output, issues);
}

fs::path LedgerPathFor(const DefinitionDraft& definition, const RegistryBuildPaths& paths) {
    switch (definition.domain) {
    case InfrastructureDomain::Roads:
    case InfrastructureDomain::RoadBridges:
    case InfrastructureDomain::RoadTunnels:
        return paths.stateRoot / L"roads" / L"type_ids.state";
    case InfrastructureDomain::Rails:
    case InfrastructureDomain::RailBridges:
        return paths.stateRoot / L"rails" / L"type_ids.state";
    case InfrastructureDomain::Footpaths:
    // Foot bridges share the footpath manager-4 ledger and its FOOTPATH_TYPE
    // record token; main type 10 keeps their identities disjoint from surface
    // footpaths without renumbering either family.
    case InfrastructureDomain::FootBridges:
    case InfrastructureDomain::FootTunnels:
        return paths.stateRoot / L"footpaths" / L"type_ids.state";
    case InfrastructureDomain::Heating:
        return paths.stateRoot / L"heating" / L"type_ids.state";
    case InfrastructureDomain::Fences:
        return paths.stateRoot / L"fences" / L"type_ids.state";
    case InfrastructureDomain::FactoryConnections: return paths.stateRoot / L"factory_connections" / L"type_ids.state";
    case InfrastructureDomain::Conveyors: return paths.stateRoot / L"conveyors" / L"type_ids.state";
    case InfrastructureDomain::IndustrialPipes: return paths.stateRoot / L"industrial_pipes" / L"type_ids.state";
    case InfrastructureDomain::Cableways: return paths.stateRoot / L"cableways" / L"type_ids.state";
    case InfrastructureDomain::Airports: return paths.stateRoot / L"airports" / L"type_ids.state";
    case InfrastructureDomain::WaterSewage:
        return paths.stateRoot / L"pipes" / L"type_ids.state";
    case InfrastructureDomain::Electricity: {
        const bool low = definition.category.find(L"LOW_VOLTAGE") != std::wstring::npos;
        return paths.stateRoot / L"electricity" / (low ? L"low_voltage" : L"high_voltage") /
            L"type_ids.state";
    }
    }
    return {};
}

std::optional<Ledger> ReadLedger(const fs::path& path, std::vector<RegistryIssue>& issues) {
    std::error_code existsError;
    const bool exists = fs::exists(path, existsError);
    if (existsError) {
        Issue(issues, path, 0, L"could not inspect identity ledger");
        return std::nullopt;
    }
    if (!exists) {
        Ledger result;
        result.path = path;
        result.originalText = L"# GENERATED WORLDOVERHAUL STATE - DO NOT EDIT\n$FORMAT_VERSION 1\n";
        return result;
    }
    const auto content = ReadUtf8Text(path);
    if (!content) {
        Issue(issues, path, 0, L"identity ledger is missing or invalid UTF-8");
        return std::nullopt;
    }
    Ledger result;
    result.path = path;
    result.originalText = *content;
    std::wistringstream stream(*content);
    std::wstring raw;
    std::size_t lineNumber = 0;
    bool versionSeen{};
    while (std::getline(stream, raw)) {
        ++lineNumber;
        const std::wstring line = Trim(raw);
        if (line.empty() || line.front() == L'#') continue;
        bool valid = false;
        const auto values = Tokenize(line, valid);
        if (!valid || values.empty() || values.front().front() != L'$') {
            Issue(issues, path, lineNumber, L"malformed identity-ledger row");
            return std::nullopt;
        }
        const std::wstring token = Upper(values.front().substr(1));
        if (token == L"FORMAT_VERSION") {
            if (versionSeen || values.size() != 2 || values[1] != L"1") {
                Issue(issues, path, lineNumber, L"unsupported or repeated identity-ledger format version");
                return std::nullopt;
            }
            versionSeen = true;
            continue;
        }
        const bool roads = token == L"ROAD_TYPE";
        if (token != L"ROAD_TYPE" && token != L"RAIL_TYPE" &&
            token != L"FOOTPATH_TYPE" && token != L"NETWORK_TYPE") {
            Issue(issues, path, lineNumber, L"unknown identity-ledger directive");
            return std::nullopt;
        }
        if (result.recordToken.empty()) {
            result.recordToken = token;
            result.roadsFormat = roads;
        } else if (result.recordToken != token) {
            Issue(issues, path, lineNumber, L"mixed identity-ledger record types");
            return std::nullopt;
        }
        const std::size_t expected = roads ? 4 : 5;
        if (values.size() != expected) {
            Issue(issues, path, lineNumber, L"identity-ledger row has the wrong field count");
            return std::nullopt;
        }
        InfrastructureIdentity identity{};
        std::size_t number = 2;
        if (roads) identity.manager = 0;
        else {
            const auto manager = ParseInt(values[number++]);
            if (!manager) return std::nullopt;
            identity.manager = *manager;
        }
        const auto mainType = ParseInt(values[number++]);
        const auto subType = ParseInt(values[number++]);
        if (!mainType || !subType) {
            Issue(issues, path, lineNumber, L"identity-ledger type fields must be integers");
            return std::nullopt;
        }
        identity.mainType = *mainType;
        identity.subType = *subType;
        if (identity.manager < 0 || identity.subType < 0 ||
            std::any_of(result.records.begin(), result.records.end(),
                [&](const auto& row) { return row.first == values[1]; })) {
            Issue(issues, path, lineNumber, L"invalid manager/subtype or duplicate identity-ledger name");
            return std::nullopt;
        }
        result.records.emplace_back(values[1], identity);
    }
    if (result.recordToken.empty()) {
        Issue(issues, path, 0, L"identity ledger contains no records");
        return std::nullopt;
    }
    return result;
}

std::pair<int, int> DefaultManagerAndMain(const DefinitionDraft& definition) {
    const bool underground = definition.subcategory.find(L"UNDERGROUND") != std::wstring::npos ||
        StringValue(definition, L"FORM") == L"TUNNEL";
    switch (definition.domain) {
    case InfrastructureDomain::Roads: return {0, 1};
    case InfrastructureDomain::RoadBridges: return {0, 10};
    case InfrastructureDomain::Rails: return {1, underground ? 20 : 0};
    case InfrastructureDomain::RailBridges: return {1, 10};
    case InfrastructureDomain::Footpaths: return {4, underground ? 20 : 1};
    // Drawn foot bridges are native manager 4, main type 10. Their form is
    // always a bridge, so the tunnel/underground branch never applies.
    case InfrastructureDomain::FootBridges: return {4, 10};
    case InfrastructureDomain::FootTunnels: return {4, 20};
    case InfrastructureDomain::Electricity:
        return {definition.category.find(L"LOW_VOLTAGE") != std::wstring::npos ? 9 : 8,
            underground ? 20 : 10};
    case InfrastructureDomain::WaterSewage: return {16, 20};
    case InfrastructureDomain::Heating: return {14, underground ? 20 : 10};
    case InfrastructureDomain::Fences: return {15, definition.nativeMainType.value_or(10)};
    case InfrastructureDomain::RoadTunnels: return {0,20};
    case InfrastructureDomain::FactoryConnections: return {5,1};
    case InfrastructureDomain::Conveyors: return {6,10};
    case InfrastructureDomain::IndustrialPipes: return {7,definition.nativeMainType.value_or(underground ? 20 : 10)};
    case InfrastructureDomain::Cableways: return {12,10};
    case InfrastructureDomain::Airports: return {13,StringValue(definition,L"AIRPORT_KIND") == L"RUNWAY" ? 1 : 0};
    }
    return {-1, -1};
}

// `declared`: the fixed identities of every parsed definition, rejected ones included. A definition rejected
// before the ledger pass (a rail conversion, an asset) still owns its base-game identity; handing it to a custom
// definition made custom rails alias wooden track (tester ledger, 2026-10-19).
std::optional<InfrastructureIdentity> ReconcileIdentity(DefinitionDraft& definition,
    std::map<fs::path, Ledger>& ledgers, const RegistryBuildPaths& paths,
    std::vector<RegistryIssue>& issues, std::size_t& additions,
    const std::vector<InfrastructureIdentity>& declared) {
    if (definition.identityRejected) return std::nullopt;
    const fs::path ledgerPath = LedgerPathFor(definition, paths);
    auto foundLedger = ledgers.find(ledgerPath);
    if (foundLedger == ledgers.end()) {
        auto ledger = ReadLedger(ledgerPath, issues);
        if (!ledger) return std::nullopt;
        foundLedger = ledgers.emplace(ledgerPath, std::move(*ledger)).first;
    }
    Ledger& ledger = foundLedger->second;
    if (!ledger.valid) return std::nullopt;
    const auto existing = std::find_if(ledger.records.begin(), ledger.records.end(),
        [&](const auto& row) { return row.first == definition.internalName; });
    if (existing != ledger.records.end()) return existing->second;

    if (DeclaresFixedIdentity(definition)) {
        Issue(issues, definition.file, 0, definition.isNative
            ? L"native identity is unavailable; provide $MAINTYPE/$SUBTYPE or a valid existing ledger entry"
            : L"definitions in a native folder need a fixed $MAINTYPE/$SUBTYPE");
        return std::nullopt;
    }

    const auto [manager, mainType] = DefaultManagerAndMain(definition);
    if (manager < 0) {
        Issue(issues, definition.file, 0, L"could not determine identity family");
        return std::nullopt;
    }
    std::unordered_set<int> used;
    for (const auto& [name, identity] : ledger.records) {
        (void)name;
        if (identity.manager == manager && identity.mainType == mainType) used.insert(identity.subType);
    }
    for (const auto& [name, identity] : ledger.additions) {
        (void)name;
        if (identity.manager == manager && identity.mainType == mainType) used.insert(identity.subType);
    }
    for (const auto& [name, identity] : ledger.reservations) {
        (void)name;
        if (identity.manager == manager && identity.mainType == mainType) used.insert(identity.subType);
    }
    for (const auto& identity : declared)
        if (identity.manager == manager && identity.mainType == mainType) used.insert(identity.subType);
    const bool explicitFenceSubtype = definition.domain == InfrastructureDomain::Fences &&
        definition.nativeSubType.has_value();
    int subtype = explicitFenceSubtype ? *definition.nativeSubType : 0;
    while (!explicitFenceSubtype && used.contains(subtype)) {
        if (subtype == std::numeric_limits<int>::max()) {
            Issue(issues, definition.file, 0, L"identity subtype range is exhausted");
            return std::nullopt;
        }
        ++subtype;
    }
    const InfrastructureIdentity identity{manager, mainType, subtype};
    ledger.records.emplace_back(definition.internalName, identity);
    ledger.additions.emplace_back(definition.internalName, identity);
    ++additions;
    return identity;
}

bool WriteLedgers(const std::map<fs::path, Ledger>& ledgers,
    std::vector<RegistryIssue>& issues) {
    for (const auto& [path, ledger] : ledgers) {
        if (!ledger.valid || ledger.additions.empty()) continue;
        std::wstring text = ledger.originalText;
        if (!text.empty() && text.back() != L'\n') text.push_back(L'\n');
        for (const auto& [name, identity] : ledger.additions) {
            text += L"$" + ledger.recordToken + L" " + name + L" ";
            if (!ledger.roadsFormat) text += std::to_wstring(identity.manager) + L" ";
            text += std::to_wstring(identity.mainType) + L" " +
                std::to_wstring(identity.subType) + L"\n";
        }
        const fs::path temporary = path.wstring() + L".tmp";
        std::error_code directoryError;
        fs::create_directories(path.parent_path(), directoryError);
        if (directoryError) {
            Issue(issues, path, 0, L"could not create identity-ledger directory");
            return false;
        }
        std::ofstream output(temporary, std::ios::binary | std::ios::trunc);
        const std::string utf8 = ToUtf8(text);
        if (!output || utf8.empty() || !(output.write(utf8.data(),
                static_cast<std::streamsize>(utf8.size())))) {
            Issue(issues, path, 0, L"could not write reconciled identity ledger");
            return false;
        }
        output.close();
        if (output.fail()) {
            Issue(issues, path, 0, L"could not finish writing identity ledger");
            std::error_code cleanupError;
            fs::remove(temporary, cleanupError);
            return false;
        }
        if (!MoveFileExW(temporary.c_str(), path.c_str(),
                MOVEFILE_REPLACE_EXISTING | MOVEFILE_WRITE_THROUGH)) {
            Issue(issues, path, 0, L"could not atomically replace identity ledger");
            std::error_code cleanupError;
            fs::remove(temporary, cleanupError);
            return false;
        }
    }
    return true;
}

AssetKind AssetKindFrom(const std::wstring& role, const fs::path& filename) {
    if (role == L"ICON" || role == L"COLLECTION_ICON") return AssetKind::Icon;
    const std::wstring extension = Lower(filename.extension().wstring());
    if (extension == L".nmf") return AssetKind::Mesh;
    if (extension == L".mtl") return AssetKind::Material;
    return AssetKind::Texture;
}

bool IsAssetDirective(const Directive& directive, std::vector<std::wstring>& filenames) {
    filenames.clear();
    if (directive.arguments.empty()) return false;
    if (directive.token == L"COLLECTION_ICON") {
        if (directive.arguments.front().empty()) return false;
        filenames = directive.arguments;
        return true;
    }
    if (directive.token == L"ICON" || RequiredAssetExtension(directive.token)) {
        filenames = directive.arguments;
        return true;
    }
    return false;
}

std::optional<fs::path> ResolveAsset(const DefinitionDraft& definition,
    const RegistryBuildPaths& paths, const std::wstring& filename,
    const bool allowMediaRelative, const bool icon = false) {
    const fs::path configured(filename);
    if (!IsBareFilename(filename)) {
        if (!allowMediaRelative || configured.is_absolute() || configured.has_root_name() ||
            configured.has_root_directory()) {
            return std::nullopt;
        }
        for (const auto& part : configured) {
            if (part == L"..") return std::nullopt;
        }
        std::error_code nestedError;
        const fs::path mediaCandidate = (paths.mediaRoot / configured).lexically_normal();
        if (fs::is_regular_file(mediaCandidate, nestedError) && !nestedError) {
            const fs::path canonical = fs::weakly_canonical(mediaCandidate, nestedError);
            return nestedError ? mediaCandidate : canonical;
        }
        return std::nullopt;
    }
    const std::array<fs::path, 9> roots{
        definition.previewAssetDirectory.empty() ? definition.directory : definition.previewAssetDirectory,
        definition.directory,
        paths.vfxRoot,
        paths.vfxRoot / L"icons",
        paths.mediaRoot / L"paths",
        paths.mediaRoot / L"editor" / L"models",
        paths.mediaRoot / L"editor",
        paths.mediaRoot / L"buildings",
        paths.mediaRoot,
    };
    std::error_code error;
    for (const fs::path& root : roots) {
        if (!icon && root == paths.vfxRoot / L"icons") continue;
        const fs::path candidate = (root / filename).lexically_normal();
        if (fs::is_regular_file(candidate, error) && !error) {
            const fs::path canonical = fs::weakly_canonical(candidate, error);
            return error ? candidate : canonical;
        }
        error.clear();
    }
    return std::nullopt;
}

std::shared_ptr<const std::vector<std::byte>> LoadBytes(const fs::path& path) {
    std::ifstream stream(path, std::ios::binary);
    if (!stream) return {};
    stream.seekg(0, std::ios::end);
    const std::streamoff size = stream.tellg();
    if (size <= 0 || size > 512ll * 1024ll * 1024ll) return {};
    stream.seekg(0, std::ios::beg);
    auto result = std::make_shared<std::vector<std::byte>>(static_cast<std::size_t>(size));
    if (!stream.read(reinterpret_cast<char*>(result->data()), size)) return {};
    return result;
}

void LoadConnectionTypeIcons(const RegistryBuildPaths& paths,
    const RegistryNativeAssetLoader* loader, std::vector<ConnectionTypeDefinition>& connections,
    std::vector<RegistryIssue>& issues, std::size_t& loaded) {
    if (!loader || !loader->loadDefinition) return;
    std::erase_if(connections, [&](ConnectionTypeDefinition& connection) {
        std::vector<LoadedAsset> assets;
        const auto fail = [&](const std::wstring& reason) {
            Issue(issues, connection.definitionFile.empty()
                ? paths.configRoot / L"connections" : connection.definitionFile, 0,
                L"connection/" + connection.internalName + L" -> " + reason);
            return true;
        };
        try {
            const std::array<std::pair<InfrastructureIcon*, const wchar_t*>, 3> slots{{
                {&connection.icons.input, L"ICON_INPUT"}, {&connection.icons.output, L"ICON_OUTPUT"},
                {&connection.icons.both, L"ICON_BOTH"}}};
            for (const auto& [icon, role] : slots) {
                if (icon->relativePath.empty()) continue;
                const auto path = (paths.mediaRoot / fs::u8path(icon->relativePath)).lexically_normal();
                auto bytes = LoadBytes(path);
                if (!bytes) return fail(std::wstring(role) + L" -> missing/unreadable PNG: " + path.wstring());
                assets.push_back({AssetKind::Icon, role, path.filename().wstring(), path,
                    fs::u8path(icon->relativePath), std::move(bytes), true, true});
            }
            std::wstring error;
            if (!loader->loadDefinition(loader->context, L"connection/" + connection.internalName, assets, error))
                return fail(error);
            // Publish an entire icon set or suppress only this connection.
            for (const auto& asset : assets)
                if (!asset.nativeObject) return fail(asset.role + L" -> loader returned null texture");
            for (const auto& [icon, role] : slots)
                for (const auto& asset : assets)
                    if (asset.role == role) {
                        icon->texture = static_cast<C3DAPI_TEXTURE*>(asset.nativeObject);
                        icon->coreAsset = asset.coreAsset;
                    }
            loaded += assets.size();
            return false;
        } catch (...) { return fail(L"icon loading raised an exception"); }
    });
}

void LoadToolAdditions(const RegistryBuildPaths& paths,
    const RegistryNativeAssetLoader* const nativeAssetLoader,
    std::vector<ToolAdditionDefinition>& output,
    std::vector<std::wstring>& disabledNames,
    std::vector<RegistryIssue>& issues, std::size_t& nativeAssetsLoaded) {
    const fs::path path = paths.configRoot / L"tooladditions.ini";
    std::error_code filesystemError;
    if (!fs::exists(path, filesystemError) || filesystemError) return;

    const auto parsed = ParseDirectiveFile(path, issues);
    if (!parsed) return;

    struct Draft {
        int manager{};
        int mainType{};
        int subType{};
        std::wstring iconName;
        std::wstring internalName;
        std::wstring displayName;
        std::wstring category;
        std::wstring subcategory;
        std::size_t line{};
        std::size_t iconLine{};
        std::size_t nameLine{};
        bool managerSet{};
        bool mainTypeSet{};
        bool subTypeSet{};
        bool iconSet{};
        bool internalNameSet{};
        bool displayNameSet{};
        bool categorySet{};
        bool subcategorySet{};
    };

    std::optional<Draft> active;
    std::vector<Draft> drafts;
    std::vector<std::wstring> parsedDisabledNames;
    std::unordered_set<std::wstring> disabledNameSet;
    std::set<std::tuple<int, int, int>> identities;
    bool valid = true;

    const auto oneArgument = [&](const Directive& directive,
                                 const std::wstring_view description) {
        if (directive.arguments.size() == 1 && !directive.arguments.front().empty()) {
            return true;
        }
        Issue(issues, path, directive.line,
            L"$" + directive.token + L" expects one " + std::wstring(description));
        valid = false;
        return false;
    };

    for (const auto& directive : parsed->directives) {
        if (directive.token == L"TOOL_DISABLE") {
            if (active) {
                Issue(issues, path, directive.line,
                    L"$TOOL_DISABLE is not valid inside a $TOOL block");
                valid = false;
                continue;
            }
            if (!oneArgument(directive, L"native internal name")) continue;
            if (!disabledNameSet.insert(directive.arguments.front()).second) {
                Issue(issues, path, directive.line,
                    L"duplicate $TOOL_DISABLE target: " + directive.arguments.front());
                valid = false;
                continue;
            }
            parsedDisabledNames.push_back(directive.arguments.front());
            continue;
        }

        if (directive.token == L"TOOL") {
            if (active) {
                Issue(issues, path, directive.line,
                    L"nested $TOOL block; expected $TOOL_ADD");
                valid = false;
                continue;
            }
            if (!oneArgument(directive, L"state") ||
                Upper(directive.arguments.front()) != L"ACTIVE") {
                if (directive.arguments.size() == 1) {
                    Issue(issues, path, directive.line,
                        L"$TOOL currently supports only ACTIVE");
                    valid = false;
                }
                continue;
            }
            active = Draft{};
            active->line = directive.line;
            continue;
        }

        if (directive.token == L"TOOL_ADD") {
            if (!active) {
                Issue(issues, path, directive.line,
                    L"$TOOL_ADD has no active $TOOL block");
                valid = false;
                continue;
            }
            if (!directive.arguments.empty()) {
                Issue(issues, path, directive.line,
                    L"$TOOL_ADD takes no arguments");
                valid = false;
            }
            if (!active->managerSet || !active->mainTypeSet ||
                !active->subTypeSet || !active->iconSet ||
                !active->internalNameSet) {
                Issue(issues, path, active->line,
                    L"tool block requires exactly one $MANAGER, $MAINTYPE, $SUBTYPE, "
                    L"$ICON, and $INTERNAL_NAME");
                valid = false;
            } else {
                if (!identities.emplace(active->manager, active->mainType,
                        active->subType).second) {
                    Issue(issues, path, active->line,
                        L"duplicate tool manager/main/subtype identity: " +
                        std::to_wstring(active->manager) + L":" +
                        std::to_wstring(active->mainType) + L":" +
                        std::to_wstring(active->subType));
                    valid = false;
                }
                drafts.push_back(std::move(*active));
            }
            active.reset();
            continue;
        }

        if (!active) {
            Issue(issues, path, directive.line,
                L"unexpected tool-addition token outside a $TOOL block: $" +
                directive.token);
            valid = false;
            continue;
        }

        const auto assignInteger = [&](int& destination, bool& assigned,
                                       const std::wstring_view description) {
            if (assigned) {
                Issue(issues, path, directive.line,
                    L"duplicate $" + directive.token + L" in tool block");
                valid = false;
                return;
            }
            if (!oneArgument(directive, description)) return;
            const auto value = ParseInt(directive.arguments.front());
            if (!value || *value < 0) {
                Issue(issues, path, directive.line,
                    L"$" + directive.token + L" expects a non-negative integer");
                valid = false;
                return;
            }
            destination = *value;
            assigned = true;
        };

        const auto assignClassification = [&](std::wstring& destination,
                                               bool& assigned,
                                               const std::wstring_view token) {
            if (assigned) {
                Issue(issues, path, directive.line,
                    L"duplicate $" + std::wstring(token) + L" in tool block");
                valid = false;
                return;
            }
            if (directive.token == token) {
                if (!oneArgument(directive, L"classification")) return;
                destination = Upper(directive.arguments.front());
            } else {
                destination = directive.token.substr(token.size() + 1);
                if (!directive.arguments.empty() || destination.empty()) {
                    Issue(issues, path, directive.line,
                        L"$" + std::wstring(token) +
                        L"_<classification> requires a non-empty suffix and no arguments");
                    valid = false;
                    return;
                }
            }
            assigned = true;
        };

        if (directive.token == L"NAME_STR") {
            if (active->displayNameSet) {
                Issue(issues, path, directive.line,
                    L"duplicate $NAME_STR in tool block");
                valid = false;
            } else if (oneArgument(directive, L"display name")) {
                active->displayName = directive.arguments.front();
                active->nameLine = directive.line;
                active->displayNameSet = true;
            }
        } else if (directive.token == L"CATEGORY" ||
            directive.token.starts_with(L"CATEGORY_")) {
            assignClassification(active->category, active->categorySet, L"CATEGORY");
        } else if (directive.token == L"SUBCATEGORY" ||
            directive.token.starts_with(L"SUBCATEGORY_")) {
            assignClassification(active->subcategory, active->subcategorySet,
                L"SUBCATEGORY");
        } else if (directive.token == L"MANAGER") {
            assignInteger(active->manager, active->managerSet, L"manager number");
        } else if (directive.token == L"MAINTYPE") {
            assignInteger(active->mainType, active->mainTypeSet, L"main type");
        } else if (directive.token == L"SUBTYPE") {
            assignInteger(active->subType, active->subTypeSet, L"subtype");
        } else if (directive.token == L"ICON") {
            if (active->iconSet) {
                Issue(issues, path, directive.line,
                    L"duplicate $ICON in tool block");
                valid = false;
            } else if (oneArgument(directive, L"icon filename")) {
                const std::wstring extension =
                    Lower(fs::path(directive.arguments.front()).extension().wstring());
                if (!IsBareFilename(directive.arguments.front()) ||
                    (extension != L".png" && extension != L".dds")) {
                    Issue(issues, path, directive.line,
                        L"$ICON expects a filename-only .png or .dds asset");
                    valid = false;
                } else {
                    active->iconName = directive.arguments.front();
                    active->iconLine = directive.line;
                    active->iconSet = true;
                }
            }
        } else if (directive.token == L"INTERNAL_NAME") {
            if (active->internalNameSet) {
                Issue(issues, path, directive.line,
                    L"duplicate $INTERNAL_NAME in tool block");
                valid = false;
            } else if (oneArgument(directive, L"internal name")) {
                active->internalName = directive.arguments.front();
                active->internalNameSet = true;
            }
        } else {
            Issue(issues, path, directive.line,
                L"unsupported token in tool block: $" + directive.token);
            valid = false;
        }
    }

    if (active) {
        Issue(issues, path, active->line,
            L"unterminated tool block; expected $TOOL_ADD");
        valid = false;
    }
    if (!valid) return;

    std::vector<ToolAdditionDefinition> loaded;
    loaded.reserve(drafts.size());
    for (const auto& draft : drafts) {
        const fs::path configuredIcon = paths.vfxRoot / L"icons" / draft.iconName;
        filesystemError.clear();
        fs::path absolute = fs::weakly_canonical(configuredIcon, filesystemError);
        if (filesystemError || !fs::is_regular_file(absolute, filesystemError) ||
            filesystemError) {
            Issue(issues, path, draft.iconLine,
                draft.internalName + L" -> ICON -> missing " +
                configuredIcon.wstring());
            return;
        }
        const auto bytes = LoadBytes(absolute);
        if (!bytes) {
            Issue(issues, path, draft.iconLine,
                draft.internalName + L" -> ICON -> unreadable or empty " +
                absolute.wstring());
            return;
        }
        const fs::path relative = absolute.lexically_relative(paths.mediaRoot);
        const fs::path c3dPath = relative.empty() || relative.is_absolute()
            ? absolute : relative;
        std::vector<LoadedAsset> assets{{AssetKind::Icon, L"ICON",
            draft.iconName, absolute, c3dPath.generic_wstring(), bytes,
            true, true, nullptr}};
        if (nativeAssetLoader && nativeAssetLoader->loadDefinition) {
            std::wstring nativeError;
            // C3D keys managed textures by this logical owner, not their path.
            // Same-name actions must not overwrite each other's icon resource.
            const std::wstring assetOwner = L"tool/" + draft.internalName + L"/" +
                std::to_wstring(draft.manager) + L":" +
                std::to_wstring(draft.mainType) + L":" + std::to_wstring(draft.subType);
            if (!nativeAssetLoader->loadDefinition(nativeAssetLoader->context,
                    assetOwner, assets, nativeError) ||
                !assets.front().nativeObject) {
                Issue(issues, path, draft.iconLine,
                    draft.internalName + L" -> native C3D icon -> " +
                    (nativeError.empty() ? L"loading returned null" : nativeError));
                return;
            }
        }
        ToolAdditionDefinition definition;
        definition.manager = draft.manager;
        definition.mainType = draft.mainType;
        definition.subType = draft.subType;
        definition.internalName = draft.internalName;
        definition.icon.relativePath = c3dPath.generic_string();
        definition.icon.texture =
            static_cast<C3DAPI_TEXTURE*>(assets.front().nativeObject);
        definition.icon.coreAsset = assets.front().coreAsset;
        definition.displayName = draft.displayName;
        definition.category = draft.category;
        definition.subcategory = draft.subcategory;
        if (nativeAssetLoader && draft.displayNameSet) {
            if (!nativeAssetLoader->registerLocalization) {
                Issue(issues, path, draft.nameLine,
                    draft.internalName +
                    L" -> NAME_STR -> native localization registration callback is unavailable");
                return;
            }
            std::int32_t localizationId{};
            std::wstring localizationError;
            if (!nativeAssetLoader->registerLocalization(nativeAssetLoader->LocalizationContext(),
                    draft.internalName, draft.displayName, localizationId,
                    localizationError)) {
                Issue(issues, path, draft.nameLine,
                    draft.internalName + L" -> NAME_STR -> native localization -> " +
                    (localizationError.empty() ? L"registration failed" :
                        localizationError));
                return;
            }
            definition.localizationId = localizationId;
        }
        nativeAssetsLoaded += definition.icon.texture ? 1u : 0u;
        loaded.push_back(std::move(definition));
    }

    output = std::move(loaded);
    disabledNames = std::move(parsedDisabledNames);
}

bool AppendResolvedAsset(const DefinitionDraft& definition,
    const RegistryBuildPaths& paths, std::wstring role,
    const std::wstring& configuredName, const fs::path& absolute,
    std::vector<LoadedAsset>& output, std::vector<RegistryIssue>& issues,
    const std::size_t line, const bool runtimeResource = true) {
    const auto bytes = LoadBytes(absolute);
    if (!bytes) {
        Issue(issues, definition.file, line,
            definition.internalName + L" -> " + role +
            L" -> unreadable or empty " + absolute.wstring());
        return false;
    }
    // C3D resolves paths from MediaRoot. Assets under WorldOverhaul therefore
    // intentionally use ../WorldOverhaul/... rather than absolute paths.
    const fs::path relative = absolute.lexically_relative(paths.mediaRoot);
    const fs::path c3dPath = relative.empty() || relative.is_absolute()
        ? absolute : relative;
    const AssetKind kind = AssetKindFrom(role, configuredName);
    const bool createRuntimeResource = runtimeResource;
    const bool standaloneExternalMaterial = IsRegistryOnlyDomain(definition.domain) &&
        kind == AssetKind::Material && role.ends_with(L"_MATERIAL") &&
        !First(definition.directives, role.substr(0,role.size()-9) + L"_MODEL");
    const bool createNativeObject = createRuntimeResource &&
        (kind != AssetKind::Material || role == L"WIRES_MATERIAL" ||
            role == L"RIBBON_MATERIAL" || role == L"DETAIL_MATERIAL" || standaloneExternalMaterial);
    output.push_back({kind, std::move(role), configuredName,
        absolute, c3dPath.generic_wstring(), bytes,
        createRuntimeResource, createNativeObject, nullptr});
    return true;
}

bool LoadSharedBlueprintMaterial(const DefinitionDraft& definition,
    const RegistryBuildPaths& paths, std::vector<LoadedAsset>& assets,
    const std::wstring& role, const std::wstring_view filename,
    std::vector<RegistryIssue>& issues) {
    std::error_code error;
    const auto root = fs::weakly_canonical(paths.vfxRoot, error);
    if (error) {
        Issue(issues, definition.file, 0,
            definition.internalName + L" -> " + role + L" -> VfxRoot is unavailable");
        return false;
    }
    const auto file = fs::weakly_canonical(root / filename, error);
    const auto relative = file.lexically_relative(root);
    if (error || relative.empty() || relative.is_absolute() ||
        *relative.begin() == L".." || !fs::is_regular_file(file, error) || error) {
        Issue(issues, definition.file, 0, definition.internalName + L" -> " + role +
            L" -> shared blueprint missing or outside VfxRoot: " + std::wstring(filename));
        return false;
    }
    // This is an authored DDS loaded unchanged as a material, never converted.
    return AppendResolvedAsset(definition, paths, role, std::wstring(filename),
        file, assets, issues, 0);
}

void LoadRoadMarkings(const RegistryBuildPaths& paths,
    const RegistryNativeAssetLoader* const nativeAssetLoader,
    std::vector<RoadMarkingDefinition>& output,
    std::vector<RegistryIssue>& issues, std::size_t& nativeAssetsLoaded) {
    const fs::path root = paths.vfxRoot / L"roadmarkings";
    std::error_code filesystemError;
    if (!fs::is_directory(root, filesystemError) || filesystemError) {
        Issue(issues, root, 0,
            L"road-marking VFX directory is missing or unreadable");
        return;
    }

    struct MarkingFile {
        fs::path path;
        std::uint32_t repeated{};
    };
    std::vector<MarkingFile> files;
    const auto appendDirectory = [&](const fs::path& directory,
                                     const bool readRepeatCount) {
        std::error_code enumerationError;
        if (!fs::is_directory(directory, enumerationError)) {
            if (enumerationError) {
                Issue(issues, directory, 0,
                    L"road-marking VFX directory is unreadable (error=" +
                    std::to_wstring(enumerationError.value()) + L")");
            }
            return;
        }

        std::vector<fs::path> directoryFiles;
        fs::directory_iterator iterator(directory, enumerationError);
        const fs::directory_iterator end;
        while (!enumerationError && iterator != end) {
            const fs::directory_entry& entry = *iterator;
            if (entry.is_regular_file(enumerationError) && !enumerationError &&
                Lower(entry.path().extension().wstring()) == L".dds") {
                directoryFiles.push_back(entry.path());
            }
            iterator.increment(enumerationError);
        }
        if (enumerationError) {
            Issue(issues, directory, 0,
                L"road-marking VFX directory could not be enumerated (error=" +
                std::to_wstring(enumerationError.value()) + L")");
            return;
        }
        std::sort(directoryFiles.begin(), directoryFiles.end(),
            [](const fs::path& left, const fs::path& right) {
                return Lower(left.filename().wstring()) <
                    Lower(right.filename().wstring());
            });

        for (auto& file : directoryFiles) {
            std::uint32_t repeated = 0;
            if (readRepeatCount) {
                const std::wstring stem = file.stem().wstring();
                const std::size_t separator = stem.rfind(L'_');
                if (separator == std::wstring::npos || separator + 1 == stem.size()) {
                    Issue(issues, file, 0,
                        L"repeated road-marking filename must end in _<number>");
                    continue;
                }
                std::uint64_t parsed = 0;
                bool valid = true;
                for (std::size_t index = separator + 1; index < stem.size(); ++index) {
                    const wchar_t character = stem[index];
                    if (character < L'0' || character > L'9') {
                        valid = false;
                        break;
                    }
                    const std::uint64_t digit =
                        static_cast<std::uint64_t>(character - L'0');
                    constexpr std::uint64_t Maximum =
                        std::numeric_limits<std::uint32_t>::max();
                    if (parsed > (Maximum - digit) / 10u) {
                        valid = false;
                        break;
                    }
                    parsed = parsed * 10u + digit;
                }
                if (!valid) {
                    Issue(issues, file, 0,
                        L"repeated road-marking filename has an invalid repeat count");
                    continue;
                }
                repeated = static_cast<std::uint32_t>(parsed);
            }
            files.push_back({std::move(file), repeated});
        }
    };
    appendDirectory(root, false);
    appendDirectory(root / L"repeated", true);

    std::unordered_set<std::wstring> semanticNames;
    constexpr std::array<std::uint16_t, 3> Rotations{0, 90, 180};
    for (const auto& markingFile : files) {
        const fs::path& file = markingFile.path;
        const std::wstring semanticName = file.stem().wstring();
        if (semanticName.empty()) {
            Issue(issues, file, 0,
                L"road-marking DDS requires a non-empty filename stem");
            continue;
        }
        if (!semanticNames.insert(Upper(semanticName)).second) {
            Issue(issues, file, 0,
                L"duplicate road-marking semantic name: " + semanticName);
            continue;
        }

        filesystemError.clear();
        fs::path absolute = fs::weakly_canonical(file, filesystemError);
        if (filesystemError) absolute = file.lexically_normal();
        const auto bytes = LoadBytes(absolute);
        if (!bytes) {
            Issue(issues, file, 0,
                semanticName + L" -> road-marking DDS is unreadable or empty");
            continue;
        }
        const fs::path relative = absolute.lexically_relative(paths.mediaRoot);
        const fs::path c3dPath = relative.empty() || relative.is_absolute()
            ? absolute : relative;

        std::vector<LoadedAsset> assets;
        assets.reserve(Rotations.size());
        for (const std::uint16_t rotation : Rotations) {
            LoadedAsset asset{AssetKind::Texture,
                L"ROAD_MARKING_TEXTURE_" + std::to_wstring(rotation),
                file.filename().wstring(), absolute, c3dPath.generic_wstring(),
                bytes, true, true, nullptr};
            asset.textureRotationDegrees = rotation;
            assets.push_back(std::move(asset));
        }

        if (nativeAssetLoader && nativeAssetLoader->loadDefinition) {
            std::wstring nativeError;
            const std::wstring owner = L"road_marking/" + semanticName;
            if (!nativeAssetLoader->loadDefinition(nativeAssetLoader->context,
                    owner, assets, nativeError)) {
                Issue(issues, file, 0,
                    semanticName + L" -> native C3D road-marking materials -> " +
                    (nativeError.empty() ? L"loading failed" : nativeError));
                continue;
            }
            if (std::any_of(assets.begin(), assets.end(),
                    [](const LoadedAsset& asset) {
                        return asset.nativeObject == nullptr;
                    })) {
                Issue(issues, file, 0,
                    semanticName +
                    L" -> native C3D road-marking materials -> returned null");
                continue;
            }
        }

        for (std::size_t index = 0; index < Rotations.size(); ++index) {
            C3D_MATERIAL* const material =
                static_cast<C3D_MATERIAL*>(assets[index].nativeObject);
            output.push_back({semanticName, material, Rotations[index],
                markingFile.repeated});
            nativeAssetsLoaded += material ? 1u : 0u;
        }
    }
}

bool LoadMaterialDependencies(const DefinitionDraft& definition,
    const RegistryBuildPaths& paths, const LoadedAsset& material,
    std::vector<LoadedAsset>& output, std::vector<RegistryIssue>& issues,
    std::size_t sourceLine);

bool AppendAsset(const DefinitionDraft& definition, const RegistryBuildPaths& paths,
    std::wstring role, const std::wstring& configuredName,
    std::vector<LoadedAsset>& output, std::vector<RegistryIssue>& issues,
    const std::size_t line, const bool allowMediaRelative = false,
    const bool runtimeResource = true) {
    const auto prebound = std::find_if(definition.catalogueAssets.begin(), definition.catalogueAssets.end(),
        [&](const LoadedAsset& asset) { return asset.role == role; });
    if (prebound != definition.catalogueAssets.end()) {
        output.push_back(*prebound);
        return true;
    }
    if (role == L"BLUEPRINT_TEXTURE") {
        auto file = definition.directory / configuredName;
        std::error_code ec;
        if (!definition.previewAssetDirectory.empty()) {
            const auto staged = definition.previewAssetDirectory / configuredName;
            if (fs::is_regular_file(staged, ec) && !ec) file = staged;
            ec.clear();
        }
        if (!IsBareFilename(configuredName) || Lower(file.extension().wstring()) != L".dds" ||
            !fs::is_regular_file(file, ec) || ec) {
            Issue(issues, definition.file, line, definition.internalName +
                L" -> BLUEPRINT_TEXTURE -> missing or invalid definition-local DDS: " + configuredName);
            return false;
        }
        return AppendResolvedAsset(definition, paths, std::move(role), configuredName, file, output, issues, line);
    }
    if (!IsBareFilename(configuredName) && !allowMediaRelative) {
        Issue(issues, definition.file, line,
            L"asset references must be filename-only: " + configuredName);
        return false;
    }
    const auto absolute = ResolveAsset(definition, paths, configuredName, allowMediaRelative,
        role == L"ICON" || role == L"COLLECTION_ICON");
    if (!absolute) {
        Issue(issues, definition.file, line,
            definition.internalName + L" -> " + role + L" -> missing " + configuredName);
        return false;
    }
    return AppendResolvedAsset(definition, paths, std::move(role), configuredName,
        *absolute, output, issues, line, runtimeResource);
}

bool LoadMaterialDependencies(const DefinitionDraft& definition,
    const RegistryBuildPaths& paths, const LoadedAsset& material,
    std::vector<LoadedAsset>& output, std::vector<RegistryIssue>& issues,
    const std::size_t sourceLine) {
    if (definition.catalogueReferences.contains(material.role)) return true;
    const fs::path materialPath = material.absolutePath;
    const std::wstring materialRole = material.role;
    std::wstring submaterial;
    const auto fail = [&](const std::size_t line, const std::wstring& reason) {
        Issue(issues, materialPath, line,
            definition.internalName + L" -> " + materialRole + L" -> " +
            materialPath.filename().wstring() +
            (submaterial.empty() ? L"" : L" -> submaterial \"" + submaterial + L"\"") +
            L" -> " + reason + L" (referenced by " + definition.file.wstring() +
            L":" + std::to_wstring(sourceLine) + L")");
        return false;
    };
    const auto content = ReadUtf8Text(materialPath);
    if (!content) {
        return fail(0, L"material is missing, unreadable, or not valid UTF-8");
    }
    std::array<bool, 3> slots{};
    std::unordered_set<std::wstring> submaterialNames;
    bool ended = false;
    std::vector<LoadedAsset> dependencies;
    const auto completeSubmaterial = [&](const std::size_t line) {
        if (submaterial.empty()) return fail(line, L"expected $SUBMATERIAL before material data");
        for (std::size_t slot = 0; slot < slots.size(); ++slot) {
            if (!slots[slot]) return fail(line, L"missing texture slot " + std::to_wstring(slot) +
                L"; exactly three DDS textures (slots 0, 1, 2) are required");
        }
        return true;
    };
    std::wistringstream stream(*content);
    std::wstring raw;
    std::size_t lineNumber{};
    while (std::getline(stream, raw)) {
        ++lineNumber;
        const std::wstring line = Trim(raw);
        if (line.empty() || line.front() == L'#') continue;
        if (ended) return fail(lineNumber, L"unexpected content after $END");
        if (line.front() != L'$') return fail(lineNumber, L"expected a $DIRECTIVE or full-line # comment");
        bool tokenized{};
        auto values = Tokenize(line, tokenized);
        if (!tokenized || values.empty() || values.front().size() < 2) {
            return fail(lineNumber, L"malformed directive or unterminated quote");
        }
        std::wstring token = Upper(values.front().substr(1));
        values.erase(values.begin());
        if (token == L"SUBMATERIAL") {
            if (values.size() != 1 || values.front().empty()) {
                return fail(lineNumber, L"$SUBMATERIAL expects one non-empty name");
            }
            if (!submaterial.empty() && !completeSubmaterial(lineNumber)) return false;
            submaterial = values.front();
            if (!submaterialNames.insert(Upper(submaterial)).second) {
                return fail(lineNumber, L"duplicate $SUBMATERIAL name");
            }
            slots.fill(false);
            continue;
        }
        if (token == L"END") {
            if (!values.empty()) return fail(lineNumber, L"$END accepts no arguments");
            if (!completeSubmaterial(lineNumber)) return false;
            ended = true;
            continue;
        }
        if (submaterial.empty()) return fail(lineNumber, L"$" + token + L" requires an active $SUBMATERIAL");
        if (token == L"DIFFUSECOLOR" || token == L"SPECULARCOLOR" || token == L"AMBIENTCOLOR" ||
            token == L"SPECULARPOWER") {
            const std::size_t count = token == L"SPECULARPOWER" ? 1u : 4u;
            if (values.size() != count || std::any_of(values.begin(), values.end(),
                    [](const std::wstring& value) { return !ParseFloat(value); })) {
                return fail(lineNumber, L"$" + token + L" expects " + std::to_wstring(count) +
                    L" finite numeric value(s)");
            }
            // Native MTLs may repeat color properties; C3D uses the later value.
            continue;
        }
        if (token != L"TEXTURE_MTL" && token != L"TEXTURE" &&
            token != L"TEXTURE_NOMIP_MTL" && token != L"TEXTURE_NOMIP") {
            return fail(lineNumber, L"unknown material directive $" + token);
        }
        if (values.size() != 2) {
            return fail(lineNumber, L"$" + token + L" expects exactly a slot and DDS filename");
        }
        const auto slot = ParseInt(values.front());
        if (!slot || *slot < 0 || *slot > 2) {
            return fail(lineNumber, L"$" + token + L" texture slot must be 0, 1 or 2");
        }
        if (slots[*slot]) return fail(lineNumber, L"duplicate texture slot " + values.front());
        const std::wstring& filename = values[1];
        if (filename.empty() || Lower(fs::path(filename).extension().wstring()) != L".dds") {
            return fail(lineNumber, L"$" + token + L" slot " + values.front() + L" expects a .dds file: " + filename);
        }
        const auto absolute = ResolveAsset(definition, paths, filename, true);
        if (!absolute) {
            return fail(lineNumber, L"texture slot " + values.front() + L" -> missing or invalid DDS reference " + filename);
        }
        std::vector<RegistryIssue> dependencyIssues;
        if (!AppendResolvedAsset(definition, paths,
                materialRole + L"/" + token + L"[" + values.front() + L"]", filename,
                *absolute, dependencies, dependencyIssues, sourceLine, false)) {
            return fail(lineNumber, L"texture slot " + values.front() + L" -> unreadable or empty DDS " + absolute->wstring());
        }
        dependencies.back().textureMaterialSlot = static_cast<std::uint32_t>(*slot);
        slots[*slot] = true;
    }
    if (!ended) return fail(lineNumber + 1, L"missing $END; material is incomplete");
    // Publish dependencies only after the complete file passed validation.
    output.insert(output.end(), std::make_move_iterator(dependencies.begin()),
        std::make_move_iterator(dependencies.end()));
    return true;
}

bool LoadAssets(const DefinitionDraft& definition, const RegistryBuildPaths& paths,
    std::vector<LoadedAsset>& output, std::vector<RegistryIssue>& issues) {
    const auto loadRoadSurface = [&](const std::wstring& role, const std::wstring& name, std::size_t line) {
        const auto index = output.size();
        if (!AppendAsset(definition, paths, role, name, output, issues, line)) return false;
        if (definition.catalogueReferences.contains(role)) return true;

        DdsDimensions diffuse;
        if (output[index].kind == AssetKind::Material) {
            output[index].createNativeObject = true;
            if (!LoadMaterialDependencies(definition, paths, output[index], output, issues, line)) return false;
            // Match catalogue MTLs: the first submaterial's slot zero sets the repeat.
            for (std::size_t i = index + 1; i < output.size(); ++i) {
                if (output[i].textureMaterialSlot == 0) {
                    diffuse = ReadDdsDimensions(*output[i].bytes);
                    break;
                }
            }
        } else if (output[index].kind == AssetKind::Texture) {
            diffuse = ReadDdsDimensions(*output[index].bytes);
        } else {
            Issue(issues, definition.file, line, definition.internalName + L" -> " + role +
                L" -> surface must resolve to a DDS texture or MTL material");
            return false;
        }
        output[index].textureWidth = diffuse.width;
        output[index].textureHeight = diffuse.height;
        return true;
    };
    bool repeatedObjectBlock = false;
    bool laneBlock = false;
    for (const auto& directive : definition.directives) {
        if (directive.token == L"LIGHTS" || directive.token == L"MESH" || directive.token == L"TREE") {
            repeatedObjectBlock = true;
            continue;
        }
        if (directive.token == L"LIGHTS_ADD" || directive.token == L"MESH_ADD" || directive.token == L"TREE_ADD") {
            repeatedObjectBlock = false;
            continue;
        }
        if (FindLaneKind(directive.token)) {
            laneBlock = true;
            continue;
        }
        if (directive.token == L"LANE_ADD") {
            laneBlock = false;
            continue;
        }
        if (repeatedObjectBlock || laneBlock) continue;
        std::vector<std::wstring> filenames;
        if (!IsAssetDirective(directive, filenames)) continue;
        for (const auto& filename : filenames) {
            if (directive.token == L"FOUNDATION_TEXTURE") {
                if (!loadRoadSurface(directive.token, filename, directive.line)) return false;
                continue;
            }
            const std::size_t before = output.size();
            if (!AppendAsset(definition, paths, directive.token, filename,
                    output, issues, directive.line)) {
                return false;
            }
            const bool bridge = definition.domain == InfrastructureDomain::RoadBridges ||
                definition.domain == InfrastructureDomain::RailBridges ||
                definition.domain == InfrastructureDomain::FootBridges;
            const bool tunnel = definition.domain == InfrastructureDomain::RoadTunnels ||
                definition.domain == InfrastructureDomain::FootTunnels ||
                (definition.domain == InfrastructureDomain::Rails && StringValue(definition, L"FORM") == L"TUNNEL");
            if (output[before].kind == AssetKind::Mesh &&
                ((bridge && (directive.token == L"PRIMARY_MODEL" || directive.token == L"SECONDARY_MODEL" ||
                    directive.token == L"PILLAR_MODEL")) || (tunnel && directive.token == L"ENTRANCE_MODEL")))
                output[before].queryMeshLocalBounds = true;
            if (output[before].kind == AssetKind::Material &&
                !LoadMaterialDependencies(definition, paths, output[before], output,
                    issues, directive.line)) {
                return false;
            }
        }
    }
    const auto appendRepeatedAsset = [&](const std::wstring& role,
                                         const std::wstring& filename,
                                         const std::size_t sourceLine,
                                         const bool queryMeshLocalBounds = false) {
        if (filename.empty()) return true;
        const std::size_t before = output.size();
        if (!AppendAsset(definition, paths, role, filename,
                output, issues, sourceLine)) {
            return false;
        }
        output[before].queryMeshLocalBounds = queryMeshLocalBounds;
        return output[before].kind != AssetKind::Material ||
            LoadMaterialDependencies(definition, paths, output[before], output,
                issues, sourceLine);
    };
    for (std::size_t index = 0; index < definition.repeatedObjects.size(); ++index) {
        const auto& object = definition.repeatedObjects[index];
        const std::wstring prefix = L"REPEATED_OBJECT_" + std::to_wstring(index);
        // Give each block distinct role names. C3D's mesh loader pairs the
        // *_MODEL role with the matching *_MATERIAL role, so two repeated
        // objects may use different materials without ambiguous lookup.
        if (!appendRepeatedAsset(prefix + L"_MODEL", object.modelName,
                object.modelLine,
                object.kind == RepeatedObjectKind::Streetlight &&
                    (object.position == L"LEFT" || object.position == L"RIGHT")) ||
            !appendRepeatedAsset(prefix + L"_MATERIAL", object.materialName,
                object.materialLine)) {
            return false;
        }
    }
    const auto resolveFallback = [&](const std::wstring_view filename)
        -> std::optional<fs::path> {
        std::error_code error;
        const fs::path candidate =
            (paths.vfxRoot / fs::path(filename)).lexically_normal();
        if (!fs::is_regular_file(candidate, error) || error) return std::nullopt;
        const fs::path canonical = fs::weakly_canonical(candidate, error);
        return error ? candidate : canonical;
    };
    const auto appendResolvedWithDependencies = [&](const std::wstring& role,
                                                     const std::wstring& name,
                                                     const fs::path& resolved,
                                                     const std::size_t line) {
        const std::size_t before = output.size();
        if (!AppendResolvedAsset(definition, paths, role, name, resolved,
                output, issues, line)) {
            return false;
        }
        return output[before].kind != AssetKind::Material ||
            LoadMaterialDependencies(definition, paths, output[before], output,
                issues, line);
    };
    std::wstring previousLaneSurfacePath;
    std::size_t equalSurfaceRunIndex{};
    for (std::size_t index = 0; index < definition.lanes.size(); ++index) {
        const auto& lane = definition.lanes[index];
        const std::wstring prefix = L"LANE_" + std::to_wstring(index);
        if (lane.surfaceName.empty()) {
            previousLaneSurfacePath.clear();
            equalSurfaceRunIndex = 0;
        } else {
            const std::wstring role = prefix + L"_SURFACE_TEXTURE";
            const auto surfaceIndex = output.size();
            if (!loadRoadSurface(role, lane.surfaceName, lane.surfaceLine)) return false;
            const auto& surface = output[surfaceIndex];
            const auto path = Lower(surface.absolutePath.lexically_normal().generic_wstring());
            equalSurfaceRunIndex = !previousLaneSurfacePath.empty() && path == previousLaneSurfacePath
                ? equalSurfaceRunIndex + 1 : 0;
            previousLaneSurfacePath = path;
            // Catalogue lanes already selected surface or surface180 during lowering.
            if (equalSurfaceRunIndex % 2 != 0 && !definition.catalogueReferences.contains(role)) {
                if (surface.kind == AssetKind::Texture) {
                    output[surfaceIndex].textureRotationDegrees = 180;
                } else {
                    for (std::size_t i = surfaceIndex + 1; i < output.size(); ++i) {
                        auto& dependency = output[i];
                        if (dependency.kind != AssetKind::Texture || !dependency.textureMaterialSlot) continue;
                        dependency.runtimeResource = true;
                        dependency.createNativeObject = true;
                        dependency.textureMaterialOwnerRole = role;
                        dependency.textureRotationDegrees = 180;
                    }
                }
            }
        }
        if (lane.overheadWire) {
            const auto poleRole = prefix + L"_POLE_MODEL";
            if (definition.catalogueReferences.contains(poleRole)) {
                if (!AppendAsset(definition, paths, poleRole, lane.poleModelName, output, issues, lane.poleModelLine)) return false;
            } else {
                std::optional<fs::path> poleMesh;
                std::optional<fs::path> poleMaterial;
                if (!lane.poleModelName.empty() && !lane.poleMaterialName.empty() &&
                    IsBareFilename(lane.poleModelName) && IsBareFilename(lane.poleMaterialName)) {
                    poleMesh = ResolveAsset(definition, paths, lane.poleModelName, false);
                    poleMaterial = ResolveAsset(definition, paths, lane.poleMaterialName, false);
                }
                std::wstring poleModelName = lane.poleModelName;
                std::wstring poleMaterialName = lane.poleMaterialName;
                if ((!lane.poleModelName.empty() || !lane.poleMaterialName.empty()) && (!poleMesh || !poleMaterial)) {
                    Issue(issues, definition.file, lane.poleModelLine,
                        definition.internalName + L" -> " + prefix + L" -> explicit pole model/material is unavailable");
                    return false;
                }
                if (!poleMesh || !poleMaterial) {
                    poleModelName = L"pole.nmf";
                    poleMaterialName = L"pole.mtl";
                    poleMesh = resolveFallback(poleModelName);
                    poleMaterial = resolveFallback(poleMaterialName);
                }
                if (!poleMesh || !poleMaterial) {
                    Issue(issues, definition.file, 0,
                        definition.internalName + L" -> " + prefix +
                        L" -> fallback pole.nmf/pole.mtl is unavailable");
                    return false;
                }
                if (!appendResolvedWithDependencies(prefix + L"_POLE_MODEL",
                        poleModelName, *poleMesh, lane.poleModelLine) ||
                    !appendResolvedWithDependencies(prefix + L"_POLE_MATERIAL",
                        poleMaterialName, *poleMaterial, lane.poleMaterialLine)) {
                    return false;
                }
            }

            const auto wiresRole = prefix + L"_WIRES_TEXTURE";
            if (definition.catalogueReferences.contains(wiresRole)) {
                if (!AppendAsset(definition, paths, wiresRole, {}, output, issues, lane.wiresTextureLine)) return false;
            } else {
                std::optional<fs::path> wires;
                if (!lane.wiresTextureName.empty() &&
                    IsBareFilename(lane.wiresTextureName)) {
                    wires = ResolveAsset(definition, paths, lane.wiresTextureName, false);
                }
                std::wstring wiresName = lane.wiresTextureName;
                if (!wiresName.empty() && !wires) {
                    Issue(issues, definition.file, lane.wiresTextureLine,
                        definition.internalName + L" -> " + prefix + L" -> explicit wire texture is unavailable: " + wiresName);
                    return false;
                }
                if (!wires) {
                    wiresName = lane.supportsTrams ? L"tram_wires.dds" : L"road_wires.dds";
                    wires = resolveFallback(wiresName);
                }
                if (!wires || !appendResolvedWithDependencies(prefix + L"_WIRES_TEXTURE",
                        wiresName, *wires, lane.wiresTextureLine)) {
                    if (!wires) {
                        Issue(issues, definition.file, 0,
                            definition.internalName + L" -> " + prefix +
                            L" -> fallback wire material is unavailable");
                    }
                    return false;
                }
            }
        }
        if (lane.supportsTrams) {
            const auto tracksRole = prefix + L"_TRACKS_TEXTURE";
            if (!definition.catalogueReferences.contains(tracksRole) ||
                !AppendAsset(definition, paths, tracksRole, {}, output, issues, 0)) {
                Issue(issues, definition.file, 0,
                    definition.internalName + L" -> " + prefix + L" -> catalogue tram overlay is unavailable");
                return false;
            }
        }
    }

    // Only overlay roles with authored shared VFX blueprints need a fallback.
    // All other blueprint pointers come from explicit files or the catalogue.
    if (!First(definition.directives, L"BLUEPRINT_TEXTURE")) {
        for (std::size_t index = 0; index < definition.lanes.size(); ++index) {
            const std::wstring prefix = L"LANE_" + std::to_wstring(index);
            for (const auto& [suffix, filename] : {
                    std::pair{L"_TRACKS_TEXTURE", L"tram_tracks_blueprint.dds"},
                    std::pair{L"_WIRES_TEXTURE", L"wires_blueprint.dds"}}) {
                const auto role = prefix + suffix;
                const auto asset = std::find_if(output.begin(), output.end(),
                    [&](const LoadedAsset& value) { return value.role == role; });
                if (asset != output.end() && !asset->blueprintNativeObject &&
                    !LoadSharedBlueprintMaterial(definition, paths, output,
                        role + L"_BLUEPRINT", filename, issues)) return false;
            }
        }
    }
    return true;
}

LoadedAsset* FindAsset(std::vector<LoadedAsset>& assets,
    const std::wstring_view role, const std::size_t occurrence = 0) {
    std::size_t current{};
    for (auto& asset : assets) {
        if (asset.role != role) continue;
        if (current++ == occurrence) return &asset;
    }
    return nullptr;
}

bool BindIcon(const DefinitionDraft& definition, std::vector<LoadedAsset>& assets,
    InfrastructureIcon& output, const bool requireNative,
    std::vector<RegistryIssue>& issues, const std::wstring_view role = L"ICON") {
    const LoadedAsset* icon = FindAsset(assets, role);
    if (!icon) {
        Issue(issues, definition.file, 0,
            definition.internalName + L" -> " + std::wstring(role) + L" -> resolved icon data is unavailable");
        return false;
    }
    output.relativePath = ToUtf8(icon->c3dRelativePath.generic_wstring());
    if (output.relativePath.empty()) {
        Issue(issues, definition.file, 0,
            definition.internalName + L" -> " + std::wstring(role) + L" -> invalid C3D-relative path");
        return false;
    }
    output.texture = static_cast<C3DAPI_TEXTURE*>(icon->nativeObject);
    output.coreAsset = icon->coreAsset;
    if (requireNative && !output.texture) {
        Issue(issues, definition.file, 0,
            definition.internalName + L" -> " + std::wstring(role) + L" -> native texture is unavailable");
        return false;
    }
    return true;
}

template <typename NativeType>
bool BindRequiredNative(const DefinitionDraft& definition,
    std::vector<LoadedAsset>& assets, const std::wstring_view role,
    NativeType*& output, const bool requireNative,
    std::vector<RegistryIssue>& issues, const std::size_t occurrence = 0) {
    const LoadedAsset* asset = FindAsset(assets, role, occurrence);
    if (!asset) {
        Issue(issues, definition.file, 0,
            definition.internalName + L" -> " + std::wstring(role) +
            L" -> resolved asset is unavailable");
        return false;
    }
    output = static_cast<NativeType*>(asset->nativeObject);
    if (requireNative && !output) {
        Issue(issues, definition.file, 0,
            definition.internalName + L" -> " + std::wstring(role) +
            L" -> native C3D object was not created");
        return false;
    }
    return true;
}

template <typename NativeType>
bool BindOptionalNative(const DefinitionDraft& definition,
    std::vector<LoadedAsset>& assets, const std::wstring_view role,
    NativeType*& output, const bool requireNative,
    std::vector<RegistryIssue>& issues, const std::size_t occurrence = 0) {
    const LoadedAsset* asset = FindAsset(assets, role, occurrence);
    if (!asset) {
        output = nullptr;
        return true;
    }
    output = static_cast<NativeType*>(asset->nativeObject);
    if (requireNative && !output) {
        Issue(issues, definition.file, 0,
            definition.internalName + L" -> " + std::wstring(role) +
            L" -> native C3D object was not created");
        return false;
    }
    return true;
}

bool BindRequiredMaterialVariants(const DefinitionDraft& definition,
    std::vector<LoadedAsset>& assets, const std::wstring_view role,
    MaterialVariants& output, const bool requireNative,
    std::vector<RegistryIssue>& issues) {
    const LoadedAsset* const asset = FindAsset(assets, role);
    if (!asset) {
        Issue(issues, definition.file, 0,
            definition.internalName + L" -> " + std::wstring(role) +
            L" -> resolved asset is unavailable");
        return false;
    }
    output.normal = static_cast<C3D_MATERIAL*>(asset->nativeObject);
    output.blueprint = static_cast<C3D_MATERIAL*>(asset->blueprintNativeObject);
    if (requireNative && (!output.normal || !output.blueprint)) {
        Issue(issues, definition.file, 0,
            definition.internalName + L" -> " + std::wstring(role) +
            L" -> native C3D material variants were not both created");
        return false;
    }
    return true;
}

bool BindOptionalMaterialVariants(const DefinitionDraft& definition,
    std::vector<LoadedAsset>& assets, const std::wstring_view role,
    MaterialVariants& output, const bool requireNative,
    std::vector<RegistryIssue>& issues) {
    const LoadedAsset* const asset = FindAsset(assets, role);
    if (!asset) {
        output = {};
        return true;
    }
    output.normal = static_cast<C3D_MATERIAL*>(asset->nativeObject);
    output.blueprint = static_cast<C3D_MATERIAL*>(asset->blueprintNativeObject);
    if (requireNative && (!output.normal || !output.blueprint)) {
        Issue(issues, definition.file, 0,
            definition.internalName + L" -> " + std::wstring(role) +
            L" -> native C3D material variants were not both created");
        return false;
    }
    return true;
}

bool BindLayout(const DefinitionDraft& definition, std::vector<LoadedAsset>& assets,
    LinearInfrastructureLayout& output, RoadSurfaceAssets& surfaces, const bool requireNative,
    std::vector<RegistryIssue>& issues,
    std::vector<RepeatedObjectDefinition>* const generatedObjects = nullptr) {
    output.lanes.clear();
    if (generatedObjects) generatedObjects->clear();
    output.totalWidthMeters = 0.0f;
    output.halfWidthMeters = 0.0f;
    output.endpointLateralScale =
        FloatValue(definition, L"ENDPOINT_WIDTH_FACTOR").value_or(1.0f);
    output.lanes.reserve(definition.lanes.size());
    std::vector<C3D_MESH*> lanePoles;
    lanePoles.reserve(definition.lanes.size());
    const auto surfaceRepeat = [&](const std::wstring_view role, float widthMeters) {
        const auto* asset = FindAsset(assets, role);
        const DdsDimensions diffuse = asset ? DdsDimensions{asset->textureWidth, asset->textureHeight} : DdsDimensions{};
        return SurfaceLongitudinalRepeatMeters(widthMeters, diffuse);
    };
    for (std::size_t index = 0; index < definition.lanes.size(); ++index) {
        const auto& source = definition.lanes[index];
        const std::wstring prefix = L"LANE_" + std::to_wstring(index);
        LaneDefinition lane;
        lane.kind = source.kind;
        lane.widthMeters = source.widthMeters;
        lane.direction = source.direction;
        lane.directionValue = source.direction == L"A_TO_B" ? LaneDirection::AToB :
            source.direction == L"B_TO_A" ? LaneDirection::BToA :
            source.direction == L"BOTH" ? LaneDirection::Both : LaneDirection::None;
        lane.supports = source.supports;
        lane.crossing = source.crossing;
        lane.supportsTrams = source.supportsTrams;
        lane.supportsTrolleybuses = source.supportsTrolleybuses;
        lane.supportsRoadMarkings = source.supportsRoadMarkings;
        lane.renderChannel = source.renderChannel;
        if (const auto found = definition.catalogueReferences.find(prefix + L"_SURFACE_TEXTURE");
            found != definition.catalogueReferences.end()) lane.catalogueReference = found->second;
        if (!source.surfaceName.empty() &&
            !BindRequiredMaterialVariants(definition, assets,
                prefix + L"_SURFACE_TEXTURE", lane.surface,
                requireNative, issues)) {
            return false;
        }
        lane.surfaceLongitudinalRepeatMeters = surfaceRepeat(prefix + L"_SURFACE_TEXTURE", lane.widthMeters);
        const auto bindOverlay = [&](const std::wstring& role, const LaneOverlayKind kind, const float height) {
            MaterialVariants materials{};
            if (!BindRequiredMaterialVariants(definition, assets, role, materials, requireNative, issues)) return false;
            const auto width = definition.catalogueOverlayWidths.find(role);
            const float meters = width != definition.catalogueOverlayWidths.end() ? width->second : lane.widthMeters;
            const float repeat = kind == LaneOverlayKind::Surface ? surfaceRepeat(role, meters) : 1.0f;
            lane.overlays.push_back({kind, materials, height, repeat, {}, meters});
            if (const auto found = definition.catalogueReferences.find(role);
                found != definition.catalogueReferences.end()) lane.overlays.back().catalogueReference = found->second;
            return true;
        };
        if (source.supportsTrams && !bindOverlay(prefix + L"_TRACKS_TEXTURE", LaneOverlayKind::Surface, 0.015f))
            return false;
        C3D_MESH* pole{};
        if (source.overheadWire) {
            const auto wireHeight = definition.catalogueWireHeights.find(index);
            if (!BindRequiredNative(definition, assets, prefix + L"_POLE_MODEL", pole,
                    requireNative, issues) ||
                !bindOverlay(prefix + L"_WIRES_TEXTURE", LaneOverlayKind::OverheadWire,
                    wireHeight != definition.catalogueWireHeights.end() ? wireHeight->second : 5.0f)) {
                return false;
            }
        }
        lanePoles.push_back(pole);
        output.totalWidthMeters += lane.widthMeters;
        output.lanes.push_back(std::move(lane));
    }
    output.halfWidthMeters = output.totalWidthMeters * 0.5f;
    surfaces.foundationLongitudinalRepeatMeters = surfaceRepeat(L"FOUNDATION_TEXTURE", output.totalWidthMeters);
    NormalizeAuthoredOneWay(output);  // D1: an authored one-way layout always runs A->B (the drag direction)
    float laneLeftEdge = -output.halfWidthMeters;
    for (auto& lane : output.lanes) {
        lane.centerOffsetMeters = laneLeftEdge + lane.widthMeters * 0.5f;
        laneLeftEdge += lane.widthMeters;
    }
    if (generatedObjects) {
        float leftEdge = -output.halfWidthMeters;
        for (std::size_t index = 0; index < output.lanes.size(); ++index) {
            const auto& lane = output.lanes[index];
            if (lanePoles[index]) {
                RepeatedObjectDefinition pole;
                pole.kind = RepeatedObjectKind::GenericMesh;
                pole.authoringLaneIndex = index;
                pole.editKind = RepeatedObjectEditKind::Pole;
                pole.object = lanePoles[index];
                // The stored coordinate is relative to the road centerline.
                const auto& source = definition.lanes[index];
                pole.lateralOffsetMeters = leftEdge +
                    (source.polePosition == L"RIGHT" ? lane.widthMeters : 0.0f);
                pole.rotationDegrees = source.poleRotationDegrees.value_or(0.0f);
                pole.spacingMeters = source.poleSpacingMeters.value_or(20.0f);
                pole.startSpacingMeters = source.poleStartSpacingMeters.value_or(0.0f);
                const auto role = L"LANE_" + std::to_wstring(index) + L"_POLE_MODEL";
                if (const auto found = definition.catalogueReferences.find(role);
                    found != definition.catalogueReferences.end()) pole.catalogueReference = found->second;
                if (const auto found = definition.catalogueVerticalOffsets.find(role);
                    found != definition.catalogueVerticalOffsets.end()) pole.verticalOffsetMeters = found->second;
                generatedObjects->push_back(pole);
            }
            leftEdge += lane.widthMeters;
        }
    }
    return true;
}

bool BindRepeatedObjects(const DefinitionDraft& definition,
    std::vector<LoadedAsset>& assets, std::vector<RepeatedObjectDefinition>& output,
    const LinearInfrastructureLayout& layout, const bool requireNative,
    std::vector<RegistryIssue>& issues) {
    output.clear();
    output.reserve(definition.repeatedObjects.size());
    for (std::size_t index = 0; index < definition.repeatedObjects.size(); ++index) {
        const auto& source = definition.repeatedObjects[index];
        RepeatedObjectDefinition object;
        object.kind = source.kind;
        if (source.laneIndex >= layout.lanes.size()) {
            Issue(issues, definition.file, source.sourceLine,
                definition.internalName + L" -> repeated object -> containing lane is unavailable");
            return false;
        }
        const auto& lane = layout.lanes[source.laneIndex];
        const std::wstring role =
            L"REPEATED_OBJECT_" + std::to_wstring(index) + L"_MODEL";
        if (const auto found = definition.catalogueReferences.find(role);
            found != definition.catalogueReferences.end()) object.catalogueReference = found->second;
        object.authoringLaneIndex = source.laneIndex;
        if (source.kind == RepeatedObjectKind::Streetlight) {
            object.editKind = RepeatedObjectEditKind::Light;
        } else if (source.kind == RepeatedObjectKind::Tree) {
            object.editKind = RepeatedObjectEditKind::Tree;
        } else if (object.catalogueReference.family == L"props") {
            object.editKind = RepeatedObjectEditKind::Furniture;
        } else if (object.catalogueReference.family == L"barriers") {
            object.editKind = RepeatedObjectEditKind::Barrier;
        }
        if (const auto found = definition.catalogueVerticalOffsets.find(role);
            found != definition.catalogueVerticalOffsets.end()) object.verticalOffsetMeters = found->second;
        if (const auto found = definition.catalogueSeasonalMaterials.find(index);
            found != definition.catalogueSeasonalMaterials.end()) {
            object.seasonal = true;
            object.seasonalMaterials = found->second;
        }
        if (!BindRequiredNative(definition, assets, role,
                object.object, requireNative, issues)) {
            return false;
        }
        if (source.position == L"LEFT") {
            object.lateralOffsetMeters = lane.centerOffsetMeters - lane.widthMeters * 0.5f + source.offsetMeters;
        } else if (source.position == L"RIGHT") {
            object.lateralOffsetMeters = lane.centerOffsetMeters + lane.widthMeters * 0.5f - source.offsetMeters;
        } else {
            object.lateralOffsetMeters = lane.centerOffsetMeters + source.offsetMeters;
        }
        object.treeType = source.treeType;
        object.size = static_cast<std::uint32_t>(source.size.value_or(125));
        object.growth = static_cast<std::uint32_t>(source.growth.value_or(1));
        object.spacingMeters = source.spacingMeters;
        object.startSpacingMeters = source.startSpacingMeters.value_or(0.0f);
        object.rotationDegrees = source.rotationDegrees.value_or(0.0f);
        if (object.kind == RepeatedObjectKind::Streetlight &&
            (source.position == L"LEFT" || source.position == L"RIGHT")) {
            const LoadedAsset* const meshAsset = FindAsset(assets, role);
            if (meshAsset && meshAsset->meshLocalBounds) {
                if (const auto correction = StreetlightRotationCorrection(
                        *meshAsset->meshLocalBounds, source.position == L"LEFT")) {
                    object.rotationDegrees += *correction;
                }
            } else if (requireNative) {
                Issue(issues, definition.file, 0,
                    definition.internalName + L" -> " + role +
                    L" -> local mesh bounds are unavailable for streetlight orientation");
                return false;
            }
        }
        object.turnRate = source.turnRate.value_or(0.0f);
        object.lightPoints.reserve(source.lightPoints.size());
        for (const auto& sourceLight : source.lightPoints) {
            object.lightPoints.push_back(
                {sourceLight.offsetMeters, sourceLight.radiusMeters, sourceLight.color, sourceLight.strength});
        }
        output.push_back(object);
    }
    return true;
}

bool BindRailSurfaces(const DefinitionDraft& definition,
    std::vector<LoadedAsset>& assets, RailSurfaceAssets& output,
    const bool requireNative, std::vector<RegistryIssue>& issues) {
    const RailClassDefinition* railClass{};
    if (const auto* rail = std::get_if<RailDefinitionData>(&*definition.domainData)) railClass = rail->railClass;
    if (const auto* bridge = std::get_if<RailBridgeDefinitionData>(&*definition.domainData)) railClass = bridge->railClass;
    if (!railClass) return false;
    // Class assets are unfiltered. Rendering policy interprets powerMode.
    output = railClass->surfaces;
    return BindOptionalNative(definition, assets, L"TUBE_TEXTURE", output.tunnelTube, requireNative, issues) &&
        BindOptionalNative(definition, assets, L"TUBE_BLUEPRINT_TEXTURE", output.tunnelTubeBlueprint, requireNative, issues) &&
        BindOptionalNative(definition, assets, L"ENTRANCE_MODEL", output.tunnelPortal, requireNative, issues);
}

#include "registry/external_domain_assets.inl"

bool BindDomainAssets(DefinitionDraft& definition, std::vector<LoadedAsset>& assets,
    const bool requireNative, std::vector<RegistryIssue>& issues) {
    if (!definition.domainData) return false;
    if (IsRegistryOnlyDomain(definition.domain)) return BindExternalAssets(definition,assets,requireNative,issues);
    switch (definition.domain) {
    case InfrastructureDomain::Roads: {
        auto& data = std::get<RoadDefinitionData>(*definition.domainData);
        std::vector<RepeatedObjectDefinition> lanePoles;
        if (!BindRequiredMaterialVariants(definition, assets,
                L"FOUNDATION_TEXTURE", data.surfaces.foundation,
                requireNative, issues)) {
            return false;
        }
        if (!BindLayout(definition, assets, data.layout, data.surfaces, requireNative, issues,
                &lanePoles) ||
            !BindRepeatedObjects(definition, assets, data.repeatedObjects,
                data.layout, requireNative, issues)) {
            return false;
        }
        data.repeatedObjects.insert(data.repeatedObjects.end(),
            lanePoles.begin(), lanePoles.end());
        return true;
    }
    case InfrastructureDomain::RoadBridges: {
        auto& data = std::get<RoadBridgeDefinitionData>(*definition.domainData);
        std::vector<RepeatedObjectDefinition> lanePoles;
        if (!BindOptionalMaterialVariants(definition, assets, L"FOUNDATION_TEXTURE", data.surfaces.foundation,
                requireNative, issues)) return false;
        if (!BindLayout(definition, assets, data.layout, data.surfaces, requireNative, issues,
                &lanePoles) ||
            !BindRepeatedObjects(definition, assets, data.repeatedObjects,
                data.layout, requireNative, issues)) {
            return false;
        }
        // BindRepeatedObjects replaces its destination; append generated lane
        // poles afterwards, exactly as for surface roads.
        data.repeatedObjects.insert(data.repeatedObjects.end(),
            lanePoles.begin(), lanePoles.end());
        if (data.allowMerge &&
            (!BindRequiredNative(definition, assets, L"PRIMARY_MODEL_SIDE", data.primarySide,
                 requireNative, issues) ||
             !BindRequiredNative(definition, assets, L"SECONDARY_MODEL_SIDE", data.secondarySide,
                 requireNative, issues))) return false;
        return BindRequiredNative(definition, assets, L"PRIMARY_MODEL", data.primary,
                requireNative, issues) &&
            BindRequiredNative(definition, assets, L"SECONDARY_MODEL", data.secondary,
                requireNative, issues) &&
            BindRequiredNative(definition, assets, L"PILLAR_MODEL", data.pillar,
                requireNative, issues);
    }
    case InfrastructureDomain::Rails: {
        auto& data = std::get<RailDefinitionData>(*definition.domainData);
        return BindRailSurfaces(definition, assets, data.surfaces, requireNative, issues);
    }
    case InfrastructureDomain::RailBridges: {
        auto& data = std::get<RailBridgeDefinitionData>(*definition.domainData);
        return BindRailSurfaces(definition, assets, data.surfaces, requireNative, issues) &&
            BindRequiredNative(definition, assets, L"PRIMARY_MODEL", data.primary,
                requireNative, issues) &&
            BindRequiredNative(definition, assets, L"SECONDARY_MODEL", data.secondary,
                requireNative, issues) &&
            BindRequiredNative(definition, assets, L"PILLAR_MODEL", data.pillar,
                requireNative, issues);
    }
    case InfrastructureDomain::Footpaths: {
        auto& data = std::get<FootpathDefinitionData>(*definition.domainData);
        return BindRequiredMaterialVariants(definition, assets, L"FOUNDATION_TEXTURE",
                data.surfaces.foundation, requireNative, issues) &&
            BindLayout(definition, assets, data.layout, data.surfaces, requireNative, issues) &&
            BindRepeatedObjects(definition, assets, data.repeatedObjects,
                data.layout, requireNative, issues);
    }
    case InfrastructureDomain::FootBridges: {
        // Same surface/lane/repeated-object binding as a footpath plus the
        // native deck (primary), deck element (secondary) and pillar meshes.
        auto& data = std::get<FootBridgeDefinitionData>(*definition.domainData);
        return BindRequiredMaterialVariants(definition, assets, L"FOUNDATION_TEXTURE",
                data.surfaces.foundation, requireNative, issues) &&
            BindLayout(definition, assets, data.layout, data.surfaces, requireNative, issues) &&
            BindRepeatedObjects(definition, assets, data.repeatedObjects,
                data.layout, requireNative, issues) &&
            BindRequiredNative(definition, assets, L"PRIMARY_MODEL", data.primary,
                requireNative, issues) &&
            BindRequiredNative(definition, assets, L"SECONDARY_MODEL", data.secondary,
                requireNative, issues) &&
            BindRequiredNative(definition, assets, L"PILLAR_MODEL", data.pillar,
                requireNative, issues);
    }
    case InfrastructureDomain::Electricity: {
        auto& data = std::get<ElectricityDefinitionData>(*definition.domainData);
        if (definition.subcategory.find(L"UNDERGROUND") != std::wstring::npos) {
            ElectricityUndergroundAssets underground;
            if (!BindRequiredNative(definition, assets, L"CABLE_MODEL", underground.cable,
                    requireNative, issues) ||
                !BindRequiredNative(definition, assets, L"PORTAL_MODEL", underground.portal,
                    requireNative, issues)) {
                return false;
            }
            data.assets = underground;
        } else {
            ElectricityOverheadAssets overhead;
            if (!BindRequiredNative(definition, assets, L"PYLON_MODEL", overhead.pylon,
                    requireNative, issues) ||
                !BindRequiredNative(definition, assets, L"WIRES_MATERIAL", overhead.wire,
                    requireNative, issues)) {
                return false;
            }
            data.assets = overhead;
        }
        return true;
    }
    case InfrastructureDomain::WaterSewage: {
        auto& data = std::get<WaterSewageDefinitionData>(*definition.domainData);
        const auto bindShaftModel = [&](std::wstring_view role, C3D_MESH*& output) {
            return data.networkKind == WaterSewageNetworkKind::Sewage
                ? BindRequiredNative(definition, assets, role, output, requireNative, issues)
                : BindOptionalNative(definition, assets, role, output, requireNative, issues);
        };
        return BindRequiredNative(definition, assets, L"PRIMARY_MODEL", data.assets.primary,
                requireNative, issues) &&
            BindRequiredNative(definition, assets, L"SECONDARY_MODEL", data.assets.secondary,
                requireNative, issues) &&
            bindShaftModel(L"PILLAR_MODEL", data.assets.pillar) &&
            bindShaftModel(L"CHANNEL_MODEL", data.assets.channel) &&
            BindOptionalNative(definition, assets, L"PORTAL_MODEL", data.assets.portal,
                requireNative, issues) &&
            BindOptionalNative(definition, assets, L"ALTERNATE_MODEL", data.assets.alternate,
                requireNative, issues) &&
            BindOptionalNative(definition, assets, L"RIBBON_MATERIAL", data.assets.ribbon,
                requireNative, issues) &&
            BindOptionalNative(definition, assets, L"DETAIL_MATERIAL", data.assets.detail,
                requireNative, issues);
    }
    case InfrastructureDomain::Heating: {
        auto& data = std::get<HeatingDefinitionData>(*definition.domainData);
        if (definition.subcategory.find(L"UNDERGROUND") != std::wstring::npos) {
            HeatingUndergroundAssets underground;
            if (!BindRequiredNative(definition, assets, L"PRIMARY_MODEL", underground.primary,
                    requireNative, issues) ||
                !BindRequiredNative(definition, assets, L"PORTAL_MODEL", underground.portal,
                    requireNative, issues)) {
                return false;
            }
            data.assets = underground;
        } else {
            HeatingAbovegroundAssets aboveground;
            if (!BindRequiredNative(definition, assets, L"PRIMARY_MODEL", aboveground.primary,
                    requireNative, issues) ||
                !BindRequiredNative(definition, assets, L"SECONDARY_MODEL", aboveground.secondary,
                    requireNative, issues) ||
                !BindRequiredNative(definition, assets, L"PILLAR_MODEL", aboveground.pillar,
                    requireNative, issues)) {
                return false;
            }
            data.assets = aboveground;
        }
        return true;
    }
    case InfrastructureDomain::Fences: {
        auto& data = std::get<FenceDefinitionData>(*definition.domainData);
        return BindRequiredNative(definition, assets, L"PRIMARY_MODEL", data.primary, requireNative, issues) &&
            BindRequiredNative(definition, assets, L"SECONDARY_MODEL", data.secondary, requireNative, issues);
    }
    }
    return false;
}

bool BindRoadLines(DefinitionDraft& definition,
    const InfrastructureRegistry& registry, std::vector<RegistryIssue>& issues) {
    LinearInfrastructureLayout* layout{};
    std::vector<RoadLine>* output{};
    if (!definition.domainData) return false;
    if (auto* road = std::get_if<RoadDefinitionData>(&*definition.domainData)) {
        layout = &road->layout;
        output = &road->roadLines;
    } else if (auto* bridge =
        std::get_if<RoadBridgeDefinitionData>(&*definition.domainData)) {
        layout = &bridge->layout;
        output = &bridge->roadLines;
    } else if (auto* tunnel =
        std::get_if<RoadTunnelDefinitionData>(&*definition.domainData)) {
        layout = &tunnel->layout;
        output = &tunnel->roadLines;
    } else {
        return true;
    }

    std::vector<const RoadLineDefinition*> profiles;
    profiles.reserve(definition.roadLinePlacements.size());
    for (const auto& placement : definition.roadLinePlacements) {
        const RoadLineDefinition* profile = registry.FindRoadLine(placement.profileName);
        if (!profile) {
            Issue(issues, definition.file, placement.line,
                definition.internalName + L" -> road-line profile " +
                placement.profileName + L" -> definition not found or invalid");
            return false;
        }
        if (placement.boundaryIndex > layout->lanes.size()) {
            Issue(issues, definition.file, placement.line,
                definition.internalName + L" -> road-line boundary lies outside its road layout");
            return false;
        }
        profiles.push_back(profile);
    }

    output->clear();
    output->reserve(definition.roadLinePlacements.size());
    for (std::size_t placementIndex = 0;
         placementIndex < definition.roadLinePlacements.size(); ++placementIndex) {
        const auto& placement = definition.roadLinePlacements[placementIndex];
        const RoadLineDefinition* const profile = profiles[placementIndex];
        float centerOffset{};
        if (placement.boundaryIndex == 0) {
            centerOffset = -layout->halfWidthMeters + profile->widthMeters;
        } else if (placement.boundaryIndex == layout->lanes.size()) {
            centerOffset = layout->halfWidthMeters - profile->widthMeters;
        } else {
            centerOffset = -layout->halfWidthMeters;
            for (std::size_t laneIndex = 0;
                 laneIndex < placement.boundaryIndex; ++laneIndex) {
                centerOffset += layout->lanes[laneIndex].widthMeters;
            }
        }
        output->push_back({profile->style, profile->widthMeters,
            profile->stripeLengthMeters, profile->gapLengthMeters,
            centerOffset, 0.01f, profile->materials, profile->catalogueReference});
    }
    return true;
}

#include "registry/catalogue_definition_binding.inl"

InfrastructureSnapGroup ResolveSnapGroup(const InfrastructureDefinition& definition) {
    using Group = InfrastructureSnapGroup;
    switch (definition.domain) {
    case InfrastructureDomain::Roads:
        return definition.identity.mainType == 20 ? Group::Underground : Group::TerrainFollowing;
    case InfrastructureDomain::RoadBridges:
    case InfrastructureDomain::RailBridges:
    case InfrastructureDomain::FootBridges:
        return Group::Elevated;
    case InfrastructureDomain::Rails:
        return std::get<RailDefinitionData>(definition.domainData).tunnel ||
                definition.identity.mainType == 20
            ? Group::Underground : Group::TerrainFollowing;
    case InfrastructureDomain::Footpaths:
    case InfrastructureDomain::Fences:
        return Group::TerrainFollowing;
    case InfrastructureDomain::Electricity:
        return std::holds_alternative<ElectricityUndergroundAssets>(
                std::get<ElectricityDefinitionData>(definition.domainData).assets)
            ? Group::Underground : Group::TerrainFollowing;
    case InfrastructureDomain::WaterSewage:
    case InfrastructureDomain::RoadTunnels:
    case InfrastructureDomain::FootTunnels:
        return Group::Underground;
    case InfrastructureDomain::FactoryConnections:
    case InfrastructureDomain::Airports: return Group::TerrainFollowing;
    case InfrastructureDomain::Conveyors:
    case InfrastructureDomain::Cableways: return Group::Elevated;
    case InfrastructureDomain::IndustrialPipes:
        return definition.identity.mainType == 20 ? Group::Underground : Group::Elevated;
    case InfrastructureDomain::Heating:
        return std::holds_alternative<HeatingUndergroundAssets>(
                std::get<HeatingDefinitionData>(definition.domainData).assets)
            ? Group::Underground : Group::Elevated;
    }
    return Group::TerrainFollowing;
}

std::uint64_t IdentityKey(const InfrastructureIdentity& identity) {
    const std::uint64_t manager = static_cast<std::uint16_t>(identity.manager);
    const std::uint64_t mainType = static_cast<std::uint16_t>(identity.mainType);
    const std::uint64_t subType = static_cast<std::uint32_t>(identity.subType);
    return (manager << 48) | (mainType << 32) | subType;
}

}  // namespace

std::vector<BuilderConstant> ReadBuilderConstantOverrides(const fs::path& path,
    std::vector<RegistryIssue>& issues) {
    std::vector<BuilderConstant> overrides;
    LoadBuilderConstants(path, overrides, issues);
    return overrides;
}

std::span<const InfrastructureDefinition> InfrastructureRegistry::Definitions() const noexcept {
    return definitions_;
}

std::span<const ConnectionTypeDefinition> InfrastructureRegistry::ConnectionTypes() const noexcept {
    return connectionTypes_;
}

const ConnectionTypeDefinition* InfrastructureRegistry::FindConnectionType(
    const std::wstring_view internalName) const noexcept {
    const auto found = connectionTypesByName_.find(internalName);
    return found == connectionTypesByName_.end() ? nullptr : &connectionTypes_[found->second];
}

const ConnectionTypeDefinition* InfrastructureRegistry::FindConnectionType(
    const std::uint32_t kind) const noexcept {
    const auto found = connectionTypesByKind_.find(kind);
    return found == connectionTypesByKind_.end() ? nullptr : &connectionTypes_[found->second];
}

std::optional<std::size_t> InfrastructureRegistry::FindBuilderConstantIndex(
    const std::wstring_view key) const noexcept {
    const auto found = builderConstantsByKey_.find(key);
    return found == builderConstantsByKey_.end() ? std::nullopt
        : std::optional<std::size_t>{found->second};
}

std::optional<double> InfrastructureRegistry::GetBuilderConstant(
    const std::wstring_view key) const noexcept {
    const auto index = FindBuilderConstantIndex(key);
    return index ? GetBuilderConstant(*index) : std::nullopt;
}

std::span<const RailClassDefinition> InfrastructureRegistry::RailClasses() const noexcept {
    return railClasses_;
}

std::span<const VehicleGroupDefinition> InfrastructureRegistry::VehicleGroups() const noexcept {
    return vehicleGroups_;
}

std::span<const RoadLineDefinition> InfrastructureRegistry::RoadLines() const noexcept {
    return roadLines_;
}

std::span<const RoadMarkingDefinition>
InfrastructureRegistry::RoadMarkings() const noexcept {
    return roadMarkings_;
}

std::span<const ToolAdditionDefinition>
InfrastructureRegistry::ToolAdditions() const noexcept {
    return toolAdditions_;
}

std::span<const std::wstring>
InfrastructureRegistry::DisabledToolNames() const noexcept {
    return disabledToolNames_;
}

const InfrastructureDefinition* InfrastructureRegistry::Find(
    const std::wstring_view internalName) const noexcept {
    const auto found = byName_.find(internalName);
    return found == byName_.end() ? nullptr : &definitions_[found->second];
}

const RailClassDefinition* InfrastructureRegistry::FindRailClass(
    const std::wstring_view internalName) const noexcept {
    const auto found = railClassesByName_.find(Upper(std::wstring(internalName)));
    return found == railClassesByName_.end() ? nullptr : &railClasses_[found->second];
}

const VehicleGroupDefinition* InfrastructureRegistry::FindVehicleGroup(
    const std::wstring_view name) const noexcept {
    const auto found = vehicleGroupsByName_.find(Upper(std::wstring(name)));
    return found == vehicleGroupsByName_.end() ? nullptr : &vehicleGroups_[found->second];
}

const RoadLineDefinition* InfrastructureRegistry::FindRoadLine(
    const std::wstring_view internalName) const noexcept {
    const auto found = roadLinesByName_.find(Upper(std::wstring(internalName)));
    return found == roadLinesByName_.end() ? nullptr : &roadLines_[found->second];
}

const RoadMarkingDefinition* InfrastructureRegistry::FindRoadMarking(
    const std::wstring_view semanticName,
    const std::uint16_t rotationDegrees) const {
    const auto found = roadMarkingsByNameAndRotation_.find(
        RoadMarkingKey(semanticName, rotationDegrees));
    return found == roadMarkingsByNameAndRotation_.end()
        ? nullptr : &roadMarkings_[found->second];
}

const InfrastructureDefinition* InfrastructureRegistry::Find(
    const InfrastructureIdentity identity) const noexcept {
    const auto found = byIdentity_.find(IdentityKey(identity));
    if (found == byIdentity_.end()) return nullptr;
    const auto& definition = definitions_[found->second];
    // Packing is an index acceleration only, never permission to alias an
    // out-of-range or negative input onto another manager/main identity.
    return definition.identity == identity ? &definition : nullptr;
}

std::span<const LaneDefinition> InfrastructureRegistry::GetLanes(
    const int mainType, const int subType) const noexcept {
    return GetLanes(InfrastructureIdentity{0, mainType, subType});
}

std::span<const LaneDefinition> InfrastructureRegistry::GetLanes(
    const InfrastructureIdentity identity) const noexcept {
    const auto* definition = Find(identity);
    if (!definition) return {};
    return std::visit([](const auto& data) -> std::span<const LaneDefinition> {
        if constexpr (requires { data.layout.lanes; }) return data.layout.lanes;
        else return {};
    }, definition->domainData);
}

std::vector<const InfrastructureDefinition*> InfrastructureRegistry::FindAll(
    const std::optional<int> manager, const std::optional<int> mainType,
    const std::optional<int> subType) const {
    std::vector<const InfrastructureDefinition*> matches;
    for (const auto& definition : definitions_) {
        if (manager && definition.identity.manager != *manager) continue;
        if (mainType && definition.identity.mainType != *mainType) continue;
        if (subType && definition.identity.subType != *subType) continue;
        matches.push_back(&definition);
    }
    return matches;
}

RegistryBuildResult BuildInfrastructureRegistry(const RegistryBuildPaths& paths,
    const bool writeIdentityLedgers,
    const RegistryNativeAssetLoader* const nativeAssetLoader,
    std::shared_ptr<const CatalogueAssetRegistry> catalogueAssets) {
    RegistryBuildResult result;
    if (!catalogueAssets) {
        Issue(result.issues, paths.configRoot, 0,
            L"infrastructure registry requires a catalogue asset snapshot");
        return result;
    }
    RegistryBuildPaths normalized = paths;
    std::error_code normalizeError;
    normalized.configRoot = fs::weakly_canonical(paths.configRoot, normalizeError);
    normalizeError.clear();
    normalized.stateRoot = fs::weakly_canonical(paths.stateRoot, normalizeError);
    normalizeError.clear();
    normalized.vfxRoot = fs::weakly_canonical(paths.vfxRoot, normalizeError);
    if (normalizeError) normalized.vfxRoot = fs::absolute(paths.vfxRoot).lexically_normal();
    normalizeError.clear();
    normalized.mediaRoot = fs::weakly_canonical(paths.mediaRoot, normalizeError);
    if (normalizeError) normalized.mediaRoot = fs::absolute(paths.mediaRoot).lexically_normal();
    normalizeError.clear();
    normalized.cacheRoot = fs::weakly_canonical(paths.cacheRoot, normalizeError);
    if (normalizeError) normalized.cacheRoot = fs::absolute(paths.cacheRoot).lexically_normal();
    const auto files = DiscoverDefinitions(normalized.configRoot, result.issues);
    result.discovered = files.size();

    std::vector<DefinitionDraft> drafts;
    drafts.reserve(files.size());
    std::unordered_set<std::wstring> claimedInternalNames;
    for (const auto& file : files) {
        const auto declaredNames = DiscoverDeclaredInternalNames(file);
        if (declaredNames.size() > 1) {
            Issue(result.issues, file, 0,
                L"definition requires exactly one non-empty $INTERNAL_NAME");
            continue;
        }
        auto parsed = ParseDirectiveFile(file, result.issues);
        if (!parsed) continue;
        DefinitionDraft draft;
        if (!LowerCatalogueDefinition(*parsed, draft, normalized,
                *catalogueAssets, result.issues)) continue;
        if (!ParseDefinition(*parsed, normalized, draft, result.issues)) continue;
        const std::wstring declaredName = draft.internalName;
        if (!claimedInternalNames.insert(draft.internalName).second) {
            std::size_t suffix = 2;
            do {
                draft.internalName = declaredName + L"_" + std::to_wstring(suffix++);
            } while (!claimedInternalNames.insert(draft.internalName).second);
            const Directive* const internal = First(parsed->directives, L"INTERNAL_NAME");
            DebugIssue(result.issues, file, internal ? internal->line : 0,
                L"duplicate $INTERNAL_NAME renamed: declared=" + declaredName +
                L" resolved=" + draft.internalName);
        }
        drafts.push_back(std::move(draft));
    }

    auto mutableRegistry = std::make_shared<InfrastructureRegistry>();
    mutableRegistry->catalogueAssets_ = std::move(catalogueAssets);
    mutableRegistry->connectionTypes_ = NativeConnectionTypes();
    LoadConfiguredConnectionTypes(normalized, mutableRegistry->connectionTypes_, result.issues);
    LoadConnectionTypeIcons(normalized, nativeAssetLoader, mutableRegistry->connectionTypes_,
        result.issues, result.nativeAssetsLoaded);
    for (std::size_t index = 0; index < mutableRegistry->connectionTypes_.size(); ++index) {
        const auto& type = mutableRegistry->connectionTypes_[index];
        mutableRegistry->connectionTypesByName_.emplace(type.internalName, index);
        mutableRegistry->connectionTypesByKind_.emplace(type.kind, index);
        if (type.internalName == L"AIRROAD") mutableRegistry->connectionTypesByName_.emplace(L"AIRPLANE", index);
    }
    LoadBuilderConstants(normalized.configRoot / L"builder_constants.ini",
        mutableRegistry->builderConstants_, result.issues);
    mutableRegistry->builderConstantsByKey_.reserve(mutableRegistry->builderConstants_.size());
    for (std::size_t index = 0; index < mutableRegistry->builderConstants_.size(); ++index)
        mutableRegistry->builderConstantsByKey_.emplace(mutableRegistry->builderConstants_[index].key, index);
    LoadFamilyProfiles(normalized, mutableRegistry->familyProfiles_, result.issues);
    LoadRailClasses(normalized.configRoot / L"rails" / L"profiles" / L"rail_classes.ini",
        mutableRegistry->railClasses_, result.issues);
    // Every $COMPATIBLE_CONNECTION must name a connection type of the rail manager (1); the types are loaded above.
    std::erase_if(mutableRegistry->railClasses_, [&](const RailClassDefinition& railClass) {
        for (const auto& name : railClass.compatibleConnections) {
            const auto found = mutableRegistry->connectionTypesByName_.find(name);
            if (found != mutableRegistry->connectionTypesByName_.end() &&
                mutableRegistry->connectionTypes_[found->second].managerId == 1)
                continue;
            Issue(result.issues, normalized.configRoot / L"rails/profiles/rail_classes.ini", 0,
                railClass.internalName + L" -> $COMPATIBLE_CONNECTION " + name +
                L" is not a rail connection type; class rejected");
            return true;
        }
        return false;
    });
    std::erase_if(mutableRegistry->railClasses_, [&](RailClassDefinition& railClass) {
        return !BindCatalogueRailClass(railClass, normalized, *mutableRegistry->catalogueAssets_,
            nativeAssetLoader, result.issues, result.nativeAssetsLoaded);
    });
    // Load class-owned badges before publishing class indices or definition pointers.
    // C3D owns their lifetime along with the other generation-specific icons.
    std::erase_if(mutableRegistry->railClasses_, [&](RailClassDefinition& railClass) {
        if (railClass.badgeFilename.empty()) return false;
        const auto fail = [&](std::wstring detail) {
            Issue(result.issues, normalized.configRoot / L"rails/profiles/rail_classes.ini", 0,
                railClass.internalName + L" -> BADGE -> " + detail);
            return true;
        };
        std::error_code ec;
        const fs::path directory = fs::weakly_canonical(normalized.vfxRoot / L"icon_overlays", ec);
        if (ec) return fail(L"cannot resolve icon_overlays directory");
        const fs::path path = fs::weakly_canonical(directory / railClass.badgeFilename, ec);
        if (ec || path.parent_path() != directory || !fs::is_regular_file(path, ec) || ec)
            return fail(L"missing or invalid icon_overlays file: " + railClass.badgeFilename);
        const auto bytes = LoadBytes(path);
        if (!bytes) return fail(L"unreadable or empty file: " + path.wstring());
        const fs::path relative = path.lexically_relative(normalized.mediaRoot);
        if (relative.empty() || relative.is_absolute()) return fail(L"cannot make MediaRoot-relative path");
        railClass.badgeRelativePath = relative.generic_wstring();
        std::vector<LoadedAsset> assets{{AssetKind::Icon, L"BADGE", railClass.badgeFilename,
            path, railClass.badgeRelativePath, bytes, true, true, nullptr}};
        if (nativeAssetLoader && nativeAssetLoader->loadDefinition) {
            std::wstring error;
            try {
                if (!nativeAssetLoader->loadDefinition(nativeAssetLoader->context,
                        L"rail_class/" + railClass.internalName, assets, error) || !assets.front().nativeObject)
                    return fail(error.empty() ? L"native icon load returned null" : error);
            } catch (...) {
                return fail(L"native icon loader raised an exception");
            }
            railClass.badge = static_cast<C3DAPI_TEXTURE*>(assets.front().nativeObject);
            ++result.nativeAssetsLoaded;
        }
        return false;
    });
    // Vehicle groups are derived from the surviving classes. Route and consist checks compare a vehicle's group and
    // its gauge, so every class of a group must share one $GAUGE: the first class fixes it, a later outlier is
    // rejected and its rail definitions drop through the missing-class path below.
    {
        const auto gaugeText = [](const float gauge) {
            std::wostringstream text;
            text << gauge;
            return text.str();
        };
        // A $SERVICE_GROUP names a group of vehicles that run on any gauge; it must not also be a running group, or
        // one name would be both gauge-bound and gauge-free.
        std::vector<std::wstring> runningGroups;
        for (const auto& railClass : mutableRegistry->railClasses_)
            runningGroups.insert(runningGroups.end(), railClass.vehicleGroups.begin(), railClass.vehicleGroups.end());
        std::erase_if(mutableRegistry->railClasses_, [&](RailClassDefinition& railClass) {
            for (const auto& service : railClass.serviceGroups) {
                if (std::find(runningGroups.begin(), runningGroups.end(), service) == runningGroups.end()) continue;
                Issue(result.issues, normalized.configRoot / L"rails/profiles/rail_classes.ini", 0,
                    railClass.internalName + L" -> $SERVICE_GROUP " + service + L" is also a $VEHICLE_GROUP; class rejected");
                return true;
            }
            return false;
        });
        std::vector<std::pair<std::wstring, std::wstring>> firstClassOfGroup;  // group, first class name
        std::erase_if(mutableRegistry->railClasses_, [&](RailClassDefinition& railClass) {
            // Validate every group before publishing any: a rejected class must not seed a new group.
            for (const auto& group : railClass.vehicleGroups) {
                const auto first = std::find_if(mutableRegistry->vehicleGroups_.begin(),
                    mutableRegistry->vehicleGroups_.end(), [&](const VehicleGroupDefinition& entry) {
                        return entry.name == group;
                    });
                if (first == mutableRegistry->vehicleGroups_.end() ||
                    std::abs(railClass.gaugeMeters - first->gaugeMeters) <= 0.001f) continue;
                const auto firstClass = std::find_if(firstClassOfGroup.begin(), firstClassOfGroup.end(),
                    [&](const auto& entry) { return entry.first == group; });
                Issue(result.issues, normalized.configRoot / L"rails/profiles/rail_classes.ini", 0,
                    railClass.internalName + L" -> $GAUGE " + gaugeText(railClass.gaugeMeters) + L" differs from " +
                    firstClass->second + L" (" + gaugeText(first->gaugeMeters) + L") in $VEHICLE_GROUP " + group +
                    L"; class rejected");
                return true;
            }
            for (const auto& group : railClass.vehicleGroups) {
                if (std::any_of(mutableRegistry->vehicleGroups_.begin(), mutableRegistry->vehicleGroups_.end(),
                        [&](const VehicleGroupDefinition& entry) { return entry.name == group; })) continue;
                mutableRegistry->vehicleGroups_.push_back({group, railClass.gaugeMeters, false});
                firstClassOfGroup.emplace_back(group, railClass.internalName);
            }
            return false;
        });
        // One service entry per distinct $SERVICE_GROUP of the surviving classes, after the running groups.
        for (const auto& railClass : mutableRegistry->railClasses_) {
            for (const auto& service : railClass.serviceGroups) {
                if (std::none_of(mutableRegistry->vehicleGroups_.begin(), mutableRegistry->vehicleGroups_.end(),
                        [&](const VehicleGroupDefinition& entry) { return entry.name == service; }))
                    mutableRegistry->vehicleGroups_.push_back({service, 0.0f, true});
            }
        }
        for (std::size_t index = 0; index < mutableRegistry->vehicleGroups_.size(); ++index)
            mutableRegistry->vehicleGroupsByName_.emplace(mutableRegistry->vehicleGroups_[index].name, index);
    }
    for (std::size_t index = 0; index < mutableRegistry->railClasses_.size(); ++index) {
        mutableRegistry->railClassesByName_.emplace(
            mutableRegistry->railClasses_[index].internalName, index);
    }
    // Every fixed identity a parsed definition declares stays reserved for automatic assignment, also when
    // the definition is rejected below (ReconcileIdentity).
    std::vector<InfrastructureIdentity> declaredIdentities;
    for (const auto& draft : drafts)
        if (DeclaresFixedIdentity(draft) && draft.nativeMainType && draft.nativeSubType)
            declaredIdentities.push_back({DefaultManagerAndMain(draft).first, *draft.nativeMainType, *draft.nativeSubType});
    // After the rail classes: conversions compare their $VEHICLE_GROUP.
    ValidateRailConversionDrafts(drafts,result.issues,mutableRegistry->railClasses_);
    LoadCatalogueRoadLines(*mutableRegistry->catalogueAssets_, mutableRegistry->roadLines_, result.issues);
    for (std::size_t index = 0; index < mutableRegistry->roadLines_.size(); ++index) {
        mutableRegistry->roadLinesByName_.emplace(
            mutableRegistry->roadLines_[index].internalName, index);
    }
    LoadRoadMarkings(normalized, nativeAssetLoader,
        mutableRegistry->roadMarkings_, result.issues, result.nativeAssetsLoaded);
    for (std::size_t index = 0; index < mutableRegistry->roadMarkings_.size(); ++index) {
        const auto& marking = mutableRegistry->roadMarkings_[index];
        mutableRegistry->roadMarkingsByNameAndRotation_.emplace(
            RoadMarkingKey(marking.semanticName, marking.rotationDegrees), index);
    }
    LoadToolAdditions(normalized, nativeAssetLoader,
        mutableRegistry->toolAdditions_, mutableRegistry->disabledToolNames_,
        result.issues, result.nativeAssetsLoaded);

    std::map<fs::path, Ledger> ledgers;
    // Reserve every declared native identity before custom allocation, including
    // aliases and native definitions whose optional assets later fail to load.
    for (auto& draft : drafts) {
        const auto path = LedgerPathFor(draft, normalized);
        if (!ledgers.contains(path)) {
            auto ledger = ReadLedger(path, result.issues);
            if (!ledger) {
                ledger.emplace();
                ledger->valid = false;
            }
            ledger->roadsFormat = draft.domain == InfrastructureDomain::RoadTunnels || draft.domain == InfrastructureDomain::Roads ||
                draft.domain == InfrastructureDomain::RoadBridges;
            const std::wstring token = ledger->roadsFormat ? L"ROAD_TYPE"
                : (draft.domain == InfrastructureDomain::Rails ||
                   draft.domain == InfrastructureDomain::RailBridges) ? L"RAIL_TYPE"
                : (draft.domain == InfrastructureDomain::Footpaths ||
                   draft.domain == InfrastructureDomain::FootBridges ||
                   draft.domain == InfrastructureDomain::FootTunnels) ? L"FOOTPATH_TYPE"
                : L"NETWORK_TYPE";
            if (!ledger->recordToken.empty() && ledger->recordToken != token) {
                Issue(result.issues, path, 0, L"identity-ledger record type does not match its infrastructure family");
                ledger->valid = false;
            }
            ledger->recordToken = token;
            ledgers.emplace(path, std::move(*ledger));
        }
        auto& ledger = ledgers.at(path);
        if (!ledger.valid || !draft.isNative || !draft.nativeMainType) continue;
        const InfrastructureIdentity identity{DefaultManagerAndMain(draft).first,
            *draft.nativeMainType, *draft.nativeSubType};
        const auto existing = std::find_if(ledger.records.begin(), ledger.records.end(),
            [&](const auto& row) { return row.first == draft.internalName; });
        if (existing != ledger.records.end()) {
            if (existing->second.manager != identity.manager ||
                existing->second.mainType != identity.mainType ||
                existing->second.subType != identity.subType) {
                Issue(result.issues, draft.file, 0,
                    L"native $MAINTYPE/$SUBTYPE conflict with the saved identity ledger; ledger left unchanged");
                if (draft.domain == InfrastructureDomain::Fences || IsRegistryOnlyDomain(draft.domain)) draft.identityRejected = true;
                else ledger.valid = false;
            }
        } else {
            const bool customCollision = std::any_of(ledger.records.begin(), ledger.records.end(),
                [&](const auto& row) {
                    return row.second.manager == identity.manager && row.second.mainType == identity.mainType &&
                        row.second.subType == identity.subType && (draft.domain == InfrastructureDomain::Fences || std::any_of(drafts.begin(), drafts.end(),
                            [&](const auto& other) { return !DeclaresFixedIdentity(other) &&
                                other.internalName == row.first; }));
                });
            if (customCollision) {
                Issue(result.issues, draft.file, 0, L"native identity conflicts with a saved identity; ledger left unchanged");
                if (draft.domain == InfrastructureDomain::Fences || IsRegistryOnlyDomain(draft.domain)) draft.identityRejected = true;
                else ledger.valid = false;
                continue;
            }
            ledger.records.emplace_back(draft.internalName, identity);
            ledger.additions.emplace_back(draft.internalName, identity);
            ++result.identitiesAdded;
        }
    }
    // Mod-native definitions (native folder, no $IS_NATIVE) add tool cards of their own, so unlike base-game
    // replacements they never alias another row, saved or new. They reserve after the $IS_NATIVE pass so a
    // base-game identity always wins, and a conflict rejects only that definition, never the family ledger.
    for (auto& draft : drafts) {
        if (draft.isNative || !DeclaresFixedIdentity(draft) || !draft.nativeMainType) continue;
        auto& ledger = ledgers.at(LedgerPathFor(draft, normalized));
        if (!ledger.valid) continue;
        const InfrastructureIdentity identity{DefaultManagerAndMain(draft).first,
            *draft.nativeMainType, *draft.nativeSubType};
        const auto reject = [&](const std::wstring& reason) {
            draft.identityRejected = true;
            Issue(result.issues, draft.file, 0, draft.internalName + L" -> native identity -> " + reason);
        };
        const auto existing = std::find_if(ledger.records.begin(), ledger.records.end(),
            [&](const auto& row) { return row.first == draft.internalName; });
        if (existing != ledger.records.end() && !(existing->second == identity)) {
            reject(L"declared $MAINTYPE/$SUBTYPE conflict with the saved identity; ledger unchanged");
            continue;
        }
        const auto taken = std::find_if(ledger.records.begin(), ledger.records.end(),
            [&](const auto& row) { return row.first != draft.internalName && row.second == identity; });
        if (taken != ledger.records.end()) {
            reject(L"declared identity is already used by " + taken->first + L"; ledger unchanged");
            continue;
        }
        if (existing == ledger.records.end()) {
            ledger.records.emplace_back(draft.internalName, identity);
            ledger.additions.emplace_back(draft.internalName, identity);
            ++result.identitiesAdded;
        }
    }
    // Reserve explicitly requested custom fence subtypes before any automatic
    // assignment, independently of definition filename/discovery order.
    for (auto& draft : drafts) {
        if (draft.domain != InfrastructureDomain::Fences || draft.isNative) continue;
        auto& ledger = ledgers.at(LedgerPathFor(draft, normalized));
        if (!ledger.valid) continue;
        const auto existing = std::find_if(ledger.records.begin(), ledger.records.end(),
            [&](const auto& row) { return row.first == draft.internalName; });
        const auto reject = [&](const std::wstring& reason) {
            draft.identityRejected = true;
            Issue(result.issues, draft.file, 0, draft.internalName + L" -> fence identity -> " + reason);
        };
        if (existing != ledger.records.end()) {
            if (existing->second.mainType != -1 && existing->second.mainType != 10) {
                reject(L"saved fence main type is unsupported; expected 10 or -1; ledger unchanged");
                continue;
            }
            if (existing->second.manager != 15 ||
                (draft.nativeMainType && existing->second.mainType != *draft.nativeMainType) ||
                (draft.nativeSubType && existing->second.subType != *draft.nativeSubType))
                reject(L"declared $MAINTYPE/$SUBTYPE conflict with the saved identity; ledger unchanged");
            continue;
        }
        if (!draft.nativeSubType) continue;
        const InfrastructureIdentity requested{15, draft.nativeMainType.value_or(10), *draft.nativeSubType};
        const auto collides = [&](const auto& rows) {
            return std::any_of(rows.begin(), rows.end(), [&](const auto& row) { return row.second == requested; });
        };
        if (collides(ledger.records) || collides(ledger.reservations)) {
            reject(L"requested identity " + std::to_wstring(requested.manager) + L":" +
                std::to_wstring(requested.mainType) + L":" + std::to_wstring(requested.subType) + L" is already in use");
        } else ledger.reservations.emplace_back(draft.internalName, requested);
    }
    for (std::size_t index = 0; index < drafts.size(); ++index) {
        DefinitionDraft& draft = drafts[index];
        if (draft.identityRejected) continue;

        // Rail-class profiles own gauge, width, curvature, grade and vehicle
        // admission. Rail definitions retain a stable pointer to that shared
        // immutable record instead of copying those values or storing only a
        // class-name string.
        if (draft.domain == InfrastructureDomain::Rails ||
            draft.domain == InfrastructureDomain::RailBridges) {
            const auto railClass = mutableRegistry->railClassesByName_.find(
                draft.railClassName);
            if (railClass == mutableRegistry->railClassesByName_.end()) {
                Issue(result.issues, draft.file, 0,
                    draft.internalName + L" -> rail class " + draft.railClassName +
                    L" -> definition not found");
                continue;
            }
            const RailClassDefinition* resolved =
                &mutableRegistry->railClasses_[railClass->second];
            // TODO: decide power-mode cost policy before authoring nonempty
            // catenary recipes; current class composition also covers NONE/INTEGRATED.
            draft.phases.insert(draft.phases.end(), resolved->catalogueConstruction.begin(),
                resolved->catalogueConstruction.end());
            bool missingPhase{};
            for (const auto& required : resolved->requiredPhases) {
                if (std::none_of(draft.phases.begin(), draft.phases.end(),
                        [&](const ConstructionPhase& phase) { return Upper(phase.phaseToken) == required; })) {
                    const auto* classDirective = First(draft.directives, L"RAIL_CLASS");
                    Issue(result.issues, draft.file, classDirective ? classDirective->line : 0,
                        draft.internalName + L" -> rail class " + resolved->internalName +
                        L" -> recipe missing required phase " + required);
                    missingPhase = true;
                }
            }
            // Reject before loading native assets/localization or allocating a
            // persistent identity. One bad recipe does not reject its peers.
            if (missingPhase) continue;
            if (!draft.domainData) {
                Issue(result.issues, draft.file, 0,
                    draft.internalName + L" -> rail domain data was not constructed");
                continue;
            }
            if (auto* rail = std::get_if<RailDefinitionData>(&*draft.domainData)) {
                rail->railClass = resolved;
            } else if (auto* bridge =
                std::get_if<RailBridgeDefinitionData>(&*draft.domainData)) {
                bridge->railClass = resolved;
                bridge->allowSplitAndMerge = resolved->allowSplitAndMerge;
                if (resolved->minBridgeHeight > 0.0f)
                    bridge->minHeight = resolved->minBridgeHeight;
            } else {
                Issue(result.issues, draft.file, 0,
                    draft.internalName + L" -> unexpected rail domain payload");
                continue;
            }
        }

        if (draft.phases.empty() && !First(draft.directives, L"INSTANT_CONSTRUCTION") &&
            draft.domain != InfrastructureDomain::IndustrialPipes) {
            Issue(result.issues, draft.file, 0,
                L"definition requires construction phases after catalogue composition or $INSTANT_CONSTRUCTION");
            continue;
        }
        std::vector<LoadedAsset> assets;
        if (!LoadAssets(draft, normalized, assets, result.issues)) continue;
        if (nativeAssetLoader && nativeAssetLoader->loadDefinition) {
            std::wstring nativeError;
            bool loaded = false;
            try {
                loaded = nativeAssetLoader->loadDefinition(nativeAssetLoader->context,
                    draft.internalName, assets, nativeError);
            } catch (...) {
                nativeError = L"asset callback raised an exception";
            }
            if (!loaded) {
                Issue(result.issues, draft.file, 0,
                    draft.internalName + L" -> native C3D assets -> " +
                    (nativeError.empty() ? L"loading failed" : nativeError));
                continue;
            }
        }
        result.nativeAssetsLoaded += static_cast<std::size_t>(std::count_if(
            assets.begin(), assets.end(), [](const LoadedAsset& asset) {
                return asset.createNativeObject && asset.nativeObject != nullptr;
            }));
        const bool requireNative = nativeAssetLoader && nativeAssetLoader->loadDefinition;
        if (!PrepareBlueprintBindings(draft, assets, requireNative, result.issues)) continue;
        InfrastructureIcon icon;
        if (!BindIcon(draft, assets, icon, requireNative, result.issues) ||
            !BindDomainAssets(draft, assets, requireNative, result.issues) ||
            !BindRoadLines(draft, *mutableRegistry, result.issues) ||
            !FinishDefinitionBinding(draft, assets, requireNative, result.issues)) {
            continue;
        }
        std::int32_t localizationId{};
        const auto* nativeLabel = First(draft.directives, L"NAME");
        const auto explicitLocalization = IsRegistryOnlyDomain(draft.domain) && !First(draft.directives,L"NAME_STR") && nativeLabel && nativeLabel->arguments.size()==1
            ? ParseInt(nativeLabel->arguments[0]) : std::nullopt;
        if (explicitLocalization) localizationId = *explicitLocalization;
        InfrastructureIcon collectionIcon;
        std::wstring collectionName;
        std::int32_t collectionLocalizationId{};
        if (const auto* label = First(draft.directives, L"COLLECTION_STR");
            label && !label->arguments.empty()) collectionName = label->arguments.front();
        if (const auto* image = First(draft.directives, L"COLLECTION_ICON");
            image && !image->arguments.empty() && !image->arguments.front().empty()) {
            if (!BindIcon(draft, assets, collectionIcon, requireNative, result.issues, L"COLLECTION_ICON")) continue;
        }
        if (!collectionName.empty() && nativeAssetLoader) {
            std::wstring error;
            if (!nativeAssetLoader->registerLocalization ||
                !nativeAssetLoader->registerLocalization(nativeAssetLoader->LocalizationContext(),
                    draft.internalName + L"/collection", collectionName, collectionLocalizationId, error)) {
                Issue(result.issues, draft.file, 0, draft.internalName + L" -> COLLECTION_STR -> native localization -> " + error);
                continue;
            }
        }
        if (nativeAssetLoader && !explicitLocalization) {
            if (!nativeAssetLoader->registerLocalization) {
                Issue(result.issues, draft.file, 0,
                    draft.internalName +
                    L" -> native localization registration callback is unavailable");
                continue;
            }
            std::wstring localizationError;
            if (!nativeAssetLoader->registerLocalization(nativeAssetLoader->LocalizationContext(),
                    draft.internalName, draft.displayName, localizationId,
                    localizationError)) {
                Issue(result.issues, draft.file, 0,
                    draft.internalName + L" -> native localization -> " +
                    (localizationError.empty() ? L"registration failed" :
                        localizationError));
                continue;
            }
        }
        StructureProperties structure;
        structure.pillarDistanceMeters = FloatValue(draft, L"PILLAR_DISTANCE");
        if (const auto* heat = std::get_if<HeatingDefinitionData>(&*draft.domainData))
            structure.pillarDistanceMeters = heat->pillarDistanceMeters;
        else if (const auto* electricity = std::get_if<ElectricityDefinitionData>(&*draft.domainData))
            structure.pillarDistanceMeters = electricity->pillarDistanceMeters;
        structure.pillarSpacingMeters = FloatValue(draft, L"PILLAR_SPACING");
        structure.pillarEndClearanceMeters = FloatValue(draft, L"PILLAR_END_CLEARANCE");
        structure.deckVerticalOffsetMeters = FloatValue(draft, L"DECK_VERTICAL_OFFSET");
        structure.meshWidthFactor = FloatValue(draft, L"MESH_WIDTH_FACTOR");
        structure.maximumEndHeightMeters = FloatValue(draft, L"MAX_END_HEIGHT").value_or(35.0f);
        structure.crossingHeightToleranceMeters = FloatValue(draft, L"CROSSING_HEIGHT_TOLERANCE").value_or(0.0f);
        structure.minHeight = FloatValue(draft, L"MIN_HEIGHT").value_or(0.0f);
        structure.overBuildingsAllowed = FloatValue(draft, L"OVER_BUILDINGS_ALLOWED").value_or(0.0f) != 0.0f;
        if (const auto* rail = std::get_if<RailBridgeDefinitionData>(&*draft.domainData); rail && rail->railClass) {
            if (!First(draft.directives, L"MIN_HEIGHT")) structure.minHeight = rail->railClass->minBridgeHeight;
            if (!First(draft.directives, L"OVER_BUILDINGS_ALLOWED")) structure.overBuildingsAllowed = rail->railClass->bridgeCanCrossBuildings;
        }
        if (structure.minHeight > structure.maximumEndHeightMeters) {
            Issue(result.issues, draft.file, 0, L"resolved minimum structure height exceeds maximum end height");
            continue;
        }
        // Invalid definitions never consume persistent identity. Reconcile
        // only after syntax, domain, and complete asset validation succeeded.
        const auto identity = ReconcileIdentity(draft, ledgers, normalized, result.issues,
            result.identitiesAdded, declaredIdentities);
        if (!identity) continue;

        InfrastructureDefinition definition;
        definition.structure = structure;
        definition.domain = draft.domain;
        definition.source = draft.source;
        definition.isNative = draft.isNative;
        definition.instantConstruction = First(draft.directives,L"INSTANT_CONSTRUCTION") != nullptr;
        definition.identity = *identity;
        definition.internalName = std::move(draft.internalName);
        definition.displayName = std::move(draft.displayName);
        definition.localizationId = localizationId;
        definition.icon = std::move(icon);
        definition.collectionName = std::move(collectionName);
        definition.collectionLocalizationId = collectionLocalizationId;
        definition.collectionIcon = std::move(collectionIcon);
        definition.category = std::move(draft.category);
        definition.subcategory = std::move(draft.subcategory);
        definition.researchId = std::move(draft.researchId);
        definition.requiredYear = draft.requiredYear;
        definition.disabled = draft.disabled;
        definition.placeable = draft.placeable;
        definition.definitionFile = std::move(draft.file);
        definition.definitionDirectory = std::move(draft.directory);
        definition.construction = std::move(draft.phases);
        definition.costBuildModify = draft.costBuildModify;
        definition.domainData = std::move(*draft.domainData);
        definition.directives = std::move(draft.authoredDirectives);
        definition.snapGroup = ResolveSnapGroup(definition);
        for (const auto& asset : assets) {
            if (asset.kind == AssetKind::Mesh && asset.nativeObject && asset.meshLocalBounds)
                mutableRegistry->meshBounds_.try_emplace(static_cast<C3D_MESH*>(asset.nativeObject), *asset.meshLocalBounds);
        }
        mutableRegistry->definitions_.push_back(std::move(definition));
    }

    std::sort(mutableRegistry->definitions_.begin(), mutableRegistry->definitions_.end(),
        [](const InfrastructureDefinition& left, const InfrastructureDefinition& right) {
            return std::tuple{left.identity.manager, left.identity.mainType,
                       left.identity.subType, left.internalName} <
                std::tuple{right.identity.manager, right.identity.mainType,
                    right.identity.subType, right.internalName};
        });
    for (std::size_t index = 0; index < mutableRegistry->definitions_.size(); ++index) {
        const auto& definition = mutableRegistry->definitions_[index];
        mutableRegistry->byName_.emplace(definition.internalName, index);
        // Native aliases intentionally share exact identities. The first
        // ledger-ordered definition is the canonical identity lookup; all
        // aliases remain available by internal name.
        mutableRegistry->byIdentity_.try_emplace(IdentityKey(definition.identity), index);
        if (definition.disabled) ++result.disabled;
    }
    result.accepted = mutableRegistry->definitions_.size();
    // FIX_ROUND_2.md C9.5: Rejections of the road-family definition roots (a rejected definition file makes its type
    // "missing" for the load step, which must not turn such pieces into mud because of a config typo).
    for (const auto& issue : result.issues) {
        if (issue.severity == RegistryIssueSeverity::Debug) continue;
        // Successful substitutions also warn, but do not make a definition missing.
        // Failed fallback warnings must retain the same saved-road protection as errors.
        if (issue.severity == RegistryIssueSeverity::Warning &&
            std::any_of(mutableRegistry->definitions_.begin(), mutableRegistry->definitions_.end(),
                [&](const auto& definition) { return definition.definitionFile == issue.file; })) continue;
        const fs::path relative = issue.file.lexically_relative(normalized.configRoot);
        if (relative.empty() || relative.is_absolute() || *relative.begin() == fs::path(L"..")) continue;
        const auto domain = DomainFromRelative(relative);
        if (!domain) continue;
        switch (*domain) {
        case InfrastructureDomain::Roads:
        case InfrastructureDomain::RoadBridges:
        case InfrastructureDomain::RoadTunnels:
        case InfrastructureDomain::Footpaths:
        case InfrastructureDomain::FootBridges:
        case InfrastructureDomain::FootTunnels:
            ++mutableRegistry->roadFamilyRejects_;
            break;
        default:
            break;
        }
    }

    if (writeIdentityLedgers && result.identitiesAdded != 0) {
        result.stateWritten = WriteLedgers(ledgers, result.issues);
        if (!result.stateWritten) return result;
    }
    result.registry = std::const_pointer_cast<const InfrastructureRegistry>(mutableRegistry);
    return result;
}

std::wstring_view DomainName(const InfrastructureDomain domain) noexcept {
    switch (domain) {
    case InfrastructureDomain::Roads: return L"roads";
    case InfrastructureDomain::RoadBridges: return L"road bridges";
    case InfrastructureDomain::Rails: return L"rails";
    case InfrastructureDomain::RailBridges: return L"rail bridges";
    case InfrastructureDomain::Footpaths: return L"footpaths";
    case InfrastructureDomain::Electricity: return L"electricity";
    case InfrastructureDomain::WaterSewage: return L"water/sewage";
    case InfrastructureDomain::Heating: return L"heating";
    case InfrastructureDomain::Fences: return L"fences";
    case InfrastructureDomain::FootBridges: return L"foot bridges";
    case InfrastructureDomain::RoadTunnels: return L"road tunnels";
    case InfrastructureDomain::FootTunnels: return L"foot tunnels";
    case InfrastructureDomain::FactoryConnections: return L"factory connections";
    case InfrastructureDomain::Conveyors: return L"conveyors";
    case InfrastructureDomain::IndustrialPipes: return L"industrial pipes";
    case InfrastructureDomain::Cableways: return L"cableways";
    case InfrastructureDomain::Airports: return L"airports";
    }
    return L"unknown";
}

}  // namespace wo_infrastructure::registry

// Local offline entry points share these private parser/binding internals.
#include "registry/offline_preview.inl"
#include "registry/offline_validation.inl"
