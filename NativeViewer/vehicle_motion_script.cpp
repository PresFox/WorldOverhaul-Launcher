#include "vehicle_motion_script.h"

#include <algorithm>
#include <array>
#include <charconv>
#include <cmath>
#include <cstdint>
#include <fstream>
#include <iomanip>
#include <numbers>
#include <sstream>
#include <stdexcept>
#include <string_view>
#include <utility>

namespace native_viewer {
namespace {
namespace fs = std::filesystem;

constexpr std::size_t max_script_bytes = 512 * 1024;
constexpr std::size_t max_particles = 16;
constexpr std::size_t max_light_points = 64;
constexpr std::size_t max_diagnostics = 80;
constexpr std::size_t max_definition_references = 256;

void upper_ascii(std::string& value) {
    for (char& ch : value)
        if (ch >= 'a' && ch <= 'z') ch = static_cast<char>(ch - 'a' + 'A');
}

void strip_comment(std::string& line) {
    bool quoted = false;
    for (std::size_t i = 0; i + 1 < line.size(); ++i) {
        if (line[i] == '"') quoted = !quoted;
        // Stock asset paths can contain a doubled separator within a word.
        if (!quoted && line[i] == '/' && line[i + 1] == '/'
            && (i == 0 || std::string_view(" \t\r\"").find(line[i - 1]) != std::string_view::npos)) {
            line.resize(i);
            return;
        }
    }
}

std::string read_script(const fs::path& path) {
    std::ifstream input(path, std::ios::binary);
    if (!input) throw std::runtime_error("cannot open vehicle script");
    std::string bytes(max_script_bytes + 1, '\0');
    input.read(bytes.data(), static_cast<std::streamsize>(bytes.size()));
    if (input.bad() || !input.eof()) throw std::runtime_error("vehicle script is oversized or unreadable");
    bytes.resize(static_cast<std::size_t>(input.gcount()));
    if (bytes.find('\0') != std::string::npos) throw std::runtime_error("unexpected NUL in vehicle script");
    if (bytes.starts_with("\xEF\xBB\xBF")) bytes.erase(0, 3);
    return bytes;
}

std::string operand(std::istream& row) {
    std::string value;
    row >> std::ws;
    // Backslashes in quoted media paths are ordinary characters.
    if (!(row >> std::quoted(value, '"', '\0')) || value.empty())
        throw std::runtime_error("missing or malformed operand");
    return value;
}

std::string name_string(std::istream& row) {
    row >> std::ws;
    if (row.peek() == '=') {
        row.get();
        row >> std::ws;
    }
    if (row.peek() == '"') return operand(row);
    std::string value;
    std::getline(row, value);
    const auto last = value.find_last_not_of(" \t\r");
    if (last == std::string::npos) throw std::runtime_error("missing name");
    value.resize(last + 1);
    return value;
}

float finite_number(std::string_view text) {
    float value{};
    const auto [end, error] = std::from_chars(text.data(), text.data() + text.size(), value);
    if (error != std::errc{} || end != text.data() + text.size() || !std::isfinite(value))
        throw std::runtime_error("invalid numeric operand");
    return value;
}

float number(std::istream& row) {
    auto text = operand(row);
    std::replace(text.begin(), text.end(), ',', '.');
    if (text.starts_with('+')) text.erase(0, 1);
    return finite_number(text);
}

VehicleMotionParticle moving_particle(std::istream& row, bool joint) {
    VehicleMotionParticle source;
    source.core_moving = true;
    source.joint = joint;
    bool has_speed = false;
    // Core separates key=value words from operands before reading the latter.
    // Its numbers are stricter than the game's legacy movement coordinates.
    std::array<std::string, 6> words;
    std::size_t count = 0;
    for (std::string word; row >> word;) {
        const auto split = word.find('=');
        if (split == std::string::npos) {
            if (count == words.size()) throw std::runtime_error("too many particle operands");
            words[count++] = std::move(word);
            continue;
        }
        auto key = word.substr(0, split);
        upper_ascii(key);
        const auto value = std::string_view(word).substr(split + 1);
        if (key == "SPEED") {
            const auto dash = value.find('-');
            if (has_speed || dash == std::string_view::npos)
                throw std::runtime_error("expected a single speed=min-max option");
            source.min_kmh = finite_number(value.substr(0, dash));
            source.max_kmh = finite_number(value.substr(dash + 1));
            if (source.min_kmh < 0 || source.max_kmh < source.min_kmh)
                throw std::runtime_error("invalid particle speed interval");
            has_speed = true;
        } else if (key == "PER") {
            if (source.per_m != 0) throw std::runtime_error("duplicate per= option");
            source.per_m = finite_number(value);
            if (source.per_m < .1f || source.per_m > 1000)
                throw std::runtime_error("particle spacing must be 0.1 to 1000 metres");
        } else {
            throw std::runtime_error("unsupported particle option " + key);
        }
    }
    if (count < 4) throw std::runtime_error("expected effect x y z [alpha [size]]");
    source.effect = std::move(words[0]);
    source.x = finite_number(words[1]);
    source.y = finite_number(words[2]);
    source.z = finite_number(words[3]);
    if (count > 4) source.alpha = finite_number(words[4]);
    if (count > 5) source.size = finite_number(words[5]);
    return source;
}

VehicleMotionParticle read_particle(std::istream& row,bool joint) {
    VehicleMotionParticle source;
    source.effect=operand(row);
    source.joint=joint;
    // The game reads three successive floats. Three shipped steam engines
    // have adjacent decimals such as "1.55.74 4.4" for their right outlet.
    std::string text;
    std::getline(row,text);
    std::replace(text.begin(),text.end(),',','.');
    std::istringstream coordinates(text);
    if(!(coordinates>>source.x>>source.y>>source.z)||!std::isfinite(source.x)||
       !std::isfinite(source.y)||!std::isfinite(source.z))
        throw std::runtime_error("expected three finite particle coordinates");
    return source;
}

bool safe_relative(const fs::path& path) {
    return !path.empty() && !path.has_root_path()
        && std::ranges::none_of(path, [](const fs::path& part) { return part == ".."; });
}

bool vehicle_family(const fs::path& part) {
    const auto spelling = part.generic_u8string();
    std::string name(spelling.begin(), spelling.end());
    upper_ascii(name);
    return name == "VEHICLES" || name == "TRAINS" || name == "AIRPLANES"
        || name == "HELICOPTERS" || name == "SHIPS" || name == "CABINS" || name == "CONTAINERS";
}

fs::path stock_family(const fs::path& relative) {
    if (!safe_relative(relative)) return {};
    auto component = relative.begin();
    if (vehicle_family(*component)) return *component;
    const auto spelling = component->generic_u8string();
    std::string pack(spelling.begin(), spelling.end());
    upper_ascii(pack);
    const bool expansion = pack.size() == 4 && (pack.starts_with("DLC") || pack.starts_with("ELC"))
        && pack[3] >= '0' && pack[3] <= '9';
    const auto root = *component;
    ++component;
    if ((expansion || pack == "CWC") && component != relative.end() && vehicle_family(*component))
        return root / *component;
    return {};
}

fs::path regular_asset(const fs::path& root, const fs::path& relative) {
    std::error_code error;
    const auto canonical_root = fs::canonical(root, error);
    if (error) return {};
    const auto path = root / relative;
    const auto canonical = fs::canonical(path, error);
    if (error || !safe_relative(canonical.lexically_relative(canonical_root))) return {};
    return fs::is_regular_file(canonical, error) && !error ? path : fs::path{};
}

std::string workshop_id(std::string_view digits) {
    std::uint64_t id{};
    const auto [end, error] = std::from_chars(digits.data(), digits.data() + digits.size(), id);
    if (digits.size() > 20 || error != std::errc{} || end != digits.data() + digits.size() || id == 0)
        throw std::runtime_error("expected a nonzero Workshop item ID");
    return std::to_string(id);
}

VehicleParticleFolder particle_folder(std::istream& row, const fs::path& package, const fs::path& media) {
    const auto relative = package.lexically_relative(media);
    if (!safe_relative(relative)) throw std::runtime_error("expected a Workshop definition");
    auto part = relative.begin();
    const auto mount = *part;
    ++part;
    auto name = mount.string();
    upper_ascii(name);
    if ((name != "WORKSHOP_WIP" && name != "WORKSHOP_SUBSCRIBED") || part == relative.end())
        throw std::runtime_error("expected a Workshop definition");
    const auto owner = workshop_id(part->string());
    const auto own_folder = relative.lexically_relative(mount).generic_string();
    std::string raw, extra, word;
    if (!(row >> raw) || row >> extra) throw std::runtime_error("expected one particle folder");
    for (std::size_t at = 0; at < raw.size();) {
        if (raw[at] != '%') {
            word.push_back(raw[at] == '\\' ? '/' : raw[at]);
            ++at;
            continue;
        }
        const auto end = raw.find('%', at + 1);
        if (end == std::string::npos) throw std::runtime_error("unclosed Workshop root variable");
        auto variable = raw.substr(at + 1, end - at - 1);
        upper_ascii(variable);
        if (variable == "WS_ROOT") word += owner;
        else if (variable == "ITEM_ROOT") word += own_folder;
        else throw std::runtime_error("unknown Workshop root variable");
        if (word.size() > max_script_bytes) throw std::runtime_error("oversized particle folder");
        at = end + 1;
    }
    const auto slash = word.find('/');
    if (slash == std::string::npos || slash + 1 == word.size() || word[slash + 1] == '/' ||
        word.find_first_of(":*?\"<>|") != std::string::npos ||
        std::ranges::any_of(word, [](unsigned char ch) { return ch <= 32 || ch >= 127; }))
        throw std::runtime_error("expected item ID and a relative particle folder");
    const auto id = workshop_id(std::string_view(word).substr(0, slash));
    fs::path folder;
    for (const auto& segment : fs::path(word.substr(slash + 1))) {
        if (segment == "." || segment == "..") throw std::runtime_error("invalid particle folder segment");
        if (!segment.empty()) folder /= segment;
    }
    if (folder.empty() || folder.generic_string().size() > 150)
        throw std::runtime_error("invalid particle folder length");

    // A package can itself be mounted by a directory junction. Keep its effects
    // inside that physical package, but return the logical path used by C3D.
    auto item = media / mount / id;
    if (id != owner) {
        item = media / "workshop_wip" / id;
        if (!fs::is_directory(item)) item = media / "workshop_subscribed" / id;
    }
    bool found = false;
    for (const auto* file : {"particlesystems.ini", "particleeffects.ini"}) {
        if (!fs::exists(item / folder / file)) continue;
        if (regular_asset(item, folder / file).empty())
            throw std::runtime_error("invalid or escaped Workshop particle file in " + word);
        found = true;
    }
    if (!found) throw std::runtime_error("missing Workshop particle definitions in " + word);
    return {item / folder, id + "_"};
}

std::pair<fs::path, fs::path> mesh_location(
    std::istream& row, const fs::path& package, const fs::path& media) {
    auto reference = operand(row);
    std::replace(reference.begin(), reference.end(), '\\', '/');
    const fs::path mesh(std::u8string(reference.begin(), reference.end()));
    auto extension = mesh.extension().string();
    upper_ascii(extension);
    if (!safe_relative(mesh) || reference.find(':') != std::string::npos || extension != ".NMF")
        throw std::runtime_error("expected a relative .nmf path");
    fs::path root = package;
    auto relative = mesh.lexically_normal();
    if (const auto family = stock_family(relative);
        !family.empty() && !stock_family(package.lexically_relative(media)).empty()) {
        const auto asset = media / relative;
        // The package and the shipped vehicle families can be directory junctions.
        root = media / family;
        if (safe_relative(asset.lexically_relative(package))) root = package;
        relative = asset.lexically_relative(root);
    }
    return {root, relative};
}

std::string animation_role(std::string_view token) {
    if (token == "$MOVEMENT_ANIM") return "movement";
    if (token == "$WORKING_ANIM") return "working";
    if (token == "$LANDING_GEAR_ANIM") return "landingGear";
    if (token == "$GARBAGE_LOADING_ANIM") return "loading";
    if (token == "$GARBAGE_UNLOADING_ANIM") return "unloading";
    if (token == "$GARBAGE_UNLOADING_ANIM2") return "unloading2";
    return {};
}

VehicleMotionAnimation read_animation(
    std::istream& row, std::string_view role, const fs::path& package, const fs::path& media) {
    auto [root, relative] = mesh_location(row, package, media);
    VehicleMotionAnimation animation;
    if (role == "movement") {
        row >> std::ws;
        if (!row.eof()) animation.rate = number(row);
        if (animation.rate < 0) throw std::runtime_error("negative movement rate");
    } else if (role == "working") {
        animation.offset_forward = number(row);
        animation.offset_backward = number(row);
    }
    animation.mesh_path = regular_asset(root, relative);
    animation.clip_path = regular_asset(root, relative.replace_extension(".naf"));
    if (animation.mesh_path.empty() || animation.clip_path.empty())
        throw std::runtime_error("missing or escaped animation mesh or same-basename .naf");
    return animation;
}

VehicleJoint read_joint(std::istream& row, const fs::path& package, const fs::path& media) {
    const auto [root, relative] = mesh_location(row, package, media);
    VehicleJoint joint{regular_asset(root, relative), number(row), number(row)};
    if (joint.mesh_path.empty()) throw std::runtime_error("missing or escaped joint mesh");
    return joint;
}

VehicleMotionKind vehicle_kind(std::string_view name) {
    if (name == "VEHICLETYPE_ROAD") return VehicleMotionKind::Road;
    if (name == "VEHICLETYPE_RAIL_LOCOMOTIVE") return VehicleMotionKind::RailLocomotive;
    if (name == "VEHICLETYPE_RAIL_VAGON") return VehicleMotionKind::RailWagon;
    if (name.starts_with("VEHICLETYPE_") && name.size() > std::string_view("VEHICLETYPE_").size())
        return VehicleMotionKind::Other;
    return VehicleMotionKind::Unsupported;
}

void parse_light_point(std::istream& row, std::string_view token, std::vector<VehicleMotionBlinker>& points) {
    if (points.size() >= max_light_points) throw std::runtime_error("too many vehicle light points");
    VehicleMotionBlinker point{number(row), number(row), number(row)};
    if (token == "$LIGHT_BLINKER" || token == "$LIGHT_BLINKER_TRAILER") {
        row >> std::ws;
        if (!row.eof()) point.phase = number(row);
        point.trailer = token == "$LIGHT_BLINKER_TRAILER";
    }
    points.push_back(point);
}

void derive_blinkers(std::vector<VehicleMotionBlinker>& target,
    const std::vector<VehicleMotionBlinker>& lights, float phase, bool trailer) {
    for (auto point : lights) {
        point.x += point.x <= 0 ? -.1f : .1f;
        point.phase = phase;
        point.trailer = trailer;
        point.derived = true;
        target.push_back(point);
    }
}

void diagnostic(VehicleMotionScript& result, const fs::path& file, unsigned line, std::string_view message) {
    if (result.diagnostics.size() >= max_diagnostics) return;
    const auto path = file.u8string();
    std::string location(path.begin(), path.end());
    if (line) location += ":" + std::to_string(line);
    result.diagnostics.push_back(location + ": " + std::string(message));
}
}

VehicleMotionScript read_vehicle_motion_script(const fs::path& vehicle_script, const fs::path& media_root) {
    VehicleMotionScript result;
    try {
        const auto script = fs::absolute(vehicle_script).lexically_normal();
        const auto package = script.parent_path();
        const auto media = fs::absolute(media_root.empty() ? fs::path(".") : media_root).lexically_normal();
        if (regular_asset(package, script.filename()).empty())
            throw std::runtime_error("missing or escaped vehicle script");
        std::istringstream input(read_script(script));
        std::vector<VehicleMotionBlinker> blinkers, front_lights, rear_lights;
        unsigned line_number = 0;
        for (std::string line; std::getline(input, line);) {
            ++line_number;
            // A Core directive consumes the entire physical line, including
            // any trailing words. Only stock tokens accept inline comments.
            auto first = line.find_first_not_of(" \t");
            if (first == std::string::npos) continue;
            auto prefix = line.substr(first, 6);
            upper_ascii(prefix);
            if (prefix != "$CORE.") strip_comment(line);
            std::istringstream row(std::move(line));
            std::string token;
            if (!(row >> token)) continue;
            upper_ascii(token);
            if (token == "$END" || token == "END") break;

            try {
                if (token == "$TYPE") {
                    result.type = operand(row);
                    upper_ascii(result.type);
                    result.kind = vehicle_kind(result.type);
                } else if (token == "$NAME") {
                    if (row >> std::ws && !row.eof()) result.name = operand(row);
                } else if (token == "$NAME_STR") {
                    result.name = name_string(row);
                } else if (token == "$RESOURCE_TRANSPORT_TYPE") {
                    result.transport = operand(row);
                    upper_ascii(result.transport);
                } else if (token == "$RESOURCE_CAPACITY") {
                    if (row >> std::ws && !row.eof()) {
                        const auto value = number(row);
                        if (value < 0) throw std::runtime_error("negative resource capacity");
                        result.capacity = value;
                    }
                } else if (token == "$RESOURCE_ALLOW_ONLY") {
                    if (result.allowed_resources.size() >= max_definition_references)
                        throw std::runtime_error("too many resource filters for the preview");
                    result.allowed_resources.push_back(operand(row));
                } else if (token == "$TRAINSET" || token == "$TRAINSET_REVERSE") {
                    if (result.members.size() >= max_definition_references)
                        throw std::runtime_error("too many trainset members for the preview");
                    result.members.push_back({operand(row), token == "$TRAINSET_REVERSE"});
                } else if (token == "$JOINT") {
                    result.joint = read_joint(row, package, media);
                } else if (token == "$TRAINGROUP_LOCOMOTIVE_STEAM") {
                    result.steam = true;
                } else if (token == "$MOVEMENT_SPEED") {
                    const auto value = number(row);
                    if (value < 0) throw std::runtime_error("negative movement speed");
                    result.speed_kmh = value;
                } else if (token == "$CORE.ADD_PARTICLE_EFFECTS") {
                    if (result.particle_folders.size() >= max_definition_references)
                        throw std::runtime_error("too many particle folders for the preview");
                    result.particle_folders.push_back(particle_folder(row, package, media));
                } else if (token == "$PARTICLE_MOVEMENT" || token == "$PARTICLE_MOVEMENT_JOINT" ||
                           token == "$CORE.MOVING_PARTICLE" || token == "$CORE.MOVING_PARTICLE_JOINT") {
                    if (result.particles.size() >= max_particles)
                        throw std::runtime_error("too many movement emitters for the preview");
                    const bool joint = token.ends_with("_JOINT");
                    result.particles.push_back(token.starts_with("$CORE.") ?
                        moving_particle(row, joint) : read_particle(row, joint));
                } else if (token == "$LIGHT_BLINKER" || token == "$LIGHT_BLINKER_TRAILER") {
                    parse_light_point(row, token, blinkers);
                } else if (token == "$LIGHT_FORWARD") {
                    parse_light_point(row, token, front_lights);
                } else if (token == "$LIGHT_BACKWARD") {
                    parse_light_point(row, token, rear_lights);
                } else if (token == "$TRAIN_BBOX_FORWARD_CORRECTION") {
                    result.train.forward_bbox_correction = number(row);
                } else if (token == "$TRAIN_BBOX_BACKWARD_CORRECTION") {
                    result.train.backward_bbox_correction = number(row);
                } else if (token == "$TRAIN_FORWARD_AXIS_DISTANCE") {
                    result.train.forward_axis_distance = number(row);
                } else if (token == "$TRAIN_BACKWARD_AXIS_DISTANCE") {
                    result.train.backward_axis_distance = number(row);
                } else if (auto role = animation_role(token); !role.empty()) {
                    auto animation = read_animation(row, role, package, media);
                    result.animations.insert_or_assign(std::move(role), std::move(animation));
                }
            } catch (const std::runtime_error& error) {
                diagnostic(result, script, line_number, token + " " + error.what());
            }
        }

        if (result.kind == VehicleMotionKind::Unsupported) {
            diagnostic(result, script, 0, "missing or invalid vehicle $TYPE");
            return result;
        }
        if (result.kind == VehicleMotionKind::Road) {
            result.has_forward_lights = !front_lights.empty();
            if (blinkers.empty()) {
                derive_blinkers(blinkers, front_lights, 0, false);
                derive_blinkers(blinkers, rear_lights, std::numbers::pi_v<float>, result.joint.has_value());
            }
            result.blinkers = std::move(blinkers);
        }
        if (const auto movement = result.animations.find("movement"); movement != result.animations.end())
            result.animation = movement->second;
        result.mesh_path = regular_asset(package, "main.nmf");
        result.material_path = regular_asset(package, "material.mtl");
        if (result.mesh_path.empty()) diagnostic(result, script, 0, "missing or escaped main.nmf");
        if (result.material_path.empty()) diagnostic(result, script, 0, "missing or escaped material.mtl");
        result.cargo = read_vehicle_cargo(script, result.diagnostics);
    } catch (const std::runtime_error& error) {
        diagnostic(result, vehicle_script, 0, error.what());
    }
    return result;
}

}
