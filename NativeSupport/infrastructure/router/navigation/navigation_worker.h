#pragma once
#include "router/navigation/traffic_navigation.h"
#include "router/network/building_passages.h"
#include "router/network/routing_domain.h"
#include "router/network/routing_input_isolation.h"
#include "router/network/routing_network_health.h"
#include <array>
#include <atomic>
#include <condition_variable>
#include <functional>
#include <map>
#include <mutex>
#include <set>
#include <thread>

namespace wo_infrastructure::traffic {
struct RoutingInput {
    std::uint64_t revision{}, generation{};
    std::vector<ManagedGraphSegmentView> segments;
    ManagedJunctionNetworkPtr junctions;
    std::vector<ManagedBuildingEntrance> buildingEntrances;
    // Captured passage records. Value-only: the graph and search
    // resolve them to entrance nodes by identity, never by dereferencing a
    // native pointer.
    std::vector<building_passages::BuildingPassage> buildingPassages;
};
using RoutingInputPtr = std::shared_ptr<const RoutingInput>;
// Complete changed-record sets relative to baseRevision in the current world.
// Submit/PrepareRestrictions borrow these only while recording restrictions.
struct RoutingChanges {
    std::uint64_t baseRevision{};
    std::vector<ManagedGraphSegmentView> beforeSegments, afterSegments;
    std::vector<ManagedJunction> beforeJunctions, afterJunctions;
    std::vector<ManagedBuildingEntrance> beforeEntrances, afterEntrances;
};
// Appended 2026-10-10 (whole-graph validation). How one revision's failed
// ordinary build was handled: the stages in order, the last failure's
// validation issue and the records excluded on the way. Fixed size, so it is
// copied under the worker mutex and into a result without allocating.
struct RoutingFailureSummary {
    enum class Stage : std::uint8_t {Incremental, Initial, FullRebuild, Isolation, IsolatedBuild, Exclusions};
    // result: the stage's failure (None when it built); count: records the
    // isolation dropped, or records the exclusion step excluded.
    struct StageRecord {Stage stage{}; RoutingBuildFailure result{RoutingBuildFailure::None}; std::size_t count{};};
    static constexpr std::size_t MaxExcluded = 8;
    std::uint64_t revision{};
    RoutingBuildFailure firstFailure{RoutingBuildFailure::None}, lastFailure{RoutingBuildFailure::None};
    builder::segment_ownership::ManagedGraphBuildFailure lastGraphFailure{builder::segment_ownership::ManagedGraphBuildFailure::None};
    std::array<StageRecord, 6> stages{};
    std::size_t stageCount{};
    // Exclusions carried from earlier revisions and applied before the build.
    std::size_t carriedExclusions{};
    // Static snake_case reason the revision gave up (nullptr when published).
    const char* stopReason{};
    builder::segment_ownership::ManagedGraphValidationIssue validation;
    std::array<RoutingIsolatedRecord, MaxExcluded> excluded{};
    std::size_t excludedCount{};
    bool published{};
};
struct RoutingResult {
    RoutingInputPtr input;
    ManagedTrafficGraphPtr graph;
    std::shared_ptr<const Navigation> navigation;
    RoutingIsolation isolated;
    std::uint64_t buildMicroseconds{};
    std::uint64_t sectionsBuilt{}, sectionsReused{}, contextSegments{}, localGraphNodes{}, localNavigationArcs{};
    bool fullDiscovery{};
    // Builder stage split of buildMicroseconds (RoutingSectionBuildStats);
    // both attempts are summed when an isolation retry rebuilt the result.
    std::uint64_t selectionMicroseconds{}, graphMicroseconds{}, navigationMicroseconds{}, composeMicroseconds{};
    // Appended 2026-10-06 (graph integrity, contract 6). firstFailure is why
    // the ordinary incremental attempt failed when recovery was needed (None
    // otherwise); graphFailure* is the graph builder's detail for it.
    RoutingBuildFailure firstFailure{RoutingBuildFailure::None};
    builder::segment_ownership::ManagedGraphBuildFailure graphFailure{builder::segment_ownership::ManagedGraphBuildFailure::None};
    WorldSegmentId graphFailureSegmentId{};
    std::uint32_t graphFailureLaneIndex{NoGraphIndex};
    ManagedJunctionId graphFailureJunctionId{};
    // A full initial rebuild (previous = {}) replaced the failed incremental one.
    bool escalatedFullBuild{};
    // Isolation ran, and the published graph omits at least one input record.
    bool isolationRan{}, degraded{};
    // Local graph report of the published build: skipped/repaired lanes,
    // unattached or re-attached entrances, skipped movements, short links.
    std::shared_ptr<const builder::segment_ownership::ManagedTrafficGraphBuildReport> graphReport;
    // Appended 2026-10-10. recovery: how the failed ordinary build of this
    // revision was handled (set when firstFailure != None). Records excluded
    // on whole-graph validation are also in `isolated` (WholeGraphValidation).
    // failedRevisionsBefore: distinct revisions that failed outright since the
    // previous publication (set by Run).
    RoutingFailureSummary recovery;
    std::uint64_t failedRevisionsBefore{};
    // Appended P2: census of this published revision (worker thread).
    RoutingNetworkHealth health;
};
using RoutingResultPtr = std::shared_ptr<const RoutingResult>;

enum class NavigationBuildStage { GraphReady, NavigationReady, BeforePublish };
struct RoutingRestrictionStats {
    std::uint64_t revision{};
    std::uint64_t comparedSegments{}, comparedLanes{}, comparedMovements{}, comparedEntrances{};
    bool selective{};
    // A supplied change set could not be used; legacy submissions leave false.
    bool fallback{};
};
struct NavigationBuildStats {
    std::uint64_t attempted{}, completed{}, cancelled{}, failed{}, intermediate{};
    std::uint64_t totalMicroseconds{}, lastMicroseconds{};
    RoutingRestrictionStats lastRestrictions;
};

// Inputs contain no engine resource owners and no mutable native references.
// Construct/start and Stop are component lifecycle operations, never DllMain.
class NavigationWorker {
public:
    using Builder = std::function<RoutingResultPtr(const RoutingInputPtr&)>;
    using BuildObserver = std::function<void(std::uint64_t, NavigationBuildStage)>;
    NavigationWorker();
    explicit NavigationWorker(Builder builder, BuildObserver observer = {});
    ~NavigationWorker();
    // Runtime publications record restrictions immediately, but may defer work
    // until the frame has also captured the placement's building entrances.
    void Submit(RoutingInputPtr input, bool deferBuild = false,
                const RoutingChanges* changes = nullptr);
    // Preparation-thread path. Domain checks and restriction comparisons run
    // outside the submission mutex, against the last submitted input. The
    // exact immutable input/base pair is retained as a preparation receipt.
    // False means invalid/stale/stopped; any closures already applied remain.
    bool PrepareRestrictions(const RoutingInputPtr& input,
                             const RoutingChanges* changes = nullptr);
    // Game-thread handoff: verifies/consumes that receipt and queues work with
    // no segment, entrance or movement scan. False leaves current input intact.
    bool SubmitPrepared(RoutingInputPtr input);
    void FlushSubmission();
    RoutingResultPtr Completed() const {return completed_.load(std::memory_order_acquire);}
    void Stop();
    std::uint64_t FailedRevision() const {return failed_.load();}
    const char* FailedStage() const {return failedStage_.load();}
    // Reason of the most recent failed revision (None after a success), and
    // the graph builder detail when that reason is GraphBuild.
    RoutingBuildFailure FailedReason() const {return failedReason_.load();}
    builder::segment_ownership::ManagedGraphBuildFailure FailedGraphReason() const {return failedGraphReason_.load();}
    // Summary of the latest revision that gave up (match its revision against
    // FailedRevision()); builder-injected and exception failures leave none.
    RoutingFailureSummary LastFailure() const {std::lock_guard lock(mutex_); return lastFailure_;}
    std::shared_ptr<NavigationRestrictions> Restrictions() const {return restrictions_;}
    NavigationBuildStats Statistics() const;
    void PruneRestrictions();
private:
    void Run();
    std::shared_ptr<RoutingResult> BuildRouting(const RoutingInputPtr& input);
    bool CancelObsolete(const RoutingInputPtr& input);
    bool Checkpoint(const RoutingInputPtr& input, NavigationBuildStage stage);
    void RestrictChanges(const RoutingInputPtr& previous, const RoutingInputPtr& next,
                        const RoutingChanges* changes = nullptr,
                        RoutingRestrictionStats* statistics = nullptr);
    Builder builder_;
    BuildObserver observer_;
    mutable std::mutex mutex_;
    std::condition_variable wake_;
    std::atomic_bool dirty_{false};
    bool stopping_{};
    bool submissionDeferred_{};
    // Worker-thread state. Two obsolete builds may be skipped before allowing
    // one restricted intermediate revision to complete during continuous edits.
    bool allowIntermediate_{}, cancelled_{};
    NavigationBuildStats stats_; // protected by mutex_
    RoutingInputPtr latest_;
    RoutingInputPtr prepared_, preparedBase_; // protected by mutex_
    RoutingRestrictionStats preparedStats_;
    bool preparedRestrictionFailed_{};
    std::atomic<RoutingResultPtr> completed_;
    std::atomic_uint64_t failed_{};
    std::atomic<const char*> failedStage_{"graph/navigation"};
    std::atomic<RoutingBuildFailure> failedReason_{RoutingBuildFailure::None};
    std::atomic<builder::segment_ownership::ManagedGraphBuildFailure> failedGraphReason_{
        builder::segment_ownership::ManagedGraphBuildFailure::None};
    // Section leases can outlive the full published Navigation. Group weak
    // owners by admission clock; pruning probes only the oldest group.
    std::map<std::uint64_t, std::vector<std::weak_ptr<const void>>> readers_;
    std::uint64_t prunedThrough_{};
    ManagedTrafficGraphBuildCache graphCache_; // accessed only by Run/BuildRouting
    RoutingFailureSummary lastFailure_; // protected by mutex_
    // Records excluded on whole-graph validation (accessed only by Run/
    // BuildRouting). Each stays out of later builds while its fingerprint
    // (own data + direct neighbours, RoutingRecordFingerprints) is unchanged
    // in the same world generation; a change re-admits it for a retry.
    struct RoutingExclusion {RoutingIsolatedRecord record; std::uint64_t fingerprint{}, generation{};};
    static constexpr std::size_t MaxCarriedExclusions = 64;
    std::vector<RoutingExclusion> exclusions_;
    // Per-record build state (P2, accessed only by Run/BuildRouting) of world
    // generation storeGeneration_: each junction's last Ok/Degraded build (for
    // reuse when its record later fails), each built junction's latest status
    // and the roads the graph builder dropped. Merged after every published
    // build; cleared on a generation change and in Run's teardown.
    builder::segment_ownership::ManagedGraphLastGoodStore lastGood_;
    std::map<ManagedJunctionId, builder::segment_ownership::ManagedGraphJunctionStatus> junctionStatus_;
    std::set<WorldSegmentId> droppedRoads_;
    std::uint64_t storeGeneration_{};
    std::shared_ptr<NavigationRestrictions> restrictions_{std::make_shared<NavigationRestrictions>()};
    std::thread thread_;
};
}
