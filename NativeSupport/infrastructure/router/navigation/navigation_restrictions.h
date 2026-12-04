#pragma once
#include "router/navigation/electric_supply.h"

#include <cstdint>
#include <functional>
#include <algorithm>
#include <memory>
#include <mutex>
#include <unordered_map>
#include <utility>

namespace wo_infrastructure::traffic {
// Movement ordinals restart at one in each junction. The pair is the identity;
// the hash only selects a bucket and must never become a replacement identity.
struct MovementRestrictionKey {
    std::uint64_t junction{}, movement{};
    bool operator==(const MovementRestrictionKey&) const = default;
};
struct MovementRestrictionHash {
    std::size_t operator()(MovementRestrictionKey key) const noexcept {
        const auto first=std::hash<std::uint64_t>{}(key.junction);
        const auto second=std::hash<std::uint64_t>{}(key.movement);
        return first^(second+0x9e3779b97f4a7c15ULL+(first<<6)+(first>>2));
    }
};
// Shared by every navigation reader in one world. Entries remain effective for
// old readers even after a newer navigation has been published.
class NavigationRestrictions {
public:
    using MovementMap=std::unordered_map<MovementRestrictionKey,std::uint64_t,MovementRestrictionHash>;
    struct SnapshotState {
        bool closed{};
        std::uint64_t minimumRevision{};
        std::unordered_map<std::uint64_t,std::uint64_t> lanes;
        MovementMap movements;
        std::unordered_map<std::uint64_t,std::uint64_t> entrances;
    };
    // Background-build receipt: one lock, no per-arc admission-lock traffic.
    // Later closures remain authoritative through the shared live gate.
    [[nodiscard]] SnapshotState Snapshot() const {
        std::lock_guard lock(mutex_);
        return {closed_,minimumRevision_,lanes_,movements_,entrances_};
    }
    void BlockLane(std::uint64_t id, std::uint64_t revision) {
        if (!id) return;
        std::lock_guard lock(mutex_); auto& blocked = lanes_[id]; blocked = std::max(blocked, revision);
    }
    void BlockMovement(MovementRestrictionKey key, std::uint64_t revision) {
        if (!key.junction || !key.movement) return;
        std::lock_guard lock(mutex_); auto& blocked = movements_[key]; blocked = std::max(blocked, revision);
    }
    void BlockEntrance(std::uint64_t endpoint, std::uint64_t revision) {
        if (!endpoint) return;
        std::lock_guard lock(mutex_); auto& blocked = entrances_[endpoint]; blocked = std::max(blocked, revision);
    }
    bool Allows(std::uint64_t revision, std::uint64_t lane,
                std::uint64_t target, MovementRestrictionKey movement, std::uint64_t entrance = 0) const {
        std::lock_guard lock(mutex_);
        const auto blocked = [revision](const auto& entries, auto id) {
            const auto i = entries.find(id);
            return i != entries.end() && i->second > revision;
        };
        return !closed_ && revision >= minimumRevision_ && !blocked(lanes_, lane) && !blocked(lanes_, target) &&
               !blocked(movements_, movement) && !blocked(entrances_, entrance);
    }
    void Prune(std::uint64_t oldestReader) {
        std::lock_guard lock(mutex_);
        std::erase_if(lanes_, [=](const auto& e) {return e.second <= oldestReader;});
        std::erase_if(movements_, [=](const auto& e) {return e.second <= oldestReader;});
        std::erase_if(entrances_, [=](const auto& e) {return e.second <= oldestReader;});
    }
    void Close() {std::lock_guard lock(mutex_); closed_ = true;}
    // Allocation failure while recording detailed restrictions must fail closed
    // for old readers, without preventing recovery by the requested snapshot.
    void BlockBefore(std::uint64_t revision) {
        std::lock_guard lock(mutex_); minimumRevision_ = std::max(minimumRevision_, revision);
    }
    // Live electric supply for electric travellers. Not revisioned and not part
    // of Snapshot(): a newer sample applies to every reader at once.
    void SetElectricSupply(std::shared_ptr<const ElectricSupplySnapshot> supply) {
        std::lock_guard lock(supplyMutex_); supply_ = std::move(supply);
    }
    [[nodiscard]] bool Energized(std::uint64_t segment) const {
        if (!segment) return true;
        std::lock_guard lock(supplyMutex_);
        return !supply_ || !supply_->unpoweredSegments.contains(segment);
    }
private:
    mutable std::mutex mutex_;
    bool closed_{};
    std::uint64_t minimumRevision_{};
    std::unordered_map<std::uint64_t, std::uint64_t> lanes_, entrances_;
    MovementMap movements_;
    mutable std::mutex supplyMutex_;
    std::shared_ptr<const ElectricSupplySnapshot> supply_;
};
}
