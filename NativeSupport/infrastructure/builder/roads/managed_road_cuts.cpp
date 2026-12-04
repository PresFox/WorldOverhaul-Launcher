#include "builder/roads/managed_road_cuts.h"
#include "builder/core/builder_constants.h"
#include "builder/roads/managed_definition_facts.h"
#include "builder/junctions/managed_junction_geometry.h"
#include "builder/tools/lane_merge_policy.h"

#include <algorithm>
#include <cmath>
#include <limits>
#include <tuple>

namespace wo_infrastructure::builder::segment_ownership {
namespace {
namespace bcc = builder_core::constants;
constexpr const char* ConstantsSite = "managed_road_cuts";
// A builder constant (builder_constants.ini). nullopt: the key is missing (reported once by the helper); the caller
// skips the cut work that needs it.
std::optional<float> Const(const bcc::Key key) noexcept { return bcc::RequireFloat(key, ConstantsSite); }
}  // namespace
bool AlignManagedRoadLineCuts(const geometry_probe::RoadProbeLayer& source,
    std::span<const ManagedJunctionApproachSurface> surfaces,
    std::span<const ManagedRoadCut> cuts, std::vector<ManagedRoadCut>& output) noexcept {
    try {
        std::vector<ManagedRoadCut> result;
        const float scale=source.dashed ? 1.f:source.longitudinalRepeatMeters;
        if (source.indices.size()%6 || !std::isfinite(scale) || scale<=0) return false;
        for (const auto& cut:cuts) {
            const auto matches=[&](const auto& surface) {
                return surface.junctionId==cut.junctionId && surface.mouthBoundary.size()>1;
            };
            if (!cut.receivingOpening ||
                !std::any_of(surfaces.begin(),surfaces.end(),matches)) {
                result.push_back(cut);
                continue;
            }
            if (source.centerOffsetMeters+source.widthMeters*.5f<cut.minimumLateral ||
                source.centerOffsetMeters-source.widthMeters*.5f>cut.maximumLateral) continue;
            // Work in each original strip quad's UV distance frame. Mouth
            // points are already projected onto the actual receiving edge;
            // using a tangent-plane estimate here displaces shallow joins.
            for (std::size_t i=0;i<source.indices.size();i+=6) {
                for (std::size_t k=0;k<6;++k)
                    if (source.indices[i+k]>=source.vertices.size()) return false;
                const auto& a=source.vertices[source.indices[i]];
                const auto& b=source.vertices[source.indices[i+1]];
                const auto& c=source.vertices[source.indices[i+2]];
                const auto& d=source.vertices[source.indices[i+4]];
                const float x=(a.x+b.x)*.5f,z=(a.z+b.z)*.5f;
                const float dx=(c.x+d.x)*.5f-x,dz=(c.z+d.z)*.5f-z;
                const float length2=dx*dx+dz*dz;
                if (length2<.000001f) continue;
                const float tolerance=source.widthMeters+.05f;
                for (const auto& surface:surfaces) {
                    if (!matches(surface)) continue;
                    for (std::size_t j=1;j<surface.mouthBoundary.size();++j) {
                        auto p=surface.mouthBoundary[j-1],q=surface.mouthBoundary[j];
                        float u=((p.x-x)*dx+(p.z-z)*dz)/length2;
                        float v=((q.x-x)*dx+(q.z-z)*dz)/length2;
                        if (u>v) {std::swap(u,v);std::swap(p,q);}
                        const float lo=std::max(0.f,u),hi=std::min(1.f,v);
                        if (hi<=lo || v-u<.000001f) continue;
                        const auto nearEdge=[&](float t) {
                            const float f=(t-u)/(v-u);
                            const float ex=p.x+(q.x-p.x)*f-x-dx*t;
                            const float ez=p.z+(q.z-p.z)*f-z-dz*t;
                            return ex*ex+ez*ez<=tolerance*tolerance;
                        };
                        if (!nearEdge(lo) || !nearEdge(hi)) continue;
                        auto aligned=cut;
                        aligned.beginMeters=(a.u+(c.u-a.u)*lo)*scale;
                        aligned.endMeters=(a.u+(c.u-a.u)*hi)*scale;
                        aligned.longitudinalPerLateral=0;
                        result.push_back(aligned);
                    }
                }
            }
        }
        output=std::move(result);
        return true;
    } catch (...) { return false; }
}

bool ManagedRoadSeam::operator==(const ManagedRoadSeam& other) const noexcept {
    const auto same=[](const ManagedFloat3& a,const ManagedFloat3& b) {
        return a.x==b.x && a.y==b.y && a.z==b.z;
    };
    return side==other.side && stationMeters==other.stationMeters &&
        same(sourceCenter,other.sourceCenter) && same(sourceLateral,other.sourceLateral) &&
        same(sharedCenter,other.sharedCenter) && same(sharedMiter,other.sharedMiter);
}

namespace {
float HorizontalDistance(const ManagedFloat3& a, const ManagedFloat3& b) {
    return std::hypot(b.x - a.x, b.z - a.z);
}

geometry_probe::RoadProbeVertex Interpolate(
    const geometry_probe::RoadProbeVertex& a,
    const geometry_probe::RoadProbeVertex& b, const float t) {
    const auto blend = [t](const float first, const float second) {
        return std::lerp(first, second, t);
    };
    return {blend(a.x,b.x), blend(a.y,b.y), blend(a.z,b.z),
        blend(a.u,b.u), blend(a.v,b.v), blend(a.tangentX,b.tangentX),
        blend(a.tangentZ,b.tangentZ)};
}
}

namespace {
bool PavingInterval(ManagedFloat3 a,ManagedFloat3 b,const ManagedFloat3* triangle,
    float margin,float& begin,float& end) noexcept {
    if(std::max(a.x,b.x)+margin<std::min({triangle[0].x,triangle[1].x,triangle[2].x}) ||
        std::min(a.x,b.x)-margin>std::max({triangle[0].x,triangle[1].x,triangle[2].x}) ||
        std::max(a.z,b.z)+margin<std::min({triangle[0].z,triangle[1].z,triangle[2].z}) ||
        std::min(a.z,b.z)-margin>std::max({triangle[0].z,triangle[1].z,triangle[2].z}))return false;
    const auto cross=[](const auto& p,const auto& q,const auto& r) {
        return double(q.x-p.x)*(r.z-p.z)-double(q.z-p.z)*(r.x-p.x);
    };
    const double area=cross(triangle[0],triangle[1],triangle[2]);
    if(std::abs(area)<.000001)return false;
    const double sign=area>0 ? 1.:-1.;
    begin=0;end=1;
    for(unsigned i=0;i<3;++i) {
        const auto& p=triangle[i];const auto& q=triangle[(i+1)%3];
        const double pad=margin*std::hypot(q.x-p.x,q.z-p.z);
        const double x=sign*cross(p,q,a)+pad,y=sign*cross(p,q,b)+pad;
        if(x<0 && y<0)return false;
        if(x<0)begin=std::max(begin,float(-x/(y-x)));
        if(y<0)end=std::min(end,float(-x/(y-x)));
        if(end<=begin)return false;
    }
    return true;
}
}

bool ManagedSpanTouchesPaving(ManagedFloat3 a,ManagedFloat3 b,
    std::span<const ManagedFloat3> triangles,float margin) noexcept {
    for(std::size_t i=0;i+2<triangles.size();i+=3) {
        float begin{},end{};
        if(PavingInterval(a,b,triangles.data()+i,margin,begin,end))return true;
    }
    return false;
}

bool ManagedBridgeSideTouchesPaving(const ManagedSegmentContent& content,
    const ManagedRepeatedObject& object,std::span<const ManagedFloat3> triangles) noexcept {
    if(object.bridgeSide==ManagedBridgeSide::None || !object.bridgeSpanMeters || triangles.empty())return false;
    float station{},originStation{},best=std::numeric_limits<float>::infinity();
    ManagedFloat3 along{};
    // Locate the node origin on its original road-distance frame, then use
    // the already measured full side-mesh span rather than only its centre.
    for(std::size_t i=1;i<content.centerline.size();++i) {
        const auto a=content.centerline[i-1],b=content.centerline[i];
        const float dx=b.x-a.x,dz=b.z-a.z,length=std::hypot(dx,dz);
        if(length<.000001f)continue;
        const float t=std::clamp(((object.worldPosition.x-a.x)*dx+(object.worldPosition.z-a.z)*dz)/(length*length),0.f,1.f);
        const float error=std::hypot(object.worldPosition.x-a.x-t*dx,object.worldPosition.z-a.z-t*dz);
        if(error<best){best=error;originStation=station+t*length;along={dx/length,0,dz/length};}
        station+=length;
    }
    if(!std::isfinite(best))return false;
    const auto point=[&](float s) {
        return ManagedFloat3{object.worldPosition.x+along.x*(s-originStation),object.worldPosition.y,
            object.worldPosition.z+along.z*(s-originStation)};
    };
    return ManagedSpanTouchesPaving(point((*object.bridgeSpanMeters)[0]),point((*object.bridgeSpanMeters)[1]),triangles,.05f);
}

bool ClipManagedRoadLinePaving(const geometry_probe::RoadProbeLayer& source,
    std::span<const ManagedFloat3> triangles,geometry_probe::RoadProbeLayer& output) noexcept try {
    if(source.indices.size()%6 || triangles.size()%3)return false;
    auto result=source;result.vertices.clear();result.indices.clear();
    for(std::size_t i=0;i<source.indices.size();i+=6) {
        for(unsigned k=0;k<6;++k)if(source.indices[i+k]>=source.vertices.size())return false;
        const auto& a=source.vertices[source.indices[i]],&b=source.vertices[source.indices[i+1]];
        const auto& c=source.vertices[source.indices[i+2]],&d=source.vertices[source.indices[i+4]];
        const ManagedFloat3 start{(a.x+b.x)*.5f,(a.y+b.y)*.5f,(a.z+b.z)*.5f};
        const ManagedFloat3 finish{(c.x+d.x)*.5f,(c.y+d.y)*.5f,(c.z+d.z)*.5f};
        std::vector<std::pair<float,float>> covered;
        for(std::size_t t=0;t<triangles.size();t+=3) {
            float begin{},end{};
            // Include the stripe's inset band at a shared paving boundary.
            if(PavingInterval(start,finish,triangles.data()+t,source.widthMeters+.01f,begin,end))
                covered.emplace_back(begin,end);
        }
        std::sort(covered.begin(),covered.end());
        const auto append=[&](float begin,float end) {
            if(end-begin<.000001f)return;
            const auto base=static_cast<std::uint32_t>(result.vertices.size());
            result.vertices.insert(result.vertices.end(),{Interpolate(a,c,begin),Interpolate(b,d,begin),
                Interpolate(a,c,end),Interpolate(b,d,end)});
            result.indices.insert(result.indices.end(),{base,base+1,base+2,base+1,base+3,base+2});
        };
        float cursor{};
        for(const auto& [begin,end]:covered) {append(cursor,begin);cursor=std::max(cursor,end);}
        append(cursor,1);
    }
    output=std::move(result);return true;
} catch (...) {return false;}

bool BuildManagedRoadSeams(const ManagedJunctionNetwork& network,
    const WorldSegmentId segmentId,const ManagedSegmentContent& content,
    std::vector<ManagedRoadSeam>& output) noexcept {
    try {
        if (!segmentId || content.centerline.size()<2) return false;
        // ROAD_SEAM_MAX_MITER: a plain continuation sharper than this (1 + cos of the joint angle) gets no shared end plane.
        const auto maximumMiter=Const(bcc::Key::ROAD_SEAM_MAX_MITER);
        if (!maximumMiter) return false;
        float length{};
        for (std::size_t i=1;i<content.centerline.size();++i) {
            const float distance=HorizontalDistance(content.centerline[i-1],content.centerline[i]);
            if (!std::isfinite(distance)) return false;
            length+=distance;
        }
        if (!std::isfinite(length) || length<=0.00001f) return false;
        const auto finite=[](const ManagedFloat3& p) {
            return std::isfinite(p.x) && std::isfinite(p.y) && std::isfinite(p.z);
        };
        const auto frame=[&](const ManagedJunctionApproach& approach,
            ManagedFloat3& center,ManagedFloat3& lateral) {
            if (approach.ports.empty()) return false;
            const auto origin=approach.ports.front().worldPosition;
            ManagedFloat3 first=origin,last=origin;
            std::uint32_t firstIndex=NoLaneIndex,lastIndex{};
            double x{},y{},z{},width{};
            const auto include=[&](const auto& p) {
                if (!finite(p.worldPosition) || !std::isfinite(p.widthMeters) || p.widthMeters<=0)
                    return false;
                x+=(double(p.worldPosition.x)-origin.x)*p.widthMeters;
                y+=(double(p.worldPosition.y)-origin.y)*p.widthMeters;
                z+=(double(p.worldPosition.z)-origin.z)*p.widthMeters;
                width+=p.widthMeters;
                if (p.definitionLaneIndex<firstIndex) {firstIndex=p.definitionLaneIndex;first=p.worldPosition;}
                if (p.definitionLaneIndex>=lastIndex) {lastIndex=p.definitionLaneIndex;last=p.worldPosition;}
                return true;
            };
            for (const auto& p:approach.ports) if (!include(p)) return false;
            for (const auto& p:approach.dividers) if (!include(p)) return false;
            if (width<=0) return false;
            center={float(origin.x+x/width),float(origin.y+y/width),float(origin.z+z/width)};
            float nx=last.x-first.x,nz=last.z-first.z;
            if (firstIndex==lastIndex) {
                const float sign=approach.segmentSide==ManagedEndpointSide::A ? 1.f : -1.f;
                nx=-approach.outwardTangent.z*sign;nz=approach.outwardTangent.x*sign;
            }
            const float magnitude=std::hypot(nx,nz);
            if (!std::isfinite(magnitude) || magnitude<=0.00001f) return false;
            lateral={nx/magnitude,0,nz/magnitude};
            return finite(center);
        };
        std::vector<ManagedRoadSeam> next;
        for (const auto& junction:network.junctions) {
            if (!IsManagedRoadContinuation(junction) ||
                std::any_of(junction.approaches.begin(),junction.approaches.end(),[](const auto& a) {
                    return a.kind!=ManagedJunctionApproachKind::SegmentEnd;
                })) continue;
            const auto* a=&junction.approaches[0];
            const auto* b=&junction.approaches[1];
            if (std::tie(a->segmentId,a->segmentSide,a->id)>std::tie(b->segmentId,b->segmentSide,b->id))
                std::swap(a,b);
            if (a->segmentId!=segmentId && b->segmentId!=segmentId) continue;
            ManagedFloat3 ca,cb,na,nb;
            if (!frame(*a,ca,na) || !frame(*b,cb,nb)) return false;
            const float sign=a->segmentSide==b->segmentSide ? -1.f : 1.f;
            const float dot=std::clamp((na.x*nb.x+na.z*nb.z)*sign,-1.f,1.f);
            // Limit the miter to four road half-widths. Near a reversal an
            // endpoint-only miter cannot preserve a usable road ribbon; reject
            // preparation coherently for both segments instead of tearing it.
            if (1.f+dot<*maximumMiter) return false;
            const ManagedFloat3 common{float((double(ca.x)+cb.x)*0.5),
                float((double(ca.y)+cb.y)*0.5),float((double(ca.z)+cb.z)*0.5)};
            const ManagedFloat3 miter{(na.x+nb.x*sign)/(1.f+dot),0,
                (na.z+nb.z*sign)/(1.f+dot)};
            for (const bool second:{false,true}) {
                const auto* approach=second ? b : a;
                if (approach->segmentId!=segmentId) continue;
                if (std::any_of(next.begin(),next.end(),[&](const auto& seam) {
                    return seam.side==approach->segmentSide;
                })) return false;
                const float orientation=second ? sign : 1.f;
                next.push_back({approach->segmentSide,
                    approach->segmentSide==ManagedEndpointSide::A ? 0.f : length,
                    second ? cb : ca,second ? nb : na,common,
                    {miter.x*orientation,0,miter.z*orientation}});
            }
        }
        std::sort(next.begin(),next.end(),[](const auto& a,const auto& b) {return a.side<b.side;});
        output=std::move(next);
        return true;
    } catch (...) { return false; }
}

bool ApplyManagedRoadSeams(const geometry_probe::RoadProbeLayer& source,
    const std::span<const ManagedRoadSeam> seams,geometry_probe::RoadProbeLayer& output,
    bool& changed) noexcept {
    changed=false;
    try {
        auto next=source;
        if (seams.empty() || next.vertices.empty() || next.indices.empty()) {
            output=std::move(next);return true;
        }
        const float scale=source.dashed ? 1.f : source.longitudinalRepeatMeters;
        if (!std::isfinite(scale) || scale<=0) return false;
        for (const auto index:next.indices) if (index>=next.vertices.size()) return false;
        const auto finite=[](const ManagedFloat3& p) {
            return std::isfinite(p.x) && std::isfinite(p.y) && std::isfinite(p.z);
        };
        for (const auto& seam:seams)
            if (seam.side==ManagedEndpointSide::External || !std::isfinite(seam.stationMeters) ||
                seam.stationMeters<0 || !finite(seam.sourceCenter) || !finite(seam.sourceLateral) ||
                !finite(seam.sharedCenter) || !finite(seam.sharedMiter)) return false;
        bool moved{};
        for (std::size_t i=0;i<next.vertices.size();++i) {
            const auto& sourceVertex=source.vertices[i];
            const float station=sourceVertex.u*scale;
            if (!std::isfinite(station) || !std::isfinite(sourceVertex.x) ||
                !std::isfinite(sourceVertex.y) || !std::isfinite(sourceVertex.z)) return false;
            for (const auto& seam:seams) {
                if (seam.sourceCenter.x==seam.sharedCenter.x && seam.sourceCenter.y==seam.sharedCenter.y &&
                    seam.sourceCenter.z==seam.sharedCenter.z &&
                    std::abs(seam.sourceLateral.x-seam.sharedMiter.x)<0.000001f &&
                    std::abs(seam.sourceLateral.z-seam.sharedMiter.z)<0.000001f) continue;
                const float tolerance=std::max(0.0001f,std::abs(seam.stationMeters)*
                    std::numeric_limits<float>::epsilon()*4.f);
                if (std::abs(station-seam.stationMeters)>tolerance) continue;
                const double offset=(double(sourceVertex.x)-seam.sourceCenter.x)*seam.sourceLateral.x+
                    (double(sourceVertex.z)-seam.sourceCenter.z)*seam.sourceLateral.z;
                const ManagedFloat3 position{float(seam.sharedCenter.x+offset*seam.sharedMiter.x),
                    seam.sharedCenter.y+(sourceVertex.y-seam.sourceCenter.y),
                    float(seam.sharedCenter.z+offset*seam.sharedMiter.z)};
                if (!finite(position)) return false;
                if (std::abs(position.x-sourceVertex.x)<=0.0001f &&
                    std::abs(position.y-sourceVertex.y)<=0.0001f &&
                    std::abs(position.z-sourceVertex.z)<=0.0001f) continue;
                auto& vertex=next.vertices[i];
                vertex.x=position.x;vertex.y=position.y;vertex.z=position.z;
                moved=true;
            }
        }
        if (moved) {
            const auto& first=next.vertices.front();
            next.bounds={first.x,first.y,first.z,first.x,first.y,first.z};
            for (const auto& p:next.vertices) {
                next.bounds.minimumX=std::min(next.bounds.minimumX,p.x);
                next.bounds.minimumY=std::min(next.bounds.minimumY,p.y);
                next.bounds.minimumZ=std::min(next.bounds.minimumZ,p.z);
                next.bounds.maximumX=std::max(next.bounds.maximumX,p.x);
                next.bounds.maximumY=std::max(next.bounds.maximumY,p.y);
                next.bounds.maximumZ=std::max(next.bounds.maximumZ,p.z);
            }
        }
        output=std::move(next);changed=moved;
        return true;
    } catch (...) { return false; }
}

bool BuildManagedRoadCuts(const ManagedJunctionNetwork& network,
    const WorldSegmentId segmentId, const ManagedSegmentContent& content,
    std::vector<ManagedRoadCut>& output, std::size_t* const skippedInteriorArms) noexcept {
    try {
        if (skippedInteriorArms) *skippedInteriorArms = 0;
        if (!segmentId || content.centerline.size() < 2) return false;
        std::vector<float> distances(content.centerline.size());
        for (std::size_t i = 1; i < distances.size(); ++i) {
            const float length = HorizontalDistance(content.centerline[i-1],
                content.centerline[i]);
            if (!std::isfinite(length)) return false;
            // Preserve native sample stations across duplicate merge samples.
            distances[i] = distances[i-1] + length;
        }
        if (!std::isfinite(distances.back()) || distances.back() <= 0.00001f) return false;
        std::vector<ManagedRoadCut> next;
        std::size_t skipped{};
        for (const auto& junction : network.junctions) {
            // JUNCTION_ROUND.md C10 (J9): a turnaround has no boundary, cut, surface or paint.
            if (IsManagedTurnaroundJunction(junction)) continue;
            for (const auto& approach : junction.approaches) {
                if (approach.segmentId != segmentId) continue;
                // G3: a stale interior station (another junction's arm on a
                // re-sampled or shortened road) must not fail the whole road
                // into the renderer's all-or-nothing fallback. End arms stay strict.
                const bool interior = approach.kind == ManagedJunctionApproachKind::InteriorBefore ||
                    approach.kind == ManagedJunctionApproachKind::InteriorAfter;
                const auto sample = approach.kind == ManagedJunctionApproachKind::SegmentEnd ||
                    approach.kind == ManagedJunctionApproachKind::Branch ||
                    approach.kind == ManagedJunctionApproachKind::ReceivingRoadEnd ?
                    (approach.segmentSide == ManagedEndpointSide::A ? 0u :
                        static_cast<std::uint32_t>(distances.size()-1)) : approach.sampleInterval;
                if (approach.segmentSide == ManagedEndpointSide::External) return false;
                if (sample >= distances.size() ||
                    !std::isfinite(approach.intervalFraction) ||
                    approach.intervalFraction < 0 || approach.intervalFraction > 1) {
                    if (!interior) return false;
                    ++skipped;
                    continue;
                }
                const bool forward = approach.segmentSide == ManagedEndpointSide::A;
                const float station = static_cast<float>(sample) + approach.intervalFraction;
                const auto lower = static_cast<std::size_t>(std::floor(station));
                const float fraction = station - static_cast<float>(lower);
                if (lower >= distances.size() || (fraction && lower + 1 >= distances.size())) {
                    if (!interior) return false;
                    ++skipped;
                    continue;
                }
                const float originDistance = fraction ? std::lerp(distances[lower],
                    distances[lower+1], fraction) : distances[lower];
                auto guide = forward ? lower + 1 :
                    (fraction ? lower : (lower ? lower - 1 : distances.size()));
                while (guide < distances.size() && distances[guide] == originDistance)
                    guide = forward ? guide + 1 : (guide ? guide - 1 : distances.size());
                if (guide >= distances.size()) {
                    if (!interior) return false;
                    ++skipped;
                    continue;
                }
                const auto append = [&](const auto& input) {
                    if (input.boundary) {
                        const float cutStation = input.boundary->sampleStation;
                        if (!std::isfinite(cutStation) || cutStation < 0 ||
                            cutStation > static_cast<float>(distances.size()-1)) return false;
                        const auto cutLower = static_cast<std::size_t>(cutStation);
                        const float cutDistance = cutLower+1 == distances.size() ? distances.back() :
                            std::lerp(distances[cutLower], distances[cutLower+1], cutStation-cutLower);
                        next.push_back({junction.id, approach.id, input.definitionLaneIndex,
                            std::min(originDistance,cutDistance),std::max(originDistance,cutDistance)});
                        return true;
                    }
                    ManagedJunctionPort port;
                    port.worldPosition = input.worldPosition;
                    port.outwardGuide = input.outwardGuide;
                    port.widthMeters = input.widthMeters;
                    const float available = HorizontalDistance(port.worldPosition,
                        port.outwardGuide);
                    if (!std::isfinite(available) || available <= 0.00001f) return false;
                    const auto boundary = ManagedJunctionBoundaryPosition(port);
                    const float t = HorizontalDistance(port.worldPosition, boundary) / available;
                    if (!std::isfinite(t) || t < 0 || t > 1.0001f) return false;
                    const float boundaryDistance = std::lerp(originDistance,
                        distances[guide], std::clamp(t, 0.0f, 1.0f));
                    next.push_back({junction.id, approach.id, input.definitionLaneIndex,
                        std::min(originDistance, boundaryDistance),
                        std::max(originDistance, boundaryDistance)});
                    return true;
                };
                for (const auto& port : approach.ports) if (!append(port)) return false;
                for (const auto& divider : approach.dividers) if (!append(divider)) return false;
            }
        }
        std::sort(next.begin(), next.end(), [](const auto& a, const auto& b) {
            return std::tie(a.beginMeters, a.endMeters, a.junctionId,
                a.approachId, a.definitionLaneIndex) < std::tie(b.beginMeters,
                b.endMeters, b.junctionId, b.approachId, b.definitionLaneIndex);
        });
        output = std::move(next);
        if (skippedInteriorArms) *skippedInteriorArms = skipped;
        return true;
    } catch (...) { return false; }
}

namespace {
bool Driving(const ManagedLane& lane) {
    return (lane.capabilityBits & static_cast<std::uint64_t>(ManagedLaneCapability::RoadVehicles |
        ManagedLaneCapability::Tram | ManagedLaneCapability::Trolley))!=0;
}
bool Receiving(const ManagedJunctionApproach& a) {
    return a.kind==ManagedJunctionApproachKind::ReceivingRoadEnd ||
        a.kind==ManagedJunctionApproachKind::InteriorBefore || a.kind==ManagedJunctionApproachKind::InteriorAfter;
}
float Dot(ManagedFloat3 a,ManagedFloat3 b) { return a.x*b.x+a.z*b.z; }
ManagedFloat3 Sub(ManagedFloat3 a,ManagedFloat3 b) { return {a.x-b.x,a.y-b.y,a.z-b.z}; }
ManagedFloat3 Unit(ManagedFloat3 a) {
    const float d=std::hypot(a.x,a.z);
    return d>0.00001f ? ManagedFloat3{a.x/d,0,a.z/d} : ManagedFloat3{};
}
// Lane merge / split taper (ManagedJunctionApproach::laneMerge). No mouth and
// no paving: the branch lane surface runs to the join. Over the contact zone
// (branch.laneMergeOverlapMeters / laneMergeHostOverlapMeters, from
// BuildManagedJunctionBoundaries) the host loses its roadside (sidewalk,
// roadside objects, bridge side walls) and its outside edge line on the
// branch side; a dashed lane line stays only where the two lanes run side by
// side (laneMergeDash*). The branch loses everything but its driving lane
// surface (sidewalks, lines, objects, bridge pieces) up to the contact end, or
// whole when it never leaves the host. Foundations are kept
// (receivingOpening cuts never apply to Foundation layers).
// The dashed host edge line at a merge: ROAD_MERGE_LINE_DASH_LENGTH / ROAD_MERGE_LINE_GAP_LENGTH; host objects this far
// inside the edge are cut too: ROAD_MERGE_HOST_OBJECT_INSET.
// Host station frame: centreline point and authored-oriented lateral (render
// layers, roadside objects and cut lateral ranges use authored offsets; bridge
// side walls are matched physically against this frame). Never the host
// approach's physicalOrigin: for a road end without an explicit origin that
// is its first usable port (live round 3 2026-10-07: a ramp joined to lane 0
// sat at lateral 0 from it and got no host cuts at all).
bool LaneMergeHostFrame(const ManagedSegmentContent& content,const ManagedJunctionApproach& a,
    float& originDistance,ManagedFloat3& centre,ManagedFloat3& lateral) {
    const auto& c=content.centerline;
    if (c.size()<2) return false;
    std::size_t lower{},upper{};
    float t{};
    if (a.kind==ManagedJunctionApproachKind::ReceivingRoadEnd) {
        lower=upper=a.segmentSide==ManagedEndpointSide::A ? 0:c.size()-1;
    } else {
        if (a.sampleInterval>=c.size() || !std::isfinite(a.intervalFraction)) return false;
        lower=a.sampleInterval;upper=std::min(lower+1,c.size()-1);
        t=std::clamp(a.intervalFraction,0.0f,1.0f);
    }
    originDistance=0;
    for (std::size_t i=1;i<=lower;++i) originDistance+=HorizontalDistance(c[i-1],c[i]);
    originDistance+=t*HorizontalDistance(c[lower],c[upper]);
    centre={std::lerp(c[lower].x,c[upper].x,t),std::lerp(c[lower].y,c[upper].y,t),std::lerp(c[lower].z,c[upper].z,t)};
    const auto frame=lane_merge::AuthoredLateral(content,t<0.5f ? lower:upper);
    if (!frame || !std::isfinite(originDistance)) return false;
    lateral=*frame;
    return std::isfinite(centre.x) && std::isfinite(centre.z);
}
// Side of a lane-merge branch in the host's authored frame: the socket (the
// branch's join point, on the host lane it consumed) against the host
// centreline; for a central socket (one-lane host) the branch lane's next
// sample away from the join.
float LaneMergeBranchSide(const ManagedJunctionApproach& branch,ManagedFloat3 centre,ManagedFloat3 lateral) {
    // TOOL_SNAP_BRANCH_SIDE_THRESHOLD: a socket closer to the host centreline than this is central. 0 (no side) when the
    // key is missing.
    const auto centralOffset=Const(bcc::Key::TOOL_SNAP_BRANCH_SIDE_THRESHOLD);
    if (!centralOffset) return 0.0f;
    const float socket=Dot(Sub(branch.physicalOrigin,centre),lateral);
    if (std::isfinite(socket) && std::abs(socket)>=*centralOffset) return socket>0 ? 1.0f:-1.0f;
    float best{};
    for (const auto& p:branch.ports) {
        const float guide=Dot(Sub(p.outwardGuide,centre),lateral);
        if (std::isfinite(guide) && std::abs(guide)>std::abs(best)) best=guide;
    }
    return std::abs(best)>=0.05f ? (best>0 ? 1.0f:-1.0f) : 0.0f;
}
// Branch trim over [begin, end] of the branch road (or a branch continuation
// piece): every non-driving surface, its lines and objects.
void EmitLaneMergeBranchTrim(const ManagedJunctionId junctionId,const ManagedJunctionApproach& branch,
    const ManagedSegmentContent& content,const geometry_probe::RoadProbeLayerKind kind,const bool objects,
    const float begin,const float end,std::vector<ManagedRoadCut>& output) {
    const auto branchOutward=Unit(branch.outwardTangent);
    // The host frame of the contact lets the object trim keep what
    // stands clear of the host (the outer wall, structure beyond the
    // host pavement); live 2026-10-07 follow-up.
    const auto& toward=branch.laneMergeTowardBranch;
    const bool hostFrame=Dot(toward,toward)>0.5f && std::isfinite(branch.laneMergeHostCentre.x) &&
        std::isfinite(branch.laneMergeHostCentre.z) && std::isfinite(branch.laneMergeHostPavementEdgeMeters) &&
        std::isfinite(branch.laneMergeHostDrivingEdgeMeters);
    const auto append=[&](std::uint32_t index) {
        ManagedRoadCut cut{junctionId,branch.id,index,begin,end};
        cut.receivingOpening=true;
        cut.laneMergeTrim=true;
        cut.receivingOrigin=hostFrame ? branch.laneMergeHostCentre:branch.physicalOrigin;
        cut.receivingLateral=hostFrame ? toward:ManagedFloat3{-branchOutward.z,0,branchOutward.x};
        cut.laneMergeHostFrame=hostFrame;
        cut.hostPavementEdgeMeters=branch.laneMergeHostPavementEdgeMeters;
        cut.hostDrivingEdgeMeters=branch.laneMergeHostDrivingEdgeMeters;
        output.push_back(cut);
    };
    if (objects || kind==geometry_probe::RoadProbeLayerKind::RoadLine) append(NoLaneIndex);
    else for (const auto& lane:content.lanes)
        if (!Driving(lane)) append(lane.definitionLaneIndex);
}
// Along-host contact reach of a lane-merge branch: from the join until the
// branch pavement clears the host pavement.
float LaneMergeReach(const ManagedJunctionApproach& branch) {
    return branch.laneMergeHostOverlapMeters>0.01f ? branch.laneMergeHostOverlapMeters:branch.laneMergeOverlapMeters;
}
// Host contact range of one lane-merge branch on one host road, in that
// road's station frame: from `center` (the join's station, possibly past the
// road ends on a continuation piece) toward `sign` over the contact reach.
// side: the branch side in the road's authored frame (frameLateral).
// dashFromBegin: the start road's heading is positive, so its gap pattern is
// anchored at its low station. A continuation keeps that phase: anchored low
// when dashFromBegin==(sign>0) (every incident range), else at the high
// station (a continuation authored against the start road, bridge_B K4).
// railingFromBegin: an interior (unsplit) host opens its railing and roadside
// objects only from where the branch pavement passes the host pavement edge
// (laneMergeRailingBeginMeters, no_split G1); laneMergeJoinMeters marks that
// station. Edge lines and sidewalks keep the whole contact.
void EmitLaneMergeHostRange(const ManagedJunctionId junctionId,const ManagedJunctionApproachId approachId,
    const ManagedJunctionApproach& branch,const ManagedSegmentContent& content,
    const geometry_probe::RoadProbeLayerKind kind,const bool objects,const float side,const float center,
    const float sign,const bool dashFromBegin,const bool railingFromBegin,const ManagedFloat3 frameOrigin,
    const ManagedFloat3 frameLateral,std::vector<ManagedRoadCut>& output) {
    const auto dashMeters=Const(bcc::Key::ROAD_MERGE_LINE_DASH_LENGTH);
    const auto gapMeters=Const(bcc::Key::ROAD_MERGE_LINE_GAP_LENGTH);
    const auto objectInset=Const(bcc::Key::ROAD_MERGE_HOST_OBJECT_INSET);
    // A missing constant opens no host range.
    if (!dashMeters || !gapMeters || !objectInset || !(*dashMeters>0)) return;
    const float LaneMergeDashMeters=*dashMeters,LaneMergeGapMeters=*gapMeters;
    const float reach=LaneMergeReach(branch);
    const float far=center+sign*reach;
    float low=std::numeric_limits<float>::infinity(),high=-low;
    for (const auto& lane:content.lanes) if (Driving(lane)) {
        low=std::min(low,lane.centerOffsetMeters-lane.widthMeters*0.5f);
        high=std::max(high,lane.centerOffsetMeters+lane.widthMeters*0.5f);
    }
    const float roadEdge=side>0 ? high:low;
    if (!std::isfinite(roadEdge)) return;
    const auto push=[&](std::uint32_t index,float first,float last,float left,float right,float join) {
        if (!(last-first>0.001f)) return;
        ManagedRoadCut cut{junctionId,approachId,index,first,last};
        cut.minimumLateral=left;cut.maximumLateral=right;
        cut.receivingOpening=true;
        cut.receivingOrigin=frameOrigin;cut.receivingLateral=frameLateral;
        cut.laneMergeJoinMeters=join;
        output.push_back(cut);
    };
    const float none=std::numeric_limits<float>::quiet_NaN();
    const float first=std::min(center,far),last=std::max(center,far);
    const auto append=[&](std::uint32_t index,float left,float right) {
        push(index,first,last,left,right,none);
    };
    const float inf=std::numeric_limits<float>::infinity();
    if (objects) {
        float objectFirst=first,objectLast=last,join=none;
        if (railingFromBegin) {
            const float begin=std::isfinite(branch.laneMergeRailingBeginMeters) ?
                std::clamp(branch.laneMergeRailingBeginMeters,0.0f,reach):0.0f;
            join=center+sign*begin;
            objectFirst=std::min(join,far);objectLast=std::max(join,far);
        }
        // Roadside objects stand at or beyond the carriageway edge.
        if (side>0) push(NoLaneIndex,objectFirst,objectLast,roadEdge-*objectInset,inf,join);
        else push(NoLaneIndex,objectFirst,objectLast,-inf,roadEdge+*objectInset,join);
    } else if (kind==geometry_probe::RoadProbeLayerKind::RoadLine) {
        float lineLow=roadEdge-0.05f,lineHigh=roadEdge+0.05f;
        for (const auto& layer:content.renderLayers) {
            if (layer.kind!=ManagedRenderLayerKind::Line ||
                !IsManagedRoadEdgeLine(layer.centerOffsetMeters,layer.widthMeters,roadEdge)) continue;
            lineLow=std::min(lineLow,layer.centerOffsetMeters-layer.widthMeters*0.5f);
            lineHigh=std::max(lineHigh,layer.centerOffsetMeters+layer.widthMeters*0.5f);
        }
        // The outside edge line goes over the whole contact (live
        // 2026-10-07, screenshot 41: it resumed while the branch still
        // touched the host). Only where the lanes run side by side
        // does it stay as a dashed lane line: cut the gaps there, keep
        // the dashes (LaneMergeDash/Gap metres).
        float dashFirst=std::clamp(center+sign*branch.laneMergeDashBeginMeters,first,last);
        float dashLast=std::clamp(center+sign*branch.laneMergeDashEndMeters,first,last);
        if (dashFirst>dashLast) std::swap(dashFirst,dashLast);
        if (!(dashLast-dashFirst>=LaneMergeDashMeters)) push(NoLaneIndex,first,last,lineLow,lineHigh,none);
        else {
            push(NoLaneIndex,first,dashFirst,lineLow,lineHigh,none);
            if (dashFromBegin==(sign>0)) {
                for (float at=dashFirst+LaneMergeDashMeters;at<dashLast;at+=LaneMergeDashMeters+LaneMergeGapMeters)
                    push(NoLaneIndex,at,std::min(dashLast,at+LaneMergeGapMeters),lineLow,lineHigh,none);
            } else {
                for (float at=dashLast-LaneMergeDashMeters;at>dashFirst;at-=LaneMergeDashMeters+LaneMergeGapMeters)
                    push(NoLaneIndex,std::max(dashFirst,at-LaneMergeGapMeters),at,lineLow,lineHigh,none);
            }
            push(NoLaneIndex,dashLast,last,lineLow,lineHigh,none);
        }
    } else {
        for (const auto& lane:content.lanes) {
            if (Driving(lane) || HasFeature(lane.features,ManagedLaneFeature::Divider)) continue;
            if ((lane.centerOffsetMeters-roadEdge)*side<=0) continue;
            if (side>0) append(lane.definitionLaneIndex,roadEdge,inf);
            else append(lane.definitionLaneIndex,-inf,roadEdge);
        }
    }
}
bool InteriorArm(const ManagedJunctionApproach& a) {
    return a.kind==ManagedJunctionApproachKind::InteriorBefore || a.kind==ManagedJunctionApproachKind::InteriorAfter;
}
void AppendLaneMergeCuts(const ManagedJunction& junction,const WorldSegmentId segmentId,
    const ManagedSegmentContent& content,const geometry_probe::RoadProbeLayerKind kind,
    const bool objects,const float total,std::vector<ManagedRoadCut>& output) {
    for (const auto& branch:junction.approaches) {
        if (branch.kind!=ManagedJunctionApproachKind::Branch || !branch.laneMerge) continue;
        const float overlap=branch.laneMergeOverlapMeters;
        if (!std::isfinite(overlap) || overlap<=0.01f) continue;
        const auto branchOutward=Unit(branch.outwardTangent);
        if (branch.segmentId==segmentId) {
            const bool sideA=branch.segmentSide==ManagedEndpointSide::A;
            // Past the join itself the bridge end cap overhangs (negative U at
            // A, beyond the length at B); the trim covers it as well. A taper
            // that never leaves the host is trimmed whole, its far end piece
            // included (it stands on the host as well).
            constexpr float CapMarginMeters=1000.0f;
            const bool whole=branch.laneMergeReachesEnd;
            const float begin=sideA || whole ? -CapMarginMeters:std::max(0.0f,total-overlap);
            const float end=!sideA || whole ? total+CapMarginMeters:std::min(total,overlap);
            if (end<=begin) continue;
            EmitLaneMergeBranchTrim(junction.id,branch,content,kind,objects,begin,end,output);
            continue;
        }
        for (const auto& a:junction.approaches) {
            if (a.segmentId!=segmentId || !Receiving(a)) continue;
            // G2: both interior arms of one station give the same range (same
            // station, same along); the After arm emits it.
            if (a.kind==ManagedJunctionApproachKind::InteriorBefore &&
                std::any_of(junction.approaches.begin(),junction.approaches.end(),[&](const auto& other) {
                    return other.kind==ManagedJunctionApproachKind::InteriorAfter && other.segmentId==segmentId;
                })) continue;
            const float direction=a.segmentSide==ManagedEndpointSide::A ? 1.0f:-1.0f;
            const auto outward=Unit(a.outwardTangent);
            const ManagedFloat3 along{outward.x*direction,0,outward.z*direction};
            float originDistance{};
            ManagedFloat3 centre{},normal{};
            if (!LaneMergeHostFrame(content,a,originDistance,centre,normal)) continue;
            const float heading=Dot(branchOutward,along);
            const float side=LaneMergeBranchSide(branch,centre,normal);
            if (side==0 || std::abs(heading)<0.0001f) continue;
            const float center=originDistance+Dot(Sub(branch.physicalOrigin,centre),along);
            EmitLaneMergeHostRange(junction.id,a.id,branch,content,kind,objects,side,center,
                heading>0 ? 1.0f:-1.0f,heading>0,InteriorArm(a),centre,normal,output);
        }
    }
}
// Lane-merge contact on a road that is not an approach of the merge: a host
// or branch continuation piece reached across through nodes (bridge_B Part 1
// step 2, Part 2 step 8; geometric walk of CollectManagedLaneMergeChains).
// Host steps open the host range in this road's own frame; branch steps trim
// the branch continuation up to where it clears the host (skipped when
// hostOnly: railing cuts must never carry a branch trim, K5).
constexpr float ChainPrefilterMarginMeters=25.0f;
void AppendLaneMergeChainCuts(const ManagedJunctionNetwork& network,const WorldSegmentId segmentId,
    const ManagedSegmentContent& content,const geometry_probe::RoadProbeLayerKind kind,const bool objects,
    const float total,const bool hostOnly,std::vector<ManagedRoadCut>& output) {
    const auto& c=content.centerline;
    if (!segmentId || c.size()<2 || !std::isfinite(total) || total<=0.00001f) return;
    // ROAD_MERGE_CHAIN_ALONGSIDE_MIN_COS: a continuation piece lies alongside the host when |cos| reaches this.
    const auto alongsideCosine=Const(bcc::Key::ROAD_MERGE_CHAIN_ALONGSIDE_MIN_COS);
    if (!alongsideCosine) return;
    std::optional<ManagedJunctionIncidence> incident;
    std::vector<ManagedLaneMergeChainStep> steps;
    const auto approachOf=[](const ManagedJunction& junction,ManagedJunctionApproachId id) -> const ManagedJunctionApproach* {
        const auto found=std::find_if(junction.approaches.begin(),junction.approaches.end(),
            [&](const auto& a) {return a.id==id;});
        return found==junction.approaches.end() ? nullptr:&*found;
    };
    for (const auto& merge:network.junctions) {
        if (merge.runtimeUnavailable || !IsManagedLaneMergeJunction(merge) ||
            std::any_of(merge.approaches.begin(),merge.approaches.end(),[&](const auto& a) {
                return a.segmentId==segmentId;
            })) continue;
        // Cheap reach test before the walk: a contact cannot touch a road
        // whose ends both lie farther from the join than the contact itself.
        const bool inReach=std::any_of(merge.approaches.begin(),merge.approaches.end(),[&](const auto& b) {
            if (b.kind!=ManagedJunctionApproachKind::Branch || !b.laneMerge ||
                !std::isfinite(b.laneMergeOverlapMeters) || b.laneMergeOverlapMeters<=0.01f) return false;
            const float limit=std::max(LaneMergeReach(b),b.laneMergeOverlapMeters)+ChainPrefilterMarginMeters;
            return std::min(HorizontalDistance(c.front(),b.physicalOrigin),
                HorizontalDistance(c.back(),b.physicalOrigin))<=limit;
        });
        if (!inReach) continue;
        if (!incident) incident=BuildManagedJunctionIncidence(network);
        if (!CollectManagedLaneMergeChains(network,merge,true,steps,&*incident)) continue;
        for (const auto& step:steps) {
            if (step.segmentId!=segmentId) continue;
            if (step.entrySide!=ManagedEndpointSide::A && step.entrySide!=ManagedEndpointSide::B) continue;
            const auto* branch=approachOf(merge,step.branchApproachId);
            if (!branch) continue;
            const float overlap=branch->laneMergeOverlapMeters;
            if (!std::isfinite(overlap) || overlap<=0.01f) continue;
            const float reach=LaneMergeReach(*branch);
            if (!std::isfinite(reach) || reach<=0.01f) continue;
            const bool entryA=step.entrySide==ManagedEndpointSide::A;
            const auto bo=Unit(branch->outwardTangent);
            if (Dot(bo,bo)<0.5f) continue;
            if (step.side==ManagedLaneMergeChainSide::Host) {
                const auto* start=approachOf(merge,step.startApproachId);
                if (!start) continue;
                const std::size_t s=entryA ? 0:c.size()-1;
                const auto lateral=lane_merge::AuthoredLateral(content,s);
                if (!lateral) continue;
                // Station direction at the entry: the first (A) or last (B)
                // non-degenerate chord.
                ManagedFloat3 along{};
                for (std::size_t k=1;k<c.size() && Dot(along,along)<0.5f;++k) {
                    const std::size_t i=entryA ? k:c.size()-k;
                    along=Unit(Sub(c[i],c[i-1]));
                }
                if (Dot(along,along)<0.5f) continue;
                // The incident formula in this road's frame: the join's
                // station, past the entry end.
                const float center=(entryA ? 0.0f:total)+Dot(Sub(branch->physicalOrigin,c[s]),along);
                const float heading=Dot(bo,along);
                if (!std::isfinite(center) || std::abs(heading)<0.0001f) continue;
                const float sign=heading>=0 ? 1.0f:-1.0f;
                float side{};
                const auto& toward=branch->laneMergeTowardBranch;
                if (Dot(toward,toward)>0.5f) {
                    const float facing=Dot(Unit(toward),*lateral);
                    if (!(std::abs(facing)>=*alongsideCosine)) continue;
                    side=facing>0 ? 1.0f:-1.0f;
                } else side=LaneMergeBranchSide(*branch,c[s],*lateral);
                if (side==0) continue;
                const float far=center+sign*reach;
                if (!(std::min(total,std::max(center,far))-std::max(0.0f,std::min(center,far))>0.01f)) continue;
                // The start road's dash phase (its incident heading).
                const auto startOutward=Unit(start->outwardTangent);
                const float startDirection=start->segmentSide==ManagedEndpointSide::A ? 1.0f:-1.0f;
                const bool dashFromBegin=Dot(bo,ManagedFloat3{startOutward.x*startDirection,0,
                    startOutward.z*startDirection})>0;
                EmitLaneMergeHostRange(merge.id,start->id,*branch,content,kind,objects,side,center,sign,
                    dashFromBegin,InteriorArm(*start),c[s],*lateral,output);
                continue;
            }
            if (hostOnly) continue;
            // Only a piece the measured contact covers (laneMergeChain) is trimmed, as its markings are. A course that
            // cleared the host earlier and comes back across it (a ramp looping over its own host, live 2026-10-24:
            // chain=[], yet the crossing piece lost its whole deck) bridges the host there; it does not merge.
            if (std::none_of(branch->laneMergeChain.begin(),branch->laneMergeChain.end(),
                    [&](const auto& piece) {return piece.segmentId==segmentId;})) continue;
            // Branch continuation: needs the measured host frame.
            const auto& toward=branch->laneMergeTowardBranch;
            if (!(Dot(toward,toward)>0.5f) || !std::isfinite(branch->laneMergeHostCentre.x) ||
                !std::isfinite(branch->laneMergeHostCentre.z) ||
                !std::isfinite(branch->laneMergeHostPavementEdgeMeters) ||
                !std::isfinite(branch->laneMergeHostDrivingEdgeMeters)) continue;
            const auto t=Unit(toward);
            ManagedFloat3 u{t.z,0,-t.x};
            if (Dot(u,bo)<0) u={-u.x,0,-u.z};
            const auto alongHost=[&](const ManagedFloat3& p) {return Dot(Sub(p,branch->physicalOrigin),u);};
            const auto point=[&](std::size_t k) -> const ManagedFloat3& {return c[entryA ? k:c.size()-1-k];};
            if (!(alongHost(point(0))<reach-0.01f)) continue;
            // From the entry to the first crossing of the contact reach.
            float travelled{},crossing=std::numeric_limits<float>::quiet_NaN();
            for (std::size_t k=1;k<c.size();++k) {
                const float chord=HorizontalDistance(point(k-1),point(k));
                const float a0=alongHost(point(k-1)),a1=alongHost(point(k));
                if (a1>=reach) {
                    const float f=a1-a0>1e-6f ? std::clamp((reach-a0)/(a1-a0),0.0f,1.0f):1.0f;
                    crossing=travelled+chord*f;
                    break;
                }
                travelled+=chord;
            }
            constexpr float CapMarginMeters=1000.0f;
            // Never reaching the reach: the whole piece, and its far end cap
            // only when the contact never ends.
            const bool reached=std::isfinite(crossing);
            const float extent=reached ? std::min(total,crossing):total;
            const bool farCap=!reached && branch->laneMergeReachesEnd;
            const float begin=entryA ? -CapMarginMeters:(farCap ? -CapMarginMeters:total-extent);
            const float end=entryA ? (farCap ? total+CapMarginMeters:extent):total+CapMarginMeters;
            if (end<=begin) continue;
            EmitLaneMergeBranchTrim(merge.id,*branch,content,kind,objects,begin,end,output);
        }
    }
}
// Ordinary (non-merge) side join of a road-bridge branch (round 3, live
// 2026-10-07 screenshot 38): the branch's native deck end piece and its end
// railings stand inside the host's footprint, showing a bare wedge deck and
// railings across the host. Trim the branch's native bridge pieces (and
// roadside objects) whose span centre lies before the point where the branch
// centreline clears the host's outer port edge. Objects pass only; the deck
// surface layers keep the ordinary mouth cuts.
// The branch bridge drops deck and railing until it clears the host edge plus ROAD_BRIDGE_BRANCH_TRIM_MARGIN.
// A road end grown into the junction with a vehicle lane: the second T of a cross joins the host's side like a Branch
// (user 2026-10-27), so the side-join rules treat it as one.
bool IsVehicleSegmentEnd(const ManagedJunctionApproach& a) noexcept {
    if (a.kind!=ManagedJunctionApproachKind::SegmentEnd) return false;
    return std::any_of(a.ports.begin(),a.ports.end(),[](const auto& p) {
        return HasCapability(p.capabilities,ManagedLaneCapability::RoadVehicles) ||
            HasCapability(p.capabilities,ManagedLaneCapability::Tram) ||
            HasCapability(p.capabilities,ManagedLaneCapability::Trolley);
    });
}
void AppendOrdinaryBridgeBranchTrim(const ManagedJunction& junction,const WorldSegmentId segmentId,
    const ManagedSegmentContent& content,const float total,std::vector<ManagedRoadCut>& output) {
    const auto& identity=content.definitionIdentity;
    if (identity.manager!=0 || !IsManagedBridgeDefinition(identity) || content.centerline.size()<2) return;
    const auto trimMargin=Const(bcc::Key::ROAD_BRIDGE_BRANCH_TRIM_MARGIN);
    if (!trimMargin) return;
    for (const auto& branch:junction.approaches) {
        if ((branch.kind!=ManagedJunctionApproachKind::Branch && !IsVehicleSegmentEnd(branch)) ||
            branch.segmentId!=segmentId || branch.laneMerge) continue;
        std::vector<ManagedFloat3> course(content.centerline.begin(),content.centerline.end());
        const bool sideA=branch.segmentSide==ManagedEndpointSide::A;
        if (!sideA) std::reverse(course.begin(),course.end());
        float footprint{};
        for (const auto& a:junction.approaches) {
            if (a.segmentId==segmentId || !Receiving(a)) continue;
            const auto along=Unit(a.outwardTangent);
            if (Dot(along,along)<0.5f) continue;
            const ManagedFloat3 normal{-along.z,0,along.x};
            float half{};
            for (const auto& port:a.ports)
                half=std::max(half,std::abs(Dot(Sub(port.worldPosition,a.physicalOrigin),normal))+
                    port.widthMeters*0.5f);
            if (!std::isfinite(half) || half<=0) continue;
            footprint=std::max(footprint,lane_merge::OverlapLengthMeters(course,a.physicalOrigin,
                a.outwardTangent,half+*trimMargin));
        }
        // Never clear: geometry is not a side join; keep the branch intact.
        if (!(footprint>0.01f) || footprint>=total-0.01f) continue;
        constexpr float CapMarginMeters=1000.0f;
        ManagedRoadCut cut{junction.id,branch.id,NoLaneIndex,
            sideA ? -CapMarginMeters:total-footprint,sideA ? footprint:total+CapMarginMeters};
        cut.laneMergeTrim=true;
        output.push_back(cut);
    }
}
// A roadside opening of the receiving road: a Branch, or a road end grown into the junction (SegmentEnd), which is what
// the second T of a cross is (user 2026-10-27: the host's edge line ran across its mouth; the divider opening has the same
// rule since live J6, ManagedJunctionDividerOpening). A footpath or pedestrian-only end opens nothing.
bool RoadsideMouth(const ManagedJunctionApproach& branch, const ManagedJunctionApproach& receiving) noexcept {
    if (branch.kind==ManagedJunctionApproachKind::Branch) return true;
    return branch.segmentId!=receiving.segmentId && IsVehicleSegmentEnd(branch);
}
bool BuildRenderCuts(const ManagedJunctionNetwork& network,
    const WorldSegmentId segmentId, const ManagedSegmentContent& content,
    const geometry_probe::RoadProbeLayerKind kind, const bool objects,
    std::vector<ManagedRoadCut>& output) noexcept {
    try {
    if (!BuildManagedRoadCuts(network, segmentId, content, output)) return false;
    std::erase_if(output, [&](const auto& cut) {
        const auto junction = std::find_if(network.junctions.begin(), network.junctions.end(),
            [&](const auto& value) { return value.id == cut.junctionId; });
        if (junction != network.junctions.end() &&
            (IsManagedReceivingRoadContinuation(*junction) || IsManagedPedestrianSideJunction(*junction) ||
             IsManagedLaneMergeJunction(*junction))) return true;
        return junction != network.junctions.end() &&
            std::any_of(junction->approaches.begin(), junction->approaches.end(),
                [&](const auto& approach) {
                    return approach.segmentId == segmentId &&
                        (approach.kind == ManagedJunctionApproachKind::InteriorBefore ||
                         approach.kind == ManagedJunctionApproachKind::InteriorAfter ||
                         approach.kind == ManagedJunctionApproachKind::ReceivingRoadEnd);
                });
    });
    float total{};
    for (std::size_t i=1;i<content.centerline.size();++i)
        total+=HorizontalDistance(content.centerline[i-1],content.centerline[i]);
    for (const auto& junction:network.junctions) {
        if (IsManagedTurnaroundJunction(junction)) continue;  // JUNCTION_ROUND.md C10 (J9)
        if (IsManagedReceivingRoadContinuation(junction) || IsManagedPedestrianSideJunction(junction)) continue;
        if (IsManagedLaneMergeJunction(junction)) {
            AppendLaneMergeCuts(junction,segmentId,content,kind,objects,total,output);
            continue;
        }
        if (objects) AppendOrdinaryBridgeBranchTrim(junction,segmentId,content,total,output);
        for (const auto& a:junction.approaches) {
            if (a.segmentId!=segmentId || !Receiving(a)) continue;
            // An interior arm skipped by BuildManagedRoadCuts (G3) has no
            // station on this content.
            if (a.kind!=ManagedJunctionApproachKind::ReceivingRoadEnd &&
                (a.sampleInterval>=content.centerline.size() ||
                 !(a.intervalFraction>=0 && a.intervalFraction<=1))) continue;
            const float direction=a.segmentSide==ManagedEndpointSide::A ? 1.0f:-1.0f;
            const auto outward=Unit(a.outwardTangent);
            const ManagedFloat3 along{outward.x*direction,0,outward.z*direction};
            // Cuts use authored lane offsets and centreline distance. A rebuilt
            // approach's physicalOrigin may instead be its first lane centre.
            ManagedFloat3 normal{-along.z,0,along.x};
            if (a.ports.size()>1) {
                const auto pair=std::minmax_element(a.ports.begin(),a.ports.end(),[](const auto& x,const auto& y) {
                    return x.definitionLaneIndex<y.definitionLaneIndex;
                });
                const auto n=Unit(Sub(pair.second->worldPosition,pair.first->worldPosition));
                if (Dot(n,n)>0.5f) normal=n;
            }
            const auto sample=a.kind==ManagedJunctionApproachKind::ReceivingRoadEnd ?
                (a.segmentSide==ManagedEndpointSide::A ? 0u:content.centerline.size()-1):a.sampleInterval;
            const auto next=std::min(sample+1,content.centerline.size()-1);
            const float fraction=a.kind==ManagedJunctionApproachKind::ReceivingRoadEnd ? 0.f:a.intervalFraction;
            float originDistance{};
            for (std::size_t i=1;i<=sample;++i)
                originDistance+=HorizontalDistance(content.centerline[i-1],content.centerline[i]);
            originDistance+=fraction*HorizontalDistance(content.centerline[sample],content.centerline[next]);
            const auto firstPoint=content.centerline[sample],nextPoint=content.centerline[next];
            const ManagedFloat3 hostCenter{std::lerp(firstPoint.x,nextPoint.x,fraction),
                std::lerp(firstPoint.y,nextPoint.y,fraction),std::lerp(firstPoint.z,nextPoint.z,fraction)};
            float low=std::numeric_limits<float>::infinity(),high=-low;
            for (const auto& lane:content.lanes) if (Driving(lane)) {
                low=std::min(low,lane.centerOffsetMeters-lane.widthMeters*0.5f);
                high=std::max(high,lane.centerOffsetMeters+lane.widthMeters*0.5f);
            }
            for (const auto& branch:junction.approaches) {
                if (!RoadsideMouth(branch,a)) continue;
                const auto d=Unit(branch.outwardTangent);
                const float side=Dot(d,normal);
                if (std::abs(side)<0.0001f) continue;
                const float slope=Dot(d,along)/side;
                // Match the mouth builder's actual driving edges, not the
                // first branch lane (often a sidewalk) or whole-profile centre.
                // Projecting along the branch axis also cancels its cutback.
                float mouthLow=std::numeric_limits<float>::infinity(),mouthHigh=-mouthLow;
                const auto driving=[](const auto& p) {
                    return HasCapability(p.capabilities,ManagedLaneCapability::RoadVehicles) ||
                        HasCapability(p.capabilities,ManagedLaneCapability::Tram) ||
                        HasCapability(p.capabilities,ManagedLaneCapability::Trolley);
                };
                const bool hasDriving=std::any_of(branch.ports.begin(),branch.ports.end(),driving);
                for (const auto& port:branch.ports) {
                    if (hasDriving && !driving(port)) continue;
                    const auto delta=Sub(ManagedJunctionBoundaryPosition(port),hostCenter);
                    const float station=originDistance+Dot(delta,along)-Dot(delta,normal)*slope;
                    const float halfLane=port.widthMeters*.5f/std::abs(side);
                    mouthLow=std::min(mouthLow,station-halfLane);
                    mouthHigh=std::max(mouthHigh,station+halfLane);
                }
                if (!std::isfinite(mouthLow) || !std::isfinite(mouthHigh)) continue;
                const float center=(mouthLow+mouthHigh)*.5f;
                const float half=ManagedJunctionOpeningHalfWidth(branch,a);
                const float roadEdge=side>0 ? high:low;
                float sidewalkWidth{},incomingSidewalkWidth{};
                for (const auto& lane:content.lanes)
                    if (!Driving(lane) && !HasFeature(lane.features,ManagedLaneFeature::Divider) &&
                        (lane.centerOffsetMeters-roadEdge)*side>0)
                        sidewalkWidth=std::max(sidewalkWidth,
                            std::abs(lane.centerOffsetMeters-roadEdge)+lane.widthMeters*0.5f);
                for (const auto& p:branch.ports)
                    if (HasCapability(p.capabilities,ManagedLaneCapability::Pedestrians) &&
                        !HasCapability(p.capabilities,ManagedLaneCapability::RoadVehicles) &&
                        !HasCapability(p.capabilities,ManagedLaneCapability::Tram) &&
                        !HasCapability(p.capabilities,ManagedLaneCapability::Trolley))
                        incomingSidewalkWidth=std::max(incomingSidewalkWidth,p.widthMeters);
                float min=side>0 ? 0.0f:-std::numeric_limits<float>::infinity();
                float max=side>0 ? std::numeric_limits<float>::infinity():0.0f;
                for (const auto& divider:a.dividers) {
                    const float x=Dot(Sub(divider.worldPosition,hostCenter),normal);
                    if (side>0) min=std::max(min,x+divider.widthMeters*0.5f);
                    else max=std::min(max,x-divider.widthMeters*0.5f);
                }
                const auto append=[&](std::uint32_t index,float left,float right) {
                    ManagedRoadCut cut{junction.id,a.id,index,center-half,center+half};
                    cut.minimumLateral=left;cut.maximumLateral=right;
                    cut.longitudinalPerLateral=slope;cut.receivingOpening=true;
                    cut.receivingOrigin=hostCenter;cut.receivingLateral=normal;
                    if (!objects && kind==geometry_probe::RoadProbeLayerKind::RoadLine) {
                        // The curved branch edge joins tangentially at the
                        // receiving edge. Insetting that line moves it across
                        // the road, not along the branch's sloping centre axis.
                        cut.beginMeters+=roadEdge*slope;cut.endMeters+=roadEdge*slope;
                        cut.longitudinalPerLateral=0;
                    }
                    if ((objects || kind!=geometry_probe::RoadProbeLayerKind::RoadLine) && sidewalkWidth>0) {
                        cut.halfWidthPerLateral=(side>0 ? 1.0f:-1.0f)*incomingSidewalkWidth/
                            (std::abs(side)*sidewalkWidth);
                        cut.halfWidthLateralOrigin=roadEdge;
                    }
                    output.push_back(cut);
                };
                if (objects) append(NoLaneIndex,min,max);
                else if (kind==geometry_probe::RoadProbeLayerKind::RoadLine) {
                    const float edge=side>0 ? high:low;
                    if (std::isfinite(edge)) {
                        float lineLow=edge-0.05f,lineHigh=edge+0.05f;
                        for (const auto& layer:content.renderLayers) {
                            if (layer.kind!=ManagedRenderLayerKind::Line ||
                                !IsManagedRoadEdgeLine(layer.centerOffsetMeters,layer.widthMeters,edge)) continue;
                            lineLow=std::min(lineLow,layer.centerOffsetMeters-layer.widthMeters*0.5f);
                            lineHigh=std::max(lineHigh,layer.centerOffsetMeters+layer.widthMeters*0.5f);
                        }
                        append(NoLaneIndex,lineLow,lineHigh);
                    }
                } else {
                    for (const auto& lane:content.lanes) {
                        if (Driving(lane) || HasFeature(lane.features,ManagedLaneFeature::Divider)) continue;
                        if (lane.centerOffsetMeters<min || lane.centerOffsetMeters>max) continue;
                        append(lane.definitionLaneIndex,min,max);
                    }
                }
            }
            // Centre cuts are separate from roadside cuts: they exist only in
            // the common opening of two opposite arms and a traversable divider.
            if (kind!=geometry_probe::RoadProbeLayerKind::RoadLine || objects)
                for (const auto& divider:a.dividers) {
                    const auto opening=ManagedJunctionDividerOpening(junction,a,divider);
                    if (!opening) continue;
                    const float x=Dot(Sub(divider.worldPosition,hostCenter),normal);
                    const float t=originDistance+Dot(Sub(divider.worldPosition,hostCenter),along);
                    const float first=t+direction*opening->first, last=t+direction*opening->second;
                    ManagedRoadCut cut{junction.id,a.id,divider.definitionLaneIndex,
                        std::min(first,last),std::max(first,last)};
                    cut.minimumLateral=x-divider.widthMeters*0.5f;
                    cut.maximumLateral=x+divider.widthMeters*0.5f;
                    cut.receivingOpening=true;
                    output.push_back(cut);
                }
        }
    }
    AppendLaneMergeChainCuts(network,segmentId,content,kind,objects,total,false,output);
    return true;
    } catch (...) { return false; }
}
}

bool BuildManagedRoadRenderCuts(const ManagedJunctionNetwork& network, WorldSegmentId segmentId,
    const ManagedSegmentContent& content, geometry_probe::RoadProbeLayerKind kind,
    std::vector<ManagedRoadCut>& output) noexcept {
    return BuildRenderCuts(network,segmentId,content,kind,false,output);
}

bool BuildManagedRoadObjectCuts(const ManagedJunctionNetwork& network, WorldSegmentId segmentId,
    const ManagedSegmentContent& content,std::vector<ManagedRoadCut>& output) noexcept {
    return BuildRenderCuts(network,segmentId,content,geometry_probe::RoadProbeLayerKind::LaneSurface,true,output);
}

bool IsManagedLaneMergeTrimmedBridgePiece(const ManagedRepeatedObject& object,
    const std::span<const ManagedRoadCut> cuts) noexcept {
    // Native bridge pieces only: structure (deck, pillars, side walls) and
    // native accessories (end railings) all carry a span; registry repeats do not.
    if (!object.bridgeSpanMeters) return false;
    const auto [begin,end]=*object.bridgeSpanMeters;
    if (!std::isfinite(begin) || !std::isfinite(end) || end<begin) return false;
    const float middle=(begin+end)*0.5f;
    return std::any_of(cuts.begin(),cuts.end(),[middle](const auto& cut) {
        return cut.laneMergeTrim && middle>=cut.beginMeters && middle<=cut.endMeters;
    });
}

std::optional<ManagedFloat3> ManagedBridgePieceOrigin(const ManagedRepeatedObject& object) noexcept {
    std::optional<ManagedFloat3> origin;
    if (object.nativeOrigin) origin=*object.nativeOrigin;
    else if (!object.hasNativeNode || object.bridgeSide!=ManagedBridgeSide::None) origin=object.worldPosition;
    if (origin && (!std::isfinite(origin->x) || !std::isfinite(origin->y) || !std::isfinite(origin->z)))
        origin.reset();
    return origin;
}

namespace {
// Station of a world point along the road centreline (nearest chord), and the
// unit horizontal direction of that chord.
std::optional<float> CentrelineStation(const ManagedSegmentContent& content,const ManagedFloat3& p,
    ManagedFloat3* direction=nullptr) noexcept {
    const auto& c=content.centerline;
    if (c.size()<2) return std::nullopt;
    float best=std::numeric_limits<float>::infinity(),station{},distance{};
    ManagedFloat3 chord{};
    for (std::size_t i=1;i<c.size();++i) {
        const float dx=c[i].x-c[i-1].x,dz=c[i].z-c[i-1].z,length=std::hypot(dx,dz);
        if (!(length>0.000001f)) continue;
        const float t=((p.x-c[i-1].x)*dx+(p.z-c[i-1].z)*dz)/(length*length);
        const float bounded=std::clamp(t,0.0f,1.0f);
        const float error=std::hypot(p.x-c[i-1].x-bounded*dx,p.z-c[i-1].z-bounded*dz);
        if (error<best) {
            best=error;
            // End pieces overhang the axis: keep their extent past either end.
            const float projected=(i==1 && t<0) || (i+1==c.size() && t>1) ? t:bounded;
            station=distance+projected*length;
            chord={dx/length,0,dz/length};
        }
        distance+=length;
    }
    if (!std::isfinite(best) || !std::isfinite(station)) return std::nullopt;
    if (direction) *direction=chord;
    return station;
}
}

std::optional<float> ManagedBridgePieceStation(const ManagedSegmentContent& content,
    const ManagedRepeatedObject& object) noexcept {
    const auto origin=ManagedBridgePieceOrigin(object);
    if (!origin) return std::nullopt;
    return CentrelineStation(content,*origin);
}

namespace {
// Centreline point at a horizontal station (clamped to the road).
std::optional<ManagedFloat3> CentrelineAt(const ManagedSegmentContent& content,float station) noexcept {
    const auto& c=content.centerline;
    if (c.size()<2 || !std::isfinite(station)) return std::nullopt;
    float distance{};
    for (std::size_t i=1;i<c.size();++i) {
        const float length=HorizontalDistance(c[i-1],c[i]);
        if (station<=distance+length || i+1==c.size()) {
            const float t=length>0.000001f ? std::clamp((station-distance)/length,0.0f,1.0f):0.0f;
            return ManagedFloat3{std::lerp(c[i-1].x,c[i].x,t),std::lerp(c[i-1].y,c[i].y,t),std::lerp(c[i-1].z,c[i].z,t)};
        }
        distance+=length;
    }
    return std::nullopt;
}

// Native pieces only: structure (deck spans, pillars, cloned side walls) and
// native accessories (end barriers). Registry repeats (station >= 0) keep
// their own policy. A piece whose mesh span could not be measured (live
// 2026-10-07: a ramp end piece kept standing) is judged by its node origin's
// station. An invalid measured span is never trimmed.
std::optional<float> OriginRuleStation(const ManagedSegmentContent& content,
    const ManagedRepeatedObject& object) noexcept {
    if (object.bridgeSpanMeters) {
        const auto [begin,end]=*object.bridgeSpanMeters;
        if (!std::isfinite(begin) || !std::isfinite(end) || end<begin) return std::nullopt;
        return (begin+end)*0.5f;
    }
    if (object.roadSampleStation<0 && object.definitionObjectIndex>=0x10000u)
        return ManagedBridgePieceStation(content,object);
    return std::nullopt;
}

// The origin rule for one cut: true when that cut hides the piece.
bool OriginRuleTrims(const ManagedSegmentContent& content,const ManagedRepeatedObject& object,
    const float station,const ManagedRoadCut& cut) noexcept {
    if (!cut.laneMergeTrim || station<cut.beginMeters || station>cut.endMeters) return false;
    if (!cut.laneMergeHostFrame) return true;
    // Native accessories (end barriers, lamps) inside the contact stand
    // on or against the host.
    if (object.bridgeSide==ManagedBridgeSide::None && !object.nativeBridgeStructure) return true;
    const auto lateral=[&](const ManagedFloat3& p) {return Dot(Sub(p,cut.receivingOrigin),cut.receivingLateral);};
    // Deck spans and pillars sit on the bridge axis (the import places
    // the side walls at SIDE_OFFSETS from the deck node origin); without
    // a recorded origin take the centreline at the span centre.
    auto origin=ManagedBridgePieceOrigin(object);
    if (!origin && object.bridgeSide==ManagedBridgeSide::None) origin=CentrelineAt(content,station);
    if (!origin) return true;
    const float at=lateral(*origin);
    if (!std::isfinite(at)) return true;
    if (object.bridgeSide!=ManagedBridgeSide::None) {
        // Between the branch and the host: the wall on the host side of
        // the branch centreline. The outer wall stays as the railing of
        // the widened deck unless it stands on the host carriageway.
        const auto centre=CentrelineAt(content,station);
        return !centre || at<lateral(*centre) || at<cut.hostDrivingEdgeMeters;
    }
    // Deck spans and pillars: hidden only where they stand inside the
    // host pavement; beyond it they carry the widened deck.
    return at<cut.hostPavementEdgeMeters;
}

// Footprint margin around a trim's station range (ROAD_MERGE_DECK_SPAN_MARGIN): end pieces overhang their span and the
// contact end is measured on the branch centreline. Kept deck width or wall length below ROAD_MERGE_MINIMUM_PIECE_LENGTH
// is not drawn. The clamp E is the host pavement edge plus ROAD_MERGE_DECK_NARROW_OFFSET.
// A kept range within this of the whole box is the whole box (no refit).
constexpr float LaneMergeWholePieceToleranceMeters=0.001f;
}

ManagedLaneMergeDeckTrim ClassifyLaneMergeDeck(const ManagedSegmentContent& content,
    const ManagedRepeatedObject& object,const std::span<const ManagedRoadCut> cuts) noexcept {
    using Kind=ManagedLaneMergeDeckTrimKind;
    const auto station=OriginRuleStation(content,object);
    if (!station) return {};
    // A missing constant leaves the piece whole.
    const auto spanMargin=Const(bcc::Key::ROAD_MERGE_DECK_SPAN_MARGIN);
    const auto narrowOffset=Const(bcc::Key::ROAD_MERGE_DECK_NARROW_OFFSET);
    const auto minimumPiece=Const(bcc::Key::ROAD_MERGE_MINIMUM_PIECE_LENGTH);
    if (!spanMargin || !narrowOffset || !minimumPiece) return {};
    const bool deck=object.nativeFrame && object.bridgeSide==ManagedBridgeSide::None &&
        object.nativeBridgeStructure;
    if (!deck) {
        for (const auto& cut:cuts) if (OriginRuleTrims(content,object,*station,cut)) return {Kind::Hide};
        return {};
    }
    const auto& f=*object.nativeFrame;
    float first=*station,last=*station;
    if (object.bridgeSpanMeters) {first=(*object.bridgeSpanMeters)[0];last=(*object.bridgeSpanMeters)[1];}
    const float axisLength=std::hypot(f.axisX.x,f.axisX.z);
    float low=f.minX,high=f.maxX,lateralScale=std::numeric_limits<float>::infinity();
    bool footprint=false;
    for (const auto& cut:cuts) {
        if (!cut.laneMergeTrim) continue;
        const bool overlaps=last>=cut.beginMeters-*spanMargin &&
            first<=cut.endMeters+*spanMargin;
        const float g=Dot(f.axisX,cut.receivingLateral);
        const float edge=cut.hostPavementEdgeMeters+*narrowOffset;
        // Without a host frame, or with a lateral that does not run along the
        // deck's X, the origin rule decides this cut.
        if (!cut.laneMergeHostFrame || !(axisLength>0.0001f) || !std::isfinite(g) ||
            !std::isfinite(edge) || !(std::abs(g)>=0.5f*axisLength)) {
            if (OriginRuleTrims(content,object,*station,cut)) return {Kind::Hide};
            continue;
        }
        if (!overlaps) continue;
        // lateral(x, z) = lateral(0, z) + g*x; solve lateral = E at both ends.
        const auto solve=[&](const float z) {
            const ManagedFloat3 p{f.origin.x+f.axisZ.x*z,f.origin.y+f.axisZ.y*z,f.origin.z+f.axisZ.z*z};
            return (edge-Dot(Sub(p,cut.receivingOrigin),cut.receivingLateral))/g;
        };
        const float atMin=solve(f.minZ),atMax=solve(f.maxZ);
        if (!std::isfinite(atMin) || !std::isfinite(atMax)) {
            if (OriginRuleTrims(content,object,*station,cut)) return {Kind::Hide};
            continue;
        }
        // Lateral grows with x when g > 0: keep [xCut, maxX] with the
        // innermost (larger) solution, else [minX, xCut] with the smaller.
        if (g>0) low=std::max(low,std::max(atMin,atMax));
        else high=std::min(high,std::min(atMin,atMax));
        lateralScale=std::min(lateralScale,std::abs(g));
        footprint=true;
    }
    if (!footprint) return {};
    if (!(high>low) || (high-low)*lateralScale<*minimumPiece) return {Kind::Hide};
    if ((low-f.minX)*axisLength<=LaneMergeWholePieceToleranceMeters &&
        (f.maxX-high)*axisLength<=LaneMergeWholePieceToleranceMeters) return {};
    return {Kind::Narrow,std::max(low,f.minX),std::min(high,f.maxX)};
}

bool IsManagedLaneMergeTrimmedBridgePiece(const ManagedSegmentContent& content,
    const ManagedRepeatedObject& object,const std::span<const ManagedRoadCut> cuts) noexcept {
    return ClassifyLaneMergeDeck(content,object,cuts).kind==ManagedLaneMergeDeckTrimKind::Hide;
}

ManagedRailingTrim ClassifyLaneMergeRailingPiece(const ManagedSegmentContent& content,
    const ManagedRepeatedObject& object,const std::span<const ManagedRoadCut> cuts) noexcept {
    using Kind=ManagedRailingTrimKind;
    if (object.bridgeSide==ManagedBridgeSide::None || !object.bridgeSpanMeters) return {};
    const auto minimumPiece=Const(bcc::Key::ROAD_MERGE_MINIMUM_PIECE_LENGTH);
    if (!minimumPiece) return {};
    const auto [begin,end]=*object.bridgeSpanMeters;
    if (!std::isfinite(begin) || !std::isfinite(end) || end<begin) return {};
    // Station of the piece's local Z: s(z) = s0 + z*k, projected onto the
    // segment's station direction at the piece.
    float s0{},k{},zLength{};
    bool mapped=false;
    if (object.nativeFrame) {
        const auto& f=*object.nativeFrame;
        ManagedFloat3 direction{};
        const auto origin=CentrelineStation(content,f.origin,&direction);
        const float horizontal=std::hypot(f.axisZ.x,f.axisZ.z);
        k=Dot(f.axisZ,direction);
        zLength=std::sqrt(f.axisZ.x*f.axisZ.x+f.axisZ.y*f.axisZ.y+f.axisZ.z*f.axisZ.z);
        if (origin && horizontal>0.0001f && std::isfinite(k) && std::abs(k)>=0.5f*horizontal) {
            s0=*origin;mapped=true;
        }
    }
    // Kept local Z parts: the piece's box minus each lane-merge opening.
    constexpr std::size_t Capacity=4;
    std::array<std::array<float,2>,Capacity> parts{};
    std::size_t count{};
    if (mapped) {parts[0]={object.nativeFrame->minZ,object.nativeFrame->maxZ};count=1;}
    bool opened=false;
    for (const auto& cut:cuts) {
        if (Dot(cut.receivingLateral,cut.receivingLateral)<.5f) continue;
        const float lateral=Dot(Sub(object.worldPosition,cut.receivingOrigin),cut.receivingLateral);
        if (!std::isfinite(lateral)) continue;
        if (!cut.receivingOpening || lateral<cut.minimumLateral || lateral>cut.maximumLateral) continue;
        const float shift=lateral*cut.longitudinalPerLateral;
        const float widen=std::max(0.0f,(lateral-cut.halfWidthLateralOrigin)*cut.halfWidthPerLateral);
        const float first=cut.beginMeters+shift-widen,last=cut.endMeters+shift+widen;
        if (!(cut.endMeters>cut.beginMeters && end>first && begin<last)) continue;
        // Any-overlap rule: an ordinary opening, or no frame to trim in.
        if (!std::isfinite(cut.laneMergeJoinMeters) || !mapped) return {Kind::Remove};
        float zA=(first-s0)/k,zB=(last-s0)/k;
        if (!std::isfinite(zA) || !std::isfinite(zB)) return {Kind::Remove};
        if (zA>zB) std::swap(zA,zB);
        std::array<std::array<float,2>,Capacity> next{};
        std::size_t kept{};
        for (std::size_t i=0;i<count;++i) {
            const auto [lo,hi]=parts[i];
            std::array<float,2> pieces[2]{};
            std::size_t n{};
            if (zB<=lo || zA>=hi) pieces[n++]={lo,hi};
            else {
                if (zA>lo) pieces[n++]={lo,zA};
                if (zB<hi) pieces[n++]={zB,hi};
            }
            for (std::size_t p=0;p<n;++p) {
                if (kept==Capacity) return {Kind::Remove};
                next[kept++]=pieces[p];
            }
        }
        parts=next;count=kept;
        opened=true;
    }
    if (!opened) return {};
    ManagedRailingTrim result{Kind::Trim};
    for (std::size_t i=0;i<count;++i) {
        if ((parts[i][1]-parts[i][0])*zLength<*minimumPiece) continue;
        // More kept parts than one wall can carry: open it whole (today's rule).
        if (result.count==2) return {Kind::Remove};
        result.keep[result.count++]=parts[i];
    }
    if (!result.count) return {Kind::Remove};
    const auto& f=*object.nativeFrame;
    if (result.count==1 && (result.keep[0][0]-f.minZ)*zLength<=LaneMergeWholePieceToleranceMeters &&
        (f.maxZ-result.keep[0][1])*zLength<=LaneMergeWholePieceToleranceMeters) return {};
    return result;
}

bool IsManagedRoadObjectCut(const ManagedSegmentContent& content,
    const ManagedRepeatedObject& object, const std::span<const ManagedRoadCut> cuts) noexcept {
    if (object.bridgeSide!=ManagedBridgeSide::None)
        return ClassifyLaneMergeRailingPiece(content,object,cuts).kind==ManagedRailingTrimKind::Remove;
    const float station = object.roadSampleStation;
    if (cuts.empty() || content.centerline.size() < 2 || !std::isfinite(station) ||
        station < 0 || station > static_cast<float>(content.centerline.size() - 1)) return false;
    const auto lower = static_cast<std::size_t>(station);
    float distance{};
    for (std::size_t i = 1; i <= lower; ++i)
        distance += HorizontalDistance(content.centerline[i - 1], content.centerline[i]);
    if (lower + 1 < content.centerline.size())
        distance += (station - static_cast<float>(lower)) *
            HorizontalDistance(content.centerline[lower], content.centerline[lower + 1]);
    return std::any_of(cuts.begin(), cuts.end(), [distance,&object](const auto& cut) {
        const float lateral=object.roadLateralOffsetMeters;
        if (lateral<cut.minimumLateral || lateral>cut.maximumLateral) return false;
        const float shift=lateral*cut.longitudinalPerLateral;
        const float widen=std::max(0.0f,(lateral-cut.halfWidthLateralOrigin)*cut.halfWidthPerLateral);
        return cut.endMeters > cut.beginMeters &&
            distance >= cut.beginMeters+shift-widen && distance <= cut.endMeters+shift+widen;
    });
}

bool BuildManagedBridgeRailingCuts(const ManagedJunctionNetwork& network,
    WorldSegmentId segmentId,const ManagedSegmentContent& content,
    std::span<const WorldSegmentId> rampSegments,std::vector<ManagedRoadCut>& output) noexcept try {
    ManagedJunctionNetwork physical;
    for (const auto& junction:network.junctions) {
        if (junction.runtimeUnavailable || !std::any_of(junction.approaches.begin(),junction.approaches.end(),
            [&](const auto& a){return a.segmentId==segmentId && Receiving(a);})) continue;
        auto copy=junction;
        // A stored lane merge/split always opens the host side along its
        // contact (only a ramp can join a bridge side; this also covers a
        // ramp whose registry definition is not resolvable this rebuild).
        std::erase_if(copy.approaches,[&](const auto& a) {
            return a.kind==ManagedJunctionApproachKind::Branch && !a.laneMerge &&
                std::find(rampSegments.begin(),rampSegments.end(),a.segmentId)==rampSegments.end();
        });
        if (std::any_of(copy.approaches.begin(),copy.approaches.end(),
            [](const auto& a){return a.kind==ManagedJunctionApproachKind::Branch;}))
            physical.junctions.push_back(std::move(copy));
    }
    std::vector<ManagedRoadCut> cuts;
    if (!BuildManagedRoadObjectCuts(physical,segmentId,content,cuts)) return false;
    // Host contact continued from a lane merge elsewhere (the unfiltered
    // network: the merge has no approach here). Host ranges only (K5).
    float total{};
    for (std::size_t i=1;i<content.centerline.size();++i)
        total+=HorizontalDistance(content.centerline[i-1],content.centerline[i]);
    AppendLaneMergeChainCuts(network,segmentId,content,geometry_probe::RoadProbeLayerKind::LaneSurface,
        true,total,true,cuts);
    std::erase_if(cuts,[](const auto& cut){return !cut.receivingOpening;});
    output=std::move(cuts);return true;
} catch (...) { return false; }

bool CutManagedRoadLayer(const geometry_probe::RoadProbeLayer& source,
    const std::span<const ManagedRoadCut> cuts,
    geometry_probe::RoadProbeLayer& output) noexcept {
    try {
        using namespace geometry_probe;
        if (source.indices.size() % 6 || source.indices.empty()) return false;
        std::uint32_t lane = NoLaneIndex;
        if (source.kind == RoadProbeLayerKind::LaneSurface) lane = source.sourceIndex;
        if (source.kind == RoadProbeLayerKind::LaneOverlay ||
            source.kind == RoadProbeLayerKind::LaneOverheadWire) lane = source.sourceIndex >> 16u;
        std::vector<std::pair<float,float>> ranges;
        std::vector<ManagedRoadCut> applicable;
        for (const auto& cut : cuts) {
            if (cut.receivingOpening && source.kind==RoadProbeLayerKind::Foundation) continue;
            if (source.centerOffsetMeters+source.widthMeters*0.5f<cut.minimumLateral ||
                source.centerOffsetMeters-source.widthMeters*0.5f>cut.maximumLateral) continue;
            if (!std::isfinite(cut.beginMeters) || !std::isfinite(cut.endMeters) ||
                (!cut.receivingOpening && cut.beginMeters < 0) || cut.endMeters < cut.beginMeters) return false;
            if (lane != NoLaneIndex && cut.definitionLaneIndex != lane) continue;
            applicable.push_back(cut);
            const float shift=source.centerOffsetMeters*cut.longitudinalPerLateral;
            const float begin=cut.laneMergeTrim ? cut.beginMeters+shift :
                std::max(0.0f,cut.beginMeters+shift), end=cut.endMeters+shift;
            if (end>begin) ranges.emplace_back(begin,end);
        }
        std::sort(ranges.begin(), ranges.end());
        std::vector<std::pair<float,float>> merged;
        for (const auto& range : ranges) {
            if (merged.empty() || range.first > merged.back().second)
                merged.push_back(range);
            else merged.back().second = std::max(merged.back().second, range.second);
        }
        auto next = source;
        next.vertices.clear();
        next.indices.clear();
        // Dashed probe quads already carry distance in metres as their U.
        const float scale = source.dashed ? 1.0f : source.longitudinalRepeatMeters;
        if (!std::isfinite(scale) || scale <= 0) return false;
        const bool angled=std::any_of(applicable.begin(),applicable.end(),[](const auto& c) {
            return std::abs(c.longitudinalPerLateral)>0.00001f || std::abs(c.halfWidthPerLateral)>0.00001f;
        });
        for (std::size_t i = 0; i < source.indices.size(); i += 6) {
            for (std::size_t j = 0; j < 6; ++j)
                if (source.indices[i+j] >= source.vertices.size()) return false;
            const auto a = source.indices[i], b = source.indices[i+1];
            const auto c = source.indices[i+2], d = source.indices[i+4];
            if (source.indices[i+3] != b || source.indices[i+5] != c) return false;
            const float begin = source.vertices[a].u * scale;
            const float end = source.vertices[c].u * scale;
            if (!std::isfinite(begin) || !std::isfinite(end) || end < begin ||
                source.vertices[a].u != source.vertices[b].u ||
                source.vertices[c].u != source.vertices[d].u) return false;
            // A duplicate native station produces a zero-distance strip quad.
            // It contributes no road length and must not invalidate all cuts.
            if (end == begin) continue;
            if (angled) {
                // Clip in the road's distance/lateral frame. Both sides of a
                // sidewalk must meet the same angled entrance, not a rectangle
                // evaluated at the sidewalk centre. Interpolate original UVs.
                struct Vertex { RoadProbeVertex mesh; float station, lateral; };
                using Polygon=std::vector<Vertex>;
                const float left=source.centerOffsetMeters-source.widthMeters*0.5f;
                const float right=source.centerOffsetMeters+source.widthMeters*0.5f;
                std::vector<Polygon> pieces{{{source.vertices[a],begin,left},
                    {source.vertices[b],begin,right},{source.vertices[d],end,right},
                    {source.vertices[c],end,left}}};
                for (const auto& cut:applicable) {
                    std::vector<Polygon> remaining;
                    for (const auto& polygon:pieces) for (const bool before:{true,false}) {
                        Polygon clipped;
                        const auto value=[&](const Vertex& v) {
                            const float station=v.station-v.lateral*cut.longitudinalPerLateral;
                            const float widen=std::max(0.0f,(v.lateral-cut.halfWidthLateralOrigin)*cut.halfWidthPerLateral);
                            return before ? cut.beginMeters-widen-station : station-cut.endMeters-widen;
                        };
                        auto previous=polygon.back();float previousValue=value(previous);
                        for (const auto& vertex:polygon) {
                            const float currentValue=value(vertex);
                            if ((previousValue>=0)!=(currentValue>=0)) {
                                const float t=previousValue/(previousValue-currentValue);
                                clipped.push_back({Interpolate(previous.mesh,vertex.mesh,t),
                                    std::lerp(previous.station,vertex.station,t),
                                    std::lerp(previous.lateral,vertex.lateral,t)});
                            }
                            if (currentValue>=0) clipped.push_back(vertex);
                            previous=vertex;previousValue=currentValue;
                        }
                        if (clipped.size()>=3) remaining.push_back(std::move(clipped));
                    }
                    pieces=std::move(remaining);
                }
                for (const auto& polygon:pieces) {
                    const auto base=static_cast<std::uint32_t>(next.vertices.size());
                    for (const auto& v:polygon) next.vertices.push_back(v.mesh);
                    for (std::uint32_t n=1;n+1<polygon.size();++n)
                        // Keep FlattenLayer's quad-strip contract: represent
                        // each clipped triangle with a degenerate second half.
                        next.indices.insert(next.indices.end(),{base,base+n,base+n+1,
                            base+n,base+n+1,base+n+1});
                }
                continue;
            }
            const auto append = [&](const float first, const float last) {
                if (last <= first) return;
                const float t0 = (first-begin)/(end-begin), t1 = (last-begin)/(end-begin);
                const auto base = static_cast<std::uint32_t>(next.vertices.size());
                next.vertices.push_back(Interpolate(source.vertices[a], source.vertices[c], t0));
                next.vertices.push_back(Interpolate(source.vertices[b], source.vertices[d], t0));
                next.vertices.push_back(Interpolate(source.vertices[a], source.vertices[c], t1));
                next.vertices.push_back(Interpolate(source.vertices[b], source.vertices[d], t1));
                next.indices.insert(next.indices.end(), {base,base+1,base+2,base+1,base+3,base+2});
            };
            float cursor = begin;
            for (const auto& range : merged) {
                if (range.second <= cursor) continue;
                if (range.first >= end) break;
                append(cursor, std::min(range.first, end));
                cursor = std::min(end, std::max(cursor, range.second));
                if (cursor >= end) break;
            }
            append(cursor, end);
        }
        if (!next.vertices.empty()) {
            const auto& first = next.vertices.front();
            next.bounds = {first.x,first.y,first.z,first.x,first.y,first.z};
            for (const auto& p : next.vertices) {
                next.bounds.minimumX = std::min(next.bounds.minimumX,p.x);
                next.bounds.minimumY = std::min(next.bounds.minimumY,p.y);
                next.bounds.minimumZ = std::min(next.bounds.minimumZ,p.z);
                next.bounds.maximumX = std::max(next.bounds.maximumX,p.x);
                next.bounds.maximumY = std::max(next.bounds.maximumY,p.y);
                next.bounds.maximumZ = std::max(next.bounds.maximumZ,p.z);
            }
        } else next.bounds = {};
        output = std::move(next);
        return true;
    } catch (...) { return false; }
}
}  // namespace wo_infrastructure::builder::segment_ownership
