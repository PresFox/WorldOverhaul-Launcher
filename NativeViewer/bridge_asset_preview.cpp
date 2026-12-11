#include "bridge_asset_preview.h"
#include "preview_nmf_validation.h"
#include "registry/offline_content.h"
#include "builder/core/builder_constants.h"
#include "builder/roads/bridge_piece_fit.h"
#include "builder/roads/bridge_side_placement.h"
#include "builder/roads/structure_plan.h"
#include "builder/roads/structure_records.h"
#include <cmath>
#include <mutex>
#include <stdexcept>

namespace native_viewer {
namespace {
namespace constants=wo_infrastructure::builder::builder_core::constants;
namespace fit=wo_infrastructure::builder::segment_ownership::bridge_piece_fit;
namespace side=wo_infrastructure::rendering::managed_roads;
namespace road=wo_infrastructure::builder::road_builder;
namespace sp=road::structure_plan;
namespace sr=wo_infrastructure::builder::road_builder::structure_records;
namespace reg=wo_infrastructure::registry;

thread_local const constants::Table* active_constants{};
const constants::Table* current_constants() noexcept {return active_constants;}
std::mutex preparation_mutex;

class Terrain final : public sp::TerrainSource {
public:
    explicit Terrain(const std::function<float(float,float)>& height):height_(height) {}
    float TerrainHeight(float x,float z) const noexcept override {return height_(x,z);}
private:
    const std::function<float(float,float)>& height_;
};

struct MeshGeometry {
    sp::MeshBounds bounds;
    std::vector<fit::LocalBox> parts;
};

std::optional<MeshGeometry> read_geometry(const std::optional<ModelInstanceState>& asset) {
    if (!asset) return std::nullopt;
    const auto path=std::filesystem::u8path(asset->model);
    MeshGeometry mesh;
    for (const auto& part:read_preview_nmf_parts(path)) {
        if (asset->mesh_part!=-1 && asset->mesh_part!=part.index) continue;
        const auto& lo=part.minimum;
        const auto& hi=part.maximum;
        if (mesh.parts.empty()) mesh.bounds={{lo.x,lo.y,lo.z},{hi.x,hi.y,hi.z}};
        else {
            auto& [minimum,maximum]=mesh.bounds;
            minimum={std::min(minimum.x,lo.x),std::min(minimum.y,lo.y),std::min(minimum.z,lo.z)};
            maximum={std::max(maximum.x,hi.x),std::max(maximum.y,hi.y),std::max(maximum.z,hi.z)};
        }
        mesh.parts.push_back({lo,hi});
    }
    if (mesh.parts.empty()) throw std::runtime_error("Bridge asset requires drawable NMF bounds: "+asset->model);
    return mesh;
}

side::BridgePoint point(const road::Vec3& v) {return {v.x,v.y,v.z};}
side::BridgePoint point(const SceneVector& v) {return {v.x,v.y,v.z};}

struct FitInstances {
    std::vector<fit::FitPiece> pieces;
    std::vector<std::size_t> indices;

