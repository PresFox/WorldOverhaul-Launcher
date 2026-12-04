#include "rendering/junction_signal_visuals.h"
#include "builder/core/builder_constants.h"
#include "builder/network/managed_lane_policy.h"
#include <algorithm>
#include <cmath>

namespace wo_infrastructure::rendering::junction_signals {
namespace {
ManagedFloat3 Add(ManagedFloat3 a,ManagedFloat3 b,float factor=1) {
    return {a.x+b.x*factor,a.y+b.y*factor,a.z+b.z*factor};
}
float Dot(ManagedFloat3 a,ManagedFloat3 b) {return a.x*b.x+a.y*b.y+a.z*b.z;}
ManagedFloat3 Point(const ManagedLane& lane,float station) {
    for(std::size_t i=1;i<lane.centerline.size();++i) {
        const auto a=lane.centerline[i-1],b=lane.centerline[i];
        const float length=builder::lane_policy::Distance(a,b);
        if(length>1e-6f && station<=length)return Add(a,{b.x-a.x,b.y-a.y,b.z-a.z},std::clamp(station/length,0.f,1.f));
        station-=length;
    }
    return lane.centerline.back();
}
unsigned Group(const traffic::JunctionControls& controls,ManagedJunctionApproachId id,unsigned lane) {
    unsigned fallback{};
    for(const auto& c:controls.incoming)if(c.approach==id) {
        if(c.laneIndex==lane)return c.signalGroup;
        if(c.laneIndex==NoLaneIndex)fallback=c.signalGroup;
    }
    return fallback;
}
bool Incoming(const ManagedJunctionApproach& a,const ManagedLane& l) {
    if(!builder::lane_policy::Vehicle(l))return false;
    const bool atA=a.kind==ManagedJunctionApproachKind::InteriorAfter ||
        (a.kind!=ManagedJunctionApproachKind::InteriorBefore && a.segmentSide==ManagedEndpointSide::A);
    return atA ? l.direction==ManagedLaneDirection::BToA : l.direction==ManagedLaneDirection::AToB;
}
}
bool Build(std::span<const ManagedSegmentSnapshot> segments,const ManagedJunctionNetwork& network,
    std::span<const road_markings::Decal> markings,const Assets& assets,std::vector<Instance>& output) noexcept {
    try {
        std::vector<Instance> next;
        for(const auto& j:network.junctions) {
            if(!j.controls.signalsEnabled || IsManagedRoadConnection(j))continue;
            // ROAD_SIGNAL_*: mast upstream of the crosswalk, pole beside the road edge, arm overhang, second pole from
            // this many lanes, extra arm length with two poles. A missing key builds no signals.
            namespace bcc=builder::builder_core::constants;
            constexpr const char* site="junction_signal_visuals";
            const auto upstreamOfCrossing=bcc::RequireFloat(bcc::Key::ROAD_SIGNAL_UPSTREAM_OF_CROSSING,site);
            const auto poleEdgeOffset=bcc::RequireFloat(bcc::Key::ROAD_SIGNAL_POLE_EDGE_OFFSET,site);
            const auto armOverhang=bcc::RequireFloat(bcc::Key::ROAD_SIGNAL_ARM_OVERHANG,site);
            const auto secondPoleMinLanes=bcc::RequireInt(bcc::Key::ROAD_SIGNAL_SECOND_POLE_MIN_LANES,site);
            const auto doubleArmExtra=bcc::RequireFloat(bcc::Key::ROAD_SIGNAL_DOUBLE_ARM_EXTRA,site);
            if(!upstreamOfCrossing || !poleEdgeOffset || !armOverhang || !secondPoleMinLanes || *secondPoleMinLanes<1 ||
                !doubleArmExtra)return false;
            if(!assets.pole || !assets.head || !assets.red || !assets.amber || !assets.green)return false;
            const auto headCentre=Add(assets.headMinimum,assets.headMaximum);
            const ManagedFloat3 centre{headCentre.x*.5f,headCentre.y*.5f,headCentre.z*.5f};
            const auto arm=std::find_if(assets.poleParts.begin(),assets.poleParts.end(),[](const auto& p) {
                return p.name=="extendible" || p.name=="extendable";
            });
            if(arm==assets.poleParts.end() || assets.poleParts.size()<2)return false;
            const float armLength=arm->maximum.x-arm->minimum.x;
            if(!std::isfinite(armLength) || armLength<=1e-5f)return false;
            const float armSign=arm->minimum.x+arm->maximum.x>=0 ? 1.f : -1.f;
            const float anchor=armSign>0 ? arm->minimum.x : arm->maximum.x;
            const float anchorDistance=anchor*armSign;
            for(const auto& a:j.approaches) {
                const auto segment=std::find_if(segments.begin(),segments.end(),[&](const auto& s){return s.id==a.segmentId;});
                if(segment==segments.end() || !segment->content)return false;
                struct Lane {const ManagedLane* lane;const ManagedJunctionPort* port;unsigned group;};
                std::vector<Lane> lanes;
                for(const auto& p:a.ports) {
                    const auto l=std::find_if(segment->content->lanes.begin(),segment->content->lanes.end(),
                        [&](const auto& l){return l.definitionLaneIndex==p.definitionLaneIndex;});
                    if(l==segment->content->lanes.end() || !Incoming(a,*l))continue;
                    const unsigned group=Group(j.controls,a.id,p.definitionLaneIndex);
                    if(!group)continue;
                    if(l->centerline.size()<2)return false;
                    lanes.push_back({&*l,&p,group});
                }
                if(lanes.empty())continue;
                auto outward=lanes.front().port->boundary ? lanes.front().port->boundary->outwardTangent : a.outwardTangent;
                const float norm=std::hypot(outward.x,outward.z);
                if(!std::isfinite(norm) || norm<=1e-5f)return false;
                outward={outward.x/norm,0,outward.z/norm};
                const ManagedFloat3 right{-outward.z,0,outward.x};
                // A head faces outward; its local +X is then {outward.z,0,-outward.x}, as for the pole arm below.
                const ManagedFloat3 headX{outward.z,0,-outward.x};
                auto reference=ManagedJunctionBoundaryPosition(*lanes.front().port);
                // Put the mast and heads ROAD_SIGNAL_UPSTREAM_OF_CROSSING upstream of the crossing.
                float upstream=0;
                for(const auto& marking:markings)if(marking.kind==road_markings::Kind::Crossing &&
                    marking.junction==j.id && marking.approach==a.id)
                    for(const auto& v:marking.vertices)upstream=std::max(upstream,
                        Dot({v.position[0]-reference.x,0,v.position[2]-reference.z},outward));
                reference=Add(reference,outward,upstream+*upstreamOfCrossing);
                float leftEdge=1e30f,rightEdge=-1e30f;
                for(const auto& l:segment->content->lanes) {
                    if(l.centerline.size()<2 || l.widthMeters<=0)continue;
                    auto p=Point(l,builder::lane_policy::Station(l.centerline,reference));
                    const float side=Dot({p.x-reference.x,0,p.z-reference.z},right);
                    leftEdge=std::min(leftEdge,side-l.widthMeters*.5f);
                    rightEdge=std::max(rightEdge,side+l.widthMeters*.5f);
                }
                if(leftEdge>rightEdge)return false;
                const auto pole=Add(reference,right,rightEdge+*poleEdgeOffset);
                // Local +X points right when local +Z points outward. Choose
                // pole yaw so its authored arm points across the carriageway.
                const auto poleForward=Add({},outward,armSign);
                const ManagedFloat3 localX{poleForward.z,0,-poleForward.x};
                float farthest=0;
                for(const auto& l:lanes) {
                    const float station=builder::lane_policy::Station(l.lane->centerline,reference);
                    const auto point=Point(*l.lane,station);
                    farthest=std::max(farthest,Dot({pole.x-point.x,0,pole.z-point.z},right)+*armOverhang);
                    Instance head;
                    head.segment=a.segmentId;head.junction=j.id;head.controlsRevision=j.controls.revision;
                    head.mesh=assets.head;head.position=point;head.forward=outward;
                    head.group=l.group;head.textures={assets.red,assets.amber,assets.green};head.glow=assets.glow;
                    // Installed head's face normals point +Z, as for road signs.
                    // Face approaching vehicles (outward), not their travel vector.
                    for(unsigned lens=0;lens<3;++lens) {
                        const auto local=Add(centre,assets.lights[lens]);
                        head.lenses[lens]=Add(Add(point,headX,local.x),outward,local.z);
                        head.lenses[lens].y+=local.y;
                    }
                    next.push_back(head);
                }
                const bool second=lanes.size()>=static_cast<std::size_t>(*secondPoleMinLanes);
                // Two poles: the arm spans both pole offsets plus ROAD_SIGNAL_DOUBLE_ARM_EXTRA.
                const float reach=second ? rightEdge-leftEdge+2.f* *poleEdgeOffset+*doubleArmExtra : farthest;
                if(reach<=anchorDistance)return false;
                for(const auto& part:assets.poleParts) {
                    Instance instance;
                    instance.segment=a.segmentId;instance.junction=j.id;instance.controlsRevision=j.controls.revision;
                    instance.mesh=assets.pole;instance.part=part.index;instance.position=pole;instance.forward=poleForward;
                    if(part.index==arm->index) {
                        instance.scale.x=(reach-anchorDistance)/armLength;
                        instance.position=Add(pole,localX,anchor*(1.f-instance.scale.x));
                    }
                    next.push_back(instance);
                    if(second && part.index!=arm->index) {
                        instance.position=Add(reference,right,leftEdge-*poleEdgeOffset);
                        instance.forward=Add({},poleForward,-1.f);
                        next.push_back(instance);
                    }
                }
            }
        }
        output=std::move(next);return true;
    } catch(...) {return false;}
}
}
