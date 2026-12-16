#include "vehicle_motion_script.h"

#include <algorithm>
#include <charconv>
#include <cmath>
#include <fstream>
#include <iomanip>
#include <sstream>
#include <stdexcept>
#include <string_view>

namespace native_viewer {
namespace {
namespace fs = std::filesystem;

constexpr std::size_t max_script_bytes = 512 * 1024;
constexpr std::size_t max_particles = 16;
constexpr std::size_t max_diagnostics = 80;

void upper_ascii(std::string& value) {
    for (char& ch : value)
        if (ch >= 'a' && ch <= 'z') ch = static_cast<char>(ch - 'a' + 'A');
}

void strip_comment(std::string& line) {
    bool quoted = false;
    for (std::size_t i = 0; i + 1 < line.size(); ++i) {
        if (line[i] == '"') quoted = !quoted;
        if (!quoted && line[i] == '/' && line[i + 1] == '/') {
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

float number(std::istream& row) {
    auto text = operand(row);
    std::replace(text.begin(), text.end(), ',', '.');
    if (text.starts_with('+')) text.erase(0, 1);
    float value{};
    const auto [end, error] = std::from_chars(text.data(), text.data() + text.size(), value);
    if (error != std::errc{} || end != text.data() + text.size() || !std::isfinite(value))
        throw std::runtime_error("invalid numeric operand");
    return value;
}

bool safe_relative(const fs::path& path) {
    return !path.empty() && !path.has_root_path()
        && std::ranges::none_of(path, [](const fs::path& part) { return part == ".."; });
}

bool vehicle_family(const fs::path& part) {
    return part == "vehicles" || part == "trains";
}

fs::path stock_family(const fs::path& relative) {
    if (!safe_relative(relative)) return {};
    auto component = relative.begin();
    if (vehicle_family(*component)) return *component;
    const auto pack = component->generic_u8string();
    const bool expansion = pack.size() == 4 && (pack.starts_with(u8"dlc") || pack.starts_with(u8"elc"))
        && pack[3] >= u8'0' && pack[3] <= u8'9';
    const auto root = *component++;
    if ((expansion || root == "cwc") && component != relative.end() && vehicle_family(*component))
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

VehicleMotionAnimation movement_animation(std::istream& row, const fs::path& package, const fs::path& media) {
    auto reference = operand(row);
    std::replace(reference.begin(), reference.end(), '\\', '/');
    const fs::path mesh(std::u8string(reference.begin(), reference.end()));
    auto extension = mesh.extension().string();
    upper_ascii(extension);
    if (!safe_relative(mesh) || reference.find(':') != std::string::npos || extension != ".NMF")
        throw std::runtime_error("expected a relative .nmf path");
    VehicleMotionAnimation animation;
    row >> std::ws;
    if (!row.eof()) animation.rate = number(row);
    if (animation.rate < 0) throw std::runtime_error("negative movement rate");

    fs::path root = package;
    fs::path relative = mesh;
    if (const auto family = stock_family(mesh);
        !family.empty() && !stock_family(package.lexically_relative(media)).empty()) {
        const auto asset = media / mesh;
        // The package and the shipped vehicle families can be directory junctions.
        root = media / family;
        if (safe_relative(asset.lexically_relative(package))) root = package;
        relative = asset.lexically_relative(root);
    }
    animation.mesh_path = regular_asset(root, relative);
    animation.clip_path = regular_asset(root, relative.replace_extension(".naf"));
    if (animation.mesh_path.empty() || animation.clip_path.empty())
        throw std::runtime_error("missing or escaped movement mesh or same-basename .naf");
    return animation;
}

VehicleMotionKind vehicle_kind(std::string name) {
    upper_ascii(name);
    if (name == "VEHICLETYPE_ROAD") return VehicleMotionKind::Road;
    if (name == "VEHICLETYPE_RAIL_LOCOMOTIVE") return VehicleMotionKind::RailLocomotive;
    if (name == "VEHICLETYPE_RAIL_VAGON") return VehicleMotionKind::RailWagon;
    return VehicleMotionKind::Unsupported;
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
        unsigned line_number = 0;
        for (std::string line; std::getline(input, line);) {
            ++line_number;
            strip_comment(line);
            std::istringstream row(std::move(line));
            std::string token;
            if (!(row >> token)) continue;
            upper_ascii(token);
            if (token == "$END" || token == "END") break;

            try {
                if (token == "$TYPE") {
                    result.kind = vehicle_kind(operand(row));
                } else if (token == "$TRAINGROUP_LOCOMOTIVE_STEAM") {
                    result.steam = true;
                } else if (token == "$MOVEMENT_SPEED") {
                    const auto value = number(row);
                    if (value < 0) throw std::runtime_error("negative movement speed");
                    result.speed_kmh = value;
                } else if (token == "$PARTICLE_MOVEMENT" || token == "$PARTICLE_MOVEMENT_JOINT") {
                    if (result.particles.size() >= max_particles)
                        throw std::runtime_error("too many movement emitters for the preview");
                    result.particles.push_back({
                        operand(row), number(row), number(row), number(row), token == "$PARTICLE_MOVEMENT_JOINT"
                    });
                } else if (token == "$MOVEMENT_ANIM") {
                    result.animation = movement_animation(row, package, media);
                } else if (token == "$TRAIN_BBOX_FORWARD_CORRECTION") {
                    result.train.forward_bbox_correction = number(row);
                } else if (token == "$TRAIN_BBOX_BACKWARD_CORRECTION") {
                    result.train.backward_bbox_correction = number(row);
                } else if (token == "$TRAIN_FORWARD_AXIS_DISTANCE") {
                    result.train.forward_axis_distance = number(row);
                } else if (token == "$TRAIN_BACKWARD_AXIS_DISTANCE") {
                    result.train.backward_axis_distance = number(row);
                }
            } catch (const std::runtime_error& error) {
                diagnostic(result, script, line_number, token + " " + error.what());
            }
        }

        if (result.kind == VehicleMotionKind::Unsupported) {
            diagnostic(result, script, 0, "missing or unsupported road/rail $TYPE");
            return result;
        }
        result.mesh_path = regular_asset(package, "main.nmf");
        result.material_path = regular_asset(package, "material.mtl");
        if (result.mesh_path.empty()) diagnostic(result, script, 0, "missing or escaped main.nmf");
        if (result.material_path.empty()) diagnostic(result, script, 0, "missing or escaped material.mtl");
    } catch (const std::runtime_error& error) {
        diagnostic(result, vehicle_script, 0, error.what());
    }
    return result;
}

}
