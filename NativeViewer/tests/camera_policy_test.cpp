#include "camera_controller.h"
#include "model_visibility.h"
#include "rail_preview_course.h"
#include <algorithm>
#include <cassert>
#include <cmath>
#include <iostream>
#include <limits>
using namespace native_viewer;
bool near(float a,float b){return std::abs(a-b)<.001f;}
int main(){
 const std::array<float,16> placed{0,0,-2,0, 0,1,0,0, -3,0,0,0, 10,20,30,1};
 const auto bounds=placed_bounds({{-1,-2,-3},{2,3,4}},placed);
 assert(near(bounds.minimum.x,-2.05f)&&near(bounds.maximum.x,19.05f));
 assert(near(bounds.minimum.z,25.95f)&&near(bounds.maximum.z,32.05f));
 const float clip[]{1,0,0,0, 0,1,0,0, 0,0,1,0, -10,0,0,1};
 assert(shadow_intersects({{8,-3,200},{9,0,201}},clip));
 assert(!shadow_intersects({{8,-3,200},{8.9f,0,201}},clip));
 assert(!shadow_intersects({{9,2,0},{11,3,1}},clip));
 assert(model_pass_enabled(ModelShaderProfile::Sleeper,false,-1));
 assert(!model_pass_enabled(ModelShaderProfile::Sleeper,true,-1));
 assert(!model_pass_enabled(ModelShaderProfile::Sleeper,false,0));
 assert(model_pass_enabled(ModelShaderProfile::Infrastructure,false,2));
 assert(!model_pass_enabled(ModelShaderProfile::Infrastructure,false,3));
 assert(!model_pass_enabled(ModelShaderProfile::Vehicle,false,3));
 assert(model_pass_enabled(ModelShaderProfile::Generic,false,3));
 // The vertical lens is part of camera state and survives manual movement,
 // orbit reconstruction, editor poses and framing changes.
 CameraController variable_fov;
 variable_fov.set_camera({0,20,0,0,-.4f,80.f});
 assert(near(variable_fov.camera().fov,80.f));
 variable_fov.zoom_lens(10);
 const auto optical=variable_fov.camera();
 assert(optical.fov<30.f&&optical.x==0&&optical.y==20&&optical.z==0&&near(optical.pitch,-.4f)&&optical.yaw==0);
 variable_fov.zoom_lens(-10);
 assert(near(variable_fov.camera().fov,80.f));
 variable_fov.zoom_lens(200);
 assert(variable_fov.camera().fov==camera_min_fov_degrees);
 assert(near(std::tan(camera_fov_radians(45)/2)/std::tan(camera_fov_radians(variable_fov.camera().fov)/2),25.f));
 variable_fov.zoom_lens(-200);
 assert(variable_fov.camera().fov==camera_max_fov_degrees);
 variable_fov.set_camera({0,20,0,0,-.4f,80.f});
 variable_fov.update(1,0,.1f);variable_fov.wheel(1);variable_fov.drag(5,3);
 assert(near(variable_fov.camera().fov,80.f));
 variable_fov.set_mode("Off");
 variable_fov.set_editor_camera({0,-8,0,1.f,-.3f,120.f});
 assert(near(variable_fov.camera().fov,120.f));
 variable_fov.set_top_view();assert(near(variable_fov.camera().fov,120.f));
 variable_fov.set_camera({0,20,0,0,-.4f,5.f});
 float fov_lo[]{-2,0,-2},fov_hi[]{2,4,2};
 variable_fov.set_mode("Orbit");variable_fov.set_model_bounds(fov_lo,fov_hi,1,true);
 assert(near(variable_fov.camera().fov,5.f));
 bool bad_fov=false;try{variable_fov.set_camera({0,20,0,0,-.4f,1.898f});}catch(...){bad_fov=true;}assert(bad_fov);
 bad_fov=false;try{variable_fov.set_camera({0,20,0,0,-.4f,120.01f});}catch(...){bad_fov=true;}assert(bad_fov);
 const ModelBounds fov_bounds{{-2,0,-2},{2,4,2}};
 const auto narrow= bounds_fit_inset(fov_bounds,{0,20,0,0,-.4f,20.f},1.f,1.f,0.f);
 const auto wide= bounds_fit_inset(fov_bounds,{0,20,0,0,-.4f,100.f},1.f,1.f,0.f);
 assert(narrow<wide);
 CameraController c; c.set_camera({0,10,0,0,-.5f});
 c.update(1,0,.1f); assert(near(c.camera().y,10)&&near(c.camera().z,1));
 c.wheel(1); assert(c.camera().y<10); c.drag(100,100); assert(c.camera().yaw>.49f);
 c.set_mode("Off"); auto a=c.camera();c.update(1,1,.1f);c.wheel(3);c.drag(10,10);assert(near(c.camera().x,a.x)&&near(c.camera().pitch,a.pitch));
 // A building editor can look beneath the terrain; ordinary camera commands keep their clearance.
 c.set_editor_camera({0,-8,0,1.f,-.3f});assert(near(c.camera().y,-8.f));
 c.set_camera(a);assert(c.camera().y>=1.f);
 c.set_mode("Orbit");a=c.camera();c.update(1,1,.1f);assert(near(a.x,c.camera().x));
 float lo[]{-1,0,-1},hi[]{1,4,1};c.set_ground_query([](float,float){return 0.f;});c.set_model_bounds(lo,hi,1,true);
 for(int i=0;i<100;++i)c.update(1,1,.1f);assert(-c.camera().pitch<=70*3.14159265/180+.00001);
 for(int i=0;i<100;++i)c.update(-1,1,.1f);assert(c.camera().pitch<=0&&c.camera().y>=1.0f);
 c.set_ground_query([](float,float){return 4.f;});c.wheel(-10);assert(c.camera().y>=5.0f);
 for(int i=0;i<100;++i)c.wheel(1);assert(c.camera().y>=5.0f);
 bool rejected=false;try{c.set_mode("Nope");}catch(...){rejected=true;}assert(rejected);
 constexpr float half_pi=3.14159265358979323846f/2;
 CameraController zoom;
 zoom.set_mode("Zoom only");assert(zoom.mode()==CameraMode::ZoomOnly);
 assert(std::string_view(zoom.mode_name())=="ZoomOnly");
 zoom.set_top_view();a=zoom.camera();
 assert(a.x==0&&a.z==0&&a.pitch==-half_pi&&a.y>=10);
 zoom.update(1,1,.1f);zoom.drag(40,60);assert(near(zoom.camera().y,a.y)&&zoom.camera().pitch==a.pitch);
 zoom.wheel(1);assert(near(zoom.camera().y,a.y-2)&&zoom.camera().x==0&&zoom.camera().z==0);
 float shifted_lo[]{2,0,8},shifted_hi[]{6,6,10};
 zoom.set_model_bounds(shifted_lo,shifted_hi,1,true);a=zoom.camera();
 const float framed_distance=std::sqrt((a.x-4)*(a.x-4)+(a.y-3)*(a.y-3)+(a.z-9)*(a.z-9));
 zoom.set_top_view();a=zoom.camera();assert(a.x==4&&a.z==9&&a.pitch==-half_pi&&near(a.y-3,framed_distance));
 for(auto mode:{"Free","Off","Orbit","ZoomOnly"}){
   zoom.set_mode(mode);zoom.set_top_view();a=zoom.camera();
   zoom.update(0,0,.1f);zoom.wheel(0);zoom.drag(0,0);
   assert(zoom.camera().pitch==a.pitch&&near(zoom.camera().x,a.x)&&near(zoom.camera().y,a.y)&&near(zoom.camera().z,a.z));
 }
 zoom.set_camera({0,10,0,0,-half_pi});
 rejected=false;try{zoom.set_camera({0,10,0,0,-half_pi-.01f});}catch(...){rejected=true;}assert(rejected);
 auto pivot_view=[](const CameraState& camera,const SceneVector& target){
   const SceneVector f{std::sin(camera.yaw)*std::cos(camera.pitch),std::sin(camera.pitch),std::cos(camera.yaw)*std::cos(camera.pitch)};
   const SceneVector r{std::cos(camera.yaw),0,-std::sin(camera.yaw)};
   const SceneVector u{-std::sin(camera.yaw)*std::sin(camera.pitch),std::cos(camera.pitch),-std::cos(camera.yaw)*std::sin(camera.pitch)};
   const SceneVector d{target.x-camera.x,target.y-camera.y,target.z-camera.z};
   return std::array<float,3>{d.x*r.x+d.y*r.y+d.z*r.z,d.x*u.x+d.y*u.y+d.z*u.z,d.x*f.x+d.y*f.y+d.z*f.z};
 };
 // The assembly focus must frame every transformed bound corner and
 // approach from the authored face for wide and narrow editor viewports.
 const ModelBounds assembly{{-20,0,-6},{-16,6,-3}};
 const SceneVector assembly_center{-18,3,-4.5f};
 for(float aspect:{.75f,1.45f,2.f}){
   CameraController focus;
   focus.set_mode("center-orbit");
   assert(focus.set_junction_element_view(assembly,{-1,0,0},aspect));
   const auto camera=focus.camera();
   assert(camera.x<assembly_center.x);
   const auto centre=pivot_view(camera,assembly_center);
   assert(near(centre[0],0)&&near(centre[1],0)&&centre[2]>0);
   const float half_fov=std::tan(viewer_vertical_fov_radians*.5f);
   for(const auto x:{assembly.minimum.x,assembly.maximum.x})
     for(const auto y:{assembly.minimum.y,assembly.maximum.y})
       for(const auto z:{assembly.minimum.z,assembly.maximum.z}){
         const auto p=pivot_view(camera,{x,y,z});
         assert(p[2]>0&&std::abs(p[0])<p[2]*half_fov*aspect&&std::abs(p[1])<p[2]*half_fov);
       }
 }
 for(const float width:{8.0f,22.0f})for(const float aspect:{1100.0f/350.0f,800.0f/600.0f}){
   const float road_low[]{-width*.5f,-.4f,-100},road_high[]{width*.5f,.2f,100};
   CameraController road;road.set_aspect_ratio(aspect);road.set_top_road_view(road_low,road_high);a=road.camera();
   const float target_y=road_high[1];
   const float visible_span=2*(a.y-target_y)*std::tan(viewer_vertical_fov_radians*.5f);
   assert(near(a.x,0)&&near(visible_span*aspect,road_high[2]-road_low[2]));
   assert(near(a.z,0)&&near(a.yaw,-half_pi)&&near(a.pitch,-half_pi));
   auto screen=[&](const SceneVector& world){
     const auto p=pivot_view(a,world);
     return std::array<float,2>{.5f+p[0]/(visible_span*aspect),.5f-p[1]/visible_span};
   };
   const auto first_edge=screen({road_low[0],target_y,0}),last_edge=screen({road_high[0],target_y,0});
   assert(first_edge[1]<last_edge[1]); // Definition order (-X to +X) reads top to bottom.
   assert(near(first_edge[1],.5f-width*.5f/visible_span)&&near(last_edge[1],.5f+width*.5f/visible_span));
   const auto endpoint_a=screen({0,target_y,road_low[2]}),endpoint_b=screen({0,target_y,road_high[2]});
   assert(near(endpoint_a[0],0)&&near(endpoint_b[0],1));
   assert(endpoint_b[0]>endpoint_a[0]&&near(endpoint_a[1],endpoint_b[1])); // A_TO_B points right.
   road.set_mode("Orbit");road.set_top_road_view(road_low,road_high);road.wheel(1);
   assert(near(road.camera().yaw,-half_pi));
 }
 CameraController overridden;overridden.set_mode("Orbit");overridden.set_camera({3,17,-9,.8f,-.4f});
 a=overridden.camera();float changed_lo[]{-20,-2,-100},changed_hi[]{20,4,100};
 overridden.set_model_bounds(changed_lo,changed_hi,1100.0f/350.0f,false,true);
 assert(near(overridden.camera().x,a.x)&&near(overridden.camera().y,a.y)&&near(overridden.camera().z,a.z));
 CameraController point;point.set_ground_query([](float,float){return 0.0f;});
 point.set_camera({0,20,0,half_pi,-half_pi});point.set_mode("point-orbit");
 assert(point.mode()==CameraMode::PointOrbit&&std::string_view(point.mode_name())=="PointOrbit");
 a=point.camera();const SceneVector hit{3,0,6};assert(point.set_point_orbit_pivot(hit));
 assert(near(point.camera().x,a.x)&&near(point.camera().y,a.y)&&near(point.camera().z,a.z));
 const auto view_before=pivot_view(a,hit);point.update(1,1,.1f);
 assert(near(point.camera().x,a.x)&&near(point.camera().y,a.y)&&near(point.camera().z,a.z)&&near(point.camera().yaw,a.yaw)&&near(point.camera().pitch,a.pitch));
 point.point_orbit_drag(.5f,.5f);a=point.camera();
 assert(near(a.yaw,half_pi+.0025f)&&near(a.pitch,-half_pi+.0025f));
 const auto view_after=pivot_view(a,hit);for(int i=0;i<3;++i)assert(near(view_before[i],view_after[i]));
 const float radius_before=std::sqrt((a.x-hit.x)*(a.x-hit.x)+(a.y-hit.y)*(a.y-hit.y)+(a.z-hit.z)*(a.z-hit.z));
 point.wheel(1);const auto zoomed=point.camera();
 const float radius_after=std::sqrt((zoomed.x-hit.x)*(zoomed.x-hit.x)+(zoomed.y-hit.y)*(zoomed.y-hit.y)+(zoomed.z-hit.z)*(zoomed.z-hit.z));
 assert(near(radius_after,radius_before*.85f)&&zoomed.y<a.y);
 point.set_ground_query([](float,float){return 19.0f;});const auto before_blocked_zoom=point.camera();point.wheel(1);
 assert(near(point.camera().x,before_blocked_zoom.x)&&near(point.camera().y,before_blocked_zoom.y));
 point.set_ground_query([](float,float){return 0.0f;});
 const float nan=std::numeric_limits<float>::quiet_NaN();const auto before_miss=point.camera();
 assert(!point.set_point_orbit_pivot({nan,0,0}));point.point_orbit_drag(1,1);
 assert(near(point.camera().x,before_miss.x)&&near(point.camera().y,before_miss.y));
 CameraController point_zoom;point_zoom.set_ground_query([](float,float){return 0.0f;});
 point_zoom.set_camera({0,10,0,0,-half_pi});point_zoom.set_mode("PointOrbit");
 for(int i=0;i<100;++i)point_zoom.wheel(1);
 assert(point_zoom.camera().y>=1.0f);
 // The same metre of clearance applies to direct positioning in every mode,
 // including Off, where host commands remain enabled.
 for(auto mode:{"Free","Off","Orbit","ZoomOnly","PointOrbit","CenterOrbit"}) {
   CameraController minimum;minimum.set_mode(mode);
   minimum.set_ground_query([](float,float){return 7.0f;});
   minimum.set_camera({0,-10,0,0,-half_pi});assert(near(minimum.camera().y,8.0f));
   minimum.set_camera({0,10,0,0,-half_pi});
   for(int i=0;i<20;++i)minimum.wheel(1);
   assert(minimum.camera().y>=8.0f);
 }
 // Free movement follows rising terrain and dolly/zoom cannot pass its floor.
 CameraController slope;slope.set_ground_query([](float,float z){return z*2;});
 slope.set_camera({0,1,0,0,0});slope.update(1,0,.1f);
 assert(near(slope.camera().z,1)&&near(slope.camera().y,3));
 slope.wheel(1);assert(near(slope.camera().z,3)&&near(slope.camera().y,7));
 slope.set_mode("ZoomOnly");slope.set_camera({0,8,3,0,-half_pi});
 slope.wheel(100);assert(near(slope.camera().y,7));
 // Attaching terrain after initial positioning immediately makes it safe.
 CameraController late_ground;late_ground.set_camera({0,2,0,0,-half_pi});
 late_ground.set_ground_query([](float,float){return 5.0f;});assert(near(late_ground.camera().y,6));
 rejected=false;try{late_ground.set_ground_query([](float,float){return std::numeric_limits<float>::quiet_NaN();});}catch(...){rejected=true;}
 assert(rejected&&near(late_ground.camera().y,6));
 late_ground.set_camera({0,0,0,0,0});assert(near(late_ground.camera().y,6));
 // Reject a point-orbit arc that would pass below the floor rather than
 // moving its pivot or lifting one end independently.
 CameraController low_point;low_point.set_ground_query([](float,float){return 0.0f;});
 low_point.set_camera({0,2,0,0,-half_pi});low_point.set_mode("PointOrbit");
 assert(low_point.set_point_orbit_pivot({0,0,0}));a=low_point.camera();
 low_point.point_orbit_drag(0,400);assert(near(low_point.camera().y,a.y)&&near(low_point.camera().pitch,a.pitch));
 for(int i=0;i<100;++i)low_point.wheel(1);assert(low_point.camera().y>=1.0f);
 // Top-road framing normally clears the ground by much more than a metre,
 // but still respects a supplied terrain surface above the road bounds.
 CameraController raised_road;raised_road.set_ground_query([](float,float){return 100.0f;});
 raised_road.set_aspect_ratio(3.f);
 float raised_low[]{-4,0,-100},raised_high[]{4,.2f,100};
 raised_road.set_top_road_view(raised_low,raised_high);assert(near(raised_road.camera().y,101));
 // Centre orbit is mouse-only and can look horizontally without putting the
 // camera on the road. Its effective pivot is one metre above this terrain.
 const auto same_camera=[](const CameraState& lhs,const CameraState& rhs){
   return near(lhs.x,rhs.x)&&near(lhs.y,rhs.y)&&near(lhs.z,rhs.z)&&near(lhs.yaw,rhs.yaw)&&near(lhs.pitch,rhs.pitch);
 };
 const auto distance_to=[](const CameraState& camera,const SceneVector& pivot){
   const float x=camera.x-pivot.x,y=camera.y-pivot.y,z=camera.z-pivot.z;
   return std::sqrt(x*x+y*y+z*z);
 };
 CameraController centre;centre.set_ground_query([](float,float){return 10.f;});
 centre.set_mode("center-orbit");
 assert(centre.mode()==CameraMode::CenterOrbit&&std::string_view(centre.mode_name())=="CenterOrbit");
 const float centre_low[]{2,10,-100},centre_high[]{6,10.2f,100};
 const SceneVector centre_pivot{4,11,0};
 centre.set_model_bounds(centre_low,centre_high,3,false,true);
 centre.set_camera({4,21,-10,0,-half_pi*.5f});
 a=centre.camera();centre.update(1,1,.1f);
 assert(same_camera(a,centre.camera()));
 const float centre_radius=distance_to(a,centre_pivot);
 centre.drag(0,1000);a=centre.camera();
 assert(near(a.pitch,0)&&near(a.y,11)&&near(distance_to(a,centre_pivot),centre_radius));
 auto centred=pivot_view(a,centre_pivot);assert(near(centred[0],0)&&near(centred[1],0)&&centred[2]>0);
 centre.drag(100,0);
 assert(near(centre.camera().yaw,a.yaw+.5f)&&near(centre.camera().pitch,0)&&near(centre.camera().y,11));
 assert(near(distance_to(centre.camera(),centre_pivot),centre_radius));
 centred=pivot_view(centre.camera(),centre_pivot);assert(near(centred[0],0)&&near(centred[1],0));
 a=centre.camera();centre.drag(0,1000);assert(same_camera(a,centre.camera()));
 // A clicked-world pivot is irrelevant in this mode; zoom stays centred.
 assert(centre.set_point_orbit_pivot({80,30,60}));centre.wheel(1);
 assert(near(distance_to(centre.camera(),centre_pivot),centre_radius*.85f)&&near(centre.camera().y,11)&&near(centre.camera().pitch,0));
 centred=pivot_view(centre.camera(),centre_pivot);assert(near(centred[0],0)&&near(centred[1],0));
 for(int i=0;i<100;++i)centre.wheel(1);
 assert(near(centre.camera().y,11)&&near(centre.camera().pitch,0)&&distance_to(centre.camera(),centre_pivot)>=.099f);
 centre.drag(0,-1000);assert(near(centre.camera().pitch,-half_pi)&&centre.camera().y>=11);
 a=centre.camera();centre.drag(nan,1);centre.drag(1,nan);centre.wheel(nan);
 assert(same_camera(a,centre.camera()));
 rejected=false;try{centre.set_mode("BadCentre");}catch(...){rejected=true;}
 assert(rejected&&centre.mode()==CameraMode::CenterOrbit&&same_camera(a,centre.camera()));
 centre.set_mode("CenterOrbit");assert(centre.mode()==CameraMode::CenterOrbit);
 // Top framing centres the surface and fits its full length at the highest point.
 centre.set_top_road_view(centre_low,centre_high);const auto centre_top=centre.camera();
 assert(near(centre_top.x,4)&&near(centre_top.pitch,-half_pi)&&near(centre_top.yaw,-half_pi));
 const float centre_span=2*(centre_top.y-centre_high[1])*std::tan(viewer_vertical_fov_radians*.5f);
 assert(near(centre_span*3,centre_high[2]-centre_low[2]));
 centre.drag(.1f,.1f);assert(centre.camera().pitch<-80*half_pi/90); // No old Orbit 70-degree snap.
 centre.drag(0,1000);assert(near(centre.camera().pitch,0)&&near(centre.camera().y,11));
 centred=pivot_view(centre.camera(),centre_pivot);assert(near(centred[0],0)&&near(centred[1],0));
 // Refreshing surface bounds preserves the current pose; resetting restores
 // the saved top view, without accidentally choosing an accessory's centre.
 const float wider_centre_low[]{0,10,-100},wider_centre_high[]{8,10.2f,100};
 a=centre.camera();centre.set_model_bounds(wider_centre_low,wider_centre_high,3,false,true);
 assert(same_camera(a,centre.camera()));
 centre.set_camera(centre_top);assert(same_camera(centre_top,centre.camera()));
 centre.wheel(1);assert(near(centre.camera().yaw,-half_pi));
 // An elevated model centre remains its pivot: the one-metre terrain floor
 // only raises low centres, never lowers a host-supplied model's centre.
 const float high_centre_low[]{2,20,-2},high_centre_high[]{6,24,2};
 centre.set_model_bounds(high_centre_low,high_centre_high,3,false,false);
 centre.set_camera({4,32,-10,0,-half_pi*.5f});centre.drag(0,1000);
 assert(near(centre.camera().pitch,0)&&near(centre.camera().y,22));
 // Road-only zoom limits use the current viewport, not accessory bounds or a
 // fixed distance. Check the visible result independently through projection.
 const float capped_low[]{-6.4f,10,-100},capped_high[]{6.4f,10.2f,100};
 const SceneVector capped_pivot{0,11,0};
 const float tan_half_fov=std::tan(viewer_vertical_fov_radians*.5f);
 // Extra track should run out of frame on both sides, while the two
 // approaching locomotives remain in the opening view after a resize.
 CameraController paired;
 paired.set_mode("CenterOrbit");
 const float end=44.f+rail_class_tail_extension_meters;
 for(float aspect:{3.f,4.5f}){
   paired.set_rail_class_view({{-6.f,9.f,-end},{6.f,19.f,end}},aspect);
   for(float side:{-1.f,1.f}){
     const auto train=pivot_view(paired.camera(),{-2.5f*side,12.f,42.f*side});
     assert(train[2]>0 && std::abs(train[0])<train[2]*tan_half_fov*aspect && std::abs(train[1])<train[2]*tan_half_fov);
     const auto tail=pivot_view(paired.camera(),{0,10.f,end*side});
     assert(std::abs(tail[0])>tail[2]*tan_half_fov*aspect);
   }
 }
 const auto assert_fitted=[&](const CameraState& camera,float aspect){
   float furthest_edge=0;
   for(int i=0;i<8;++i){
     const SceneVector corner{i&1?capped_high[0]:capped_low[0],i&2?capped_high[1]:capped_low[1],i&4?capped_high[2]:capped_low[2]};
     const auto p=pivot_view(camera,corner);assert(p[2]>0);
     const float horizontal=std::abs(p[0])/(p[2]*tan_half_fov*aspect);
     const float vertical=std::abs(p[1])/(p[2]*tan_half_fov);
     assert(horizontal<=1.0001f&&vertical<=1.0001f);
     furthest_edge=std::max(furthest_edge,std::max(horizontal,vertical));
   }
   assert(near(furthest_edge,1));
 };
 CameraController capped;capped.set_ground_query([](float,float){return 10.f;});
 capped.set_mode("CenterOrbit");capped.set_model_bounds(capped_low,capped_high,4,false,true,true);
 capped.set_camera({0,31,0,-half_pi,-half_pi});capped.wheel(-100);
 a=capped.camera();assert_fitted(a,4);
 assert(near(a.y,capped_high[1]+100/(4*tan_half_fov)));
 for(int i=0;i<20;++i)capped.wheel(-1);
 assert(same_camera(a,capped.camera())); // No drift past the stop.
 capped.wheel(1);assert(distance_to(capped.camera(),capped_pivot)<distance_to(a,capped_pivot));
 capped.wheel(-100);assert(same_camera(a,capped.camera()));
 // A wider viewport tightens the cap immediately; a narrower one allows
 // further zooming out without moving an already-valid current camera.
 capped.set_aspect_ratio(8);assert_fitted(capped.camera(),8);
 assert(near(capped.camera().y,capped_high[1]+100/(8*tan_half_fov)));
 a=capped.camera();capped.set_aspect_ratio(2);assert(same_camera(a,capped.camera()));
 capped.wheel(-100);assert_fitted(capped.camera(),2);
 assert(near(capped.camera().y,capped_high[1]+100/(2*tan_half_fov)));
 capped.set_aspect_ratio(4);
 // Explicit top/reset positions are limited by forward translation, keeping
 // the established five-metre framing offset and the requested orientation.
 capped.set_camera({5,1000,0,-half_pi,-half_pi});assert_fitted(capped.camera(),4);
 assert(near(capped.camera().x,5)&&near(capped.camera().z,0)&&near(capped.camera().yaw,-half_pi)&&near(capped.camera().pitch,-half_pi));
 // End-on level and oblique views include perspective depth, rather than
 // treating the road's projected width as an orthographic rectangle.
 for(const auto orientation:{std::array<float,2>{0,0},std::array<float,2>{.6f,-.4f},std::array<float,2>{-half_pi,-.2f}}){
   const float yaw=orientation[0],pitch=orientation[1];
   capped.set_camera({-20*std::sin(yaw)*std::cos(pitch),11-20*std::sin(pitch),-20*std::cos(yaw)*std::cos(pitch),yaw,pitch});
   capped.wheel(-100);a=capped.camera();assert_fitted(a,4);
   assert(near(a.pitch,pitch)&&near(a.yaw,yaw)&&a.y>=11);
   if(pitch==0)assert(near(a.y,11));
 }
 // Rotating a top view by a quarter turn must not zoom in to the road width.
 // At the next zoom-out stop, its long axis instead reaches top and bottom.
 capped.set_camera({0,31,0,-half_pi,-half_pi});capped.wheel(-100);a=capped.camera();
 const float before_rotation_radius=distance_to(a,capped_pivot);
 capped.drag(half_pi/.005f,0);
 assert(near(distance_to(capped.camera(),capped_pivot),before_rotation_radius)&&near(capped.camera().pitch,-half_pi));
 capped.wheel(-100);assert_fitted(capped.camera(),4);
 assert(near(capped.camera().y,capped_high[1]+100/tan_half_fov));
 // Invalid viewport dimensions reject without changing either pose or limit.
 a=capped.camera();
 for(const float bad_aspect:{0.f,-1.f,nan,std::numeric_limits<float>::infinity()}){
   rejected=false;try{capped.set_aspect_ratio(bad_aspect);}catch(...){rejected=true;}
   assert(rejected&&same_camera(a,capped.camera()));
 }
 capped.wheel(-1);assert(same_camera(a,capped.camera()));
 // Returning from the vertical-fit view leaves the farther radius intact.
 // Outward input stops there; inward input approaches normally, without a snap.
 capped.drag(-half_pi/.005f,0);a=capped.camera();
 capped.wheel(-1);assert(same_camera(a,capped.camera()));
 const float beyond_limit_radius=distance_to(a,capped_pivot);
 capped.wheel(1);assert(near(distance_to(capped.camera(),capped_pivot),beyond_limit_radius*.85f));
 // The road flag does not constrain the other modes, and ordinary model
 // viewers using CenterOrbit retain their previous zoom behaviour.
 for(const auto mode:{"Free","Off","Orbit","ZoomOnly","PointOrbit"}){
   CameraController other;other.set_mode(mode);other.set_ground_query([](float,float){return 10.f;});
   other.set_model_bounds(capped_low,capped_high,4,false,true,true);
   other.set_camera({0,1010,0,-half_pi,-half_pi});a=other.camera();
   other.set_aspect_ratio(8);assert(same_camera(a,other.camera()));
 }
 CameraController model_only;model_only.set_mode("CenterOrbit");model_only.set_ground_query([](float,float){return 10.f;});
 model_only.set_model_bounds(capped_low,capped_high,4,false,true);
 model_only.set_camera({0,31,0,-half_pi,-half_pi});model_only.wheel(-20);
 assert(model_only.camera().y>400);
 capped.clear_model();capped.set_camera({0,1000,0,-half_pi,-half_pi});assert(near(capped.camera().y,1000));
 capped.set_model_bounds(capped_low,capped_high,4,false,true);capped.set_camera({0,1000,0,-half_pi,-half_pi});
 assert(near(capped.camera().y,1000));

 const ModelBounds guideway_bounds{{-2,0,-100},{2,12,100}};
 const GuidewayVisibilityLimit guideway_limit{{0,10,-100},{0,10,100},185};
 CameraController guideway;
 guideway.set_mode("CenterOrbit");
 const auto assert_guideway_clip=[&](float aspect){
   const auto pose=guideway.camera();
   const double sin_yaw=std::sin(pose.yaw),cos_yaw=std::cos(pose.yaw);
   const double sin_pitch=std::sin(pose.pitch),cos_pitch=std::cos(pose.pitch);
   int visible_samples=0;
   constexpr int samples=20000;
   for(int sample=0;sample<samples;++sample){
     const double z=-100+200*(sample+.5)/samples-pose.z;
     const double y=10-pose.y,x=-pose.x;
     const double along_yaw=x*sin_yaw+z*cos_yaw;
     const double depth=along_yaw*cos_pitch+y*sin_pitch;
     if(depth<1)continue;
     const double ndc_x=(x*cos_yaw-z*sin_yaw)/(depth*tan_half_fov*aspect);
     const double ndc_y=(y*cos_pitch-along_yaw*sin_pitch)/(depth*tan_half_fov);
     if(std::abs(ndc_x)<=1&&std::abs(ndc_y)<=1)++visible_samples;
   }
   assert(visible_samples<=18501);
 };
 for(float aspect:{.25f,1.f,4.f}){
   guideway.set_bridge_asset_view(guideway_bounds,aspect,false,guideway_limit);
   assert_guideway_clip(aspect);
   guideway.wheel(-100);
   assert_guideway_clip(aspect);
   guideway.drag(220,-190);
   assert_guideway_clip(aspect);
   guideway.set_camera({0,1000,0,-half_pi,-half_pi});
   const float top_depth=guideway.camera().y-10;
   assert(std::abs(2*top_depth*tan_half_fov*aspect-185)<.01f);
   guideway.wheel(1);
   // The guideway view pivots 4.1 m below the beam.
   assert(std::abs(guideway.camera().y-5.9f-(top_depth+4.1f)*.85f)<.01f);
   guideway.set_aspect_ratio(8);
   assert_guideway_clip(8);
 }
 guideway.set_mode("Ground");
 guideway.set_mode("CenterOrbit");
 guideway.set_camera({0,1000,0,0,-half_pi});
 assert(std::abs(2*(guideway.camera().y-10)*tan_half_fov-185)<.01f);
 guideway.set_camera({0,1000,0,-half_pi,-half_pi});
 guideway.wheel(4);
 guideway.update(0,1,.1f,2000);
 assert(guideway.camera().z>50);
 assert_guideway_clip(8);
 guideway.update(0,-1,.1f,2000);
 assert(guideway.camera().z<-50);
 assert_guideway_clip(8);
 guideway.clear_scene_zoom_limits();
 guideway.set_camera({0,1000,0,0,-half_pi});
 assert(near(guideway.camera().y,1000));
 std::cout<<"Camera policy checks passed\n";
}
