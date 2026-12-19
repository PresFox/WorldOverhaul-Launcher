#pragma once
#include "vehicle_motion_path.h"
#include "vehicle_motion_script.h"
#include "preview_running_gear.h"
#include "preview_sound_profile.h"
#include "road_preview.h"
#include "traffic_flow.h"
#include "scene_audio.h"

namespace native_viewer {
struct SceneVehicle;
struct BillboardState;
class PreviewEffects;

struct MotionPlacement {
    double front{},rear{},behind{};
    float axis_front{},axis_back{},origin_offset{};
    bool reversed{};
};

struct MotionBody : MotionPlacement {
    // Primary bodies own the parsed definition. Joints and loads point back
    // to the body they follow, without expanding a trainset recursively.
    std::unique_ptr<VehicleMotionScript> definition;
    std::string source,cargo_bone;
    std::string cargo_resource;
    float cargo_fill{};
    std::size_t parent{};
    std::optional<std::array<float,16>> cargo_transform;
    std::string model,material;
    std::vector<std::string> names;
    std::vector<PreviewRunningGearPart> parts;
    std::vector<PreviewRunningGearPose> transforms;
    bool articulated{};
    VehicleMotionPose pose;
};

// CPU state survives a device rebuild. The terrain scene owns the cached
// C3D meshes and draws these poses in every normal, reflection and shadow pass.
class VehicleMotion {
public:
    VehicleMotion(const updater::Json& request,const std::filesystem::path& media,
                  std::span<const PreviewRoute> routes,bool rail_scene,bool in_place=false);
    bool in_place() const { return !path_; }
    ModelBounds bounds() const;
    const PreviewSoundProfile& profile() const { return profile_; }
    const std::vector<MotionBody>& bodies() const { return bodies_; }
    // XML order determines the traffic solver index and the matching effects channel.
    static std::unique_ptr<VehicleMotion> traffic(std::span<const SceneVehicle> users,
        const std::filesystem::path& media,std::span<const PreviewRoute> routes,bool mute);
    template<class F> void each_body(F&& visit) const {
        std::size_t index{};
        for(const auto& body:bodies_)visit(index++,body);
        for(const auto& other:others_)for(const auto& body:other->bodies_)visit(index++,body);
    }
    void indicators(std::vector<BillboardState>& lights) const;
    updater::Json traffic_status(const PreviewEffects& effects,const PreviewTime& time) const;
    VehicleMotion& actor(std::string_view id);
    std::vector<FilmVoice> film_voices() const;
    std::size_t user_index() const { return user_index_; }
    void bind(PreviewEffects& effects);
    void select_sound(const std::string& role,std::optional<float> volume);
    void update(const PreviewTime& time,PreviewEffects& effects);
    updater::Json status() const;
private:
    void bind_actor(PreviewEffects& effects);
    void add_body(const std::filesystem::path& script,const std::filesystem::path& media,
                  double gap,bool reversed,bool manual=false);
    void add_cargo(const std::filesystem::path& media);
    void update_sound(PreviewEffects& effects,const PreviewTime& time);
    std::string route_,role_,active_role_;
    std::string id_,stop_,waiting_for_;
    std::vector<PreviewTurn> turns_;
    std::shared_ptr<const TrafficFlow> flow_;
    std::size_t user_index_{};
    std::vector<std::unique_ptr<VehicleMotion>> others_;
    int indicator_{};
    bool flashing_{};
    const VehicleMotionScript& lead() const { return *bodies_.front().definition; }
    std::string animation_role_,cargo_;
    float fill_{};
    std::optional<ModelBounds> clip_bounds_;
    VehicleMotionSettings settings_;
    std::shared_ptr<const VehicleMotionPath> path_;
    std::vector<MotionBody> bodies_;
    PreviewSoundProfile profile_;
    std::vector<std::string> diagnostics_;
    bool rail_{},sound_{},particles_{},automatic_{};
    bool mute_live_{},live_failed_{};
    std::optional<FilmVoice> film_voice_;
    float volume_{},pitch_{1},gain_{};
    double travel_{},last_time_{-1};
};
updater::Json motion_route_list(std::span<const PreviewRoute> routes);
}
