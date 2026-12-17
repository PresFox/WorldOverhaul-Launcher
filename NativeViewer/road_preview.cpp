// Use the launcher-owned compiled content reader shared with save validation.
#include "road_preview.h"
#include "scene_curve.h"
#include "citizen_preview.h"
#include "vehicle_preview.h"
#include "road_user_placement.h"
#include "road_crossing_preview.h"
#include "road_junction_topology.h"
#include "road_junction_controls.h"
#include "router/network/graph_only_content.h"
#include "router/network/managed_preview_geometry.h"
#include "rendering/road_markings.h"
#include "registry/offline_content.h"
#include "registry/assets/streetlight_orientation.h"
#include "builder/roads/road_geometry_probe.h"
#include "builder/core/builder_constants.h"
#include <algorithm>
#include <array>
#include <cmath>
#include <cstdint>
#include <cstring>
#include <fstream>
#include <limits>
#include <map>
#include <mutex>
#include <optional>
#include <set>
#include <sstream>
#include <stdexcept>
#include <vector>

namespace native_viewer {
namespace {
namespace reg = wo_infrastructure::registry;
namespace probe = wo_infrastructure::builder::geometry_probe;
namespace constants = wo_infrastructure::builder::builder_core::constants;
RoadPreviewVertex preview_vertex(const wo_infrastructure::rendering::c3d_geometry::NativeInfrastructureVertex& v) {
    return {v.position[0],v.position[1],v.position[2],v.surface[0],v.surface[1],
        v.tangent[0],v.tangent[2],v.normal[0],v.normal[1],v.normal[2],v.tangent[1],v.surface[2]};
}
struct SurroundingDefinitions {
    const wchar_t* t_road;
    const wchar_t* x_road;
    const wchar_t* footpath;
};
// Preview context only. These paths are relative to the selected installation's
// config/infrastructure directory; the edited road never stores this selection.
constexpr SurroundingDefinitions mid_surroundings{
    L"roads/native/road_brick/road_brick.ini",
    L"roads/native/road_brickside/road_brickside.ini",
    L"footpaths/native/pedestrianway_brick_lamps/pedestrianway_brick_lamps.ini"};
constexpr std::array<SurroundingDefinitions,4> surroundings_by_era{
    mid_surroundings, // Default
    SurroundingDefinitions{ // Old
        L"roads/custom/road_corduroy/road_corduroy.ini",
        L"roads/native/road_gravel/road_gravel.ini",
        L"footpaths/native/pedestrianway/pedestrianway.ini"},
    mid_surroundings, // Mid
    SurroundingDefinitions{ // Late
        L"roads/native/highway_3lanes/road_asphalt.ini",
        L"roads/native/road_asphaltside/road_asphaltside.ini",
        L"footpaths/native/pedestrianway_aphalt_lamps/pedestrianway_aphalt_lamps.ini"}
};
bool crossing_preview_enabled(const std::vector<reg::Directive>& directives,const reg::RoadDefinitionData& road) {
    // Match the editor's road-wide switch. Sidewalk traversal is inherent, so
    // it cannot override an explicit opt-out on a travel lane or divider.
    // Read presence from the already validated directives: registry lowering
    // deliberately fills missing lane crossing policy with supported access.
    std::size_t lane_index=0;bool declared=false,allows=false,traffic=false;
    for(const auto& directive:directives) {
        if(directive.token==L"CROSSING") {
            declared=true;
            allows=std::any_of(directive.arguments.begin(),directive.arguments.end(),[](const auto& value){return value==L"PEDESTRIANS"||value==L"ALL";});
        } else if(directive.token==L"LANE_ADD" && lane_index<road.layout.lanes.size()) {
            const auto& lane=road.layout.lanes[lane_index++];
            const auto supports=[&](const wchar_t* value){return std::find(lane.supports.begin(),lane.supports.end(),value)!=lane.supports.end();};
            if(!supports(L"PEDESTRIANS")&&declared&&!allows)return false;
            traffic|=!reg::IsDividerLaneKind(lane.kind)&&(supports(L"ROAD_VEHICLES")||supports(L"VEHICLES")||
                supports(L"SERVICE_VEHICLES")||supports(L"EMERGENCY_VEHICLES")||supports(L"TRAMS")||supports(L"TROLLEYBUSES")||lane.supportsTrams||lane.supportsTrolleybuses);
            declared=false;allows=false;
        }
    }
    return traffic;
}
struct Descriptors {
    std::uintptr_t next{0x10000};
    std::map<void*,reg::LoadedAsset> assets;
    std::map<void*,std::array<std::filesystem::path,3>> seasonal_materials;
    static std::optional<reg::MeshLocalBounds> read_native_mesh_bounds(const std::filesystem::path& path) {
        std::ifstream file(path,std::ios::binary);
        if(!file)return std::nullopt;
        file.seekg(0,std::ios::end);
        const auto file_size=file.tellg();
        if(file_size<20 || file_size>64*1024*1024)return std::nullopt;
        std::vector<unsigned char> bytes(static_cast<std::size_t>(file_size));
        file.seekg(0,std::ios::beg);
        file.read(reinterpret_cast<char*>(bytes.data()),static_cast<std::streamsize>(bytes.size()));
        if(file.gcount()!=static_cast<std::streamsize>(bytes.size()))return std::nullopt;
        if(std::memcmp(bytes.data(),"B3DMH",5)!=0 && std::memcmp(bytes.data(),"fromObj",7)!=0)return std::nullopt;
        const auto require=[&](std::uint64_t at,std::uint64_t count){return at<=bytes.size() && count<=bytes.size()-at;};
        const auto u32=[&](std::uint64_t at){
            if(!require(at,4))throw std::runtime_error("truncated NMF integer");
            std::uint32_t value{};std::memcpy(&value,bytes.data()+at,4);return value;
        };
        const auto i32=[&](std::uint64_t at){return static_cast<std::int32_t>(u32(at));};
        const auto i16=[&](std::uint64_t at){
            if(!require(at,2))throw std::runtime_error("truncated NMF short");
            std::int16_t value{};std::memcpy(&value,bytes.data()+at,2);return value;
        };
        std::uint32_t material_count{},object_count{};
        try {
            material_count=u32(8);object_count=u32(12);
            std::uint64_t offset=20+static_cast<std::uint64_t>(material_count)*0x40;
            if(!require(20,static_cast<std::uint64_t>(material_count)*0x40))return std::nullopt;
            reg::MeshLocalBounds bounds{{std::numeric_limits<float>::infinity(),std::numeric_limits<float>::infinity(),std::numeric_limits<float>::infinity()},
                {-std::numeric_limits<float>::infinity(),-std::numeric_limits<float>::infinity(),-std::numeric_limits<float>::infinity()}};
            bool found_vertex=false;
            for(std::uint32_t record=0;record<object_count;++record) {
                if(!require(offset,0xE4+4))return std::nullopt;
                const auto type=i32(offset),length=i32(offset+4);
                if(type==1) { offset+=0xE4+0x40;continue; }
                if(type==2) { if(length<=0||!require(offset,static_cast<std::uint64_t>(length)))return std::nullopt;offset+=length;continue; }
                if(type!=0)return std::nullopt;
                const auto group_count=u32(offset+0xE4);
                std::uint64_t cursor=offset+0xE4+4;
                for(std::uint32_t group=0;group<group_count;++group) {
                    if(!require(cursor,0x1C))return std::nullopt;
                    const auto vertex_count=u32(cursor+4),raw_index_count=u32(cursor+8);
                    const auto index_count=raw_index_count-raw_index_count%3;
                    const auto subgroup_count=u32(cursor+12),extra_set_count=u32(cursor+16);
                    const auto flags=u32(cursor+20),extra_flags=u32(cursor+24);
                    cursor+=0x1C;
                    if(!require(cursor,static_cast<std::uint64_t>(index_count)*2))return std::nullopt;
                    cursor+=static_cast<std::uint64_t>(index_count)*2;
                    const auto position_bytes=static_cast<std::uint64_t>(vertex_count)*12;
                    if(!require(cursor,position_bytes))return std::nullopt;
                    for(std::uint32_t vertex=0;vertex<vertex_count;++vertex) {
                        float p[3]{};std::memcpy(p,bytes.data()+cursor+static_cast<std::uint64_t>(vertex)*12,sizeof(p));
                        if(!std::isfinite(p[0])||!std::isfinite(p[1])||!std::isfinite(p[2]))return std::nullopt;
                        bounds.minimum.x=std::min(bounds.minimum.x,p[0]);bounds.minimum.y=std::min(bounds.minimum.y,p[1]);bounds.minimum.z=std::min(bounds.minimum.z,p[2]);
                        bounds.maximum.x=std::max(bounds.maximum.x,p[0]);bounds.maximum.y=std::max(bounds.maximum.y,p[1]);bounds.maximum.z=std::max(bounds.maximum.z,p[2]);found_vertex=true;
                    }
                    cursor+=position_bytes;
                    const std::uint64_t stream_bytes=static_cast<std::uint64_t>(vertex_count)*
                        (((flags&0x00008)?12:0)+((flags&0x00010)?12:0)+((flags&0x00020)?12:0)+
                         ((flags&0x00100)?8:0)+((flags&0x00200)?8:0)+((flags&0x00400)?8:0)+
                         ((flags&0x00800)?8:0)+((flags&0x20000)?8:0)+((flags&0x10000)?4:0))+
                        static_cast<std::uint64_t>(index_count/3)*((flags&0x40000)?40:0);
                    if(!require(cursor,stream_bytes))return std::nullopt;cursor+=stream_bytes;
                    for(std::uint32_t set=0;set<extra_set_count;++set) {
                        const std::uint64_t extra_bytes=static_cast<std::uint64_t>(vertex_count)*(12+
                            ((extra_flags&0x00008)?12:0)+((extra_flags&0x00010)?16:0)+((extra_flags&0x00020)?12:0)+
                            ((extra_flags&0x00100)?8:0)+((extra_flags&0x00200)?8:0)+((extra_flags&0x00400)?8:0)+((extra_flags&0x00800)?8:0));
                        if(!require(cursor,extra_bytes))return std::nullopt;cursor+=extra_bytes;
                    }
                    for(std::uint32_t subgroup=0;subgroup<subgroup_count;++subgroup) {
                        if(!require(cursor,12))return std::nullopt;
                        const auto extra=i16(cursor+10);cursor+=12+(extra>0?static_cast<std::uint64_t>(extra)*2:0);
                        if(!require(cursor,0))return std::nullopt;
                    }
                }
                offset=cursor;
            }
            if(!found_vertex)return std::nullopt;
            return bounds;
        } catch(...) { return std::nullopt; }
    }
    static bool load(void* context,std::wstring_view,std::vector<reg::LoadedAsset>& assets,std::wstring& error) {
        auto& self=*static_cast<Descriptors*>(context);
        for(auto& asset:assets) if(asset.createNativeObject) {
            if(asset.kind==reg::AssetKind::Mesh && !asset.meshLocalBounds) {
                asset.meshLocalBounds=read_native_mesh_bounds(asset.absolutePath);
                if(asset.meshLocalBounds && asset.meshMirrorX) {
                    const float low=-asset.meshLocalBounds->maximum.x,high=-asset.meshLocalBounds->minimum.x;
                    asset.meshLocalBounds->minimum.x=low;asset.meshLocalBounds->maximum.x=high;
                }
            }
            asset.nativeObject=reinterpret_cast<void*>(++self.next);
            self.assets.emplace(asset.nativeObject,asset);
        }
        for(auto& asset:assets) if(asset.nativeObject && !asset.meshMaterialObjectRole.empty()) {
            for(const auto& sibling:assets) if(sibling.role==asset.meshMaterialObjectRole) {
                self.assets[asset.nativeObject].meshMaterialOverride=sibling.nativeObject; break;
            }
        }
        // Roles are scoped to this entry/era's load batch. The same role names
        // recur in unrelated catalogue entries, so never search the global map.
        for(const auto& asset:assets) if(asset.createNativeObject && asset.nativeObject &&
            std::any_of(asset.seasonalMaterialRoles.begin(),asset.seasonalMaterialRoles.end(),[](const auto& role){return !role.empty();})) {
            std::array<std::filesystem::path,3> variants;
            for(std::size_t i=0;i<variants.size();++i) {
                const reg::LoadedAsset* match=nullptr;
                for(const auto& sibling:assets) if(!asset.seasonalMaterialRoles[i].empty() &&
                    sibling.role==asset.seasonalMaterialRoles[i] && sibling.kind==reg::AssetKind::Material && sibling.nativeObject) {
                    if(match){error=L"Ambiguous seasonal material role: "+asset.seasonalMaterialRoles[i];return false;}
                    match=&sibling;
                }
                if(!match){error=L"Missing seasonal material role: "+asset.seasonalMaterialRoles[i];return false;}
                variants[i]=match->absolutePath;
            }
            self.seasonal_materials[asset.nativeObject]=std::move(variants);
        }
        for(const auto& asset:assets) if(!asset.textureMaterialOwnerRole.empty()) {
            for(const auto& owner:assets) if(owner.role==asset.textureMaterialOwnerRole && owner.nativeObject)
                self.assets[owner.nativeObject].textureRotationDegrees=asset.textureRotationDegrees;
        }
        return true;
    }
    const reg::LoadedAsset& find(void* handle) const {
        const auto i=assets.find(handle);
        if(i==assets.end()) throw std::runtime_error("Road resource descriptor unavailable.");
        return i->second;
    }
};
thread_local const constants::Table* active_constants{};
const constants::Table* table() noexcept { return active_constants; }
std::mutex preparation_mutex;

void append_light_points(RoadPreviewData& output, const RoadPreviewAccessory& instance,
                         const std::vector<reg::RepeatedObjectLightPoint>& points) {
    const float angle = instance.yaw_degrees * 3.14159265358979323846f / 180.f;
    const float c = std::cos(angle), s = std::sin(angle);
    for (const auto& light : points) {
        const float x = instance.mirror_x ? -light.offsetMeters.x : light.offsetMeters.x;
        output.lights.push_back({instance.x + c*x + s*light.offsetMeters.z,
            instance.y + light.offsetMeters.y, instance.z - s*x + c*light.offsetMeters.z,
            light.radiusMeters, light.strength, light.color.red, light.color.green, light.color.blue});
        output.lights.back().pole=std::array{instance.x,instance.z};
    }
}

std::string scene_road_prefix(std::uint64_t id) {
    return id==preview_main_road_id?"road_":id==preview_t_side_road_id?"road_side_t_":
        id==preview_cross_left_road_id?"road_side_cross_left_":"road_side_cross_right_";
}
std::string scene_junction_prefix(std::uint64_t id) {
    return id==preview_t_junction_id?"road_junction_t_":"road_junction_cross_";
}
std::optional<float> surface_height_at(const RoadPreviewLayer& layer,float x,float z) {
    std::optional<float> height;
    if(!layer.road_user_surface)return height;
    for(std::size_t i=0;i+2<layer.indices.size();i+=3) {
        const auto& a=layer.vertices[layer.indices[i]];const auto& b=layer.vertices[layer.indices[i+1]];
        const auto& c=layer.vertices[layer.indices[i+2]];
        const float denominator=(b.z-c.z)*(a.x-c.x)+(c.x-b.x)*(a.z-c.z);
        if(std::abs(denominator)<1e-6f)continue;
        const float u=((b.z-c.z)*(x-c.x)+(c.x-b.x)*(z-c.z))/denominator;
        const float v=((c.z-a.z)*(x-c.x)+(a.x-c.x)*(z-c.z))/denominator;
        if(u<-.0001f||v<-.0001f||u+v>1.0001f)continue;
        const float y=u*a.y+v*b.y+(1-u-v)*c.y;
        if(!height||y>*height)height=y;
    }
    return height;
}
void append_lane_motion_routes(RoadPreviewData& result,const reg::LaneDefinition& lane,
    std::uint32_t lane_index,std::uint64_t road_id,const std::vector<int>& directions) {
    struct Span {float start{},end{};};
    std::vector<const RoadPreviewLayer*> surfaces;
    std::vector<Span> spans;
    const auto prefix=scene_road_prefix(road_id)+"layer_";
    const float x=lane.centerOffsetMeters;
    const float half_length=result.length*.5f;
    for(const auto& layer:result.layers) {
        const bool own_lane=layer.motion_lane==lane_index&&layer.id.starts_with(prefix);
        const bool through_junction=road_id==preview_main_road_id&&layer.motion_junction_surface;
        if(!own_lane&&!through_junction)continue;
        surfaces.push_back(&layer);
        // Intersect the centerline with each published triangle. Point
        // sampling alone would bridge cuts shorter than the sample spacing.
        for(std::size_t i=0;i+2<layer.indices.size();i+=3) {
            std::array<const RoadPreviewVertex*,3> triangle;
            for(std::size_t j=0;j<3;++j)triangle[j]=&layer.vertices[layer.indices[i+j]];
            const auto& [a,b,c]=triangle;
            if(std::abs((b->z-c->z)*(a->x-c->x)+(c->x-b->x)*(a->z-c->z))<1e-6f)continue;
            float start=std::numeric_limits<float>::max(),end=-start;
            for(std::size_t j=0;j<3;++j) {
                const auto& from=*triangle[j];
                const auto& to=*triangle[(j+1)%3];
                if(from.x==x){start=std::min(start,from.z);end=std::max(end,from.z);}
                if(x<=std::min(from.x,to.x)||x>=std::max(from.x,to.x))continue;
                const float z=std::lerp(from.z,to.z,(x-from.x)/(to.x-from.x));
                start=std::min(start,z);end=std::max(end,z);
            }
            start=std::max(start,-half_length);
            end=std::min(end,half_length);
            if(start<end)spans.push_back({start,end});
        }
    }
    std::sort(spans.begin(),spans.end(),[](const auto& a,const auto& b){return a.start<b.start;});
    std::vector<Span> continuous;
    for(const auto& span:spans) {
        if(continuous.empty()||span.start>continuous.back().end+.0001f)continuous.push_back(span);
        else continuous.back().end=std::max(continuous.back().end,span.end);
    }
    const auto id=scene_road_prefix(road_id)+"lane_"+std::to_string(lane_index);
    std::size_t segment=0;
    for(const auto& span:continuous) {
        std::vector<std::array<float,3>> points;
        const auto count=static_cast<unsigned>(std::ceil(span.end-span.start));
        const auto append=[&] {
            if(points.size()<2){points.clear();return;}
            for(const auto sign:directions) {
                auto route_id=id+(sign>0?"_ab":"_ba");
                if(segment)route_id+="_segment_"+std::to_string(segment);
                result.motion_routes.push_back({std::move(route_id),points});
                if(sign<0)std::reverse(result.motion_routes.back().points.begin(),result.motion_routes.back().points.end());
            }
            ++segment;
            points.clear();
        };
        for(unsigned i=0;i<=count;++i) {
            const float z=std::lerp(span.start,span.end,static_cast<float>(i)/count);
            std::optional<float> y;
            for(const auto* surface:surfaces)
                if(const auto height=surface_height_at(*surface,x,z);height&&(!y||*height>*y))y=height;
            if(y)points.push_back({x,*y,z});
            else append();
        }
        append();
    }
}

std::vector<int> authored_lane_directions(const reg::LaneDefinition& lane) {
    // The registry can normalize the runtime direction of a wholly one-way road.
    auto authored=lane;authored.directionValue=reg::LaneDirection::None;
    switch(reg::LaneTravelDirection(authored)) {
    case reg::LaneDirection::AToB:return {1};
    case reg::LaneDirection::BToA:return {-1};
    case reg::LaneDirection::Both:return {1,-1};
    default:return {};
    }
}

// A continuous lane ribbon has one left/right vertex pair per sample. Use
// those pairs directly so the route agrees with both the surface and its
// inside/outside arc length. Junctions still need the cut-surface extractor.
void append_arc_lane(RoadPreviewData& result,std::uint32_t lane,const std::vector<int>& directions) {
    const auto it=std::ranges::find(result.layers,lane,&RoadPreviewLayer::motion_lane);
    if(it==result.layers.end())return;
    const auto& vertices=it->vertices;
    if(vertices.size()<4||vertices.size()%2)throw std::runtime_error("Incomplete road lane ribbon");
    for(int sign:directions) {
        PreviewRoute route;
        route.id="road_lane_"+std::to_string(lane)+(sign>0?"_ab":"_ba");
        route.points.reserve(vertices.size()/2);
        for(std::size_t i=0;i<vertices.size();i+=2) {
            const auto& a=vertices[i];const auto& b=vertices[i+1];
            route.points.push_back({(a.x+b.x)*.5f,(a.y+b.y)*.5f,(a.z+b.z)*.5f});
        }
        if(sign<0)std::ranges::reverse(route.points);
        result.motion_routes.push_back(std::move(route));
    }
}

void append_clean_motion_routes(RoadPreviewData& result,const reg::LinearInfrastructureLayout& layout,
    const RoadJunctionTopology* topology,bool curved) {
    const auto append=[&](RoadPreviewData& target,std::uint64_t road_id) {
        for(std::uint32_t lane_index=0;lane_index<layout.lanes.size();++lane_index) {
            const auto& lane=layout.lanes[lane_index];
            if(reg::IsDividerLaneKind(lane.kind)||lane.widthMeters<=0||
                !wo_infrastructure::traffic::graph_only::SupportsVehicleTraffic(lane))continue;
            const auto directions=authored_lane_directions(lane);
            if(curved)append_arc_lane(target,lane_index,directions);
            else if(!directions.empty())append_lane_motion_routes(target,lane,lane_index,road_id,directions);
        }
    };
    append(result,preview_main_road_id);
    if(!topology)return;
    for(const auto& piece:topology->pieces) {
        if(piece.id==preview_main_road_id)continue;
        const auto& a=piece.probe.samples.front();const auto& b=piece.probe.samples.back();
        // Clean branches always run in +X. Rotate into the route extractor's +Z frame.
        const float center_x=(a.x+b.x)*.5f;
        const auto prefix=scene_road_prefix(piece.id)+"layer_";
        RoadPreviewData branch;branch.length=b.x-a.x;
        for(const auto& layer:result.layers) {
            if(!layer.motion_lane||!layer.id.starts_with(prefix))continue;
            auto copy=layer;
            for(auto& vertex:copy.vertices) {
                const float along=vertex.x-center_x;
                vertex.x=a.z-vertex.z;
                vertex.z=along;
            }
            branch.layers.push_back(std::move(copy));
        }
        append(branch,piece.id);
        for(auto& route:branch.motion_routes) {
            for(auto& point:route.points) {
                const float x=center_x+point[2];
                point[2]=a.z-point[0];
                point[0]=x;
            }
            result.motion_routes.push_back(std::move(route));
        }
    }
}

void append_surface_edit_targets(RoadPreviewData& result,const reg::LinearInfrastructureLayout& layout,
    const probe::RoadGeometryProbeBatch& geometry,const RoadJunctionTopology* topology) {
    // Published layers retain their source slot IDs even when junction cuts
    // replace their triangles. Only the edited road's actual lane surfaces
    // qualify; a junction fill or branch beneath a cut must not create a target.
    const auto& begin=geometry.samples.front();const auto& end=geometry.samples.back();
    const float length=std::hypot(end.x-begin.x,end.z-begin.z);
    if(length<=0)return;
    const float tx=(end.x-begin.x)/length,tz=(end.z-begin.z)/length;
    for(std::size_t lane_index=0;lane_index<layout.lanes.size();++lane_index) {
        const auto& lane=layout.lanes[lane_index];
        if(lane.widthMeters<=0)continue;
        std::vector<const RoadPreviewLayer*> surfaces;
        const auto add_surface=[&](std::size_t source_slot) {
            const auto id=scene_road_prefix(preview_main_road_id)+"layer_"+std::to_string(source_slot);
            for(const auto& layer:result.layers)if(layer.id==id)surfaces.push_back(&layer);
        };
        if(topology) {
            const auto& sources=topology->pieces.front().content->renderLayers;
            for(std::size_t i=0;i<sources.size();++i) {
                const auto& source=sources[i].sourceGeometry;
                if(source&&source->kind==probe::RoadProbeLayerKind::LaneSurface&&source->sourceIndex==lane_index)
                    add_surface(i);
            }
        } else for(std::size_t i=0;i<geometry.layers.size();++i) {
            const auto& source=geometry.layers[i];
            if(source.kind==probe::RoadProbeLayerKind::LaneSurface&&source.sourceIndex==lane_index)add_surface(i);
        }
        for(std::uint32_t station=25;station<length;station+=25) {
            const float x=begin.x+tx*station+begin.normalX*lane.centerOffsetMeters;
            const float z=begin.z+tz*station+begin.normalZ*lane.centerOffsetMeters;
            std::optional<float> height;
            for(const auto* surface:surfaces)if(const auto y=surface_height_at(*surface,x,z);y&&(!height||*y>*height))height=y;
            if(!height)continue;
            result.edit_targets.push_back({"road_edit_surface_lane_"+std::to_string(lane_index)+"_station_"+std::to_string(station),
                "surface",static_cast<std::uint32_t>(lane_index),x,*height,z,std::min(.35f,lane.widthMeters*.4f),0,true});
        }
    }
}
const char* edit_kind_name(reg::RepeatedObjectEditKind kind) {
    switch(kind) {
    case reg::RepeatedObjectEditKind::Light:return "light";
    case reg::RepeatedObjectEditKind::Tree:return "tree";
    case reg::RepeatedObjectEditKind::Furniture:return "furniture";
    case reg::RepeatedObjectEditKind::Barrier:return "barrier";
    case reg::RepeatedObjectEditKind::Pole:return "pole";
    default:return nullptr;
    }
}
RoadJunctionMeshSource junction_mesh_source(const Descriptors& descriptors,void* mesh) {
    const auto& asset=descriptors.find(mesh);
    return {asset.absolutePath,asset.meshMirrorX};
}
void append_junction_controls(RoadPreviewData& result,const RoadJunctionControls& controls,
    const Descriptors& descriptors) {
    for(const auto& model:controls.models) {
        const auto& asset=descriptors.find(model.mesh);
        if(!asset.meshMaterialOverride)throw std::runtime_error("Junction control material descriptor unavailable.");
        RoadPreviewAccessory accessory;accessory.id=model.id;accessory.mesh_path=asset.absolutePath;
        accessory.material_path=descriptors.find(asset.meshMaterialOverride).absolutePath;accessory.mirror_x=asset.meshMirrorX;
        accessory.mesh_part=model.mesh_part;accessory.axis_scale={model.scale.x,model.scale.y,model.scale.z};
        accessory.x=model.position.x;accessory.y=model.position.y;accessory.z=model.position.z;
        accessory.pitch_degrees=model.rotation_degrees.x;accessory.yaw_degrees=model.rotation_degrees.y;accessory.roll_degrees=model.rotation_degrees.z;
        if(!model.focus_element.empty()) {
            auto& focus=result.junction_focus[model.focus_element];
            focus.model_ids.push_back(model.id);
            if(model.focus_face)focus.face_id=model.id;
        }
        result.accessories.push_back(std::move(accessory));
    }
    for(const auto& glow:controls.glows) {
        RoadPreviewLight light;light.x=glow.position.x;light.y=glow.position.y;light.z=glow.position.z;
        light.signal_texture=descriptors.find(glow.texture).absolutePath;light.signal_size=glow.size;light.signal_strength=glow.strength;
        light.signal_lens=glow.preview_lens;
        light.signal_forward={glow.forward.x,glow.forward.y,glow.forward.z};result.lights.push_back(std::move(light));
    }
}

void append_junction_preview(RoadPreviewData& result,const RoadJunctionTopology& topology,
    const std::shared_ptr<const reg::InfrastructureRegistry>& registry,const Descriptors& descriptors,
    bool catalogue_overview,RoadPreviewSceneOptions scene) {
    namespace so=wo_infrastructure::builder::segment_ownership;
    namespace cpu=wo_infrastructure::traffic::managed_network::preview_geometry;
    namespace paint=wo_infrastructure::rendering::road_markings;
    namespace gpu=wo_infrastructure::rendering::c3d_geometry;
    const auto sources=topology.snapshots();
    const auto network=std::make_shared<const so::ManagedJunctionNetwork>(topology.junctions);
    cpu::PreparedRenderContent prepared;cpu::RenderDiagnostics diagnostics;
    diagnostics.quarantine=false;diagnostics.transient=true;
    if(!cpu::PrepareRenderContent(sources,network,prepared,registry,{},nullptr,nullptr,nullptr,&diagnostics) ||
        !prepared.meshes || diagnostics.undrawn || diagnostics.skippedFills || diagnostics.skippedApproaches)
        throw std::runtime_error("Production junction geometry could not prepare the complete preview scene.");
    const auto append_native=[&](std::span<const gpu::NativeInfrastructureVertex> vertices,void* material,std::string id,
        bool ground=true,bool catalogue_marking=false,std::optional<std::uint32_t> lane={},bool junction_surface=false) {
        if(vertices.empty())return;
        const auto& asset=descriptors.find(material);
        RoadPreviewLayer layer;layer.id=std::move(id);layer.material_path=asset.absolutePath;layer.road_user_surface=ground;
        layer.catalogue_junction_marking=catalogue_marking;
        layer.motion_lane=lane;
        layer.motion_junction_surface=junction_surface;
        layer.shader_profile=ground?SurfaceShaderProfile::Road:SurfaceShaderProfile::Wire;
        layer.material_is_texture=asset.kind==reg::AssetKind::Texture;
        layer.texture_rotation_degrees=asset.textureRotationDegrees.value_or(0);layer.native_uv=true;
        for(const auto& v:vertices)layer.vertices.push_back(preview_vertex(v));
        for(std::uint32_t i=2;i<layer.vertices.size();++i) {
            std::uint32_t a=i-2,b=i-1;if(i&1u)std::swap(a,b);
            const auto& p=layer.vertices[a];const auto& q=layer.vertices[b];const auto& r=layer.vertices[i];
            const float ax=q.x-p.x,ay=q.y-p.y,az=q.z-p.z,bx=r.x-p.x,by=r.y-p.y,bz=r.z-p.z;
            const float x=ay*bz-az*by,y=az*bx-ax*bz,z=ax*by-ay*bx;
            if(x*x+y*y+z*z>1e-14f)layer.indices.insert(layer.indices.end(),{a,b,i});
        }
        if(!layer.indices.empty())result.layers.push_back(std::move(layer));
    };
    // Each source slot is either retained, replaced once, or wholly cut away.
    // The CPU seam keeps the same indexing used by the production uploader.
    const auto motion_lane=[](const so::ManagedRenderLayer& layer)->std::optional<std::uint32_t> {
        if(layer.kind==so::ManagedRenderLayerKind::LaneSurface&&layer.sourceLaneIndices.size()==1)
            return layer.sourceLaneIndices.front();
        return std::nullopt;
    };
    for(const auto& piece:topology.pieces) {
        const auto cut=std::find_if(prepared.meshes->roadCuts.begin(),prepared.meshes->roadCuts.end(),
            [&](const auto& value){return value.segmentId==piece.id;});
        for(std::size_t index=0;index<piece.content->renderLayers.size();++index) {
            if(cut!=prepared.meshes->roadCuts.end()&&!cut->layers.at(index).useOriginal)continue;
            std::vector<gpu::NativeInfrastructureVertex> vertices;
            const auto& layer=piece.content->renderLayers[index];
            if(!gpu::FlattenLayer(*layer.sourceGeometry,vertices))throw std::runtime_error("Road source triangle conversion failed.");
            append_native(vertices,layer.material,scene_road_prefix(piece.id)+"layer_"+std::to_string(index),
                layer.kind!=so::ManagedRenderLayerKind::Wire,false,motion_lane(layer));
        }
    }
    for(const auto& upload:prepared.uploads) {
        if(upload.roadIndex==cpu::PreparedRenderUpload::JunctionLayer) {
            const auto& layer=prepared.meshes->renderLayers.at(upload.layerIndex);
            // This ID band belongs to the central production junction fill.
            const bool junction_surface=layer.kind==so::ManagedRenderLayerKind::LaneSurface&&
                (layer.id&0xffffffffull)==(0x80000000ull|static_cast<std::uint64_t>(layer.kind));
            append_native(upload.vertices,layer.material,scene_junction_prefix(layer.junctionId)+"surface_"+std::to_string(upload.layerIndex),
                layer.kind!=so::ManagedRenderLayerKind::Wire,false,{},junction_surface);
        } else {
            const auto& road=prepared.meshes->roadCuts.at(upload.roadIndex);
            const auto& layer=road.source->renderLayers.at(upload.layerIndex);
            append_native(upload.vertices,layer.material,scene_road_prefix(road.segmentId)+"layer_"+std::to_string(upload.layerIndex),
                layer.kind!=so::ManagedRenderLayerKind::Wire,false,motion_lane(layer));
        }
    }
    paint::Materials materials;
    const wchar_t* arrow_names[]{L"",L"arrow_straight",L"arrow_left",L"arrow_straight_left",L"arrow_right",
        L"arrow_straight_right",L"arrow_left_right",L"arrow_straight_left_right"};
    for(unsigned i=1;i<8;++i)if(const auto* marking=registry->FindRoadMarking(arrow_names[i],0))materials.arrows[i]=marking->material;
    const auto catalogue=registry->CatalogueAssets();
    if(const auto* junction=catalogue?catalogue->Junctions():nullptr) {
        if(!catalogue_overview&&scene.scene==RoadPreviewScene::Editor)materials.crossing=junction->junctionMarkings.crossing;
        materials.stopLine=junction->junctionMarkings.stopLine;
    }
    if(const auto* marking=registry->FindRoadMarking(L"one_way_marker_30",90)){materials.oneWay=marking->material;materials.interval=float(marking->repeated);}
    materials.guidance.enabled=true;materials.guidance.laneEnd=materials.stopLine;
    if(const auto* marking=registry->FindRoadMarking(paint::MergeLeftMarking,0))materials.guidance.mergeLeft=marking->material;
    if(const auto* marking=registry->FindRoadMarking(paint::MergeRightMarking,0))materials.guidance.mergeRight=marking->material;
    std::vector<paint::Decal> decals;std::vector<paint::BuildFailure> failures;
    if(!paint::Build(sources,topology.junctions,materials,decals,nullptr,&failures))
        throw std::runtime_error("Production junction paint preparation failed.");
    if(scene.scene==RoadPreviewScene::Editor||scene.traffic_lights) {
        const auto controls=prepare_road_junction_controls(sources,topology.junctions,decals,*registry,[&](void* mesh){
            return junction_mesh_source(descriptors,mesh);},catalogue_overview,scene.green);
        if(!paint::SuppressRepeatedOverlaps(decals,controls.priority_markings))throw std::runtime_error("Junction yield paint clearance failed.");
        decals.insert(decals.end(),controls.priority_markings.begin(),controls.priority_markings.end());
        append_junction_controls(result,controls,descriptors);
    }
    for(std::size_t i=0;i<decals.size();++i) {
        const auto& decal=decals[i];
        const auto prefix=decal.junction?scene_junction_prefix(decal.junction):scene_road_prefix(decal.segment);
        const bool catalogue_marking=catalogue_overview&&(decal.kind==paint::Kind::StopLine||
            decal.kind==paint::Kind::Yield||decal.kind==paint::Kind::Crossing);
        append_native(decal.vertices,decal.material,prefix+"paint_"+std::to_string(i),true,catalogue_marking);
        if(decal.kind==paint::Kind::Crossing && !decal.vertices.empty()) {
            float min_x=1e6f,max_x=-1e6f,min_z=1e6f,max_z=-1e6f;
            for(const auto& v:decal.vertices) {
                min_x=std::min(min_x,v.position[0]);max_x=std::max(max_x,v.position[0]);
                min_z=std::min(min_z,v.position[2]);max_z=std::max(max_z,v.position[2]);
            }
            RoadPreviewData::CrossingPoint crossing;
            crossing.road=decal.segment;crossing.junction=decal.junction;crossing.lane=decal.lane;
            crossing.x=(min_x+max_x)*.5f;crossing.z=(min_z+max_z)*.5f;
            for(std::size_t vertex=2;vertex<decal.vertices.size();++vertex)
                for(const auto index:{vertex-2,vertex-1,vertex}) {
                    const auto& point=decal.vertices[index].position;
                    crossing.triangles.push_back({point[0],point[2]});
                }
            result.junction_crossings.push_back(std::move(crossing));
        }
        if(decal.kind==paint::Kind::Crossing && decal.segment==preview_main_road_id && !decal.vertices.empty()) {
            float low=1e6f,high=-1e6f;
            for(const auto& vertex:decal.vertices){low=std::min(low,vertex.position[2]);high=std::max(high,vertex.position[2]);}
            const float station=(low+high)*.5f;
            if(std::none_of(result.crossing_stations.begin(),result.crossing_stations.end(),
                [&](float other){return std::abs(station-other)<.1f;}))result.crossing_stations.push_back(station);
        }
    }
    std::sort(result.crossing_stations.begin(),result.crossing_stations.end());
    if(!failures.empty())result.diagnostics.push_back(std::to_string(failures.size())+" production road markings were omitted (lane policy, material or geometry).");
}

void append_catalogue_crossing(RoadPreviewData& result,const RoadJunctionTopology& topology,
    const reg::InfrastructureDefinition& definition,const reg::InfrastructureRegistry& registry,
    const Descriptors& descriptors) {
    const auto arm=std::find_if(topology.pieces.begin(),topology.pieces.end(),
        [](const auto& piece){return piece.id==preview_cross_left_road_id;});
    if(arm==topology.pieces.end())throw std::runtime_error("The junction catalogue fixture requires a left approach.");
    const auto catalogue=registry.CatalogueAssets();
    const auto& appearance=*catalogue->Junctions();
    if(!appearance.junctionMarkings.crossing&&!appearance.pedestrianCrossing)return;

    // The painter uses straight local Z stations. The left arm travels along
    // world +X, so local Z is world X and local X points towards world -Z.
    std::vector<probe::RoadProbeSample> samples;
    samples.reserve(arm->probe.samples.size());
    const float arm_z=arm->probe.samples.front().z;
    for(const auto& sample:arm->probe.samples)samples.push_back({0,sample.y,sample.x,1,0});
    probe::RoadGeometryProbeBatch local;
    if(!probe::BuildRoadGeometryProbeBatch(definition,samples,local))
        throw std::runtime_error("The junction catalogue crossing approach could not be prepared.");

    constexpr float distance_from_corner=13.f;
    const std::array<float,1> stations{-result.width*.5f-distance_from_corner};
    const auto& road=std::get<reg::RoadDefinitionData>(definition.domainData);
    std::vector<RoadPreviewLayer> layers;
    if(const auto material=appearance.junctionMarkings.crossing) {
        layers=build_crossing_preview(road,local,stations,descriptors.find(material).absolutePath,
            &result.junction_crossings);
        if(layers.empty())throw std::runtime_error("The junction catalogue fixture requires painted zebra geometry.");
    }
    const auto turn_into_arm=[](float& x,float& z) { const float local_x=x; x=z; z=-local_x; };
    const auto place_on_arm=[&](float& x,float& z) { turn_into_arm(x,z); z+=arm_z; };
    for(auto& footprint:result.junction_crossings) {
        footprint.road=arm->id;
        place_on_arm(footprint.x,footprint.z);
        for(auto& point:footprint.triangles)place_on_arm(point[0],point[1]);
    }
    float low=std::numeric_limits<float>::max(),high=-low;
    for(auto& layer:layers) {
        layer.id=scene_road_prefix(arm->id)+layer.id;
        layer.catalogue_junction_marking=true;
        for(auto& vertex:layer.vertices) {
            low=std::min(low,vertex.z);high=std::max(high,vertex.z);
            place_on_arm(vertex.x,vertex.z);
            turn_into_arm(vertex.normal_x,vertex.normal_z);
            turn_into_arm(vertex.tangent_x,vertex.tangent_z);
        }
        result.layers.push_back(std::move(layer));
    }

    if(const auto& crossing=appearance.pedestrianCrossing;crossing) {
        const float station=low<=high?(low+high)*.5f:stations.front();
        const float width=low<=high?high-low:result.crossing_width;
        auto controls=prepare_road_pedestrian_signals(*crossing,road,local,station,width,
            [&](void* mesh){return junction_mesh_source(descriptors,mesh);});
        for(auto& model:controls.models) {
            place_on_arm(model.position.x,model.position.z);
            model.rotation_degrees.y+=90.f;
        }
        for(auto& glow:controls.glows) {
            place_on_arm(glow.position.x,glow.position.z);
            turn_into_arm(glow.forward.x,glow.forward.z);
        }
        append_junction_controls(result,controls,descriptors);
    }
}

// These are editor aids, not registered road content or simulated traffic. Keep
// them in the existing surface/model-instance streams so normal native material,
// lighting, depth and scene ownership still apply.
void append_traffic_preview(RoadPreviewData& result,const reg::LinearInfrastructureLayout& layout,
    std::uint64_t road_id,const std::filesystem::path& media_root,
    const std::filesystem::path& runtime_root,const std::wstring& era,
    std::vector<RoadUserFootprint> occupied,const std::vector<RoadUserFootprint>& junction_interiors,
    std::optional<float> green_station=std::nullopt,bool footpath=false) {
    const auto ordinary_space_clear=[&](const RoadUserFootprint& box) {
        return road_user_space_clear(box,occupied)&&road_user_space_clear(box,junction_interiors);
    };
    const auto on_crossing=[&](float x,float z,std::size_t lane) {
        if(!result.junction_scene)return true;
        for(const auto& crossing:result.junction_crossings)if(crossing.road==road_id&&crossing.lane==lane&&
            crossing.junction!=preview_cross_junction_id) {
            for(std::size_t i=0;i+2<crossing.triangles.size();i+=3) {
                const auto& a=crossing.triangles[i];const auto& b=crossing.triangles[i+1];const auto& c=crossing.triangles[i+2];
                const float d=(b[1]-c[1])*(a[0]-c[0])+(c[0]-b[0])*(a[1]-c[1]);
                if(std::abs(d)<1e-6f)continue;
                const float u=((b[1]-c[1])*(x-c[0])+(c[0]-b[0])*(z-c[1]))/d;
                const float v=((c[1]-a[1])*(x-c[0])+(a[0]-c[0])*(z-c[1]))/d;
                if(u>=-.0001f&&v>=-.0001f&&u+v<=1.0001f)return true;
            }
        }
        return false;
    };
    // The X scene shows main-road green and branch red. Its paint remains,
    // but pedestrians wait off that paint and main-road vehicles do not stop.
    std::vector<float> stop_stations;
    for(float station:result.crossing_stations) {
        const bool green_crossing=green_station&&std::any_of(result.junction_crossings.begin(),result.junction_crossings.end(),[&](const auto& crossing) {
            return crossing.road==road_id&&crossing.junction==preview_cross_junction_id&&std::abs(crossing.z-station)<.1f;
        });
        if(!green_crossing)stop_stations.push_back(station);
    }
    auto vehicle_junction_interiors=junction_interiors;
    if(green_station)vehicle_junction_interiors.erase(std::remove_if(vehicle_junction_interiors.begin(),vehicle_junction_interiors.end(),[&](const auto& box) {
        return *green_station>=box.min_z&&*green_station<=box.max_z;
    }),vehicle_junction_interiors.end());
    std::vector<RoadUserFootprint> waiting_crossings;
    for(const auto& crossing:result.junction_crossings)if(crossing.junction==preview_cross_junction_id&&!crossing.triangles.empty()) {
        RoadUserFootprint box{1e6f,-1e6f,1e6f,-1e6f};
        for(const auto& point:crossing.triangles) {
            box.min_x=std::min(box.min_x,point[0]);box.max_x=std::max(box.max_x,point[0]);
            box.min_z=std::min(box.min_z,point[1]);box.max_z=std::max(box.max_z,point[1]);
        }
        waiting_crossings.push_back(box);
    }
    // Junction cuts/replacements reorder layers. Sample the actual published
    // ground triangles; a probe ordinal no longer identifies the same surface.
    const auto height_at=[&](float x,float z)->std::optional<float> {
        std::optional<float> height;
        for(const auto& layer:result.layers) {
            // Contact wires are also triangles in the native road stream, but
            // they are not a surface on which road users or arrows stand.
            if(const auto y=surface_height_at(layer,x,z);y&&(!height||*y>*height))height=y;
        }
        return height;
    };
    struct Example {std::filesystem::path mesh,material;bool mirror_x{};float scale{1};std::optional<reg::MeshLocalBounds> bounds;};
    std::map<std::filesystem::path,std::optional<reg::MeshLocalBounds>> mesh_bounds;
    const auto example=[&](const std::filesystem::path& mesh,const std::filesystem::path& material,bool mirror_x,float scale=1.f) {
        auto [entry,inserted]=mesh_bounds.try_emplace(mesh);
        if(inserted)entry->second=Descriptors::read_native_mesh_bounds(mesh);
        return Example{mesh,material,mirror_x,scale,entry->second};
    };
    VehiclePreviewCatalogue vehicles(media_root,runtime_root);
    CitizenPreviewCatalogue citizens(media_root,runtime_root);
    std::set<VehiclePreviewKind> missing_vehicle_kinds;
    for(std::size_t lane_index=0;lane_index<layout.lanes.size();++lane_index) {
        const auto& lane=layout.lanes[lane_index];
        if(reg::IsDividerLaneKind(lane.kind)||lane.widthMeters<=0)continue;
        const auto supports=[&](const wchar_t* name){return std::any_of(lane.supports.begin(),lane.supports.end(),[&](auto value){std::transform(value.begin(),value.end(),value.begin(),::towupper);return value==name;});};
        const bool pedestrians=supports(L"PEDESTRIANS");
        const bool cars=!footpath&&(supports(L"ROAD_VEHICLES")||supports(L"VEHICLES")||supports(L"SERVICE_VEHICLES")||supports(L"EMERGENCY_VEHICLES"));
        const bool trams=lane.supportsTrams||supports(L"TRAMS"),trolleys=lane.supportsTrolleybuses||supports(L"TROLLEYBUSES");
        const bool traffic=cars||trams||trolleys;
        if(!traffic&&!pedestrians)continue;
        auto directions=!traffic&&pedestrians?std::vector<int>{1,-1}:authored_lane_directions(lane);
        const std::string lane_id="lane_"+std::to_string(lane_index)+"_";
        if(!footpath&&traffic&&!directions.empty())
            append_lane_motion_routes(result,lane,static_cast<std::uint32_t>(lane_index),road_id,directions);
        if(!footpath)append_lane_direction_preview(result,lane,lane_index,media_root);
        if(traffic&&!directions.empty()) {
            std::vector<VehiclePreviewKind> kinds;
            if(trams)kinds.push_back(VehiclePreviewKind::Tram);
            if(trolleys)kinds.push_back(VehiclePreviewKind::Trolley);
            if(cars)kinds.push_back(VehiclePreviewKind::Truck);
            // Keep traffic density tied to physical road length. Crossing
            // examples take priority, but must not replace the distributed
            // traffic on a long road or crowd a short junction branch.
            const std::size_t regular_slots=std::max<std::size_t>(1,static_cast<std::size_t>(result.length/40.f));
            const std::size_t passing_slots=green_station?1:0;
            const std::size_t crossing_slots=stop_stations.size()*directions.size();
            const std::size_t vehicle_budget=std::max(regular_slots,directions.size());
            const std::size_t slots=passing_slots+crossing_slots+regular_slots;
            const float spacing=result.length/static_cast<float>(regular_slots);
            const float phase=(static_cast<float>((lane_index*13)%29)-14.f)*std::min(1.f,spacing/70.f);
            std::size_t placed_vehicles=0;
            std::size_t placed_transit=0;
            for(std::size_t slot=0;slot<slots&&placed_vehicles<vehicle_budget&&!kinds.empty();++slot) {
                const bool passing_slot=slot<passing_slots;
                const bool crossing_slot=!passing_slot&&slot<passing_slots+crossing_slots;
                const auto kind=kinds[slot%kinds.size()];
                // Two complete trams/trolleybuses per lane are enough to show
                // access and direction, including any crossing examples.
                if(kind!=VehiclePreviewKind::Truck&&placed_transit>=2)continue;
                const auto assembly=vehicles.select(kind,era,road_user_seed(lane_index,slot));
                if(!assembly||assembly->parts.empty()){missing_vehicle_kinds.insert(kind);continue;}
                std::vector<Example> parts;
                for(const auto& part:assembly->parts)parts.push_back(example(part.mesh_path,part.material_path,part.mirror_x,part.scale));
                if(std::any_of(parts.begin(),parts.end(),[](const auto& part){return !part.bounds;}))continue;
                std::vector<float> local_z;
                RoadUserFootprint box{1e6f,-1e6f,1e6f,-1e6f};
                float min_y=1e6f;
                for(std::size_t i=0;i<parts.size();++i) {
                    const auto& part=assembly->parts[i];const auto& bounds=*parts[i].bounds;
                    float z=part.z;
                    if(part.joint_offset)z+=*part.joint_offset+parts[0].bounds->minimum.z*parts[0].scale-bounds.maximum.z*part.scale;
                    local_z.push_back(z);
                    const float radians=part.yaw_degrees*3.14159265359f/180,cosine=std::cos(radians),sine=std::sin(radians);
                    for(float px:{bounds.minimum.x,bounds.maximum.x})for(float pz:{bounds.minimum.z,bounds.maximum.z}) {
                        const float mx=px*part.scale*(part.mirror_x?-1:1),mz=pz*part.scale;
                        const float x=part.x+cosine*mx+sine*mz,zz=z-sine*mx+cosine*mz;
                        box.min_x=std::min(box.min_x,x);box.max_x=std::max(box.max_x,x);
                        box.min_z=std::min(box.min_z,zz);box.max_z=std::max(box.max_z,zz);
                    }
                    min_y=std::min(min_y,part.y+bounds.minimum.y*part.scale);
                }
                const float half_x=(box.max_x-box.min_x)*.5f,half_z=(box.max_z-box.min_z)*.5f;
                const int sign=directions[(passing_slot?0:slot-passing_slots)%directions.size()];
                // Front of the COMPLETE assembly stops before the paint, in
                // either direction. This includes a horse and its joined cart.
                float station=passing_slot?*green_station:crossing_slot?stop_stations[(slot-passing_slots)/directions.size()]-
                    sign*(result.crossing_width*.5f+1.2f+half_z):
                    -result.length*.5f+(static_cast<float>(slot-passing_slots-crossing_slots)+.5f)*spacing+phase;
                if(half_x>lane.widthMeters*.5f-.02f||std::abs(station)+half_z>result.length*.5f)continue;
                auto footprint=road_user_box(lane.centerOffsetMeters,station,half_x,half_z);
                const auto traffic_space_clear=[&](const RoadUserFootprint& candidate) {
                    return road_user_space_clear(candidate,occupied)&&road_user_space_clear(candidate,vehicle_junction_interiors)&&
                        std::none_of(stop_stations.begin(),stop_stations.end(),[&](float crossing) {
                        return candidate.max_z>crossing-result.crossing_width*.5f-.8f&&
                            candidate.min_z<crossing+result.crossing_width*.5f+.8f;
                    });
                };
                // A lamp/prop near the stopping point must not erase the
                // crossing example when a nearby upstream gap is available.
                if(crossing_slot)for(int retry=0;retry<12&&!traffic_space_clear(footprint);++retry) {
                    station-=sign;
                    footprint=road_user_box(lane.centerOffsetMeters,station,half_x,half_z);
                }
                if(std::abs(station)+half_z>result.length*.5f)continue;
                if(!traffic_space_clear(footprint))continue;
                const auto elevation=height_at(lane.centerOffsetMeters,station);if(!elevation)continue;
                const float origin_x=lane.centerOffsetMeters-sign*(box.min_x+box.max_x)*.5f;
                const float origin_z=station-sign*(box.min_z+box.max_z)*.5f;
                const char* label=kind==VehiclePreviewKind::Truck?"truck":kind==VehiclePreviewKind::Tram?"tram":"trolley";
                for(std::size_t i=0;i<parts.size();++i) {
                    const auto& part=assembly->parts[i];
                    RoadPreviewAccessory instance;
                    instance.id="road_traffic_"+lane_id+label+"_"+std::to_string(slot)+"_"+std::to_string(i);
                    instance.mesh_path=part.mesh_path;instance.material_path=part.material_path;instance.mirror_x=part.mirror_x;
                    instance.scale=part.scale;instance.shader_profile=ModelShaderProfile::Vehicle;
                    instance.static_vehicle=true;
                    instance.x=origin_x+sign*part.x;instance.y=*elevation-min_y+part.y+.01f;
                    instance.z=origin_z+sign*local_z[i];instance.yaw_degrees=(sign>0?0.f:180.f)+part.yaw_degrees;
                    const float angle=instance.yaw_degrees*3.14159265358979323846f/180.f;
                    for(const auto& authored:part.lights) {
                        const float local_x=(instance.mirror_x?-authored.x:authored.x)*instance.scale;
                        const float local_z=authored.z*instance.scale;
                        RoadPreviewLight light;
                        light.static_vehicle=true;
                        light.x=instance.x+std::cos(angle)*local_x+std::sin(angle)*local_z;
                        light.y=instance.y+authored.y*instance.scale;
                        light.z=instance.z-std::sin(angle)*local_x+std::cos(angle)*local_z;
                        light.strength=1;light.red=255;light.green=authored.rear?32:244;light.blue=authored.rear?24:210;
                        light.ground_patch=!authored.rear;light.glow_size=.55f;
                        if(light.ground_patch){
                            // Infrastructure motorcycle_headlights and native
                            // 1406712B0/140405670: forward lamp + 7m, y=0.5,
                            // vehicle heading, uniform node scale 8.
                            const float patch_z=local_z+7.f*instance.scale;
                            light.ground_texture=media_root/"carlight_decal.dds";
                            light.ground_position={instance.x+std::cos(angle)*local_x+std::sin(angle)*patch_z,
                                instance.y+.5f*instance.scale,
                                instance.z-std::sin(angle)*local_x+std::cos(angle)*patch_z};
                            light.ground_forward={std::sin(angle),0,std::cos(angle)};
                            light.ground_size=8.f*instance.scale;
                        }
                        result.lights.push_back(std::move(light));
                    }
                    result.accessories.push_back(std::move(instance));
                }
                occupied.push_back(footprint);
                ++placed_vehicles;
                if(kind!=VehiclePreviewKind::Truck)++placed_transit;
            }
        }
    }
    // A few people cross transversely, independently of longitudinal pedestrian
    // access. Reserve them before the ordinary pavement crowd. These are static
    // editor examples, not simulated traffic or animated citizen routes.
    for(std::size_t crossing=0;crossing<result.crossing_stations.size();++crossing) {
        for(std::size_t lane_index=0;lane_index<layout.lanes.size();++lane_index) {
            const auto& lane=layout.lanes[lane_index];
            const auto supports=[&](const wchar_t* name){return std::find(lane.supports.begin(),lane.supports.end(),name)!=lane.supports.end();};
            const bool traffic=supports(L"ROAD_VEHICLES")||supports(L"VEHICLES")||supports(L"SERVICE_VEHICLES")||supports(L"EMERGENCY_VEHICLES")||
                lane.supportsTrams||lane.supportsTrolleybuses||supports(L"TRAMS")||supports(L"TROLLEYBUSES");
            if(!traffic||reg::IsDividerLaneKind(lane.kind))continue;
            const auto seed=road_user_seed(lane_index,800+crossing);
            std::array<Example,3> looks;
            bool valid=true;float half_x=.2f,half_z=.2f;
            for(int season=1;season<=3;++season) {
                const auto look=citizens.select(era,season,seed);
                if(!look||look->material_is_texture){valid=false;break;}
                looks[season-1]=example(look->mesh_path,look->material_path,false,look->scale);
                if(!looks[season-1].bounds){valid=false;break;}
                const auto& b=*looks[season-1].bounds;
                // Ninety degrees: the citizen's local width is along the road.
                half_x=std::max(half_x,(b.maximum.z-b.minimum.z)*.5f*look->scale);
                half_z=std::max(half_z,(b.maximum.x-b.minimum.x)*.5f*look->scale);
            }
            if(!valid||half_x>lane.widthMeters*.5f-.06f)continue;
            const int sign=(lane_index+crossing)%2?1:-1;
            const float z=result.crossing_stations[crossing];
            std::optional<float> placed;
            for(float shift:{0.f,.4f,-.4f,.8f,-.8f}) {
                const float x=lane.centerOffsetMeters+shift;
                if(std::abs(shift)+half_x>lane.widthMeters*.5f-.06f)continue;
                // The body/feet centre follows the exact clipped zebra. Arms
                // in a static bind pose can extend beyond a narrow stripe;
                // their full bounds still avoid actual props and vehicles.
                if(!on_crossing(x,z,lane_index))continue;
                if(road_user_space_clear(road_user_box(x,z,half_x,half_z),occupied)&&height_at(x,z)){placed=x;break;}
            }
            if(!placed)continue;
            const float x=*placed,elevation=*height_at(x,z);
            occupied.push_back(road_user_box(x,z,half_x,half_z));
            for(std::size_t season=0;season<looks.size();++season) {
                const auto& asset=looks[season];const auto& b=*asset.bounds;
                RoadPreviewAccessory instance;
                instance.id="road_traffic_lane_"+std::to_string(lane_index)+"_crossing_"+std::to_string(crossing)+"_citizen_0";
                instance.static_vehicle=true; // Clear stationary figures from crossings during playback.
                instance.mesh_path=asset.mesh;instance.material_path=asset.material;instance.scale=asset.scale;
                instance.x=x-sign*(b.minimum.z+b.maximum.z)*.5f*asset.scale;
                instance.y=elevation-b.minimum.y*asset.scale+.01f;
                instance.z=z+sign*(b.minimum.x+b.maximum.x)*.5f*asset.scale;
                instance.yaw_degrees=sign>0?90.f:270.f;
                result.seasonal_citizens[season].push_back(std::move(instance));
            }
        }
    }
    // All lane content and vehicles occupy ground first. Only then find space
    // for walkers, so later lanes cannot insert an obstacle over an earlier one.
    for(std::size_t lane_index=0;lane_index<layout.lanes.size();++lane_index) {
        const auto& lane=layout.lanes[lane_index];
        const auto supports=[&](const wchar_t* name){return std::any_of(lane.supports.begin(),lane.supports.end(),[&](auto value){std::transform(value.begin(),value.end(),value.begin(),::towupper);return value==name;});};
        if(reg::IsDividerLaneKind(lane.kind)||lane.widthMeters<=0||!supports(L"PEDESTRIANS"))continue;
        const bool traffic=!footpath&&(supports(L"ROAD_VEHICLES")||supports(L"VEHICLES")||supports(L"SERVICE_VEHICLES")||supports(L"EMERGENCY_VEHICLES")||lane.supportsTrams||lane.supportsTrolleybuses||supports(L"TRAMS")||supports(L"TROLLEYBUSES"));
        const auto count=static_cast<std::size_t>(std::clamp(result.length/10.f,1.f,100.f));
        for(std::size_t slot=0;slot<count;++slot) {
            const auto seed=road_user_seed(lane_index,slot);
            std::array<Example,3> looks;
            bool valid=true;float half_x=.2f,half_z=.2f;
            for(int season=1;season<=3;++season) {
                const auto look=citizens.select(era,season,seed);
                if(!look||look->material_is_texture){valid=false;break;}
                looks[season-1]=example(look->mesh_path,look->material_path,false,look->scale);
                if(!looks[season-1].bounds){valid=false;break;}
                const auto& b=*looks[season-1].bounds;
                half_x=std::max(half_x,(b.maximum.x-b.minimum.x)*.5f*look->scale);
                half_z=std::max(half_z,(b.maximum.z-b.minimum.z)*.5f*look->scale);
            }
            if(!valid||half_x>lane.widthMeters*.5f-.06f)continue;
            const int sign=(seed&1)?1:-1;
            const int edge=lane.centerOffsetMeters<-.001f?-1:lane.centerOffsetMeters>.001f?1:sign;
            const float available=lane.widthMeters*.5f-half_x-.06f;
            const float x=lane.centerOffsetMeters+(traffic?edge*available:road_user_jitter(seed>>8)*available*.65f);
            const float cell=result.length/count;
            const float pair_shift=slot%7==1?cell*.65f:0.f;
            const float station=-result.length*.5f+(slot+.5f)*cell+road_user_jitter(seed>>24)*cell*.32f-pair_shift;
            std::optional<float> placed;
            // Try nearby longitudinal gaps without moving shared-lane walkers
            // toward traffic. Crowded lanes deliberately show fewer people.
            for(float shift:{0.f,1.1f,-1.1f,2.2f,-2.2f,3.3f,-3.3f}) {
                const float z=station+shift;
                if(std::abs(z)+half_z>result.length*.5f-.1f)continue;
                const auto footprint=road_user_box(x,z,half_x,half_z);
                if(!ordinary_space_clear(footprint)||!road_user_space_clear(footprint,waiting_crossings))continue;
                if(!height_at(x,z))continue;
                placed=z;break;
            }
            if(!placed)continue;
            const float z=*placed,elevation=*height_at(x,z);
            occupied.push_back(road_user_box(x,z,half_x,half_z));
            for(std::size_t season=0;season<looks.size();++season) {
                const auto& asset=looks[season];const auto& b=*asset.bounds;
                RoadPreviewAccessory instance;instance.id="road_traffic_lane_"+std::to_string(lane_index)+"_citizen_"+std::to_string(slot);
                instance.static_vehicle=traffic;
                instance.mesh_path=asset.mesh;instance.material_path=asset.material;instance.scale=asset.scale;
                instance.x=x-sign*(b.minimum.x+b.maximum.x)*.5f*asset.scale;
                instance.y=elevation-b.minimum.y*asset.scale+.01f;
                instance.z=z-sign*(b.minimum.z+b.maximum.z)*.5f*asset.scale;
                instance.yaw_degrees=sign>0?0.f:180.f;
                result.seasonal_citizens[season].push_back(std::move(instance));
            }
        }
    }
    for(const auto kind:missing_vehicle_kinds) {
        const char* name=kind==VehiclePreviewKind::Truck?"truck":kind==VehiclePreviewKind::Tram?"tram":"trolleybus";
        result.diagnostics.push_back(std::string("No ")+name+" example is available for the configured "+std::string(era.begin(),era.end())+" era; omitted.");
    }
    for(const auto& diagnostic:vehicles.diagnostics())result.diagnostics.push_back(diagnostic);
    for(const auto& diagnostic:citizens.diagnostics())result.diagnostics.push_back(diagnostic);

}
}
void RoadPreviewLayer::set_probe_vertices(const probe::RoadProbeLayer& source) {
    native_uv = true;
    vertices.clear();
    vertices.reserve(source.vertices.size());
    for (const auto& v : source.vertices)
        vertices.push_back(preview_vertex(wo_infrastructure::rendering::c3d_geometry::RoadSurfaceVertex(v, source.longitudinalTexturePhase)));
}
void append_lane_direction_preview(RoadPreviewData& result,const reg::LaneDefinition& lane,
    std::size_t lane_index,const std::filesystem::path& media_root) {
    if(result.junction_scene||reg::IsDividerLaneKind(lane.kind)||lane.widthMeters<=0)return;
    const auto supports=[&](const wchar_t* name){return std::any_of(lane.supports.begin(),lane.supports.end(),[&](auto value){std::transform(value.begin(),value.end(),value.begin(),::towupper);return value==name;});};
    const bool traffic=supports(L"ROAD_VEHICLES")||supports(L"VEHICLES")||supports(L"SERVICE_VEHICLES")||
        supports(L"EMERGENCY_VEHICLES")||lane.supportsTrams||supports(L"TRAMS")||lane.supportsTrolleybuses||supports(L"TROLLEYBUSES");
    if(!traffic)return;
    auto authored=lane;authored.directionValue=reg::LaneDirection::None;
    const auto direction=reg::LaneTravelDirection(authored);
    std::vector<int> directions;
    if(direction==reg::LaneDirection::AToB)directions={1};
    else if(direction==reg::LaneDirection::BToA)directions={-1};
    else if(direction==reg::LaneDirection::Both)directions={1,-1};
    const auto white=media_root/"white.dds";
    if(directions.empty()||!std::filesystem::is_regular_file(white))return;
    const auto height_at=[&](float x,float z)->std::optional<float> {
        std::optional<float> height;
        for(const auto& layer:result.layers)
            if(const auto y=surface_height_at(layer,x,z);y&&(!height||*y>*height))height=y;
        return height;
    };
    RoadPreviewLayer arrows;arrows.id=(result.bridge_scene?"bridge_direction_lane_":"road_direction_lane_")+std::to_string(lane_index)+"_";
    arrows.material_path=white;arrows.material_is_texture=true;arrows.road_user_surface=false;
    arrows.shader_profile=result.bridge_scene?SurfaceShaderProfile::BridgeDeck:SurfaceShaderProfile::Road;
    const float arrow_width=std::min(1.0f,lane.widthMeters*.55f),arrow_length=std::min(3.6f,result.length*.08f);
    for(float station=-60;station<=60;station+=40)for(int sign:directions) {
        const float z=station+(directions.size()==2?sign*2.6f:0);
        if(std::abs(z)+arrow_length*.5f>=result.length*.5f)continue;
        if(std::any_of(result.crossing_stations.begin(),result.crossing_stations.end(),[&](float crossing){
            return std::abs(z-crossing)<(arrow_length+result.crossing_width)*.5f+.5f;
        }))continue;
        const float half=arrow_width*.5f,shaft=half*.36f,tail=-arrow_length*.5f,neck=arrow_length*.10f,tip=arrow_length*.5f;
        const auto front=height_at(lane.centerOffsetMeters,z+tip),back=height_at(lane.centerOffsetMeters,z+tail);
        if(!front||!back)continue;
        const float grade=(*front-*back)/arrow_length,inverse=1.f/std::sqrt(1+grade*grade);
        std::vector<RoadPreviewVertex> vertices;
        // The existing road aid, fitted vertex-by-vertex to the published bridge slope.
        for(const auto& p:std::array<std::array<float,2>,7>{{{-shaft,tail},{shaft,tail},{-shaft,neck},{shaft,neck},{-half,neck},{half,neck},{0,tip}}}) {
            const float x=lane.centerOffsetMeters+sign*p[0],along=z+sign*p[1];
            const auto elevation=height_at(x,along);if(!elevation)break;
            RoadPreviewVertex vertex{x,*elevation+.025f,along,.5f,.5f,1,0};
            vertex.normal_y=inverse;vertex.normal_z=-grade*inverse;vertices.push_back(vertex);
        }
        if(vertices.size()!=7)continue;
        const auto base=static_cast<std::uint32_t>(arrows.vertices.size());
        arrows.vertices.insert(arrows.vertices.end(),vertices.begin(),vertices.end());
        for(auto index:{0u,2u,1u,1u,2u,3u,4u,6u,5u})arrows.indices.push_back(base+index);
    }
    if(!arrows.indices.empty())result.layers.push_back(std::move(arrows));
}
RoadSheetFixture prepare_road_sheet_fixture(const std::filesystem::path& vfx_root,
    const std::filesystem::path& media_root, const std::wstring& era, float shoulder_offset, int length_meters,
    const RoadSheetOptions& options) {
    RoadSheetFixture fixture;
    if (!options.include_divider && !options.include_streetlights && !options.include_lines) return fixture;
    if (length_meters <= 0) throw std::invalid_argument("Sheet road length must be positive.");
    if (!std::isfinite(shoulder_offset) || shoulder_offset <= 0.f)
        throw std::invalid_argument("Sheet streetlights require a positive distance from the road centre.");
    const std::lock_guard lock(preparation_mutex);
    reg::RegistryBuildPaths paths;
    paths.vfxRoot = std::filesystem::absolute(vfx_root);
    paths.mediaRoot = std::filesystem::absolute(media_root);
    Descriptors descriptors;
    reg::RegistryNativeAssetLoader loader{};
    loader.context = &descriptors;
    loader.loadDefinition = &Descriptors::load;
    const auto catalogue = reg::BuildCatalogueAssetRegistry(paths, loader, 1, era);
    if (!catalogue.registry) throw std::runtime_error("Road sheet catalogue unavailable.");
    if (options.include_lines) {
        const auto runtime = paths.vfxRoot.parent_path().parent_path();
        paths.configRoot = runtime / L"config/infrastructure";
        paths.stateRoot = runtime / L"state";
        paths.cacheRoot = runtime / L"cache";
        const auto profiles = reg::BuildInfrastructureRegistry(paths, false, &loader, catalogue.registry);
        if (!profiles.registry) throw std::runtime_error("Road sheet line profiles unavailable.");
        const auto add = [&](std::wstring_view name, std::wstring_view style, int side) {
            for (const auto& record : catalogue.registry->Records()) {
                if (record.family != L"markings" || record.internalName != name) continue;
                const auto* line = profiles.registry->FindRoadLine(record.identifier);
                if (!line || line->style != style || !line->materials.normal) break;
                const auto& asset = descriptors.find(line->materials.normal);
                // Match the registry's one-line-width inset at each outside boundary.
                const bool use_catalogue = options.marker_material.empty();
                fixture.lines.push_back({use_catalogue ? asset.absolutePath : options.marker_material,
                    use_catalogue && asset.kind == reg::AssetKind::Texture, line->style, line->widthMeters,
                    line->stripeLengthMeters, line->gapLengthMeters, side * (shoulder_offset - line->widthMeters)});
                return;
            }
            throw std::runtime_error("Road sheet requires the " + reg::OfflineUtf8(std::wstring(name)) + " line profile.");
        };
        add(L"white_solid", L"SOLID", -1);
        add(L"white_dashed", L"DASHED", 0);
        add(L"white_solid", L"SOLID", 1);
    }
    if (options.include_divider) {
        const reg::CatalogueAssetRecord* asphalt = nullptr;
        for (const auto& candidate : catalogue.registry->Records()) {
            if (candidate.family != L"surfaces" || candidate.internalName != L"asphalt_lane") continue;
            if (asphalt) throw std::runtime_error("More than one surface has the internal name asphalt_lane.");
            asphalt = &candidate;
        }
        const auto* asphalt_era = asphalt ? asphalt->ResolveEra(era) : nullptr;
        if (!asphalt_era || !asphalt_era->surfaceNormal)
            throw std::runtime_error("Road sheet divider requires the asphalt_lane catalogue material.");
        fixture.divider_material = descriptors.find(asphalt_era->surfaceNormal).absolutePath;
    }
    if (!options.include_streetlights) return fixture;
    const auto* record = catalogue.registry->Find(L"lights", L"moscow_single_12");
    if (record && record->internalName != L"moscow_single") record = nullptr;
    if (!record) {
        // The numeric part of the identifier is catalogue-local. A separately
        // issued catalogue may retain the same lamp identity under another ID.
        for (const auto& candidate : catalogue.registry->Records()) {
            if (candidate.family != L"lights" || candidate.internalName != L"moscow_single") continue;
            if (record) throw std::runtime_error("More than one light has the internal name moscow_single.");
            record = &candidate;
        }
    }
    if (record && record->eraEnabled && record->selectedEra != era)
        throw std::runtime_error("Moscow single streetlight has no complete design for the requested era.");
    const auto* selected = record ? record->ResolveEra(era) : nullptr;
    if (!selected || selected->lamps.empty())
        throw std::runtime_error("Moscow single streetlight is unavailable for the requested catalogue era.");
    const auto mesh_role = selected->meshes.find(L"model");
    const auto material_role = selected->materials.find(L"model_MATERIAL");
    if (mesh_role == selected->meshes.end() || material_role == selected->materials.end())
        throw std::runtime_error("Moscow single streetlight is missing its model or material.");
    const auto& mesh = descriptors.find(mesh_role->second);
    const auto& material = descriptors.find(material_role->second);
    if (!mesh.meshLocalBounds)
        throw std::runtime_error("Moscow single streetlight requires readable mesh bounds for orientation.");

    constexpr int spacing_meters = 20;
    const int poles_per_side = std::max(1, length_meters / spacing_meters);
    const float first_station = -.5f * (poles_per_side - 1) * spacing_meters;
    fixture.streetlights.internal_name = record->identifier;
    for (bool left : {true, false}) {
        RoadPreviewAccessory pole;
        pole.shader_profile = ModelShaderProfile::Roadside;
        pole.mesh_path = mesh.absolutePath;
        pole.material_path = material.absolutePath;
        pole.mirror_x = mesh.meshMirrorX;
        pole.x = left ? -shoulder_offset : shoulder_offset;
        pole.y = selected->verticalOffsetMeters;
        pole.yaw_degrees = reg::StreetlightRotationCorrection(*mesh.meshLocalBounds, left).value_or(0.f);
        for (int i = 0; i < poles_per_side; ++i) {
            pole.id = (left ? "sheet-pole-left-" : "sheet-pole-right-") + std::to_string(i);
            pole.z = first_station + i * spacing_meters;
            append_light_points(fixture.streetlights, pole, selected->lamps);
            fixture.streetlights.accessories.push_back(pole);
        }
    }
    return fixture;
}

struct SceneRoadAssets {
    Descriptors descriptors;
    reg::CatalogueAssetBuildResult catalogue;
    reg::RegistryBuildResult profiles;
};

RoadPreviewData prepare_road_preview(const std::filesystem::path& config_root,
    const std::filesystem::path& definition_file,const std::filesystem::path& vfx_root,
    const std::filesystem::path& media_root,const std::wstring& era,float length,
    const std::filesystem::path& source_definition,bool junction_scene,const std::filesystem::path& staged_junction_catalogue,
    RoadPreviewSceneOptions scene) {
    if(era!=L"default" && era!=L"old" && era!=L"mid" && era!=L"late") throw std::runtime_error("Road era must be default, old, mid or late.");
    if(!std::isfinite(length)||length<1 || length>1000) throw std::runtime_error("Road length must be 1..1000 metres.");
    const std::lock_guard lock(preparation_mutex);
    reg::RegistryBuildPaths paths{std::filesystem::absolute(config_root),config_root.parent_path()/L"state",
        std::filesystem::absolute(vfx_root),std::filesystem::absolute(media_root),config_root.parent_path()/L"cache"};
    const bool catalogue_overview=!staged_junction_catalogue.empty();
    const bool clean=scene.scene!=RoadPreviewScene::Editor;
    if(clean&&catalogue_overview)throw std::invalid_argument("A clean road scene cannot stage a junction catalogue.");
    if(scene.green!="main"&&scene.green!="side"&&scene.green!="none")
        throw std::invalid_argument("Junction green phase must be main, side or none.");
    ScenePreviewAssets local;
    auto& snapshot=clean&&scene.assets?scene.assets->road:local.road;
    if(!snapshot)snapshot=std::make_shared<SceneRoadAssets>();
    auto& [descriptors,catalogue,profiles]=*snapshot;
    reg::RegistryNativeAssetLoader loader{}; loader.context=&descriptors; loader.loadDefinition=&Descriptors::load;
    if(!catalogue.registry)catalogue=reg::BuildCatalogueAssetRegistry(paths,loader,1,era,{},staged_junction_catalogue);
    if(!catalogue.registry) throw std::runtime_error("Road catalogue unavailable.");
    if(catalogue_overview&&!catalogue.registry->Junctions()) {
        const auto issue=std::find_if(catalogue.issues.begin(),catalogue.issues.end(),[&](const auto& entry) {
            return entry.file==staged_junction_catalogue&&entry.severity==reg::RegistryIssueSeverity::Error;
        });
        if(issue!=catalogue.issues.end()) {
            const auto utf8=std::filesystem::path(issue->message).u8string();
            throw std::runtime_error("The staged junction appearance could not be loaded. "+
                std::string(utf8.begin(),utf8.end()));
        }
        throw std::runtime_error("The staged junction appearance could not be loaded.");
    }
    // Profile-owned markings need the same descriptor handles as catalogue assets.
    // A null loader leaves their material pointers empty, suppressing paint and
    // making the production yield-sign builder reject its required teeth material.
    if(!profiles.registry)profiles=reg::BuildInfrastructureRegistry(paths,false,&loader,catalogue.registry);
    if(!profiles.registry) throw std::runtime_error("Road profiles unavailable.");
    auto definition=reg::ReadRoadPreviewDefinition(paths,definition_file,source_definition,
        *catalogue.registry,*profiles.registry,loader);
    const auto* road=std::get_if<reg::RoadDefinitionData>(&definition.domainData);
    const auto* footpath=std::get_if<reg::FootpathDefinitionData>(&definition.domainData);
    const auto& layout=road?road->layout:footpath->layout;
    // A pedestrian-only draft cannot host the reference road junctions. Recheck
    // on every preparation, including after removing the last vehicle lane.
    const bool supports_junction=road&&std::any_of(layout.lanes.begin(),layout.lanes.end(),[](const auto& lane) {
        const auto supports=[&](const wchar_t* value){return std::find(lane.supports.begin(),lane.supports.end(),value)!=lane.supports.end();};
        return !reg::IsDividerLaneKind(lane.kind)&&(supports(L"ROAD_VEHICLES")||supports(L"VEHICLES")||
            supports(L"SERVICE_VEHICLES")||supports(L"EMERGENCY_VEHICLES")||supports(L"TRAMS")||supports(L"TROLLEYBUSES")||
            lane.supportsTrams||lane.supportsTrolleybuses);
    });
    if(clean) {
        junction_scene=scene.scene==RoadPreviewScene::Tee||scene.scene==RoadPreviewScene::Cross;
        if(junction_scene&&!supports_junction)throw std::invalid_argument("A centered junction requires a road with a vehicle lane.");
    } else {
        junction_scene=junction_scene&&supports_junction;
    }
    const auto& surroundings=surroundings_by_era[era==L"old"?1:era==L"mid"?2:era==L"late"?3:0];
    std::optional<reg::InfrastructureDefinition> t_definition,cross_definition;
    if(junction_scene&&!clean) {
        if(!catalogue_overview)t_definition=reg::ReadRoadPreviewDefinition(paths,paths.configRoot/surroundings.t_road,{},
            *catalogue.registry,*profiles.registry,loader);
        if(!catalogue_overview)
            cross_definition=reg::ReadRoadPreviewDefinition(paths,paths.configRoot/surroundings.x_road,{},
                *catalogue.registry,*profiles.registry,loader);
    }
    auto values=constants::Defaults();
    for(std::size_t i=0;i<constants::KeyCount;++i) {
        auto key=static_cast<constants::Key>(i); auto name=constants::Name(key);
        if(auto value=profiles.registry->GetBuilderConstant(std::wstring(name.begin(),name.end()))) values.Set(key,*value);
    }
    active_constants=&values; constants::SetProvider(&table,nullptr);
    struct Reset { ~Reset(){ constants::SetProvider(nullptr,nullptr);active_constants=nullptr;} } reset;
    std::vector<probe::RoadProbeSample> samples;
    const bool curved=scene.scene==RoadPreviewScene::Curve;
    const auto segments=curved?scene_curve_intervals(length,scene.curve,1.f,layout.totalWidthMeters*.5f)
                              :static_cast<unsigned>(std::ceil(length/2.0f));
    for(unsigned i=0;i<=segments;++i) {
        const float station=-length/2+length*i/segments;
        if(!curved)samples.push_back({0,0,station,1,0});
        else {
            const auto frame=scene_curve_frame(length,scene.curve,i==segments?length*.5f:station);
            samples.push_back({frame.x,0,frame.z,std::cos(frame.yaw),-std::sin(frame.yaw)});
        }
    }
    probe::RoadGeometryProbeBatch batch;
    if(!probe::BuildRoadGeometryProbeBatch(definition,samples,batch)) throw std::runtime_error("Production road geometry builder rejected the definition.");
    std::optional<RoadJunctionTopology> topology;
    if(junction_scene) {
        topology=build_road_junction_topology(definition,(catalogue_overview||clean)?definition:*t_definition,
            (catalogue_overview||clean)?definition:*cross_definition,length,catalogue.registry->Generation(),catalogue_overview,scene.scene);
        batch=topology->pieces.front().probe;
    }
    RoadPreviewData result; result.internal_name=definition.internalName; result.length=length; result.width=batch.declaredWidthMeters;
    result.junction_scene=junction_scene;result.footpath_scene=footpath!=nullptr;
    result.crossing_width=static_cast<float>(values.Get(constants::Key::ROAD_MARKING_CROSSING_WIDTH).value());
    const auto append_surface = [&](const probe::RoadProbeLayer& source, std::string id) {
        const auto& asset=descriptors.find(source.material);
        RoadPreviewLayer layer; layer.id=std::move(id);
        if(source.kind==probe::RoadProbeLayerKind::LaneSurface)layer.motion_lane=source.sourceIndex;
        layer.road_user_surface=source.kind!=probe::RoadProbeLayerKind::LaneOverheadWire;
        layer.shader_profile=layer.road_user_surface?SurfaceShaderProfile::Road:SurfaceShaderProfile::Wire;
        layer.material_path=asset.absolutePath; layer.material_is_texture=asset.kind==reg::AssetKind::Texture;
        layer.texture_rotation_degrees=asset.textureRotationDegrees.value_or(0);
        layer.indices=source.indices;
        layer.set_probe_vertices(source);
        result.layers.push_back(std::move(layer));
    };
    if(topology)append_junction_preview(result,*topology,profiles.registry,descriptors,catalogue_overview,scene);
    else for(const auto& source:batch.layers) append_surface(source,"road_layer_"+std::to_string(result.layers.size()));
    if(catalogue_overview) {
        append_catalogue_crossing(result,*topology,definition,*profiles.registry,descriptors);
        return result;
    }
    if(clean) {
        if(road)append_clean_motion_routes(result,layout,topology?&*topology:nullptr,curved);
        if(!scene.roadside_objects)return result;
    }
    std::filesystem::path crossing_texture;
    if(const auto* junction=catalogue.registry->Junctions();junction&&junction->junctionMarkings.crossing)
        crossing_texture=descriptors.find(junction->junctionMarkings.crossing).absolutePath;
    std::vector<RoadUserFootprint> connection_passages;
    std::optional<reg::InfrastructureDefinition> footpath_definition;
    std::vector<probe::RoadGeometryProbeBatch> footpath_connections;
    bool central_crossing=false;
    const auto accepts_pedestrians=[](const reg::LaneDefinition& lane) {
        return std::find(lane.supports.begin(),lane.supports.end(),L"PEDESTRIANS")!=lane.supports.end();
    };
    // Each central path connects independently to its outer lane. Crossing
    // the road additionally requires both connections and crossing permission.
    const bool left_path=!clean&&junction_scene&&!layout.lanes.empty()&&accepts_pedestrians(layout.lanes.front());
    const bool right_path=!clean&&junction_scene&&!layout.lanes.empty()&&accepts_pedestrians(layout.lanes.back());
    if(left_path||right_path) {
        footpath_definition=reg::ReadFootpathPreviewDefinition(paths,paths.configRoot/surroundings.footpath,
            *catalogue.registry,*profiles.registry,loader);
        const auto& path=std::get<reg::FootpathDefinitionData>(footpath_definition->domainData);
        const float path_width=path.layout.totalWidthMeters;
        constexpr float path_length=35.f;
        if(!std::isfinite(path_width)||path_width<=0||path.layout.lanes.empty()||
            std::none_of(path.layout.lanes.begin(),path.layout.lanes.end(),accepts_pedestrians))
            throw std::runtime_error("Preview footpath requires a valid pedestrian layout.");
        const float lane_height=static_cast<float>(values.Get(constants::Key::ROAD_LANE_SURFACE_VERTICAL_OFFSET).value());
        for(int side:{-1,1}) {
            if(!(side<0?left_path:right_path))continue;
            const std::size_t lane_index=side<0?0:layout.lanes.size()-1;
            const auto donor=std::find_if(batch.layers.begin(),batch.layers.end(),[&](const auto& layer) {
                return layer.kind==probe::RoadProbeLayerKind::LaneSurface&&layer.sourceIndex==lane_index;
            });
            if(donor==batch.layers.end())throw std::runtime_error("Footpath connection requires an outer lane surface.");
            const float edge=donor->centerOffsetMeters+side*donor->widthMeters*.5f;
            const float y=donor->verticalOffsetMeters-lane_height;
            probe::RoadGeometryProbeBatch connection;
            if(!probe::BuildRoadGeometryProbeBatch(*footpath_definition,
                {{edge,y,0,0,-float(side)},{edge+side*path_length,y,0,0,-float(side)}},connection))
                throw std::runtime_error("Footpath builder rejected the central connection.");
            for(const auto& surface:connection.layers)
                append_surface(surface,"road_footpath_connection_"+std::to_string(side)+"_"+std::to_string(result.layers.size()));
            footpath_connections.push_back(std::move(connection));
            const float inner=donor->centerOffsetMeters-side*donor->widthMeters*.5f;
            const float outer=edge+side*path_length;
            connection_passages.push_back({std::min(inner,outer),std::max(inner,outer),-path_width*.5f-.3f,path_width*.5f+.3f});
        }
        if(left_path&&right_path&&crossing_preview_enabled(definition.directives,*road)) {
            central_crossing=true;
            const std::array<float,1> station{0.f};
            // This path has an authored width. Feed that width to the existing
            // crosswalk builder without changing the other junction crossings.
            if(!crossing_texture.empty()) {
                const auto crossing_width=values.Get(constants::Key::ROAD_MARKING_CROSSING_WIDTH).value();
                values.Set(constants::Key::ROAD_MARKING_CROSSING_WIDTH,path_width);
                auto crossing=build_crossing_preview(*road,batch,station,crossing_texture,&result.junction_crossings);
                values.Set(constants::Key::ROAD_MARKING_CROSSING_WIDTH,crossing_width);
                result.layers.insert(result.layers.end(),std::make_move_iterator(crossing.begin()),std::make_move_iterator(crossing.end()));
                result.crossing_stations.push_back(0.f);
                std::sort(result.crossing_stations.begin(),result.crossing_stations.end());
            }
            result.crossing_width=std::max(result.crossing_width,path_width);
            connection_passages.push_back({-result.width*.5f,result.width*.5f,-path_width*.5f-.3f,path_width*.5f+.3f});
            // Continue the same selected path across dividers, rather than
            // borrowing an unrelated adjacent road surface for this crossing.
            const float separation=static_cast<float>(values.Get(constants::Key::ROAD_MARKING_HEIGHT_OFFSET).value());
            for(const auto& divider:batch.layers) {
                if(divider.kind!=probe::RoadProbeLayerKind::LaneSurface||
                    !reg::IsDividerLaneKind(layout.lanes[divider.sourceIndex].kind))continue;
                const float left=divider.centerOffsetMeters-divider.widthMeters*.5f;
                const float right=divider.centerOffsetMeters+divider.widthMeters*.5f;
                const float y=divider.verticalOffsetMeters-lane_height+separation;
                probe::RoadGeometryProbeBatch passage;
                if(!probe::BuildRoadGeometryProbeBatch(*footpath_definition,{{left,y,0,0,-1},{right,y,0,0,-1}},passage))
                    throw std::runtime_error("Footpath builder rejected the central divider passage.");
                for(const auto& surface:passage.layers)
                    append_surface(surface,"road_divider_path_"+std::to_string(divider.sourceIndex)+"_"+std::to_string(result.layers.size()));
            }
        }
    }
    if(!clean&&road&&!junction_scene&&!crossing_texture.empty()&&crossing_preview_enabled(definition.directives,*road)) {
        result.crossing_width=static_cast<float>(values.Get(constants::Key::ROAD_MARKING_CROSSING_WIDTH).value());
        // One-third and two-thirds along a road whose origin is its midpoint.
        if(length/3.f>result.crossing_width+2.f) {
            result.crossing_stations={-length/6.f,length/6.f};
            auto crossings=build_crossing_preview(*road,batch,result.crossing_stations,crossing_texture);
            result.layers.insert(result.layers.end(),std::make_move_iterator(crossings.begin()),std::make_move_iterator(crossings.end()));
        }
    }
    std::vector<RoadUserFootprint> divider_passages=std::move(connection_passages);
    auto other_crossing_stations=result.crossing_stations;
    if(central_crossing)other_crossing_stations.erase(std::remove(other_crossing_stations.begin(),other_crossing_stations.end(),0.f),other_crossing_stations.end());
    if(road)for(const auto& passage:build_divider_passages(*road,batch,other_crossing_stations)) {
        append_surface(passage.surface,"road_divider_passage_"+std::to_string(passage.crossing_index)+
            "_lane_"+std::to_string(passage.surface.sourceIndex));
        const auto& bounds=passage.surface.bounds;
        divider_passages.push_back({bounds.minimumX,bounds.maximumX,bounds.minimumZ,bounds.maximumZ});
    }
    std::vector<RoadUserFootprint> occupied;
    for(const auto& control:result.accessories)occupied.push_back(road_user_box(control.x,control.z,.35f,.35f));
    const auto append_repeats=[&](const auto& road,const probe::RoadGeometryProbeBatch& geometry,const RoadJunctionPiece* piece,
        const std::vector<RoadUserFootprint>& passage_cuts,std::string prefix=std::string{},bool editable=false) {
        const auto& begin=geometry.samples.front();const auto& end=geometry.samples.back();
        const float chord_length=std::hypot(end.x-begin.x,end.z-begin.z);
        const float piece_length=curved?length:chord_length;
        const float tx=(end.x-begin.x)/chord_length,tz=(end.z-begin.z)/chord_length;
        const float road_yaw=std::atan2(tx,tz)*180.f/3.14159265359f;
        if(prefix.empty())prefix=piece?scene_road_prefix(piece->id):std::string("road_");
        std::vector<wo_infrastructure::builder::segment_ownership::ManagedRoadCut> object_cuts;
        if(piece&&!wo_infrastructure::builder::segment_ownership::BuildManagedRoadObjectCuts(topology->junctions,piece->id,*piece->content,object_cuts))
            throw std::runtime_error("Production junction roadside clearance failed.");
    for(const auto& object:road.repeatedObjects) {
        if(object.kind==reg::RepeatedObjectKind::Streetlight && object.object &&
            !descriptors.find(object.object).meshLocalBounds)
            throw std::runtime_error("Streetlight preview requires readable local mesh bounds for orientation.");
    }
    for(const auto& object:road.repeatedObjects) {
        if(!object.object || !std::isfinite(object.spacingMeters)||object.spacingMeters<=0 ||
            !std::isfinite(object.startSpacingMeters)||object.startSpacingMeters<0) continue;
        const auto& asset=descriptors.find(object.object);
        const char* edit_kind=editable&&object.authoringLaneIndex<road.layout.lanes.size()?edit_kind_name(object.editKind):nullptr;
        std::filesystem::path material;
        std::array<std::filesystem::path,3> seasonal_materials;
        if(const auto variants=descriptors.seasonal_materials.find(object.object);variants!=descriptors.seasonal_materials.end()) {
            seasonal_materials=variants->second;
            material=seasonal_materials[1]; // Initial viewer season is summer/fall (harvest).
        } else if(asset.meshMaterialOverride) material=descriptors.find(asset.meshMaterialOverride).absolutePath;
        if(material.empty())throw std::runtime_error("Road accessory material descriptor unavailable.");
        unsigned index=0;
        // Flat-road specialization of managed_road_content::Placements: same
        // absolute first station, spacing and per-instance authored turn. Passage cuts
        // omit a whole obstructing instance without shifting later repeats.
        for(double station=object.startSpacingMeters;station<=piece_length;
            station=static_cast<double>(object.startSpacingMeters)+static_cast<double>(index)*object.spacingMeters) {
            if(index>=10000) throw std::runtime_error("Road accessory count exceeds preview limit.");
            const float render_station=static_cast<float>(station);
            RoadPreviewAccessory instance;
            instance.id=prefix+"object_"+std::to_string(result.accessories.size());
            instance.mesh_path=asset.absolutePath;instance.material_path=material;instance.mirror_x=asset.meshMirrorX;
            instance.seasonal_material_paths=seasonal_materials;
            instance.x=begin.x+tx*render_station+begin.normalX*object.lateralOffsetMeters;
            instance.y=begin.y+object.verticalOffsetMeters;instance.z=begin.z+tz*render_station+begin.normalZ*object.lateralOffsetMeters;
            instance.yaw_degrees=road_yaw+object.rotationDegrees+static_cast<float>(index++)*object.turnRate;
            if(curved) {
                // Use arc distance for both road and footpath repeats.
                const auto frame=scene_curve_frame(length,scene.curve,render_station-length*.5f);
                instance.x=frame.x+std::cos(frame.yaw)*object.lateralOffsetMeters;
                instance.z=frame.z-std::sin(frame.yaw)*object.lateralOffsetMeters;
                instance.yaw_degrees+=frame.yaw*180.f/3.14159265359f-road_yaw;
            }
            const auto& ground_bounds=asset.meshLocalBounds;
            RoadUserFootprint footprint;
            // A lamp arm overhangs the walking space; only its base occupies it.
            // Tree assets here are the hole/surround, not their canopy meshes.
            if(object.kind==reg::RepeatedObjectKind::Streetlight) {
                instance.shader_profile=ModelShaderProfile::Roadside;
                footprint=road_user_box(instance.x,instance.z,.3f,.3f);
            } else if(ground_bounds) {
                footprint={1e6f,-1e6f,1e6f,-1e6f};
                const float radians=instance.yaw_degrees*3.14159265359f/180;
                for(float x:{ground_bounds->minimum.x,ground_bounds->maximum.x})
                    for(float z:{ground_bounds->minimum.z,ground_bounds->maximum.z}) {
                        const float local_x=instance.mirror_x?-x:x;
                        const float px=instance.x+std::cos(radians)*local_x+std::sin(radians)*z;
                        const float pz=instance.z-std::sin(radians)*local_x+std::cos(radians)*z;
                        footprint.min_x=std::min(footprint.min_x,px);footprint.max_x=std::max(footprint.max_x,px);
                        footprint.min_z=std::min(footprint.min_z,pz);footprint.max_z=std::max(footprint.max_z,pz);
                    }
            } else footprint=road_user_box(instance.x,instance.z,.5f,.5f);
            if(object.kind==reg::RepeatedObjectKind::Tree) {
                // A plain/invisible surround still has a trunk at its anchor.
                const auto trunk=road_user_box(instance.x,instance.z,.3f,.3f);
                footprint.min_x=std::min(footprint.min_x,trunk.min_x);footprint.max_x=std::max(footprint.max_x,trunk.max_x);
                footprint.min_z=std::min(footprint.min_z,trunk.min_z);footprint.max_z=std::max(footprint.max_z,trunk.max_z);
            }
            // Full ground extents catch a long barrier whose origin is outside
            // the crossing. Lamp arms and tree canopies may overhang the path.
            if(!road_user_space_clear(footprint,passage_cuts)) continue;
            if(!scene.rail_openings.empty()) {
                // Remove the whole assembly before emitting its lights or tree.
                // Include long meshes whose anchor lies outside the barrier area.
                const float along=render_station-length*.5f;
                const float yaw=scene_curve_frame(length,scene.curve,along).yaw;
                const float reach=std::abs(std::sin(yaw))*std::max(instance.x-footprint.min_x,footprint.max_x-instance.x)+
                                  std::abs(std::cos(yaw))*std::max(instance.z-footprint.min_z,footprint.max_z-instance.z);
                if(std::ranges::any_of(scene.rail_openings,[&](const RoadRailOpening& opening) {
                    return std::abs(along-opening.station)<=opening.setback(result.width)+reach;
                }))continue;
            }
            if(piece) {
                namespace so=wo_infrastructure::builder::segment_ownership;
                // Use the production cut policy at the actual ground footprint,
                // including a long barrier whose anchor is outside the opening.
                const auto cut_at=[&](float distance,float lateral) {
                    so::ManagedRepeatedObject object;object.roadSampleStation=std::clamp(distance/piece_length,0.f,1.f)*float(piece->content->centerline.size()-1);
                    object.roadLateralOffsetMeters=lateral;
                    return so::IsManagedRoadObjectCut(*piece->content,object,object_cuts);
                };
                float station_min=1e6f,station_max=-1e6f,left=1e6f,right=-1e6f;
                for(float x:{footprint.min_x,footprint.max_x})for(float z:{footprint.min_z,footprint.max_z}) {
                    const float dx=x-begin.x,dz=z-begin.z;
                    station_min=std::min(station_min,dx*tx+dz*tz);station_max=std::max(station_max,dx*tx+dz*tz);
                    left=std::min(left,dx*begin.normalX+dz*begin.normalZ);right=std::max(right,dx*begin.normalX+dz*begin.normalZ);
                }
                bool cut=false;
                for(const auto& opening:object_cuts) {
                    const float lo=std::max(left,opening.minimumLateral),hi=std::min(right,opening.maximumLateral);
                    // A divider surround may end exactly at the roadside
                    // opening's edge. Touching it does not occupy the opening.
                    if(hi-lo<=.0001f)continue;
                    for(float lateral:{lo,(lo+hi)*.5f,hi}) {
                        const float mid=(opening.beginMeters+opening.endMeters)*.5f+lateral*opening.longitudinalPerLateral;
                        cut|=cut_at(std::clamp(mid,station_min,station_max),lateral);
                    }
                }
                if(cut)continue;
            }
            occupied.push_back(footprint);
            if(object.kind==reg::RepeatedObjectKind::Tree) {
                result.trees.push_back({prefix+"tree_"+std::to_string(result.trees.size()),reg::OfflineUtf8(object.treeType),
                    instance.x,instance.y,instance.z});
                // The native owner already has the prepared Forestry catalogue
                // and supplies mature dimensions for this zero-height sentinel.
                if(edit_kind)result.edit_targets.push_back({result.trees.back().id,"tree",static_cast<std::uint32_t>(object.authoringLaneIndex),
                    instance.x,instance.y,instance.z,.35f,0,false});
            }
            append_light_points(result, instance, object.lightPoints);
            if(edit_kind) {
                RoadPreviewEditTarget target{instance.id,edit_kind,static_cast<std::uint32_t>(object.authoringLaneIndex),
                    instance.x,instance.y,instance.z};
                if(ground_bounds) {
                    target.radius=std::max(.05f,std::hypot(std::max(std::abs(ground_bounds->minimum.x),std::abs(ground_bounds->maximum.x)),
                        std::max(std::abs(ground_bounds->minimum.z),std::abs(ground_bounds->maximum.z))));
                    target.height=std::max(0.f,ground_bounds->maximum.y);
                }
                result.edit_targets.push_back(std::move(target));
            }
            result.accessories.push_back(std::move(instance));
        }
    }
    };
    if(road)append_repeats(*road,batch,topology?&topology->pieces.front():nullptr,divider_passages,{},!clean);
    else append_repeats(*footpath,batch,nullptr,divider_passages,{},!clean);
    if(clean) {
        // XML junctions use the selected road on every approach. Each piece
        // owns its own production junction cuts and repeat spacing.
        if(topology)for(const auto& piece:topology->pieces)
            if(piece.id!=preview_main_road_id)append_repeats(*road,piece.probe,&piece,divider_passages);
        return result;
    }
    append_surface_edit_targets(result,layout,batch,topology?&*topology:nullptr);
    if(footpath_definition) {
        const auto& path=std::get<reg::FootpathDefinitionData>(footpath_definition->domainData);
        const std::vector<RoadUserFootprint> mouth_cuts{{-result.width*.5f,result.width*.5f,
            -path.layout.totalWidthMeters*.5f-.3f,path.layout.totalWidthMeters*.5f+.3f}};
        for(std::size_t side=0;side<footpath_connections.size();++side)
            append_repeats(path,footpath_connections[side],nullptr,mouth_cuts,"road_footpath_"+std::to_string(side)+"_");
    }
    std::vector<RoadUserFootprint> junction_interiors;
    std::optional<float> green_station;
    if(topology) {
        append_repeats(std::get<reg::RoadDefinitionData>(t_definition->domainData),topology->pieces[1].probe,&topology->pieces[1],divider_passages);
        for(std::size_t i=2;i<topology->pieces.size();++i)
            append_repeats(std::get<reg::RoadDefinitionData>(cross_definition->domainData),topology->pieces[i].probe,&topology->pieces[i],divider_passages);
        for(const auto& junction:topology->junctions.junctions) {
            float low=1e6f,high=-1e6f;
            for(const auto& approach:junction.approaches)if(approach.segmentId!=preview_main_road_id)
                for(const auto& port:approach.ports){low=std::min(low,port.worldPosition.z-port.widthMeters*.5f);high=std::max(high,port.worldPosition.z+port.widthMeters*.5f);}
            if(low<high) {
                junction_interiors.push_back({-result.width*.5f,result.width*.5f,low,high});
                if(junction.id==preview_cross_junction_id&&junction.controls.signalsEnabled)green_station=(low+high)*.5f;
            }
        }
    }
    // Production config root is config/infrastructure; isolated registry
    // fixtures use config directly. Both explicitly supply their own roots.
    const auto runtime_root=paths.configRoot.filename()==L"infrastructure"?
        paths.configRoot.parent_path().parent_path():paths.configRoot.parent_path();
    append_traffic_preview(result,layout,preview_main_road_id,paths.mediaRoot,runtime_root,era,occupied,junction_interiors,green_station,footpath!=nullptr);
    if(topology)for(std::size_t piece_index=1;piece_index<topology->pieces.size();++piece_index) {
        const auto& piece=topology->pieces[piece_index];
        const auto& a=piece.probe.samples.front();const auto& b=piece.probe.samples.back();
        const float branch_length=std::hypot(b.x-a.x,b.z-a.z),tx=(b.x-a.x)/branch_length,tz=(b.z-a.z)/branch_length;
        const float cx=(a.x+b.x)*.5f,cz=(a.z+b.z)*.5f;
        const auto local=[&](float x,float z){return std::pair{(x-cx)*tz-(z-cz)*tx,(x-cx)*tx+(z-cz)*tz};};
        const auto world=[&](float x,float z){return std::pair{cx+tz*x+tx*z,cz-tx*x+tz*z};};
        RoadPreviewData branch;branch.length=branch_length;branch.width=piece.probe.declaredWidthMeters;
        branch.junction_scene=true;branch.crossing_width=result.crossing_width;
        // Reuse the same actor policy in the branch's local road frame. Ground
        // is sampled from the final production scene, including mouth cuts.
        for(const auto& layer:result.layers)if(layer.road_user_surface) {
            auto copy=layer;
            for(auto& vertex:copy.vertices){const auto [x,z]=local(vertex.x,vertex.z);vertex.x=x;vertex.z=z;}
            branch.layers.push_back(std::move(copy));
        }
        for(const auto& point:result.junction_crossings)if(point.road==piece.id) {
            const auto station=local(point.x,point.z).second;
            auto crossing=point;
            for(auto& vertex:crossing.triangles) {const auto [x,z]=local(vertex[0],vertex[1]);vertex={x,z};}
            branch.junction_crossings.push_back(std::move(crossing));
            if(std::none_of(branch.crossing_stations.begin(),branch.crossing_stations.end(),
                [&](float value){return std::abs(value-station)<.1f;}))branch.crossing_stations.push_back(station);
        }
        const auto local_boxes=[&](const std::vector<RoadUserFootprint>& source) {
        std::vector<RoadUserFootprint> boxes;
        for(const auto& box:source) {
            RoadUserFootprint copy{1e6f,-1e6f,1e6f,-1e6f};
            for(float x:{box.min_x,box.max_x})for(float z:{box.min_z,box.max_z}) {
                const auto [lx,lz]=local(x,z);copy.min_x=std::min(copy.min_x,lx);copy.max_x=std::max(copy.max_x,lx);
                copy.min_z=std::min(copy.min_z,lz);copy.max_z=std::max(copy.max_z,lz);
            }
            boxes.push_back(copy);
        }
        return boxes;
        };
        const auto& branch_definition=piece_index==1?*t_definition:*cross_definition;
        append_traffic_preview(branch,std::get<reg::RoadDefinitionData>(branch_definition.domainData).layout,piece.id,
            paths.mediaRoot,runtime_root,era,local_boxes(occupied),local_boxes(junction_interiors));
        const float yaw=std::atan2(tx,tz)*180.f/3.14159265359f;
        const auto transform=[&](RoadPreviewAccessory& actor) {
            const auto [x,z]=world(actor.x,actor.z);actor.x=x;actor.z=z;actor.yaw_degrees+=yaw;
            actor.id=scene_road_prefix(piece.id)+actor.id;
        };
        for(auto& actor:branch.accessories){transform(actor);result.accessories.push_back(std::move(actor));}
        for(auto& route:branch.motion_routes) {
            for(auto& point:route.points) {
                const auto [x,z]=world(point[0],point[2]);point[0]=x;point[2]=z;
            }
            result.motion_routes.push_back(std::move(route));
        }
        for(auto& light:branch.lights) {
            const auto [x,z]=world(light.x,light.z);light.x=x;light.z=z;
            const auto forward=light.signal_forward;
            light.signal_forward={tz*forward[0]+tx*forward[2],forward[1],-tx*forward[0]+tz*forward[2]};
            if(!light.ground_texture.empty()){
                const auto [px,pz]=world(light.ground_position[0],light.ground_position[2]);
                light.ground_position[0]=px;light.ground_position[2]=pz;
                const auto direction=light.ground_forward;
                light.ground_forward={tz*direction[0]+tx*direction[2],direction[1],-tx*direction[0]+tz*direction[2]};
            }
            result.lights.push_back(std::move(light));
        }
        for(std::size_t season=0;season<3;++season)for(auto& actor:branch.seasonal_citizens[season]) {
            transform(actor);result.seasonal_citizens[season].push_back(std::move(actor));
        }
        result.diagnostics.insert(result.diagnostics.end(),branch.diagnostics.begin(),branch.diagnostics.end());
    }
    return result;
}

}




