#include "router/traffic/traffic_category_id.h"
#include "router/network/graph_only_content.h"
#include "builder/network/managed_endpoint_tail.h"
#include "builder/network/managed_lane_policy.h"
#include <algorithm>
#include <cmath>
#include <cwctype>

namespace wo_infrastructure::traffic::graph_only {
using namespace builder::segment_ownership;
namespace {
bool Equals(std::wstring_view left, std::wstring_view right) noexcept {
  if (left.size() != right.size())
    return false;
  for (std::size_t index = 0; index < left.size(); ++index) {
    if (std::towupper(left[index]) != std::towupper(right[index]))
      return false;
  }
  return true;
}

// The lane's traffic direction: the registry's normalised value (D1: an authored one-way lane is A_TO_B, the
// drag direction, whatever its $DIRECTION token), never the raw authored string.
ManagedLaneDirection Direction(const wo_infrastructure::registry::LaneDefinition &lane) noexcept {
  switch (wo_infrastructure::registry::LaneTravelDirection(lane)) {
  case wo_infrastructure::registry::LaneDirection::AToB:
    return ManagedLaneDirection::AToB;
  case wo_infrastructure::registry::LaneDirection::BToA:
    return ManagedLaneDirection::BToA;
  case wo_infrastructure::registry::LaneDirection::Both:
    return ManagedLaneDirection::Both;
  case wo_infrastructure::registry::LaneDirection::None:
    break;
  }
  return ManagedLaneDirection::None;
}

std::vector<TrafficCategoryId>
Categories(const std::vector<std::wstring> &values) {
  std::vector<TrafficCategoryId> result;
  result.reserve(values.size());
  for (const auto &value : values)
    result.push_back(traffic::MakeTrafficCategoryId(value));
  std::sort(result.begin(), result.end());
  result.erase(std::unique(result.begin(), result.end()), result.end());
  return result;
}

bool SupportsRoadTraffic(const wo_infrastructure::registry::LaneDefinition &lane) {
  return lane.supportsTrams || lane.supportsTrolleybuses ||
         std::any_of(lane.supports.begin(), lane.supports.end(),
                     [](const std::wstring &category) {
                       return Equals(category, L"ROAD_VEHICLES") ||
                              Equals(category, L"VEHICLES") ||
                              Equals(category, L"SERVICE_VEHICLES") ||
                              Equals(category, L"EMERGENCY_VEHICLES") ||
                              Equals(category, L"TRAMS") ||
                              Equals(category, L"TROLLEYBUSES");
                     });
}

ManagedLaneDirection
EffectiveDirection(const wo_infrastructure::registry::LaneDefinition &lane,
                   const std::int32_t nativeDirectionMode) noexcept {
  const auto configured = Direction(lane);
  if (!SupportsRoadTraffic(lane))
    return configured;
  if (nativeDirectionMode == 1)
    return ManagedLaneDirection::AToB;
  if (nativeDirectionMode == 2)
    return ManagedLaneDirection::BToA;
  return configured;
}

ManagedLaneFeature Features(const wo_infrastructure::registry::LaneDefinition &lane) {
  ManagedLaneFeature result = ManagedLaneFeature::None;
  if (wo_infrastructure::registry::IsDividerLaneKind(lane.kind))
    result = result | ManagedLaneFeature::Divider;
  if (lane.supportsTrams)
    result = result | ManagedLaneFeature::Tram;
  if (lane.supportsTrolleybuses)
    result = result | ManagedLaneFeature::Trolley;
  return result;
}

// Injective encoding, not a hash: 48 segment bits, 15 lane bits,
// and one reserved port-side bit. BuildLaneContent checks these limits.
constexpr std::uint64_t MaxLaneSegmentId = (1ull << 48u) - 1u;
constexpr std::size_t MaxSegmentLanes = (1u << 15u) - 1u;
WorldLaneId LaneId(const WorldSegmentId segmentId,
                   const std::size_t laneIndex) noexcept {
  return (segmentId << 15u) | (laneIndex + 1u);
}

WorldLanePortId PortId(const WorldLaneId laneId,
                       const ManagedEndpointSide side) noexcept {
  if (!laneId) return NoLanePort;
  return (laneId << 1u) | (side == ManagedEndpointSide::B ? 1u : 0u);
}

} // namespace

bool SupportsVehicleTraffic(
    const wo_infrastructure::registry::LaneDefinition &lane) noexcept {
  return SupportsRoadTraffic(lane);
}

bool IsAuthoredOneWay(const wo_infrastructure::registry::LinearInfrastructureLayout& layout) noexcept {
  auto common = ManagedLaneDirection::None;
  for (const auto& lane : layout.lanes) {
    if (wo_infrastructure::registry::IsDividerLaneKind(lane.kind) || !SupportsRoadTraffic(lane)) continue;
    const auto direction = Direction(lane);
    if (direction != ManagedLaneDirection::AToB && direction != ManagedLaneDirection::BToA) return false;
    if (common != ManagedLaneDirection::None && common != direction) return false;
    common = direction;
  }
  return common != ManagedLaneDirection::None;
}

bool LaneMergeEligibleLayout(
    const wo_infrastructure::registry::InfrastructureDefinition &definition) noexcept try {
  if (definition.disabled || definition.identity.manager != 0)
    return false;
  const wo_infrastructure::registry::LinearInfrastructureLayout *layout{};
  if (const auto *road = std::get_if<wo_infrastructure::registry::RoadDefinitionData>(
          &definition.domainData);
      road && definition.domain == wo_infrastructure::registry::InfrastructureDomain::Roads)
    layout = &road->layout;
  else if (const auto *bridge =
               std::get_if<wo_infrastructure::registry::RoadBridgeDefinitionData>(
                   &definition.domainData);
           bridge && definition.domain ==
                         wo_infrastructure::registry::InfrastructureDomain::RoadBridges)
    layout = &bridge->layout;
  if (!layout || !IsAuthoredOneWay(*layout))
    return false;
  std::size_t vehicleLanes{};
  for (const auto &source : layout->lanes) {
    // The capability fields exactly as BuildLaneContent derives them.
    ManagedLane lane;
    lane.features = Features(source);
    lane.supports = Categories(source.supports);
    traffic::ExpandRoadCategoryGroups(lane.supports);
    ManagedEndpointPort capabilitySource;
    capabilitySource.laneFeatures = lane.features;
    capabilitySource.supports = lane.supports;
    lane.capabilityBits = static_cast<std::uint64_t>(
        DeriveManagedLaneCapabilities(capabilitySource));
    if (builder::lane_policy::Vehicle(lane))
      ++vehicleLanes;
  }
  return vehicleLanes == 1;
} catch (...) {
  return false;
}

float WalkingSpeedFactorFromPercent(const float percent) noexcept {
  if (!std::isfinite(percent) || percent <= 0)
    return 1.0f;
  return std::clamp(percent / 100.0f, 0.05f, 1.0f);
}

bool BuildLaneContent(
    WorldSegmentId segmentId, std::uint64_t revision,
    std::uint64_t registryGeneration,
    const ManagedInfrastructureIdentity &identity,
    const wo_infrastructure::registry::LinearInfrastructureLayout &layout,
    float maximumSpeed, std::int32_t nativeDirectionMode,
    const std::vector<builder::geometry_probe::RoadProbeSample> &samples,
    const std::vector<std::uint32_t> &nativeSampleIndices,
    ContentResult &output, std::uint32_t editedLane,
    ManagedLaneDirection editedDirection,
    const ManagedSegmentContent *inherited,
    float walkingSpeedFactor, const ContentDecisions *decisions) noexcept try {
  if (!segmentId || segmentId > MaxLaneSegmentId ||
      layout.lanes.size() > MaxSegmentLanes ||
      !revision || !registryGeneration || layout.lanes.empty() ||
      samples.size() < 2 ||
      (!nativeSampleIndices.empty() &&
       nativeSampleIndices.size() != samples.size()) ||
      !std::isfinite(maximumSpeed) || maximumSpeed < 0)
    return false;
  if (!std::isfinite(walkingSpeedFactor) || walkingSpeedFactor <= 0)
    walkingSpeedFactor = 1.0f;
  for (const auto &p : samples)
    if (!std::isfinite(p.x) || !std::isfinite(p.y) || !std::isfinite(p.z) ||
        !std::isfinite(p.normalX) || !std::isfinite(p.normalZ))
      return false;
  for (const auto &lane : layout.lanes)
    if (!std::isfinite(lane.widthMeters) || lane.widthMeters <= 0)
      return false;
  if (editedLane != NoLaneIndex &&
      (editedLane >= layout.lanes.size() ||
       !SupportsRoadTraffic(layout.lanes[editedLane]) ||
       (editedDirection != ManagedLaneDirection::AToB &&
        editedDirection != ManagedLaneDirection::BToA)))
    return false;
  // JUNCTION_ROUND.md C5.2: stored decisions and a one-lane edit never come together.
  if (decisions && editedLane != NoLaneIndex)
    return false;
  auto content = std::make_shared<ManagedSegmentContent>();
  content->isRoundabout =
      decisions ? decisions->roundabout : inherited && inherited->isRoundabout;
  auto traffic = std::make_shared<ManagedSegmentTrafficState>();
  content->revision = revision;
  content->registryGeneration = registryGeneration;
  content->definitionIdentity = {identity.manager, identity.mainType,
                                 identity.subType};
  traffic->revision = revision;
  traffic->registryGeneration = registryGeneration;

  content->centerline.reserve(samples.size());
  for (const auto &sample : samples) {
    content->centerline.push_back({sample.x, sample.y, sample.z});
  }
  content->nativeSampleIndices = nativeSampleIndices;

  float totalWidth{};
  for (const auto &lane : layout.lanes)
    totalWidth += lane.widthMeters;
  float left = -totalWidth * 0.5f;
  const bool drawnOneWay = (nativeDirectionMode == 1 || nativeDirectionMode == 2) && IsAuthoredOneWay(layout);
  for (std::size_t index = 0; index < layout.lanes.size(); ++index) {
    const auto &source = layout.lanes[index];
    ManagedLane lane;
    lane.id = LaneId(segmentId, index);
    lane.definitionLaneIndex = static_cast<std::uint32_t>(index);
    lane.direction = EffectiveDirection(source, nativeDirectionMode);
    lane.registryDirection = EffectiveDirection(source, 0);
    if (drawnOneWay && SupportsRoadTraffic(source) && !wo_infrastructure::registry::IsDividerLaneKind(source.kind))
      lane.constructionDirection = lane.direction;
    lane.supportsRoadMarkings = source.supportsRoadMarkings;
    lane.features = Features(source);
    lane.widthMeters = source.widthMeters;
    lane.centerOffsetMeters = left + source.widthMeters * 0.5f;
    lane.maximumSpeedKmh = maximumSpeed;
    lane.walkingSpeedFactor = walkingSpeedFactor;
    lane.endpointAPort = PortId(lane.id, ManagedEndpointSide::A);
    lane.endpointBPort = PortId(lane.id, ManagedEndpointSide::B);
    lane.supports = Categories(source.supports);
    lane.crossing = Categories(source.crossing);
    lane.authoredSupports=lane.supports;lane.authoredCrossing=lane.crossing;
    traffic::ExpandRoadCategoryGroups(lane.supports);traffic::ExpandRoadCategoryGroups(lane.crossing);
    lane.allowedLongitudinal = lane.supports;
    lane.allowedCrossing = lane.crossing;
    ManagedEndpointPort capabilitySource;
    capabilitySource.laneFeatures = lane.features;
    capabilitySource.supports = lane.supports;
    lane.capabilityBits = static_cast<std::uint64_t>(
        DeriveManagedLaneCapabilities(capabilitySource));
    lane.centerline.reserve(samples.size());
    for (const auto &sample : samples) {
      lane.centerline.push_back(
          {sample.x + sample.normalX * lane.centerOffsetMeters, sample.y,
           sample.z + sample.normalZ * lane.centerOffsetMeters});
    }
    if (inherited) {
      const auto old =
          std::find_if(inherited->lanes.begin(), inherited->lanes.end(),
                       [index](const auto &value) {
                         return value.definitionLaneIndex == index;
                       });
      if (old != inherited->lanes.end()) {
        // With stored decisions the edits below supply direction, access and
        // markings; only the conditions come from the previous content.
        if (!decisions)
          builder::lane_policy::Inherit(lane, *old);
        lane.conditions = old->conditions;
      }
    }
    if (decisions) {
      const auto edit = std::lower_bound(
          decisions->laneEdits.begin(), decisions->laneEdits.end(),
          static_cast<std::uint32_t>(index),
          [](const builder::lane_policy::Edit &value, std::uint32_t lane) {
            return value.lane < lane;
          });
      if (edit != decisions->laneEdits.end() && edit->lane == index &&
          !builder::lane_policy::Apply(lane, *edit) && decisions->rejected)
        decisions->rejected->push_back(static_cast<std::uint32_t>(index));
    }
    if (index == editedLane) {
      lane.direction = editedDirection;
      lane.directionEdited = true;
      lane.directionFollowsRegistry = false;
      lane.oneWayMarkingsEnabled = true;
    }
    content->lanes.push_back(std::move(lane));
    const auto &inserted = content->lanes.back();
    if (SupportsRoadTraffic(source) &&
        (inserted.direction == ManagedLaneDirection::AToB ||
         inserted.direction == ManagedLaneDirection::BToA)) {
      traffic->lanes.push_back(std::make_unique<ManagedLaneTrafficState>(
          inserted.id, inserted.definitionLaneIndex, inserted.direction,
          maximumSpeed, maximumSpeed));
    }
    left += source.widthMeters;
  }

  output = {std::move(content), std::move(traffic)};
  return true;
} catch (...) {
  return false;
}

bool BuildFootpathContent(
    WorldSegmentId segmentId, std::uint64_t revision,
    std::uint64_t registryGeneration,
    const wo_infrastructure::registry::InfrastructureDefinition &definition,
    const std::vector<builder::geometry_probe::RoadProbeSample> &samples,
    const std::vector<std::uint32_t> &nativeSampleIndices,
    ContentResult &output, const ManagedSegmentContent *inherited) noexcept
try {
  // Ordinary footpaths and drawn pedestrian bridges share the manager-4
  // lane/pedestrian model. Only lane topology is produced here; derivation_authority.cpp
  // (AddFootpathRenderData) adds a footpath's render layers and a foot bridge's
  // cloned native deck/pillar nodes (no layers: it draws like vanilla). Foot
  // tunnel rendering (tube, portals) stays native.
  const wo_infrastructure::registry::LinearInfrastructureLayout *layout{};
  float walkingSpeedPercent{};
  if (const auto *footpath =
          std::get_if<wo_infrastructure::registry::FootpathDefinitionData>(
              &definition.domainData);
      footpath &&
      definition.domain == wo_infrastructure::registry::InfrastructureDomain::Footpaths) {
    layout = &footpath->layout;
    walkingSpeedPercent = footpath->walkingSpeedPercent;
  } else if (const auto *bridge =
                 std::get_if<wo_infrastructure::registry::FootBridgeDefinitionData>(
                     &definition.domainData);
             bridge &&
             definition.domain ==
                 wo_infrastructure::registry::InfrastructureDomain::FootBridges) {
    layout = &bridge->layout;
    walkingSpeedPercent = bridge->walkingSpeedPercent;
  } else if (const auto *tunnel =
                 std::get_if<wo_infrastructure::registry::FootTunnelDefinitionData>(
                     &definition.domainData);
             tunnel &&
             definition.domain ==
                 wo_infrastructure::registry::InfrastructureDomain::FootTunnels) {
    // P8c: foot tunnels share the RoadTunnelDefinitionData alias; the domain
    // tells them from road tunnels.
    layout = &tunnel->layout;
    walkingSpeedPercent = tunnel->walkingSpeedPercent;
  } else {
    return false;
  }
  if (definition.identity.manager != 4 || !layout || layout->lanes.empty() ||
      !std::isfinite(walkingSpeedPercent) || walkingSpeedPercent <= 0)
    return false;
  ContentResult next;
  if (!BuildLaneContent(
          segmentId, revision, registryGeneration,
          {definition.identity.manager, definition.identity.mainType,
           definition.identity.subType},
          *layout, 5.0f * walkingSpeedPercent / 100.0f, 0,
          samples, nativeSampleIndices, next, NoLaneIndex,
          ManagedLaneDirection::None, inherited,
          WalkingSpeedFactorFromPercent(walkingSpeedPercent)))
    return false;
  for (const auto &lane : next.content->lanes)
    if (!HasCapability(static_cast<ManagedLaneCapability>(lane.capabilityBits),
                       ManagedLaneCapability::Pedestrians))
      return false;
  output = std::move(next);
  return true;
} catch (...) {
  return false;
}
} // namespace wo_infrastructure::traffic::graph_only
