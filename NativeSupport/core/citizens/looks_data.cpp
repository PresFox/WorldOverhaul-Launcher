// Citizen looks data (looks_data.h): the parser of citizens.json and the tree
// walks of a pick.

#include "looks_data.h"

#include "../json.h"

#include <cmath>
#include <initializer_list>
#include <limits>

namespace world_overhaul::core::citizens::looks {
namespace {

using json::Json;

constexpr std::size_t MaxPathBytes = 200;
// Nodes deeper than this are refused (a tree has one level per Level).
constexpr std::size_t MaxNodeDepth = 16;
constexpr std::size_t MaxPurposeNameBytes = 64;

char Lower(const char character) noexcept {
    return character >= 'A' && character <= 'Z' ? static_cast<char>(character - 'A' + 'a') : character;
}

bool SameAscii(const std::string_view a, const std::string_view b) noexcept {
    if (a.size() != b.size()) return false;
    for (std::size_t index = 0; index < a.size(); ++index)
        if (Lower(a[index]) != Lower(b[index])) return false;
    return true;
}

bool EndsWithAscii(const std::string_view text, const std::string_view suffix) noexcept {
    return text.size() >= suffix.size() && SameAscii(text.substr(text.size() - suffix.size()), suffix);
}

struct Context final {
    const ParseHooks& hooks;
    Data& data;
    std::wstring scratch;

    void Log(const int severity, const std::string_view where, const std::string_view reason) {
        if (!hooks.log) return;
        scratch.assign(L"citizen looks: ");
        for (const char character : where) scratch.push_back(static_cast<unsigned char>(character) < 0x80 ? character : L'?');
        scratch.append(L": ");
        for (const char character : reason) scratch.push_back(static_cast<unsigned char>(character) < 0x80 ? character : L'?');
        hooks.log(severity, scratch.c_str());
    }

    void Reject(const std::string_view where, const std::string_view reason) {
        ++data.rejected;
        Log(2, where, reason);
    }

