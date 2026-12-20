#include "fixture_scene.h"
#include "world_light_source.h"
#include "../InjectorUpdater/src/json.h"

#include <algorithm>
#include <cmath>
#include <set>
#include <stdexcept>

namespace native_viewer {
namespace {
using updater::Json;
using Vector = std::array<float, 3>;
namespace fs = std::filesystem;

float number(const Json& object, const char* field) {
    const double n = object.at(field).as_number();
    if (!std::isfinite(n) || std::abs(n) > 1000000)
        throw std::invalid_argument(std::string(field) + " is outside the supported range");
    return static_cast<float>(n);
}

Vector xyz(const Json& v) { return {number(v,"x"),number(v,"y"),number(v,"z")}; }
Vector rgb(const Json& v) { return {number(v,"r"),number(v,"g"),number(v,"b")}; }

Vector lamp_color(const Json& item) {
    const auto* srgb = item.find("colorSrgb");
    if (!srgb) return rgb(item.at("color"));
    if (item.has("color")) throw std::invalid_argument("Choose either colorSrgb or linear color");
    const auto channel = [&](const char* key) {
        const auto& value = srgb->at(key);
        if (!value.is_integer() || value.as_int64() < 0 || value.as_int64() > 255)
            throw std::invalid_argument("colorSrgb channels must be integers from 0 to 255");
        return world_light_srgb_to_linear(static_cast<std::uint8_t>(value.as_int64()));
    };
    return {channel("r"),channel("g"),channel("b")};
}

Vector angles(const Json& v) {
    if (!v.is_object() || v.members().empty()) throw std::invalid_argument("Expected yaw, pitch or roll in degrees");
    for (const auto& [key, _] : v.members())
        if (key != "yaw" && key != "pitch" && key != "roll")
            throw std::invalid_argument("Unknown fixture angle " + key);
    const auto angle = [&](const char* key) { return v.has(key) ? number(v,key) : 0.f; };
    return {angle("yaw"),angle("pitch"),angle("roll")};
}

std::string name(const Json& j, const char* key) {
    auto value = j.string_at(key);
    if (value.empty() || value.size() > 128 || value.find('\0') != std::string::npos)
        throw std::invalid_argument(std::string("Invalid fixture ") + key);
    return value;
}

std::string group_name(const Json& j) {
    auto value = j.string_at("group");
    if (value.size() > 63) throw std::invalid_argument("Group name exceeds 63 characters");
    for (char& c : value) {
        if (c >= 'a' && c <= 'z') c = char(c - 'a' + 'A');
        if (!(c >= 'A' && c <= 'Z') && !(c >= '0' && c <= '9') && c != '_')
            throw std::invalid_argument("Group names allow letters, digits and underscore");
    }
    return value;
}

std::string asset(const Json& part, const Json& fixture, const char* key, const fs::path& directory) {
    const auto value = (part.has(key) ? part : fixture).string_at(key);
    if (value.empty() || value.find('\0') != std::string::npos) throw std::invalid_argument("Empty or invalid fixture path");
    auto path = fs::u8path(value);
    if (path.is_relative() && !directory.empty()) path = directory / path;
    if (!path.is_absolute() || !fs::is_regular_file(path))
        throw std::invalid_argument(std::string("Fixture ") + key + " must resolve to an existing absolute file: " + value);
    const auto bytes = fs::canonical(path).generic_u8string();
    return {reinterpret_cast<const char*>(bytes.data()), bytes.size()};
}

void set_mode(PreviewLamp& lamp, const std::string& mode) {
    if (mode != "always" && mode != "night" && mode != "off")
        throw std::invalid_argument("World light mode must be always, night or off");
    lamp.off = mode == "off";
    lamp.light.always = mode == "always";
}

void read_blink(WorldLight& light, const Json& item) {
    if (item.has("blinkPeriod")) light.blink_period = number(item,"blinkPeriod");
    if (item.has("blinkOn")) light.blink_on = number(item,"blinkOn");
    if (item.has("blinkPhase")) light.blink_phase = number(item,"blinkPhase");
}

PreviewLamp read_lamp(const Json& item, bool mounted) {
    PreviewLamp lamp;
    auto& light = lamp.light;
    const auto shape = item.string_at("shape");
    if (shape == "spot") {
        light.shape = WorldLightShape::Spot;
        light.cone_angle = number(item,"coneAngle");
    } else if (shape == "rect") {
        light.shape = WorldLightShape::Rect;
        light.horizontal_angle = number(item,"horizontalAngle");
        light.vertical_angle = number(item,"verticalAngle");
        light.up = xyz(item.at("up"));
    } else if (shape != "point") throw std::invalid_argument("World light shape must be point, spot or rect");
    if (shape != "point") light.direction = xyz(item.at("direction"));
    light.position = xyz(item.at("position"));
    light.color = lamp_color(item);
    if (item.has("range")) {
        light.range = number(item,"range");
        if (light.range <= 0) throw std::invalid_argument("Legacy light range must be positive");
    }
    if (item.has("apertureRadius")) light.aperture_radius = number(item,"apertureRadius");
    if (item.has("apertureWidth")) light.aperture_width = number(item,"apertureWidth");
    if (item.has("apertureHeight")) light.aperture_height = number(item,"apertureHeight");
    light.strength = number(item,"strength");
    if (item.has("mode")) set_mode(lamp,item.string_at("mode"));
    if (item.has("group")) lamp.group = group_name(item);
    if (auto v = item.find("needsPower")) lamp.needs_power = v->as_bool();
    if (auto v = item.find("noShadows")) light.no_shadows = v->as_bool();
    if (auto v = item.find("farLamp")) light.far_lamp = v->as_bool();
    read_blink(light, item);
    if (item.has("part")) {
        if (!mounted) throw std::invalid_argument("A part-bound lamp belongs inside its fixture");
        lamp.part = name(item,"part");
    }
    validate_world_light(light);
    return lamp;
}

void read_pose(FixturePose& pose, const Json& item) {
    if (auto v = item.find("position")) pose.position = xyz(*v);
    if (auto v = item.find("rotation")) pose.rotation = angles(*v);
    if (auto v = item.find("pivot")) pose.pivot = xyz(*v);
    if (auto v = item.find("turn")) pose.turn = angles(*v);
}
} // namespace

FixtureScene read_fixture_scene(const Json& input, const fs::path& directory) {
    FixtureScene scene;
    std::size_t count = 0;
    const auto lamps = [&](const Json& list, bool mounted) {
        std::vector<PreviewLamp> result;
        for (const auto& item : list.items()) {
            if (++count > world_light_max_rows) throw std::invalid_argument("At most 1024 world lights per preview");
            result.push_back(read_lamp(item,mounted));
        }
        return result;
    };
    if (auto v = input.find("powered")) scene.powered = v->as_bool();
    if (auto v = input.find("lights")) {
        scene.replace_authored = true;
        scene.free_lights = lamps(*v,false);
    } else if (!input.has("fixtures")) throw std::invalid_argument("Expected lights or fixtures");
    if (!input.has("fixtures")) return scene;

    std::set<std::string> ids;
    std::map<std::string, std::size_t> counts;
    std::map<std::pair<std::string,fs::path>,bool> whole_mesh;
    for (const auto& item : input.at("fixtures").items()) {
        auto& fixture = scene.fixtures.emplace_back();
        fixture.id = name(item,"id");
        if (!ids.insert(fixture.id).second) throw std::invalid_argument("Duplicate fixture " + fixture.id);
        if (item.has("buildingId")) fixture.building = name(item,"buildingId");
        if (auto v = item.find("mirrored")) fixture.mirrored = v->as_bool();
        if (!fixture.building.empty() && fixture.mirrored)
            throw std::invalid_argument("Attached fixtures inherit the building mirror");
        read_pose(fixture.placement,item);
        if (auto v = item.find("lights")) fixture.lamps = lamps(*v,true);
        const auto& parts = item.at("parts").items();
        // Core adds one building part per fixture. Articulated mesh nodes
        // within that part do not consume additional building slots.
        if (parts.empty() || parts.size() > 64 || ++counts[fixture.building] > 64 || scene.part_count + parts.size() > 4096)
            throw std::invalid_argument("Expected up to 64 fixtures per building, 1 to 64 nodes each and at most 4096 nodes in the scene");
        std::map<std::string,int> indices;
        for (const auto& data : parts) {
            FixturePart p;
            p.id = name(data,"id");
            if (data.has("parent")) {
                auto parent = indices.find(name(data,"parent"));
                if (parent == indices.end()) throw std::invalid_argument("A parent must precede its child in " + fixture.id);
                p.parent = parent->second;
            }
            if (!indices.emplace(p.id,static_cast<int>(fixture.parts.size())).second)
                throw std::invalid_argument("Duplicate part " + p.id);
            if (data.has("node")) p.node = data.string_at("node");
            if (p.node.size() > 63 || p.node.find('\0') != std::string::npos)
                throw std::invalid_argument("Fixture node names are limited to 63 bytes");
            p.model = asset(data,item,"model",directory);
            p.material = asset(data,item,"material",directory);
            const auto key = std::make_pair(fixture.building,fs::u8path(p.model));
            const auto [it,inserted] = whole_mesh.emplace(key,p.node.empty());
            if (!inserted && it->second != p.node.empty())
                throw std::invalid_argument("Do not mix whole mesh and named nodes of one fixture model");
            read_pose(p.pose,data);
            if (auto v = data.find("shadow")) p.shadow = v->as_bool();
            p.resource = scene.part_count++;
            fixture.parts.push_back(std::move(p));
        }
    }
    return scene;
}

bool FixtureScene::has_power(const std::string& building, bool dark) const {
    // Core reads the building's window state only while the world is dark.
    const auto it = building_power.find(building);
    return !dark || (it == building_power.end() ? powered : it->second);
}

FixtureFrame FixtureScene::place(const std::map<std::string, FixtureAnchor>& anchors, bool dark) const {
    FixtureFrame frame;
    for (const auto& lamp : free_lights) if (!lamp.off) frame.lights.push_back(lamp.light);
    for (const auto& fixture : fixtures) {
        FixtureAnchor anchor;
        FixtureMatrix root = fixture_identity;
        if (fixture.building.empty()) {
            anchor.building = fixture_chain(fixture.placement,fixture_identity);
            anchor.mirrored = fixture.mirrored;
        } else {
            auto found = anchors.find(fixture.building);
            if (found == anchors.end()) {
                frame.missing_bindings += fixture.lamps.size();
                continue;
            }
            anchor = found->second;
            root = fixture_chain(fixture.placement,fixture_identity);
        }
        std::vector<FixtureMatrix> chains;
        chains.reserve(fixture.parts.size());
        for (const auto& p : fixture.parts) {
            const auto& chain = chains.emplace_back(fixture_chain(p.pose,p.parent < 0 ? root : chains.at(p.parent)));
            frame.draws.push_back({p.resource,fixture_row(chain,anchor.building,anchor.mirrored),anchor.mirrored,p.shadow});
        }
        for (const auto& lamp : fixture.lamps) {
            const FixtureMatrix* chain = &root;
            auto light = lamp.light;
            if (!lamp.part.empty()) {
                const auto part = std::ranges::find(fixture.parts,lamp.part,&FixturePart::id);
                if (part == fixture.parts.end()) { ++frame.missing_bindings; continue; }
                chain = &chains[part - fixture.parts.begin()];
                light.fixture_part = part->resource + 1;
            }
            if (lamp.off || (lamp.needs_power && !has_power(fixture.building,dark))) continue;
            append_placed_lights(frame.lights,std::span(&light,1),fixture_lamp_matrix(*chain,anchor.building,anchor.mirrored));
            validate_world_light(frame.lights.back());
        }
    }
    return frame;
}

std::size_t FixtureScene::edit(const Json& request) {
    const auto command = request.string_at("command");
    if (command == "setFixtureTurn") {
        const auto target = std::ranges::find(fixtures,name(request,"fixture"),&Fixture::id);
        if (target == fixtures.end()) throw std::invalid_argument("Unknown fixture");
        const auto p = std::ranges::find(target->parts,name(request,"part"),&FixturePart::id);
        if (p == target->parts.end()) throw std::invalid_argument("Unknown fixture part");
        p->pose.turn = angles(request.at("turn"));
        return 1;
    }
    if (command == "setWorldLightPower") {
        const bool value = request.at("powered").as_bool();
        if (request.has("buildingId")) building_power[name(request,"buildingId")] = value;
        else { powered = value; building_power.clear(); }
        return 1;
    }
    if (command != "setWorldLightGroup") throw std::invalid_argument("Unknown world light command");
    const auto group = group_name(request);
    if (group.empty() || !(request.has("mode") || request.has("color") || request.has("colorSrgb") ||
        request.has("strength") || request.has("needsPower") || request.has("noShadows") || request.has("farLamp") ||
        request.has("blinkPeriod") || request.has("blinkOn") || request.has("blinkPhase")))
        throw std::invalid_argument("Specify a group and at least one lamp setting");
    std::vector<std::pair<PreviewLamp*,PreviewLamp>> changes;
    const auto collect = [&](auto& lamps) {
        for (auto& lamp : lamps) if (lamp.group == group) {
            auto& next = changes.emplace_back(&lamp,lamp).second;
            if (request.has("mode")) set_mode(next,request.string_at("mode"));
            if (request.has("color") || request.has("colorSrgb")) next.light.color = lamp_color(request);
            if (request.has("strength")) {
                next.light.strength = number(request,"strength");
                next.light.range = 0; // A group edit replaces the migrated legacy reach.
            }
            if (auto v = request.find("needsPower")) next.needs_power = v->as_bool();
            if (auto v = request.find("noShadows")) next.light.no_shadows = v->as_bool();
            if (auto v = request.find("farLamp")) next.light.far_lamp = v->as_bool();
            read_blink(next.light, request);
            validate_world_light(next.light);
        }
    };
    collect(free_lights);
    for (auto& f : fixtures) collect(f.lamps);
    if (changes.empty()) throw std::invalid_argument("Unknown world light group " + group);
    for (auto& [lamp,value] : changes) *lamp = std::move(value);
    return changes.size();
}

} // namespace native_viewer
