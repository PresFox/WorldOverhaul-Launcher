#pragma once
#include "terrain_scene.h"
#include <array>
#include <memory>
#include <functional>
#include <string>
#include <vector>

namespace native_viewer {
class EngineHost;
enum class BillboardStyle { Sprite, LampGlow, GroundLight, SignalGlow, VehicleGroundLight };
enum class LampSource { Manual, Road, Building, BuildingRGB };
struct BillboardState {
    std::string id,texture;
    SceneVector position{};
    float width{1},height{1};
    std::array<float,4> color{1,1,1,1};
    bool visible{true},pickable{true},depth_test{true};
    BillboardStyle style{BillboardStyle::Sprite};
    float strength{1};
    // SignalGlow and VehicleGroundLight follow the object's heading, not the
    // camera. Width is the native node scale for these two styles.
    SceneVector forward{0,0,1};
    // Set by the scene adapters. IPC sprites retain their explicit
    // dimensions, colours and caller-controlled fades.
    LampSource lamp_source{LampSource::Manual};
    bool managed_lamp() const noexcept { return lamp_source!=LampSource::Manual; }
    int flash_phase{-1};
    bool static_vehicle{};
};
struct BillboardHit {
    std::string id;
    SceneVector position{};
    float distance{};
    bool depth_test{true},pickable{true};
};
class BillboardLayer {
public:
    BillboardLayer();
    ~BillboardLayer();
    void initialize(EngineHost&, const std::filesystem::path& builder_constants = {});
    void shutdown() noexcept;
    void set_ground_queries(std::function<float(float,float)> height, std::function<SceneVector(float,float)> normal);
    void replace(const std::vector<BillboardState>&);
    void add(const BillboardState&);
    void update(const BillboardState&);
    void remove(const std::string& id);
    std::vector<BillboardState> entries() const;
    void draw_grass(std::span<const std::array<float,4>> clumps);
    void draw(void* native_camera, void* native_lighting = nullptr, float darkness = 1,
              const ParticleDepth& depth = {}, bool hide_static_vehicles = false,
              const std::vector<BillboardState>& indicators = {}, double scene_seconds = -1);
    std::vector<BillboardHit> pick(SceneVector origin,SceneVector direction,void* native_camera) const;
private:
    struct Impl;
    std::unique_ptr<Impl> impl_;
};
}
