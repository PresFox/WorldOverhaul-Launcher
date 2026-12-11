#include "bridge_preview.h"
#include "rail_preview.h"
#include "rail_preview_descriptors.h"
#include "terrain_scene.h"
#include "registry/offline_content.h"
#include "builder/core/builder_constants.h"
#include "builder/roads/road_geometry_probe.h"
#include "builder/roads/structure_plan.h"
#include "builder/roads/structure_records.h"
#include <algorithm>
#include <cmath>
#include <mutex>
#include <stdexcept>

namespace native_viewer {
namespace {
namespace constants=wo_infrastructure::builder::builder_core::constants;
namespace probe=wo_infrastructure::builder::geometry_probe;
namespace sp=wo_infrastructure::builder::road_builder::structure_plan;
namespace sr=wo_infrastructure::builder::road_builder::structure_records;
thread_local const constants::Table* active_constants{};
const constants::Table* current_constants() noexcept {return active_constants;}
std::mutex preparation_mutex;
constexpr float degrees=180.f/3.14159265358979323846f;
class Terrain final:public sp::TerrainSource {
public:
    explicit Terrain(TerrainPreset preset):preset_(preset){}
    float TerrainHeight(float x,float z) const noexcept override {return terrain_preset_height(preset_,x,z);}
private:
    TerrainPreset preset_;
};
std::optional<sp::MeshBounds> bounds(const RailDescriptors& assets,void* mesh) {
    if(!mesh)return std::nullopt;
    const auto& b=assets.asset(mesh).meshLocalBounds;
    if(!b)throw std::runtime_error("Bridge model requires readable bounds.");
    return sp::MeshBounds{{b->minimum.x,b->minimum.y,b->minimum.z},{b->maximum.x,b->maximum.y,b->maximum.z}};
}
sp::StructureInputs inputs_for(const reg::InfrastructureDefinition& definition,
    const reg::RoadBridgeDefinitionData& bridge,const RailDescriptors& assets) {
    const auto& p=definition.structure;
    sp::StructureInputs in;
    in.pillarDistanceMeters=bridge.pillarDistanceMeters?bridge.pillarDistanceMeters:p.pillarDistanceMeters;
    in.pillarSpacingMeters=bridge.pillarSpacingMeters?bridge.pillarSpacingMeters:p.pillarSpacingMeters;
    in.pillarEndClearanceMeters=p.pillarEndClearanceMeters;
    in.deckVerticalOffsetMeters=bridge.deckVerticalOffsetMeters?bridge.deckVerticalOffsetMeters:p.deckVerticalOffsetMeters;
    in.meshWidthFactor=bridge.meshWidthFactor?bridge.meshWidthFactor:p.meshWidthFactor;
    const auto subtype=definition.identity.subType;
    const bool native=definition.isNative;
    if(!in.meshWidthFactor)in.meshWidthFactor=native&&subtype>=0&&subtype<=8?(subtype==4?.52f:.6f):1.f;
    in.supportDepthMeters=in.deckVerticalOffsetMeters.value_or(native&&subtype==4?8.3f:.5f);
    in.minHeight=p.minHeight;in.maximumEndHeightMeters=p.maximumEndHeightMeters;
    in.overBuildingsAllowed=p.overBuildingsAllowed;
    in.curvedAlignment=bridge.curvedAlignment;in.allowSplitAndMerge=bridge.allowSplitAndMerge;
    in.hasEndPiece=bridge.secondary!=nullptr;in.placementClearanceMeters=bridge.placementClearanceMeters;
    in.primaryBounds=bounds(assets,bridge.primary);in.secondaryBounds=bounds(assets,bridge.secondary);in.pillarBounds=bounds(assets,bridge.pillar);
    if(in.primaryBounds)in.primarySpanLengthMeters=in.primaryBounds->maximum.z-in.primaryBounds->minimum.z;
    in.maximumGradePercent=bridge.maximumSlopePercent.value_or(0);
    if(in.curvedAlignment)in.pillarSampleCadence=sp::SampleCadence{2,5};
    else {in.nativeConditionalEndExclusion=!(native&&subtype==4);in.nativeConditionalEndExclusionMeters=10;in.nativeObstructionRetryMeters=5;}
    return in;
}
}
RoadPreviewData prepare_bridge_preview(const std::filesystem::path& config_root,
    const std::filesystem::path& definition_file,const std::filesystem::path& vfx_root,
    const std::filesystem::path& media_root,const std::wstring& era,float length,
    const std::filesystem::path& source_definition,float height,TerrainPreset terrain_preset) {
    if(!std::isfinite(length)||length<1||length>1000)throw std::runtime_error("Bridge length must be 1..1000 metres.");
    if(!std::isfinite(height)||height<=0)throw std::runtime_error("Bridge height must be finite and positive.");
    if(era!=L"default"&&era!=L"old"&&era!=L"mid"&&era!=L"late")throw std::runtime_error("Bridge era must be default, old, mid or late.");
    const std::lock_guard lock(preparation_mutex);
    reg::RegistryBuildPaths paths{std::filesystem::absolute(config_root),config_root.parent_path()/L"state",
        std::filesystem::absolute(vfx_root),std::filesystem::absolute(media_root),config_root.parent_path()/L"cache"};
    RailDescriptors assets;
    reg::RegistryNativeAssetLoader loader{};loader.context=&assets;loader.loadDefinition=&RailDescriptors::load;
    auto catalogue=reg::BuildCatalogueAssetRegistry(paths,loader,1,era);
    if(!catalogue.registry)throw std::runtime_error("Bridge catalogue unavailable.");
    auto profiles=reg::BuildInfrastructureRegistry(paths,false,&loader,catalogue.registry);
    if(!profiles.registry)throw std::runtime_error("Bridge profiles unavailable.");
    const auto definition=reg::ReadBridgePreviewDefinition(paths,definition_file,source_definition,*catalogue.registry,*profiles.registry,loader);
    if(std::holds_alternative<reg::RailBridgeDefinitionData>(definition.domainData))
        return prepare_rail_preview(config_root,definition_file,vfx_root,media_root,era,length,source_definition,"bridge",height,terrain_preset);
    const auto* bridge=std::get_if<reg::RoadBridgeDefinitionData>(&definition.domainData);
    if(!bridge||!bridge->primary)throw std::runtime_error("Road bridge requires a primary model.");
    const auto& limits=definition.structure;
    if(!std::isfinite(limits.minHeight)||!std::isfinite(limits.maximumEndHeightMeters)||limits.minHeight>limits.maximumEndHeightMeters)
        throw std::runtime_error("Invalid authored bridge height limits.");
    height=std::clamp(height,limits.minHeight,limits.maximumEndHeightMeters);
    auto values=constants::Defaults();
    for(std::size_t i=0;i<constants::KeyCount;++i){auto key=static_cast<constants::Key>(i);auto name=constants::Name(key);
        if(auto value=profiles.registry->GetBuilderConstant(std::wstring(name.begin(),name.end())))values.Set(key,*value);}
    active_constants=&values;constants::SetProvider(&current_constants,nullptr);
    struct Reset {~Reset(){constants::SetProvider(nullptr,nullptr);active_constants=nullptr;}} reset;
    const auto constant=[&](constants::Key key){const auto value=values.Get(key);if(!value||!std::isfinite(*value))throw std::runtime_error("Missing bridge builder constant.");return static_cast<float>(*value);};
    const float offset=constant(constants::Key::ROAD_STRUCTURE_VERTICAL_OFFSET);
    const float water_level=constant(constants::Key::WATER_LEVEL);
    const float sample_distance=constant(constants::Key::ROAD_STRUCTURE_SAMPLE_DISTANCE);
    if(sample_distance<=0)throw std::runtime_error("Bridge sample distance must be positive.");
    const auto structure_inputs=inputs_for(definition,*bridge,assets);
    if(bridge->maximumSlopePercent&&(!std::isfinite(*bridge->maximumSlopePercent)||*bridge->maximumSlopePercent<0))
        throw std::runtime_error("Invalid authored bridge grade limit.");
    // A bridge run consists of three real planner segments: ascent, level span,
    // descent. The short land approaches use its lane definition without deck
    // models. Never bend a whole authored span or bypass the planner's limits.
    const bool profiled=!bridge->isRamp&&limits.minHeight<=0&&
        (!bridge->maximumSlopePercent||*bridge->maximumSlopePercent>0)&&length>=20;
    const float approach=profiled?std::min(20.f,length*.08f):0;
    const float bridge_length=length-2*approach;
    float rise_length=bridge_length*.32f;
    if(profiled&&bridge->maximumSlopePercent) {
        const float grade=*bridge->maximumSlopePercent*.01f;
        rise_length=std::min(bridge_length*.45f,std::max(rise_length,height/grade));
        height=std::min(height,grade*rise_length);
    }
    std::vector<probe::RoadProbeSample> samples;
    std::vector<sr::Record> records;
    // The planner's sea level and pillar-foot floor are native world heights.
    // Plan there, then publish local geometry for the shared scene's +base lift.
    const Terrain terrain(terrain_preset);
    const auto append_samples=[&](const auto& course) {
        for(const auto& point:course) {
            if(!samples.empty()&&std::abs(samples.back().z-point.z)<.0001f)continue;
            samples.push_back({point.x,point.y-preview_ground_elevation,point.z,1,0});
        }
    };
    std::uint64_t segment_key=0;
    const auto segment=[&](float from,float to,float start_height,float end_height,bool structure,
        sp::EndKind start_kind,sp::EndKind end_kind) {
        const auto intervals=static_cast<unsigned>(std::ceil((to-from)/sample_distance));
        if(intervals<1||intervals>10000)throw std::runtime_error("Bridge sample count exceeds preview limits.");
        sp::StructureRequest request;request.key=++segment_key;request.manager=0;request.mode=sp::PlanMode::Place;
        request.inputs=structure_inputs;request.familyHeightOffsetMeters=offset;
        request.course.halfWidthMeters=bridge->layout.totalWidthMeters*.5f;
        for(unsigned i=0;i<=intervals;++i) {
            const float t=static_cast<float>(i)/intervals;
            request.course.samples.push_back({0,preview_ground_elevation+offset+std::lerp(start_height,end_height,t),std::lerp(from,to,t)});
        }
        if(!structure){append_samples(request.course.samples);return;}
        for(std::size_t i=0;i<2;++i) {
            auto& end=request.ends[i];end.kind=i==0?start_kind:end_kind;
            end.groundSurfaceY=std::max(terrain.TerrainHeight(0,i==0?from:to),water_level);
            const float profile_height=i==0?start_height:end_height;
            end.requestedHeightMeters=profile_height;
            end.attachedY=preview_ground_elevation+offset+profile_height;
        }
        const auto plan=sp::PlanStructure(request,{},terrain);
        if(!plan.valid)throw std::runtime_error(std::string("Bridge planning failed: ")+
            (plan.refusal&&plan.refusal->reason?plan.refusal->reason:"unknown"));
        const auto parts=sr::Build(plan,structure_inputs);
        if(!plan.records.empty()&&parts.empty())throw std::runtime_error("Bridge record generation failed.");
        records.insert(records.end(),parts.begin(),parts.end());
        append_samples(plan.deckSamples);
    };
    const float start=-length*.5f,end=length*.5f;
    if(profiled) {
        const float a=start+approach,b=a+rise_length,d=end-approach,c=d-rise_length;
        segment(start,a,0,0,false,sp::EndKind::Free,sp::EndKind::Free);
        segment(a,b,0,height,true,sp::EndKind::NetworkPiece,sp::EndKind::StructureContinuation);
        segment(b,c,height,height,true,sp::EndKind::StructureContinuation,sp::EndKind::StructureContinuation);
        segment(c,d,height,0,true,sp::EndKind::StructureContinuation,sp::EndKind::NetworkPiece);
        segment(d,end,0,0,false,sp::EndKind::Free,sp::EndKind::Free);
    }else segment(start,end,height,height,true,sp::EndKind::Free,sp::EndKind::Free);
    // Structure planning and pillar attachment use the deck datum. Publish a
    // separate surface course so lane layers and all their users share the
    // authored clearance. Only the preview's short land approaches taper it.
    for(auto& sample:samples) {
        const float blend=profiled?std::clamp(std::min(sample.z-start,end-sample.z)/approach,0.f,1.f):1.f;
        sample.y+=bridge->surfaceVerticalOffsetMeters*blend;
    }
    const auto course_at=[&](float z) {
        auto next=std::upper_bound(samples.begin(),samples.end(),z,[](float value,const auto& sample){return value<sample.z;});
        if(next==samples.begin())++next;
        if(next==samples.end())--next;
        const auto& b=*next;const auto& a=*(next-1);
        return std::lerp(a.y,b.y,std::clamp((z-a.z)/(b.z-a.z),0.f,1.f));
    };
    probe::RoadGeometryProbeBatch batch;
    if(!probe::BuildRoadGeometryProbeBatch(definition,samples,batch))throw std::runtime_error("Bridge lane geometry rejected the definition.");
    RoadPreviewData result;result.internal_name=definition.internalName;result.length=length;result.width=batch.declaredWidthMeters;
    result.bridge_scene=true;result.bridge_height=height;
    if(!profiled)result.diagnostics.push_back("Bridge preview uses a level span: this definition's ramp, minimum-height or grade rules do not permit a ground-to-ground profile.");
    for(const auto& source:batch.layers){const auto& asset=assets.asset(source.material);RoadPreviewLayer layer;
        layer.id="bridge_layer_"+std::to_string(result.layers.size());layer.material_path=asset.absolutePath;
        layer.material_is_texture=asset.kind==reg::AssetKind::Texture;layer.texture_rotation_degrees=asset.textureRotationDegrees.value_or(0);
        layer.road_user_surface=source.kind!=probe::RoadProbeLayerKind::LaneOverheadWire;
        // Native bridge surfaces use non-biased Bump/BumpSnow after structural
        // models. Ordinary BumpBias roads run earlier and do not write depth.
        layer.shader_profile=layer.road_user_surface?SurfaceShaderProfile::BridgeDeck:SurfaceShaderProfile::Wire;
        layer.indices=source.indices;
        layer.set_probe_vertices(source);
        if(profiled&&layer.road_user_surface) {
            // Keep the two ground approaches in the ordinary road pass. Sample
            // boundaries coincide with the bridge ends, so triangles never span
            // both regions and need no clipping or fabricated vertical lift.
            auto approach_layer=layer;approach_layer.id+="_approach";
            approach_layer.shader_profile=SurfaceShaderProfile::Road;
            approach_layer.indices.clear();layer.indices.clear();
            for(std::size_t i=0;i+2<source.indices.size();i+=3) {
                const float z=(source.vertices[source.indices[i]].z+source.vertices[source.indices[i+1]].z+
                    source.vertices[source.indices[i+2]].z)/3.f;
                auto& indices=z<start+approach||z>end-approach?approach_layer.indices:layer.indices;
                indices.insert(indices.end(),source.indices.begin()+i,source.indices.begin()+i+3);
            }
            if(!approach_layer.indices.empty())result.layers.push_back(std::move(approach_layer));
        }
        if(!layer.indices.empty())result.layers.push_back(std::move(layer));}
    // Authored lane lines already arrive in the probe batch above. Share the
    // ordinary road direction aid, including traffic-only lane semantics.
    for(std::size_t lane_index=0;lane_index<bridge->layout.lanes.size();++lane_index)
        append_lane_direction_preview(result,bridge->layout.lanes[lane_index],lane_index,media_root);
    for(const auto& record:records){void* mesh=record.mesh==sr::Mesh::Primary?bridge->primary:record.mesh==sr::Mesh::Secondary?bridge->secondary:bridge->pillar;
        if(!mesh)throw std::runtime_error("Bridge record references a missing model.");
        const auto append=[&](void* model,float lateral){
            auto instance=assets.model(model,"bridge_structure_"+std::to_string(result.accessories.size()),record.position.x+lateral,record.position.y-preview_ground_elevation,record.position.z,
                std::atan2(record.direction.x,record.direction.z)*degrees);
            instance.axis_scale={record.scale.x,record.scale.y,record.scale.z};
            instance.pitch_degrees=-std::atan2(record.direction.y,std::hypot(record.direction.x,record.direction.z))*degrees;
            result.accessories.push_back(std::move(instance));};
        append(mesh,0);
        if(bridge->allowMerge&&record.tag==0){void* side=record.mesh==sr::Mesh::Secondary?bridge->secondarySide:bridge->primarySide;
            if(!side)throw std::runtime_error("Mergeable bridge requires side models.");
            for(float lateral:bridge->sideOffsetsMeters)append(side,lateral);}
    }
    // Only authored lane surfaces are editable; deck/support meshes are scenery.
    for(std::size_t lane_index=0;lane_index<bridge->layout.lanes.size();++lane_index) {
        const auto& lane=bridge->layout.lanes[lane_index];
        if(lane.widthMeters<=0)continue;
        for(std::uint32_t station=25;station<length;station+=25) {
            const float x=lane.centerOffsetMeters,z=start+station;
            std::optional<float> surface_y;
            for(const auto& layer:batch.layers) {
                if(layer.kind!=probe::RoadProbeLayerKind::LaneSurface||layer.sourceIndex!=lane_index)continue;
                for(std::size_t i=0;i+2<layer.indices.size();i+=3) {
                    const auto& a=layer.vertices[layer.indices[i]];const auto& b=layer.vertices[layer.indices[i+1]];
                    const auto& c=layer.vertices[layer.indices[i+2]];
                    const float denominator=(b.z-c.z)*(a.x-c.x)+(c.x-b.x)*(a.z-c.z);
                    if(std::abs(denominator)<1e-6f)continue;
                    const float u=((b.z-c.z)*(x-c.x)+(c.x-b.x)*(z-c.z))/denominator;
                    const float v=((c.z-a.z)*(x-c.x)+(a.x-c.x)*(z-c.z))/denominator;
                    if(u<-.0001f||v<-.0001f||u+v>1.0001f)continue;
                    const float y=u*a.y+v*b.y+(1-u-v)*c.y;
                    if(!surface_y||y>*surface_y)surface_y=y;
                }
            }
            if(surface_y)result.edit_targets.push_back({"bridge_edit_surface_lane_"+std::to_string(lane_index)+"_station_"+std::to_string(station),
                "surface",static_cast<std::uint32_t>(lane_index),x,*surface_y,z,std::min(.35f,lane.widthMeters*.4f),0,true});
        }
    }
    for(const auto& object:bridge->repeatedObjects){if(!object.object||!std::isfinite(object.spacingMeters)||object.spacingMeters<=0 ||
            !std::isfinite(object.startSpacingMeters)||object.startSpacingMeters<0)continue;
        std::size_t index=0;
        for(double station=object.startSpacingMeters;station<=length;
            station=static_cast<double>(object.startSpacingMeters)+static_cast<double>(index)*object.spacingMeters){
            if(result.accessories.size()>=4096)throw std::runtime_error("Bridge model count exceeds preview limits.");
            const float render_station=static_cast<float>(station);
            const float z=render_station-length*.5f;
            auto instance=assets.model(object.object,"bridge_object_"+std::to_string(result.accessories.size()),object.lateralOffsetMeters,
                course_at(z)+object.verticalOffsetMeters,z,object.rotationDegrees+static_cast<float>(index++)*object.turnRate);
            const char* edit_kind=nullptr;
            if(object.authoringLaneIndex<bridge->layout.lanes.size())switch(object.editKind) {
                case reg::RepeatedObjectEditKind::Light:edit_kind="light";break;
                case reg::RepeatedObjectEditKind::Furniture:edit_kind="furniture";break;
                case reg::RepeatedObjectEditKind::Barrier:edit_kind="barrier";break;
                case reg::RepeatedObjectEditKind::Pole:edit_kind="pole";break;
                default:break;
            }
            if(edit_kind) {
                RoadPreviewEditTarget target{instance.id,edit_kind,static_cast<std::uint32_t>(object.authoringLaneIndex),instance.x,instance.y,instance.z};
                if(const auto mesh_bounds=bounds(assets,object.object)) {
                    target.radius=std::max(.05f,std::hypot(std::max(std::abs(mesh_bounds->minimum.x),std::abs(mesh_bounds->maximum.x)),
                        std::max(std::abs(mesh_bounds->minimum.z),std::abs(mesh_bounds->maximum.z))));
                    target.height=std::max(0.f,mesh_bounds->maximum.y);
                }
                result.edit_targets.push_back(std::move(target));
            }
            if(object.kind==reg::RepeatedObjectKind::Tree)
                result.trees.push_back({"bridge_tree_"+std::to_string(result.trees.size()),reg::OfflineUtf8(object.treeType),instance.x,instance.y,instance.z});
            const float angle=instance.yaw_degrees/degrees;
            for(const auto& point:object.lightPoints){
                const float x=instance.mirror_x?-point.offsetMeters.x:point.offsetMeters.x;
                RoadPreviewLight light{instance.x+std::cos(angle)*x+std::sin(angle)*point.offsetMeters.z,
                    instance.y+point.offsetMeters.y,instance.z-std::sin(angle)*x+std::cos(angle)*point.offsetMeters.z,
                    point.radiusMeters,point.strength,point.color.red,point.color.green,point.color.blue};
                light.ground_height=course_at(light.z)+constant(constants::Key::ROAD_LANE_SURFACE_VERTICAL_OFFSET);
                result.lights.push_back(std::move(light));
            }
            result.accessories.push_back(std::move(instance));}
    }
    if(result.accessories.size()>4096)throw std::runtime_error("Bridge model count exceeds preview limits.");
    return result;
}
}
