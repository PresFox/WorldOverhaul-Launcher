#include "fixture_scene.h"
#include "world_light_source.h"
#include "../InjectorUpdater/src/json.h"

#include <algorithm>
#include <cmath>
#include <limits>
#include <numbers>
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

Vector srgb_color(const Json& srgb, bool linearize) {
    const auto channel = [&](const char* key) {
        const auto& value = srgb.at(key);
        if (!value.is_integer() || value.as_int64() < 0 || value.as_int64() > 255)
            throw std::invalid_argument("sRGB channels must be integers from 0 to 255");
        const auto byte = static_cast<std::uint8_t>(value.as_int64());
        return linearize ? world_light_srgb_to_linear(byte) : byte / 255.f;
    };
    return {channel("r"),channel("g"),channel("b")};
}

Vector lamp_color(const Json& item) {
    const auto* srgb = item.find("colorSrgb");
    if (!srgb) return rgb(item.at("color"));
    if (item.has("color")) throw std::invalid_argument("Choose either colorSrgb or linear color");
    return srgb_color(*srgb,true);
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

void read_effects(WorldLight& light, const Json& item) {
    if (item.has("blinkPeriod")) light.blink_period = number(item,"blinkPeriod");
    if (item.has("blinkOn")) light.blink_on = number(item,"blinkOn");
    if (item.has("blinkPhase")) light.blink_phase = number(item,"blinkPhase");
    if (auto v = item.find("bulb")) light.bulb = v->as_bool();
    if (item.has("glowRadius")) light.glow_radius = number(item,"glowRadius");
    if (auto v = item.find("wire")) {
        if (!v->is_integer() || v->as_int64() < 0 || v->as_int64() > std::numeric_limits<std::uint32_t>::max())
            throw std::invalid_argument("wire must be an unsigned 32-bit integer");
        light.wire = static_cast<std::uint32_t>(v->as_int64());
    }
    if (item.has("wireThickness")) {
        light.wire_thickness = number(item,"wireThickness");
        if (light.wire_thickness == 0) light.wire_thickness = .01f;
    }
    if (auto v = item.find("wireColor")) light.wire_color = srgb_color(*v,false);
}

void read_shadow_binding(PreviewLamp& lamp, const Json& item, const Fixture* fixture) {
    if (auto v = item.find("attachedBlocks")) lamp.attached_blocks = v->as_bool();
    if (!item.has("ignorePart")) return;
    // This is a shadow exception only. It never changes the node that moves the lamp.
    if (item.string_at("ignorePart").empty()) {
        lamp.light.fixture_part = 0; // Restore the default for this attachment.
        return;
    }
    if (!fixture) throw std::invalid_argument("ignorePart requires a mounted lamp");
    const auto part = std::ranges::find(fixture->parts,name(item,"ignorePart"),&FixturePart::id);
    if (part == fixture->parts.end()) throw std::invalid_argument("Unknown ignorePart on fixture " + fixture->id);
    lamp.light.fixture_part = part->resource + 1;
}

PreviewLamp read_lamp(const Json& item, const Fixture* fixture) {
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
    read_effects(light, item);
    read_shadow_binding(lamp,item,fixture);
    if (item.has("part")) {
        if (!fixture) throw std::invalid_argument("A part-bound lamp belongs inside its fixture");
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

Vector unit_axis(const Json& value) {
    auto axis = xyz(value);
    const double length = std::hypot(static_cast<double>(axis[0]),axis[1],axis[2]);
    if (!(length > 0)) throw std::invalid_argument("Fixture rotation axis cannot be zero");
    for (auto& component : axis) component = static_cast<float>(component / length);
    return axis;
}

void read_motion(FixturePart& part, const Json& item) {
    if (auto v = item.find("axisVector")) part.axis_vector = unit_axis(*v);
    if (part.axis_vector && std::ranges::count_if(part.pose.turn, [](float n) { return n != 0; }) > 1)
        throw std::invalid_argument("An axisVector turn takes a single angle");
    if (auto v = item.find("spinAxis")) part.spin_axis = unit_axis(*v);
    if (auto v = item.find("spinPivot")) part.spin_pivot = xyz(*v);
    if (item.has("spinPhase")) part.spin_phase = number(item,"spinPhase");
    if (item.has("spinRpm")) {
        part.spin_rpm = number(item,"spinRpm");
        if (std::abs(part.spin_rpm) > 600) throw std::invalid_argument("spinRpm must be between -600 and 600");
    }
}

// Axis-angle rotation for row vectors, about a pivot in the mesh's authored coordinates.
FixtureMatrix axis_turn(const Vector& axis, const Vector& pivot, double degrees) {
    const auto angle = std::fmod(degrees,360.) * (std::numbers::pi / 180.);
    const float c = static_cast<float>(std::cos(angle)), s = static_cast<float>(std::sin(angle)), k = 1 - c;
    const auto [x,y,z] = axis;
    FixtureMatrix m{c+k*x*x, k*x*y+s*z, k*x*z-s*y, 0,
                    k*y*x-s*z, c+k*y*y, k*y*z+s*x, 0,
                    k*z*x+s*y, k*z*y-s*x, c+k*z*z, 0,
                    0,0,0,1};
    for (unsigned i = 0; i < 3; ++i)
        m[12+i] = pivot[i] - (pivot[0]*m[i] + pivot[1]*m[4+i] + pivot[2]*m[8+i]);
    return m;
}

FixtureMatrix part_chain(const FixturePart& part, const FixtureMatrix& parent, double seconds) {
    if (!part.axis_vector && part.spin_rpm == 0 && part.spin_phase == 0) return fixture_chain(part.pose,parent);
    // Apply the authored turn, then the continuous spin, then the node's placement and ancestors.
    auto fixed = part.pose;
    fixed.turn = {};
    auto chain = fixture_chain(fixed,parent);
    if (part.spin_rpm != 0 || part.spin_phase != 0) {
        const auto spin = axis_turn(part.spin_axis,part.spin_pivot,part.spin_phase + 6. * part.spin_rpm * seconds);
        chain = fixture_lamp_matrix(spin,chain,false);
    }
    const auto& turn = part.pose.turn;
    if (part.axis_vector)
        return fixture_lamp_matrix(axis_turn(*part.axis_vector,part.pose.pivot,turn[0]+turn[1]+turn[2]),chain,false);
    FixturePose motion;
    motion.pivot = part.pose.pivot;
    motion.turn = turn;
    return fixture_chain(motion,chain);
}
} // namespace

FixtureScene read_fixture_scene(const Json& input, const fs::path& directory) {
    FixtureScene scene;
    std::size_t count = 0;
    const auto lamps = [&](const Json& list, const Fixture* fixture) {
        std::vector<PreviewLamp> result;
        for (const auto& item : list.items()) {
            // The input budget counts created lamps. The renderer separately selects visible rows.
            if (++count > 4096) throw std::invalid_argument("At most 4096 world lights per preview");
            result.push_back(read_lamp(item,fixture));
        }
        return result;
    };
    if (auto v = input.find("powered")) scene.powered = v->as_bool();
    if (auto v = input.find("lights")) {
        scene.replace_authored = true;
        scene.free_lights = lamps(*v,nullptr);
    } else if (!input.has("fixtures")) throw std::invalid_argument("Expected lights or fixtures");
    if (!input.has("fixtures")) return scene;

    std::map<std::string, std::size_t> ids, fixture_counts, lamp_counts;
    std::map<std::pair<std::string,fs::path>,bool> whole_mesh;
    for (const auto& item : input.at("fixtures").items()) {
        auto& fixture = scene.fixtures.emplace_back();
        fixture.id = name(item,"id");
        if (ids.contains(fixture.id)) throw std::invalid_argument("Duplicate fixture " + fixture.id);
        if (item.has("buildingId")) fixture.building = name(item,"buildingId");
        if (item.has("hostId")) {
            if (!fixture.building.empty()) throw std::invalid_argument("Choose either buildingId or hostId");
            fixture.external_host = true;
            fixture.building = name(item,"hostId");
        }
        if (item.has("hostStation")) {
            if (!fixture.external_host) throw std::invalid_argument("hostStation requires hostId");
            fixture.host_station = number(item,"hostStation");
            if (*fixture.host_station < 0) throw std::invalid_argument("hostStation cannot be negative");
        }
        if (item.has("parentFixture")) {
            if (!fixture.building.empty()) throw std::invalid_argument("A child fixture inherits its parent's host");
            const auto found = ids.find(name(item,"parentFixture"));
            if (found == ids.end()) throw std::invalid_argument("A parent fixture must precede " + fixture.id);
            fixture.parent_fixture = found->second;
            const auto& parent = scene.fixtures[found->second];
            fixture.building = parent.building;
            fixture.external_host = parent.external_host;
            if (item.has("parentPart")) {
                const auto part = std::ranges::find(parent.parts,name(item,"parentPart"),&FixturePart::id);
                if (part == parent.parts.end()) throw std::invalid_argument("Unknown parentPart on " + parent.id);
                fixture.parent_resource = part->resource;
            }
        } else if (item.has("parentPart")) throw std::invalid_argument("parentPart requires parentFixture");
        ids.emplace(fixture.id,scene.fixtures.size()-1);
        if (auto v = item.find("mirrored")) fixture.mirrored = v->as_bool();
        if ((!fixture.building.empty() || fixture.parent_fixture) && fixture.mirrored)
            throw std::invalid_argument("Attached fixtures inherit their host's mirror");
        read_pose(fixture.placement,item);
        const auto& parts = item.at("parts").items();
        if (parts.size() > 64 || scene.part_count + parts.size() > 4096)
            throw std::invalid_argument("At most 64 nodes per fixture and 4096 nodes in the scene");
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
            p.spin_pivot = p.pose.pivot;
            read_motion(p,data);
            if (auto v = data.find("shadow")) p.shadow = v->as_bool();
            p.resource = scene.part_count++;
            fixture.parts.push_back(std::move(p));
        }
        if (auto v = item.find("lights")) fixture.lamps = lamps(*v,&fixture);
        if (parts.empty() && (fixture.lamps.empty() || item.has("model") || item.has("material")))
            throw std::invalid_argument("A fixture with no parts requires a lamp and no model or material");
        if (!fixture.building.empty() && !fixture.external_host) {
            // A physical fixture consumes one building part. Bare lamps only use a lamp slot.
            if (!parts.empty() && ++fixture_counts[fixture.building] > 64)
                throw std::invalid_argument("At most 64 physical fixtures per building");
            if ((lamp_counts[fixture.building] += fixture.lamps.size()) > 256)
                throw std::invalid_argument("At most 256 lights per building");
        }
    }
    return scene;
}

bool FixtureScene::has_power(const std::string& building, bool dark) const {
    // Core reads the building's window state only while the world is dark.
    const auto it = building_power.find(building);
    return !dark || (it == building_power.end() ? powered : it->second);
}

std::string Fixture::anchor_key() const {
    // Two fixtures on the same road may use different stations. A NUL prefix cannot occur in a model id.
    return external_host ? std::string(1,'\0') + id : building;
}

bool FixtureScene::has_spin() const {
    for (const auto& fixture : fixtures)
        if (!fixture.stopped_at && std::ranges::any_of(fixture.parts,[](const auto& p) { return p.spin_rpm != 0; }))
            return true;
    return false;
}

FixtureFrame FixtureScene::place(const std::map<std::string, FixtureAnchor>& anchors, bool dark,
                                 std::optional<double> seconds) const {
    if (seconds && !std::isfinite(*seconds)) throw std::invalid_argument("Invalid fixture clock");
    FixtureFrame frame;
    for (const auto& lamp : free_lights) {
        if (!lamp.off) frame.lights.push_back(lamp.light);
        if (lamp.light.wire) frame.wire_lamps.push_back(lamp.light);
    }
    struct Placement { FixtureAnchor anchor; FixtureMatrix root{fixture_identity}; bool available{}; };
    std::vector<Placement> placements;
    placements.reserve(fixtures.size());
    std::vector<FixtureMatrix> chains(part_count);
    frame.draws.reserve(part_count);
    for (const auto& fixture : fixtures) {
        auto& [anchor,root,available] = placements.emplace_back();
        if (fixture.parent_fixture) {
            const auto& parent = placements.at(*fixture.parent_fixture);
            if (!parent.available) {
                frame.missing_bindings += fixture.lamps.size();
                continue;
            }
            anchor = parent.anchor;
            const auto& basis = fixture.parent_resource ? chains.at(*fixture.parent_resource) : parent.root;
            root = fixture_chain(fixture.placement,basis);
        } else if (fixture.building.empty()) {
            anchor.building = fixture_chain(fixture.placement,fixture_identity);
            anchor.mirrored = fixture.mirrored;
        } else {
            auto found = anchors.find(fixture.anchor_key());
            if (found == anchors.end() && fixture.external_host && !fixture.host_station) found = anchors.find(fixture.building);
            if (found == anchors.end()) {
                frame.missing_bindings += fixture.lamps.size();
                continue;
            }
            anchor = found->second;
            root = fixture_chain(fixture.placement,fixture_identity);
        }
        available = true;
        const auto enabled = [&](const PreviewLamp& lamp) {
            return !lamp.off && (!lamp.needs_power || has_power(fixture.building,dark));
        };
        // Core holds a head at its last angle when its lamps are off and resynchronises
        // to the shared clock when lit. Blinking is independent. A validation pass has no clock.
        if (seconds && !fixture.lamps.empty() &&
            std::ranges::any_of(fixture.parts,[](const auto& p) { return p.spin_rpm != 0; })) {
            const bool lit = std::ranges::any_of(fixture.lamps,[&](const PreviewLamp& lamp) {
                return enabled(lamp) && (dark || lamp.light.always);
            });
            if (lit) fixture.stopped_at.reset();
            else if (!fixture.stopped_at) fixture.stopped_at = seconds;
        }
        const auto time = fixture.stopped_at.value_or(seconds.value_or(0.));
        for (const auto& p : fixture.parts) {
            const auto& basis = p.parent < 0 ? root : chains.at(fixture.parts.at(p.parent).resource);
            auto& chain = chains.at(p.resource);
            chain = part_chain(p,basis,time);
            frame.draws.push_back({p.resource,fixture_row(chain,anchor.building,anchor.mirrored),anchor.mirrored,p.shadow});
        }
        for (const auto& lamp : fixture.lamps) {
            const FixtureMatrix* chain = &root;
            auto light = lamp.light;
            if (fixture.parent_resource && fixture.parts.empty() && !lamp.attached_blocks)
                light.fixture_part = *fixture.parent_resource + 1;
            if (!lamp.part.empty()) {
                const auto part = std::ranges::find(fixture.parts,lamp.part,&FixturePart::id);
                if (part == fixture.parts.end()) { ++frame.missing_bindings; continue; }
                chain = &chains.at(part->resource);
                if (!light.fixture_part && !lamp.attached_blocks) light.fixture_part = part->resource + 1;
            }
            const bool visible = enabled(lamp);
            if (!visible && !light.wire) continue;
            auto& out = visible ? frame.lights : frame.wire_lamps;
            append_placed_lights(out,std::span(&light,1),fixture_lamp_matrix(*chain,anchor.building,anchor.mirrored));
            validate_world_light(out.back());
            if (visible && light.wire) frame.wire_lamps.push_back(out.back());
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
        if (!request.has("turn") && !request.has("axisVector") && !request.has("spinRpm") &&
            !request.has("spinPhase") && !request.has("spinAxis") && !request.has("spinPivot"))
            throw std::invalid_argument("Specify a fixture turn or spin setting");
        auto next = *p;
        if (auto v = request.find("turn")) next.pose.turn = angles(*v);
        read_motion(next,request);
        *p = std::move(next);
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
        request.has("blinkPeriod") || request.has("blinkOn") || request.has("blinkPhase") ||
        request.has("bulb") || request.has("glowRadius") || request.has("wire") ||
        request.has("wireThickness") || request.has("wireColor") || request.has("attachedBlocks") ||
        request.has("ignorePart")))
        throw std::invalid_argument("Specify a group and at least one lamp setting");
    std::vector<std::pair<PreviewLamp*,PreviewLamp>> changes;
    const auto collect = [&](auto& lamps, const Fixture* fixture) {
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
            read_shadow_binding(next,request,fixture);
            read_effects(next.light, request);
            validate_world_light(next.light);
        }
    };
    collect(free_lights,nullptr);
    for (auto& f : fixtures) collect(f.lamps,&f);
    if (changes.empty()) throw std::invalid_argument("Unknown world light group " + group);
    for (auto& [lamp,value] : changes) *lamp = std::move(value);
    return changes.size();
}

} // namespace native_viewer
