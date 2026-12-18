#include "camera_controller.h"
#include "rail_preview_course.h"
#include <algorithm>
#include <array>
#include <cmath>
#include <limits>
#include <stdexcept>

namespace native_viewer {
namespace {
constexpr float pi=3.14159265358979323846f;
constexpr float max_elevation=70*pi/180;
constexpr float clearance=1.0f;
SceneVector rotate_y(SceneVector v,float angle) {
    const float c=std::cos(angle),s=std::sin(angle);
    return {c*v.x+s*v.z,v.y,-s*v.x+c*v.z};
}
SceneVector rotate_x(SceneVector v,float angle) {
    const float c=std::cos(angle),s=std::sin(angle);
    return {v.x,c*v.y-s*v.z,s*v.y+c*v.z};
}
bool finite(const CameraState& c) {
    return std::isfinite(c.x)&&std::isfinite(c.y)&&std::isfinite(c.z)&&std::isfinite(c.yaw)&&std::isfinite(c.pitch)
        &&std::isfinite(c.fov)&&c.fov>=camera_min_fov_degrees&&c.fov<=camera_max_fov_degrees
        &&std::abs(c.x)<=1000000&&std::abs(c.y)<=1000000&&std::abs(c.z)<=1000000&&std::abs(c.pitch)<=pi/2;
}
std::optional<double> guideway_zoom_offset(const GuidewayVisibilityLimit& guideway,
                                           const CameraState& origin,float aspect,double requested_offset) {
    const double yaw=origin.yaw,pitch=origin.pitch;
    const double sin_yaw=std::sin(yaw),cos_yaw=std::cos(yaw);
    const double sin_pitch=std::sin(pitch),cos_pitch=std::cos(pitch);
    const double vertical_tangent=std::tan(camera_fov_radians(origin.fov)*.5);
    const double horizontal_tangent=vertical_tangent*aspect;
    constexpr double near_plane=1.0; // Native viewer perspective near plane.
    const auto plane_distances=[&](SceneVector point){
        const double x=double(point.x)-origin.x,y=double(point.y)-origin.y,z=double(point.z)-origin.z;
        const double along_yaw=x*sin_yaw+z*cos_yaw;
        const double depth=along_yaw*cos_pitch+y*sin_pitch;
        const double horizontal=(x*cos_yaw-z*sin_yaw)/horizontal_tangent;
        const double vertical=(y*cos_pitch-along_yaw*sin_pitch)/vertical_tangent;
        return std::array{depth-near_plane,depth+horizontal,depth-horizontal,depth+vertical,depth-vertical};
    };
    const auto start=plane_distances(guideway.beam_start);
    const auto end=plane_distances(guideway.beam_end);
    const double length=std::hypot(double(guideway.beam_end.x)-guideway.beam_start.x,
        double(guideway.beam_end.y)-guideway.beam_start.y,double(guideway.beam_end.z)-guideway.beam_start.z);
    if(length<=guideway.max_visible_length)return std::nullopt;
    const auto visible_length=[&](double offset){
        double first=0,last=1;
        for(std::size_t plane=0;plane<start.size();++plane){
            const double a=start[plane]+offset,b=end[plane]+offset;
            if(a<0&&b<0)return 0.0;
            if(a<0)first=std::max(first,a/(a-b));
            if(b<0)last=std::min(last,a/(a-b));
        }
        return std::max(0.0,last-first)*length;
    };
    if(visible_length(requested_offset)<=guideway.max_visible_length)return std::nullopt;
    // Moving backward adds the same depth to all five planes, so the clipped
    // interval can only grow. The lower bracket puts both ends behind the near plane.
    double low=-std::max(start.front(),end.front())-1,high=requested_offset;
    const double safe_length=std::max(0.0,double(guideway.max_visible_length)-.001);
    for(int step=0;step<40;++step){
        const double mid=(low+high)*.5;
        if(visible_length(mid)<=safe_length)low=mid;
        else high=mid;
    }
    return low;
}
}
void CameraController::set_mode(std::string_view mode) {
    CameraMode next;
    if(mode=="Free")next=CameraMode::Free;
    else if(mode=="Off")next=CameraMode::Off;
    else if(mode=="Orbit")next=CameraMode::Orbit;
    else if(mode=="ZoomOnly"||mode=="Zoom only")next=CameraMode::ZoomOnly;
    else if(mode=="PointOrbit"||mode=="point-orbit")next=CameraMode::PointOrbit;
    else if(mode=="CenterOrbit"||mode=="center-orbit")next=CameraMode::CenterOrbit;
    else if(mode=="Ground")next=CameraMode::Ground;
    else if(mode=="FirstPersonEditor")next=CameraMode::FirstPersonEditor;
    else throw std::invalid_argument("Camera mode must be Free, Off, Orbit, ZoomOnly, point-orbit, center-orbit, Ground or FirstPersonEditor");
    const auto previous=mode_;
    mode_=next;
    has_point_orbit_pivot_=false;
    if(mode_==CameraMode::Ground||mode_==CameraMode::FirstPersonEditor) {
        auto eye=camera_;
        if(mode_==CameraMode::Ground||previous!=CameraMode::FirstPersonEditor)eye.pitch=0;
        if(!constrain_ground(eye)){mode_=previous;throw std::invalid_argument("Cannot enter ground view over invalid terrain.");}
        camera_=eye;
    }
    else if(mode_==CameraMode::Orbit&&has_model_){derive_orbit();apply_orbit(azimuth_,elevation_,radius_);}
    else if(mode_==CameraMode::CenterOrbit&&has_model_){align_center_orbit();derive_orbit();constrain_guideway_zoom();}
}
const char* CameraController::mode_name() const noexcept {
    switch(mode_){case CameraMode::Free:return "Free";case CameraMode::Off:return "Off";case CameraMode::Orbit:return "Orbit";case CameraMode::ZoomOnly:return "ZoomOnly";case CameraMode::PointOrbit:return "PointOrbit";case CameraMode::CenterOrbit:return "CenterOrbit";case CameraMode::Ground:return "Ground";case CameraMode::FirstPersonEditor:return "FirstPersonEditor";}
    return "Free";
}
void CameraController::set_camera(const CameraState& state) {
    if(!finite(state))throw std::invalid_argument("Invalid camera coordinates or angles");
    auto next=state;
    if(!constrain_ground(next))throw std::invalid_argument("Cannot position camera over invalid terrain height");
    constrain_road_zoom(next);
    camera_=next;
    has_point_orbit_pivot_=false;
    if(has_model_){if(mode_==CameraMode::CenterOrbit)align_center_orbit();derive_orbit();}
    constrain_guideway_zoom();
}
void CameraController::set_editor_camera(const CameraState& state) {
    if(mode_!=CameraMode::Off)throw std::invalid_argument("Editor camera requires camera mode Off");
    if(!finite(state))throw std::invalid_argument("Invalid editor camera coordinates or angles");
    camera_=state;
}
bool CameraController::constrain_ground(CameraState& state) const {
    const float ground=ground_?ground_(state.x,state.z):0;
    if(!std::isfinite(ground))return false;
    state.y=(mode_==CameraMode::Ground||mode_==CameraMode::FirstPersonEditor)?ground+1.70f:std::max(state.y,ground+clearance);
    return finite(state);
}
void CameraController::set_ground_query(std::function<float(float,float)> query){
    auto previous=std::move(ground_);ground_=std::move(query);
    auto next=camera_;
    try {
        if(!constrain_ground(next))throw std::invalid_argument("Cannot position camera over invalid terrain height");
    }catch(...){ground_=std::move(previous);throw;}
    if(next.y!=camera_.y)has_point_orbit_pivot_=false;
    camera_=next;
    if(has_model_){if(mode_==CameraMode::CenterOrbit)align_center_orbit();derive_orbit();}
    constrain_guideway_zoom();
}
SceneVector CameraController::orbit_pivot() const {
    SceneVector pivot{pivot_[0],pivot_[1],pivot_[2]};
    if(mode_==CameraMode::CenterOrbit){
        // A ground-level target forces a downward view even at minimum camera
        // height. Aim at eye height over the same centre, retaining clearance.
        const float ground=ground_?ground_(pivot.x,pivot.z):0;
        if(std::isfinite(ground))pivot.y=std::max(pivot.y,ground+clearance);
    }
    return pivot;
}
float CameraController::orbit_elevation_limit() const noexcept {
    return mode_==CameraMode::CenterOrbit?pi/2:max_elevation;
}
float bounds_fit_inset(const ModelBounds& bounds, const CameraState& state, float aspect,
                       float viewport_fraction, float near_clearance) {
    const float vertical_tangent=std::tan(camera_fov_radians(state.fov)*.5f)*viewport_fraction;
    const float tangent=vertical_tangent*aspect;
    const SceneVector forward{std::sin(state.yaw)*std::cos(state.pitch),std::sin(state.pitch),std::cos(state.yaw)*std::cos(state.pitch)};
    const SceneVector right{std::cos(state.yaw),0,-std::sin(state.yaw)};
    const SceneVector up{-std::sin(state.yaw)*std::sin(state.pitch),std::cos(state.pitch),-std::cos(state.yaw)*std::sin(state.pitch)};
    float inset=std::numeric_limits<float>::max();
    // Move toward the road only until its first projected corner touches a
    // viewport edge. Perspective depth matters in oblique views. Include the
    // vertical edges so rotating the road upright does not cap at its width.
    for(int corner=0;corner<8;++corner){
        const SceneVector d{((corner&1)?bounds.maximum.x:bounds.minimum.x)-state.x,
            ((corner&2)?bounds.maximum.y:bounds.minimum.y)-state.y,
            ((corner&4)?bounds.maximum.z:bounds.minimum.z)-state.z};
        const float depth=d.x*forward.x+d.y*forward.y+d.z*forward.z;
        const float horizontal=d.x*right.x+d.z*right.z;
        const float vertical=d.x*up.x+d.y*up.y+d.z*up.z;
        inset=std::min(inset,depth-std::max({std::abs(horizontal)/tangent,std::abs(vertical)/vertical_tangent,near_clearance}));
    }
    return inset;
}
float CameraController::bounds_fit_inset(const CameraState& state) const {
    return native_viewer::bounds_fit_inset(zoom_bounds_,state,aspect_,1.f,0.f);
}
void CameraController::constrain_road_zoom(CameraState& state) const {
    if(mode_!=CameraMode::CenterOrbit||!road_zoom_limit_)return;
    const float inset=bounds_fit_inset(state);
    if(inset<=.0001f)return;
    auto next=state;
    next.x+=std::sin(state.yaw)*std::cos(state.pitch)*inset;
    next.y+=std::sin(state.pitch)*inset;
    next.z+=std::cos(state.yaw)*std::cos(state.pitch)*inset;
    if(constrain_ground(next))state=next;
}
void CameraController::set_aspect_ratio(float aspect) {
    if(!std::isfinite(aspect)||aspect<=0)throw std::invalid_argument("Invalid viewport aspect ratio");
    aspect_=aspect;
    constrain_road_zoom(camera_);
    if(has_model_)derive_orbit();
    constrain_guideway_zoom();
}
void CameraController::constrain_guideway_zoom() {
    if(mode_!=CameraMode::CenterOrbit||!guideway_limit_)return;
    const auto offset=guideway_zoom_offset(*guideway_limit_,camera_,aspect_,0);
    if(!offset)return;
    auto next=camera_;
    const double yaw=next.yaw,pitch=next.pitch;
    next.x-=float(*offset*std::sin(yaw)*std::cos(pitch));
    next.y-=float(*offset*std::sin(pitch));
    next.z-=float(*offset*std::cos(yaw)*std::cos(pitch));
    if(constrain_ground(next)&&!guideway_zoom_offset(*guideway_limit_,next,aspect_,0)){
        camera_=next;
        align_center_orbit();
        derive_orbit();
        return;
    }
    // The resized or externally supplied sightline can meet terrain before
    // reaching the limit. In that case orbit around the beam itself.
    const auto& beam=*guideway_limit_;
    pivot_[0]=(beam.beam_start.x+beam.beam_end.x)*.5f;
    pivot_[1]=(beam.beam_start.y+beam.beam_end.y)*.5f;
    pivot_[2]=(beam.beam_start.z+beam.beam_end.z)*.5f;
    apply_orbit(azimuth_,elevation_,radius_);
}
void CameraController::align_center_orbit() {
    const auto pivot=orbit_pivot();
    const float horizontal=std::abs(camera_.pitch)==pi/2?0:std::cos(camera_.pitch);
    const SceneVector forward{std::sin(camera_.yaw)*horizontal,std::sin(camera_.pitch),std::cos(camera_.yaw)*horizontal};
    float distance=(pivot.x-camera_.x)*forward.x+(pivot.y-camera_.y)*forward.y+(pivot.z-camera_.z)*forward.z;
    // Intersect the centre ray with the existing target height so externally
    // supplied camera poses do not jump on the first orbit gesture.
    if(forward.y<-.0001f&&camera_.y>pivot.y)distance=(pivot.y-camera_.y)/forward.y;
    distance=std::max(.1f,distance);
    pivot_[0]=camera_.x+forward.x*distance;
    pivot_[1]=camera_.y+forward.y*distance;
    pivot_[2]=camera_.z+forward.z*distance;
}
float CameraController::center_orbit_pan_distance(float distance) const {
    if(!road_zoom_limit_&&!guideway_limit_)return 0;
    const float vertical_tangent=std::tan(camera_fov_radians(camera_.fov)*.5f);
    const float horizontal_tangent=vertical_tangent*aspect_;
    const SceneVector forward{std::sin(camera_.yaw)*std::cos(camera_.pitch),std::sin(camera_.pitch),std::cos(camera_.yaw)*std::cos(camera_.pitch)};
    const SceneVector right{std::cos(camera_.yaw),0,-std::sin(camera_.yaw)};
    const SceneVector up{-std::sin(camera_.yaw)*std::sin(camera_.pitch),std::cos(camera_.pitch),-std::cos(camera_.yaw)*std::sin(camera_.pitch)};
    std::array<SceneVector,8> corners;
    for(int i=0;i<8;++i){
        const SceneVector d{((i&1)?zoom_bounds_.maximum.x:zoom_bounds_.minimum.x)-camera_.x,
            ((i&2)?zoom_bounds_.maximum.y:zoom_bounds_.minimum.y)-camera_.y,
            ((i&4)?zoom_bounds_.maximum.z:zoom_bounds_.minimum.z)-camera_.z};
        corners[i]={d.x*right.x+d.z*right.z,d.x*up.x+d.y*up.y+d.z*up.z,d.x*forward.x+d.y*forward.y+d.z*forward.z};
    }
    float minimum=std::numeric_limits<float>::max(),maximum=-minimum;
    constexpr int faces[6][4]={{0,1,3,2},{4,6,7,5},{0,4,5,1},{2,3,7,6},{0,2,6,4},{1,5,7,3}};
    for(const auto& face:faces){
        std::array<SceneVector,12> polygon{},clipped{};
        int count=4;
        for(int i=0;i<4;++i)polygon[i]=corners[face[i]];
        // Clip each bounds face to the depth and vertical view planes before
        // measuring horizontal coverage; behind-camera corners cannot extend it.
        for(int plane=0;plane<3&&count;++plane){
            const auto side=[&](const SceneVector& p){return plane==0?p.z-.1f:p.z*vertical_tangent+(plane==1?p.y:-p.y);};
            int next_count=0;
            auto previous=polygon[count-1];float previous_side=side(previous);
            for(int i=0;i<count;++i){
                const auto current=polygon[i];const float current_side=side(current);
                if((previous_side>=0)!=(current_side>=0)){
                    const float t=previous_side/(previous_side-current_side);
                    clipped[next_count++]={previous.x+(current.x-previous.x)*t,previous.y+(current.y-previous.y)*t,previous.z+(current.z-previous.z)*t};
                }
                if(current_side>=0)clipped[next_count++]=current;
                previous=current;previous_side=current_side;
            }
            polygon=clipped;count=next_count;
        }
        for(int i=0;i<count;++i){
            minimum=std::min(minimum,polygon[i].x+polygon[i].z*horizontal_tangent);
            maximum=std::max(maximum,polygon[i].x-polygon[i].z*horizontal_tangent);
        }
    }
    // Keep both horizontal view edges within the subject's projected span.
    // At full fit the interval closes; zooming in opens more travel. A width
    // edit, rotation or resize can make the projected subject narrower than
    // the view while it is off-centre. Allow travel back toward its centre.
    if(minimum>maximum) {
        const float recenter=(minimum+maximum)*.5f;
        return std::clamp(distance,std::min(0.0f,recenter),std::max(0.0f,recenter));
    }
    return std::clamp(distance,std::min(0.0f,minimum),std::max(0.0f,maximum));
}
void CameraController::derive_orbit() {
    const auto pivot=orbit_pivot();
    const float x=camera_.x-pivot.x,y=camera_.y-pivot.y,z=camera_.z-pivot.z;
    radius_=std::max(.1f,std::sqrt(x*x+y*y+z*z));
    azimuth_=mode_==CameraMode::CenterOrbit&&x*x+z*z<.000001f?camera_.yaw-pi:std::atan2(x,z);
    elevation_=std::clamp(std::asin(std::clamp(y/radius_,-1.0f,1.0f)),0.0f,orbit_elevation_limit());
}
bool CameraController::apply_orbit(float azimuth,float elevation,float radius,bool limit_zoom) {
    const float limit=orbit_elevation_limit();const auto pivot=orbit_pivot();
    elevation=std::clamp(elevation,0.0f,limit);radius=std::clamp(radius,.1f,100000.0f);
    // If the requested arc meets terrain, try progressively higher angles.
    // Never lift the position independently: keep the same centre and radius.
    for(int attempt=0;attempt<=90;++attempt){
        const float angle=std::min(limit,elevation+attempt*pi/180);
        const float horizontal=angle==pi/2?0:std::cos(angle);
        CameraState candidate{pivot.x+std::sin(azimuth)*horizontal*radius,
            pivot.y+std::sin(angle)*radius,pivot.z+std::cos(azimuth)*horizontal*radius,
            std::remainder(azimuth+pi,2*pi),-angle,camera_.fov};
        // Evaluate at the pivot to obtain the radius directly. Subtracting
        // two large distances loses precision after a large wheel gesture.
        auto origin=candidate;origin.x=pivot.x;origin.y=pivot.y;origin.z=pivot.z;
        float limited_radius=limit_zoom&&mode_==CameraMode::CenterOrbit&&road_zoom_limit_
            ?std::min(radius,std::max(.1f,-bounds_fit_inset(origin))):radius;
        if(mode_==CameraMode::CenterOrbit&&guideway_limit_){
            if(const auto offset=guideway_zoom_offset(*guideway_limit_,origin,aspect_,limited_radius)){
                if(*offset<.1){
                    if(angle==limit)break;
                    continue;
                }
                limited_radius=float(*offset);
            }
        }
        candidate.x=pivot.x+std::sin(azimuth)*horizontal*limited_radius;
        candidate.y=pivot.y+std::sin(angle)*limited_radius;
        candidate.z=pivot.z+std::cos(azimuth)*horizontal*limited_radius;
        const float ground=ground_?ground_(candidate.x,candidate.z):0;
        if(std::isfinite(ground)&&candidate.y>=ground+clearance&&finite(candidate)){
            camera_=candidate;azimuth_=azimuth;elevation_=angle;radius_=limited_radius;return true;
        }
        if(angle==limit)break;
    }
    return false;
}
void CameraController::set_model_bounds(const float* minimum,const float* maximum,float aspect,bool auto_frame,bool preserve_camera,bool road_zoom_limit) {
    if(!minimum||!maximum||!std::isfinite(aspect)||aspect<=0)throw std::invalid_argument("Invalid model bounds");
    float diagonal_squared=0;
    for(int i=0;i<3;++i){
        if(!std::isfinite(minimum[i])||!std::isfinite(maximum[i])||minimum[i]>maximum[i])throw std::invalid_argument("Invalid model bounds");
        const float d=maximum[i]-minimum[i];diagonal_squared+=d*d;
    }
    const bool retain_pivot=!auto_frame&&preserve_camera&&has_model_&&mode_==CameraMode::CenterOrbit;
    if(!retain_pivot)for(int i=0;i<3;++i)pivot_[i]=(minimum[i]+maximum[i])*.5f;
    aspect_=aspect;road_zoom_limit_=road_zoom_limit;
    guideway_limit_.reset();
    zoom_bounds_={{minimum[0],minimum[1],minimum[2]},{maximum[0],maximum[1],maximum[2]}};
    has_model_=true;has_point_orbit_pivot_=false;
    if(mode_==CameraMode::CenterOrbit&&!auto_frame&&!retain_pivot)align_center_orbit();
    derive_orbit();
    if(auto_frame&&!(preserve_camera&&mode_==CameraMode::FirstPersonEditor)){
        const float vertical_half_fov=camera_fov_radians(camera_.fov)*.5f;
        const float half_fov=std::min(vertical_half_fov,std::atan(std::tan(vertical_half_fov)*aspect));
        float distance=std::max(2.0f,.55f*std::sqrt(diagonal_squared)/std::sin(half_fov));
        for(int attempt=0;attempt<12;++attempt){
            if(apply_orbit(azimuth_,25*pi/180,distance))return;
            distance*=1.5f;
        }
    }else if(mode_==CameraMode::Orbit&&!preserve_camera)apply_orbit(azimuth_,elevation_,radius_);
    if(!preserve_camera)constrain_road_zoom(camera_);
    derive_orbit();
}
void CameraController::update(float forward,float right,float seconds,float speed) {
    if(mode_==CameraMode::Off||mode_==CameraMode::ZoomOnly||mode_==CameraMode::PointOrbit||(forward==0&&right==0)||seconds<=0)return;
    seconds=std::clamp(seconds,0.0f,.1f);
    if(mode_==CameraMode::CenterOrbit){
        if(!has_model_||right==0||!std::isfinite(right)||!std::isfinite(seconds)||!std::isfinite(speed))return;
        const float distance=center_orbit_pan_distance(std::clamp(right,-1.0f,1.0f)*speed*seconds);
        if(distance==0)return;
        const float dx=std::cos(camera_.yaw)*distance,dz=-std::sin(camera_.yaw)*distance;
        auto next=camera_;next.x+=dx;next.z+=dz;
        const auto pivot=orbit_pivot();
        const float ground=ground_?ground_(next.x,next.z):0;
        const float target_ground=ground_?ground_(pivot.x+dx,pivot.z+dz):0;
        if(!finite(next)||!std::isfinite(ground)||next.y<ground+clearance||!std::isfinite(target_ground)||pivot.y<target_ground+clearance)return;
        camera_=next;pivot_[0]=pivot.x+dx;pivot_[1]=pivot.y;pivot_[2]=pivot.z+dz;
        derive_orbit();
        constrain_guideway_zoom();
        return;
    }
    if(mode_==CameraMode::Orbit){
        if(has_model_)apply_orbit(azimuth_+right*seconds,elevation_+forward*seconds,radius_);
        return;
    }
    if(mode_==CameraMode::FirstPersonEditor){
        if(!std::isfinite(forward)||!std::isfinite(right)||!std::isfinite(seconds)||!std::isfinite(speed))return;
        auto next=camera_;
        next.yaw=std::remainder(next.yaw+std::clamp(right,-1.0f,1.0f)*seconds*1.5f,2*pi);
        const float distance=std::clamp(forward,-1.0f,1.0f)*speed*seconds;
        next.x+=std::sin(next.yaw)*distance;
        next.z+=std::cos(next.yaw)*distance;
        if(finite(next)&&constrain_ground(next))camera_=next;
        return;
    }
    const float magnitude=std::max(1.0f,std::sqrt(forward*forward+right*right));
    forward*=speed*seconds/magnitude;right*=speed*seconds/magnitude;
    CameraState next=camera_;
    next.x+=std::sin(camera_.yaw)*forward+std::cos(camera_.yaw)*right;
    next.z+=std::cos(camera_.yaw)*forward-std::sin(camera_.yaw)*right;
    if(finite(next)&&constrain_ground(next))camera_=next;
}
void CameraController::zoom_lens(float notches) {
    if(mode_!=CameraMode::Free||!std::isfinite(notches)||notches==0)return;
    camera_.fov=std::clamp(camera_.fov*std::pow(.9f,notches),camera_min_fov_degrees,camera_max_fov_degrees);
}
void CameraController::wheel(float notches) {
    if(mode_==CameraMode::Off||mode_==CameraMode::Ground||mode_==CameraMode::FirstPersonEditor||!std::isfinite(notches)||notches==0)return;
    if(mode_==CameraMode::PointOrbit&&has_point_orbit_pivot_){
        const float dx=camera_.x-point_orbit_pivot_.x,dy=camera_.y-point_orbit_pivot_.y,dz=camera_.z-point_orbit_pivot_.z;
        const float radius=std::sqrt(dx*dx+dy*dy+dz*dz),factor=std::pow(.85f,notches);
        if(!std::isfinite(radius)||radius<=.001f||!std::isfinite(factor))return;
        const float scale=std::clamp(radius*factor,.1f,100000.0f)/radius;
        CameraState next=camera_;next.x=point_orbit_pivot_.x+dx*scale;next.y=point_orbit_pivot_.y+dy*scale;next.z=point_orbit_pivot_.z+dz*scale;
        const float ground=ground_?ground_(next.x,next.z):0;
        if(std::isfinite(ground)&&next.y>=ground+clearance&&finite(next))camera_=next;
        return;
    }
    if(mode_==CameraMode::PointOrbit){
        CameraState next=camera_;
        const float distance=notches*2;
        const float horizontal=std::abs(camera_.pitch)==pi/2?0:std::cos(camera_.pitch);
        next.x+=std::sin(camera_.yaw)*horizontal*distance;
        next.y+=std::sin(camera_.pitch)*distance;
        next.z+=std::cos(camera_.yaw)*horizontal*distance;
        const float ground=ground_?ground_(next.x,next.z):0;
        if(std::isfinite(ground)&&next.y>=ground+clearance&&finite(next))camera_=next;
        return;
    }
    if(mode_==CameraMode::Orbit||mode_==CameraMode::CenterOrbit){
        if(has_model_){
            const auto previous=camera_;const float previous_radius=radius_,previous_elevation=elevation_;
            const float previous_pivot_x=pivot_[0];
            // Inward zoom targets the main road centreline while retaining
            // the panned road station.
            if(mode_==CameraMode::CenterOrbit&&road_zoom_limit_&&notches>0)
                pivot_[0]=(zoom_bounds_.minimum.x+zoom_bounds_.maximum.x)*.5f;
            if(!apply_orbit(azimuth_,elevation_,radius_*std::pow(.85f,notches),notches<0)){
                pivot_[0]=previous_pivot_x;
                return;
            }
            // Rotation can leave the view beyond the new directional limit.
            // An outward wheel gesture must then stop, not jump inward.
            if(mode_==CameraMode::CenterOrbit&&!guideway_limit_&&notches<0&&radius_<previous_radius){
                camera_=previous;radius_=previous_radius;elevation_=previous_elevation;
            }
        }
        return;
    }
    CameraState next=camera_;
    const float distance=notches*2;
    const float horizontal=std::abs(camera_.pitch)==pi/2?0:std::cos(camera_.pitch);
    next.x+=std::sin(camera_.yaw)*horizontal*distance;
    next.y+=std::sin(camera_.pitch)*distance;
    next.z+=std::cos(camera_.yaw)*horizontal*distance;
    if(finite(next)&&constrain_ground(next))camera_=next;
}
void CameraController::drag(float dx,float dy) {
    if(mode_==CameraMode::CenterOrbit){
        if(has_model_&&std::isfinite(dx)&&std::isfinite(dy)&&(dx!=0||dy!=0))
            apply_orbit(azimuth_+dx*.005f,elevation_-dy*.005f,radius_,false);
        return;
    }
    if((mode_!=CameraMode::Free&&mode_!=CameraMode::Ground&&mode_!=CameraMode::FirstPersonEditor)||!std::isfinite(dx)||!std::isfinite(dy)||(dx==0&&dy==0))return;
    camera_.yaw=std::remainder(camera_.yaw+dx*.005f,2*pi);
    camera_.pitch=std::clamp(camera_.pitch-dy*.005f,-1.5f,1.5f);
}
bool CameraController::set_point_orbit_pivot(const SceneVector& pivot) {
    has_point_orbit_pivot_=false;
    if(!std::isfinite(pivot.x)||!std::isfinite(pivot.y)||!std::isfinite(pivot.z))return false;
    const float x=camera_.x-pivot.x,y=camera_.y-pivot.y,z=camera_.z-pivot.z;
    const float radius=std::sqrt(x*x+y*y+z*z);
    if(!std::isfinite(radius)||radius<.1f)return false;
    point_orbit_pivot_=pivot;has_point_orbit_pivot_=true;return true;
}
void CameraController::point_orbit_drag(float dx,float dy) {
    if(mode_!=CameraMode::PointOrbit||!has_point_orbit_pivot_||!std::isfinite(dx)||!std::isfinite(dy)||(dx==0&&dy==0))return;
    constexpr float min_pitch=-pi/2,max_pitch=0;
    const float yaw=camera_.yaw;
    const float next_yaw=std::remainder(yaw+dx*.005f,2*pi);
    const float next_pitch=std::clamp(camera_.pitch+dy*.005f,min_pitch,max_pitch);
    const float pitch_delta=next_pitch-camera_.pitch;
    SceneVector relative{camera_.x-point_orbit_pivot_.x,camera_.y-point_orbit_pivot_.y,camera_.z-point_orbit_pivot_.z};
    // Rotate the camera offset and orientation together, preserving the clicked point's screen offset.
    relative=rotate_y(relative,-yaw);
    relative=rotate_x(relative,-pitch_delta);
    relative=rotate_y(relative,next_yaw);
    CameraState next{point_orbit_pivot_.x+relative.x,point_orbit_pivot_.y+relative.y,point_orbit_pivot_.z+relative.z,next_yaw,next_pitch,camera_.fov};
    const float ground=ground_?ground_(next.x,next.z):0;
    if(std::isfinite(ground)&&next.y>=ground+clearance&&finite(next))camera_=next;
}
void CameraController::set_top_view() {
    const float x=has_model_?pivot_[0]:0,z=has_model_?pivot_[2]:0;
    const float centre_y=has_model_?pivot_[1]:0;
    const float ground=ground_?ground_(x,z):0;
    if(!std::isfinite(ground))throw std::invalid_argument("Cannot position top camera over invalid terrain height");
    const float distance=has_model_?radius_:std::max(10.0f,std::abs(camera_.y));
    CameraState next{x,std::max(centre_y+distance,ground+clearance),z,0,-pi/2,camera_.fov};
    if(!finite(next))throw std::invalid_argument("Top camera position exceeds supported range");
    camera_=next;
    if(has_model_)derive_orbit();
    constrain_guideway_zoom();
}
void CameraController::set_bridge_view(float aspect,bool preserve_camera) {
    const float low[]{-20.f,10.f,-125.f},high[]{20.f,10.f,125.f};
    set_model_bounds(low,high,aspect,false,true,true);
    if(preserve_camera)return;
    pivot_[0]=0;pivot_[1]=10;pivot_[2]=0;
    // Looking across X keeps the Z crossing horizontal. Fit its endpoints
    // through the same projected-corner limit used by outward wheel gestures.
    const float angle=70*pi/180;
    CameraState origin{0,10,0,-pi/2,-angle,camera_.fov};
    const float distance=mode_==CameraMode::CenterOrbit?std::max(.1f,-bounds_fit_inset(origin)):
        125.f/(std::tan(camera_fov_radians(camera_.fov)*.5f)*aspect)+20.f;
    apply_orbit(pi/2,angle,distance,false);
}
void CameraController::set_bridge_asset_view(const ModelBounds& bounds,float aspect,bool preserve_camera,
                                              std::optional<GuidewayVisibilityLimit> guideway_limit) {
    if(guideway_limit){
        const auto valid_endpoint=[](SceneVector p){return std::isfinite(p.x)&&std::isfinite(p.y)&&std::isfinite(p.z);};
        if(!valid_endpoint(guideway_limit->beam_start)||!valid_endpoint(guideway_limit->beam_end)||
            !std::isfinite(guideway_limit->max_visible_length)||guideway_limit->max_visible_length<=0)
            throw std::invalid_argument("Invalid guideway visibility limit");
    }
    const float low[]{bounds.minimum.x,std::min(bounds.maximum.y,std::max(0.f,bounds.minimum.y)),bounds.minimum.z};
    const float high[]{bounds.maximum.x,bounds.maximum.y,bounds.maximum.z};
    set_model_bounds(low,high,aspect,!preserve_camera,preserve_camera);
    guideway_limit_=guideway_limit;
    if(preserve_camera){
        constrain_guideway_zoom();
        return;
    }
    if(guideway_limit) {
        const auto& beam=*guideway_limit;
        // Frame the beam broadside just above centre, with room for the
        // signal beyond the lead cab on the right.
        pivot_[0]=(beam.beam_start.x+beam.beam_end.x)*.5f;
        pivot_[1]=(beam.beam_start.y+beam.beam_end.y)*.5f-4.1f;
        pivot_[2]=(beam.beam_start.z+beam.beam_end.z)*.5f;
        const float distance=112.f/(2.f*std::tan(camera_fov_radians(camera_.fov)*.5f)*aspect);
        apply_orbit(89.f*pi/180.f,17.4f*pi/180.f,std::max(distance,9.f),false);
        return;
    }
    const float azimuth=65*pi/180,elevation=19*pi/180;
    const auto centre=orbit_pivot();
    const CameraState origin{centre.x,centre.y,centre.z,azimuth-pi,-elevation,camera_.fov};
    apply_orbit(azimuth,elevation,std::max(2.f,-bounds_fit_inset(origin)*1.12f),false);
    constrain_guideway_zoom();
}
void CameraController::set_rail_definition_view(const ModelBounds& bounds,float aspect,bool icon) {
    const float low[]{bounds.minimum.x,bounds.minimum.y,bounds.minimum.z};
    const float high[]{bounds.maximum.x,bounds.maximum.y,bounds.maximum.z};
    set_model_bounds(low,high,aspect,false,true);
    for(int axis=0;axis<3;++axis)pivot_[axis]=(low[axis]+high[axis])*.5f;
    auto subject=bounds;
    // Frame the two signals in the editor. The catalogue icon covers a shorter
    // stretch to keep individual sleepers readable at 96 px.
    const float half_length=icon?6.f:20.f;
    subject.minimum.z=std::max(low[2],pivot_[2]-half_length);
    subject.maximum.z=std::min(high[2],pivot_[2]+half_length);
    if(!icon) {
        // Fit along the track centreline. Including the near ballast shoulder
        // in the fit adds several metres of empty space beyond each signal.
        subject.minimum.x=subject.maximum.x=pivot_[0];
    }
    const float azimuth=(icon?35.f:-90.f)*pi/180,elevation=(icon?50.f:15.f)*pi/180;
    const auto centre=orbit_pivot();
    const CameraState origin{centre.x,centre.y,centre.z,azimuth-pi,-elevation,camera_.fov};
    const float distance=std::max(2.f,-native_viewer::bounds_fit_inset(subject,origin,aspect,icon?.9f:.98f,1.f));
    apply_orbit(azimuth,elevation,distance,false);
}
void CameraController::set_rail_class_view(const ModelBounds& bounds,float aspect) {
    const float low[]{bounds.minimum.x,bounds.minimum.y,bounds.minimum.z};
    const float high[]{bounds.maximum.x,bounds.maximum.y,bounds.maximum.z};
    set_model_bounds(low,high,aspect,false,true);
    for(int axis=0;axis<3;++axis)pivot_[axis]=(low[axis]+high[axis])*.5f;
    // Keep the entire line available for orbiting, but frame the switch and
    // both locomotives as before. An empty preview has only fallback bounds.
    auto subject=bounds;
    if(high[2]-low[2]>2.f*rail_class_tail_extension_meters) {
        subject.minimum.z+=rail_class_tail_extension_meters;
        subject.maximum.z-=rail_class_tail_extension_meters;
    }
    // The shallow asset-table layout has controls across its bottom edge.
    // Level the approaches so the near locomotive clears the time slider.
    const float azimuth=std::lerp(-84.f,-89.f,std::clamp(aspect-3.f,0.f,1.f))*pi/180,elevation=48.f*pi/180;
    const auto centre=orbit_pivot();
    const CameraState origin{centre.x,centre.y,centre.z,azimuth-pi,-elevation,camera_.fov};
    const float distance=-native_viewer::bounds_fit_inset(subject,origin,aspect,1.f,1.f);
    apply_orbit(azimuth,elevation,std::max(2.f,distance),false);
}
void CameraController::set_rail_tunnel_view(const ModelBounds& bounds,float aspect) {
    const float low[]{bounds.minimum.x,bounds.minimum.y,bounds.minimum.z};
    const float high[]{bounds.maximum.x,bounds.maximum.y,bounds.maximum.z};
    // Retain full geometry bounds for orbit/pan, but compose the near portal and
    // its first stretch. Nothing is cut from the production tunnel geometry.
    set_model_bounds(low,high,aspect,false,true);
    auto entrance=bounds;
    entrance.maximum.z=std::min(high[2],low[2]+std::max(18.f,(high[0]-low[0])*3.f));
    pivot_[0]=(low[0]+high[0])*.5f;pivot_[1]=(low[1]+high[1])*.5f;
    pivot_[2]=(entrance.minimum.z+entrance.maximum.z)*.5f;
    const float azimuth=200*pi/180,elevation=12*pi/180;
    const auto centre=orbit_pivot();
    const CameraState origin{centre.x,centre.y,centre.z,azimuth-pi,-elevation,camera_.fov};
    const float distance=std::max(2.f,-native_viewer::bounds_fit_inset(entrance,origin,aspect,.9f,1.f));
    apply_orbit(azimuth,elevation,distance,false);
}
void CameraController::set_electricity_line_view(const ModelBounds& bounds,float aspect,bool preserve_camera) {
    const float low[]{bounds.minimum.x,bounds.minimum.y,bounds.minimum.z};
    const float high[]{bounds.maximum.x,bounds.maximum.y,bounds.maximum.z};
    set_model_bounds(low,high,aspect,false,true);
    if(preserve_camera)return;
    for(int axis=0;axis<3;++axis)pivot_[axis]=(low[axis]+high[axis])*.5f;
    // Broadside keeps the complete line horizontal, including the end towers.
    const float azimuth=(high[2]-low[2]>=high[0]-low[0])?pi/2:pi;
    const float elevation=15*pi/180;
    const auto centre=orbit_pivot();
    const CameraState origin{centre.x,centre.y,centre.z,azimuth-pi,-elevation,camera_.fov};
    const float distance=std::max(2.f,-native_viewer::bounds_fit_inset(bounds,origin,aspect,.92f,1.f));
    apply_orbit(azimuth,elevation,distance,false);
}
void CameraController::set_junction_asset_view(const ModelBounds& bounds,float aspect) {
    // Look along the signal-controlled street with the separate zebra on the left.
    const float low[]{bounds.minimum.x-3.f,bounds.minimum.y,bounds.minimum.z-4.f};
    const float high[]{bounds.maximum.x+3.f,bounds.maximum.y+2.f,bounds.maximum.z+4.f};
    set_model_bounds(low,high,aspect,false,true);
    for(int axis=0;axis<3;++axis)pivot_[axis]=(low[axis]+high[axis])*.5f;
    const auto centre=orbit_pivot();
    const float azimuth=193*pi/180,elevation=47*pi/180;
    const CameraState origin{centre.x,centre.y,centre.z,azimuth-pi,-elevation,camera_.fov};
    apply_orbit(azimuth,elevation,std::max(2.f,-bounds_fit_inset(origin)*1.12f),false);
}
bool CameraController::set_junction_element_view(const ModelBounds& bounds,SceneVector forward,float aspect) {
    const float low[]{bounds.minimum.x,bounds.minimum.y,bounds.minimum.z};
    const float high[]{bounds.maximum.x,bounds.maximum.y,bounds.maximum.z};
    set_model_bounds(low,high,aspect,false,true);
    for(int axis=0;axis<3;++axis)pivot_[axis]=(low[axis]+high[axis])*.5f;
    const auto centre=orbit_pivot();
    const float facing=std::hypot(forward.x,forward.z)>1e-4f?std::atan2(forward.x,forward.z):azimuth_;
    const float azimuth=facing+26*pi/180,elevation=19*pi/180;
    const CameraState origin{centre.x,centre.y,centre.z,azimuth-pi,-elevation,camera_.fov};
    return apply_orbit(azimuth,elevation,std::max(2.f,-bounds_fit_inset(origin)*1.3f),false);
}
void CameraController::set_top_road_view(const float* minimum,const float* maximum) {
    if(!minimum||!maximum)throw std::invalid_argument("Invalid road surface bounds");
    for(int i=0;i<3;++i)
        if(!std::isfinite(minimum[i])||!std::isfinite(maximum[i])||minimum[i]>maximum[i])
            throw std::invalid_argument("Invalid road surface bounds");
    const float road_length=maximum[2]-minimum[2];
    if(!std::isfinite(road_length)||road_length<=0)throw std::invalid_argument("Road surface has no length");
    const float distance=road_length/(2.0f*std::tan(camera_fov_radians(camera_.fov)/2.0f)*aspect_);
    const float road_centre_x=(minimum[0]+maximum[0])*.5f;
    const float road_centre_y=(minimum[1]+maximum[1])*.5f;
    const float road_centre_z=(minimum[2]+maximum[2])*.5f;
    // At yaw=-pi/2, screen-up is world -X: definition lane order runs top to bottom.
    // Fit at the highest surface height so raised endpoints remain in view.
    CameraState next{road_centre_x,maximum[1]+distance,road_centre_z,-pi/2,-pi/2,camera_.fov};
    if(!finite(next)||!constrain_ground(next))throw std::invalid_argument("Top road camera exceeds supported range or terrain height is invalid");
    constrain_road_zoom(next);
    pivot_[0]=road_centre_x;pivot_[1]=road_centre_y;pivot_[2]=road_centre_z;
    has_model_=true;radius_=next.y-road_centre_y;azimuth_=pi/2;elevation_=pi/2;
    camera_=next;
    if(mode_==CameraMode::CenterOrbit)derive_orbit();
}
}
