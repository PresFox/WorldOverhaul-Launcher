#include "surface_sheet_model.h"
#include "engine_host.h"
#include "surface_sheet_capture.h"
#include "surface_sheet_image.h"
#include "terrain_scene.h"
#include <algorithm>
#include <array>
#include <numbers>

namespace native_viewer {
namespace {
struct CubeView {
    std::wstring_view label;
    SceneVector eye_in_cube_widths;
    float yaw_degrees, pitch_degrees;
};

// Fit the projected eight corners of the authored cube at the native 45° vertical
// FOV. All three silhouettes are centered with 32 px above and below in a 640x400 cell.
constexpr std::array<CubeView,3> views{{
    {L"Top view", {0,1.93703f,0}, 0,-90},
    {L"Three-quarter view", {1.14983f,.72787f,1.64495f}, -144,-24},
    {L"Low rear three-quarter", {-1.32907f,.27550f,-1.61682f}, 40,-10}
}};

CameraState camera_for(const CubeView& view, const ModelBounds& bounds) {
    const auto& lo=bounds.minimum;
    const auto& hi=bounds.maximum;
    const float side=std::max({hi.x-lo.x,hi.y-lo.y,hi.z-lo.z});
    const auto& eye=view.eye_in_cube_widths;
    constexpr float radians=std::numbers::pi_v<float>/180.f;
    return {(lo.x+hi.x)*.5f+side*eye.x,(lo.y+hi.y)*.5f+side*eye.y,
        (lo.z+hi.z)*.5f+side*eye.z,view.yaw_degrees*radians,view.pitch_degrees*radians};
}
}

updater::Json capture_surface_sheet_model(const std::filesystem::path& model, void* material,
    EngineHost& engine, TerrainScene& scene, const std::function<void(float)>& draw_scene,
    SurfaceSheetImage& sheet) {
    const ModelBounds bounds=scene.place_material_preview_model(model,material);
    auto frames=updater::Json::Array();
    struct Clear { TerrainScene& scene; ~Clear(){scene.clear_model_instances();} } clear{scene};
    for(unsigned row=0;row<surface_sheet_phases.size();++row) {
        const auto& lighting=surface_sheet_phases[row];
        scene.set_phase(lighting.phase);
        present_sheet_frames(engine,draw_scene,sheet_phase_settle_frames);
        for(unsigned col=0;col<views.size();++col) {
            scene.set_camera(camera_for(views[col],bounds));
            present_sheet_frames(engine,draw_scene,sheet_camera_settle_frames);
            draw_scene(0.f);
            sheet.add_render(row,col,lighting.label,views[col].label);
            record_sheet_frame(frames,scene,row,col,views[col].label);
            engine.end_frame();
        }
    }
    return frames;
}
}
