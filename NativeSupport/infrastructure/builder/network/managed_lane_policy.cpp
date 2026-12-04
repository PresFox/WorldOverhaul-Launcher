#include "builder/network/managed_lane_policy.h"
namespace wo_infrastructure::builder::lane_policy
{
std::shared_ptr<ManagedSegmentContent> Clone(ManagedSegmentContentPtr source)
{
    if (!source)
        return {};
    auto next = std::make_shared<ManagedSegmentContent>();
    next->isRoundabout = source->isRoundabout;
    next->constructionProgressSources = source->constructionProgressSources;
    next->resourceOwner = source->resourceOwner ? source->resourceOwner : source;
    next->revision = source->revision + 1;
    next->registryGeneration = source->registryGeneration;
    next->definitionIdentity = source->definitionIdentity;
    next->centerline = source->centerline;
    next->nativeSampleIndices = source->nativeSampleIndices;
    next->lanes = source->lanes;
    next->lightPoints = source->lightPoints;
    for (const auto &s : source->renderLayers)
    {
        ManagedRenderLayer d;
        d.id = s.id;
        d.kind = s.kind;
        d.sourceLaneIndices = s.sourceLaneIndices;
        d.geometry.Reset(s.geometry.Get());
        d.deferredGeometry = s.deferredGeometry;
        d.sourceGeometry = s.sourceGeometry;
        d.material = s.material;
        d.blueprintMaterial = s.blueprintMaterial;
        d.elementCount = s.elementCount;
        d.firstElement = s.firstElement;
        d.primitiveOrAuxMode = s.primitiveOrAuxMode;
        d.renderState = s.renderState;
        d.overrideValue = s.overrideValue;
        d.widthMeters = s.widthMeters;
        d.longitudinalRepeatMeters = s.longitudinalRepeatMeters;
        d.verticalOffsetMeters = s.verticalOffsetMeters;
        d.centerOffsetMeters = s.centerOffsetMeters;
        d.dashed = s.dashed;
        d.stripeLengthMeters = s.stripeLengthMeters;
        d.gapLengthMeters = s.gapLengthMeters;
        d.contexts = s.contexts;
        d.revealMode = s.revealMode;
        d.constructionChannel = s.constructionChannel;
        next->renderLayers.push_back(std::move(d));
    }
    for (const auto &s : source->repeatedObjects)
    {
        ManagedRepeatedObject d;
        d.id = s.id;
        d.definitionObjectIndex = s.definitionObjectIndex;
        d.kind = s.kind;
        d.mesh = s.mesh;
        d.node.Reset(s.node.Get());
        d.worldPosition = s.worldPosition;
        d.forward = s.forward;
        d.scale = s.scale;
        d.additionalYawDegrees = s.additionalYawDegrees;
        d.nativeNode = s.nativeNode;
        d.hasNativeNode = s.hasNativeNode;
        d.nativeBridgeStructure = s.nativeBridgeStructure;
        d.constructionChannel = s.constructionChannel;
        d.roadSampleStation = s.roadSampleStation;
        d.roadLateralOffsetMeters = s.roadLateralOffsetMeters;
        d.constructionParentIndex = s.constructionParentIndex;
        d.bridgeSide = s.bridgeSide;
        d.bridgeSpanMeters = s.bridgeSpanMeters;
        d.nativeOrigin = s.nativeOrigin;
        d.nativeFrame = s.nativeFrame;
        next->repeatedObjects.push_back(std::move(d));
    }
    return next;
}
ManagedSegmentTrafficStatePtr Traffic(const ManagedSegmentContent &content,
                                      ManagedSegmentTrafficStatePtr previous)
{
    auto next = std::make_shared<ManagedSegmentTrafficState>();
    next->revision = content.revision;
    next->registryGeneration = content.registryGeneration;
    for (const auto &lane : content.lanes)
        if (Vehicle(lane) && (lane.direction == ManagedLaneDirection::AToB ||
                              lane.direction == ManagedLaneDirection::BToA))
        {
            float speed = lane.maximumSpeedKmh;
            if (previous)
                for (const auto &old : previous->lanes)
                    if (old && old->laneId == lane.id)
                        speed = old->EffectiveSpeedKmh();
            next->lanes.push_back(std::make_unique<ManagedLaneTrafficState>(
                lane.id, lane.definitionLaneIndex, lane.direction, lane.maximumSpeedKmh, speed));
        }
    return next;
}
} // namespace wo_infrastructure::builder::lane_policy
