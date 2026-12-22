#include "scene_plazas.h"
#include "preview_orientation.h"
#include "road_preview.h"
#include "scene_file.h"
#include "scene_geometry_budget.h"
#include "registry/assets/dds_dimensions.h"
#include "../InjectorUpdater/src/json.h"
#include <clipper2/clipper.h>
#include <tesselator.h>
#include <algorithm>
#include <array>
#include <cmath>
#include <cstdint>
#include <fstream>
#include <iterator>
#include <map>
#include <memory>
#include <set>
#include <stdexcept>
#include <unordered_map>

namespace native_viewer {
namespace {
namespace fs = std::filesystem;
namespace clip = Clipper2Lib;
using clip::Path64;
using clip::Paths64;
using clip::Point64;
using clip::Rect64;

struct Surface {
    fs::path material;
    float aspect;
};

fs::path asset(const updater::Json& row, const char* field) {
    const auto& text = row.at(field).as_string();
    const fs::path path(std::u8string(text.begin(),text.end()));
    if (text.empty() || text.find('\0') != text.npos || path.has_root_path() ||
        std::find(path.begin(),path.end(),"..") != path.end())
        throw std::invalid_argument(std::string("Invalid plaza catalogue ") + field);
    return path;
}

std::map<int,Surface> surfaces(const fs::path& mod, const SceneFile& file) {
    const auto root = fs::absolute(mod / "vfx/infrastructure/content/surfaces");
    std::ifstream input(root / "surfaces.json",std::ios::binary | std::ios::ate);
    const std::streamoff size = input.tellg();
    if (size <= 0 || size > 16 * 1024 * 1024) throw std::invalid_argument("Cannot open the plaza surface catalogue");
    std::string text(static_cast<std::size_t>(size),'\0');
    if (!input.seekg(0).read(text.data(),size)) throw std::invalid_argument("Cannot read the plaza surface catalogue");
    if (text.starts_with("\xEF\xBB\xBF")) text.erase(0,3);
    const auto catalogue = updater::Json::Parse(text);
    std::set<std::int64_t> wanted;
    for (const auto& plaza : file.plazas) wanted.insert(plaza.surface);
    std::map<int,Surface> result;
    for (const auto& row : catalogue.at("surfaces").items()) {
        const auto id = row.at("id").as_int64();
        if (!wanted.contains(id) || !row.has("mainType") || row.at("mainType").as_int64() != 11) continue;
        const auto folder = root / asset(row,"asset_directory");
        const auto material = folder / asset(row,"material");
        if (!fs::is_regular_file(material))
            throw std::invalid_argument("Missing material for plaza surface " + std::to_string(id));
        const auto image = wo_infrastructure::registry::ReadDdsDimensions(folder / asset(row,"diffuse"));
        const float aspect = image.width && image.height ? static_cast<float>(image.height) / image.width : 4.f;
        if (!result.emplace(static_cast<int>(id),Surface{material,aspect}).second)
            throw std::invalid_argument("Duplicate plaza surface " + std::to_string(id));
    }
    return result;
}

// Clip in millimetres. Rectangles, overlapping strokes and road boundaries share the same grid.
constexpr std::int64_t units = 1000;
constexpr std::int64_t step = 2 * units;
Point64 point(double x, double z) { return {x * units,z * units}; }

Paths64 outline(const ScenePlaza& plaza) {
    if (plaza.points.empty()) {
        const float yaw = plaza.at.yaw * orientation::radians, c = std::cos(yaw), s = std::sin(yaw);
        const auto corner = [&](float x,float z) {
            return point(plaza.at.x + c*x + s*z,plaza.at.z - s*x + c*z);
        };
        const float w = plaza.width*.5f, l = plaza.length*.5f;
        return {{corner(-w,-l),corner(w,-l),corner(w,l),corner(-w,l)}};
    }
    Path64 path;
    for (const auto& [x,z] : plaza.points) {
        const auto p = point(x,z);
        if (path.empty() || path.back() != p) path.push_back(p);
    }
    const double radius = plaza.width * .5 * units;
    if (path.size() == 1) return {clip::Ellipse(path.front(),radius,radius,64)};
    return clip::InflatePaths({path},radius,clip::JoinType::Round,clip::EndType::Round,2.,
                              std::min(10.,radius*.01));
}

struct Mask {
    Rect64 bounds;
    Paths64 paths;
};

// Build masks from the actual lane/junction triangles. A simple centreline cut would miss
// sidewalks and leave paving over the inside of a corner, especially on sloped approaches.
std::vector<Mask> roads(const RoadPreviewData& network) {
    std::vector<Mask> masks;
    for (const auto& layer : network.layers) {
        if (!layer.road_user_surface || layer.shader_profile != SurfaceShaderProfile::Road) continue;
        Paths64 triangles;
        const auto vertex = [&](std::size_t i) {
            const auto& v = layer.vertices.at(layer.indices[i]);
            return point(v.x,v.z);
        };
        for (std::size_t i = 0; i + 2 < layer.indices.size(); i += 3) {
            Path64 t{vertex(i),vertex(i+1),vertex(i+2)};
            const double area = clip::Area(t);
            if (area == 0) continue;
            if (area < 0) std::swap(t[1],t[2]);
            triangles.push_back(std::move(t));
        }
        auto paths = clip::Union(triangles,clip::FillRule::NonZero);
        if (!paths.empty()) masks.push_back({clip::GetBounds(paths),std::move(paths)});
    }
    return masks;
}

struct Paving {
    RoadPreviewLayer& layer;
    SceneGeometryBudget& budget;
    const TerrainScene& scene;
    const float across, along, c, s;
    const bool relief;
    std::unordered_map<std::uint64_t,std::uint32_t> indices;
    std::unique_ptr<TESStesselator,decltype(&tessDeleteTess)> tess{nullptr,tessDeleteTess};

