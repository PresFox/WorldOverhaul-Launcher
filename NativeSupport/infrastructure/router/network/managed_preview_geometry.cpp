#include "router/network/managed_preview_geometry.h"
#include "builder/core/builder_constants.h"
#include "builder/roads/bridge_merge_policy.h"
#include "builder/roads/managed_definition_facts.h"
#include "builder/roads/placement_diagnostics.h"
#include "rendering/marker_clearance_dependents.h"

#include <algorithm>
#include <cmath>
#include <iterator>
#include <map>
#include <optional>
#include <set>

namespace wo_infrastructure::traffic::managed_network::preview_geometry {
namespace {

const ManagedRenderLayer* FindLaneLayer(const ManagedSegmentContent& content,
    const std::uint32_t lane, const ManagedRenderLayerKind kind,
    std::size_t ordinal = 0) noexcept {
    const auto found = std::find_if(content.renderLayers.begin(),
        content.renderLayers.end(), [&](const auto& layer) {
            return layer.kind == kind &&
                std::find(layer.sourceLaneIndices.begin(),
                    layer.sourceLaneIndices.end(), lane) !=
                    layer.sourceLaneIndices.end() && ordinal-- == 0;
        });
    return found == content.renderLayers.end() ? nullptr : &*found;
}

bool RibbonVertices(const std::vector<ManagedFloat3>& centerline,
    const float widthMeters, const float longitudinalRepeatMeters,
    const float verticalOffset,
    std::vector<rendering::c3d_geometry::NativeInfrastructureVertex>& output) {
    output.clear();
    // ROAD_JUNCTION_RIBBON_LIFT: the junction lane ribbons and the approach overlay ribbons lie this far above the surface.
    const auto ribbonLift = builder::builder_core::constants::RequireFloat(
        builder::builder_core::constants::Key::ROAD_JUNCTION_RIBBON_LIFT, "managed_network_runtime");
    if (!ribbonLift || centerline.size() < 2 || !std::isfinite(widthMeters) ||
        widthMeters <= 0.0f || !std::isfinite(longitudinalRepeatMeters) ||
        longitudinalRepeatMeters <= 0.0f) return false;
    output.reserve(centerline.size() * 2);
    float distance{};
    for (std::size_t index = 0; index < centerline.size(); ++index) {
        const auto previous = index ? index - 1 : index;
        const auto next = index + 1 < centerline.size() ? index + 1 : index;
        float tx = centerline[next].x - centerline[previous].x;
        float tz = centerline[next].z - centerline[previous].z;
        const float length = std::hypot(tx, tz);
        if (!std::isfinite(length) || length <= 0.0001f) return false;
        tx /= length;
        tz /= length;
        const float nx = -tz;
        const float nz = tx;
        if (index) distance += std::hypot(
            centerline[index].x - centerline[index - 1].x,
            centerline[index].z - centerline[index - 1].z);
        for (const float side : {-0.5f, 0.5f}) {
            rendering::c3d_geometry::NativeInfrastructureVertex vertex;
            vertex.position = {
                centerline[index].x + nx * widthMeters * side,
                centerline[index].y + verticalOffset + *ribbonLift,
                centerline[index].z + nz * widthMeters * side};
            vertex.normal = {0.0f, 1.0f, 0.0f};
            vertex.tangent = {tx, 0.0f, tz};
            vertex.surface = {side + 0.5f,
                distance / longitudinalRepeatMeters, 1.0f};
            output.push_back(vertex);
        }
    }
    return output.size() >= 4;
}

bool SurfaceVertices(const ManagedJunctionSurface& surface,
    const float verticalOffset,
    std::vector<rendering::c3d_geometry::NativeInfrastructureVertex>& output) {
    output.clear();
    // ROAD_JUNCTION_SURFACE_LIFT and ROAD_JUNCTION_SURFACE_TEXTURE_SIZE (the fill texture repeats every that many metres).
    const auto surfaceLift = builder::builder_core::constants::RequireFloat(
        builder::builder_core::constants::Key::ROAD_JUNCTION_SURFACE_LIFT, "managed_network_runtime");
    const auto textureSize = builder::builder_core::constants::RequireFloat(
        builder::builder_core::constants::Key::ROAD_JUNCTION_SURFACE_TEXTURE_SIZE, "managed_network_runtime");
    if (!surfaceLift || !textureSize || !(*textureSize > 0.0f) || surface.boundary.size() < 3) return false;
    const float textureScale = 1.0f / *textureSize;
    const auto vertex = [&](const ManagedFloat3& point) {
        rendering::c3d_geometry::NativeInfrastructureVertex value;
        value.position = {point.x, point.y + verticalOffset + *surfaceLift, point.z};
        value.normal = {0.0f, 1.0f, 0.0f};
        value.tangent = {1.0f, 0.0f, 0.0f};
        value.surface = {point.x * textureScale, point.z * textureScale, 1.0f};
        return value;
    };
    const auto appendTriangle = [&](const ManagedFloat3& a,
        const ManagedFloat3& b, const ManagedFloat3& c) {
        const auto first = vertex(a);
        auto second = vertex(b);
        auto third = vertex(c);
        if (output.empty()) {
            output.push_back(first);
            output.push_back(second);
            output.push_back(third);
            return;
        }
        const std::size_t visibleTriangle = output.size() + 2;
        if (visibleTriangle & 1u) std::swap(second, third);
        output.push_back(output.back());
        output.push_back(first);
        output.push_back(first);
        output.push_back(second);
        output.push_back(third);
    };
    if (surface.triangleIndices.size() % 3) return false;
    for (std::size_t index = 0; index < surface.triangleIndices.size();
         index += 3) {
        const auto a = surface.triangleIndices[index];
        const auto b = surface.triangleIndices[index + 1];
        const auto c = surface.triangleIndices[index + 2];
        if (a >= surface.boundary.size() || b >= surface.boundary.size() ||
            c >= surface.boundary.size()) return false;
        appendTriangle(surface.boundary[a], surface.boundary[b],
            surface.boundary[c]);
    }
    return output.size() >= 3;
}

bool ApproachVertices(const ManagedJunctionApproachSurface& surface,
    const ManagedSegmentContent& content, const ManagedRenderLayer& layer,
    const float height, std::vector<rendering::c3d_geometry::NativeInfrastructureVertex>& output) {
    output.clear();
    if (surface.left.size() < 2 || surface.left.size() != surface.right.size() ||
        content.centerline.size() < 2 || layer.longitudinalRepeatMeters <= 0) return false;
    const float station = std::clamp(surface.cutStation, 0.0f,
        static_cast<float>(content.centerline.size()-1));
    const auto lower = static_cast<std::size_t>(station);
    float originalDistance{};
    for (std::size_t i=1; i<=lower; ++i)
        originalDistance += std::hypot(content.centerline[i].x-content.centerline[i-1].x,
            content.centerline[i].z-content.centerline[i-1].z);
    if (lower+1 < content.centerline.size())
        originalDistance += (station-static_cast<float>(lower)) * std::hypot(
            content.centerline[lower+1].x-content.centerline[lower].x,
            content.centerline[lower+1].z-content.centerline[lower].z);
    float distance{};
    for (std::size_t i=0; i<surface.left.size(); ++i) {
        if (i) distance += std::hypot(surface.overlayCenterline[i].x-surface.overlayCenterline[i-1].x,
            surface.overlayCenterline[i].z-surface.overlayCenterline[i-1].z);
        const auto next=std::min(i+1,surface.left.size()-1), previous=i ? i-1 : i;
        float tx=surface.overlayCenterline[next].x-surface.overlayCenterline[previous].x;
        float tz=surface.overlayCenterline[next].z-surface.overlayCenterline[previous].z;
        const float length=std::hypot(tx,tz);
        if (length<=0.00001f) return false;
        tx/=length;tz/=length;
        // Original roads use longitudinal distance as texture V in C3D.
        const float direction=surface.segmentSide==ManagedEndpointSide::A ? -1.0f : 1.0f;
        for (int side=0; side<2; ++side) {
            const auto& point=side ? surface.right[i] : surface.left[i];
            rendering::c3d_geometry::NativeInfrastructureVertex vertex;
            vertex.position={point.x,point.y+height,point.z};
            vertex.normal={0,1,0};
            vertex.tangent={tx*direction,0,tz*direction};
            vertex.surface={surface.segmentSide==ManagedEndpointSide::A ?
                static_cast<float>(1-side) : static_cast<float>(side),
                (originalDistance+direction*distance)/layer.longitudinalRepeatMeters +
                    (layer.sourceGeometry ? layer.sourceGeometry->longitudinalTexturePhase : 0.0f),1};
            output.push_back(vertex);
        }
    }
    // Fix triangle-strip winding without changing UVs or the sample ordering.
    for (std::size_t i=0; i+3<output.size(); i+=2) {
        const auto& a=output[i].position;const auto& b=output[i+1].position;
        const auto& c=output[i+2].position;
        const float cross=(b[0]-a[0])*(c[2]-a[2])-(b[2]-a[2])*(c[0]-a[0]);
        if (std::abs(cross)<0.000001f) continue;
        if (cross>0) for (std::size_t j=0;j<output.size();j+=2) std::swap(output[j],output[j+1]);
        break;
    }
    if(surface.mouthBoundary.size()>2) {
        // Replace the final quad with a fan whose receiving edge follows every
        // native strip knot. Two endpoints alone would leave a curved sliver.
        auto left=output[output.size()-2],right=output.back();
        if(std::hypot(left.position[0]-surface.left.back().x,left.position[2]-surface.left.back().z)>.001f)std::swap(left,right);
        output.resize(output.size()-2);
        auto anchor=output[output.size()-2],previous=output.back();
        if(std::hypot(anchor.position[0]-surface.left[surface.left.size()-2].x,
                anchor.position[2]-surface.left[surface.left.size()-2].z)>.001f)std::swap(anchor,previous);
        const auto axis=surface.right.back();const auto origin=surface.left.back();
        const float dx=axis.x-origin.x,dz=axis.z-origin.z,length2=dx*dx+dz*dz;
        if(length2<=.000001f)return false;
        for(auto p=surface.mouthBoundary.rbegin();p!=surface.mouthBoundary.rend();++p) {
            const float f=std::clamp(((p->x-origin.x)*dx+(p->z-origin.z)*dz)/length2,0.f,1.f);
            auto vertex=left;vertex.position={p->x,p->y+height,p->z};
            for(unsigned i=0;i<3;++i)vertex.surface[i]=left.surface[i]*(1-f)+right.surface[i]*f;
            auto second=previous,third=vertex;
            const auto& a=anchor.position;const auto& b=second.position;const auto& c=third.position;
            const float cross=(b[0]-a[0])*(c[2]-a[2])-(b[2]-a[2])*(c[0]-a[0]);
            if(std::abs(cross)>.000001f) {
                if(cross>0)std::swap(second,third);
                if((output.size()+2)&1u)std::swap(second,third);
                output.push_back(output.back());output.push_back(anchor);output.push_back(anchor);output.push_back(second);output.push_back(third);
            }
            previous=vertex;
        }
    }
    for(std::size_t i=0;i+2<surface.mergeFillTriangles.size();i+=3) {
        auto a=output.front(),b=a,c=a;
        const auto origin=surface.overlayCenterline.front();
        const auto next=surface.overlayCenterline[1];
        const float length=std::hypot(next.x-origin.x,next.z-origin.z);
        if(length<.000001f)return false;
        const float tx=(next.x-origin.x)/length,tz=(next.z-origin.z)/length;
        unsigned k{};
        for(auto* v:{&a,&b,&c}) {
            const auto p=surface.mergeFillTriangles[i+k++];
            v->position={p.x,p.y+height,p.z};
            const float dx=p.x-origin.x,dz=p.z-origin.z;
            v->surface[0]+=(dx*(-tz)+dz*tx)/std::max(.001f,layer.widthMeters);
            v->surface[1]+=(dx*tx+dz*tz)/layer.longitudinalRepeatMeters;
        }
        const float cross=(b.position[0]-a.position[0])*(c.position[2]-a.position[2])-
            (b.position[2]-a.position[2])*(c.position[0]-a.position[0]);
        if(std::abs(cross)<.000001f)continue;
        if(cross>0)std::swap(b,c);
        if((output.size()+2)&1u)std::swap(b,c);
        output.push_back(output.back());output.push_back(a);output.push_back(a);output.push_back(b);output.push_back(c);
    }
    return true;
}

bool ExpandRenderBounds(std::vector<ManagedJunctionBounds>& bounds,
    const ManagedJunctionId junctionId,
    const std::vector<rendering::c3d_geometry::NativeInfrastructureVertex>& vertices) {
    const auto found = std::find_if(bounds.begin(), bounds.end(),
        [junctionId](const auto& value) {
            return value.junctionId == junctionId;
        });
    if (found == bounds.end() || vertices.empty()) return false;
    for (const auto& vertex : vertices) {
        const ManagedFloat3 point{vertex.position[0], vertex.position[1],
            vertex.position[2]};
        if (!std::isfinite(point.x) || !std::isfinite(point.y) ||
            !std::isfinite(point.z)) return false;
        found->minimum.x = std::min(found->minimum.x, point.x);
        found->minimum.y = std::min(found->minimum.y, point.y);
        found->minimum.z = std::min(found->minimum.z, point.z);
        found->maximum.x = std::max(found->maximum.x, point.x);
        found->maximum.y = std::max(found->maximum.y, point.y);
        found->maximum.z = std::max(found->maximum.z, point.z);
    }
    return true;
}

// Failure filtering is shared even when the host has no quarantine observer.
void NoteJunctionRender(const std::vector<ManagedJunction>& evaluated,
    const std::vector<ManagedJunctionGeometryFailure>& failures,
    const ManagedNetworkSelectionIndex& index,bool record,RenderDiagnostics* diagnostics,
    std::set<ManagedJunctionId>& undrawn,const PreparationHooks& hooks) {
    if(hooks.noteJunctionRender) {
        hooks.noteJunctionRender(evaluated,failures,index,record,diagnostics,undrawn);
        return;
    }
    for(const auto& failure:failures) {
        if(failure.dropped&&!failure.benign) {
            undrawn.insert(failure.junctionId);
            if(diagnostics)++diagnostics->undrawn;
        }
        if(diagnostics)diagnostics->skippedApproaches+=failure.skippedApproaches.size();
    }
}
} // namespace

bool PrepareRenderContent(
    const std::vector<ManagedSegmentSnapshot>& sources,
    const ManagedJunctionNetworkPtr& junctions,
    PreparedRenderContent& result,
    const std::shared_ptr<const wo_infrastructure::registry::InfrastructureRegistry>& registry,
    ManagedJunctionRenderContentPtr previousRender,
    const std::vector<ManagedJunctionId>* selected,
    const std::vector<WorldSegmentId>* selectedRoads,
    const ManagedNetworkSelectionIndex* sharedIndex,
    RenderDiagnostics* diag,
    const PreparationHooks& hooks) noexcept {
    if (!junctions) return builder::placement_diagnostics::Fail("junction render network missing");
    // A failure not marked transient is deterministic: the caller quarantines it instead of retrying.
    const auto missing = [&](const char* reason) {
        if (diag) diag->transient = true;
        return builder::placement_diagnostics::Fail(reason);
    };
    try {
        ManagedJunctionGeometry geometry;
        std::optional<ManagedNetworkSelectionIndex> ownedIndex;
        if(!sharedIndex) {ownedIndex.emplace(sources,*junctions,true);sharedIndex=&*ownedIndex;}
        auto selection=sharedIndex->Select(selected,selectedRoads);
        const auto& live=selection.segments;
        std::vector<ManagedJunctionPolicySegment> geometrySegments;
        for(const auto& segment:live)geometrySegments.push_back({segment.id,segment.content});
        const auto& geometryNetwork=selection.geometry;
        auto& cutNetwork=selection.cuts;   // junctions that are not drawn are removed below
        // Road cut emission also sees lane merges whose contact reaches this
        // road across through nodes (bridge_B Part 1). Masking, paving, ramps,
        // the cut-road gate and the seams keep the incident cutNetwork.
        std::optional<ManagedJunctionNetwork> chainCutNetwork;
        if(!selection.laneMergeChains.junctions.empty()) {
            chainCutNetwork.emplace(cutNetwork);
            chainCutNetwork->junctions.insert(chainCutNetwork->junctions.end(),
                selection.laneMergeChains.junctions.begin(),selection.laneMergeChains.junctions.end());
        }
        auto& roadCutNetwork=chainCutNetwork?*chainCutNetwork:cutNetwork;
        // A partial rebuild still needs every adjoining surface that masks a
        // selected road. Cut neighbours need not be geometry publication owners.
        for (const auto& junction:cutNetwork.junctions)
            for (const auto& approach:junction.approaches) {
                if (std::any_of(geometrySegments.begin(),geometrySegments.end(),
                    [&](const auto& s){return s.id==approach.segmentId;})) continue;
                const auto found=sharedIndex->roads.find(approach.segmentId);
                if (found!=sharedIndex->roads.end())
                    geometrySegments.push_back(sharedIndex->segments[found->second]);
            }
        std::vector<WorldSegmentId> rampSegments;
        // Resolve only incident branches through the batch's existing index.
        // A partial rebuild can select just the receiver, retaining other ramps.
        if (registry) for (const auto& junction:cutNetwork.junctions)
            for (const auto& approach:junction.approaches) {
                if (approach.kind!=ManagedJunctionApproachKind::Branch) continue;
                const auto found=sharedIndex->roads.find(approach.segmentId);
                if (found==sharedIndex->roads.end()) continue;
                const auto& source=sharedIndex->segments[found->second];
                if (!source.content) continue;
                const auto& identity=source.content->definitionIdentity;
                if (builder::lane_attachment::IsBridgeRamp(registry->Find({identity.manager,identity.mainType,identity.subType})))
                    rampSegments.push_back(source.id);
            }
        // Each junction is built and validated alone: one that cannot be drawn is left out and
        // reported once, and an approach whose mouth cannot be built is left out of its junction.
        // Neither touches the other junctions or any road; only the call's own configuration
        // failures still fail it.
        const bool recordQuarantine=!diag||diag->quarantine;
        std::vector<ManagedJunctionGeometryFailure> geometryFailures;
        if (!BuildManagedJunctionGeometry(geometryNetwork, geometry, geometrySegments, &geometryFailures)) return builder::placement_diagnostics::Detail("junction geometry construction failed");
        // Junctions not drawn by this render (here or earlier): the roads are not cut for them.
        std::set<ManagedJunctionId> undrawn;
        NoteJunctionRender(geometryNetwork.junctions,geometryFailures,*sharedIndex,recordQuarantine,diag,undrawn,hooks);
        auto maskingSurfaces=geometry.approachSurfaces;
        // The adjoining junctions that mask a selected road are judged by the same function as their
        // own render (BuildManagedJunctionGeometry), so the road cut and the junction paving agree:
        // no hole where the junction is missing, no second paving where it is drawn.
        {
            ManagedJunctionNetwork adjoining;
            adjoining.revision=cutNetwork.revision;adjoining.registryGeneration=cutNetwork.registryGeneration;
            for (const auto& junction:cutNetwork.junctions) {
                if (std::any_of(geometryNetwork.junctions.begin(),geometryNetwork.junctions.end(),
                    [&](const auto& j){return j.id==junction.id;})) continue;
                // Quarantined with unchanged inputs: not recomputed for every road touching it.
                if (recordQuarantine && hooks.junctionQuarantined && hooks.junctionQuarantined(junction,*sharedIndex)) {
                    undrawn.insert(junction.id);
                    continue;
                }
                if (IsManagedReceivingRoadContinuation(junction) || !ExistingJunctionRoad(junction)) continue;
                adjoining.junctions.push_back(junction);
            }
            if (!adjoining.junctions.empty()) {
                ManagedJunctionGeometry adjoiningGeometry;
                std::vector<ManagedJunctionGeometryFailure> adjoiningFailures;
                if (!BuildManagedJunctionGeometry(adjoining,adjoiningGeometry,geometrySegments,&adjoiningFailures))
                    return builder::placement_diagnostics::Detail("adjoining junction paving preparation failed");
                NoteJunctionRender(adjoining.junctions,adjoiningFailures,*sharedIndex,recordQuarantine,diag,undrawn,hooks);
                maskingSurfaces.insert(maskingSurfaces.end(),
                    std::make_move_iterator(adjoiningGeometry.approachSurfaces.begin()),
                    std::make_move_iterator(adjoiningGeometry.approachSurfaces.end()));
            }
        }
        if (!undrawn.empty()) {
            const auto isUndrawn=[&](const auto& j){return undrawn.contains(j.id);};
            std::erase_if(cutNetwork.junctions,isUndrawn);
            if (chainCutNetwork) std::erase_if(chainCutNetwork->junctions,isUndrawn);
        }
        const auto appendApproach=[](const auto& surface,auto& triangles) {
            const auto append=[&](auto a,auto b,auto c){triangles.insert(triangles.end(),{a,b,c});};
            for(std::size_t i=1;i<surface.left.size();++i) {
                if(i+1==surface.left.size() && surface.mouthBoundary.size()>2) {
                    auto last=surface.right[i-1];
                    for(auto p=surface.mouthBoundary.rbegin();p!=surface.mouthBoundary.rend();++p) {
                        append(surface.left[i-1],last,*p);last=*p;
                    }
                } else {
                    append(surface.left[i-1],surface.right[i-1],surface.left[i]);
                    append(surface.right[i-1],surface.right[i],surface.left[i]);
                }
            }
        };
        const auto pavingFor=[&](WorldSegmentId id,ManagedJunctionId onlyJunction,bool replacement) {
            std::vector<ManagedFloat3> triangles;
            for(const auto& junction:cutNetwork.junctions) {
                if(onlyJunction && junction.id!=onlyJunction)continue;
                if(std::none_of(junction.approaches.begin(),junction.approaches.end(),[&](const auto& a){return a.segmentId==id;}))continue;
                const bool bridgeMerge=std::any_of(maskingSurfaces.begin(),maskingSurfaces.end(),
                    [&](const auto& s){return s.junctionId==junction.id && !s.mergeFillTriangles.empty();});
                if(!bridgeMerge)continue;
                for(const auto& s:maskingSurfaces)if(s.junctionId==junction.id) {
                    if(!replacement || s.sourceSegmentId!=id)appendApproach(s,triangles);
                    triangles.insert(triangles.end(),s.mergeFillTriangles.begin(),s.mergeFillTriangles.end());
                }
                for(const auto& receiver:junction.approaches) {
                    // The original ramp ribbon also overlaps the highway at
                    // shallow angles, beyond the replacement junction mouth.
                    if(receiver.segmentId==id)continue;
                    const auto found=std::find_if(geometrySegments.begin(),geometrySegments.end(),[&](const auto& s){return s.id==receiver.segmentId;});
                    if(found==geometrySegments.end() || !found->content)continue;
                    for(const auto& layer:found->content->renderLayers) {
                        const auto* source=layer.sourceGeometry.get();
                        if(!source || source->kind!=builder::geometry_probe::RoadProbeLayerKind::LaneSurface)continue;
                        const auto lane=std::find_if(found->content->lanes.begin(),found->content->lanes.end(),
                            [&](const auto& l){return l.definitionLaneIndex==source->sourceIndex;});
                        if(lane==found->content->lanes.end() || !(lane->capabilityBits &
                            static_cast<std::uint64_t>(ManagedLaneCapability::RoadVehicles|ManagedLaneCapability::Tram|ManagedLaneCapability::Trolley)))continue;
                        for(auto index:source->indices) {
                            const auto& p=source->vertices.at(index);triangles.push_back({p.x,p.y,p.z});
                        }
                    }
                }
            }
            return triangles;
        };
        const auto outerLine=[](const ManagedSegmentContent& content,const auto& layer) {
            if(layer.kind!=builder::geometry_probe::RoadProbeLayerKind::RoadLine)return false;
            float lo=std::numeric_limits<float>::infinity(),hi=-lo;
            for(const auto& lane:content.lanes)if(lane.capabilityBits & static_cast<std::uint64_t>(
                    ManagedLaneCapability::RoadVehicles|ManagedLaneCapability::Tram|ManagedLaneCapability::Trolley)) {
                lo=std::min(lo,lane.centerOffsetMeters-lane.widthMeters*.5f);
                hi=std::max(hi,lane.centerOffsetMeters+lane.widthMeters*.5f);
            }
            return IsManagedRoadEdgeLine(layer.centerOffsetMeters,layer.widthMeters,lo) ||
                IsManagedRoadEdgeLine(layer.centerOffsetMeters,layer.widthMeters,hi);
        };
        PreparedRenderContent prepared;
        auto& next=prepared.content;
        next = std::make_shared<ManagedJunctionRenderContent>();
        next->junctionRevision = junctions->revision;
        auto& meshes=prepared.meshes;
        meshes = std::make_shared<ManagedJunctionRenderMeshes>();
        next->meshes = meshes;
        meshes->bounds = geometry.bounds;
        std::vector<rendering::c3d_geometry::NativeInfrastructureVertex> vertices;
        for (const auto& segment : live) {
            if (selectedRoads && std::find(selectedRoads->begin(), selectedRoads->end(), segment.id) == selectedRoads->end()) continue;
            if (!segment.content) return missing("road cut source content missing");
            if (std::none_of(cutNetwork.junctions.begin(), cutNetwork.junctions.end(),
                    [&](const auto& junction) {
                        return std::any_of(junction.approaches.begin(), junction.approaches.end(),
                            [&](const auto& approach) { return approach.segmentId == segment.id; });
                    })) continue;
            meshes->roadCuts.emplace_back();
            const auto roadIndex=meshes->roadCuts.size()-1;
            auto& road=meshes->roadCuts.back();
            road.segmentId = segment.id;
            road.source = segment.content;
            const auto edgePaving=pavingFor(segment.id,0,false);
            const auto sidePaving=pavingFor(segment.id,0,true);
            if (!BuildManagedRoadRenderCuts(roadCutNetwork, segment.id, *segment.content,
                    builder::geometry_probe::RoadProbeLayerKind::LaneSurface, road.cuts))
                return builder::placement_diagnostics::Fail("lane surface cut calculation failed");
            std::vector<ManagedRoadCut> lineCuts;
            if (!BuildManagedRoadRenderCuts(roadCutNetwork, segment.id, *segment.content,
                    builder::geometry_probe::RoadProbeLayerKind::RoadLine, lineCuts)) return builder::placement_diagnostics::Fail("road marking cut calculation failed");
            std::vector<ManagedRoadCut> objectCuts;
            if (!BuildManagedRoadObjectCuts(roadCutNetwork,segment.id,*segment.content,objectCuts)) return builder::placement_diagnostics::Fail("road object cut calculation failed");
            std::vector<ManagedRoadCut> railingCuts;
            if (std::any_of(segment.content->repeatedObjects.begin(),segment.content->repeatedObjects.end(),
                    [](const auto& object){return object.bridgeSide!=ManagedBridgeSide::None;}) &&
                !BuildManagedBridgeRailingCuts(roadCutNetwork,segment.id,*segment.content,rampSegments,railingCuts))
                return builder::placement_diagnostics::Fail("bridge railing opening calculation failed");
            if(hooks.laneMergeDecisions)hooks.laneMergeDecisions(roadCutNetwork,segment.id,*segment.content,lineCuts,objectCuts,
                railingCuts,sidePaving);
            if (!BuildManagedRoadSeams(cutNetwork,segment.id,*segment.content,road.seams)) return builder::placement_diagnostics::Fail("road seam calculation failed");
            road.seamOnly=road.cuts.empty() && lineCuts.empty() && objectCuts.empty() && railingCuts.empty() &&
                edgePaving.empty() && sidePaving.empty();
            if (road.seamOnly && road.seams.empty()) {meshes->roadCuts.pop_back();continue;}
            // A new join must not re-upload every unchanged continuation in
            // the world. Immutable source content plus identical seam frames
            // retain the existing GPU resources and their source ownership.
            if (road.seamOnly && previousRender && previousRender->meshes) {
                const auto& cached=previousRender->meshes->roadCuts;
                const auto found=std::find_if(cached.begin(),cached.end(),[&](const auto& old) {
                    return old.seamOnly && old.segmentId==road.segmentId &&
                        old.source==road.source && old.seams==road.seams;
                });
                if (found!=cached.end()) {
                    road=*found;
                    continue;
                }
            }
            // P13 classifiers: Remove/Hide drop the piece as before. A narrowed
            // deck (X) or a trimmed wall (Z, one or two kept parts) is drawn
            // shortened by the renderer (EmitClonedRefit) instead of whole; it
            // stays excluded, so a refit failing its self-check draws nothing.
            for (const auto& object : segment.content->repeatedObjects) {
                const bool wall=object.bridgeSide!=ManagedBridgeSide::None;
                const auto railing=wall ? ClassifyLaneMergeRailingPiece(*segment.content,object,railingCuts) :
                    ManagedRailingTrim{};
                const auto deck=ClassifyLaneMergeDeck(*segment.content,object,objectCuts);
                const bool removed=wall ? railing.kind==ManagedRailingTrimKind::Remove :
                    IsManagedRoadObjectCut(*segment.content,object,objectCuts);
                if (removed || deck.kind==ManagedLaneMergeDeckTrimKind::Hide ||
                    ManagedBridgeSideTouchesPaving(*segment.content,object,sidePaving)) {
                    road.excludedObjects.push_back(object.id);
                    continue;
                }
                if (railing.kind==ManagedRailingTrimKind::Trim && railing.count) {
                    for (std::size_t i=0;i<railing.count && i<railing.keep.size();++i)
                        road.refitObjects.push_back({object.id,ManagedPieceAxis::Z,railing.keep[i][0],railing.keep[i][1]});
                    road.excludedObjects.push_back(object.id);
                } else if (deck.kind==ManagedLaneMergeDeckTrimKind::Narrow) {
                    road.refitObjects.push_back({object.id,ManagedPieceAxis::X,deck.xMin,deck.xMax});
                    road.excludedObjects.push_back(object.id);
                }
            }
            for (const auto& cut : lineCuts) road.lineCutRanges.push_back({cut.beginMeters,cut.endMeters});
            for (const auto& layer : segment.content->renderLayers) {
                ManagedRoadCutLayer cut;
                // A transient preview's one-way arrows (managed_road_content.cpp, BuildOneWayPreview) are marking layers
                // with no probe geometry to cut: drawn as built, so a one-way preview can join a junction.
                if (!layer.sourceGeometry && layer.kind == ManagedRenderLayerKind::RoadMarking) {
                    cut.useOriginal = true;
                    road.layers.push_back(std::move(cut));
                    continue;
                }
                if (!layer.sourceGeometry) return builder::placement_diagnostics::Fail("road cut layer has no source geometry");
                const auto isLine=layer.sourceGeometry->kind==builder::geometry_probe::RoadProbeLayerKind::RoadLine;
                std::vector<ManagedRoadCut> alignedLineCuts;
                const auto& identity=segment.content->definitionIdentity;
                // ROAD_BRIDGE_EDGE_LINE_MOUTH_ALIGN: the edge-line cuts of a bridge definition (registry form Bridge) align
                // to the junction mouths.
                const auto mouthAlign=builder::builder_core::constants::RequireSwitch(
                    builder::builder_core::constants::Key::ROAD_BRIDGE_EDGE_LINE_MOUTH_ALIGN,"managed_network_runtime");
                if (!mouthAlign) return builder::placement_diagnostics::Fail("bridge edge line alignment constant missing");
                const bool bridgeLine=isLine && *mouthAlign && identity.manager==0 && IsManagedBridgeDefinition(identity);
                if (bridgeLine && !AlignManagedRoadLineCuts(*layer.sourceGeometry,
                        geometry.approachSurfaces,lineCuts,alignedLineCuts))
                    return builder::placement_diagnostics::Fail("bridge edge line mouth alignment failed");
                const auto& layerCuts = bridgeLine ? alignedLineCuts : isLine ? lineCuts : road.cuts;
                if (isLine) for (const auto& applied : layerCuts)
                    road.appliedLineRanges.push_back({applied.beginMeters,applied.endMeters});
                const bool maskEdge=!edgePaving.empty() && outerLine(*segment.content,*layer.sourceGeometry);
                if (layerCuts.empty() && road.seams.empty() && !maskEdge) {
                    // road.source retains ownership of the original GPU resource.
                    cut.useOriginal = true;
                    road.layers.push_back(std::move(cut));
                    continue;
                }
                builder::geometry_probe::RoadProbeLayer clipped;
                const builder::geometry_probe::RoadProbeLayer* input=layer.sourceGeometry.get();
                if (!layerCuts.empty()) {
                    if (!CutManagedRoadLayer(*input, layerCuts, clipped)) return builder::placement_diagnostics::Fail("road layer clipping failed");
                    input=&clipped;
                }
                builder::geometry_probe::RoadProbeLayer seamed;
                bool seamChanged{};
                if (!ApplyManagedRoadSeams(*input,road.seams,seamed,seamChanged)) return builder::placement_diagnostics::Fail("road seam application failed");
                if (layerCuts.empty() && !seamChanged && !maskEdge) {
                    cut.useOriginal=true;
                    road.layers.push_back(std::move(cut));
                    continue;
                }
                clipped=std::move(seamed);
                if(maskEdge) {
                    builder::geometry_probe::RoadProbeLayer exposed;
                    if(!ClipManagedRoadLinePaving(clipped,edgePaving,exposed))return builder::placement_diagnostics::Fail("bridge merge edge masking failed");
                    clipped=std::move(exposed);
                }
                if (!clipped.indices.empty()) {
                    if (!rendering::c3d_geometry::FlattenLayer(clipped, vertices)) return builder::placement_diagnostics::Fail("clipped road vertex flattening failed");
                    cut.elementCount = static_cast<std::uint32_t>(vertices.size() - 2);
                }
                road.layers.push_back(std::move(cut));
                if(!clipped.indices.empty())prepared.uploads.push_back({std::move(vertices),roadIndex,road.layers.size()-1});
            }
            for (auto* ranges : {&road.lineCutRanges,&road.appliedLineRanges}) {
                std::sort(ranges->begin(),ranges->end());
                ranges->erase(std::unique(ranges->begin(),ranges->end()),ranges->end());
            }
        }
        for (const auto& surface : geometry.surfaces) {
            const auto segment = std::find_if(live.begin(), live.end(),
                [&](const auto& value) {
                    return value.id == surface.sourceSegmentId;
                });
            if (segment == live.end() || !segment->content) return missing("junction surface source segment/content missing");
            const auto* laneSurface = FindLaneLayer(*segment->content,
                surface.sourceDefinitionLaneIndex,
                ManagedRenderLayerKind::LaneSurface);
            if (!laneSurface || !laneSurface->material) {
                // No approach of this junction has a lane surface with a material (e.g. foot
                // bridges, drawn as deck nodes only): its fill is skipped, an isolated render skip
                // reported once per junction. Names the definition and lane (2478 of these on the
                // vanilla Moscow map, 2026-10-21, when this still failed the whole render).
                if (diag) ++diag->skippedFills;
                if (recordQuarantine && hooks.skippedFill) try {
                    const auto& id = segment->content->definitionIdentity;
                    const std::string reason = std::string("junction fill skipped (render only), no lane surface material junction=") +
                        std::to_string(surface.junctionId) + " definition=" +
                        std::to_string(id.manager) + ":" + std::to_string(id.mainType) + ":" +
                        std::to_string(id.subType) + " lane=" + std::to_string(surface.sourceDefinitionLaneIndex) +
                        (laneSurface ? " material=none" : " lane_surface=none") +
                        " layers=" + std::to_string(segment->content->renderLayers.size());
                    const auto position = std::find_if(geometryNetwork.junctions.begin(), geometryNetwork.junctions.end(),
                        [&](const auto& j) { return j.id == surface.junctionId; });
                    hooks.skippedFill(surface.junctionId,reason,
                        position != geometryNetwork.junctions.end() && !position->approaches.empty() ?
                            &position->approaches.front().physicalOrigin : nullptr);
                } catch (...) {}
                continue;
            }
            const ManagedRenderLayer* foundation{};
            if (HasCapability(surface.capabilities, ManagedLaneCapability::RoadVehicles)) {
                for (const auto& candidate : segment->content->renderLayers) {
                    if (candidate.kind != ManagedRenderLayerKind::Foundation) continue;
                    if (!foundation || candidate.widthMeters > foundation->widthMeters ||
                        (candidate.widthMeters == foundation->widthMeters && candidate.id < foundation->id))
                        foundation = &candidate;
                }
            }
            // Keep the foundation below the actual registry lane surface.
            for (const auto* source : {foundation, laneSurface}) {
                if (!source) continue;
                if (!source || !source->material ||
                    !SurfaceVertices(surface, source->verticalOffsetMeters,
                        vertices)) return builder::placement_diagnostics::Fail("junction surface layer/material missing or vertex generation failed");
                if (!ExpandRenderBounds(meshes->bounds, surface.junctionId,
                        vertices)) return builder::placement_diagnostics::Fail("junction surface bounds invalid");
                ManagedRenderLayer layer;
                layer.id = (surface.junctionId << 32u) ^ 0x80000000ull ^
                    static_cast<std::uint64_t>(source->kind);
                layer.kind = source->kind;
                layer.sourceLaneIndices = {surface.sourceDefinitionLaneIndex};
                layer.material = source->material;
                layer.blueprintMaterial = source->blueprintMaterial;
                layer.elementCount = static_cast<std::uint32_t>(
                    vertices.size() - 2);
                layer.widthMeters = source->widthMeters;
                layer.longitudinalRepeatMeters =
                    source->longitudinalRepeatMeters;
                layer.verticalOffsetMeters = source->verticalOffsetMeters;
                layer.constructionChannel = source->constructionChannel;
                layer.revealMode = source->revealMode;
                layer.contexts = ManagedRenderContext::Finished |
                    ManagedRenderContext::Construction |
                    ManagedRenderContext::Blueprint |
                    ManagedRenderContext::Preview;
                meshes->renderLayers.push_back({std::move(layer), surface.sourceSegmentId, 0, surface.junctionId});
                prepared.uploads.push_back({std::move(vertices),PreparedRenderUpload::JunctionLayer,meshes->renderLayers.size()-1});
            }
        }
        for (const auto& surface : geometry.approachSurfaces) {
            const auto segment=std::find_if(live.begin(),live.end(),[&](const auto& value) {
                return value.id==surface.sourceSegmentId;
            });
            const auto existing=std::find_if(live.begin(),live.end(),[&](const auto& value) {
                return value.id==surface.existingSegmentId;
            });
            if (segment==live.end() || existing==live.end() || !segment->content || !existing->content)
                return missing("junction approach source/receiving content missing");
            const auto* lane=FindLaneLayer(*segment->content,surface.definitionLaneIndex,
                ManagedRenderLayerKind::LaneSurface);
            if (!lane || !lane->material) return builder::placement_diagnostics::Fail("junction approach lane surface/material missing");
            float coveringHeight=lane->verticalOffsetMeters;
            for (const auto& layer:existing->content->renderLayers) {
                if (layer.kind==ManagedRenderLayerKind::LaneSurface ||
                    layer.kind==ManagedRenderLayerKind::Line || layer.kind==ManagedRenderLayerKind::Overlay)
                    coveringHeight=std::max(coveringHeight,layer.verticalOffsetMeters);
            }
            const auto pavingLift = builder::builder_core::constants::RequireFloat(
                builder::builder_core::constants::Key::ROAD_JUNCTION_APPROACH_PAVING_LIFT, "managed_network_runtime");
            if (!pavingLift) return builder::placement_diagnostics::Fail("junction approach paving lift constant missing");
            coveringHeight+=*pavingLift;
            const auto publish=[&](const ManagedRenderLayer& source, const bool paving) {
                if (paving) {
                    if (!ApproachVertices(surface,*segment->content,source,coveringHeight,vertices)) return builder::placement_diagnostics::Fail("junction approach paving vertices invalid");
                } else if (!RibbonVertices(surface.overlayCenterline,source.widthMeters,
                    source.longitudinalRepeatMeters,
                    coveringHeight+source.verticalOffsetMeters-lane->verticalOffsetMeters,vertices)) return builder::placement_diagnostics::Fail("junction approach overlay ribbon vertices invalid");
                if (!ExpandRenderBounds(meshes->bounds,surface.junctionId,vertices)) return builder::placement_diagnostics::Fail("junction approach bounds invalid");
                ManagedRenderLayer layer;
                layer.id=(surface.approachId<<32u) ^
                    (static_cast<std::uint64_t>(surface.definitionLaneIndex)<<16u) ^
                    0x40000000ull ^ source.id;
                layer.kind=source.kind;
                layer.sourceLaneIndices={surface.definitionLaneIndex};
                layer.material=source.material;layer.blueprintMaterial=source.blueprintMaterial;
                layer.elementCount=static_cast<std::uint32_t>(vertices.size()-2);
                layer.widthMeters=source.widthMeters;layer.longitudinalRepeatMeters=source.longitudinalRepeatMeters;
                layer.verticalOffsetMeters=coveringHeight;
                layer.contexts=source.contexts;
                layer.constructionChannel = source.constructionChannel;
                layer.revealMode = source.revealMode;
                meshes->renderLayers.push_back({std::move(layer), surface.sourceSegmentId, 0, surface.junctionId});
                prepared.uploads.push_back({std::move(vertices),PreparedRenderUpload::JunctionLayer,meshes->renderLayers.size()-1});
                return true;
            };
            if (!publish(*lane,true)) return builder::placement_diagnostics::Detail("junction approach paving publication failed");
            for (const auto& source:segment->content->renderLayers) {
                if (source.kind!=ManagedRenderLayerKind::Line || !source.sourceGeometry) continue;
                builder::geometry_probe::RoadProbeLayer curved;
                if (!BuildManagedJunctionApproachLine(surface,*segment->content,*source.sourceGeometry,curved)) {
                    // Paint is cosmetic: drop only this approach line and keep
                    // the junction paving and every other junction in the bundle.
                    if(hooks.skippedApproachMarking)hooks.skippedApproachMarking(surface.junctionId);
                    continue;
                }
                const auto covered=pavingFor(surface.sourceSegmentId,surface.junctionId,true);
                if(!covered.empty() && !curved.indices.empty()) {
                    builder::geometry_probe::RoadProbeLayer exposed;
                    if(!ClipManagedRoadLinePaving(curved,covered,exposed))return builder::placement_diagnostics::Fail("bridge replacement edge masking failed");
                    curved=std::move(exposed);
                }
                if (curved.indices.empty()) continue;
                const float lift=coveringHeight-lane->verticalOffsetMeters;
                for(auto& vertex:curved.vertices)vertex.y+=lift;
                curved.bounds.minimumY+=lift;curved.bounds.maximumY+=lift;curved.verticalOffsetMeters+=lift;
                if (!rendering::c3d_geometry::FlattenLayer(curved,vertices) ||
                    !ExpandRenderBounds(meshes->bounds,surface.junctionId,vertices)) return builder::placement_diagnostics::Fail("junction marking vertices or bounds invalid");
                ManagedRenderLayer line;
                line.id=(surface.approachId<<32u) ^ 0x60000000ull ^ source.id;
                line.kind=ManagedRenderLayerKind::Line;line.sourceLaneIndices={surface.definitionLaneIndex};
                line.material=source.material;line.blueprintMaterial=source.blueprintMaterial;
                line.elementCount=static_cast<std::uint32_t>(vertices.size()-2);
                line.widthMeters=source.widthMeters;line.verticalOffsetMeters=curved.verticalOffsetMeters;
                line.longitudinalRepeatMeters=source.longitudinalRepeatMeters;
                line.contexts=source.contexts;line.constructionChannel=source.constructionChannel;line.revealMode=source.revealMode;
                meshes->renderLayers.push_back({std::move(line),surface.sourceSegmentId,0,surface.junctionId});
                prepared.uploads.push_back({std::move(vertices),PreparedRenderUpload::JunctionLayer,meshes->renderLayers.size()-1});
            }
            // Pair by layer role and ordinal, never by material pointer: each
            // registry lane owns distinct material instances.
            for (const auto kind : {ManagedRenderLayerKind::Overlay, ManagedRenderLayerKind::Wire}) {
                for (std::size_t ordinal=0;;++ordinal) {
                    const auto* layer=FindLaneLayer(*segment->content,surface.definitionLaneIndex,kind,ordinal);
                    if (!layer) break;
                    const bool connected=std::any_of(geometry.ribbons.begin(),geometry.ribbons.end(),[&](const auto& ribbon) {
                        if (ribbon.junctionId!=surface.junctionId) return false;
                        const bool from=ribbon.sourceSegmentId==surface.sourceSegmentId &&
                            ribbon.sourceDefinitionLaneIndex==surface.definitionLaneIndex;
                        const bool to=ribbon.destinationSegmentId==surface.sourceSegmentId &&
                            ribbon.destinationDefinitionLaneIndex==surface.definitionLaneIndex;
                        if (!from && !to) return false;
                        const auto other=std::find_if(live.begin(),live.end(),[&](const auto& value) {
                            return value.id==(from ? ribbon.destinationSegmentId:ribbon.sourceSegmentId);
                        });
                        return other!=live.end() && other->content && FindLaneLayer(*other->content,
                            from ? ribbon.destinationDefinitionLaneIndex:ribbon.sourceDefinitionLaneIndex,kind,ordinal);
                    });
                    if (!connected && !publish(*layer,false)) return builder::placement_diagnostics::Detail("junction approach overlay publication failed");
                }
            }
        }
        std::map<ManagedJunctionId,std::uint32_t> ribbonLayerSequence;
        for (const auto& ribbon : geometry.ribbons) {
            const auto segment = std::find_if(live.begin(), live.end(),
                [&](const auto& value) {
                    return value.id == ribbon.sourceSegmentId;
                });
            if (segment == live.end() || !segment->content) return missing("junction ribbon source segment/content missing");
            const auto destination=std::find_if(live.begin(),live.end(),[&](const auto& value) {
                return value.id==ribbon.destinationSegmentId;
            });
            if (destination==live.end() || !destination->content) return missing("junction ribbon destination segment/content missing");
            const auto appendLayer = [&](const ManagedRenderLayerKind kind,
                const bool required) {
                bool emitted{};
                for (std::size_t ordinal=0;;++ordinal) {
                    const auto* source=FindLaneLayer(*segment->content,ribbon.sourceDefinitionLaneIndex,kind,ordinal);
                    if (!source) break;
                    if (!source->material) return builder::placement_diagnostics::Fail("junction ribbon material missing");
                    if (kind!=ManagedRenderLayerKind::LaneSurface && !FindLaneLayer(*destination->content,
                        ribbon.destinationDefinitionLaneIndex,kind,ordinal)) continue;
                    const float width = kind == ManagedRenderLayerKind::LaneSurface ?
                        ribbon.widthMeters : source->widthMeters;
                    if (!RibbonVertices(ribbon.centerline, width,
                            source->longitudinalRepeatMeters,
                            source->verticalOffsetMeters, vertices)) return builder::placement_diagnostics::Fail("junction ribbon vertices invalid");
                    if (!ExpandRenderBounds(meshes->bounds, ribbon.junctionId,
                            vertices)) return builder::placement_diagnostics::Fail("junction ribbon bounds invalid");
                    ManagedRenderLayer layer;
                    // Sequential per junction in the 0x20000000 band: the old
                    // (movement<<4)^(ordinal<<16) mix collided from movement
                    // id 4096 and with the surface/divider bands.
                    auto& sequence=ribbonLayerSequence[ribbon.junctionId];
                    if (sequence>=0x1FFFFFFFu) return builder::placement_diagnostics::Fail("junction ribbon layer ids exhausted");
                    layer.id = (ribbon.junctionId << 32u) ^ (0x20000000ull + (++sequence));
                    layer.kind = kind;
                    layer.sourceLaneIndices = {
                        ribbon.sourceDefinitionLaneIndex};
                    layer.material = source->material;
                    layer.blueprintMaterial = source->blueprintMaterial;
                    layer.elementCount = static_cast<std::uint32_t>(
                        vertices.size() - 2);
                    layer.widthMeters = width;
                    layer.longitudinalRepeatMeters =
                        source->longitudinalRepeatMeters;
                    layer.verticalOffsetMeters = source->verticalOffsetMeters;
                layer.constructionChannel = source->constructionChannel;
                layer.revealMode = source->revealMode;
                    layer.contexts = ManagedRenderContext::Finished |
                        ManagedRenderContext::Construction |
                        ManagedRenderContext::Blueprint |
                        ManagedRenderContext::Preview;
                    meshes->renderLayers.push_back({std::move(layer), ribbon.sourceSegmentId, ribbon.destinationSegmentId, ribbon.junctionId});
                    prepared.uploads.push_back({std::move(vertices),PreparedRenderUpload::JunctionLayer,meshes->renderLayers.size()-1});
                    emitted=true;
                }
                if (!emitted && required) return builder::placement_diagnostics::Fail("required junction lane surface ribbon missing");
                return true;
            };
            // The central surface covers road and tram movement corridors.
            // Tram ribbons contribute their track overlay, not panel paving.
            // Pedestrian-only ribbons still need their own walking surface.
            // A source road with no lane surface layer at all (a foot bridge: deck nodes only) has no
            // surface to continue; its ribbon is skipped instead of failing the junction.
            const bool sourceHasSurface = std::any_of(segment->content->renderLayers.begin(),
                segment->content->renderLayers.end(),
                [](const auto& l) { return l.kind == ManagedRenderLayerKind::LaneSurface; });
            if (sourceHasSurface &&
                !HasCapability(ribbon.capabilities, ManagedLaneCapability::RoadVehicles) &&
                !HasCapability(ribbon.capabilities, ManagedLaneCapability::Tram) &&
                !appendLayer(ManagedRenderLayerKind::LaneSurface, true))
                return builder::placement_diagnostics::Detail("junction lane surface ribbon unavailable");
            // Lane overlays are registry-owned lane geometry, not a tram-only
            // feature. Continue any surface overlay carried by the matched
            // source lane; tram grooves/rails are one instance of the same
            // layer role. Missing overlays remain optional.
            if (!appendLayer(ManagedRenderLayerKind::Overlay, false))
                return builder::placement_diagnostics::Detail("junction overlay ribbon publication failed");
            if (HasCapability(ribbon.capabilities,
                    ManagedLaneCapability::Trolley) ||
                HasCapability(ribbon.capabilities, ManagedLaneCapability::Tram)) {
                if (!appendLayer(ManagedRenderLayerKind::Wire, false)) return builder::placement_diagnostics::Detail("junction wire ribbon publication failed");
            }
        }
        for (std::size_t index = 0; index < geometry.dividerRibbons.size();
             ++index) {
            const auto& ribbon = geometry.dividerRibbons[index];
            const auto segment = std::find_if(live.begin(), live.end(),
                [&](const auto& value) {
                    return value.id == ribbon.sourceSegmentId;
                });
            if (segment == live.end() || !segment->content) return missing("junction marking ribbon source missing");
            const auto* source = FindLaneLayer(*segment->content,
                ribbon.sourceDefinitionLaneIndex,
                ManagedRenderLayerKind::LaneSurface);
            if (!source || !source->material ||
                !RibbonVertices(ribbon.centerline, ribbon.widthMeters,
                    source->longitudinalRepeatMeters,
                    source->verticalOffsetMeters, vertices) ||
                !ExpandRenderBounds(meshes->bounds, ribbon.junctionId,
                    vertices)) return builder::placement_diagnostics::Fail("junction marking ribbon vertices or bounds invalid");
            ManagedRenderLayer layer;
            layer.id = (ribbon.junctionId << 32u) ^ 0xC0000000ull ^
                static_cast<std::uint64_t>(index + 1);
            layer.kind = ManagedRenderLayerKind::LaneSurface;
            layer.sourceLaneIndices = {
                ribbon.sourceDefinitionLaneIndex};
            layer.material = source->material;
            layer.blueprintMaterial = source->blueprintMaterial;
            layer.elementCount = static_cast<std::uint32_t>(
                vertices.size() - 2);
            layer.widthMeters = ribbon.widthMeters;
            layer.longitudinalRepeatMeters =
                source->longitudinalRepeatMeters;
            layer.verticalOffsetMeters = source->verticalOffsetMeters;
                layer.constructionChannel = source->constructionChannel;
                layer.revealMode = source->revealMode;
            layer.contexts = ManagedRenderContext::Finished |
                ManagedRenderContext::Construction |
                ManagedRenderContext::Blueprint |
                ManagedRenderContext::Preview;
            meshes->renderLayers.push_back({std::move(layer), ribbon.sourceSegmentId, ribbon.destinationSegmentId, ribbon.junctionId});
            prepared.uploads.push_back({std::move(vertices),PreparedRenderUpload::JunctionLayer,meshes->renderLayers.size()-1});
        }
        // These roads were cut without failing: they leave the quarantine.
        if (recordQuarantine && selectedRoads && hooks.releaseRoad)
            for (const auto id : *selectedRoads) hooks.releaseRoad(id);
        result = std::move(prepared);
        return true;
    } catch (...) {
        if (diag) diag->transient = true;
        return builder::placement_diagnostics::Fail("exception preparing junction render content");
    }
}

} // namespace wo_infrastructure::traffic::managed_network::preview_geometry
