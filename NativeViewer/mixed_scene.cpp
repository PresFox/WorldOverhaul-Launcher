#include "mixed_scene.h"
#include "scene_plazas.h"
#include "preview_orientation.h"
#include "rail_preview.h"
#include "scene_building.h"
#include "scene_crossing.h"
#include "scene_crossing_groups.h"
#include "scene_crossing_surface.h"
#include "scene_curve.h"
#include "scene_geometry_budget.h"
#include "scene_routes.h"
#include "scene_heightmap.h"
#include <algorithm>
#include <map>
#include <stdexcept>

namespace native_viewer {
namespace {
namespace fs=std::filesystem;
using orientation::radians;
struct Transform {
    ScenePlacement at;
    float c=std::cos(at.yaw*radians),s=std::sin(at.yaw*radians);
    void rotate(float& x,float& z) const {
        const float initial=x;
        x=c*x+s*z; z=c*z-s*initial;
    }
    void place(float& x,float& z) const {
        rotate(x,z); x+=at.x; z+=at.z;
    }
};

// Stops and turn cues use travelled distance. Preserve their horizontal
// station when the new path gains length on a grade.
void drape_route(PreviewRoute& route,const TerrainScene& scene) {
    if(route.points.empty())return;
    std::vector<double> flat{0},graded{0};
    auto previous=route.points.front();
    const auto distance=[](const auto& a,const auto& b){return std::hypot(a[0]-b[0],a[1]-b[1],a[2]-b[2]);};
    for(std::size_t i=0;i<route.points.size();++i) {
        auto& p=route.points[i];
        if(i)flat.push_back(flat.back()+distance(p,previous));
        previous=p;
        p[1]+=scene.scene_ground(p[0],p[2])-preview_ground_elevation;
        if(i)graded.push_back(graded.back()+distance(p,route.points[i-1]));
    }
    const auto remap=[&](double d) {
        const auto i=std::size_t(std::upper_bound(flat.begin(),flat.end(),d)-flat.begin());
        if(!i)return 0.;
        if(i==flat.size())return graded.back();
        return std::lerp(graded[i-1],graded[i],(d-flat[i-1])/(flat[i]-flat[i-1]));
    };
    for(auto& stop:route.stops)stop.distance=remap(stop.distance);
    for(auto& turn:route.turns){turn.start=remap(turn.start);turn.end=remap(turn.end);}
}

// The local road and rail builders share a +Z course and terrain datum.
// Transform the whole result, including tangent frames and driving paths,
// before the ordinary preview publisher adds terrain elevation once.
void append(RoadPreviewData& out,RoadPreviewData part,ScenePlacement placement,const std::string& id,
            const TerrainScene& scene,float deck_offset=0) {
    const Transform t{placement};
    const auto prefix=id+":";
    const bool relief=bool(scene.scene_heightmap());
    const auto offset=[&](float x,float z){return scene.scene_ground(x,z)-preview_ground_elevation;};
    for(auto& layer:part.layers) {
        layer.id=prefix+layer.id;
        for(auto& v:layer.vertices) {
            t.place(v.x,v.z);
            t.rotate(v.normal_x,v.normal_z);
            t.rotate(v.tangent_x,v.tangent_z);
            if(relief&&!part.bridge_scene) {
                v.y+=offset(v.x,v.z);
                // Transform tangents by the local slope and normals by its inverse transpose.
                const float dx=offset(v.x+.5f,v.z)-offset(v.x-.5f,v.z);
                const float dz=offset(v.x,v.z+.5f)-offset(v.x,v.z-.5f);
                v.normal_x-=dx*v.normal_y;
                v.normal_z-=dz*v.normal_y;
                v.tangent_y+=dx*v.tangent_x+dz*v.tangent_z;
                const auto normalize=[](float& x,float& y,float& z){
                    const float n=std::hypot(x,y,z);
                    if(n>.00001f){x/=n;y/=n;z/=n;}
                };
                normalize(v.normal_x,v.normal_y,v.normal_z);
                normalize(v.tangent_x,v.tangent_y,v.tangent_z);
            }else v.y+=deck_offset;
        }
        out.layers.push_back(std::move(layer));
    }
    for(auto& a:part.accessories) {
        const bool mast=part.rail_scene&&a.id.starts_with("rail_mast_");
        const bool pillar=part.bridge_scene&&(a.id.starts_with("rail_structure_pillar_")||a.id.starts_with("monorail_tower_"));
        a.id=prefix+a.id;
        t.place(a.x,a.z);
        if(relief&&a.support_height>0) {
            const float ground=offset(a.x,a.z);
            const float ratio=(a.support_height+deck_offset-ground)/a.support_height;
            if(ratio<=0)throw std::invalid_argument(id+" has a buried support. Raise the guideway or move the pillar.");
            a.axis_scale[1]*=ratio;
            a.y=ground+a.y*ratio;
        }else a.y+=part.bridge_scene?deck_offset:offset(a.x,a.z);
        if(a.roll_degrees==0)a.yaw_degrees+=placement.yaw;
        else {
            auto angles=orientation::world_rotation(SceneVector{a.pitch_degrees,a.yaw_degrees,a.roll_degrees},placement.yaw*radians);
            a.pitch_degrees=angles.x;a.yaw_degrees=angles.y;a.roll_degrees=angles.z;
        }
        // A shared end support is drawn once. On bends, the two end chords
        // differ slightly in yaw even when the tangents agree at the join.
        if((mast||pillar)&&std::ranges::any_of(out.accessories,[&](const RoadPreviewAccessory& other) {
            return std::abs(a.x-other.x)<.001f&&std::abs(a.z-other.z)<.001f&&std::abs(a.y-other.y)<.001f&&
                a.mesh_path==other.mesh_path&&a.material_path==other.material_path&&
                (pillar||(std::abs(std::remainder(a.yaw_degrees-other.yaw_degrees,360.f))<.01f&&
                          other.id.find(":rail_mast_")!=std::string::npos));
        }))continue;
        out.accessories.push_back(std::move(a));
    }
    for(auto& tree:part.trees) {
        tree.id=prefix+tree.id;
        t.place(tree.x,tree.z);
        // The forest publisher samples terrain at the transformed anchor.
        out.trees.push_back(std::move(tree));
    }
    for(auto& l:part.lights) {
        t.place(l.x,l.z);
        if(l.pole) {
            auto& [x,z]=*l.pole;
            t.place(x,z);
            l.y+=offset(x,z);
            l.ground_height+=offset(l.x,l.z);
        }else l.y+=part.bridge_scene?deck_offset:offset(l.x,l.z);
        t.rotate(l.signal_forward[0],l.signal_forward[2]);
        t.place(l.ground_position[0],l.ground_position[2]);
        t.rotate(l.ground_forward[0],l.ground_forward[2]);
        out.lights.push_back(std::move(l));
    }
    for(auto& route:part.motion_routes) {
        route.id=prefix+route.id;
        for(auto& p:route.points)t.place(p[0],p[2]);
        if(part.bridge_scene)for(auto& p:route.points)p[1]+=deck_offset;
        else if(relief)drape_route(route,scene);
        out.motion_routes.push_back(std::move(route));
    }
    for(auto& diagnostic:part.diagnostics)out.diagnostics.push_back(prefix+" "+diagnostic);
}

double station_distance(const PreviewRoute& route,float station,float arc_length=0,float road_turn=0) {
    double distance{};
    // On a bend Z is no longer a station. Rail samples divide the authored
    // length uniformly. Map the station to the matching chord, in travel order.
    double target{};
    if(arc_length>0 && !road_turn) {
        const bool reverse=route.points.front()[2]>route.points.back()[2];
        target=(.5+(reverse?-station:station)/double(arc_length))*(route.points.size()-1);
    }
    for(std::size_t i=1;i<route.points.size();++i) {
        const auto& a=route.points[i-1];const auto& b=route.points[i];
        double length=std::hypot(b[0]-a[0],b[1]-a[1],b[2]-a[2]);
        if(road_turn) {
            // Surface fitting inserts extra points at each approach, so the
            // road route is no longer uniformly sampled along the arc.
            const double k=road_turn*radians/arc_length;
            const auto along=[&](const auto& p){return std::atan2(k*p[2],1-k*p[0])/k;};
            const auto da=along(a),db=along(b);
            if(da!=db&&station>=std::min(da,db)&&station<=std::max(da,db))
                return distance+length*(station-da)/(db-da);
            distance+=length;
            continue;
        }
        if(arc_length>0) {
            if(target<=i)return distance+length*(target-(i-1));
            distance+=length;
            continue;
        }
        if(a[2]!=b[2]&&station>=std::min(a[2],b[2])&&station<=std::max(a[2],b[2]))
            return distance+length*(station-a[2])/(b[2]-a[2]);
        distance+=length;
    }
    return -1;
}

// Use the same clear approach for a closed barrier and for all roadside
// objects, whether the crossing is currently open or closed.
RoadRailOpening rail_opening(const SceneCrossing& crossing,const SceneFile& file,float track_width) {
    const auto& track=*std::ranges::find(file.segments,crossing.railway,&SceneSegment::id);
    const float angle=(track.at.yaw+track.curve*crossing.rail_station/track.length-crossing.at.yaw)*radians;
    const float projection=std::abs(std::sin(angle));
    return {crossing.road_station,(track_width*.5f+crossing_stop_clearance)/projection,
            std::abs(std::cos(angle))/projection};
}

void controls(RoadPreviewData& part,const SceneSegment& segment,const SceneFile& file,
              const std::map<std::string,RoadPreviewData>& pieces,const std::vector<CrossingGroup>& sites) {
    const bool rail=segment.kind==SceneSegmentKind::Railway;
    if(rail&&part.motion_routes.size()==1) {
        auto reverse=part.motion_routes.front();
        reverse.id+="_reverse";
        std::ranges::reverse(reverse.points);
        part.motion_routes.push_back(std::move(reverse));
    }
    for(auto& route:part.motion_routes) {
        route.railway=rail;
        if(route.points.size()<2)continue;
        if(rail) {
            bool reverse=route.points.front()[2]>route.points.back()[2];
            for(const auto& signal:file.signals)if(signal.railway==segment.id&&signal.red&&signal.reverse==reverse) {
                auto d=station_distance(route,signal.station,segment.curve!=0?segment.length:0);
                if(d>=0)route.stops.push_back({signal.id,std::max(0.,d-2.)});
            }
        }else for(const auto& site:sites)if(site.closed) {
            // The first track encountered depends on travel direction. Stop
            // once before the shared barrier, never between adjacent tracks.
            std::optional<double> stop;
            for(const auto index:site.pairs) {
                const auto& crossing=file.crossings[index];
                if(crossing.road!=segment.id)continue;
                const auto d=station_distance(route,crossing.road_station,segment.curve?segment.length:0,segment.curve);
                if(d<0)continue;
                const auto setback=rail_opening(crossing,file,pieces.at(crossing.railway).width).setback(part.width);
                const auto distance=std::max(0.,d-setback);
                if(!stop||distance<*stop)stop=distance;
            }
            if(stop)route.stops.push_back({site.id,*stop});
        }
    }
}
} // namespace

MixedScene prepare_mixed_scene(SceneFile file,const fs::path& game,const fs::path& content,const TerrainScene& scene) {
    MixedScene result;
    result.file=std::move(file);
    const auto& plan=result.file;
    const auto runtime=content.empty()?game/"WorldOverhaul":content;
    const auto cfg=runtime/"config/infrastructure",vfx=runtime/"vfx/infrastructure",media=game/"media_soviet";
    std::map<std::string,RoadPreviewData> pieces;
    std::map<std::wstring,ScenePreviewAssets> assets;
    SceneGeometryBudget budget;
    // Resolve track widths before placing road objects, regardless of XML order.
    // The final scene, routes and IDs still follow the authored order.
    for(bool rail_first:{true,false})for(const auto& segment:plan.segments)try {
        if((segment.kind==SceneSegmentKind::Railway)!=rail_first)continue;
        auto& piece=pieces[segment.id];
        auto& era_assets=assets[segment.era];
        if(segment.kind==SceneSegmentKind::Railway) {
            std::vector<SceneRailSignal> signals;
            for(const auto& light:plan.signals)if(light.railway==segment.id)
                signals.push_back({light.id,light.station,light.red,light.reverse});
            const SceneRailOptions options{signals,segment.curve,segment.chain_start,segment.first_length,
                                           segment.no_pillars,segment.pillar_stations,&era_assets,
                                           segment.end_height-segment.height};
            piece=prepare_rail_preview(cfg,segment.definition,vfx,media,segment.era,segment.length,{},
                                       segment.height?"bridge":"ground",segment.height,
                                       TerrainPreset::Flat,&options);
        }else{
            const auto kind=segment.kind==SceneSegmentKind::Tee?RoadPreviewScene::Tee:
                            segment.kind==SceneSegmentKind::Cross?RoadPreviewScene::Cross:
                            segment.curve!=0?RoadPreviewScene::Curve:RoadPreviewScene::Straight;
            RoadPreviewSceneOptions options{kind,segment.traffic_lights,segment.green,segment.curve,
                                            &era_assets,segment.roadside_objects};
            for(const auto& crossing:plan.crossings)if(crossing.road==segment.id)
                options.rail_openings.push_back(rail_opening(crossing,plan,pieces.at(crossing.railway).width));
            piece=prepare_road_preview(cfg,segment.definition,vfx,media,segment.era,segment.length,{},false,{},std::move(options));
            if(segment.kind==SceneSegmentKind::Footpath && !piece.footpath_scene)
                throw std::invalid_argument("A footpath needs a definition from config/infrastructure/footpaths.");
        }
        for(const auto& item:piece.accessories)budget.add_model(item.shader_profile,item.guideway_slice);
        for(const auto& layer:piece.layers)budget.add_indices(layer.indices.size());
    }catch(const std::exception& e){throw std::runtime_error(segment.id+": "+e.what());}
    for(const auto& crossing:plan.crossings)try {
        auto& road=pieces.at(crossing.road);
        auto& rail=pieces.at(crossing.railway);
        const auto& street=*std::ranges::find(plan.segments,crossing.road,&SceneSegment::id);
        const auto& track=*std::ranges::find(plan.segments,crossing.railway,&SceneSegment::id);
        const float angle=track.at.yaw+track.curve*crossing.rail_station/track.length-crossing.at.yaw;
        fit_crossing_surface(road,crossing.road_station,rail,crossing.rail_station,street.curve,track.curve,angle);
    }catch(const std::exception& e){throw std::runtime_error(crossing.id+": "+e.what());}
    const auto sites=crossing_groups(plan,pieces);
    result.file.crossing_sites=sites.size();
    for(const auto& crossing:sites)try {
        append(result.network,prepare_scene_crossing(game,crossing.set,crossing.road_width,crossing.rail_width,crossing.closed,content),
               crossing.at,crossing.id,scene);
    }catch(const std::exception& e){throw std::runtime_error(crossing.id+": "+e.what());}
    for(const auto& s:plan.segments) {
        auto& part=pieces.at(s.id);
        prepare_scene_routes(part,s);
        controls(part,s,plan,pieces,sites);
    }
    for(const auto& s:plan.segments) {
        float shift=0;
        if(s.height&&scene.scene_heightmap()) {
            // Both ends of every chained span share the first piece's
            // terrain datum. The rail planner already applied the slope.
            const auto* anchor=&s;
            while(!anchor->after.empty())
                anchor=&*std::ranges::find(plan.segments,anchor->after,&SceneSegment::id);
            shift=scene.scene_ground(anchor->at.x,anchor->at.z)-preview_ground_elevation;
        }
        append(result.network,std::move(pieces.at(s.id)),s.at,s.id,scene,shift);
    }
    append_scene_plazas(result.network,plan,runtime,scene);
    for(const auto& b:plan.buildings)try {
        const Transform transform{b.at};
        const float base=scene.scene_ground(b.at.x,b.at.z)+b.elevation;
        std::vector<SceneBuildingLight> lights;
        for(auto& instance:read_scene_building(game,b.config,b.id,&lights)) {
            instance.building_id=b.id;
            instance.fixture_era=b.era;
            transform.place(instance.position.x,instance.position.z);
            instance.position.y+=base;
            instance.rotation.y+=b.at.yaw*radians;
            result.buildings.push_back(std::move(instance));
        }
        // LIGHT and LIGHT_RGB are native camera-facing light points. They
        // share the building origin, even across a sloping foundation.
        for(std::size_t i=0;i<lights.size();++i) {
            const auto& light=lights[i];
            BillboardState glow;
            glow.id=b.id+":light_"+std::to_string(i);
            glow.style=BillboardStyle::LampGlow;
            glow.lamp_source=light.colored?LampSource::BuildingRGB:LampSource::Building;
            glow.position={light.x,base+light.y,light.z};
            transform.place(glow.position.x,glow.position.z);
            glow.width=glow.height=2*light.radius;
            glow.color={light.red,light.green,light.blue,1};
            glow.pickable=false;
            result.building_lights.push_back(std::move(glow));
        }
    }catch(const std::exception& e){throw std::runtime_error(b.id+": "+e.what());}
    return result;
}

updater::Json scene_summary(const SceneFile& file,const TerrainScene& scene) {
    using updater::Json;
    auto result=Json::Object();
    const auto path=file.file.u8string();
    result.set("file",Json::String({path.begin(),path.end()}));
    result.set("size",Json::Number(scene.terrain_extent()));
    if(const auto map=scene.scene_heightmap()) {
        const auto path=file.heightmap.u8string();
        result.set("heightmap",Json::String({path.begin(),path.end()}));
        result.set("heightmapWidth",Json::Integer(map->width()));
        result.set("heightmapHeight",Json::Integer(map->height()));
        result.set("minHeight",Json::Number(map->min_height()));
        result.set("maxHeight",Json::Number(map->max_height()));
    }
    result.set("season",Json::String(scene_season_name(scene.season())));
    result.set("timeOfDay",Json::Number(scene.time_of_day()));
    auto count=[&](auto kind){return std::ranges::count(file.segments,kind,&SceneSegment::kind);};
    result.set("roads",Json::Integer(count(SceneSegmentKind::Road)));
    result.set("footpaths",Json::Integer(count(SceneSegmentKind::Footpath)));
    result.set("railways",Json::Integer(count(SceneSegmentKind::Railway)));
    result.set("raisedRailways",Json::Integer(std::ranges::count_if(file.segments,[](const auto& s){return s.height>0;})));
    result.set("junctions",Json::Integer(count(SceneSegmentKind::Tee)+count(SceneSegmentKind::Cross)));
    result.set("crossings",Json::Integer(file.crossing_sites));
    result.set("crossingPairs",Json::Integer(file.crossings.size()));
    result.set("signals",Json::Integer(file.signals.size()));
    result.set("buildings",Json::Integer(file.buildings.size()));
    result.set("lights",Json::Integer(file.lights.size()));
    result.set("plazas",Json::Integer(file.plazas.size()));
    result.set("vehicles",Json::Integer(file.vehicles.size()));
    result.set("citizens",Json::Integer(file.citizens.size()));
    unsigned trees=0,patches=0;
    for(const auto& v:file.vegetation) {
        if(v.kind==SceneVegetation::Kind::Grass)++patches;
        else trees+=v.count;
    }
    result.set("trees",Json::Integer(trees));
    result.set("grassPatches",Json::Integer(patches));
    auto cameras=Json::Array();
    for(const auto& camera:file.cameras)cameras.push(Json::String(camera.id));
    result.set("cameras",std::move(cameras));
    return result;
}
}
