#pragma once
#include "vehicle_motion_path.h"
#include "vehicle_motion_script.h"
#include "preview_running_gear.h"
#include "preview_sound_profile.h"

namespace native_viewer {
struct PreviewRoute;
class PreviewEffects;

struct MotionBody {
    std::string model,material;
    std::vector<std::string> names;
    std::vector<PreviewRunningGearPart> parts;
    std::vector<PreviewRunningGearPose> transforms;
    double front{},rear{},behind{};
    float axis_front{},axis_back{};
    bool articulated{};
    VehicleMotionPose pose;
};

// CPU state survives a device rebuild. The terrain scene owns the cached
// C3D meshes and draws these poses in every normal, reflection and shadow pass.
class VehicleMotion {
public:
    VehicleMotion(const updater::Json& request,const std::filesystem::path& media,
                  std::span<const PreviewRoute> routes,bool rail_scene);
    const std::vector<MotionBody>& bodies() const { return bodies_; }
    void bind(PreviewEffects& effects);
    void select_sound(const std::string& role,std::optional<float> volume);
    void update(const PreviewTime& time,PreviewEffects& effects);
    updater::Json status() const;
private:
    void add_body(const VehicleMotionScript& script,double gap);
    void update_sound(PreviewEffects& effects,const PreviewTime& time);
    std::string route_,role_,active_role_;
    VehicleMotionScript lead_;
    VehicleMotionSettings settings_;
    std::shared_ptr<const VehicleMotionPath> path_;
    std::vector<MotionBody> bodies_;
    PreviewSoundProfile profile_;
    std::vector<std::string> diagnostics_;
    bool rail_{},sound_{},particles_{},animation_{},automatic_{};
    float volume_{},pitch_{1},gain_{};
    double travel_{},last_time_{-1};
};
updater::Json motion_route_list(std::span<const PreviewRoute> routes);
}
