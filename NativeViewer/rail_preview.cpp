#include "rail_preview.h"
#include "rail_preview_descriptors.h"
#include "rail_structure_preview.h"
#include "registry/offline_content.h"
#include "builder/core/builder_constants.h"
#include "builder/families/rail/rail_geometry.h"
#include "builder/families/rail/rail_structure.h"
#include "builder/families/rail/rail_metro_walls.h"
#include <algorithm>
#include <cmath>
#include <mutex>
#include <stdexcept>

namespace native_viewer {
namespace {
namespace constants = wo_infrastructure::builder::builder_core::constants;
namespace geo = wo_infrastructure::builder::builder_core::family::rail::geometry;
namespace structures = wo_infrastructure::builder::builder_core::family::rail::structure;
namespace rules = wo_infrastructure::builder::builder_core::family::rail::rules;
namespace metro = wo_infrastructure::builder::builder_core::family::rail::metro_walls;
namespace core = wo_infrastructure::builder::builder_core;
constexpr float pi = 3.14159265358979323846f;
thread_local const constants::Table* active_constants{};
const constants::Table* current_constants() noexcept { return active_constants; }
std::mutex prepare_mutex;

RoadPreviewLayer layer(const RailPreviewAssetLookup& assets, void* material,
    std::string id, SurfaceShaderProfile shader, bool ground = true) {
    if (!material) throw std::runtime_error("Rail layer has no material: " + id);
    const auto& descriptor = assets.asset(material);
    RoadPreviewLayer result;
    result.id = std::move(id); result.material_path = descriptor.absolutePath;
    result.material_is_texture = descriptor.kind == reg::AssetKind::Texture;
    result.texture_rotation_degrees = descriptor.textureRotationDegrees.value_or(0);
    result.shader_profile = shader; result.native_uv = true; result.road_user_surface = ground;
    return result;
}
RoadPreviewVertex vertex(float x, float y, float z, float u, float v,
    geo::V3 normal = {0,1,0}, geo::V3 tangent = {1,0,0}) {
    return {x,y,z,u,v,tangent.x,tangent.z,normal.x,normal.y,normal.z,tangent.y,1};
}
void join_strip(RoadPreviewLayer& output, bool reverse = false) {
    if (output.vertices.size() < 4) return;
    const auto a = static_cast<std::uint32_t>(output.vertices.size() - 4);
    if (reverse) output.indices.insert(output.indices.end(), {a,a+2,a+1,a+1,a+2,a+3});
    else output.indices.insert(output.indices.end(), {a,a+1,a+2,a+1,a+3,a+2});
}
bool disabled(const reg::CatalogueAssetRegistry& catalogue, const reg::RailClassDefinition& profile,
    const wchar_t* key, const wchar_t* family) {
    const auto selector = profile.assetSelectors.find(key);
    if (selector == profile.assetSelectors.end()) return false;
    const auto* record = catalogue.Find(family, selector->second);
    return record && reg::NormalizeCatalogueKey(record->internalName) == L"disabled";
}
geo::V3 normalize(geo::V3 value) {
    const auto length = std::sqrt(value.x*value.x + value.y*value.y + value.z*value.z);
    return length > 0 ? geo::V3{value.x/length,value.y/length,value.z/length} : geo::V3{0,1,0};
}
void append_tube(RoadPreviewData& result, const RailPreviewAssetLookup& assets,
    const reg::RailDefinitionData& rail, float course_height, const std::vector<float>& stations,
    float sample_distance) {
    auto output = layer(assets, rail.surfaces.tunnelTube, "rail_tube", SurfaceShaderProfile::BridgeDeck, false);
    const auto tuning = geo::LoadTubeTuning("viewer.rail.tube");
    if (!tuning) throw std::runtime_error("Rail tunnel constants are incomplete.");
    for (std::size_t i=1;i<stations.size();++i) {
        geo::TubeSpanInput input;
        input.start={0,course_height,stations[i-1]}; input.side=input.farSide={1,0,0}; input.direction={0,0,1};
        input.length=stations[i]-stations[i-1]; input.width=rail.tunnelGeometry.tubeWidthMeters;
        input.height=rail.tunnelGeometry.tubeHeightMeters; input.unit=sample_distance;
        input.uScale=rail.tunnelGeometry.tubeTextureUScale; input.floorDrop=rail.tunnelGeometry.bottomOffsetMeters;
        input.counter=static_cast<float>(i-1); input.tuning=*tuning;
        const auto span=geo::TubeSpanVertices(input);
        const auto base=static_cast<std::uint32_t>(output.vertices.size());
        for (const auto& v:span) output.vertices.push_back(vertex(v.position.x,v.position.y,v.position.z,v.u,v.v,v.normal,v.tangent));
        for (const auto index:geo::TubeSpanOrder()) output.indices.push_back(base+index);
    }
    result.layers.push_back(std::move(output));
}
void append_metro(RoadPreviewData& result, const RailPreviewAssetLookup& assets,
    const reg::RailClassDefinition& profile,
    geo::Form form, float course_height, const std::vector<float>& stations, const std::filesystem::path& media_root) {
    const auto& shape=profile.metroGeometry;
    const auto dimensions=metro::ShapeOf(shape.wallOffsetMeters,shape.wallHeightMeters,shape.wallVerticalOffsetMeters,
        shape.stripLowerHeightMeters,shape.stripUpperHeightMeters,shape.stripInnerOffsetMeters,shape.stripOuterOffsetMeters,"viewer.rail.metro");
    if (!dimensions) throw std::runtime_error("Metro shape/constants are incomplete.");
    // Native 140527D20 takes the metro wall material from the fence manager's
    // first mesh (1404F3C30: fences/meshfence.mtl); 140588E60 uses BumpFences.
    // This fixed native wall has no class material selector in the registry.
    RoadPreviewLayer deck;deck.id="rail_metro_walls";deck.material_path=media_root/"fences/meshfence.mtl";
    deck.native_uv=true;deck.road_user_surface=false;deck.shader_profile=SurfaceShaderProfile::Fence;
    auto strip=layer(assets,profile.railProfileMaterial,"rail_metro_strip",SurfaceShaderProfile::RailTrack,false);
    RoadPreviewLayer* target=&deck;
    std::vector<core::NativeSample> samples;
    for (std::size_t i=1;i+1<stations.size();++i) samples.push_back({0,course_height,stations[i],1,0,stations[i]-stations.front()});
    metro::Env env;
    env.samples=samples.data(); env.count=static_cast<std::int32_t>(samples.size());
    env.start={0,course_height,stations.front()}; env.end={0,course_height,stations.back()};
    env.shape=*dimensions; env.searchPartners=false; env.context=&target;
    env.normalize=[](void*,const core::Vec3& p){const auto v=normalize({p.x,p.y,p.z});return core::Vec3{v.x,v.y,v.z};};
    env.emit=[](void* context,metro::Stream,const metro::Vertex& v){
        auto& out=**static_cast<RoadPreviewLayer**>(context);
        out.indices.push_back(static_cast<std::uint32_t>(out.vertices.size()));
        out.vertices.push_back(vertex(v.position.x,v.position.y,v.position.z,v.u,v.v,
            {v.normal.x,v.normal.y,v.normal.z},{v.tangent.x,v.tangent.y,v.tangent.z}));
    };
    const auto gates=metro::GateOf(metro::RailFamily,form,true);
    metro::MetroWallCounts counts;
    if (gates.block1&&!metro::RunWall(env,counts)) throw std::runtime_error("Metro wall generation failed.");
    // The tunnel uses Stream::Deck for strips, but still the native rail
    // material/pass. Stream storage is not a material identity.
    target=&strip;
    if (gates.block2&&!metro::RunStrip(env,gates.block2Stream,counts)) throw std::runtime_error("Metro strip generation failed.");
    if (!deck.vertices.empty()) result.layers.push_back(std::move(deck));
    if (!strip.vertices.empty()) result.layers.push_back(std::move(strip));
}
}

RoadPreviewAccessory RailPreviewAssetLookup::model(void* handle,std::string id,float x,float y,float z,float yaw) const {
    const auto& mesh=asset(handle);
    RoadPreviewAccessory result;
    result.id=std::move(id); result.mesh_path=mesh.absolutePath;
    result.seasonal_material_paths=seasonal_paths(handle);
    // Seasonal catalogue props have no single material override. Match the road
    // preview's initial summer/fall binding while retaining all season variants.
    if (!result.seasonal_material_paths[1].empty()) result.material_path=result.seasonal_material_paths[1];
    else if (mesh.meshMaterialOverride) result.material_path=asset(mesh.meshMaterialOverride).absolutePath;
    if (result.material_path.empty()) throw std::runtime_error("Preview model has no material binding: " + mesh.absolutePath.string());
    result.mirror_x=mesh.meshMirrorX; result.x=x;result.y=y;result.z=z;result.yaw_degrees=yaw;
    result.shader_profile=ModelShaderProfile::Infrastructure;
    return result;
}

RoadPreviewData prepare_rail_preview(const std::filesystem::path& config_root,
    const std::filesystem::path& definition_file,const std::filesystem::path& vfx_root,
    const std::filesystem::path& media_root,const std::wstring& era,float length,
    const std::filesystem::path& source_definition,std::string_view requested_form, float requested_bridge_height) {
    if (!std::isfinite(length)||length<1||length>1000) throw std::runtime_error("Rail length must be 1..1000 metres.");
    if (era!=L"default"&&era!=L"old"&&era!=L"mid"&&era!=L"late") throw std::runtime_error("Rail era must be default, old, mid or late.");
    if (requested_form!="auto"&&requested_form!="ground"&&requested_form!="surface"&&requested_form!="bridge"&&requested_form!="tunnel")
        throw std::runtime_error("Rail form must be auto, ground, bridge or tunnel.");
    const std::lock_guard lock(prepare_mutex);
    reg::RegistryBuildPaths paths{std::filesystem::absolute(config_root),config_root.parent_path()/L"state",
        std::filesystem::absolute(vfx_root),std::filesystem::absolute(media_root),config_root.parent_path()/L"cache"};
    RailDescriptors descriptors;
    reg::RegistryNativeAssetLoader loader{};loader.context=&descriptors;loader.loadDefinition=&RailDescriptors::load;
    auto catalogue=reg::BuildCatalogueAssetRegistry(paths,loader,1,era);
    if (!catalogue.registry) throw std::runtime_error("Rail catalogue unavailable.");
    auto profiles=reg::BuildInfrastructureRegistry(paths,false,&loader,catalogue.registry);
    if (!profiles.registry) throw std::runtime_error("Rail profiles unavailable.");
    const auto definition=reg::ReadRailPreviewDefinition(paths,definition_file,source_definition,*catalogue.registry,*profiles.registry,loader);
    const auto* rail=std::get_if<reg::RailDefinitionData>(&definition.domainData);
    const auto* bridge=std::get_if<reg::RailBridgeDefinitionData>(&definition.domainData);
    const auto& profile=*(rail?rail->railClass:bridge->railClass);
    const auto& surfaces=rail?rail->surfaces:bridge->surfaces;
    const auto form=bridge?geo::Form::Bridge:rail->tunnel?geo::Form::Tunnel:geo::Form::Ground;
    const std::string_view form_name=bridge?"bridge":rail->tunnel?"tunnel":"ground";
    if (requested_form=="surface") requested_form="ground";
    if (requested_form!="auto"&&requested_form!=form_name) throw std::runtime_error("Requested rail form does not match the definition.");
    const auto supported=form==geo::Form::Bridge?reg::RailForm::Bridge:form==geo::Form::Tunnel?reg::RailForm::Tunnel:reg::RailForm::Surface;
    if (std::find(profile.formSupport.begin(),profile.formSupport.end(),supported)==profile.formSupport.end())
        throw std::runtime_error("Rail class does not support this form.");
    auto tuning_values=constants::Defaults();
    for (std::size_t i=0;i<constants::KeyCount;++i) {
        const auto key=static_cast<constants::Key>(i);const auto name=constants::Name(key);
        if (auto value=profiles.registry->GetBuilderConstant(std::wstring(name.begin(),name.end()))) tuning_values.Set(key,*value);
    }
    active_constants=&tuning_values;constants::SetProvider(&current_constants,nullptr);
    struct Reset {~Reset(){constants::SetProvider(nullptr,nullptr);active_constants=nullptr;}} reset;
    const auto tuning=geo::LoadTuning("viewer.rail");
    if (!tuning) throw std::runtime_error("Rail builder constants are incomplete.");
    const float height_offset=profile.railBaseHeightMeters+profile.railProfileHeightMeters;
    // Scene policy: raised bridge display over a flat plane; authored minimum
    // and maximum still constrain the production structure planner.
    if (bridge && (!std::isfinite(requested_bridge_height) || requested_bridge_height <= 0 ||
        !std::isfinite(definition.structure.minHeight) || !std::isfinite(definition.structure.maximumEndHeightMeters) ||
        definition.structure.minHeight > definition.structure.maximumEndHeightMeters))
        throw std::runtime_error("Invalid rail bridge height or authored height limits.");
    const float bridge_height=bridge?std::clamp(requested_bridge_height,definition.structure.minHeight,definition.structure.maximumEndHeightMeters):0;
    const float course_height=height_offset+bridge_height;
    const float track_height=course_height+(bridge?bridge->trackOffset:0);
    const float half_width=profile.trackWidthMeters*.5f;
    if (!(profile.sampleDistanceMeters>0)||!(half_width>0)||!(profile.gaugeMeters>0)) throw std::runtime_error("Invalid rail profile dimensions.");
    const auto interval_count=static_cast<unsigned>(std::ceil(length/profile.sampleDistanceMeters));
    if (interval_count>10000) throw std::runtime_error("Rail sample count exceeds the preview limit.");
    std::vector<float> stations;
    for (unsigned i=0;i<=interval_count;++i) stations.push_back(-length*.5f+length*i/interval_count);
    RoadPreviewData result;result.internal_name=definition.internalName;result.length=length;result.width=profile.trackWidthMeters;
    result.rail_scene=true;result.bridge_scene=bridge!=nullptr;result.bridge_height=bridge_height;
    const bool rails_on=!disabled(*catalogue.registry,profile,L"RAIL_MATERIAL",L"rail_materials");
    const bool sleepers_on=!disabled(*catalogue.registry,profile,L"SLEEPER_MODEL",L"sleeper_models");
    const bool ballast_on=!disabled(*catalogue.registry,profile,L"BALLAST_MATERIAL",L"ballast");
    if (rails_on) {
        const auto section=geo::RailProfile(profile.railProfileHalfWidthMeters,profile.railProfileHeightMeters,tuning->profileU);
        for (std::size_t side=0;side<2;++side) for (unsigned face=0;face<3;++face) {
            auto output=layer(descriptors,profile.railProfileMaterial,"rail_profile_"+std::to_string(side)+"_"+std::to_string(face),SurfaceShaderProfile::RailTrack);
            const float x=geo::RailCentres(profile.gaugeMeters)[side];
            for (const float z:stations) {
                for (unsigned edge=0;edge<2;++edge) {
                    const auto& p=section[face*2+edge];
                    output.vertices.push_back(vertex(x+p.x,track_height-profile.railProfileHeightMeters+p.y,z,p.u,
                        (z+length*.5f)*(rail?rail->textureVScale:bridge->textureVScale),{0,1,0},p.sideFace?geo::V3{0,-1,0}:geo::V3{1,0,0}));
                }
                join_strip(output,face!=2);
            }
            result.layers.push_back(std::move(output));
        }
    }
    if (ballast_on) {
        const auto shape=geo::BallastRing(*tuning);
        const auto lateral=geo::StructureLateral(track_height,form,profile.placementMode==reg::RailPlacementMode::Metro,tuning->metroBridgeLift);
        for (unsigned ribbon=0;ribbon<3;++ribbon) {
            auto output=layer(descriptors,surfaces.ballast.normal,"rail_ballast_"+std::to_string(ribbon),SurfaceShaderProfile::RailBallast);
            const auto n=normalize({tuning->ballastSlopeNormal[0],tuning->ballastSlopeNormal[1],tuning->ballastSlopeNormal[2]});
            for (const float z:stations) {
                for (unsigned edge=0;edge<2;++edge) {
                    const auto& p=shape[ribbon*2+edge];
                    const bool right=p.point==geo::Point::RightEdge||p.point==geo::Point::RightSlope;
                    const bool slope=p.point==geo::Point::RightSlope||p.point==geo::Point::LeftSlope;
                    const float x=(right?1.f:-1.f)*half_width*(slope?tuning->ballastToeFactor:1.f);
                    const float y=slope?(form==geo::Form::Ground?profile.ballastEdgeHeightMeters:track_height-height_offset+profile.ballastEdgeHeightMeters)
                        :(right?lateral.right:lateral.left)-height_offset+profile.ballastHeightMeters;
                    output.vertices.push_back(vertex(x,y,z,p.u,(z+length*.5f)*(rail?rail->textureVScale:bridge->textureVScale),
                        ribbon==0?geo::V3{0,1,0}:geo::V3{ribbon==1?n.x:-n.x,n.y,n.z},{0,0,1}));
                }
                join_strip(output,ribbon!=0);
            }
            if (ribbon==0) {
                if (sleepers_on) {auto flat=output;flat.id="rail_sleeper_ribbon";flat.material_path=descriptors.asset(surfaces.sleepers.normal).absolutePath;
                    flat.material_is_texture=descriptors.asset(surfaces.sleepers.normal).kind==reg::AssetKind::Texture;flat.shader_profile=SurfaceShaderProfile::RailRibbon;result.layers.push_back(std::move(flat));}
                if (rails_on) {auto flat=output;flat.id="rail_flat_ribbon";flat.material_path=descriptors.asset(surfaces.rail.normal).absolutePath;
                    flat.material_is_texture=descriptors.asset(surfaces.rail.normal).kind==reg::AssetKind::Texture;flat.shader_profile=SurfaceShaderProfile::RailRibbon;result.layers.push_back(std::move(flat));}
            }
            result.layers.push_back(std::move(output));
        }
    }
    if (sleepers_on) {
        const auto spacing=geo::SleeperSpacing((rail?rail->sleeperDistanceMeters:bridge->sleeperDistanceMeters).value_or(profile.sleeperDistanceMeters.value_or(0)));
        if (!spacing||surfaces.sleeperMeshes.empty()) throw std::runtime_error("Rail sleeper model or spacing unavailable.");
        float carry=tuning->sleeperStart;std::size_t index=0;
        for (std::size_t i=1;i+1<stations.size();++i) {
            auto walk=geo::BeginSleepers(carry,stations[i+1]-stations[i],*spacing);float station{};
            while (geo::NextSleeper(walk,station)) {
                const auto mesh=surfaces.sleeperMeshes[geo::SleeperVariant(index,surfaces.sleeperMeshes.size())];
                auto instance=descriptors.model(mesh,"rail_sleeper_"+std::to_string(index++),0,track_height-height_offset+profile.sleeperHeightMeters,stations[i]+station);
                instance.shader_profile=ModelShaderProfile::Sleeper;
                result.accessories.push_back(std::move(instance));
            }
            carry=geo::SleeperCarry(walk);
        }
    }
    const auto power=static_cast<rules::PowerMode>(rail?rail->powerMode:bridge->powerMode);
    const auto mast_tuning=geo::LoadMastTuning("viewer.rail.catenary");
    const auto cadence=mast_tuning?geo::CadenceOf(profile.catenaryDistanceMeters,profile.sampleDistanceMeters,mast_tuning->firstFraction):std::nullopt;
    if (cadence&&profile.catenaryOffsetMeters&&*profile.catenaryOffsetMeters>0&&
        (structures::WantsMasts(power,form)||structures::WantsWire(power,form))) {
        std::vector<core::Vec3> samples;
        for (const float z:stations) samples.push_back({0,course_height,z});
        const auto masts=structures::PlanMasts({samples,cadence->everySamples,cadence->firstSample,*profile.catenaryOffsetMeters},{});
        const auto selector=profile.assetSelectors.find(L"CATANARY_SET");
        const auto* record=selector==profile.assetSelectors.end()?nullptr:catalogue.registry->Find(L"rail_catenary",selector->second);
        const auto* appearance=record?record->ResolveAppearance():nullptr;
        const auto* pole=appearance&&appearance->pole?&*appearance->pole:nullptr;
        const auto attachment=[&](const wchar_t* name)->std::optional<geo::V3>{
            if (pole) for (const auto& point:pole->wires) if (point.wire==name) return geo::V3{point.offset.x,point.offset.y,point.offset.z};
            return std::nullopt;
        };
        const auto lower=attachment(L"lower"),upper=attachment(L"upper");
        const bool wire_on=structures::WantsWire(power,form)&&lower&&upper&&!disabled(*catalogue.registry,profile,L"WIRE_MATERIAL",L"rail_wires");
        auto wire=wire_on?layer(descriptors,surfaces.wire.normal,"rail_catenary_wire",SurfaceShaderProfile::RailWire,false):RoadPreviewLayer{};
        for (std::size_t i=0;i<masts.size();++i) {
            const auto& mast=masts[i];const float yaw=geo::MastRecordYaw(mast.yaw,mast.side,mast_tuning->rightYawAdd);
            if (structures::WantsMasts(power,form)) result.accessories.push_back(descriptors.model(surfaces.pole,"rail_mast_"+std::to_string(i),mast.position.x,mast.position.y,mast.position.z,yaw*180/pi));
            if (wire_on) {
                for (const auto& v:geo::WireStrip(static_cast<std::uint32_t>(i),*lower,*upper))
                    wire.vertices.push_back(vertex(mast.position.x+std::cos(yaw)*v.local.x+std::sin(yaw)*v.local.z,
                        mast.position.y+v.local.y,mast.position.z-std::sin(yaw)*v.local.x+std::cos(yaw)*v.local.z,v.u,v.v,geo::WireNormal(),geo::WireTangent()));
                join_strip(wire);
            }
        }
        if (!wire.indices.empty()) result.layers.push_back(std::move(wire));
    }
    if (profile.placementMode==reg::RailPlacementMode::Metro) {
        append_metro(result,descriptors,profile,form,course_height,stations,media_root);
        if (!structures::WantsMasts(power,form)&&!structures::WantsWire(power,form))
            for (const auto index:geo::HolderSamples(static_cast<std::int32_t>(stations.size()-2),tuning->holderFirstSample,tuning->holderStep))
                if (surfaces.pole) result.accessories.push_back(descriptors.model(surfaces.pole,"rail_holder_"+std::to_string(index),0,course_height,stations[static_cast<std::size_t>(index)+1]));
    }
    if (rail&&rail->tunnel) append_tube(result,descriptors,*rail,course_height,stations,profile.sampleDistanceMeters);
    append_rail_structures(result,definition,profile,descriptors,course_height,length);
    if (result.layers.empty()&&result.accessories.empty()) throw std::runtime_error("Rail definition has no enabled geometry.");
    if (result.accessories.size()>4096) throw std::runtime_error("Rail model count exceeds the viewer limit.");
    return result;
}
}