    std::uint32_t vertex(const Point64& p) {
        const auto key = (static_cast<std::uint64_t>(p.x) << 32) | static_cast<std::uint32_t>(p.y);
        const auto [it,added] = indices.try_emplace(key,static_cast<std::uint32_t>(layer.vertices.size()));
        if (!added) return it->second;
        const float x = static_cast<float>(p.x) / units, z = static_cast<float>(p.y) / units;
        // main.cpp publishes all road layers relative to the preview datum. Keep this paint
        // close to the ground so a pedestrian or a building on top still contacts it.
        const float y = scene.scene_ground(x,z) - preview_ground_elevation + .025f;
        RoadPreviewVertex v{x,y,z,(c*x-s*z)/across,(s*x+c*z)/along,s,c};
        if (relief) {
            const float dx = scene.scene_ground(x+.5f,z)-scene.scene_ground(x-.5f,z);
            const float dz = scene.scene_ground(x,z+.5f)-scene.scene_ground(x,z-.5f);
            const float n = std::hypot(dx,1.f,dz);
            v.normal_x = -dx/n; v.normal_y = 1/n; v.normal_z = -dz/n;
            const float slope = s*dx+c*dz, t = std::hypot(1.f,slope);
            v.tangent_x = s/t; v.tangent_y = slope/t; v.tangent_z = c/t;
        }
        layer.vertices.push_back(v);
        return it->second;
    }

    void triangle(Point64 a, Point64 b, Point64 d) {
        const auto area = (b.x-a.x)*(d.y-a.y) - (b.y-a.y)*(d.x-a.x);
        if (!area) return;
        if (area < 0) std::swap(b,d);
        budget.add_indices(3);
        layer.indices.insert(layer.indices.end(),{vertex(a),vertex(b),vertex(d)});
    }

