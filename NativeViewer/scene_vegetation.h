#pragma once
#include "scene_file.h"
#include "road_preview.h"

namespace native_viewer {
// Grass is sampled on a world grid near the camera so a 4 km meadow
// costs no more to draw than a field.
class SceneGrass {
public:
    using Clump=std::array<float,4>; // world X,Y,Z and scale
    static constexpr int draw_distance=50;
    bool empty() const {return patches_.empty();}
    std::span<const Clump> nearby(float x,float z);
    using Ground=std::function<float(float,float)>;
    static SceneGrass plant(const SceneFile&,RoadPreviewData&,std::span<const ModelBounds> buildings={},Ground ground={});
private:
    Ground ground_;
    std::optional<float> water_;
    float elevation(float x,float z) const {return ground_?ground_(x,z):preview_ground_elevation;}
    std::vector<SceneVegetation> patches_;
    std::vector<bool> blocked_;
    int half_{},last_x_{-100000},last_z_{-100000};
    std::vector<Clump> clumps_;
    void mark_footprints(const RoadPreviewData&,std::span<const ModelBounds> buildings);
    bool blocked(float x,float z,int margin=0) const;
};
}