    bool Running(const std::string& component) const noexcept {
        return component.empty() || !hooks.running || hooks.running(hooks.runningContext, component);
    }
};

const char* PathProblem(const std::string_view path) noexcept {
    if (path.empty()) return "a file path is empty";
    if (path.size() > MaxPathBytes) return "a file path is longer than 200 bytes";
    if (path.front() == '/' || path.front() == '\\') return "a file path starts with a separator";
    std::size_t segmentStart = 0;
    for (std::size_t index = 0; index <= path.size(); ++index) {
        const bool end = index == path.size();
        const char character = end ? '/' : path[index];
        if (!end) {
            const auto byte = static_cast<unsigned char>(character);
            if (byte < 0x20 || byte > 0x7E) return "a file path is not plain printable ASCII";
            if (character == ':') return "a file path names a drive";
        }
        if (character == '/' || character == '\\') {
            const std::string_view segment = path.substr(segmentStart, index - segmentStart);
            if (segment.empty()) return "a file path has an empty segment";
            if (segment == "." || segment == "..") return "a file path has a . or .. segment";
            segmentStart = index + 1;
        }
    }
    return nullptr;
}

std::string Normalized(const std::string_view path) {
    std::string out(path);
    for (char& character : out)
        if (character == '\\') character = '/';
    return out;
}

// The location and folder an object gives its files ("location", "folder").
bool ReadLocation(const Json& object, FileRef& base, const char*& reason) {
    base = FileRef{};
    if (const Json* location = object.Find("location")) {
        if (!location->IsText()) {
            reason = "location is not text";
            return false;
        }
        const std::string& text = location->AsText();
        if (SameAscii(text, "native")) base.location = Location::Native;
        else if (SameAscii(text, "local")) base.location = Location::Local;
        else if (SameAscii(text, "folder")) base.location = Location::Folder;
        else {
            reason = "location is not native, local or folder";
            return false;
        }
    }
    if (base.location == Location::Folder) {
        const Json* folder = object.Find("folder");
        if (!folder || !folder->IsText()) {
            reason = "location folder without a folder text";
            return false;
        }
        if (const char* problem = PathProblem(folder->AsText())) {
            reason = problem;
            return false;
        }
        base.folder = Normalized(folder->AsText());
    }
    return true;
}

bool MakeFile(const FileRef& base, const Json& value, const std::string_view extension, FileRef& file,
    const char*& reason) {
    if (!value.IsText()) {
        reason = "a file is not text";
        return false;
    }
    if (const char* problem = PathProblem(value.AsText())) {
        reason = problem;
        return false;
    }
    // A material is an .mtl, or a .dds Core composes into one (core.assets).
    const bool fits = extension == ".mtl"
        ? EndsWithAscii(value.AsText(), ".mtl") || EndsWithAscii(value.AsText(), ".dds")
        : EndsWithAscii(value.AsText(), extension);
    if (!fits) {
        reason = extension == ".nmf" ? "a mesh is not an .nmf file"
                 : extension == ".naf" ? "a clip is not a .naf file"
                                       : "a material is not an .mtl or .dds file";
        return false;
    }
    file = base;
    file.path = Normalized(value.AsText());
    return true;
}

// A clip in the object's own "clip" member, with its "location" and "folder".
// No member: true with the clip left empty.
bool ReadClip(const Json& object, FileRef& clip, const char*& reason) {
    clip = FileRef{};
    const Json* value = object.Find("clip");
    if (!value) return true;
    FileRef base;
    return ReadLocation(object, base, reason) && MakeFile(base, *value, ".naf", clip, reason);
}

std::string Component(const Json& object) {
    const Json* component = object.Find("component");
    return component && component->IsText() ? component->AsText() : std::string();
}

std::string Where(const std::string_view kind, const std::size_t index) {
    return std::string(kind) + " " + std::to_string(index);
}

void ParseModels(Context& context, const Json& file) {
    const Json* models = file.Find("models");
    if (!models) return;
    if (!models->IsArray()) {
        context.Reject("models", "not an array");
        return;
    }
    for (std::size_t index = 0; index < models->Items().size(); ++index) {
        const Json& item = models->Items()[index];
        const std::string where = Where("model", index);
        if (!item.IsObject()) {
            context.Reject(where, "not an object");
            continue;
        }
        Model model;
        model.component = Component(item);
        if (!context.Running(model.component)) continue;
        const Json* id = item.Find("id");
        if (!id || !id->IsText() || id->AsText().empty()) {
            context.Reject(where, "no id");
            continue;
        }
        model.id = id->AsText();
        if (FindModel(context.data, model.id) != NoNode) {
            context.Reject(where + " " + model.id, "a model of that id came earlier");
            continue;
        }
        FileRef base;
        const char* reason = nullptr;
        const Json* mesh = item.Find("mesh");
        if (!ReadLocation(item, base, reason) || !mesh || !MakeFile(base, *mesh, ".nmf", model.mesh, reason)) {
            context.Reject(where + " " + model.id, reason ? reason : "no mesh");
            continue;
        }
        bool good = true;
        if (const Json* clips = item.Find("clips")) {
            if (!clips->IsObject()) {
                good = false;
                reason = "clips is not an object";
            }
            for (std::size_t clip = 0; good && clip < clips->Items().size(); ++clip) {
                FileRef clipFile;
                if (!MakeFile(base, clips->Items()[clip], ".naf", clipFile, reason)) good = false;
                else model.clips.emplace_back(clips->Names()[clip], std::move(clipFile));
            }
        }
        if (good) {
            if (const Json* share = item.Find("shareClips")) {
                if (!share->IsText() || share->AsText().empty()) {
                    good = false;
                    reason = "shareClips is not a model id";
                } else if (!model.clips.empty()) {
                    good = false;
                    reason = "a model has clips of its own and shareClips";
                } else {
                    model.shareClips = share->AsText();
                }
            }
        }
        if (!good) {
            context.Reject(where + " " + model.id, reason);
            continue;
        }
        context.data.models.push_back(std::move(model));
    }
    // shareClips names a model with clips of its own (one step, no chains).
    // Decide for every model first: the check reads the whole list.
    std::vector<bool> keep(context.data.models.size(), true);
    for (std::size_t index = 0; index < context.data.models.size(); ++index) {
        const Model& model = context.data.models[index];
        if (model.shareClips.empty()) continue;
        const std::uint32_t source = FindModel(context.data, model.shareClips);
        if (source == NoNode || context.data.models[source].clips.empty()) {
            context.Reject("model " + model.id, "shareClips names no model with clips of its own");
            keep[index] = false;
        }
    }
    std::vector<Model> kept;
    for (std::size_t index = 0; index < context.data.models.size(); ++index)
        if (keep[index]) kept.push_back(std::move(context.data.models[index]));
    context.data.models = std::move(kept);
    // Resolve each model's clip owner once, now that the list is final.
    for (std::size_t index = 0; index < context.data.models.size(); ++index) {
        Model& model = context.data.models[index];
        model.clipOwner = model.shareClips.empty() ? static_cast<std::uint32_t>(index)
                                                   : FindModel(context.data, model.shareClips);
    }
}

void ReadOutfits(Context& context, const Json& value, const std::string& where, const bool purposeTree,
    std::vector<Outfit>& outfits) {
    if (!value.IsArray()) {
        context.Reject(where, "looks is not an array");
        return;
    }
    for (std::size_t index = 0; index < value.Items().size(); ++index) {
        const Json& item = value.Items()[index];
        const std::string here = where + " look " + std::to_string(index);
        if (!item.IsObject()) {
            context.Reject(here, "not an object");
            continue;
        }
        Outfit outfit;
        const Json* model = item.Find("model");
        if (!model || !model->IsText() || (outfit.model = FindModel(context.data, model->AsText())) == NoNode) {
            context.Reject(here, "model names no accepted model");
            continue;
        }
        const char* reason = nullptr;
        FileRef base;
        const Json* materials = item.Find("materials");
        bool good = ReadLocation(item, base, reason);
        if (good && materials && materials->IsText() && SameAscii(materials->AsText(), "day")) {
            outfit.dayMaterials = purposeTree;
            if (!purposeTree) {
                good = false;
                reason = "materials \"day\" is only for purpose trees";
            }
        } else if (good && materials && materials->IsArray() && !materials->Items().empty()) {
            for (const Json& material : materials->Items()) {
                FileRef file;
                if (!MakeFile(base, material, ".mtl", file, reason)) {
                    good = false;
                    break;
                }
                outfit.materials.push_back(std::move(file));
            }
        } else if (good) {
            good = false;
            reason = "materials is neither a non-empty array nor \"day\"";
        }
        if (good) {
            if (const Json* weight = item.Find("weight")) {
                if (!weight->IsNumber() || !std::isfinite(weight->AsReal()) || weight->AsReal() <= 0.0) {
                    good = false;
                    reason = "weight is not a number above 0";
                } else {
                    outfit.weight = weight->AsReal();
                }
            }
        }
        if (!good) {
            context.Reject(here, reason);
            continue;
        }
        outfits.push_back(std::move(outfit));
    }
}

std::uint32_t ParseNode(Context& context, const Json& value, const std::string& where, std::size_t depth,
    bool purposeTree);

void ParseKeyed(Context& context, const Json& node, const char* member, const std::string& where,
    const std::size_t depth, const bool purposeTree, const std::initializer_list<const char*> keys,
    std::uint32_t* slots) {
    const Json* branches = node.Find(member);
    if (!branches) return;
    if (!branches->IsObject()) {
        context.Reject(where + " " + member, "not an object");
        return;
    }
    for (std::size_t index = 0; index < branches->Items().size(); ++index) {
        const std::string& key = branches->Names()[index];
        const std::string here = where + " " + member + " " + key;
        std::size_t slot = 0;
        bool found = false;
        for (const char* candidate : keys) {
            if (SameAscii(key, candidate)) {
                found = true;
                break;
            }
            ++slot;
        }
        // "SUMMER" stands for the two seasons that are not winter.
        const bool summer = !found && std::string_view(member) == "season" && SameAscii(key, "SUMMER");
        if (!found && !summer) {
            context.Reject(here, "an unknown branch name");
            continue;
        }
        const std::uint32_t child = ParseNode(context, branches->Items()[index], here, depth + 1, purposeTree);
        if (child == NoNode) continue;
        if (summer) {
            if (slots[0] == NoNode) slots[0] = child;
            if (slots[1] == NoNode) slots[1] = child;
        } else {
            slots[slot] = child;
        }
    }
}

void ParseRanges(Context& context, const Json& node, const char* member, const std::string& where,
    const std::size_t depth, const bool purposeTree, std::vector<Range>& ranges) {
    const Json* branches = node.Find(member);
    if (!branches) return;
    if (!branches->IsArray()) {
        context.Reject(where + " " + member, "not an array");
        return;
    }
    for (std::size_t index = 0; index < branches->Items().size(); ++index) {
        const Json& item = branches->Items()[index];
        const std::string here = where + " " + member + " " + std::to_string(index);
        if (!item.IsObject()) {
            context.Reject(here, "not an object");
            continue;
        }
        Range range{-std::numeric_limits<float>::infinity(), std::numeric_limits<float>::infinity(), NoNode};
        const Json* min = item.Find("min");
        const Json* max = item.Find("max");
        if ((min && (!min->IsNumber() || !std::isfinite(min->AsReal()))) ||
            (max && (!max->IsNumber() || !std::isfinite(max->AsReal())))) {
            context.Reject(here, "min or max is not a finite number");
            continue;
        }
        if (min) range.min = static_cast<float>(min->AsReal());
        if (max) range.max = static_cast<float>(max->AsReal());
        if (!(range.min < range.max)) {
            context.Reject(here, "min is not below max");
            continue;
        }
        range.node = ParseNode(context, item, here, depth + 1, purposeTree);
        if (range.node != NoNode) ranges.push_back(range);
    }
}

std::uint32_t ParseNode(Context& context, const Json& value, const std::string& where, const std::size_t depth,
    const bool purposeTree) {
    if (!value.IsObject()) {
        context.Reject(where, "a node is not an object");
        return NoNode;
    }
    if (depth > MaxNodeDepth) {
        context.Reject(where, "the tree is deeper than 16 nodes");
        return NoNode;
    }
    const auto index = static_cast<std::uint32_t>(context.data.nodes.size());
    context.data.nodes.emplace_back();
    // Fill a local node and move it in at the end: children append nodes too.
    Node node;
    if (const Json* looks = value.Find("looks")) ReadOutfits(context, *looks, where, purposeTree, node.looks);
    if (value.Find("clip")) {
        const char* reason = nullptr;
        if (!purposeTree) context.Reject(where + " clip", "a clip belongs to a purpose, not to the day tree");
        else if (!ReadClip(value, node.clip, reason)) context.Reject(where + " clip", reason);
    }
    ParseKeyed(context, value, "era", where, depth, purposeTree, {"OLD", "MID", "LATE"}, node.era.data());
    ParseKeyed(context, value, "season", where, depth, purposeTree, {"GROW", "HARVEST", "WINTER"}, node.season.data());
    ParseRanges(context, value, "temperature", where, depth, purposeTree, node.temperature);
    ParseKeyed(context, value, "weather", where, depth, purposeTree, {"DRY", "WET"}, node.weather.data());
    ParseKeyed(context, value, "gender", where, depth, purposeTree, {"MALE", "FEMALE"}, node.gender.data());
    ParseRanges(context, value, "age", where, depth, purposeTree, node.age);
    ParseRanges(context, value, "education", where, depth, purposeTree, node.education);
    if (const Json* workplaces = value.Find("workplace")) {
        if (!workplaces->IsObject()) {
            context.Reject(where + " workplace", "not an object");
        } else {
            for (std::size_t item = 0; item < workplaces->Items().size(); ++item) {
                const std::string& name = workplaces->Names()[item];
                const std::string here = where + " workplace " + name;
                std::int32_t type{};
                if (!context.hooks.typeId || !context.hooks.typeId(context.hooks.typeIdContext, name, type)) {
                    context.Reject(here, "names no building type");
                    continue;
                }
                const std::uint32_t child = ParseNode(context, workplaces->Items()[item], here, depth + 1, purposeTree);
                if (child != NoNode) node.workplace.emplace_back(type, child);
            }
        }
    }
    context.data.nodes[index] = std::move(node);
    return index;
}

Path Walk(const Data& data, std::uint32_t root, const Facts& facts, const Path* previous) noexcept;

// A component's purpose dresses a man and a woman with every other level
// unmatched: era and season unknown, dry, no number in any range, no
// workplace. Deeper branches only refine that default.
bool DressesBothGenders(const Data& data, const std::uint32_t root) noexcept {
    for (const bool female : {false, true}) {
        Facts facts;
        facts.temperature = std::numeric_limits<float>::quiet_NaN();
        facts.age = std::numeric_limits<float>::quiet_NaN();
        facts.education = std::numeric_limits<float>::quiet_NaN();
        facts.female = female;
        if (!DeepestLooks(data, Walk(data, root, facts, nullptr))) return false;
    }
    return true;
}

void ParsePurposes(Context& context, const Json& file) {
    for (const std::string_view name : GameActivities) context.data.purposes.push_back(Purpose{std::string(name), {}, NoNode, {}});
    const Json* purposes = file.Find("purposes");
    if (!purposes) return;
    if (!purposes->IsArray()) {
        context.Reject("purposes", "not an array");
        return;
    }
    std::vector<std::string> declared;  // the names this file has given, each once
    for (std::size_t index = 0; index < purposes->Items().size(); ++index) {
        const Json& item = purposes->Items()[index];
        std::string where = Where("purpose", index);
        if (!item.IsObject()) {
            context.Reject(where, "not an object");
            continue;
        }
        const std::string component = Component(item);
        if (!context.Running(component)) continue;
        const Json* name = item.Find("name");
        if (!name || !name->IsText() || name->AsText().empty() || name->AsText().size() > MaxPurposeNameBytes) {
            context.Reject(where, "no name of 1..64 bytes");
            continue;
        }
        where += " " + name->AsText();
        // A component adds only purposes of its own: "<component>.<name>".
        if (!component.empty() && (name->AsText().size() <= component.size() + 1 ||
                                      !SameAscii(name->AsText().substr(0, component.size()), component) ||
                                      name->AsText()[component.size()] != '.')) {
            context.Reject(where, "a component's purpose is not named <component>.<name>");
            continue;
        }
        bool repeated = false;
        for (const std::string& seen : declared) repeated = repeated || SameAscii(seen, name->AsText());
        if (repeated) {
            context.Reject(where, "a purpose of that name came earlier");
            continue;
        }
        // An entry naming one of the game's purposes gives it a clip and a
        // tree (a component's never can: its names carry its prefix).
        Purpose* existing = nullptr;
        for (Purpose& purpose : context.data.purposes)
            if (SameAscii(purpose.name, name->AsText())) existing = &purpose;
        Purpose purpose{name->AsText(), {}, NoNode, component};
        const char* reason = nullptr;
        if (!ReadClip(item, purpose.clip, reason)) {
            context.Reject(where, reason);
            continue;
        }
        if (const Json* tree = item.Find("tree")) {
            purpose.tree = ParseNode(context, *tree, where + " tree", 0, true);
            if (purpose.tree == NoNode) continue;
        }
        if (!component.empty() && (purpose.tree == NoNode || !DressesBothGenders(context.data, purpose.tree))) {
            context.Reject(where, "a component's purpose does not dress both a man and a woman");
            continue;
        }
        declared.push_back(purpose.name);
        if (existing) *existing = std::move(purpose);
        else context.data.purposes.push_back(std::move(purpose));
    }
}

bool InRange(const Range& range, const float value) noexcept { return value >= range.min && value < range.max; }

bool OnPath(const Path* path, const std::uint32_t node) noexcept {
    if (!path) return false;
    for (std::uint8_t index = 0; index < path->length; ++index)
        if (path->nodes[index] == node) return true;
    return false;
}

std::uint32_t RangeBranch(const std::vector<Range>& ranges, const float value) noexcept {
    for (const Range& range : ranges)
        if (InRange(range, value)) return range.node;
    return NoNode;
}

std::uint32_t Branch(const Node& node, const Level level, const Facts& facts, const Path* previous) noexcept {
    switch (level) {
    case Level::Era:
        return facts.era >= 1 && facts.era <= 3 ? node.era[facts.era - 1u] : NoNode;
    case Level::Season:
        return facts.season >= 1 && facts.season <= 3 ? node.season[facts.season - 1u] : NoNode;
    case Level::Temperature:
        for (const Range& range : node.temperature) {
            if (OnPath(previous, range.node) && facts.temperature >= range.min - TemperatureHysteresis &&
                facts.temperature < range.max + TemperatureHysteresis)
                return range.node;
        }
        return RangeBranch(node.temperature, facts.temperature);
    case Level::Weather:
        return node.weather[facts.wet ? 1 : 0];
    case Level::Gender:
        return node.gender[facts.female ? 1 : 0];
    case Level::Age:
        return RangeBranch(node.age, facts.age);
    case Level::Education:
        return RangeBranch(node.education, facts.education);
    case Level::Workplace:
        if (facts.workplaceType < 0) return NoNode;
        for (const auto& [type, child] : node.workplace)
            if (type == facts.workplaceType) return child;
        return NoNode;
    case Level::Count:
        break;
    }
    return NoNode;
}

Path Walk(const Data& data, const std::uint32_t root, const Facts& facts, const Path* const previous) noexcept {
    Path path;
    if (root >= data.nodes.size()) return path;
    std::uint32_t node = root;
    path.nodes[path.length++] = node;
    std::size_t firstLevel = 0;
    while (path.length < MaxPathNodes) {
        std::uint32_t next = NoNode;
        std::size_t matched = 0;
        for (std::size_t level = firstLevel; level < static_cast<std::size_t>(Level::Count); ++level) {
            next = Branch(data.nodes[node], static_cast<Level>(level), facts, previous);
            if (next != NoNode) {
                matched = level;
                break;
            }
        }
        if (next == NoNode || next >= data.nodes.size()) break;
        node = next;
        path.nodes[path.length++] = node;
        firstLevel = matched + 1;
    }
    return path;
}

}  // namespace

const Purpose* FindPurpose(const Data& data, const std::string_view name) noexcept {
    for (const Purpose& purpose : data.purposes)
        if (SameAscii(purpose.name, name)) return &purpose;
    return nullptr;
}

std::uint32_t FindModel(const Data& data, const std::string_view id) noexcept {
    for (std::size_t index = 0; index < data.models.size(); ++index)
        if (SameAscii(data.models[index].id, id)) return static_cast<std::uint32_t>(index);
    return NoNode;
}

std::array<const Purpose*, 8> GamePurposes(const Data& data) noexcept {
    std::array<const Purpose*, 8> purposes{};
    for (std::size_t index = 0; index < GameActivities.size(); ++index)
        purposes[index] = FindPurpose(data, GameActivities[index]);
    return purposes;
}

Data Parse(const std::string_view jsonText, const ParseHooks& hooks) noexcept {
    Data data;
    try {
        Context context{hooks, data, {}};
        std::string_view text = jsonText;
        if (text.size() >= 3 && text.substr(0, 3) == "\xEF\xBB\xBF") text.remove_prefix(3);
        Json file;
        std::string error;
        if (!json::ParseJson(text, file, error)) {
            context.Reject("citizens.json", error);
            return data;
        }
        if (!file.IsObject()) {
            context.Reject("citizens.json", "not a JSON object");
            return data;
        }
        ParseModels(context, file);
        ParsePurposes(context, file);
        const Json* tree = file.Find("tree");
        if (!tree) {
            context.Reject("citizens.json", "no day tree");
            return data;
        }
        data.dayTree = ParseNode(context, *tree, "tree", 0, false);
        data.usable = data.dayTree != NoNode && !data.nodes[data.dayTree].looks.empty();
        if (!data.usable) context.Reject("tree", "the day tree's root has no outfit with an accepted model");
        return data;
    } catch (...) {
        Data failed;
        if (hooks.log) hooks.log(2, L"citizen looks: out of memory while reading citizens.json");
        return failed;
    }
}

bool Path::operator==(const Path& other) const noexcept {
    if (length != other.length) return false;
    for (std::uint8_t index = 0; index < length; ++index)
        if (nodes[index] != other.nodes[index]) return false;
    return true;
}

Path ResolveDay(const Data& data, const Facts& facts, const Path* const previous) noexcept {
    if (!data.usable) return Path{};
    return Walk(data, data.dayTree, facts, previous);
}

Path ResolvePurpose(const Data& data, const Purpose& purpose, const Facts& facts, const Path* const previous) noexcept {
    if (!data.usable) return Path{};
    return Walk(data, purpose.tree, facts, previous);
}

const std::vector<Outfit>* DeepestLooks(const Data& data, const Path& path) noexcept {
    for (std::uint8_t index = path.length; index-- > 0;) {
        const Node& node = data.nodes[path.nodes[index]];
        if (!node.looks.empty()) return &node.looks;
    }
    return nullptr;
}

const FileRef* DeepestClip(const Data& data, const Path& path) noexcept {
    for (std::uint8_t index = path.length; index-- > 0;) {
        const Node& node = data.nodes[path.nodes[index]];
        if (!node.clip.path.empty()) return &node.clip;
    }
    return nullptr;
}

ClipCandidates ClipsFor(const Data& data, const std::uint32_t model, const Purpose& purpose,
    const FileRef* const pathClip) noexcept {
    ClipCandidates candidates;
    if (model >= data.models.size()) return candidates;
    candidates.files[0] = pathClip;
    const std::uint32_t ownerIndex = data.models[model].clipOwner;
    const Model& owner = data.models[ownerIndex < data.models.size() ? ownerIndex : model];
    for (const auto& [clipPurpose, file] : owner.clips) {
        if (SameAscii(clipPurpose, purpose.name)) {
            candidates.files[1] = &file;
            break;
        }
    }
    if (!purpose.clip.path.empty()) candidates.files[2] = &purpose.clip;
    return candidates;
}

}  // namespace world_overhaul::core::citizens::looks
