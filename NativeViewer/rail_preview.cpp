#include "rail_preview.h"
#include "rail_preview_descriptors.h"
#include "rail_class_equipment.h"
#include "rail_structure_preview.h"
#include "preview_nmf_validation.h"
#include "terrain_scene.h"
#include "vehicle_preview.h"
#include "registry/offline_content.h"
#include "builder/core/builder_constants.h"
#include "builder/families/rail/rail_geometry.h"
#include "builder/families/rail/rail_structure.h"
#include "builder/families/rail/rail_metro_walls.h"
#include <algorithm>
#include <cmath>
#include <cctype>
#include <limits>
#include <map>
#include <mutex>
#include <stdexcept>

namespace native_viewer {
namespace {
namespace constants = wo_infrastructure::builder::builder_core::constants;
namespace geo = wo_infrastructure::builder::builder_core::family::rail::geometry;
namespace structures = wo_infrastructure::builder::builder_core::family::rail::structure;
namespace rules = wo_infrastructure::builder::builder_core::family::rail::rules;
namespace metro = wo_infrastructure::builder::builder_core::family::rail::metro_walls;
namespace core = wo_infrastructure::builder::builder_core;
constexpr float pi = 3.14159265358979323846f;
thread_local const constants::Table* active_constants{};
const constants::Table* current_constants() noexcept { return active_constants; }
std::mutex prepare_mutex;

// Single 10 m Monorail power pillar. The NMF foundation sits at local Y=0,
// its seat is at Y=10, and building.ini places the guideway at Y=11.75.
constexpr float monorail_tower_guideway_height = 11.75f;

std::optional<RoadPreviewAccessory> monorail_endpoint_tower(const std::filesystem::path& media_root) {
    const auto pack = media_root / "workshop_wip/9000000045";
    const auto building = pack / "mr_power_single_10";
    RoadPreviewAccessory tower;
    tower.mesh_path = building / "custom.nmf";
    tower.material_path = building / "custom.mtl";
    const auto available = [](const std::filesystem::path& path) {
        std::error_code error;
        return std::filesystem::is_regular_file(path, error);
    };
    if (!available(tower.mesh_path) || !available(tower.material_path)) return std::nullopt;
    const auto textures = pack / "mr_power_shared/textures";
    for (const auto* name : {"mpp_concrete_d.dds", "mpp_concrete_s.dds", "mpp_concrete_n.dds",
                            "mpp_neutral_white.dds", "mpp_flat_n.dds"})
        if (!available(textures / name)) return std::nullopt;
    try {
        validate_preview_nmf(tower.mesh_path);
    } catch (const std::runtime_error&) {
        return std::nullopt;
    }
    return tower;
}

std::wstring preview_train_family(const reg::RailClassDefinition& profile) {
    const auto id = reg::NormalizeCatalogueKey(profile.internalName);
    if (id == L"conventional_wood" || id == L"conventional_concrete") return L"CONVENTIONAL";
    for (const auto* family : {L"NARROW_GAUGE", L"HSR", L"METRO", L"MAGLEV", L"MONORAIL"})
        if (id == reg::NormalizeCatalogueKey(family)) return family;
    for (const auto& group : profile.vehicleGroups)
        for (const auto* family : {L"CONVENTIONAL", L"NARROW_GAUGE", L"HSR", L"METRO", L"MAGLEV", L"MONORAIL"})
            if (group == family) return family;
    return {};
}

std::wstring preview_train_variant(const reg::RailClassDefinition& profile, rules::PowerMode power) {
    auto family = preview_train_family(profile);
    if (power != rules::PowerMode::None && (family == L"CONVENTIONAL" || family == L"NARROW_GAUGE"))
        family += L"_E";
    return family;
}

void append_preview_train(RoadPreviewData& result, const std::filesystem::path& train_root,
    const std::filesystem::path& media_root, const reg::RailClassDefinition& profile, rules::PowerMode power,
    const RailPreviewCourse& course, float track_height, std::optional<float> beam_top, bool full_monorail,
    std::optional<float> approach_station, float track_offset, bool reverse_direction = false) {
    const auto family = preview_train_variant(profile, power);
    if (family.empty()) return;
    const auto directory = train_root / family;
    VehiclePreviewPart head;
    head.mesh_path = directory / "main.nmf";
    head.material_path = directory / "material.mtl";
    if (!std::filesystem::is_regular_file(head.mesh_path) || !std::filesystem::is_regular_file(head.material_path)) {
        result.diagnostics.push_back("Missing preview train in " + directory.string());
        return;
    }
    std::vector<VehiclePreviewPart> parts{head};
    if (full_monorail) {
        if (auto consist = load_eps_p30_preview(directory, media_root)) parts = std::move(consist->parts);
    }
    // The tunnel camera faces the negative-Z portal. Keep the nose near that entrance.
    const float station = approach_station.value_or(result.rail_tunnel_scene ? std::min(0.f, 2.f - result.length * .5f) : 0.f);
    std::map<std::filesystem::path, float> tire_bottoms;
    std::vector<RoadPreviewAccessory> cars;
    for (const auto& part : parts) {
        float origin_y = track_height;
        if (family == L"MONORAIL" && beam_top) {
            auto [bottom, inserted] = tire_bottoms.try_emplace(part.mesh_path, std::numeric_limits<float>::infinity());
            if (inserted) {
                try {
                    for (const auto& mesh_part : read_preview_nmf_parts(part.mesh_path))
                        if (mesh_part.name.starts_with("tire"))
                            bottom->second = std::min(bottom->second, mesh_part.minimum.y);
                } catch (const std::runtime_error&) {
                    return;
                }
                if (!std::isfinite(bottom->second)) return;
            }
            origin_y = *beam_top - bottom->second;
        }
        const auto frame = course.at(station + (reverse_direction ? -part.z : part.z));
        RoadPreviewAccessory car;
        car.id = family == L"MONORAIL" ? "monorail_eps_p30_" + std::to_string(cars.size()) : "rail_preview_train";
        if (reverse_direction) car.id += "_opposite";
        car.mesh_path = part.mesh_path;
        car.material_path = part.material_path;
        car.mirror_x = part.mirror_x;
        car.x = frame.x + track_offset;
        car.y = origin_y;
        car.z = frame.z;
        car.yaw_degrees = frame.yaw * 180.f / pi + part.yaw_degrees +
            (result.rail_tunnel_scene || reverse_direction ? 180.f : 0.f);
        car.shader_profile = ModelShaderProfile::Vehicle;
        car.static_vehicle = true;
        cars.push_back(std::move(car));
    }
    for (auto& car : cars) result.accessories.push_back(std::move(car));
}

void append_track_motion_route(RoadPreviewData& result, const RailPreviewCourse& course,
    std::size_t track_index, float track_offset, float wheel_height, bool reverse_direction) {
    PreviewRoute route;
    route.id = "rail_track_" + std::to_string(track_index);
    route.points.reserve(course.samples.size());
    for (const auto& frame : course.samples) {
        route.points.push_back({frame.x + std::cos(frame.yaw) * track_offset, wheel_height,
            frame.z - std::sin(frame.yaw) * track_offset});
    }
    if (reverse_direction) std::reverse(route.points.begin(), route.points.end());
    result.motion_routes.push_back(std::move(route));
}

RoadPreviewLayer layer(const RailPreviewAssetLookup& assets, void* material,
    std::string id, SurfaceShaderProfile shader, bool ground = true) {
    if (!material) throw std::runtime_error("Rail layer has no material: " + id);
    const auto& descriptor = assets.asset(material);
    RoadPreviewLayer result;
    result.id = std::move(id); result.material_path = descriptor.absolutePath;
    result.material_is_texture = descriptor.kind == reg::AssetKind::Texture;
    result.texture_rotation_degrees = descriptor.textureRotationDegrees.value_or(0);
    result.shader_profile = shader; result.native_uv = true; result.road_user_surface = ground;
    return result;
}
RoadPreviewVertex vertex(float x, float y, float z, float u, float v,
    geo::V3 normal = {0,1,0}, geo::V3 tangent = {1,0,0}) {
    return {x,y,z,u,v,tangent.x,tangent.z,normal.x,normal.y,normal.z,tangent.y,1};
}
void join_strip(RoadPreviewLayer& output, bool reverse = false) {
    if (output.vertices.size() < 4) return;
    const auto a = static_cast<std::uint32_t>(output.vertices.size() - 4);
    if (reverse) output.indices.insert(output.indices.end(), {a,a+2,a+1,a+1,a+2,a+3});
    else output.indices.insert(output.indices.end(), {a,a+1,a+2,a+1,a+3,a+2});
}
bool disabled(const reg::CatalogueAssetRegistry& catalogue, const reg::RailClassDefinition& profile,
    const wchar_t* key, const wchar_t* family) {
    const auto selector = profile.assetSelectors.find(key);
    if (selector == profile.assetSelectors.end()) return false;
    const auto* record = catalogue.Find(family, selector->second);
    return record && reg::NormalizeCatalogueKey(record->internalName) == L"disabled";
}
geo::V3 normalize(geo::V3 value) {
    const auto length = std::sqrt(value.x*value.x + value.y*value.y + value.z*value.z);
    return length > 0 ? geo::V3{value.x/length,value.y/length,value.z/length} : geo::V3{0,1,0};
}

struct BasicRailSpecimen {
    float track_offset{}, crossover_end{}, signal_station{}, train_station{}, length{};
};

BasicRailSpecimen basic_rail_specimen(const reg::RailClassDefinition& profile, rules::PowerMode power,
    const std::filesystem::path& train_root, const reg::RailBridgeDefinitionData* guideway,
    const RailPreviewAssetLookup& assets) {
    const auto train = RailDescriptors::read_native_mesh_bounds(train_root / preview_train_variant(profile, power) / "main.nmf");
    const float train_width = train ? train->maximum.x - train->minimum.x : 0.f;
    float separation = std::max({profile.trackWidthMeters * 1.65f + .2f, profile.gaugeMeters + 1.5f, train_width + .8f});
    if (profile.placementMode == reg::RailPlacementMode::Metro)
        separation = std::max(separation, profile.metroGeometry.wallOffsetMeters * 2.f + .7f);
    if (guideway) {
        separation = std::max(separation, profile.trackWidthMeters + 2.5f);
        if (guideway->primary) {
            // Leave room for daylight between the two solid diagonals and
            // the main beams. At ordinary rail spacing they merge into a slab.
            if (const auto& bounds = assets.asset(guideway->primary).meshLocalBounds)
                separation = std::max(separation, (bounds->maximum.x - bounds->minimum.x) * 4.25f);
        }
    }

    BasicRailSpecimen result;
    result.track_offset = separation * .5f;
    if (!guideway || guideway->allowSplitAndMerge) {
        // A cubic with zero slope at each turnout has endpoint curvature
        // 1.5 * separation / half-length squared. Keep the fixture compact
        // when a draft specifies a very large minimum radius.
        const float radius = guideway ? profile.bridgeMinimumCurveRadiusMeters.value_or(profile.minimumCurveRadiusMeters)
            : profile.minimumCurveRadiusMeters;
        result.crossover_end = std::clamp(std::sqrt(1.5f * separation * std::max(0.f, radius)), 14.f, 36.f);
    }
    result.signal_station = result.crossover_end > 0.f ? result.crossover_end + 4.f : 9.f;
    const float approach_clearance = result.signal_station + 3.f;
    result.train_station = -approach_clearance - (train ? train->maximum.z : 10.f);
    const float train_length = train ? train->maximum.z - train->minimum.z : 20.f;
    const float framed_length = std::max(guideway ? 80.f : 72.f, 2.f * (approach_clearance + train_length + 2.f));
    result.length = framed_length + 2.f * rail_class_tail_extension_meters;
    return result;
}

void append_basic_rail_signals(RoadPreviewData& result, const RailDescriptors& assets,
    const reg::RailClassDefinition& profile, const reg::CatalogueAssetRegistry& catalogue,
    const BasicRailSpecimen& specimen, float track_height) {
    const auto* signals = catalogue.RailSignals();
    if (!signals) return;
    const float lateral = specimen.track_offset + profile.signalPostLateralMeters.value_or(2.f);
    if (signals->chainSignal && signals->chainSignal->model) {
        append_preview_rail_signal(result, assets, *signals->chainSignal, "rail_signal_chain_left",
            L"blue", -lateral, track_height, specimen.signal_station, 0.f);
        append_preview_rail_signal(result, assets, *signals->chainSignal, "rail_signal_chain_right",
            L"blue", lateral, track_height, -specimen.signal_station, 180.f);
    }
    if (signals->railSignal) {
        const bool has_chain = signals->chainSignal && signals->chainSignal->model;
        // The beam-mounted brackets point inward at these two approach yaws.
        const float station = has_chain ? -specimen.signal_station : specimen.signal_station;
        append_preview_rail_signal(result, assets, *signals->railSignal, "rail_signal_regular_left",
            L"green", -lateral, track_height, station, 0.f);
        append_preview_rail_signal(result, assets, *signals->railSignal, "rail_signal_regular_right",
            L"green", lateral, track_height, -station, 180.f);
    }
}

struct CrossoverFrame {
    float center{}, slope{};
    float lateral_scale() const { return std::hypot(1.f, slope); }
};

CrossoverFrame crossover_frame(const BasicRailSpecimen& specimen, float direction, float station) {
    const float t = std::clamp((station + specimen.crossover_end) / (2.f * specimen.crossover_end), 0.f, 1.f);
    return {direction * std::lerp(-specimen.track_offset, specimen.track_offset, t * t * (3.f - 2.f * t)),
        direction * specimen.track_offset * 6.f * t * (1.f - t) / specimen.crossover_end};
}

void append_guideway_crossover(RoadPreviewData& result, const RailPreviewAssetLookup& assets,
    const reg::RailBridgeDefinitionData& bridge, const BasicRailSpecimen& specimen, float course_height) {
    const auto model = bridge.secondary ? bridge.secondary : bridge.primary;
    if (!model) return;
    const auto& bounds = assets.asset(model).meshLocalBounds;
    if (!bounds || bounds->maximum.z <= bounds->minimum.z)
        throw std::runtime_error("Guideway crossover beam has no readable length.");
    const float beam_length = bounds->maximum.z - bounds->minimum.z;
    const float beam_half_width = std::max(std::abs(bounds->minimum.x), std::abs(bounds->maximum.x));
    const float local_midpoint = (bounds->minimum.z + bounds->maximum.z) * .5f;
    const auto intervals = static_cast<unsigned>(std::ceil(2.f * specimen.crossover_end / 3.f));
    for (const float direction : {1.f, -1.f}) {
        for (unsigned i = 0; i < intervals; ++i) {
            const float z0 = std::lerp(-specimen.crossover_end, specimen.crossover_end, static_cast<float>(i) / intervals);
            const float z1 = std::lerp(-specimen.crossover_end, specimen.crossover_end, static_cast<float>(i + 1) / intervals);
            const auto start = crossover_frame(specimen, direction, z0);
            const auto end = crossover_frame(specimen, direction, z1);
            const float dx = end.center - start.center;
            const float dz = z1 - z0;
            const float yaw = std::atan2(dx, dz);
            // Overlap just enough to close the outside corner between chords.
            const float overlap = beam_half_width * std::tan(.5f * std::abs(std::atan(end.slope) - std::atan(start.slope)));
            const float scale = (std::hypot(dx, dz) + overlap * 2.f) / beam_length;
            // Keep overlapping faces at the joints and diamond off the same
            // depth plane while retaining the authored beam cross-section.
            const float lift = (direction > 0.f ? -.014f : -.035f) - (i % 2) * .006f;
            auto span = assets.model(model,
                std::string("rail_structure_crossover_") + (direction > 0.f ? "a_" : "b_") + std::to_string(i),
                (start.center + end.center) * .5f - std::sin(yaw) * local_midpoint * scale,
                course_height + lift, (z0 + z1) * .5f - std::cos(yaw) * local_midpoint * scale, yaw * 180.f / pi);
            span.axis_scale[2] = scale;
            result.accessories.push_back(std::move(span));
        }
    }
}

void append_crossover_rails(RoadPreviewData& result, const RailPreviewAssetLookup& assets,
    const reg::RailClassDefinition& profile, const geo::Tuning& tuning, const BasicRailSpecimen& specimen,
    float track_height, float texture_scale) {
    const auto section = geo::RailProfile(profile.railProfileHalfWidthMeters, profile.railProfileHeightMeters, tuning.profileU);
    const auto centres = geo::RailCentres(profile.gaugeMeters);
    const float clearance = profile.railProfileHalfWidthMeters * 2.f + .035f;
    const auto intervals = static_cast<unsigned>(std::ceil(2.f * specimen.crossover_end / .15f));
    for (const float direction : {1.f, -1.f}) {
        for (std::size_t rail = 0; rail < centres.size(); ++rail) {
            for (unsigned face = 0; face < 3; ++face) {
                auto output = layer(assets, profile.railProfileMaterial,
                    std::string("rail_profile_crossover_") + (direction > 0.f ? "a_" : "b_") +
                        std::to_string(rail) + "_" + std::to_string(face), SurfaceShaderProfile::RailTrack);
                for (unsigned i = 0; i < intervals; ++i) {
                    const float z0 = std::lerp(-specimen.crossover_end, specimen.crossover_end, static_cast<float>(i) / intervals);
                    const float z1 = std::lerp(-specimen.crossover_end, specimen.crossover_end, static_cast<float>(i + 1) / intervals);
                    const float middle = (z0 + z1) * .5f;
                    const auto frame = crossover_frame(specimen, direction, middle);
                    const float x = frame.center + centres[rail] * frame.lateral_scale();
                    // The running lines stay continuous. Leave flangeways in
                    // the diagonal rails at the turnouts and central diamond.
                    bool flangeway = false;
                    for (const float other : centres) {
                        flangeway |= std::abs(x - (specimen.track_offset + other)) < clearance ||
                            std::abs(x - (-specimen.track_offset + other)) < clearance;
                        if (direction < 0.f) {
                            const auto crossing = crossover_frame(specimen, 1.f, middle);
                            flangeway |= std::abs(x - (crossing.center + other * crossing.lateral_scale())) < clearance;
                        }
                    }
                    if (flangeway) continue;
                    for (const float z : {z0, z1}) {
                        const auto end = crossover_frame(specimen, direction, z);
                        const float lateral = end.lateral_scale();
                        for (unsigned edge = 0; edge < 2; ++edge) {
                            const auto& p = section[face * 2 + edge];
                            output.vertices.push_back(vertex(end.center + (centres[rail] + p.x) * lateral,
                                track_height - profile.railProfileHeightMeters + p.y, z, p.u,
                                (z + result.length * .5f) * texture_scale, {0, 1, 0},
                                p.sideFace ? geo::V3{0, -1, 0} : geo::V3{1.f / lateral, 0, -end.slope / lateral}));
                        }
                    }
                    join_strip(output, face != 2);
                }
                if (!output.indices.empty()) result.layers.push_back(std::move(output));
            }
        }
    }
}

void append_crossover_ballast(RoadPreviewData& result, const RailPreviewAssetLookup& assets, void* material,
    const reg::RailClassDefinition& profile, const BasicRailSpecimen& specimen, float texture_scale) {
    auto output = layer(assets, material, "rail_ballast_crossover", SurfaceShaderProfile::RailBallast);
    const float half_width = specimen.track_offset - profile.trackWidthMeters * .5f;
    for (const float z : {-specimen.crossover_end, -specimen.crossover_end + 1.f,
                          specimen.crossover_end - 1.f, specimen.crossover_end}) {
        const float blend = std::clamp(specimen.crossover_end - std::abs(z), 0.f, 1.f);
        const float y = std::lerp(profile.ballastEdgeHeightMeters + .003f, profile.ballastHeightMeters, blend);
        output.vertices.push_back(vertex(half_width, y, z, 1.f, (z + result.length * .5f) * texture_scale));
        output.vertices.push_back(vertex(-half_width, y, z, 0.f, (z + result.length * .5f) * texture_scale));
        join_strip(output);
    }
    result.layers.push_back(std::move(output));
}

void append_crossover_wires(RoadPreviewData& result, const RoadPreviewLayer& main_wire, const BasicRailSpecimen& specimen) {
    // Sample the lower/upper line from an outside mast and turn both run-outs
    // in the same orientation as the two cloned main track spans.
    if (main_wire.vertices.size() < 4) return;
    auto wire = main_wire;
    wire.id = "rail_catenary_wire_crossover";
    wire.vertices.clear();
    wire.indices.clear();
    const auto intervals = static_cast<unsigned>(std::ceil(2.f * specimen.crossover_end));
    for (const float direction : {1.f, -1.f}) {
        const auto first = wire.vertices.size();
        for (unsigned i = 0; i <= intervals; ++i) {
            const float t = static_cast<float>(i) / intervals;
            const float z = std::lerp(-specimen.crossover_end, specimen.crossover_end, t);
            const auto frame = crossover_frame(specimen, direction, z);
            const float blend = (1.f - frame.center / specimen.track_offset) * .5f;
            for (unsigned edge = 0; edge < 2; ++edge) {
                const auto& start = main_wire.vertices[edge];
                const auto& end = main_wire.vertices[main_wire.vertices.size() - 2 + edge];
                const float offset = std::lerp(-(end.x + specimen.track_offset), start.x + specimen.track_offset, blend);
                auto point = start;
                point.x = frame.center + offset;
                point.z = z;
                point.v = t * 2.f;
                // A small vertical separation prevents coincident faces at the diamond.
                if (direction < 0.f) point.y += .035f * 4.f * t * (1.f - t);
                wire.vertices.push_back(point);
            }
            if (wire.vertices.size() > first + 2) join_strip(wire);
        }
    }
    result.layers.push_back(std::move(wire));
}

void duplicate_basic_rail_track(RoadPreviewData& result, const RailPreviewAssetLookup& assets,
    const reg::RailClassDefinition& profile, const reg::RailSurfaceAssets& surfaces, const BasicRailSpecimen& specimen) {
    const auto layer_count = result.layers.size();
    for (std::size_t i = 0; i < layer_count; ++i) {
        auto& left = result.layers[i];
        auto right = left;
        right.id += "_right";
        for (auto& v : left.vertices) v.x -= specimen.track_offset;
        for (auto& v : right.vertices) {
            v.x = specimen.track_offset - v.x;
            v.z = -v.z;
            v.normal_x = -v.normal_x;
            v.normal_z = -v.normal_z;
            v.tangent_x = -v.tangent_x;
            v.tangent_z = -v.tangent_z;
        }
        result.layers.push_back(std::move(right));
    }
    const auto model_count = result.accessories.size();
    for (std::size_t i = 0; i < model_count; ++i) {
        auto& left = result.accessories[i];
        if (specimen.crossover_end > 0.f && left.id.starts_with("rail_sleeper_") &&
            std::abs(left.z) <= specimen.crossover_end - 1.f) {
            // A scissors crossing uses long switch timbers, so neither the
            // running line sleepers nor angled crossover sleepers intersect.
            const auto match = std::find_if(surfaces.sleeperMeshes.begin(), surfaces.sleeperMeshes.end(), [&](void* model) {
                return assets.asset(model).absolutePath == left.mesh_path;
            });
            const float width = specimen.track_offset * 2.f;
            if (match != surfaces.sleeperMeshes.end()) {
                if (const auto& bounds = assets.asset(*match).meshLocalBounds; bounds && bounds->maximum.x > bounds->minimum.x) {
                    left.axis_scale[0] = 1.f + width / (bounds->maximum.x - bounds->minimum.x);
                    left.x = -(bounds->maximum.x + bounds->minimum.x) * left.axis_scale[0] * .5f;
                    continue;
                }
            }
            left.axis_scale[0] = 1.f + width / profile.trackWidthMeters;
            continue;
        }
        auto right = left;
        right.id += "_right";
        left.x -= specimen.track_offset;
        right.x = specimen.track_offset - right.x;
        right.z = -right.z;
        right.yaw_degrees += 180.f;
        result.accessories.push_back(std::move(right));
    }
    result.width += specimen.track_offset * 2.f;
}

void append_tube(RoadPreviewData& result, const RailPreviewAssetLookup& assets,
    const reg::RailDefinitionData& rail, float course_height, const std::vector<float>& stations,
    float sample_distance) {
    auto output = layer(assets, rail.surfaces.tunnelTube, "rail_tube", SurfaceShaderProfile::BridgeDeck, false);
    const auto tuning = geo::LoadTubeTuning("viewer.rail.tube");
    if (!tuning) throw std::runtime_error("Rail tunnel constants are incomplete.");
    for (std::size_t i=1;i<stations.size();++i) {
        geo::TubeSpanInput input;
        input.start={0,course_height,stations[i-1]}; input.side=input.farSide={1,0,0}; input.direction={0,0,1};
        input.length=stations[i]-stations[i-1]; input.width=rail.tunnelGeometry.tubeWidthMeters;
        input.height=rail.tunnelGeometry.tubeHeightMeters; input.unit=sample_distance;
        input.uScale=rail.tunnelGeometry.tubeTextureUScale; input.floorDrop=rail.tunnelGeometry.bottomOffsetMeters;
        input.counter=static_cast<float>(i-1); input.tuning=*tuning;
        const auto span=geo::TubeSpanVertices(input);
        const auto base=static_cast<std::uint32_t>(output.vertices.size());
        for (const auto& v:span) output.vertices.push_back(vertex(v.position.x,v.position.y,v.position.z,v.u,v.v,v.normal,v.tangent));
        for (const auto index:geo::TubeSpanOrder()) output.indices.push_back(base+index);
    }
    result.layers.push_back(std::move(output));
}
void append_metro(RoadPreviewData& result, const RailPreviewAssetLookup& assets,
    const reg::RailClassDefinition& profile,
    geo::Form form, float course_height, const std::vector<float>& stations, const std::filesystem::path& media_root,
    bool exterior_only) {
    const auto& shape=profile.metroGeometry;
    const auto dimensions=metro::ShapeOf(shape.wallOffsetMeters,shape.wallHeightMeters,shape.wallVerticalOffsetMeters,
        shape.stripLowerHeightMeters,shape.stripUpperHeightMeters,shape.stripInnerOffsetMeters,shape.stripOuterOffsetMeters,"viewer.rail.metro");
    if (!dimensions) throw std::runtime_error("Metro shape/constants are incomplete.");
    // Native 140527D20 takes the metro wall material from the fence manager's
    // first mesh (1404F3C30: fences/meshfence.mtl); 140588E60 uses BumpFences.
    // This fixed native wall has no class material selector in the registry.
    RoadPreviewLayer deck;deck.id="rail_metro_walls";deck.material_path=media_root/"fences/meshfence.mtl";
    deck.native_uv=true;deck.road_user_surface=false;deck.shader_profile=SurfaceShaderProfile::Fence;
    auto strip=layer(assets,profile.railProfileMaterial,"rail_metro_strip",SurfaceShaderProfile::RailTrack,false);
    struct Emission { RoadPreviewLayer* target; bool exterior_only; } emission{&deck, exterior_only};
    std::vector<core::NativeSample> samples;
    for (std::size_t i=1;i+1<stations.size();++i) samples.push_back({0,course_height,stations[i],1,0,stations[i]-stations.front()});
    metro::Env env;
    env.samples=samples.data(); env.count=static_cast<std::int32_t>(samples.size());
    env.start={0,course_height,stations.front()}; env.end={0,course_height,stations.back()};
    env.shape=*dimensions; env.searchPartners=false; env.context=&emission;
    env.normalize=[](void*,const core::Vec3& p){const auto v=normalize({p.x,p.y,p.z});return core::Vec3{v.x,v.y,v.z};};
    env.emit=[](void* context,metro::Stream,const metro::Vertex& v){
        const auto& output = *static_cast<Emission*>(context);
        if (output.exterior_only && v.position.x > 0.f) return;
        auto& out = *output.target;
        out.indices.push_back(static_cast<std::uint32_t>(out.vertices.size()));
        out.vertices.push_back(vertex(v.position.x,v.position.y,v.position.z,v.u,v.v,
            {v.normal.x,v.normal.y,v.normal.z},{v.tangent.x,v.tangent.y,v.tangent.z}));
    };
    const auto gates=metro::GateOf(metro::RailFamily,form,true);
    metro::MetroWallCounts counts;
    if (gates.block1&&!metro::RunWall(env,counts)) throw std::runtime_error("Metro wall generation failed.");
    // The tunnel uses Stream::Deck for strips, but still the native rail
    // material/pass. Stream storage is not a material identity.
    emission.target=&strip;
    if (gates.block2&&!metro::RunStrip(env,gates.block2Stream,counts)) throw std::runtime_error("Metro strip generation failed.");
    if (!deck.vertices.empty()) result.layers.push_back(std::move(deck));
    if (!strip.vertices.empty()) result.layers.push_back(std::move(strip));
}
}

RoadPreviewAccessory RailPreviewAssetLookup::model(void* handle,std::string id,float x,float y,float z,float yaw) const {
    const auto& mesh=asset(handle);
    RoadPreviewAccessory result;
    result.id=std::move(id); result.mesh_path=mesh.absolutePath;
    result.seasonal_material_paths=seasonal_paths(handle);
    // Seasonal catalogue props have no single material override. Match the road
    // preview's initial summer/fall binding while retaining all season variants.
    if (!result.seasonal_material_paths[1].empty()) result.material_path=result.seasonal_material_paths[1];
    else if (mesh.meshMaterialOverride) result.material_path=asset(mesh.meshMaterialOverride).absolutePath;
    if (result.material_path.empty()) throw std::runtime_error("Preview model has no material binding: " + mesh.absolutePath.string());
    result.mirror_x=mesh.meshMirrorX; result.x=x;result.y=y;result.z=z;result.yaw_degrees=yaw;
    result.shader_profile=ModelShaderProfile::Infrastructure;
    return result;
}

static RoadPreviewData assemble_rail_preview(const reg::InfrastructureDefinition& definition,
    const std::filesystem::path& config_root, const reg::CatalogueAssetRegistry& catalogue,
    const RailDescriptors& descriptors, const std::filesystem::path& media_root, const std::filesystem::path& train_root, float length,
    std::string_view requested_form, float requested_bridge_height, bool class_preview = false,
    TerrainPreset terrain = TerrainPreset::Flat, const BasicRailSpecimen* basic = nullptr,
    const SceneRailOptions* scene_segment = nullptr) {
    const float scene_curve=scene_segment?scene_segment->curve:0.f;
    const auto* rail=std::get_if<reg::RailDefinitionData>(&definition.domainData);
    const auto* bridge=std::get_if<reg::RailBridgeDefinitionData>(&definition.domainData);
    const auto& profile=*(rail?rail->railClass:bridge->railClass);
    const auto& surfaces=rail?rail->surfaces:bridge->surfaces;
    const auto form=bridge?geo::Form::Bridge:rail->tunnel?geo::Form::Tunnel:geo::Form::Ground;
    const std::string_view form_name=bridge?"bridge":rail->tunnel?"tunnel":"ground";
    if (requested_form=="surface") requested_form="ground";
    if (scene_segment && bridge && requested_form=="ground")
        throw std::invalid_argument("A raised railway needs height in metres on its first segment.");
    if (scene_segment && !bridge && requested_form=="bridge")
        throw std::invalid_argument("Use a monorail or maglev bridge definition for a railway with height.");
    if (requested_form!="auto"&&requested_form!=form_name) throw std::runtime_error("Requested rail form does not match the definition.");
    const auto class_id = reg::NormalizeCatalogueKey(profile.internalName);
    if (scene_segment && form!=geo::Form::Ground && !(bridge && (class_id==L"monorail" || class_id==L"maglev")))
        throw std::runtime_error("Scene railways support ground tracks, monorail and maglev guideways.");
    const auto supported=form==geo::Form::Bridge?reg::RailForm::Bridge:form==geo::Form::Tunnel?reg::RailForm::Tunnel:reg::RailForm::Surface;
    if (!class_preview && std::find(profile.formSupport.begin(),profile.formSupport.end(),supported)==profile.formSupport.end())
        throw std::runtime_error("Rail class does not support this form.");
    auto tuning_values=constants::Defaults();
    std::vector<reg::RegistryIssue> constant_issues;
    for (const auto& entry:reg::ReadBuilderConstantOverrides(config_root/"builder_constants.ini",constant_issues))
        if (const auto key=constants::Find(reg::OfflineUtf8(entry.key))) tuning_values.Set(*key,entry.value);
    active_constants=&tuning_values;constants::SetProvider(&current_constants,nullptr);
    struct Reset {~Reset(){constants::SetProvider(nullptr,nullptr);active_constants=nullptr;}} reset;
    const auto tuning=geo::LoadTuning("viewer.rail");
    if (!tuning) throw std::runtime_error("Rail builder constants are incomplete.");
    const float height_offset=profile.railBaseHeightMeters+profile.railProfileHeightMeters;
    // Both film scenes and editor specimens use the authored height limits.
    if (bridge && (!std::isfinite(requested_bridge_height) || requested_bridge_height <= 0 ||
        !std::isfinite(definition.structure.minHeight) || !std::isfinite(definition.structure.maximumEndHeightMeters) ||
        definition.structure.minHeight > definition.structure.maximumEndHeightMeters))
        throw std::runtime_error("Invalid rail bridge height or authored height limits.");
    const bool elevated_guideway = bridge && !class_preview && terrain == TerrainPreset::ElectricityLine &&
        (class_id == L"monorail" || class_id == L"maglev");
    const bool monorail_specimen = elevated_guideway && class_id == L"monorail" && std::abs(length - 200.f) < .001f;
    const bool fits_towers = (monorail_specimen || (basic && bridge && class_id == L"monorail")) &&
        definition.structure.minHeight <= monorail_tower_guideway_height &&
        definition.structure.maximumEndHeightMeters >= monorail_tower_guideway_height;
    const auto tower = fits_towers ? monorail_endpoint_tower(media_root) : std::nullopt;
    const float preferred_height = tower ? monorail_tower_guideway_height : requested_bridge_height;
    const float bridge_height=bridge?std::clamp(preferred_height,definition.structure.minHeight,definition.structure.maximumEndHeightMeters):0;
    const float rise = scene_segment ? scene_segment->rise : 0.f;
    const float end_height = bridge_height + rise;
    if (scene_segment && bridge && (bridge_height!=requested_bridge_height || !std::isfinite(end_height) ||
        end_height<definition.structure.minHeight-.0001f || end_height>definition.structure.maximumEndHeightMeters+.0001f))
        throw std::invalid_argument("Guideway height must be within the definition's limits of "+
            std::to_string(definition.structure.minHeight)+".."+std::to_string(definition.structure.maximumEndHeightMeters)+" m.");
    if (rise!=0) {
        const float limit = profile.bridgeMaximumSlopePercent.value_or(profile.maximumSlopePercent);
        if (!bridge || !std::isfinite(limit) || limit<=0 || std::abs(rise)>length*limit/100.f+.0001f)
            throw std::invalid_argument("Guideway exceeds the rail class grade limit of "+std::to_string(limit)+"%.");
    }
    const float course_height=height_offset+bridge_height;
    const float track_height=course_height+(bridge?bridge->trackOffset:0);
    const float half_width=profile.trackWidthMeters*.5f;
    if (!(profile.sampleDistanceMeters>0)||!(half_width>0)||!(profile.gaugeMeters>0)) throw std::runtime_error("Invalid rail profile dimensions.");
    const auto intervals=std::ceil(length/profile.sampleDistanceMeters);
    if (intervals>10000) throw std::runtime_error("Rail sample count exceeds the preview limit.");
    const auto interval_count=scene_curve!=0?
        scene_curve_intervals(length,scene_curve,profile.sampleDistanceMeters,
            std::max(half_width*tuning->ballastToeFactor,profile.gaugeMeters*.5f+profile.railProfileHalfWidthMeters)):
        std::max(class_preview?2u:1u,static_cast<unsigned>(intervals));
    std::vector<float> stations;
    for (unsigned i=0;i<=interval_count;++i) stations.push_back(-length*.5f+length*i/interval_count);
    if (scene_segment) stations.back()=length*.5f;
    // The track editor uses the level line terrain for a straight guideway
    // specimen. Keep curvedAlignment on the definition for the deck planner.
    const bool curved=bridge&&bridge->curvedAlignment&&!scene_segment&&!class_preview&&terrain!=TerrainPreset::ElectricityLine;
    const float minimum_radius=profile.bridgeMinimumCurveRadiusMeters.value_or(profile.minimumCurveRadiusMeters);
    if(curved&&(!std::isfinite(minimum_radius)||minimum_radius<=0))
        throw std::runtime_error("Invalid rail bridge minimum curve radius.");
    // About 46 degrees across the specimen, relaxed when the authored minimum is larger.
    const auto course=scene_curve!=0?RailPreviewCourse(stations,length,scene_curve):
        RailPreviewCourse(stations,curved?std::max(minimum_radius,length/.8f):0.f);
    RoadPreviewData result;result.internal_name=definition.internalName;result.length=length;result.width=profile.trackWidthMeters;
    if(scene_curve!=0&&length/std::abs(scene_curve*pi/180.f)<profile.minimumCurveRadiusMeters-.001f)
        result.diagnostics.push_back("Curve is tighter than this rail class's minimum radius of "+
            std::to_string(profile.minimumCurveRadiusMeters)+" m.");
    result.rail_scene=true;result.rail_tunnel_scene=rail&&rail->tunnel;result.bridge_scene=bridge!=nullptr;result.bridge_height=bridge_height;
    result.elevated_guideway = elevated_guideway;
    if(bridge&&!class_preview&&terrain==TerrainPreset::Bridge) {
        const auto& start=course.samples.front();
        const auto& end=course.samples.back();
        const float end_z=std::min(std::abs(start.z),std::abs(end.z));
        const float lateral_z=half_width*std::max(std::abs(std::sin(start.yaw)),std::abs(std::sin(end.yaw)));
        // The channel's plateau starts at 86% of its half-length. Account for
        // the rotated track footprint and reserve a texel of level ground on
        // the viewer's 512-sample, 1000 m heightmap before either landing.
        const float texel=terrain_preset_extent(terrain)/512.f;
        const float half_length=std::max(end_z*.5f,end_z-lateral_z-texel);
        const float landing=preview_ground_elevation+bridge_height+bridge->trackOffset;
        if(std::isfinite(landing)&&landing>0.f)
            result.rail_bridge_terrain=RailBridgeTerrain{half_length,landing};
    }
    const bool basic_guideway = basic && bridge;
    const bool rails_on=!basic_guideway&&profile.railProfileMaterial&&!disabled(catalogue,profile,L"RAIL_MATERIAL",L"rail_materials");
    const bool sleepers_on=!basic_guideway&&!surfaces.sleeperMeshes.empty()&&!disabled(catalogue,profile,L"SLEEPER_MODEL",L"sleeper_models");
    const bool ballast_on=!basic_guideway&&surfaces.ballast.normal&&!disabled(catalogue,profile,L"BALLAST_MATERIAL",L"ballast");
    if (rails_on) {
        const auto section=geo::RailProfile(profile.railProfileHalfWidthMeters,profile.railProfileHeightMeters,tuning->profileU);
        for (std::size_t side=0;side<2;++side) for (unsigned face=0;face<3;++face) {
            auto output=layer(descriptors,profile.railProfileMaterial,"rail_profile_"+std::to_string(side)+"_"+std::to_string(face),SurfaceShaderProfile::RailTrack);
            const float x=geo::RailCentres(profile.gaugeMeters)[side];
            for (const float z:stations) {
                for (unsigned edge=0;edge<2;++edge) {
                    const auto& p=section[face*2+edge];
                    output.vertices.push_back(vertex(x+p.x,track_height-profile.railProfileHeightMeters+p.y,z,p.u,
                        (z+length*.5f)*(rail?rail->textureVScale:bridge->textureVScale),{0,1,0},p.sideFace?geo::V3{0,-1,0}:geo::V3{1,0,0}));
                }
                join_strip(output,face!=2);
            }
            result.layers.push_back(std::move(output));
        }
    }
    if (ballast_on) {
        const auto shape=geo::BallastRing(*tuning);
        const auto lateral=geo::StructureLateral(track_height,form,profile.placementMode==reg::RailPlacementMode::Metro,tuning->metroBridgeLift);
        for (unsigned ribbon=0;ribbon<3;++ribbon) {
            auto output=layer(descriptors,surfaces.ballast.normal,"rail_ballast_"+std::to_string(ribbon),SurfaceShaderProfile::RailBallast);
            const auto n=normalize({tuning->ballastSlopeNormal[0],tuning->ballastSlopeNormal[1],tuning->ballastSlopeNormal[2]});
            for (const float z:stations) {
                for (unsigned edge=0;edge<2;++edge) {
                    const auto& p=shape[ribbon*2+edge];
                    const bool right=p.point==geo::Point::RightEdge||p.point==geo::Point::RightSlope;
                    const bool slope=p.point==geo::Point::RightSlope||p.point==geo::Point::LeftSlope;
                    const float x=(right?1.f:-1.f)*half_width*(slope?tuning->ballastToeFactor:1.f);
                    const float y=slope?(form==geo::Form::Ground?profile.ballastEdgeHeightMeters:track_height-height_offset+profile.ballastEdgeHeightMeters)
                        :(right?lateral.right:lateral.left)-height_offset+profile.ballastHeightMeters;
                    output.vertices.push_back(vertex(x,y,z,p.u,(z+length*.5f)*(rail?rail->textureVScale:bridge->textureVScale),
                        ribbon==0?geo::V3{0,1,0}:geo::V3{ribbon==1?n.x:-n.x,n.y,n.z},{0,0,1}));
                }
                join_strip(output,ribbon!=0);
            }
            if (ribbon==0) {
                if (sleepers_on && surfaces.sleepers.normal) {auto flat=output;flat.id="rail_sleeper_ribbon";flat.material_path=descriptors.asset(surfaces.sleepers.normal).absolutePath;
                    flat.material_is_texture=descriptors.asset(surfaces.sleepers.normal).kind==reg::AssetKind::Texture;flat.shader_profile=SurfaceShaderProfile::RailRibbon;result.layers.push_back(std::move(flat));}
                if (rails_on && surfaces.rail.normal) {auto flat=output;flat.id="rail_flat_ribbon";flat.material_path=descriptors.asset(surfaces.rail.normal).absolutePath;
                    flat.material_is_texture=descriptors.asset(surfaces.rail.normal).kind==reg::AssetKind::Texture;flat.shader_profile=SurfaceShaderProfile::RailRibbon;result.layers.push_back(std::move(flat));}
            }
            result.layers.push_back(std::move(output));
        }
    }
    if (sleepers_on && (!class_preview || profile.sleeperDistanceMeters)) {
        const auto spacing=geo::SleeperSpacing((rail?rail->sleeperDistanceMeters:bridge->sleeperDistanceMeters).value_or(profile.sleeperDistanceMeters.value_or(0)));
        if (!spacing||surfaces.sleeperMeshes.empty()) throw std::runtime_error("Rail sleeper model or spacing unavailable.");
        float carry=tuning->sleeperStart;std::size_t index=0;
        std::size_t first_ring=1;
        if(scene_segment&&(scene_curve!=0||scene_segment->chain_start>0)) {
            // The first sleeper is measured from the first profile sample.
            // Finer arc tessellation and subsequent pieces must not reset it.
            const float first=scene_segment->first_length>0?scene_segment->first_length:length;
            const double origin=first/std::ceil(first/profile.sampleDistanceMeters)+tuning->sleeperStart;
            const double remaining=origin-scene_segment->chain_start;
            carry=float(remaining<0?std::fmod(remaining,*spacing):remaining);
            if(carry<0)carry+=*spacing;
            first_ring=0;
        }
        for (std::size_t i=first_ring;i+1<stations.size();++i) {
            auto walk=geo::BeginSleepers(carry,stations[i+1]-stations[i],*spacing);float station{};
            while (geo::NextSleeper(walk,station)) {
                if (index>=4096) throw std::runtime_error("Rail sleeper count exceeds the viewer limit.");
                const auto mesh=surfaces.sleeperMeshes[geo::SleeperVariant(index,surfaces.sleeperMeshes.size())];
                auto instance=descriptors.model(mesh,"rail_sleeper_"+std::to_string(index++),0,track_height-height_offset+profile.sleeperHeightMeters,stations[i]+station);
                instance.shader_profile=ModelShaderProfile::Sleeper;
                result.accessories.push_back(std::move(instance));
            }
            carry=geo::SleeperCarry(walk);
        }
    }
    const auto power=static_cast<rules::PowerMode>(rail?rail->powerMode:bridge->powerMode);
    const auto mast_tuning=geo::LoadMastTuning("viewer.rail.catenary");
    const float mast_sample=scene_curve!=0?length/interval_count:profile.sampleDistanceMeters;
    const auto cadence=mast_tuning?geo::CadenceOf(profile.catenaryDistanceMeters,mast_sample,mast_tuning->firstFraction):std::nullopt;
    if (!basic_guideway&&cadence&&profile.catenaryOffsetMeters&&*profile.catenaryOffsetMeters>0&&
        (structures::WantsMasts(power,form)||structures::WantsWire(power,form))) {
        std::vector<core::Vec3> samples;
        for (const float z:stations) samples.push_back({0,course_height,z});
        // Keep the class's spacing, with the diamond midway between masts
        // so neither the centre of the X nor its approach signals are hidden.
        const auto first = basic ? ((interval_count + cadence->everySamples) / 2) % cadence->everySamples
                                 : cadence->firstSample;
        const auto masts=structures::PlanMasts({samples,cadence->everySamples,first,*profile.catenaryOffsetMeters},{});
        const auto selector=profile.assetSelectors.find(L"CATANARY_SET");
        const auto* record=selector==profile.assetSelectors.end()?nullptr:catalogue.Find(L"rail_catenary",selector->second);
        const auto* appearance=record?record->ResolveAppearance():nullptr;
        const auto* pole=appearance&&appearance->pole?&*appearance->pole:nullptr;
        const auto attachment=[&](const wchar_t* name)->std::optional<geo::V3>{
            if (pole) for (const auto& point:pole->wires) if (point.wire==name) return geo::V3{point.offset.x,point.offset.y,point.offset.z};
            return std::nullopt;
        };
        const auto lower=attachment(L"lower"),upper=attachment(L"upper");
        const bool wire_on=surfaces.wire.normal&&structures::WantsWire(power,form)&&lower&&upper&&!disabled(catalogue,profile,L"WIRE_MATERIAL",L"rail_wires");
        auto wire=wire_on?layer(descriptors,surfaces.wire.normal,"rail_catenary_wire",SurfaceShaderProfile::RailWire,false):RoadPreviewLayer{};
        for (std::size_t i=0;i<masts.size();++i) {
            const auto& mast=masts[i];const float yaw=geo::MastRecordYaw(mast.yaw,mast.side,mast_tuning->rightYawAdd);
            if (surfaces.pole&&structures::WantsMasts(power,form)) result.accessories.push_back(descriptors.model(surfaces.pole,"rail_mast_"+std::to_string(i),mast.position.x,mast.position.y,mast.position.z,yaw*180/pi));
            if (wire_on) {
                for (const auto& v:geo::WireStrip(static_cast<std::uint32_t>(i),*lower,*upper))
                    wire.vertices.push_back(vertex(mast.position.x+std::cos(yaw)*v.local.x+std::sin(yaw)*v.local.z,
                        mast.position.y+v.local.y,mast.position.z-std::sin(yaw)*v.local.x+std::cos(yaw)*v.local.z,v.u,v.v,geo::WireNormal(),geo::WireTangent()));
                join_strip(wire);
            }
        }
        if (!wire.indices.empty()) result.layers.push_back(std::move(wire));
    }
    if (profile.placementMode==reg::RailPlacementMode::Metro && profile.railProfileMaterial) {
        append_metro(result,descriptors,profile,form,course_height,stations,media_root,basic != nullptr);
        if (!structures::WantsMasts(power,form)&&!structures::WantsWire(power,form))
            for (const auto index:geo::HolderSamples(static_cast<std::int32_t>(stations.size()-2),tuning->holderFirstSample,tuning->holderStep))
                if (surfaces.pole) result.accessories.push_back(descriptors.model(surfaces.pole,"rail_holder_"+std::to_string(index),0,course_height,stations[static_cast<std::size_t>(index)+1]));
    }
    if (rail&&rail->tunnel) append_tube(result,descriptors,*rail,course_height,stations,profile.sampleDistanceMeters);
    if (rise!=0) {
        // The unbent ribbons and props still have along-track metres in Z.
        // Apply the longitudinal slope before the horizontal curve transform.
        const float grade=rise/length;
        const auto normalize=[](float& x,float& y,float& z) {
            const float size=std::hypot(x,y,z);
            if(size>.00001f){x/=size;y/=size;z/=size;}
        };
        for(auto& output:result.layers)for(auto& v:output.vertices) {
            v.y+=scene_segment->lift(v.z,length);
            v.normal_z-=grade*v.normal_y;
            v.tangent_y+=grade*v.tangent_z;
            normalize(v.normal_x,v.normal_y,v.normal_z);
            normalize(v.tangent_x,v.tangent_y,v.tangent_z);
        }
        for(auto& instance:result.accessories)
            instance.y+=scene_segment->lift(instance.z,length);
    }
    if(course.curved) {
        for(auto& output:result.layers)for(auto& v:output.vertices) {
            const auto frame=course.at(v.z);const float c=std::cos(frame.yaw),s=std::sin(frame.yaw);
            v.z=frame.z-v.x*s;v.x=frame.x+v.x*c;
            const float nx=v.normal_x,tx=v.tangent_x;
            v.normal_x=nx*c+v.normal_z*s;v.normal_z=-nx*s+v.normal_z*c;
            v.tangent_x=tx*c+v.tangent_z*s;v.tangent_z=-tx*s+v.tangent_z*c;
        }
        for(auto& instance:result.accessories) {
            const auto frame=course.at(instance.z);
            instance.z=frame.z-instance.x*std::sin(frame.yaw);
            instance.x=frame.x+instance.x*std::cos(frame.yaw);
            instance.yaw_degrees+=frame.yaw*180.f/pi;
        }
    }
    // Structure meshes stay rigid: their planner receives the same curved samples,
    // rather than bending already-built decks or pillars after the fact.
    append_rail_structures(result,definition,profile,descriptors,course_height,length,course,terrain,scene_segment);
    if (scene_segment && bridge && class_id==L"monorail" && !scene_segment->pillar_stations.empty()) {
        const auto support=monorail_endpoint_tower(media_root);
        if (!support) throw std::runtime_error("Monorail pillars need workshop_wip/9000000045/mr_power_single_10 and its shared textures.");
        std::size_t index=0;
        for (const float station:scene_segment->pillar_stations) {
            const auto frame=course.at(station);
            auto pillar=*support;
            pillar.id="monorail_tower_"+std::to_string(index++);
            pillar.x=frame.x;
            pillar.z=frame.z;
            pillar.yaw_degrees=frame.yaw*180.f/pi;
            // Scale only the upright, preserving the authored 1.75 m
            // difference between the seat and the rail connector.
            pillar.support_height=bridge_height+scene_segment->lift(station,length)-(monorail_tower_guideway_height-10.f);
            pillar.axis_scale[1]=pillar.support_height/10.f;
            result.accessories.push_back(std::move(pillar));
        }
    }
    if (tower) {
        auto start_tower = *tower;
        start_tower.id = "monorail_endpoint_tower_start";
        start_tower.x = course.samples.front().x;
        start_tower.z = course.samples.front().z;
        // Local +Z faces out of the specimen at both ends.
        start_tower.yaw_degrees = 180.f;
        auto end_tower = *tower;
        end_tower.id = "monorail_endpoint_tower_end";
        end_tower.x = course.samples.back().x;
        end_tower.z = course.samples.back().z;
        result.accessories.push_back(std::move(start_tower));
        result.accessories.push_back(std::move(end_tower));
    }
    if (!class_preview&&result.layers.empty()&&result.accessories.empty()) throw std::runtime_error("Rail definition has no enabled geometry.");
    std::optional<float> beam_top;
    if (bridge && preview_train_family(profile) == L"MONORAIL") {
        const auto mesh = bridge->curvedAlignment && bridge->secondary ? bridge->secondary : bridge->primary;
        if (mesh) {
            if (const auto& bounds = descriptors.asset(mesh).meshLocalBounds)
                beam_top = course_height + bounds->maximum.y;
        }
    }
    if (basic) {
        duplicate_basic_rail_track(result, descriptors, profile, surfaces, *basic);
        if (basic->crossover_end > 0.f) {
            if (bridge) append_guideway_crossover(result, descriptors, *bridge, *basic, course_height);
            else {
                if (rails_on) append_crossover_rails(result, descriptors, profile, *tuning, *basic, track_height, rail->textureVScale);
                if (ballast_on) append_crossover_ballast(result, descriptors, surfaces.ballast.normal, profile, *basic, rail->textureVScale);
                const auto wire = std::find_if(result.layers.begin(), result.layers.end(), [](const auto& output) {
                    return output.id == "rail_catenary_wire";
                });
                if (wire != result.layers.end()) append_crossover_wires(result, *wire, *basic);
            }
        }
    }
    // Scripted guideway trains are authored about the class course datum.
    // For example, the P30 tyre bottoms and the beam top are both at +1.34 m.
    const float wheel_height = scene_segment ? track_height : beam_top.value_or(track_height);
    append_track_motion_route(result, course, 0, basic ? basic->track_offset : 0.f, wheel_height, result.rail_tunnel_scene);
    if (rise!=0) {
        auto& points=result.motion_routes.back().points;
        for (std::size_t i=0;i<points.size();++i)
            points[i][1]+=scene_segment->lift(course.samples[i].station,length);
    }
    if (basic) append_track_motion_route(result, course, 1, -basic->track_offset, wheel_height, true);
    if (!scene_segment) {
        append_preview_train(result, train_root, media_root, profile, power, course, track_height, beam_top, monorail_specimen,
            basic ? std::optional{basic->train_station} : std::nullopt, basic ? basic->track_offset : 0.f);
        if (basic) append_preview_train(result, train_root, media_root, profile, power, course, track_height, beam_top, false,
            -basic->train_station, -basic->track_offset, true);
    }
    if (result.accessories.size()>4096) throw std::runtime_error("Rail model count exceeds the viewer limit.");
    return result;
}
static std::wstring configured_rail_signal_set(const std::filesystem::path& root);

struct SceneRailAssets {
    RailDescriptors descriptors;
    reg::CatalogueAssetBuildResult catalogue;
    reg::RegistryBuildResult profiles;
};

RoadPreviewData prepare_rail_preview(const std::filesystem::path& config_root,
    const std::filesystem::path& definition_file,const std::filesystem::path& vfx_root,
    const std::filesystem::path& media_root,const std::wstring& era,float length,
    const std::filesystem::path& source_definition,std::string_view requested_form, float requested_bridge_height, TerrainPreset terrain,
    const SceneRailOptions* scene_segment) {
    if (!std::isfinite(length)||length<1||length>1000) throw std::runtime_error("Rail length must be 1..1000 metres.");
    if (era!=L"default"&&era!=L"old"&&era!=L"mid"&&era!=L"late") throw std::runtime_error("Rail era must be default, old, mid or late.");
    if (requested_form!="auto"&&requested_form!="ground"&&requested_form!="surface"&&requested_form!="bridge"&&requested_form!="tunnel")
        throw std::runtime_error("Rail form must be auto, ground, bridge or tunnel.");
    const std::lock_guard lock(prepare_mutex);
    reg::RegistryBuildPaths paths{std::filesystem::absolute(config_root),config_root.parent_path()/L"state",
        std::filesystem::absolute(vfx_root),std::filesystem::absolute(media_root),config_root.parent_path()/L"cache"};
    ScenePreviewAssets local;
    auto& snapshot=scene_segment&&scene_segment->assets?scene_segment->assets->rail:local.rail;
    if(!snapshot)snapshot=std::make_shared<SceneRailAssets>();
    auto& [descriptors,catalogue,profiles]=*snapshot;
    reg::RegistryNativeAssetLoader loader{};loader.context=&descriptors;loader.loadDefinition=&RailDescriptors::load;
    if(!catalogue.registry)catalogue=reg::BuildCatalogueAssetRegistry(paths,loader,1,era);
    if (!catalogue.registry) throw std::runtime_error("Rail catalogue unavailable.");
    if(!profiles.registry)profiles=reg::BuildInfrastructureRegistry(paths,false,&loader,catalogue.registry);
    if (!profiles.registry) throw std::runtime_error("Rail profiles unavailable.");
    const auto definition=reg::ReadRailPreviewDefinition(paths,definition_file,source_definition,*catalogue.registry,*profiles.registry,loader);
    auto result = assemble_rail_preview(definition, config_root, *catalogue.registry, descriptors,
        media_root, vfx_root.parent_path() / "launcher/trainmodels", length, requested_form, requested_bridge_height, false, terrain,
        nullptr, scene_segment);
    const auto* bridge = std::get_if<reg::RailBridgeDefinitionData>(&definition.domainData);
    const auto* rail = std::get_if<reg::RailDefinitionData>(&definition.domainData);
    // Keep the selected appearance alive if a class needs its own catalogue snapshot.
    const auto select_signals = [&](const reg::RailClassDefinition& profile) -> std::shared_ptr<const reg::CatalogueAssetEra> {
        const auto signal_id = profile.signalModel.empty() ? configured_rail_signal_set(config_root) : profile.signalModel;
        auto selected = catalogue.registry;
        if (reg::NormalizeCatalogueKey(selected->SelectedSets().railSignalsId) != reg::NormalizeCatalogueKey(signal_id)) {
            auto sets = selected->SelectedSets();
            sets.railSignalsId = signal_id;
            selected = reg::BuildCatalogueAssetRegistry(paths,loader,1,era,sets).registry;
        }
        const auto* record = selected ? selected->Find(L"rail_signals", signal_id) : nullptr;
        const auto* signals = record ? record->ResolveAppearance() : nullptr;
        return signals ? std::shared_ptr<const reg::CatalogueAssetEra>(selected,signals) : nullptr;
    };
    if (scene_segment) {
        const auto scene_signals=scene_segment->signals;
        if (scene_signals.empty()) return result;
        if (scene_signals.size()>4096-result.accessories.size())
            throw std::runtime_error("Rail model count exceeds the viewer limit.");
        const auto& profile = *(rail?rail->railClass:bridge->railClass);
        const auto signals = select_signals(profile);
        if (!signals || !signals->railSignal || !signals->railSignal->model)
            throw std::runtime_error("Regular signal unavailable for the scene railway.");
        const auto& model = *signals->railSignal;
        validate_preview_nmf(descriptors.asset(model.model).absolutePath);
        const float lateral = profile.signalPostLateralMeters.value_or(2.f);
        const float hub_y = result.bridge_height + profile.railBaseHeightMeters + profile.railProfileHeightMeters;
        for (const auto& signal : scene_signals) {
            if (signal.id.empty() || std::any_of(result.accessories.begin(),result.accessories.end(),
                [&](const auto& accessory) { return accessory.id == signal.id; }))
                throw std::invalid_argument("Missing or duplicate scene rail signal ID: " + signal.id);
            if (!std::isfinite(signal.station) || std::abs(signal.station)>length*.5f)
                throw std::invalid_argument("Scene rail signal lies outside the track: " + signal.id);
            const auto prior_lights = result.lights.size();
            // Place the complete post and its lens offsets in one rigid frame.
            const auto frame=scene_curve_frame(length,scene_segment->curve,signal.station);
            const float side=signal.reverse?-lateral:lateral;
            append_preview_rail_signal(result, descriptors, model, signal.id.c_str(),
                signal.red ? L"red" : L"green", frame.x+side*std::cos(frame.yaw), hub_y+scene_segment->lift(signal.station,length),
                frame.z-side*std::sin(frame.yaw),frame.yaw*180.f/pi+(signal.reverse?0.f:180.f));
            if (result.lights.size()==prior_lights)
                throw std::runtime_error("Requested aspect unavailable for scene rail signal: " + signal.id);
        }
        return result;
    }

    const bool ground_specimen = rail && !rail->tunnel && terrain == TerrainPreset::ElectricityLine;
    const bool monorail_specimen = result.elevated_guideway && std::abs(length - 200.f) < .001f && bridge &&
        reg::NormalizeCatalogueKey(bridge->railClass->internalName) == L"monorail";
    if (ground_specimen || monorail_specimen) {
        const auto& profile = ground_specimen ? *rail->railClass : *bridge->railClass;
        try {
            const auto signals = select_signals(profile);
            if (signals) {
                const float lateral = profile.signalPostLateralMeters.value_or(2.f);
                const float hub_y = result.bridge_height + profile.railBaseHeightMeters + profile.railProfileHeightMeters;
                const float station = std::min(length * .25f, 20.f);
                // Both posts face the approach from -Z. The chain comes first.
                if (ground_specimen && signals->chainSignal)
                    append_preview_rail_signal(result, descriptors, *signals->chainSignal, "rail_signal_chain",
                        L"blue", lateral, hub_y, -station, 180.f);
                if (signals->railSignal && signals->railSignal->model) {
                    validate_preview_nmf(descriptors.asset(signals->railSignal->model).absolutePath);
                    // The guideway signal stays 14 m beyond the installed EPS P30 nose.
                    append_preview_rail_signal(result, descriptors, *signals->railSignal,
                        monorail_specimen ? "rail_signal_monorail" : "rail_signal_regular",
                        L"green", lateral, hub_y, monorail_specimen ? 31.25f : station, 180.f);
                }
            }
        } catch (const std::runtime_error&) {
            // Optional equipment must not prevent the track from loading.
        }
    }
    return result;
}

static std::wstring configured_rail_signal_set(const std::filesystem::path& root) {
    std::ifstream settings(root / "settings.ini");
    for (std::string line; std::getline(settings,line);) {
        const auto comment = line.find_first_of("#;");
        if (comment != std::string::npos) line.resize(comment);
        const auto equals = line.find('=');
        if (equals == std::string::npos) continue;
        auto key = line.substr(0,equals), value = line.substr(equals+1);
        std::erase_if(key,[](unsigned char ch){ return std::isspace(ch); });
        std::erase_if(value,[](unsigned char ch){ return std::isspace(ch); });
        if (key == "rail_signals_id" && !value.empty()) return std::wstring(value.begin(),value.end());
    }
    return L"native_1";
}

RoadPreviewData prepare_rail_class_preview(const std::filesystem::path& config_root,
    const std::filesystem::path& vfx_root, const std::filesystem::path& media_root,
    const RailClassPreviewRequest& request) {
    const std::lock_guard lock(prepare_mutex);
    const reg::RegistryBuildPaths paths{std::filesystem::absolute(config_root),config_root.parent_path()/L"state",
        std::filesystem::absolute(vfx_root),std::filesystem::absolute(media_root),config_root.parent_path()/L"cache"};
    auto profile = reg::ReadRailClassPreviewProfile(request.profile_file, request.class_id);
    RailDescriptors descriptors;
    reg::RegistryNativeAssetLoader loader{};
    loader.context=&descriptors;
    loader.loadDefinition=&RailDescriptors::load;
    reg::CatalogueSetSelection sets;
    const auto default_signals = configured_rail_signal_set(config_root);
    sets.railSignalsId = profile.signalModel.empty() ? default_signals : profile.signalModel;
    auto catalogue = reg::BuildCatalogueAssetRegistry(paths,loader,1,request.era,sets,{},request.catalogue_drafts);
    if (!catalogue.registry) throw std::runtime_error("Rail class preview catalogue unavailable.");
    if (!catalogue.registry->RailSignals() && sets.railSignalsId != default_signals) {
        sets.railSignalsId = default_signals;
        catalogue = reg::BuildCatalogueAssetRegistry(paths,loader,1,request.era,sets,{},request.catalogue_drafts);
    }
    reg::BindRailClassPreviewProfile(profile,paths,*catalogue.registry,loader);

    float height = profile.railBaseHeightMeters + profile.railProfileHeightMeters;
    reg::InfrastructureDefinition definition;
    const auto has_vehicle_group = [&](std::wstring_view group) {
        return std::find(profile.vehicleGroups.begin(),profile.vehicleGroups.end(),group) != profile.vehicleGroups.end();
    };
    const bool bridge_only = std::find(profile.formSupport.begin(),profile.formSupport.end(),reg::RailForm::Surface)
        == profile.formSupport.end();
    const auto* guideway = has_vehicle_group(L"MAGLEV") ? "rail_bridge_maglev_basic" :
        has_vehicle_group(L"MONORAIL") ? "rail_bridge_monorail" : nullptr;
    float bridge_height = 0.f;
    if (bridge_only && guideway) {
        const auto file = paths.configRoot/"rail_bridges/custom"/guideway/(std::string(guideway)+".ini");
        if (std::filesystem::is_regular_file(file)) {
            definition = reg::ReadRailClassPreviewStructure(paths,file,*catalogue.registry,profile,loader);
            bridge_height = std::max(6.f,definition.structure.minHeight);
            height += bridge_height;
        }
    }
    if (bridge_height == 0) {
        reg::RailDefinitionData rail;
        rail.railClass = &profile;
        rail.surfaces = profile.surfaces;
        rail.powerMode = profile.placementMode == reg::RailPlacementMode::Metro ?
            reg::RailPowerMode::None : profile.surfaces.pole ? reg::RailPowerMode::Overhead : reg::RailPowerMode::None;
        definition.internalName = profile.internalName;
        definition.domainData = std::move(rail);
    }
    const auto train_root = vfx_root.parent_path() / "launcher/trainmodels";
    if (request.basic) {
        const auto* bridge = std::get_if<reg::RailBridgeDefinitionData>(&definition.domainData);
        const auto power = static_cast<rules::PowerMode>(bridge ? bridge->powerMode :
            std::get<reg::RailDefinitionData>(definition.domainData).powerMode);
        const auto specimen = basic_rail_specimen(profile, power, train_root, bridge, descriptors);
        auto data = assemble_rail_preview(definition, config_root, *catalogue.registry, descriptors,
            media_root, train_root, specimen.length, "auto", bridge_height, true, TerrainPreset::Flat, &specimen);
        append_basic_rail_signals(data, descriptors, profile, *catalogue.registry, specimen,
            data.bridge_height + profile.railBaseHeightMeters + profile.railProfileHeightMeters);
        return data;
    }
    // Keep three ordinary mast stations readable in the compact editor.
    // Guideways need a longer fixture to show adjacent full spans and supports.
    const float length = bridge_height > 0.f ? 80.f : 48.f;
    auto data = assemble_rail_preview(definition, config_root, *catalogue.registry, descriptors,
        media_root, train_root, length, "auto", bridge_height, true);
    append_rail_class_equipment(data,descriptors,profile,*catalogue.registry,request.tram_pole_id,height,
        !data.layers.empty() || !data.accessories.empty());
    return data;
}
}
