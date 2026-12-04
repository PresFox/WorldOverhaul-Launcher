#include "builder/roads/placement_diagnostics.h"
#include "builder/junctions/managed_junction_geometry.h"
#include "builder/core/builder_constants.h"
#include "builder/roads/managed_definition_facts.h"

#include <algorithm>
#include <cmath>
#include <cstddef>
#include <limits>
#include <string>

namespace wo_infrastructure::builder::segment_ownership {
namespace {
ManagedFloat3 Add(ManagedFloat3 a, ManagedFloat3 b) { return {a.x+b.x,a.y+b.y,a.z+b.z}; }
ManagedFloat3 Sub(ManagedFloat3 a, ManagedFloat3 b) { return {a.x-b.x,a.y-b.y,a.z-b.z}; }
ManagedFloat3 Mul(ManagedFloat3 a, float s) { return {a.x*s,a.y*s,a.z*s}; }
float Dot(ManagedFloat3 a, ManagedFloat3 b) { return a.x*b.x+a.z*b.z; }
ManagedFloat3 Unit(ManagedFloat3 a) {
    const float length=std::hypot(a.x,a.z);
    return length>0.00001f ? ManagedFloat3{a.x/length,0,a.z/length} : ManagedFloat3{};
}
ManagedFloat3 Mix(ManagedFloat3 a, ManagedFloat3 b, float t) { return Add(Mul(a,1-t),Mul(b,t)); }
ManagedFloat3 Curve(ManagedFloat3 a, ManagedFloat3 c, ManagedFloat3 b, float t) {
    return Mix(Mix(a,c,t),Mix(c,b,t),t);
}
bool Driving(const ManagedJunctionPort& p) {
    return HasCapability(p.capabilities,ManagedLaneCapability::RoadVehicles) ||
        HasCapability(p.capabilities,ManagedLaneCapability::Tram) ||
        HasCapability(p.capabilities,ManagedLaneCapability::Trolley);
}
bool Sidewalk(const ManagedJunctionPort& p) {
    return !Driving(p) && HasCapability(p.capabilities,ManagedLaneCapability::Pedestrians);
}

using ReceivingEdge = std::pair<ManagedFloat3,ManagedFloat3>;

void AppendLocalReceivingEdges(const geometry_probe::RoadProbeLayer& source,
    const ManagedJunctionApproach& receiver,ManagedFloat3 contact,
    ManagedFloat3 towardNew,ManagedFloat3 lateral,
    std::vector<ReceivingEdge>& output) {
    const auto count=source.vertices.size()/2;
    if(count<2)return;
    const auto point=[&](std::size_t sample,std::size_t side) {
        const auto& v=source.vertices[sample*2+side];
        return ManagedFloat3{v.x,v.y-source.verticalOffsetMeters,v.z};
    };
    // Select the physical edge at the socket once. Re-selecting its side on
    // every sample changes carriageway sides when a receiving road loops.
    std::size_t anchor{},side{};
    float best=std::numeric_limits<float>::infinity();
    const bool endpoint=receiver.kind==ManagedJunctionApproachKind::ReceivingRoadEnd &&
        receiver.segmentSide!=ManagedEndpointSide::External;
    for(std::size_t step=0;step+1<count;++step) {
        const auto i=endpoint && receiver.segmentSide==ManagedEndpointSide::B ? count-2-step:step;
        const auto a=point(i,0),b=point(i,1);
        const std::size_t candidate=Dot(Sub(b,a),towardNew)>0 ? 1u:0u;
        const auto first=point(i,candidate),delta=Sub(point(i+1,candidate),first);
        const float length2=Dot(delta,delta);
        if(length2<=.000001f)continue;
        const auto nearest=Add(first,Mul(delta,std::clamp(Dot(Sub(contact,first),delta)/length2,0.f,1.f)));
        const float error=Dot(Sub(nearest,contact),Sub(nearest,contact));
        if(error<best){best=error;anchor=i;side=candidate;}
        // A split receiver's native endpoint is the authoritative socket. Do
        // not search a whole loop for another geometrically nearby location.
        if(endpoint)break;
    }
    if(!std::isfinite(best))return;
    const float direction=Dot(Sub(point(anchor+1,side),point(anchor,side)),lateral);
    if(std::abs(direction)<=.000001f) {
        // A tangent contact has no invertible projection chart. Keep its local
        // edge for the finite nearest-point fallback below.
        output.emplace_back(point(anchor,side),point(anchor+1,side));
        return;
    }
    // Projection onto the branch's cross-section is single-valued only until
    // the first turn-back of the receiving edge. A later part of a loop is not
    // another possible mouth for this socket, even if the infinite ray hits it.
    const auto forward=[&](std::size_t i) {
        const auto delta=Sub(point(i+1,side),point(i,side));
        return Dot(delta,delta)<=.000001f || Dot(delta,lateral)*direction>0;
    };
    std::size_t first=anchor,last=anchor+1;
    while(first && forward(first-1))--first;
    while(last+1<count && forward(last))++last;
    for(std::size_t i=first;i<last;++i)output.emplace_back(point(i,side),point(i+1,side));
}
}

const ManagedJunctionApproach* ExistingJunctionRoad(const ManagedJunction& junction) noexcept {
    return ManagedJunctionReceivingRoad(junction);
}

bool BuildManagedJunctionApproachSurfaces(const ManagedJunction& junction,
    std::vector<ManagedJunctionApproachSurface>& output,
    std::span<const ManagedJunctionPolicySegment> segments,
    std::vector<ManagedJunctionApproachSkip>* skipped) noexcept {
    try {
        // A lane-merge taper has no mouth or junction paving.
        if(IsManagedPedestrianSideJunction(junction) || IsManagedLaneMergeJunction(junction)) return true;
        // ROAD_JUNCTION_MOUTH_FLARE_FACTOR, ROAD_JUNCTION_APPROACH_SURFACE_SEGMENTS and the ROAD_BRIDGE_GORE_FILL switch; a
        // missing key prepares no approach surface (the helper reports it).
        namespace bcc=builder_core::constants;
        const auto flareFactor=bcc::RequireFloat(bcc::Key::ROAD_JUNCTION_MOUTH_FLARE_FACTOR,"managed_junction_approach_geometry");
        const auto surfaceSegments=bcc::RequireInt(bcc::Key::ROAD_JUNCTION_APPROACH_SURFACE_SEGMENTS,"managed_junction_approach_geometry");
        const auto goreFill=bcc::RequireSwitch(bcc::Key::ROAD_BRIDGE_GORE_FILL,"managed_junction_approach_geometry");
        if (!flareFactor || !surfaceSegments || *surfaceSegments<1 || !goreFill)
            return placement_diagnostics::Fail("approach surface preparation failed");
        const auto* lowestHost=ExistingJunctionRoad(junction);
        if (!lowestHost) return placement_diagnostics::Fail("approach surface preparation failed");
        const auto lowestAlong=Unit(lowestHost->outwardTangent);
        if (Dot(lowestAlong,lowestAlong)<0.5f) return placement_diagnostics::Fail("approach surface preparation failed");
        // Every half of the receiving road, the lowest id (ExistingJunctionRoad) first. An approach measures against the
        // first half it is not parallel to (vanilla Moscow x=354 z=506, 2026-10-23: the receiving road bends 126 degrees at
        // the hub and the branch continues its lowest half straight on; against that half the mouth had no width and the
        // import gate removed the junction).
        std::vector<const ManagedJunctionApproach*> hosts{lowestHost};
        for (const auto& a:junction.approaches)
            if (&a!=lowestHost && (a.kind==ManagedJunctionApproachKind::ReceivingRoadEnd ||
                a.kind==ManagedJunctionApproachKind::InteriorBefore ||
                a.kind==ManagedJunctionApproachKind::InteriorAfter)) hosts.push_back(&a);
        std::vector<ManagedJunctionApproachSurface> result;
        // One approach failing leaves only its own mouth out (skipped non-null: recorded, the
        // siblings keep their surfaces); with skipped null it fails the call as before. Returns
        // false when the call must fail.
        const auto reject=[&](const ManagedJunctionApproach& approach,const ManagedJunctionPort* port,
            const ManagedFloat3& where,const std::string& reason) -> bool {
            if (!skipped) {
                (void)placement_diagnostics::Detail(reason.c_str());
                (void)placement_diagnostics::Fail("approach surface preparation failed");
                return false;
            }
            skipped->push_back({junction.id,approach.id,approach.segmentId,
                port ? port->definitionLaneIndex : NoLaneIndex,where.x,where.z,reason});
            return true;
        };
        for (const auto& approach:junction.approaches) {
            if (approach.segmentId==lowestHost->segmentId ||
                approach.kind==ManagedJunctionApproachKind::ReceivingRoadEnd) continue;
            if (approach.ports.empty()) {
                if (!reject(approach,nullptr,approach.physicalOrigin,"approach has no ports")) return false;
                continue;
            }
            // A footpath arm (P7: a pedestrian-only SegmentEnd at a FootpathCrossing or a
            // Side) has no carriageway mouth: its lane surface ends at its own cut. Such an
            // approach used to fail below (no driving port), failing the whole batch.
            if (std::none_of(approach.ports.begin(),approach.ports.end(),Driving)) continue;
            const auto outward=Unit(approach.ports.front().boundary ?
                approach.ports.front().boundary->outwardTangent : approach.outwardTangent);
            const ManagedFloat3 lateral{-outward.z,0,outward.x};
            const ManagedJunctionApproach* existing=lowestHost;
            ManagedFloat3 along=lowestAlong;
            ManagedFloat3 towardNew{};
            float approachCosine{};
            for (const auto* host:hosts) {
                const auto hostAlong=Unit(host->outwardTangent);
                if (Dot(hostAlong,hostAlong)<0.5f) continue;
                const ManagedFloat3 hostNormal{-hostAlong.z,0,hostAlong.x};
                const auto toward=Mul(hostNormal,Dot(outward,hostNormal)>=0 ? 1.0f : -1.0f);
                const float cosine=Dot(outward,toward);
                if (host==lowestHost || cosine>0.0001f) {
                    existing=host;along=hostAlong;towardNew=toward;approachCosine=cosine;
                }
                if (cosine>0.0001f) break;
            }
            if (approachCosine<=0.0001f) {
                // The whole junction in the reason (2026-10-23, vanilla Moscow x=354 z=506): which arm is the receiving
                // road, and every arm's kind, segment, side and outward tangent.
                std::string arms;
                for (const auto& a:junction.approaches) {
                    const auto t=Unit(a.outwardTangent);
                    arms+=" [id="+std::to_string(a.id%100000)+" kind="+std::to_string(static_cast<int>(a.kind))+
                        " seg="+std::to_string(a.segmentId)+" side="+std::to_string(static_cast<int>(a.segmentSide))+
                        " t=("+std::to_string(t.x)+","+std::to_string(t.z)+") ports="+std::to_string(a.ports.size())+"]";
                }
                if (!reject(approach,&approach.ports.front(),approach.physicalOrigin,
                    "approach runs parallel to the receiving road cosine="+std::to_string(approachCosine)+
                    " receiving="+std::to_string(existing->id%100000)+" along=("+std::to_string(along.x)+","+
                    std::to_string(along.z)+") outward=("+std::to_string(outward.x)+","+std::to_string(outward.z)+")"+
                    arms)) return false;
                continue;
            }
            // Use the selected socket's lane, not the existing road centre.
            const ManagedJunctionPort* target{};
            for (const auto& port:existing->ports) {
                if (!Driving(port)) continue;
                if (port.definitionLaneIndex==approach.attachedSourceLaneIndex) {
                    target=&port;
                    break;
                }
                if (!target || Dot(port.worldPosition,towardNew)+port.widthMeters*0.5f >
                    Dot(target->worldPosition,towardNew)+target->widthMeters*0.5f) target=&port;
            }
            if (!target) {
                if (!reject(approach,&approach.ports.front(),approach.physicalOrigin,
                    "receiving road has no driving lane for the approach")) return false;
                continue;
            }
            const auto contact=Add(target->worldPosition,Mul(towardNew,target->widthMeters*0.5f));
            // Use the rendered receiving edges, including both native split
            // halves. A tangent plane at the socket leaves a wedge on curves.
            std::vector<ReceivingEdge> receivingEdges;
            for(const auto& receiver:junction.approaches) {
                if(receiver.segmentId!=existing->segmentId && receiver.kind!=ManagedJunctionApproachKind::ReceivingRoadEnd)continue;
                const auto snapshot=std::find_if(segments.begin(),segments.end(),[&](const auto& s){return s.id==receiver.segmentId;});
                if(snapshot==segments.end() || !snapshot->content)continue;
                const ManagedJunctionPort* outer{};
                for(const auto& p:receiver.ports)if(Driving(p) && (!outer ||
                    std::abs(Dot(Sub(p.worldPosition,target->worldPosition),towardNew)) <
                    std::abs(Dot(Sub(outer->worldPosition,target->worldPosition),towardNew))))outer=&p;
                if(!outer)continue;
                for(const auto& layer:snapshot->content->renderLayers) {
                    const auto* source=layer.sourceGeometry.get();
                    if(!source || source->kind!=geometry_probe::RoadProbeLayerKind::LaneSurface || source->sourceIndex!=outer->definitionLaneIndex)continue;
                    AppendLocalReceivingEdges(*source,receiver,contact,towardNew,lateral,receivingEdges);
                }
            }
            const auto project=[&](ManagedFloat3 point) {
                const float distance=Dot(Sub(point,contact),towardNew)/approachCosine;
                auto end=Sub(point,Mul(outward,distance));
                end.y=contact.y;
                const auto expected=end;
                float best=std::numeric_limits<float>::infinity();
                for(const auto& [a,b]:receivingEdges) {
                    const auto edge=Sub(b,a),delta=Sub(a,point);
                    const float determinant=outward.x*edge.z-outward.z*edge.x;
                    if(std::abs(determinant)<.000001f)continue;
                    const float u=(delta.x*outward.z-delta.z*outward.x)/determinant;
                    if(u<-.00001f || u>1.00001f)continue;
                    const auto hit=Mix(a,b,std::clamp(u,0.f,1.f));
                    const float error=Dot(Sub(hit,expected),Sub(hit,expected));
                    if(error<best){best=error;end=hit;}
                }
                // A curved local edge can end or turn before the tangent-plane
                // intersection. Keep that mouth on the receiving surface rather
                // than extending the plane or attaching it to a remote loop.
                if(!std::isfinite(best))for(const auto& [a,b]:receivingEdges) {
                    const auto edge=Sub(b,a);
                    const float length2=Dot(edge,edge);
                    if(length2<=.000001f)continue;
                    const auto hit=Add(a,Mul(edge,std::clamp(Dot(Sub(expected,a),edge)/length2,0.f,1.f)));
                    const float error=Dot(Sub(hit,expected),Sub(hit,expected));
                    if(error<best){best=error;end=hit;}
                }
                return end;
            };
            float lo=std::numeric_limits<float>::infinity(),hi=-lo;
            const ManagedJunctionPort* lowPort{};
            const ManagedJunctionPort* highPort{};
            for (const auto& port:approach.ports) {
                if (!Driving(port)) continue;
                const float x=Dot(Sub(ManagedJunctionBoundaryPosition(port),approach.physicalOrigin),lateral);
                if (x-port.widthMeters*0.5f<lo) { lo=x-port.widthMeters*0.5f;lowPort=&port; }
                if (x+port.widthMeters*0.5f>hi) { hi=x+port.widthMeters*0.5f;highPort=&port; }
            }
            if (!lowPort || !highPort || hi-lo<=0.0001f) {
                if (!reject(approach,&approach.ports.front(),contact,"approach has no driving width")) return false;
                continue;
            }
            const auto lowStart=Add(ManagedJunctionBoundaryPosition(*lowPort),Mul(lateral,-lowPort->widthMeters*0.5f));
            const auto highStart=Add(ManagedJunctionBoundaryPosition(*highPort),Mul(lateral,highPort->widthMeters*0.5f));
            // The cut can lie around a curve from the physical endpoint. Use
            // its same cross-section for both projection and the one-eighth
            // flare; mixing the endpoint angle here can add metres of paving.
            const float flare=(hi-lo)* *flareFactor/approachCosine;
            const auto mouthDirection=Dot(along,lateral)>=0 ? along : Mul(along,-1);
            const auto lowCorner=project(lowStart),highCorner=project(highStart);
            const auto lowEnd=project(Add(lowCorner,Mul(mouthDirection,-flare)));
            const auto highEnd=project(Add(highCorner,Mul(mouthDirection,flare)));
            const auto edge=[&](float x,float t) {
                const float fraction=std::clamp((x-lo)/(hi-lo),0.0f,1.0f);
                const auto mouth=Mix(lowEnd,highEnd,fraction);
                return Add(Mix(Curve(lowStart,lowCorner,lowEnd,t),
                    Curve(highStart,highCorner,highEnd,t),fraction),Mul(Sub(project(mouth),mouth),t*t));
            };
            float sidewalkWidth{};
            float nearest=std::numeric_limits<float>::infinity();
            for (const auto& port:existing->ports) {
                if (!Sidewalk(port)) continue;
                const float offset=Dot(Sub(port.worldPosition,contact),towardNew);
                if (offset>=-0.001f && offset<nearest) {
                    nearest=offset;sidewalkWidth=port.widthMeters;
                }
            }
            // A port that cannot be built drops this approach's surfaces built so far.
            const auto approachStart=result.size();
            bool skipApproach{};
            for (const auto& port:approach.ports) {
                if (!Driving(port) && !Sidewalk(port)) continue;
                ManagedJunctionApproachSurface surface;
                surface.junctionId=junction.id;
                surface.approachId=approach.id;
                surface.sourceSegmentId=approach.segmentId;
                surface.existingSegmentId=existing->segmentId;
                surface.definitionLaneIndex=port.definitionLaneIndex;
                surface.segmentSide=approach.segmentSide;
                surface.cutStation=port.boundary ? port.boundary->sampleStation : 0;
                surface.capabilities=port.capabilities;
                surface.hasContinuation=std::any_of(junction.movements.begin(),junction.movements.end(),
                    [&](const auto& movement) {
                        return movement.movement!=ManagedEndpointMovement::Crossing &&
                            movement.from.approachId!=movement.to.approachId &&
                            ((movement.from.approachId==approach.id && movement.from.definitionLaneIndex==port.definitionLaneIndex) ||
                             (movement.to.approachId==approach.id && movement.to.definitionLaneIndex==port.definitionLaneIndex));
                    });
                const auto start=ManagedJunctionBoundaryPosition(port);
                const auto end=project(start);
                const float x=Dot(Sub(start,approach.physicalOrigin),lateral);
                for (int step=0;step<=*surfaceSegments;++step) {
                    const float t=static_cast<float>(step)/static_cast<float>(*surfaceSegments);
                    if (Driving(port)) {
                        surface.left.push_back(edge(x-port.widthMeters*0.5f,t));
                        surface.right.push_back(edge(x+port.widthMeters*0.5f,t));
                    } else {
                        const bool low=x<(lo+hi)*0.5f;
                        const auto inner=edge(low ? lo : hi,t);
                        const auto outerStart=Add(start,Mul(lateral,
                            (low ? -1.0f : 1.0f)*port.widthMeters*0.5f));
                        const auto innerEnd=low ? lowEnd : highEnd;
                        const auto outerEnd=Add(Add(innerEnd,Mul(outward,sidewalkWidth/approachCosine)),
                            Mul(mouthDirection,(low ? -1.0f:1.0f)*
                                (sidewalkWidth>0 ? port.widthMeters/approachCosine:0.0f)));
                        // Construct both edges. Offsetting the inner curve by
                        // sidewalk width can fold when its radius is smaller
                        // than that width, particularly at a tapered mouth.
                        auto outerCorner=project(outerStart);
                        outerCorner=Add(outerCorner,Mul(outward,sidewalkWidth/approachCosine));
                        const auto outer=Curve(outerStart,outerCorner,outerEnd,t);
                        auto left=low ? outer : inner;
                        auto right=low ? inner : outer;
                        // Exact seam with the original sidewalk at the cut.
                        if (!step) {
                            left=Add(start,Mul(lateral,-port.widthMeters*0.5f));
                            right=Add(start,Mul(lateral,port.widthMeters*0.5f));
                        }
                        surface.left.push_back(left);surface.right.push_back(right);
                    }
                    surface.overlayCenterline.push_back(Mix(start,end,t));
                }
                if(Driving(port) && !receivingEdges.empty()) {
                    const auto a=surface.left.back(),b=surface.right.back();
                    const float span=Dot(Sub(b,a),lateral);
                    if(span<=.00001f) {
                        // Which mouth collapsed: the projected end edge folded onto or past itself.
                        if (!reject(approach,&port,contact,"approach mouth collapsed junction="+std::to_string(junction.id)+
                            " approach="+std::to_string(approach.id)+" segment="+std::to_string(approach.segmentId)+
                            " lane="+std::to_string(port.definitionLaneIndex)+" at x="+std::to_string(contact.x)+
                            " z="+std::to_string(contact.z)+" span="+std::to_string(span)+
                            " cosine="+std::to_string(approachCosine)+" receiving_edges="+
                            std::to_string(receivingEdges.size()))) return false;
                        skipApproach=true;
                        break;
                    }
                    std::vector<std::pair<float,ManagedFloat3>> mouth{{0,a},{1,b}};
                    for(const auto& pair:receivingEdges)for(const auto& p:{pair.first,pair.second}) {
                        const float f=Dot(Sub(p,a),lateral)/span;
                        if(f<=0 || f>=1)continue;
                        const auto actual=project(Mix(a,b,f));
                        if(Dot(Sub(p,actual),Sub(p,actual))<.000001f)mouth.emplace_back(f,actual);
                    }
                    std::sort(mouth.begin(),mouth.end(),[](const auto& a,const auto& b){return a.first<b.first;});
                    float last=-1;
                    for(const auto& [f,p]:mouth)if(f-last>.00001f){surface.mouthBoundary.push_back(p);last=f;}
                }
                // The gore of a bridge-on-bridge join is filled only when both segments are bridge definitions
                // (registry form Bridge) and ROAD_BRIDGE_GORE_FILL is 1.
                const auto bridgeSegment=[&](WorldSegmentId id) {
                    const auto s=std::find_if(segments.begin(),segments.end(),[&](const auto& v){return v.id==id;});
                    return s!=segments.end() && s->content && IsManagedBridgeDefinition(s->content->definitionIdentity);
                };
                const bool innerLow=Dot(Sub(lowStart,contact),towardNew)<Dot(Sub(highStart,contact),towardNew);
                if (*goreFill && Driving(port) && !receivingEdges.empty() && bridgeSegment(approach.segmentId) &&
                    bridgeSegment(existing->segmentId) &&
                    port.definitionLaneIndex==(innerLow ? lowPort:highPort)->definitionLaneIndex) {
                    // Close the inner gore to the actual receiving edge. A
                    // quadratic return alone deliberately leaves this wedge.
                    const auto& inner=innerLow ? surface.left:surface.right;
                    const auto nearestEdgePoint=[&](ManagedFloat3 p) {
                        auto hit=p;float best=std::numeric_limits<float>::infinity();
                        for(const auto& [a,b]:receivingEdges) {
                            const auto d=Sub(b,a);const float length2=Dot(d,d);
                            if(length2<.000001f)continue;
                            const auto q=Mix(a,b,std::clamp(Dot(Sub(p,a),d)/length2,0.f,1.f));
                            const float error=Dot(Sub(p,q),Sub(p,q));
                            if(error<best){best=error;hit=q;}
                        }
                        return hit;
                    };
                    for(std::size_t i=1;i<inner.size();++i) {
                        const auto a=inner[i-1],b=inner[i],c=nearestEdgePoint(a),d=nearestEdgePoint(b);
                        surface.mergeFillTriangles.insert(surface.mergeFillTriangles.end(),{a,b,c,b,d,c});
                    }
                }
                result.push_back(std::move(surface));
            }
            if (skipApproach) result.erase(result.begin()+static_cast<std::ptrdiff_t>(approachStart),result.end());
        }
        output.insert(output.end(),std::make_move_iterator(result.begin()),std::make_move_iterator(result.end()));
        return true;
    } catch (...) { return placement_diagnostics::Fail("approach surface preparation failed"); }
}
bool BuildManagedJunctionApproachLine(const ManagedJunctionApproachSurface& surface,
    const ManagedSegmentContent& content,const geometry_probe::RoadProbeLayer& source,
    geometry_probe::RoadProbeLayer& output) noexcept try {
    using namespace geometry_probe;
    // Copy metadata only: the source may contain kilometres of road geometry.
    RoadProbeLayer result;
    result.kind=source.kind;result.sourceIndex=source.sourceIndex;
    result.material=source.material;result.blueprintMaterial=source.blueprintMaterial;
    result.centerOffsetMeters=source.centerOffsetMeters;result.widthMeters=source.widthMeters;
    result.verticalOffsetMeters=source.verticalOffsetMeters;
    result.longitudinalRepeatMeters=source.longitudinalRepeatMeters;
    result.longitudinalTexturePhase=source.longitudinalTexturePhase;
    result.dashed=source.dashed;result.stripeLengthMeters=source.stripeLengthMeters;result.gapLengthMeters=source.gapLengthMeters;
    const auto driving=[](const ManagedLane& lane) {
        return !HasFeature(lane.features,ManagedLaneFeature::Divider) &&
            (lane.capabilityBits & static_cast<std::uint64_t>(ManagedLaneCapability::RoadVehicles |
                ManagedLaneCapability::Tram | ManagedLaneCapability::Trolley));
    };
    const auto lane=std::find_if(content.lanes.begin(),content.lanes.end(),[&](const auto& p) {
        return p.definitionLaneIndex==surface.definitionLaneIndex;
    });
    if (source.kind!=RoadProbeLayerKind::RoadLine || lane==content.lanes.end() || !driving(*lane)) {
        output=std::move(result);return true;
    }
    float lo=std::numeric_limits<float>::infinity(),hi=-lo;
    for (const auto& p:content.lanes) if(driving(p)) {
        lo=std::min(lo,p.centerOffsetMeters-p.widthMeters*0.5f);
        hi=std::max(hi,p.centerOffsetMeters+p.widthMeters*0.5f);
    }
    const bool low=IsManagedRoadEdgeLine(source.centerOffsetMeters,source.widthMeters,lo);
    const bool high=IsManagedRoadEdgeLine(source.centerOffsetMeters,source.widthMeters,hi);
    if ((!low && !high) || (low && std::abs(lane->centerOffsetMeters-lane->widthMeters*0.5f-lo)>0.0001f) ||
        (high && std::abs(lane->centerOffsetMeters+lane->widthMeters*0.5f-hi)>0.0001f)) {
        output=std::move(result);return true;
    }
    if (surface.segmentSide==ManagedEndpointSide::External || surface.left.size()<3 ||
        surface.left.size()!=surface.right.size() || content.centerline.size()<2 ||
        !std::isfinite(source.widthMeters) || !std::isfinite(source.verticalOffsetMeters) ||
        !std::isfinite(source.longitudinalRepeatMeters) || source.longitudinalRepeatMeters<=0 ||
        !std::isfinite(surface.cutStation) || surface.cutStation<0 || surface.cutStation>content.centerline.size()-1) return false;
    const bool atA=surface.segmentSide==ManagedEndpointSide::A;
    const bool left=low==atA;
    const auto& edge=left ? surface.left:surface.right;
    const float inset=low ? source.centerOffsetMeters-lo : hi-source.centerOffsetMeters;
    const float sign=atA ? -1.f:1.f;
    const auto lower=static_cast<std::size_t>(surface.cutStation);
    float station{};
    for (std::size_t i=1;i<=lower;++i) station+=std::hypot(content.centerline[i].x-content.centerline[i-1].x,
        content.centerline[i].z-content.centerline[i-1].z);
    if(lower+1<content.centerline.size()) station+=(surface.cutStation-lower)*std::hypot(
        content.centerline[lower+1].x-content.centerline[lower].x,content.centerline[lower+1].z-content.centerline[lower].z);
    struct Pair { ManagedFloat3 a,b,center,tangent; float station; };
    std::vector<Pair> pairs;
    for (std::size_t i=0;i<edge.size();++i) {
        // Exact endpoint derivative for the uniformly sampled quadratic edge,
        // keeping the inset line's first cross-section on the original road cut.
        const auto tangent=Unit(i==0 ? Add(Sub(Mul(edge[1],4),Mul(edge[0],3)),Mul(edge[2],-1)) :
            i+1==edge.size() ? Add(Sub(Mul(edge[i],3),Mul(edge[i-1],4)),edge[i-2]) : Sub(edge[i+1],edge[i-1]));
        if (Dot(tangent,tangent)<0.5f) return false;
        const ManagedFloat3 normal{-tangent.z,0,tangent.x};
        const auto center=Add(edge[i],Mul(normal,(left ? -1.f:1.f)*inset));
        if (!pairs.empty()) station+=sign*std::hypot(center.x-pairs.back().center.x,center.z-pairs.back().center.z);
        if (!std::isfinite(station) || !std::isfinite(center.x) || !std::isfinite(center.y) || !std::isfinite(center.z)) return false;
        pairs.push_back({Add(center,Mul(normal,-source.widthMeters*0.5f)),
            Add(center,Mul(normal,source.widthMeters*0.5f)),center,tangent,station});
    }
    const float period=source.stripeLengthMeters+source.gapLengthMeters;
    if (source.dashed && (!std::isfinite(period) || !std::isfinite(source.stripeLengthMeters) ||
        source.stripeLengthMeters<=0 || source.gapLengthMeters<0 || period<=0)) return false;
    for (std::size_t i=1;i<pairs.size();++i) {
        const auto& a=pairs[i-1];const auto& b=pairs[i];
        if (std::abs(b.station-a.station)<0.00001f) continue;
        const auto append=[&](float begin,float end) {
            const auto base=static_cast<std::uint32_t>(result.vertices.size());
            for (const float t:{begin,end}) {
                const auto tangent=Unit(Mix(a.tangent,b.tangent,t));
                const float u=std::lerp(a.station,b.station,t)/(source.dashed ? 1.f:source.longitudinalRepeatMeters);
                for (int side=0;side<2;++side) {
                    const auto p=Mix(side ? a.b:a.a,side ? b.b:b.a,t);
                    result.vertices.push_back({p.x,p.y+source.verticalOffsetMeters,p.z,u,
                        atA ? float(1-side):float(side),tangent.x*sign,tangent.z*sign});
                }
            }
            result.indices.insert(result.indices.end(),{base,base+1,base+2,base+1,base+3,base+2});
        };
        if (!source.dashed) append(0,1);
        else {
            const float first=std::min(a.station,b.station),last=std::max(a.station,b.station);
            for (float start=std::floor(first/period)*period;start<last;) {
                const float begin=std::max(first,start),end=std::min(last,start+source.stripeLengthMeters);
                if(end-begin>0.00001f) {
                    const float t0=(begin-a.station)/(b.station-a.station),t1=(end-a.station)/(b.station-a.station);
                    append(std::min(t0,t1),std::max(t0,t1));
                }
                const float next=start+period;if(next<=start) return false;start=next;
            }
        }
    }
    if (!result.vertices.empty()) {
        const auto& p=result.vertices.front();result.bounds={p.x,p.y,p.z,p.x,p.y,p.z};
        for (const auto& v:result.vertices) {
            result.bounds.minimumX=std::min(result.bounds.minimumX,v.x);result.bounds.maximumX=std::max(result.bounds.maximumX,v.x);
            result.bounds.minimumY=std::min(result.bounds.minimumY,v.y);result.bounds.maximumY=std::max(result.bounds.maximumY,v.y);
            result.bounds.minimumZ=std::min(result.bounds.minimumZ,v.z);result.bounds.maximumZ=std::max(result.bounds.maximumZ,v.z);
        }
    }
    output=std::move(result);return true;
} catch (...) { return false; }
}  // namespace wo_infrastructure::builder::segment_ownership
