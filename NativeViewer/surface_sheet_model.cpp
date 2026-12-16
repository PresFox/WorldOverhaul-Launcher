#include "surface_sheet_model.h"
#include "camera_controller.h"
#include "engine_host.h"
#include "preview_nmf_validation.h"
#include "surface_sheet_capture.h"
#include "surface_sheet_image.h"
#include "terrain_scene.h"
#include <algorithm>
#include <array>
#include <cmath>
#include <numeric>
#include <numbers>

namespace native_viewer {
namespace {
struct ModelView {
    std::wstring_view label;
    float yaw_degrees;
    float roof_pitch = 0;
};

// Front is local +Z, right is local +X. Circle the model once clockwise.
constexpr std::array<ModelView,10> day_views{{
    {L"Front",180}, {L"Front right",-135}, {L"Right",-90}, {L"Rear right",-45},
    {L"Back",0}, {L"Rear left",45}, {L"Left",90}, {L"Front left",135},
    {L"Roof 45°",-135,-45}, {L"Roof 90°",0,-90}
}};

CameraState camera_for(const ModelView& view, const ModelBounds& bounds, float aspect) {
    const auto& lo=bounds.minimum;
    const auto& hi=bounds.maximum;
    if (lo.x==hi.x && lo.y==hi.y && lo.z==hi.z)
        throw std::invalid_argument("Model has no drawable extent.");
    constexpr float radians=std::numbers::pi_v<float>/180.f;
    CameraState camera{std::midpoint(lo.x,hi.x),std::midpoint(lo.y,hi.y),std::midpoint(lo.z,hi.z),
        view.yaw_degrees*radians,view.roof_pitch*radians};
    constexpr float fill=.84f, near_clearance=1.05f;
    if (view.roof_pitch==0) {
        // Use standing eye height for a building. For a small prop, lower the
        // camera to its centre so the side views still show its silhouette.
        const CameraState centre=camera;
        const float eye_y=lo.y+std::clamp(centre.y-lo.y,.15f,1.7f);
        const auto side_camera=[&](float range) {
            return CameraState{centre.x-range*std::sin(centre.yaw),eye_y,
                centre.z-range*std::cos(centre.yaw),centre.yaw,std::atan2(centre.y-eye_y,range)};
        };
        // A bounding sphere supplies a safe starting distance. Move in at
        // fixed eye height, updating the aim until the closest fitting view.
        const float radius=std::hypot(hi.x-centre.x,hi.y-centre.y,hi.z-centre.z);
        const float half_angle=std::atan(fill*std::min(aspect,1.f)*std::tan(viewer_vertical_fov_radians*.5f));
        float low=0.f, high=near_clearance+radius/std::sin(half_angle);
        for (int step=0;step<24;++step) {
            const float range=std::midpoint(low,high);
            if (bounds_fit_inset(bounds,side_camera(range),aspect,fill,near_clearance)>=0.f) high=range;
            else low=range;
        }
        return side_camera(high);
    }
    // Fit each pose to the actual mesh with an 8% margin on either side.
    // The nearest corner must also clear the C3D camera's one-metre near plane.
    const float travel=bounds_fit_inset(bounds,camera,aspect,fill,near_clearance);
    camera.x+=travel*std::sin(camera.yaw)*std::cos(camera.pitch);
    camera.y+=travel*std::sin(camera.pitch);
    camera.z+=travel*std::cos(camera.yaw)*std::cos(camera.pitch);
    return camera;
}
}

updater::Json capture_surface_sheet_model(const std::filesystem::path& model, void* material, ModelShaderProfile profile,
    EngineHost& engine, TerrainScene& scene, const std::function<void(float)>& draw_scene,
    SurfaceSheetImage& sheet) {
    validate_preview_nmf(model);
    // Script sheets already have a complete vehicle assembly in the scene.
    const ModelBounds bounds=scene.has_vehicle_motion()?scene.model_bounds().value()
                                                       :scene.place_material_preview_model(model,material,profile);
    auto frames=updater::Json::Array();
    struct Clear { TerrainScene& scene; ~Clear(){scene.clear_model_instances();} } clear{scene};
    unsigned cell=0;
    const auto capture=[&](const ModelView& view,std::wstring_view phase) {
        scene.set_camera(camera_for(view,bounds,sheet.frame_aspect()));
        present_sheet_frames(engine,draw_scene,sheet_camera_settle_frames);
        draw_scene(0.f);
        sheet.add_render(cell/3,cell%3,phase,view.label);
        record_sheet_frame(frames,scene,cell/3,cell%3,view.label);
        engine.end_frame();
        ++cell;
    };
    scene.set_phase(GamePhase::Day);
    present_sheet_frames(engine,draw_scene,sheet_phase_settle_frames);
    for (const auto& view:day_views) {
        capture(view,L"Day");
    }
    scene.set_phase(GamePhase::Night);
    present_sheet_frames(engine,draw_scene,sheet_phase_settle_frames);
    capture(day_views[2],L"Night");
    return frames;
}
}
