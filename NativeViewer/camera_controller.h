#pragma once
#include "terrain_scene.h"
#include <functional>
#include <optional>
#include <string_view>

namespace native_viewer {
enum class CameraMode { Free, Off, Orbit, ZoomOnly, PointOrbit, CenterOrbit, Ground, FirstPersonEditor };
struct GuidewayVisibilityLimit {
    SceneVector beam_start;
    SceneVector beam_end;
    float max_visible_length;
};
// Signed travel along the camera's forward axis until the bounds fill the viewport.
float bounds_fit_inset(const ModelBounds& bounds, const CameraState& camera, float aspect,
                       float viewport_fraction, float near_clearance);
// Input policy only; the scene remains responsible for the native C3D camera.
class CameraController {
public:
    void set_mode(std::string_view mode);
    const char* mode_name() const noexcept;
    CameraMode mode() const noexcept { return mode_; }
    void set_camera(const CameraState& state);
    // The building editor owns its camera, including underground placement.
    void set_editor_camera(const CameraState& state);
    CameraState camera() const noexcept { return camera_; }
    void set_ground_query(std::function<float(float,float)> query);
    void set_model_bounds(const float* minimum,const float* maximum,float aspect,bool auto_frame,bool preserve_camera=false,bool road_zoom_limit=false);
    void set_aspect_ratio(float aspect);
    void clear_scene_zoom_limits() noexcept { road_zoom_limit_=false;guideway_limit_.reset(); }
    void set_top_view();
    // Fits the main road surface's full length horizontally at the current aspect ratio.
    void set_top_road_view(const float* surface_minimum,const float* surface_maximum);
    // Fixed editor crossing: retain the land ends as the zoom boundary, even
    // when a draft has no lanes or its authored structure bounds change.
    void set_bridge_view(float aspect,bool preserve_camera=false);
    // A catalogue bridge shows only its authored spans and above-water supports.
    void set_junction_asset_view(const ModelBounds& bounds,float aspect);
    bool set_junction_element_view(const ModelBounds& bounds,SceneVector forward,float aspect);
    void set_bridge_asset_view(const ModelBounds& bounds,float aspect,bool preserve_camera=false,
                               std::optional<GuidewayVisibilityLimit> guideway_limit=std::nullopt);
    void set_rail_definition_view(const ModelBounds& bounds,float aspect,bool icon=false);
    void set_rail_class_view(const ModelBounds& bounds,float aspect);
    void set_rail_tunnel_view(const ModelBounds& bounds,float aspect);
    void set_electricity_line_view(const ModelBounds& bounds,float aspect,bool preserve_camera=false);
    void clear_model() noexcept { has_model_=false;has_point_orbit_pivot_=false;clear_scene_zoom_limits(); }
    bool set_point_orbit_pivot(const SceneVector& pivot);
    void clear_point_orbit_pivot() noexcept { has_point_orbit_pivot_=false; }
    void point_orbit_drag(float dx,float dy);
    void update(float forward,float right,float seconds,float speed=10);
    void wheel(float notches);
    void zoom_lens(float notches);
    void drag(float dx,float dy);
private:
    bool constrain_ground(CameraState& state) const;
    SceneVector orbit_pivot() const;
    float orbit_elevation_limit() const noexcept;
    float bounds_fit_inset(const CameraState& state) const;
    void constrain_road_zoom(CameraState& state) const;
    void constrain_guideway_zoom();
    float center_orbit_pan_distance(float distance) const;
    void align_center_orbit();
    void derive_orbit();
    bool apply_orbit(float azimuth,float elevation,float radius,bool limit_zoom=true);
    CameraState camera_{};
    CameraMode mode_{CameraMode::Free};
    float pivot_[3]{};
    float aspect_{1};
    ModelBounds zoom_bounds_{};
    bool road_zoom_limit_{};
    std::optional<GuidewayVisibilityLimit> guideway_limit_;
    float azimuth_{},elevation_{},radius_{10};
    bool has_model_{};
    bool has_point_orbit_pivot_{};
    SceneVector point_orbit_pivot_{};
    std::function<float(float,float)> ground_;
};
}
