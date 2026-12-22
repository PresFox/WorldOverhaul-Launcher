#include "fixture_catalogue.h"
#include "fixture_definition.h"
#include "../InjectorUpdater/src/json.h"

#include <algorithm>
#include <charconv>
#include <cmath>
#include <fstream>
#include <set>
#include <stdexcept>

namespace native_viewer {
namespace {
namespace fs = std::filesystem;
using updater::Json;
using Vector = std::array<float,3>;
using Settings = std::array<float,8>;
constexpr std::array<std::string_view,8> keys{"tinymaxstrength","smallmaxstrength","midmaxstrength",
    "largemaxstrength","farlightmaxstrength","olderalimiter","mideralimiter","lateeralimiter"};
constexpr std::array<std::string_view,4> sizes{"tiny","small","medium","large"};
constexpr std::array<std::string_view,4> eras{"default","old","mid","late"};

std::string lower(std::string_view text) {
    std::string result(text);
    for (auto& c : result) if (c >= 'A' && c <= 'Z') c = char(c - 'A' + 'a');
    return result;
}

std::string_view trim(std::string_view s) {
    const auto at = s.find_first_not_of(" \t\r");
    return at == s.npos ? std::string_view{} : s.substr(at,s.find_last_not_of(" \t\r") - at + 1);
}

Settings read_settings(const fs::path& path) {
    const Settings defaults{600,4000,8000,12000,300000,50,25,0};
    Settings values = defaults;
    std::array<bool,keys.size()> seen{};
    std::ifstream input(path,std::ios::binary);
    bool first = true;
    for (std::string line; std::getline(input,line); first = false) {
        std::string_view row(line);
        if (first && row.starts_with("\xEF\xBB\xBF")) row.remove_prefix(3);
        const auto equals = row.find('=');
        if (equals == row.npos) continue;
        const auto key = lower(trim(row.substr(0,equals)));
        const auto index = static_cast<std::size_t>(std::ranges::find(keys,key) - keys.begin());
        if (index == keys.size() || seen[index]) continue;
        seen[index] = true; // First occurrence wins, even if an invalid value leaves the default.
        const auto word = trim(row.substr(equals + 1));
        if (word.empty()) continue;
        float value{};
        const auto end = word.data() + word.size();
        const auto [next,error] = std::from_chars(word.data(),end,value);
        const float maximum = index < 4 ? 12000.f : index == 4 ? 300000.f : 100.f;
        if (error == std::errc{} && next == end && value >= 0 && value <= maximum) values[index] = value;
    }
    return input.bad() ? defaults : values;
}

void require(bool valid) {
    if (!valid) throw std::invalid_argument("Invalid worldLight fixture variant");
}

bool word(std::string_view text) {
    return !text.empty() && text.size() <= 63 &&
        text.find_first_not_of("abcdefghijklmnopqrstuvwxyz0123456789_") == text.npos;
}

fs::path relative_asset(std::string_view name) {
    require(!name.empty() && name.front() != '/' && name.back() != '/' &&
        name.find("//") == name.npos &&
        name.find_first_not_of("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789_-./") == name.npos);
    const fs::path path(name);
    for (const auto& segment : path) require(segment != "." && segment != "..");
    return path;
}

std::string asset(const fs::path& path, std::string_view extension) {
    require(lower(path.extension().string()) == extension && fs::is_regular_file(path));
    const auto utf8 = fs::canonical(path).generic_u8string();
    return {reinterpret_cast<const char*>(utf8.data()),utf8.size()};
}

float number(const Json& value) {
    const float result = static_cast<float>(value.as_number());
    require(std::isfinite(result));
    return result;
}

Vector vector3(const Json& value, bool direction = false) {
    const auto& xyz = value.items();
    require(xyz.size() == 3);
    Vector result{number(xyz[0]),number(xyz[1]),number(xyz[2])};
    if (direction) {
        const double length = std::hypot(static_cast<double>(result[0]),result[1],result[2]);
        require(length > 0);
        for (auto& c : result) c = static_cast<float>(c / length);
    }
    return result;
}

struct Motion {
    std::size_t part, axis;
    float minimum, maximum;
    float hold(float angle) const {
        if (maximum - minimum < 360.f) return std::clamp(angle,minimum,maximum);
        const auto offset = std::fmod(angle - minimum,360.f);
        return minimum + (offset < 0 ? offset + 360.f : offset);
    }
};

struct Emitter {
    std::string part;
    WorldLight lens;
};

struct Model {
    std::size_t size{};
    std::string mount;
    std::vector<FixturePart> parts;
    std::vector<Motion> motions;
    std::vector<Emitter> emitters;
};

WorldLight read_lens(const Json& emitter, std::string_view shape) {
    WorldLight lens;
    lens.position = vector3(emitter.at("offsetM"));
    const auto& aperture = emitter.at("aperture");
    const auto width = number(aperture.at("widthM")), height = number(aperture.at("heightM"));
    require(width > 0 && width <= 10 && height > 0 && height <= 10);
    if (shape != "point") lens.direction = vector3(emitter.at("direction"),true);
    if (shape == "spot") {
        lens.shape = WorldLightShape::Spot;
        lens.cone_angle = number(emitter.at("maxConeAngle"));
        lens.aperture_radius = .5f * std::min(width,height);
    } else if (shape == "rect") {
        lens.shape = WorldLightShape::Rect;
        lens.up = vector3(emitter.at("up"),true);
        lens.horizontal_angle = number(emitter.at("maxHorizontalAngle"));
        lens.vertical_angle = number(emitter.at("maxVerticalAngle"));
        lens.aperture_width = width;
        lens.aperture_height = height;
    } else require(shape == "point");
    validate_world_light(lens);
    return lens;
}

Model read_model(const Json& entry, const Json& variant, const fs::path& root) {
    Model model;
    const auto size = entry.string_at("sizeCategory");
    model.size = static_cast<std::size_t>(std::ranges::find(sizes,size) - sizes.begin());
    require(model.size < sizes.size());
    model.mount = entry.string_at("mountType");
    require(model.mount == "fixed" || model.mount == "pan" || model.mount == "pan_rotate");
    const auto directory = root / relative_asset(entry.string_at("asset_directory"));
    const auto mesh_path = directory / relative_asset(variant.string_at("model"));
    const auto mtl_path = directory / relative_asset(variant.string_at("material"));
    require(mesh_path.parent_path() == mtl_path.parent_path());
    const auto mesh = asset(mesh_path,".nmf"), mtl = asset(mtl_path,".mtl");
    std::map<std::string,int> indices;
    const auto& parts = variant.at("parts").items();
    require(!parts.empty() && parts.size() <= 64);
    for (const auto& node : parts) {
        const auto index = model.parts.size();
        auto& part = model.parts.emplace_back();
        part.model = mesh;
        part.material = mtl;
        part.node = part.id = node.string_at("node");
        const auto& parent = node.at("parent");
        if (index == 0) require(parent.is_null());
        else part.parent = indices.at(parent.as_string());
        require(word(part.node) && indices.emplace(part.node,static_cast<int>(index)).second);
        const auto* motion = node.find("motion");
        if (!motion || motion->is_null()) continue;
        const auto axis = motion->string_at("axis");
        require(axis == "yaw" || axis == "pitch");
        const auto lo = number(motion->at("minAngle")), hi = number(motion->at("maxAngle"));
        const auto rest = number(motion->at("defaultAngle"));
        require(lo < hi && lo <= rest && rest <= hi);
        model.motions.push_back({index,axis == "yaw" ? 0u : 1u,lo,hi});
        part.pose.pivot = part.spin_pivot = vector3(motion->at("pivotM"));
        if (const auto* v = motion->find("axisVector")) part.axis_vector = part.spin_axis = vector3(*v,true);
    }
    const auto plate = entry.string_at("mountingNode");
    if (plate != "none") require(indices.contains(plate));
    const auto& emitters = variant.at("emitters").items();
    require(!emitters.empty() && emitters.size() <= parts.size());
    const auto shape = entry.string_at("type");
    std::set<std::string> used;
    for (const auto& emitter : emitters) {
        const auto part = emitter.string_at("part");
        require(indices.contains(part) && used.insert(part).second);
        model.emitters.push_back({part,read_lens(emitter,shape)});
    }
    return model;
}
} // namespace

struct FixtureCatalogue::Data {
    Settings settings;
    std::map<std::pair<std::string,std::string_view>,Model> models;
};

FixtureCatalogue::FixtureCatalogue(const fs::path& mod) {
    auto data = std::make_shared<Data>();
    data->settings = read_settings(mod / "config/worldlight/settings.ini");
    data_ = data;
    const auto root = mod / "vfx/worldlight/content/lightfixtures";
    std::ifstream stream(root / "lightfixtures.json",std::ios::binary | std::ios::ate);
    if (!stream) return;
    const std::streamoff length = stream.tellg();
    if (length <= 0 || length > 16 * 1024 * 1024) return;
    std::string text(static_cast<std::size_t>(length),'\0');
    if (!stream.seekg(0).read(text.data(),length)) return;
    if (text.starts_with("\xEF\xBB\xBF")) text.erase(0,3);
    try {
        const auto catalogue = Json::Parse(text);
        if (catalogue.at("schemaVersion").as_int64() != 2) return;
        std::set<std::string> seen;
        for (const auto& entry : catalogue.at("fixtures").items()) {
            const auto* name = entry.find("id");
            if (!name || !name->is_string()) continue;
            const auto& id = name->as_string();
            if (!word(id) || id == "none" || !seen.insert(id).second) continue;
            const auto* variants = entry.find("era");
            if (!variants || !variants->is_object()) continue;
            for (const auto era : eras) {
                const auto* variant = variants->find(era);
                if (!variant) continue;
                try {
                    data->models.emplace(std::pair{id,era},read_model(entry,*variant,root));
                } catch (const std::runtime_error&) { /* Missing asset or malformed variant. */ }
                  catch (const std::logic_error&) { /* Invalid node, motion or optical properties. */ }
            }
        }
    } catch (const updater::JsonError&) { /* Bare bulbs have no catalogue dependency. */ }
}

std::optional<Fixture> FixtureCatalogue::build(const BuildingLamp& source, std::string_view era, bool loose) const {
    Fixture fixture;
    fixture.placement = source.pose;
    const auto id = lower(source.fixture);
    if (id == "none") {
        auto& lamp = fixture.lamps.emplace_back(source.lamp);
        lamp.group = source.group;
        auto& light = lamp.light;
        light.bulb = true;
        light.far_lamp = false;
        light.strength = std::clamp(light.strength,0.f,50.f);
        return fixture;
    }
    const auto& models = data_->models;
    auto it = models.find({id,era});
    if (it == models.end()) it = models.find({id,"default"});
    if (it == models.end()) return std::nullopt;
    const auto& model = it->second;
    fixture.parts = model.parts;
    for (const auto& motion : model.motions) {
        auto& part = fixture.parts[motion.part];
        const bool invalid_pan = model.mount == "pan" && source.turn[0] != 0;
        part.pose.turn[motion.axis] = motion.hold(invalid_pan ? 0.f : source.turn[motion.axis]);
        if (motion.axis == 0 && model.mount == "pan_rotate") part.spin_rpm = source.rpm;
    }
    const auto& settings = data_->settings;
    const float reduction = era == "old" ? settings[5] : era == "mid" ? settings[6] : era == "late" ? settings[7] : 0;
    const float maximum = settings[source.lamp.light.far_lamp ? 4 : model.size] * (100.f - reduction) / 100.f;
    const bool single = source.angle[0] > 0 && source.angle[1] == 0;
    const bool pair = source.angle[0] > 0 && source.angle[1] > 0;
    for (const auto& [part,lens] : model.emitters) {
        auto& lamp = fixture.lamps.emplace_back(source.lamp);
        lamp.group = source.group;
        lamp.part = part;
        auto& light = lamp.light;
        light.strength = std::clamp(light.strength,0.f,maximum);
        light.shape = lens.shape;
        light.position = lens.position;
        light.direction = lens.direction;
        light.up = lens.up;
        light.aperture_width = lens.aperture_width;
        light.aperture_height = lens.aperture_height;
        light.aperture_radius = lens.aperture_radius;
        light.cone_angle = single ? std::min(source.angle[0],lens.cone_angle) : lens.cone_angle;
        light.horizontal_angle = pair ? std::min(source.angle[0],lens.horizontal_angle) : lens.horizontal_angle;
        light.vertical_angle = pair ? std::min(source.angle[1],lens.vertical_angle) : lens.vertical_angle;
        if (!loose) break;
    }
    return fixture;
}

} // namespace native_viewer
