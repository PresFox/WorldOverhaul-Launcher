// The tree-type composer. Contract and native facts: tree_types_composer.h.

#include "tree_types_composer.h"

#include "asset_paths.h"
#include "json.h"

#include <algorithm>
#include <charconv>
#include <cmath>
#include <initializer_list>
#include <system_error>
#include <utility>

namespace world_overhaul::core::assets::tree_types {
namespace {
using json::Json;

// Numeric severity is part of this reader's callback contract, not a Loader API dependency.
constexpr int LogFailure = 2;

constexpr std::string_view ByteOrderMark = "\xEF\xBB\xBF";
constexpr std::string_view EndText = "$END\n";
constexpr std::string_view SourceText = "vfx/core/trees/trees.json";

// The members a tree needs. Any other member is ignored: trees.json also
// carries data for the launcher, the registry and Infrastructure (Martijn,
// 2026-10-29).
constexpr std::string_view TreeMembers[] = {"id", "internal_name", "location", "model", "material", "seasons",
    "scale", "color", "billboard_distance", "clip_offset_high", "clip_offset_billboard", "clip_offset_shot_diff",
    "clip_offset_shot_bump", "optimization_clip_x", "optimization_clip_y", "billboard_variations",
    "color_variation", "wind_factor"};

// One tree as read, before its files are checked.
struct Tree final {
    std::int64_t id{};
    std::string name;
    bool local{};
    bool seasons{};
    std::string model, material, fall, winter;  // as written
    double scale[2]{}, color[2]{}, distance{}, clipHigh{}, clipBillboard{}, shotDiff{}, shotBump{};
    double optimizationX{}, optimizationY{}, colorVariation[3]{}, wind{};
    std::int64_t variations{};
};

struct State final {
    std::string_view localFolder;
    ExistsFn exists;
    void* existsContext;
    LogFn log;
    std::vector<std::int64_t> ids;     // the accepted trees'
    std::vector<std::string> names;    // the accepted trees'
    std::vector<std::string> models;   // the accepted trees' MODEL engine paths
    Composition result;
};

[[nodiscard]] char Lower(const char character) noexcept {
    return character >= 'A' && character <= 'Z' ? static_cast<char>(character - 'A' + 'a') : character;
}

// ASCII without case.
[[nodiscard]] bool SameWord(const std::string_view left, const std::string_view right) noexcept {
    if (left.size() != right.size()) return false;
    for (std::size_t index = 0; index < left.size(); ++index) {
        if (Lower(left[index]) != Lower(right[index])) return false;
    }
    return true;
}

[[nodiscard]] bool EndsWithoutCase(const std::string_view text, const std::string_view end) noexcept {
    return text.size() >= end.size() && SameWord(text.substr(text.size() - end.size()), end);
}

[[nodiscard]] bool HoldsWithoutCase(const std::vector<std::string>& values, const std::string_view value) noexcept {
    return std::any_of(values.begin(), values.end(), [value](const std::string& held) { return SameWord(held, value); });
}

[[nodiscard]] std::wstring Widen(const std::string_view text) {
    std::wstring wide;
    wide.reserve(text.size());
    for (const char character : text) wide.push_back(static_cast<wchar_t>(static_cast<unsigned char>(character)));
    return wide;
}

void Log(const State& state, const int severity, const std::string& text) {
    if (!state.log) return;
    const std::wstring message = L"Core tree types: " + Widen(SourceText) + L" " + Widen(text) + L".";
    state.log(severity, message.c_str());
}

[[nodiscard]] bool Number(const Json* const value, double& out) noexcept {
    if (!value || !value->IsNumber()) return false;
    out = value->AsReal();
    return std::isfinite(out);
}

[[nodiscard]] bool Numbers(const Json* const value, double* const out, const std::size_t count) noexcept {
    if (!value || !value->IsArray() || value->Items().size() != count) return false;
    for (std::size_t index = 0; index < count; ++index)
        if (!Number(&value->Items()[index], out[index])) return false;
    return true;
}

[[nodiscard]] const std::string* Text(const Json* const value) noexcept {
    return value && value->IsText() ? &value->AsText() : nullptr;
}

// The members of one tree; false with reason (the tree's name is set as soon
// as it is read, for the log line).
[[nodiscard]] bool ReadTree(const Json& item, Tree& tree, std::string& reason) {
    if (!item.IsObject()) {
        reason = "is no object";
        return false;
    }
    if (const std::string* name = Text(item.Find("internal_name"))) tree.name = *name;
    for (const std::string_view member : TreeMembers) {
        if (!item.Find(member)) {
            reason = "lacks its \"" + std::string(member) + "\" member";
            return false;
        }
    }
    const Json& id = *item.Find("id");
    if (!id.IsInteger() || id.AsInteger() < 0 || id.AsInteger() > MaxId) {
        reason = "has an id that is no integer 0..999999";
        return false;
    }
    tree.id = id.AsInteger();
    if (!Text(item.Find("internal_name"))) {
        reason = "has an internal_name that is no string";
        return false;
    }
    const std::string* location = Text(item.Find("location"));
    if (!location || (!SameWord(*location, "native") && !SameWord(*location, "local"))) {
        reason = "has a location other than \"native\" or \"local\"";
        return false;
    }
    tree.local = SameWord(*location, "local");
    const std::string* model = Text(item.Find("model"));
    const std::string* material = Text(item.Find("material"));
    if (!model || !material) {
        reason = "has a model or material that is no string";
        return false;
    }
    tree.model = *model;
    tree.material = *material;
    const Json& seasons = *item.Find("seasons");
    const Json* const seasonsFlag = seasons.Find("seasons");
    if (!seasons.IsObject() || !seasonsFlag || !seasonsFlag->IsBool()) {
        reason = "has a seasons member that is no object with a boolean \"seasons\"";
        return false;
    }
    tree.seasons = seasonsFlag->AsBool();
    if (tree.seasons) {
        const std::string* fall = Text(seasons.Find("material_fall"));
        const std::string* winter = Text(seasons.Find("material_winter"));
        if (!fall || !winter) {
            reason = "has seasons but no material_fall or material_winter string";
            return false;
        }
        tree.fall = *fall;
        tree.winter = *winter;
    }
    if (!Numbers(item.Find("scale"), tree.scale, 2) || !Numbers(item.Find("color"), tree.color, 2) ||
        !Numbers(item.Find("color_variation"), tree.colorVariation, 3)) {
        reason = "needs scale and color as 2 finite numbers and color_variation as 3";
        return false;
    }
    if (!Number(item.Find("billboard_distance"), tree.distance) ||
        !Number(item.Find("clip_offset_high"), tree.clipHigh) ||
        !Number(item.Find("clip_offset_billboard"), tree.clipBillboard) ||
        !Number(item.Find("clip_offset_shot_diff"), tree.shotDiff) ||
        !Number(item.Find("clip_offset_shot_bump"), tree.shotBump) ||
        !Number(item.Find("optimization_clip_x"), tree.optimizationX) ||
        !Number(item.Find("optimization_clip_y"), tree.optimizationY) ||
        !Number(item.Find("wind_factor"), tree.wind)) {
        reason = "has a value that is no finite number";
        return false;
    }
    const Json& variations = *item.Find("billboard_variations");
    if (!variations.IsInteger() || variations.AsInteger() < 1 ||
        variations.AsInteger() > static_cast<std::int64_t>(MaxBillboardVariations)) {
        reason = "has billboard_variations that is no integer 1..5";
        return false;
    }
    tree.variations = variations.AsInteger();
    return true;
}

// The folder of a local tree, relative to media_soviet.
[[nodiscard]] std::string LocalFolder(const State& state, const Tree& tree) {
    return std::string(state.localFolder) + "/" + tree.name + "_" + std::to_string(tree.id);
}

// The engine path of a model or material value: native as written (in its
// canonical spelling), local a bare file name in the tree's folder. The file
// must exist and be of `type`.
[[nodiscard]] bool EnginePath(const State& state, const Tree& tree, const std::string_view member,
    const std::string& value, const AssetFileType type, std::string& path, std::string& reason) {
    const std::string label(member);
    const char* why = nullptr;
    if (tree.local && !ValidAssetFileName(value, &why)) {
        reason = "has a " + label + " '" + value + "' that is no bare file name (" + (why ? why : "refused") + ")";
        return false;
    }
    if (FileTypeOf(value) != type) {
        reason = "has a " + label + " '" + value + "' that is no " + (type == AssetFileType::Mesh ? ".nmf" : ".mtl") +
            " file";
        return false;
    }
    const std::string input = tree.local ? LocalFolder(state, tree) + "/" + value : value;
    if (!CanonicalEnginePath(input, path, &why)) {
        reason = "has a " + label + " path '" + input + "' the engine cannot take (" + (why ? why : "refused") + ")";
        return false;
    }
    if (!tree.local && path != input) {
        reason = "has a " + label + " '" + value + "' that must be written '" + path +
            "' (relative to media_soviet, '/' separators, no ./ or //, .. only at its start)";
        return false;
    }
    if (!state.exists || !state.exists(state.existsContext, path)) {
        reason = "has a " + label + " file '" + path + "' that does not exist under media_soviet";
        return false;
    }
    return true;
}

// Numbers as the game's own file writes them ("%f").
void AppendNumber(std::string& out, const double value) {
    char buffer[64]{};
    const std::to_chars_result written = std::to_chars(buffer, buffer + sizeof buffer, value, std::chars_format::fixed, 6);
    out.append(buffer, static_cast<std::size_t>(written.ptr - buffer));
}

void AppendLine(std::string& out, const std::string_view label, std::initializer_list<double> values) {
    out.append(" ").append(label);
    for (const double value : values) {
        out.push_back(' ');
        AppendNumber(out, value);
    }
    out.push_back('\n');
}

void AppendPath(std::string& out, const std::string_view label, const std::string& path) {
    out.append(" ").append(label).append(" ").append(path).push_back('\n');
}

// One tree: read, checked against the accepted ones, its files resolved, and
// appended in the engine's format. False with reason.
[[nodiscard]] bool AddTree(State& state, const Json& item, std::string& name, std::string& reason) {
    Tree tree;
    const bool read = ReadTree(item, tree, reason);
    name = tree.name;
    if (!read) return false;
    if (state.names.size() >= MaxTypes) {
        reason = "is one tree type too many (256 at most)";
        return false;
    }
    if (std::find(state.ids.begin(), state.ids.end(), tree.id) != state.ids.end()) {
        reason = "has the id " + std::to_string(tree.id) + " of an earlier tree";
        return false;
    }
    const char* why = nullptr;
    if (tree.name.empty() || tree.name.size() > MaxNameBytes) {
        reason = "has an internal_name that is not 1..31 bytes long";
        return false;
    }
    for (const char character : tree.name) {
        const auto byte = static_cast<unsigned char>(character);
        if (byte <= 0x20 || byte == 0x7F) {
            reason = "has an internal_name with a space or a control byte";
            return false;
        }
    }
    // The engine names the type's billboards "<name>_diffuse<n>.dds" in the
    // composed file's folder (18005B3E0.c:238-249): the name is a file name
    // there, and the folder ignores case.
    if (!ValidBareFileName(tree.name, &why)) {
        reason = std::string("has an internal_name that cannot be a file name (") + (why ? why : "refused") + ")";
        return false;
    }
    if (HoldsWithoutCase(state.names, tree.name)) {
        reason = "has the internal_name of an earlier tree (case aside)";
        return false;
    }
    std::string model, material, fall, winter;
    if (!EnginePath(state, tree, "model", tree.model, AssetFileType::Mesh, model, reason) ||
        !EnginePath(state, tree, "material", tree.material, AssetFileType::Material, material, reason) ||
        (tree.seasons &&
            (!EnginePath(state, tree, "material_fall", tree.fall, AssetFileType::Material, fall, reason) ||
                !EnginePath(state, tree, "material_winter", tree.winter, AssetFileType::Material, winter, reason))))
        return false;
    if (HoldsWithoutCase(state.models, model)) {
        reason = "has the model of an earlier tree (one model per type)";
        return false;
    }

    std::string& out = state.result.text;
    out.append(tree.seasons ? "$TYPE_SEASONS " : "$TYPE ").append(tree.name).push_back('\n');
    AppendLine(out, "SCALE", {tree.scale[0], tree.scale[1]});
    AppendLine(out, "COLOR", {tree.color[0], tree.color[1]});
    AppendLine(out, "BILLBOARDDISTANCE", {tree.distance});
    AppendPath(out, "MODEL", model);
    AppendPath(out, "MATERIAL", material);
    if (tree.seasons) {
        AppendPath(out, "MATERIAL_FALL", fall);
        AppendPath(out, "MATERIAL_WINTER", winter);
    }
    AppendLine(out, "CLIPOFFSETHIGH", {tree.clipHigh});
    AppendLine(out, "CLIPOFFSETBILLBOARD", {tree.clipBillboard});
    AppendLine(out, "CLIPOFFSETSHOTDIFF", {tree.shotDiff});
    AppendLine(out, "CLIPOFFSETSHOTBUMP", {tree.shotBump});
    AppendLine(out, "OPTIMIZATIONCLIPX", {tree.optimizationX});
    AppendLine(out, "OPTIMIZATIONCLIPY", {tree.optimizationY});
    out.append(" BILLBOARDVARIATIONS ").append(std::to_string(tree.variations)).push_back('\n');
    AppendLine(out, "COLORVARATION", {tree.colorVariation[0], tree.colorVariation[1], tree.colorVariation[2]});
    AppendLine(out, "WINDFACTOR", {tree.wind});
    out.push_back('\n');

    state.ids.push_back(tree.id);
    state.names.push_back(tree.name);
    state.models.push_back(model);
    state.result.billboards.push_back({tree.name, tree.local ? LocalFolder(state, tree) : GameTreesFolder});
    return true;
}

void ComposeInto(State& state, std::string_view text) {
    if (text.substr(0, ByteOrderMark.size()) == ByteOrderMark) text.remove_prefix(ByteOrderMark.size());
    Json file;
    std::string error;
    if (!json::ParseJson(text, file, error)) {
        Log(state, LogFailure, "is no valid JSON (" + error + ")");
        return;
    }
    if (!file.IsObject()) {
        Log(state, LogFailure, "is no JSON object");
        return;
    }
    const Json* const trees = file.Find("trees");
    if (!trees || !trees->IsArray()) {
        Log(state, LogFailure, "has no \"trees\" array");
        return;
    }
    std::size_t position = 0;
    for (const Json& item : trees->Items()) {
        ++position;
        std::string name, reason;
        if (AddTree(state, item, name, reason)) {
            ++state.result.accepted;
            continue;
        }
        ++state.result.rejected;
        Log(state, LogFailure,
            "tree " + std::to_string(position) + (name.empty() ? std::string() : " ('" + name + "')") + " " + reason +
                "; the tree type is skipped");
    }
    state.result.text.append(EndText);
    state.result.usable = state.result.accepted > 0;
    if (!state.result.usable) Log(state, LogFailure, "declares no usable tree type");
}

}  // namespace

Composition Compose(const std::string_view jsonText, const std::string_view localFolder, const ExistsFn exists,
    void* const existsContext, const LogFn log) noexcept {
    try {
        State state{localFolder, exists, existsContext, log};
        ComposeInto(state, jsonText);
        if (!state.result.usable) return Composition{};
        return std::move(state.result);
    } catch (...) {
        if (log) log(LogFailure, L"Core tree types: composing vfx/core/trees/trees.json failed unexpectedly.");
        return Composition{};
    }
}

std::string_view BillboardOwner(const std::string_view fileName) noexcept {
    constexpr std::string_view Extension = ".dds";
    if (!EndsWithoutCase(fileName, Extension)) return {};
    std::string_view stem = fileName.substr(0, fileName.size() - Extension.size());
    for (const std::string_view season : {std::string_view("_fall"), std::string_view("_winter")}) {
        if (EndsWithoutCase(stem, season)) {
            stem.remove_suffix(season.size());
            break;
        }
    }
    while (!stem.empty() && stem.back() >= '0' && stem.back() <= '9') stem.remove_suffix(1);
    for (const std::string_view kind : {std::string_view("_diffuse"), std::string_view("_alpha"),
             std::string_view("_bump"), std::string_view("_light"), std::string_view("_top")}) {
        if (EndsWithoutCase(stem, kind)) {
            stem.remove_suffix(kind.size());
            return stem;
        }
    }
    return {};
}

}  // namespace world_overhaul::core::assets::tree_types
