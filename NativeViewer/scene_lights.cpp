#include "scene_lights.h"
#include "fixture_catalogue.h"
#include "fixture_definition.h"
#include "scene_file.h"
#include "terrain_scene.h"

#include <algorithm>
#include <map>
#include <stdexcept>
#include <utility>

namespace native_viewer {

FixtureScene scene_lights(const SceneFile& file, const std::filesystem::path& mod, const TerrainScene& scene,
                          FixtureScene base) {
    auto result = std::move(base);
    if (result.replace_authored || file.lights.empty()) return result;
    const FixtureCatalogue catalogue(mod);
    std::map<std::string,std::size_t> indices;
    std::size_t lamp_count = result.free_lights.size();
    for (std::size_t i = 0; i < result.fixtures.size(); ++i) {
        indices.emplace(result.fixtures[i].id,i);
        lamp_count += result.fixtures[i].lamps.size();
    }
    for (const auto& source : file.lights) {
        const auto label = "Scene light '" + source.id + "' ";
        auto fixture = catalogue.build(source.lamp,source.era,true);
        if (!fixture)
            throw std::invalid_argument(label + "cannot load fixture '" + source.lamp.fixture +
                "' for era '" + source.era + "'. Check the ID and model files in vfx/worldlight/content/lightfixtures.");
        if (lamp_count + fixture->lamps.size() > 4096)
            throw std::invalid_argument(label + "exceeds the scene limit of 4096 lamps. Each fixture head counts separately.");
        if (result.part_count + fixture->parts.size() > 4096)
            throw std::invalid_argument(label + "exceeds the scene limit of 4096 fixture model nodes.");
        fixture->id = source.id;
        if (!source.parent_fixture.empty()) {
            const auto prior = indices.find(source.parent_fixture);
            if (prior == indices.end())
                throw std::invalid_argument(label + "needs an earlier light named '" + source.parent_fixture + "'.");
            const auto& parent = result.fixtures[prior->second];
            fixture->parent_fixture = prior->second;
            fixture->external_host = parent.external_host;
            fixture->building = parent.building;
            if (!source.parent_part.empty()) {
                const auto part = std::ranges::find(parent.parts,source.parent_part,&FixturePart::id);
                if (part == parent.parts.end())
                    throw std::invalid_argument(label + "cannot find part '" + source.parent_part +
                        "' on the parent light '" + source.parent_fixture + "'.");
                fixture->parent_resource = part->resource;
            }
        } else if (!source.host_id.empty()) {
            fixture->external_host = true;
            fixture->building = source.host_id;
            fixture->host_station = source.host_station;
        } else {
            // Only independent lights use terrain-relative Y. Attached lights are in host coordinates.
            auto& position = fixture->placement.position;
            position[1] += scene.scene_ground(position[0],position[2]);
        }
        try {
            for (const auto& lamp : fixture->lamps) validate_world_light(lamp.light);
        } catch (const std::invalid_argument& error) {
            throw std::invalid_argument(label + error.what());
        }
        if (!indices.emplace(source.id,result.fixtures.size()).second)
            throw std::invalid_argument(label + "has a duplicate ID.");
        for (auto& part : fixture->parts) part.resource = result.part_count++;
        lamp_count += fixture->lamps.size();
        result.fixtures.push_back(std::move(*fixture));
    }
    return result;
}

} // namespace native_viewer
