#pragma once

// Builder piece registry: runtime ids, piece -> definition binding and the
// read-only snapshot queries the traffic code consumed from the deleted mirror
// (PLAN.md §13 kept list, P0-C; P0C_CONTRACT.md §5). Owner at P0-C: G4.
//
// After the cut nothing registers a piece until P1 (K41): every query answers
// "absent" (id 0, null content, empty vectors), so traffic code keeps
// compiling and runs on empty inputs. Pointers are identity tokens; a caller
// re-checks registration before reading a native prefix. Thread-safe: one
// registry mutex, never held across a native call; queries copy snapshots.
// No native hook, no tail construction: the enlarged allocations of the
// builder_patches allocation-size sites carry no WorldOverhaul state now.

#include "builder/core/builder_types.h"
#include "native/endpoint_native_abi.h"
#include "native/segment_native_abi.h"

#include <cstdint>
#include <span>
#include <vector>

// Value types of the deleted segment_ownership.h, unchanged. They stay in the
// type namespace shared with managed_segment_tail.h so the 50+ consumers keep
// their spelling; only the functions moved to builder_core::registry.
namespace wo_infrastructure::builder::segment_ownership {

struct ManagedSegmentSnapshot final {
    NativeSegmentCompat* native{};
    WorldSegmentId id{};
    ManagedSegmentContentPtr content;
    ManagedSegmentTrafficStatePtr traffic;
    WorldEndpointId endpointAId{};
    WorldEndpointId endpointBId{};
    const NativeEndpointCompat* endpointANative{};
    const NativeEndpointCompat* endpointBNative{};
};

struct ManagedEndpointSnapshot final {
    NativeEndpointCompat* native{};
    WorldEndpointId id{};
    ManagedEndpointContentPtr content;
};

struct NativeNetworkSnapshot {
    void* manager{};
    std::vector<ManagedSegmentSnapshot> segments;
    std::vector<ManagedEndpointSnapshot> endpoints;
};

}  // namespace wo_infrastructure::builder::segment_ownership

namespace wo_infrastructure::builder::builder_core::registry {

using segment_ownership::ManagedEndpointContentPtr;
using segment_ownership::ManagedEndpointSnapshot;
using segment_ownership::ManagedSegmentContentPtr;
using segment_ownership::ManagedSegmentSnapshot;
using segment_ownership::ManagedSegmentTrafficStatePtr;
using segment_ownership::NativeEndpointCompat;
using segment_ownership::NativeNetworkSnapshot;
using segment_ownership::NativeSegmentCompat;
using segment_ownership::WorldEndpointId;
using segment_ownership::WorldSegmentId;

// ---- Registration (new design; first caller is P1's emitter, game thread) ----
// Assigns the next runtime id, or returns the existing id for a registered
// pointer. 0 on invalid input. `definition` is the builder's binding; the
// native +0x120/+0x124 fields need not equal it (R7).
[[nodiscard]] WorldSegmentId RegisterSegment(void* manager, NativeSegmentCompat* native,
    PieceIdentity definition) noexcept;
[[nodiscard]] WorldEndpointId RegisterEndpoint(void* manager, NativeEndpointCompat* native) noexcept;
// Before the native object is freed. Unknown pointers are ignored.
void UnregisterSegment(const NativeSegmentCompat* native) noexcept;
void UnregisterEndpoint(const NativeEndpointCompat* native) noexcept;
// Replace the immutable content of a registered piece. False when absent.
[[nodiscard]] bool PublishSegmentContent(const NativeSegmentCompat* native,
    ManagedSegmentContentPtr content, ManagedSegmentTrafficStatePtr traffic) noexcept;
[[nodiscard]] bool PublishEndpointContent(const NativeEndpointCompat* native,
    ManagedEndpointContentPtr content) noexcept;
// World teardown: drops every record. Ids are not reused within a process.
void Clear() noexcept;

// ---- Runtime ids and binding ----
[[nodiscard]] bool IsManagedSegment(const NativeSegmentCompat* native) noexcept;
[[nodiscard]] WorldSegmentId SegmentId(const NativeSegmentCompat* native) noexcept;
[[nodiscard]] bool IsManagedEndpoint(const NativeEndpointCompat* native) noexcept;
[[nodiscard]] WorldEndpointId EndpointId(const NativeEndpointCompat* native) noexcept;
// The builder's piece -> definition binding (builder_types.h PieceIdentity,
// manager:main:sub). Takes the raw collector pointer
// (draw-stage sites in builder_patches); false for any unregistered pointer.
[[nodiscard]] bool Definition(const void* nativeSegment, PieceIdentity& identity) noexcept;
// Borrowed manager recorded at registration; nullptr when absent.
[[nodiscard]] void* NativeSegmentManager(const NativeSegmentCompat* native) noexcept;
// Bumped by every registration change and publication. Read before and after
// a pair of snapshots; cache only an unchanged stamp.
[[nodiscard]] std::uint64_t LiveNetworkRevision() noexcept;

// ---- Snapshot queries (moved from segment_ownership.*) ----
[[nodiscard]] ManagedSegmentContentPtr SnapshotSegmentContent(const NativeSegmentCompat* native) noexcept;
[[nodiscard]] ManagedSegmentTrafficStatePtr SnapshotSegmentTraffic(const NativeSegmentCompat* native) noexcept;
[[nodiscard]] ManagedEndpointContentPtr SnapshotEndpointContent(const NativeEndpointCompat* native) noexcept;
[[nodiscard]] std::vector<ManagedSegmentSnapshot> SnapshotLiveSegments() noexcept;
// False only on allocation failure; output is replaced.
[[nodiscard]] bool SnapshotLiveSegments(std::vector<ManagedSegmentSnapshot>& output) noexcept;
// Missing ids are normal absence. Failure keeps output unchanged.
[[nodiscard]] bool SnapshotSelectedSegments(std::span<const WorldSegmentId> ids,
    std::vector<ManagedSegmentSnapshot>& output) noexcept;
[[nodiscard]] std::vector<ManagedEndpointSnapshot> SnapshotLiveEndpoints() noexcept;
[[nodiscard]] bool SnapshotLiveEndpoints(std::vector<ManagedEndpointSnapshot>& output) noexcept;
[[nodiscard]] bool SnapshotSelectedEndpoints(std::span<const WorldEndpointId> ids,
    std::vector<ManagedEndpointSnapshot>& output) noexcept;
// Registered segments incident to the named end points (native +0x28 vector,
// filtered to registered pieces). A road/footpath +0xD0 link is not incidence:
// the derived junction joins the two families (P7).
[[nodiscard]] bool SnapshotEndpointIncidentSegments(std::span<const WorldEndpointId> ids,
    std::vector<WorldSegmentId>& segments) noexcept;

// ---- Native manager vectors (moved from segment_ownership.cpp) ----
// Copies manager +0x2B0 (segments) / +0x298 (end points); empty on a null,
// malformed or over-1'000'000-entry vector. Game thread.
[[nodiscard]] std::vector<void*> SnapshotManagerSegments(void* manager);
[[nodiscard]] std::vector<void*> SnapshotManagerEndpoints(void* manager);
// Save/load boundary, game thread: native vector order, including
// unregistered entries (id 0, null content). False on a malformed vector.
[[nodiscard]] bool SnapshotNativeNetwork(void* manager, NativeNetworkSnapshot& output) noexcept;

}  // namespace wo_infrastructure::builder::builder_core::registry