    std::size_t add(std::size_t index,const ModelInstanceState& instance,const MeshGeometry& mesh,
        const road::Vec3& direction,std::size_t deck=fit::NoDeck) {
        fit::FitPiece piece;
        piece.origin=point(instance.position);
        const float h=std::hypot(direction.x,direction.z);
        const float c=direction.z/h,s=direction.x/h;
        const float mirror=instance.mirror_x?-1.f:1.f;
        piece.axisX={mirror*c,0,-mirror*s};
        piece.axisY={-s*direction.y,h,-c*direction.y};
        const auto z=point(direction*instance.axis_scale.z);
        piece.axisZ=z;
        piece.parts=mesh.parts;
        piece.deck=deck;
        indices.push_back(index);
        pieces.push_back(std::move(piece));
        return pieces.size()-1;
    }
    void apply(std::vector<ModelInstanceState>& instances,float native_stretch) const {
        fit::FitOptions options;
        options.nativeStretch=native_stretch;
        const auto report=fit::FitBridgePieces(pieces,options);
        for (std::size_t i=0;i<report.pieces.size();++i) {
            const auto& piece=report.pieces[i];
            if (!piece.changed) continue;
            auto& target=instances[indices[i]];
            const auto& position=piece.refit.position;
            target.position={position.x,position.y,position.z};
            target.axis_scale.z=piece.refit.scale.z;
        }
    }
};

std::vector<road::Vec3> bridge_course(const BridgeAssetPlacement& request,float sample_distance,float deck_y) {
    const float half=request.half_length;
    const float radius=std::max(half*2.f,request.minimum_radius.value_or(0.f));
    const float half_angle=request.curved_alignment?std::asin(half/radius):0.f;
    const float length=request.curved_alignment?2.f*half_angle*radius:2.f*half;
    const float count=std::ceil(length/sample_distance);
    if (count>4096) throw std::invalid_argument("Bridge asset course has too many samples.");
    const auto intervals=std::max(2u,static_cast<unsigned>(count));
    std::vector<road::Vec3> points;
    points.reserve(intervals+1);
    for (unsigned index=0;index<=intervals;++index) {
        const float t=static_cast<float>(index)/intervals;
        const float angle=std::lerp(-half_angle,half_angle,t);
        // Stable form of radius * (cos(angle) - cos(half_angle)).
        const float x=request.curved_alignment?
            2.f*radius*std::sin((half_angle+angle)*.5f)*std::sin((half_angle-angle)*.5f):0.f;
        const float z=request.curved_alignment?radius*std::sin(angle):std::lerp(-half,half,t);
        points.push_back({x,deck_y,z});
    }
    points.front()={0,deck_y,-half};
    points.back()={0,deck_y,half};
    return points;
}
}

std::vector<ModelInstanceState> place_road_bridge_asset(const BridgeAssetPlacement& preview,
    const std::filesystem::path& builder_constants_file,const std::function<float(float,float)>& terrain_height) {
    if (preview.curved_alignment?!preview.secondary:!preview.primary) return {};
    validate_bridge_asset_terrain({preview.half_length,preview.bank_elevation});
    if (!terrain_height || !std::isfinite(preview.surface_vertical_offset) ||
        (preview.minimum_radius && (!std::isfinite(*preview.minimum_radius) || *preview.minimum_radius<=0.f)) ||
        (preview.allow_merge && preview.side_offsets.size()!=2))
        throw std::invalid_argument("Invalid bridge asset preview dimensions or side offsets.");

    const std::lock_guard lock(preparation_mutex);
    auto values=constants::Defaults();
    std::vector<reg::RegistryIssue> issues;
    if (!builder_constants_file.empty())
        for (const auto& entry:reg::ReadBuilderConstantOverrides(builder_constants_file,issues))
            if (const auto key=constants::Find(reg::OfflineUtf8(entry.key))) values.Set(*key,entry.value);
    active_constants=&values;
    constants::SetProvider(&current_constants,nullptr);
    struct Reset {~Reset(){constants::SetProvider(nullptr,nullptr);active_constants=nullptr;}} reset;
    const auto get=[&](constants::Key key) {
        const auto value=values.Get(key);
        if (!value || !std::isfinite(*value)) throw std::runtime_error("Missing bridge asset builder constant.");
        return static_cast<float>(*value);
    };
    const float offset=get(constants::Key::ROAD_STRUCTURE_VERTICAL_OFFSET);
    const float sample_distance=get(constants::Key::ROAD_STRUCTURE_SAMPLE_DISTANCE);
    if (!(sample_distance>0.f)) throw std::invalid_argument("Bridge sample distance must be positive.");

    sp::StructureInputs inputs;
    inputs.pillarDistanceMeters=preview.pillar_distance;
    inputs.pillarSpacingMeters=preview.pillar_spacing;
    inputs.pillarEndClearanceMeters=preview.pillar_end_clearance;
    inputs.deckVerticalOffsetMeters=preview.deck_vertical_offset;
    inputs.curvedAlignment=preview.curved_alignment;
    inputs.hasEndPiece=preview.secondary.has_value();
    const auto primary=read_geometry(preview.primary);
    const auto secondary_deck=read_geometry(preview.secondary);
    const auto pillar=read_geometry(preview.pillar);
    if (primary) inputs.primaryBounds=primary->bounds;
    if (secondary_deck) inputs.secondaryBounds=secondary_deck->bounds;
    if (pillar) inputs.pillarBounds=pillar->bounds;
    if (inputs.primaryBounds)
        inputs.primarySpanLengthMeters=inputs.primaryBounds->maximum.z-inputs.primaryBounds->minimum.z;
    if (inputs.curvedAlignment) inputs.pillarSampleCadence=sp::SampleCadence{2,5};
    else {
        inputs.nativeConditionalEndExclusion=true;
        inputs.nativeConditionalEndExclusionMeters=10.f;
        inputs.nativeObstructionRetryMeters=5.f;
    }

    sp::StructureRequest request;
    request.key=1;
    request.manager=0;
    request.familyHeightOffsetMeters=offset;
    request.inputs=inputs;
    const auto& deck_bounds=*(preview.curved_alignment?inputs.secondaryBounds:inputs.primaryBounds);
    request.course.halfWidthMeters=(deck_bounds.maximum.x-deck_bounds.minimum.x)*.5f;
    const float deck_y=preview.bank_elevation+offset;
    request.course.samples=bridge_course(preview,sample_distance,deck_y);
    for (auto& end:request.ends) {
        end.kind=sp::EndKind::NetworkPiece;
        end.groundSurfaceY=preview.bank_elevation;
        end.attachedY=deck_y;
    }

    const auto plan=sp::PlanStructure(request,{},Terrain(terrain_height));
    if (!plan.valid) throw std::runtime_error(std::string("Bridge asset placement failed: ")+
        (plan.refusal&&plan.refusal->reason?plan.refusal->reason:"unknown"));
    const auto records=sr::Build(plan,inputs);
    if (!plan.records.empty()&&records.empty()) throw std::runtime_error("Bridge asset record generation failed.");

    std::vector<side::BridgePoint> centerline;
    for (const auto& p:plan.deckSamples) centerline.push_back(point(p));
    std::vector<ModelInstanceState> instances;
    FitInstances fit_instances;
    const bool smooth=preview.curved_alignment&&preview.smooth_curves;
    const auto side_secondary=smooth&&preview.allow_merge?read_geometry(preview.secondary_side):std::nullopt;
    for (const auto& record:records) {
        const bool secondary=record.mesh==sr::Mesh::Secondary;
        const auto& asset=record.mesh==sr::Mesh::Pillar?preview.pillar:secondary?preview.secondary:preview.primary;
        if (!asset) continue;
        const auto& direction=record.direction;
        const float horizontal=std::hypot(direction.x,direction.z);
        const float yaw=std::atan2(direction.x,direction.z);
        const auto append=[&](const ModelInstanceState& prototype,const side::BridgePoint& position) {
            auto& instance=instances.emplace_back(prototype);
            instance.id=prototype.id+"-"+std::to_string(instances.size());
            instance.position={position.x,position.y,position.z};
            instance.rotation={-std::atan2(direction.y,horizontal),yaw,0};
            instance.scale=1.f;
            instance.axis_scale={1.f,1.f,record.scale.z};
        };
        auto origin=point(record.position);
        origin.y-=preview.surface_vertical_offset;
        append(*asset,origin);
        std::size_t parent=fit::NoDeck;
        if (smooth&&record.tag==0&&secondary)
            parent=fit_instances.add(instances.size()-1,instances.back(),*secondary_deck,direction);
        const auto& wall=secondary?preview.secondary_side:preview.primary_side;
        if (record.tag!=0 || !preview.allow_merge || !wall) continue;

        // Native A-end reversal changes model orientation, but never changes
        // which side of the A-to-B course receives the authored lateral offset.
        side::BridgePoint forward{};
        if (!side::BridgeForwardAt(centerline,origin,forward))
            throw std::runtime_error("Cannot determine the bridge wall course direction.");
        const side::BridgePoint unit_x{origin.x+std::cos(yaw),origin.y,origin.z-std::sin(yaw)};
        for (const float lateral:preview.side_offsets) {
            side::BridgePoint position{};
            if (!side::BridgeSidePosition(origin,unit_x,origin,forward,lateral,position))
                throw std::runtime_error("Invalid bridge wall offset.");
            append(*wall,position);
            if (parent!=fit::NoDeck&&side_secondary)
                fit_instances.add(instances.size()-1,instances.back(),*side_secondary,direction,parent);
        }
    }
    if (smooth) fit_instances.apply(instances,get(constants::Key::BRIDGE_CURVED_SECTION_STRETCH));
    return instances;
}

}
