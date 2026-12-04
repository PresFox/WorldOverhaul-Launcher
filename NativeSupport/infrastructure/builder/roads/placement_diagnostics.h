#pragma once

#include <atomic>
#include <array>
#include <chrono>
#include <cstdint>
#include <source_location>
#include <sstream>

namespace wo_infrastructure::builder::placement_diagnostics {

// Diagnostics only: scopes never affect placement decisions or native state.
// The runtime sink forwards failures through the Loader's existing logger.
using Sink = void (*)(const wchar_t*) noexcept;
inline std::atomic<Sink> sink{};
inline std::atomic<Sink> debugSink{};
inline std::atomic<Sink> warningSink{};
inline std::atomic<Sink> performanceSink{};
inline std::atomic<Sink> verboseSink{};
inline std::atomic<std::uint64_t> nextOperation{1};

struct Scope;
inline thread_local const Scope* current{};
enum class Work : unsigned {
    SegmentSnapshot, EndpointSnapshot, LiveSegmentScan, LiveEndpointScan,
    EndpointRefreshScan, Preflight, NativeFinalize, NativeMerge,
    RoadRebuild, JunctionPublish, EndpointSearch, IncidentSearch, RoadTargetSearch, PendingAdoption, FinalInput, SharedPublication, Count
};
struct WorkStats { std::uint64_t calls{}, items{}, nanoseconds{}; };
struct PlacementTiming;
inline thread_local PlacementTiming* timing{};
struct PlacementTiming final {
    using Clock = std::chrono::steady_clock;
    PlacementTiming* previous{timing};
    std::array<WorkStats, static_cast<unsigned>(Work::Count)> stats{};
    Clock::time_point start;
    std::uint64_t operation;
    int managerType;
    const wchar_t* label;
    PlacementTiming(std::uint64_t id, int type, const wchar_t* name=L"placement") noexcept
        : start(Clock::now()), operation(id), managerType(type), label(name) { timing = this; }
    ~PlacementTiming() noexcept {
        const auto elapsed = Clock::now() - start;
        timing = previous;
        const auto write = performanceSink.load(std::memory_order_acquire);
        if (!write) return;
        try {
            constexpr const wchar_t* names[] = {L"segment_snapshot", L"endpoint_snapshot",
                L"live_segment_scan", L"live_endpoint_scan", L"endpoint_refresh_scan",
                L"preflight", L"native_finalize", L"native_merge", L"road_rebuild", L"junction_publish",
                L"endpoint_search", L"incident_search", L"road_target_search", L"pending_road_adoption", L"final_input", L"shared_publication"};
            std::wostringstream text;
            text.precision(3); text << std::fixed;
            text << label << L" performance operation=" << operation << L" manager_type=" << managerType
                 << L" total_ms=" << std::chrono::duration<double, std::milli>(elapsed).count()
                 << L" stage_times=inclusive items=cumulative_not_unique";
            for (unsigned i=0; i<stats.size(); ++i) {
                const auto& s=stats[i]; if (!s.calls) continue;
                text << L" " << names[i] << L"{calls=" << s.calls << L",items=" << s.items
                     << L",ms=" << s.nanoseconds / 1000000.0 << L"}";
            }
            write(text.str().c_str());
        } catch (...) {} // Instrumentation must never change placement behavior.
    }
};
// No clock reads, allocation, or log emission outside a placement scope.
struct Measure final {
    PlacementTiming* owner{timing};
    Work work;
    PlacementTiming::Clock::time_point start{};
    explicit Measure(Work kind) noexcept : work(kind) {
        if (owner) start=PlacementTiming::Clock::now();
    }
    void Items(std::uint64_t count=1) noexcept {
        if (owner) owner->stats[static_cast<unsigned>(work)].items += count;
    }
    ~Measure() noexcept {
        if (!owner) return;
        auto& s=owner->stats[static_cast<unsigned>(work)]; ++s.calls;
        s.nanoseconds += std::chrono::duration_cast<std::chrono::nanoseconds>(
            PlacementTiming::Clock::now()-start).count();
    }
};
struct Scope final {
    const Scope* previous{current};
    const char* stage;
    std::uint64_t object;
    std::uint64_t operation;
    explicit Scope(const char* name, std::uint64_t id = 0) noexcept
        : stage(name), object(id), operation(previous ? previous->operation :
              nextOperation.fetch_add(1, std::memory_order_relaxed)) { current = this; }
    ~Scope() { current = previous; }
    Scope(const Scope&) = delete;
    Scope& operator=(const Scope&) = delete;
};

inline bool Report(const char* reason, Sink write, const wchar_t* label,
    const std::source_location where) noexcept {
    if (!write || !current) return false;
    try {
        std::wostringstream text;
        text << label << L" operation=" << current->operation
             << L" function=" << where.function_name()
             << L" file=" << where.file_name() << L":" << where.line()
             << L" reason=" << reason << L" context=";
        for (auto scope = current; scope; scope = scope->previous) {
            if (scope != current) text << L" <- ";
            text << scope->stage << L"(" << scope->object << L")";
        }
        write(text.str().c_str());
    } catch (...) {
        write(L"placement diagnostic formatting failed");
    }
    return false;
}

inline bool Fail(const char* reason,
    const std::source_location where = std::source_location::current()) noexcept {
    return Report(reason, sink.load(std::memory_order_acquire), L"placement failure", where);
}

inline bool Warn(const char* reason,
    const std::source_location where = std::source_location::current()) noexcept {
    return Report(reason, warningSink.load(std::memory_order_acquire), L"placement warning", where);
}

// A caller adding context to an already-reported failure must not emit a
// second error for the same rejection. Independent failures still use Fail.
inline bool Detail(const char* reason,
    const std::source_location where = std::source_location::current()) noexcept {
    return Report(reason, debugSink.load(std::memory_order_acquire), L"placement detail", where);
}

} // namespace wo_infrastructure::builder::placement_diagnostics
