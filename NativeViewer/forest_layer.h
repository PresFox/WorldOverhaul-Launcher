#pragma once
#include "terrain_scene.h"
#include "tree_catalogue.h"
#include <memory>
#include <string>
#include <vector>

namespace native_viewer {
class EngineHost;
class NativeShadow;
struct TreeInstanceState {
    std::string id;
    std::string type;
    SceneVector position{};
};

// Thin owner for the game's native C3D_FOREST. The catalogue and tree instance
// cache remain managed inputs; C3D owns all rendered instances and type records.
class ForestLayer {
public:
    ForestLayer();
    ~ForestLayer();
    ForestLayer(const ForestLayer&) = delete;
    ForestLayer& operator=(const ForestLayer&) = delete;
    void initialize(EngineHost&, TerrainScene&, const PreparedTreeCatalogue&);
    void shutdown() noexcept;
    void replace_instances(const std::vector<TreeInstanceState>&);
    void clear();
    // Prepare the native draw lists after camera/quadtree visibility and before
    // the shadow cascades. Both passes consume this same native snapshot.
    void refresh(NativeShadow* shadows = nullptr);
    void draw_shadow(unsigned cascade);
    void draw(NativeShadow* shadows = nullptr);
    void set_season(SceneSeason season);
    const PreparedTreeCatalogue* catalogue() const noexcept;
    std::vector<TreeInstanceState> instances() const;
private:
    struct Impl;
    std::unique_ptr<Impl> impl_;
};
}