    void fill(const Paths64& paths) {
        if (paths.empty()) return;
        // Most heightmap cells are complete. Only boundaries and holes need tessellation.
        if (paths.size() == 1 && paths.front().size() == 4) {
            const auto& path = paths.front();
            const auto box = clip::GetBounds(path);
            if (std::abs(clip::Area(path)) == static_cast<double>(box.Width()*box.Height())) {
                triangle(path[0],path[1],path[2]);
                triangle(path[0],path[2],path[3]);
                return;
            }
        }
        if (!tess) tess.reset(tessNewTess(nullptr));
        if (!tess) throw std::bad_alloc();
        for (const auto& path : paths) {
            std::vector<std::array<TESSreal,2>> contour;
            for (const auto& p : path)
                contour.push_back({static_cast<TESSreal>(p.x),static_cast<TESSreal>(p.y)});
            tessAddContour(tess.get(),2,contour.data(),sizeof(contour.front()),static_cast<int>(contour.size()));
        }
        if (!tessTesselate(tess.get(),TESS_WINDING_ODD,TESS_POLYGONS,3,2,nullptr))
            throw std::invalid_argument("Could not fill plaza outline");
        const auto elements = tessGetElements(tess.get());
        const auto positions = tessGetVertices(tess.get());
        const auto at = [&](int i) {
            const auto index = elements[i];
            if (index < 0 || index >= tessGetVertexCount(tess.get()))
                throw std::invalid_argument("Invalid plaza triangle");
            return Point64(positions[2*index],positions[2*index+1]);
        };
        for (int i = 0; i < 3*tessGetElementCount(tess.get()); i += 3) triangle(at(i),at(i+1),at(i+2));
    }

    void drape(const Paths64& paths) {
        if (!relief) return fill(paths);
        const auto snap = [](std::int64_t p) { return p - ((p%step)+step)%step; };
        const auto bounds = clip::GetBounds(paths);
        for (auto x = snap(bounds.left); x < bounds.right; x += step) {
            const auto strip = clip::RectClip({x,bounds.top,x+step,bounds.bottom},paths);
            if (strip.empty()) continue;
            const auto local = clip::GetBounds(strip);
            for (auto z = snap(local.top); z < local.bottom; z += step)
                fill(clip::RectClip({x,z,x+step,z+step},strip));
        }
    }
};
}

void append_scene_plazas(RoadPreviewData& network, const SceneFile& file,
                         const fs::path& mod, const TerrainScene& scene) {
    if (file.plazas.empty()) return;
    const auto catalogue = surfaces(mod,file);
    auto masks = roads(network);
    SceneGeometryBudget budget;
    for (const auto& existing : network.layers) budget.add_indices(existing.indices.size());
    const auto edge = std::llround(file.size*.5*units);
    const Rect64 world(-edge,-edge,edge,edge);
    std::vector<RoadPreviewLayer> layers;
    // Paint in reverse so a later brush stroke cuts out earlier paint, without depth fighting.
    for (auto it = file.plazas.rbegin(); it != file.plazas.rend(); ++it) try {
        const auto found = catalogue.find(it->surface);
        if (found == catalogue.end()) throw std::invalid_argument("Unknown plaza surface " + std::to_string(it->surface));
        auto paths = clip::RectClip(world,outline(*it));
        if (paths.empty()) continue;
        const auto box = clip::GetBounds(paths);
        Paths64 covered;
        for (const auto& mask : masks) if (mask.bounds.Intersects(box))
            covered.insert(covered.end(),mask.paths.begin(),mask.paths.end());
        if (!covered.empty()) paths = clip::Difference(paths,covered,clip::FillRule::NonZero);
        if (paths.empty()) continue;
        RoadPreviewLayer layer;
        layer.id = it->id + ":plaza";
        layer.material_path = found->second.material;
        layer.native_uv = true;
        layer.road_user_surface = false;
        const float yaw = it->at.yaw * orientation::radians;
        Paving mesh{layer,budget,scene,it->tile_size,it->tile_size * found->second.aspect,
                    std::cos(yaw),std::sin(yaw),static_cast<bool>(scene.scene_heightmap())};
        mesh.drape(paths);
        if (layer.indices.empty()) continue;
        masks.push_back({box,std::move(paths)});
        layers.push_back(std::move(layer));
    } catch (const std::exception& e) {
        throw std::invalid_argument(it->id + ": " + e.what());
    }
    network.layers.insert(network.layers.begin(),std::make_move_iterator(layers.rbegin()),
                          std::make_move_iterator(layers.rend()));
}
}
