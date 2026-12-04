#pragma once
#include "router/network/managed_traffic_graph.h"
#include "router/traffic/traffic_models.h"
#include "router/navigation/navigation_restrictions.h"
#include "router/navigation/navigation_section_identity.h"
#include <atomic>
#include <cmath>
#include <unordered_map>

namespace wo_infrastructure::traffic {
using namespace builder::segment_ownership;
using AgentId = std::uint64_t;
enum class TripKind : std::uint8_t {
  Ordinary,
  DistributionDelivery,
  ConstructionOutbound,
  ConstructionReturn
};
struct Traveller {
  bool operator==(const Traveller&) const = default;
  std::vector<TrafficCategoryId> categories;
  ManagedLaneCapability capability{ManagedLaneCapability::RoadVehicles};
  DriverParameters driver;
  TripKind trip{TripKind::Ordinary};
  bool emergency{};
  bool requiresTrolleySupport{};
  // Bound to or from a road worksite: may take the junction/continuation step
  // onto an unfinished branch's endpoint, never travel along unfinished lanes.
  bool worksiteAccess{};
  double length{4.5}, width{1.8};
  // Travel-facing extents from the published pose. -1 retains the symmetric
  // legacy envelope; articulated actors publish their complete body hull.
  double frontExtent{-1}, rearExtent{-1};
  // Road-mode rail vehicle (tram): every arc must carry tram track.
  bool requiresTramTrack{};
  // Electric vehicle: every arc's native segment must be energized.
  bool requiresEnergizedWire{};
};
[[nodiscard]] inline double FrontExtent(const Traveller &t) noexcept {
  return t.frontExtent == -1 ? t.length * .5 : t.frontExtent;
}
[[nodiscard]] inline double RearExtent(const Traveller &t) noexcept {
  return t.rearExtent == -1 ? t.length * .5 : t.rearExtent;
}
[[nodiscard]] inline bool ValidEnvelope(const Traveller &t) noexcept {
  const auto front = FrontExtent(t), rear = RearExtent(t);
  return std::isfinite(t.length) && t.length > 0 && std::isfinite(t.width) &&
         t.width > 0 && std::isfinite(front) && std::isfinite(rear) &&
         front >= 0 && rear >= 0 &&
         std::abs(front + rear - t.length) <= 1e-6 * t.length;
}
struct NavigationArc {
  std::shared_ptr<NavigationRestrictions> restrictions;
  std::uint64_t routingRevision{};
  ManagedGraphEdge edge;
  std::uint32_t sourceEdge{NoGraphIndex};
  bool againstDirection{};
  bool pedestrianDeparture{};
  bool towardLeft{};
  bool supportsTrolley{};
  WorldLaneId targetLane{};
  LaneConditions conditions;
  double width{3.0};
  // Min of source/target lane ManagedLane::walkingSpeedFactor. Only meaningful
  // for pedestrian-capable arcs; CostOfArc treats non-finite/<=0 as 1.0.
  float walkingSpeedFactor{1.0f};
  // LaneChange only: metres from the change's landing node to the next point a
  // route can leave the target lane (intersection, lane-merge split or other
  // fork, lane end), followed across segment joints, transitions and joining
  // branches, capped at 800 m; < 0 is unknown. CostOfArc prices placement from
  // it (LaneChangePlacementSeconds). The gentle-exit rule (kGentleExitMeters)
  // is applied to the segment's own run when the arc is built.
  float changeRemainingMeters{-1};
  // LaneChange only: the escape pull-out (lands 5-15 m ahead), a low-speed
  // manoeuvre used by the simulation's overtaking decision in close quarters.
  // CanEnter refuses it, so no route search ever selects it; see
  // CanEnterOvertake.
  bool overtakeOnly{};
  // LaneChange only: speed-scaled comfortable length for this lane pair
  // (ComfortableLaneChangeMeters); 0 = unpriced (short-run fallback).
  float comfortableChangeMeters{};
  // Aliasing pointers retain the immutable lane set while reading its live
  // atomic speed values without rebuilding topology.
  std::shared_ptr<const ManagedLaneTrafficState> traffic,targetTraffic;
  // Tram track along this arc: tram-featured lanes at both ends, a drawn
  // Tram movement at a junction (never a U-turn), a tram passage, never a
  // lane change or crossing.
  bool supportsTramTrack{};
};
struct NavigationShortcutIndex;
struct LaneProjectionIndex {
  struct Bounds {
    ManagedFloat3 minimum{},maximum{};
    std::uint32_t begin{},end{},left{NoGraphIndex},right{NoGraphIndex};
  };
  std::vector<double> stations;
  std::vector<Bounds> bounds;
};
struct NavigationArcSpatialIndex {
  static constexpr double cellSize=32;
  SharedRecordMap<std::uint64_t,std::vector<std::uint32_t>> cells;
  std::vector<std::uint32_t> overflow;
  std::size_t arcCount{};
};
struct NavigationEntranceIndex {
  SharedRecordMap<void*,std::vector<std::uint32_t>> pedestrian,roadInputs,roadOutputs;
  SharedRecordMap<WorldEndpointId,std::vector<std::uint32_t>> waypoints;
};
struct LaneGeometryQueryMetrics {
  std::size_t projectionQueries{},projectedSegments{},pointQueries{},pointSegments{};
};
struct NavigationBuildMetrics {
  LaneGeometryQueryMetrics geometry;
  std::size_t indexedLaneSamples{},entranceNodeVisits{};
  // Appended P2: junction/continuation arcs dropped because a lane they join
  // is absent from this build's lane set (the rest of the network builds).
  std::size_t skippedMissingLaneArcs{};
};
struct NavigationSectionDirectory;
struct Navigation {
  ManagedTrafficGraphPtr source;
  SectionedVector<ManagedGraphNode> nodes;
  SectionedVector<NavigationArc> arcs;
  std::shared_ptr<const NavigationSectionDirectory> sections;
  SectionedVector<NavigationReference> nodeReferences, arcReferences;
  SectionedVector<SharedGraphVector<std::uint32_t>> outgoingByNode;
  [[nodiscard]] NavigationReference NodeReference(std::uint32_t) const noexcept;
  [[nodiscard]] NavigationReference ArcReference(std::uint32_t) const noexcept;
  [[nodiscard]] std::uint32_t ResolvesNode(const NavigationReference&) const noexcept;
  [[nodiscard]] std::uint32_t ResolvesArc(const NavigationReference&) const noexcept;
  [[nodiscard]] bool OwnsNode(std::uint32_t i) const noexcept { return nodes.Live(i); }
  [[nodiscard]] bool OwnsArc(std::uint32_t i) const noexcept { return arcs.Live(i); }
  // Worker-built navigation uses two contiguous arrays rather than one heap
  // allocation (and Debug iterator proxy) for every node. Draft views may use
  // outgoing until their arcs are complete; only one representation is populated.
  std::vector<std::uint32_t> outgoingOffsets, outgoingArcs;
  std::vector<std::vector<std::uint32_t>> outgoing;
  [[nodiscard]] std::size_t OutgoingNodeCount() const noexcept {
    if(sections)return nodes.size();
    return outgoingOffsets.empty() ? outgoing.size() : outgoingOffsets.size()-1;
  }
  [[nodiscard]] std::span<const std::uint32_t> Outgoing(std::size_t node) const noexcept {
    if(sections)return outgoingByNode.Live(node) ? std::span<const std::uint32_t>(outgoingByNode[node]) : std::span<const std::uint32_t>{};
    if(node>=OutgoingNodeCount())return {};
    if(outgoingOffsets.empty())return outgoing[node];
    return std::span<const std::uint32_t>(outgoingArcs).subspan(
        outgoingOffsets[node],outgoingOffsets[node+1]-outgoingOffsets[node]);
  }
  // Explicitly materialize a mutable draft when authoring an existing view.
  // Published navigation is const and never enters this path.
  void EditOutgoing() {
    if(outgoingOffsets.empty()&&!sections)return;
    std::vector<std::vector<std::uint32_t>> draft(OutgoingNodeCount());
    for(std::size_t i=0;i<draft.size();++i) {
      const auto arcsAtNode=Outgoing(i);
      draft[i].assign(arcsAtNode.begin(),arcsAtNode.end());
    }
    outgoing=std::move(draft);outgoingOffsets.clear();outgoingArcs.clear();outgoingByNode.clear();sections.reset();nodeReferences.clear();arcReferences.clear();
  }
  SharedRecordMap<WorldLaneId, ManagedLane> lanes;
  SharedRecordMap<ManagedJunctionId, ManagedJunction> junctions;
  // Derived, revision-local identity lookups. Exact geometry/policy predicates
  // remain authoritative after narrowing to one physical lane.
  SharedRecordMap<WorldLaneId, std::vector<std::uint32_t>> arcsByLane;
  SharedRecordMap<WorldLaneId, std::vector<std::uint32_t>> nodesByLane;
  std::shared_ptr<const NavigationShortcutIndex> shortcuts;
  std::shared_ptr<const NavigationArcSpatialIndex> spatial;
  // Immutable lane prefix stations and segment bounds. Geometry changes create
  // a new Navigation; hand-built views without this index use exact projection.
  SharedRecordMap<WorldLaneId,LaneProjectionIndex> laneGeometry;
  // Filled by the worker in final node order, including an empty index for an
  // empty world. Runtime consumers borrow these vectors without rescanning.
  std::shared_ptr<const NavigationEntranceIndex> entrances;
  bool indexed{};
};
// A derived routing view; the managed graph and lane snapshots remain
// authority.
enum class NavigationBuildFailure { None, InvalidGraph, Allocation, Unexpected };
[[nodiscard]] bool BuildNavigation(ManagedTrafficGraphPtr,
                                   std::span<const ManagedGraphSegmentView>,
                                   const ManagedJunctionNetwork &,
                                   Navigation &output,
                                   NavigationBuildFailure* failure = nullptr,
                                   NavigationBuildMetrics* metrics = nullptr,
                                   bool useLaneGeometryIndex = true) noexcept;
struct Congestion {
  // Completion sampling and observed physical occupancy need separate clocks:
  // touching a queue must not reduce the next measured sample's EWMA weight.
  struct Estimate {
    double secondsPerMeter{}, updatedAt{}, occupiedAt{};
  };
  std::unordered_map<WorldLaneId, Estimate> lanes;
  double currentTime{};
  void Advance(double now) noexcept;
  void KeepAlive(WorldLaneId, double now) noexcept;
  void Observe(WorldLaneId lane, double distance, double seconds, double now);
  // Live occupancy sample (native 1406BBB90): pulls the estimate toward the
  // pace of the vehicles on the lane now, rising fast and recovering slowly.
  // Stamps occupiedAt only, so completion samples keep their EWMA weight.
  void Live(WorldLaneId lane, double secondsPerMeter, double dt, double now);
  [[nodiscard]] double SecondsPerMeter(WorldLaneId,
                                       double freeFlow) const noexcept;
};
struct RouteCost {
  double seconds{}, wrongWayMeters{};
};
[[nodiscard]] double EffectiveArcSpeedMps(const NavigationArc&) noexcept;
// Shared by A*, replanning and discretionary MOBIL route comparisons. Partial
// distances are used when restoring a pose already inside an arc.
// Roads being upgraded (SurfaceState::Upgrade) stay open to every traveller
// as a last resort (user decision 2026-10-06): a large cost so any finished
// alternative wins, and a crawl speed while actually on the lane.
inline constexpr double kUpgradeVehicleFixedSeconds = 3600, kUpgradeVehicleSecondsPerMeter = 600;
inline constexpr double kUpgradePedestrianFixedSeconds = 600, kUpgradePedestrianSecondsPerMeter = 60;
inline constexpr double kUpgradeVehicleSpeedKmh = 10;
// Applied to NavigationArc::walkingSpeedFactor of an Upgrade arc (half speed).
inline constexpr float kUpgradeWalkingSpeedFactor = .5f;
[[nodiscard]] RouteCost CostOfArc(const NavigationArc &, const Traveller &,
                                  const Congestion &,
                                  double distanceMeters = -1) noexcept;
struct RouteStep {
  std::uint32_t arc{NoGraphIndex};
  NavigationReference reference;
};
struct Route {
  std::uint64_t graphRevision{};
  std::vector<RouteStep> steps;
  double costSeconds{};
  double wrongWayMeters{};
};
enum class RouteResult { Found, NoRoute, InvalidRequest, ResourceLimit, Cancelled };
// Immutable worker result. Pose restoration is selected without simulation
// mutation; adoption supplies the actor identity, destination token and clock.
struct PreparedResume {
  std::shared_ptr<const Navigation> navigation;
  Traveller traveller;
  std::uint32_t origin{NoGraphIndex}, destination{NoGraphIndex};
  Route route;
  ManagedFloat3 position, heading;
  double speed{}, station{};
};
// Original arc order is retained for deterministic projection tie-breaking.
// Draft/standalone navigation without an index uses the dense reference set.
void NearbyNavigationArcs(const Navigation&,ManagedFloat3 position,double radius,
                           std::vector<std::uint32_t>& output);
[[nodiscard]] RouteResult PrepareResume(
    std::shared_ptr<const Navigation>, const Traveller&, const Congestion&,
    std::span<const std::uint32_t> destinations, ManagedFloat3 position,
    ManagedFloat3 heading, double speed, PreparedResume& output,
    std::size_t expansionLimit = 1000000,
    const std::atomic_bool* cancelled = nullptr) noexcept;
[[nodiscard]] bool CanEnter(const NavigationArc &, const Traveller &,
                            bool allowConstructionEscape,
                            std::uint32_t origin) noexcept;
// CanEnter for an overtakeOnly escape pull-out (every other gate unchanged).
// Only the simulation's overtaking decision may install such an arc in a route.
[[nodiscard]] bool CanEnterOvertake(const NavigationArc &, const Traveller &,
                                    bool allowConstructionEscape,
                                    std::uint32_t origin) noexcept;
// Lane-change geometry (2026-10-08). From every non-junction node of a lane
// pair BuildNavigation emits, in this Outgoing order: the compact change
// (nearest landing 15-45 m ahead, or the 0.5-45 m short-run fallback), the
// gentle change (first landing in [Lc, Lc + slack], else the farthest fitted
// landing in [15, Lc)), and the escape pull-out (5-15 m, overtakeOnly).
// Lc = clamp(max(kComfortSeconds * v, kHeadingFactor * lateral), floor,
// ceiling): ~3 s of travel at the pair's static lane speed, never a peak
// heading above ~12 degrees (7 = 1.486 / tan 12 for the smoothstep profile).
inline constexpr double kLaneChangeComfortSeconds = 3, kLaneChangeHeadingFactor = 7,
                        kLaneChangeComfortFloor = 25, kLaneChangeComfortCeiling = 100,
                        kLaneChangeComfortSlack = 15;
// A gentle or fitted landing on a run that ends at an intersection (any
// junction that is not a road connection: plain segment joints, road-type
// transitions and road ends do not count) leaves at least this much of the run
// (the weave slack) for the turn queue behind it.
inline constexpr double kGentleExitMeters = 40;
// Routing price of a change shorter than its comfortable length:
// kTightChangeSeconds x (1 - L / (Lc x (1 - tolerance))). A change within the
// tolerance of Lc counts as comfortable (unpriced): its arc length runs a
// little short of the target-lane distance that selected it on a curve toward
// the outer lane, and a 5 % shorter change is not a visibly sharper one.
inline constexpr double kTightChangeSeconds = 3, kLaneChangeComfortTolerance = .05;
[[nodiscard]] double ComfortableLaneChangeMeters(double speedKmh,
                                                 double lateralMeters) noexcept;
// Seconds CostOfArc adds to a routed (non-overtakeOnly) change shorter than its
// comfortable length; 0 for gentle (and near-gentle), escape and unpriced arcs.
[[nodiscard]] double LaneChangeTightnessSeconds(const NavigationArc &) noexcept;
// Placement cost of a LaneChange arc (seconds, >= 0; 0 when the remaining
// distance is unknown): least where the landing leaves the weave slack
// (40 m + braking distance at the lane speed + one stagger) plus 8 s of travel
// before the next decision point of the target lane (changeRemainingMeters),
// rising slowly either side of that lead and faster inside the slack. It moves
// a change along the approach; it adds at most a few seconds to a route.
// The tightness price (above) makes A* prefer gentle, then fitted, then compact.
[[nodiscard]] double LaneChangePlacementSeconds(const NavigationArc &,
                                                const Traveller &) noexcept;
// True only for an arc that CanEnter refuses solely because its surface is
// NewConstruction: every other gate (restrictions, capability, width, access,
// direction) still applies. Used to let a construction query reach the node of
// an unfinished road without ever driving along it.
[[nodiscard]] bool CanEnterNewConstruction(const NavigationArc &,
                                           const Traveller &,
                                           std::uint32_t origin) noexcept;
struct RouteSearchMetrics {std::size_t expansions{},passes{};};
enum class RouteSearchMetric { TravelTime, Distance };
// Maximum opaque per-label policy state a SearchEdgePolicy may carry. The
// building-service projection needs the two inherited crossing bytes
// (record +0x31/+0x32) and the last native node the path reached.
inline constexpr std::size_t kMaxPolicyStateBytes = 32;
// One label set and one expansion budget for the complete source/goal group,
// including the optional construction-return pass. Input order breaks equal
// endpoint-pair costs; walking departure remains bound to the selected source.
// originPosition, when supplied, seeds each origin with the time to reach it
// from that point instead of 0: seeding every entrance at 0 picked the one
// cheapest for the destination even while the vehicle stood at another.
// Distance ranks physical route metres with the same direction/access policy.
// Route.costSeconds still reports the selected path's travel time; an optional
// originPosition bias affects selection only, in the chosen metric's units.
// Optional extra admission for one traversal, applied after CanEnter. Used by
// the building-service query adapter to reproduce an audited native query
// policy (finished-road, crossing and segment-kind gates) inside the existing
// search instead of a second pathfinder. The callback runs on the calling
// thread inside the synchronous search and must be side-effect free; it must
// not be used for a job submitted to a worker thread.
struct SearchEdgePolicy {
  // previousNode is the node the search arrived at fromNode from
  // (NoGraphIndex when fromNode is an origin); fromNode/arcIndex/toNode
  // identify the candidate traversal in the graph the search is running over
  // (for a reverse search the traversal is fromNode -> toNode over arcIndex,
  // whose own direction is toNode -> fromNode). `arrivedState` is the opaque
  // per-label state the search carries from the origin through every accepted
  // traversal (null at an origin, zeroed) and `nextState` receives the state to
  // store with the reached label; it must always be written when accept()
  // returns true. Both blobs are labelStateBytes long.
  bool (*accept)(void *context, std::uint32_t previousNode,
                 std::uint32_t fromNode, std::uint32_t arcIndex,
                 std::uint32_t toNode, const void *arrivedState,
                 void *nextState) noexcept = nullptr;
  // Stable label identity derived from the state blob accept() wrote. Two
  // arrivals at the same node with different identities are independent labels
  // (the building-service policy keys on the crossing flags and the last native
  // anchor). Null means every arrival at a node shares one identity.
  std::uint64_t (*identity)(void *context,
                            const void *labelState) noexcept = nullptr;
  // Optional metric priority of one traversal. Null means the traversal's
  // physical metres, which is the historical ranking. It must be finite and
  // non-negative; the search rejects the traversal otherwise.
  double (*priority)(void *context, std::uint32_t arcIndex,
                     double meters) noexcept = nullptr;
  void *context{};
  std::size_t labelStateBytes{};
};

[[nodiscard]] RouteResult FindRouteToAny(const Navigation&,const Traveller&,
    const Congestion&,std::span<const std::uint32_t> origins,
    std::span<const std::uint32_t> destinations,Route&,
    std::uint32_t& selectedOrigin,std::uint32_t& selectedDestination,
    std::size_t expansionLimit=1000000,const std::atomic_bool* cancelled=nullptr,
    RouteSearchMetrics* metrics=nullptr,
    const ManagedFloat3* originPosition=nullptr,
    RouteSearchMetric metric=RouteSearchMetric::TravelTime,
    const SearchEdgePolicy* edgePolicy=nullptr) noexcept;
[[nodiscard]] RouteResult
FindRoute(const Navigation &, const Traveller &, const Congestion &,
          std::uint32_t origin, std::uint32_t destination, Route &output,
          std::size_t expansionLimit = 1000000,
          const std::atomic_bool* cancelled = nullptr) noexcept;
[[nodiscard]] ManagedFloat3 PointAt(std::span<const ManagedFloat3>,
                                    double station) noexcept;
[[nodiscard]] double CurveLength(std::span<const ManagedFloat3>) noexcept;
[[nodiscard]] double ProjectStation(std::span<const ManagedFloat3>,
                                    ManagedFloat3) noexcept;
[[nodiscard]] double ProjectLaneStation(const Navigation&,WorldLaneId,
                                        ManagedFloat3,LaneGeometryQueryMetrics* metrics = nullptr) noexcept;
[[nodiscard]] ManagedFloat3 PointOnLane(const Navigation&,WorldLaneId,double station,
                                        LaneGeometryQueryMetrics* metrics = nullptr) noexcept;
} // namespace wo_infrastructure::traffic
