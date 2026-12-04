#include "router/navigation/navigation_reclamation.h"
#include <algorithm>
#include <stdexcept>

namespace wo_infrastructure::traffic {
namespace {
std::mutex serviceMutex;
std::shared_ptr<detail::NavigationReclaimer> service;
// Keep the service owner alive until its queue has drained at normal process
// teardown, too (standalone graph validation does not have a DLL lifecycle).
#if defined(WORLD_OVERHAUL_RECLAMATION_STANDALONE)
struct ServiceShutdown {~ServiceShutdown() {ShutdownNavigationReclamation();}} serviceShutdown;
#endif
}
namespace detail {
NavigationReclaimer::NavigationReclaimer() : thread_([this] {Run();}) {
    stats_.thread = thread_.get_id();
}
NavigationReclaimer::~NavigationReclaimer() {DrainAndStop();}
void NavigationReclaimer::Register() {
    std::lock_guard lock(mutex_);
    if (stopping_) throw std::logic_error("navigation reclamation is stopping");
    ++stats_.allocated;
    ++stats_.outstanding;
}
void NavigationReclaimer::Retire(RetiredNavigationObject* object) noexcept {
    {
        std::lock_guard lock(mutex_);
        if (last_) last_->next = object;
        else first_ = object;
        last_ = object;
        ++stats_.retired;
        ++stats_.queued;
        stats_.peakQueued=std::max(stats_.peakQueued,stats_.queued);
    }
    wake_.notify_one();
}
void NavigationReclaimer::Run() noexcept {
    std::unique_lock lock(mutex_);
    for (;;) {
        wake_.wait(lock, [this] {return first_ || (stopping_ && !stats_.outstanding);});
        if (!first_) break;
        const auto started=std::chrono::steady_clock::now();
        ReclamationBudget budget;
        // Share one budget across small objects, too. Otherwise a retired cache
        // with thousands of tiny chunks would pay thousands of timer sleeps.
        while(first_ && budget.Take()) {
            auto* object = first_;
            first_ = object->next;
            if (!first_) last_ = nullptr;
            object->next=nullptr;
            lock.unlock();
            // Child owners may enqueue more objects here. No queue mutex is
            // held, and an unfinished object goes to the back for fairness.
            const bool complete=object->reclaim(object,budget);
            lock.lock();
            if (complete) {
                ++stats_.destroyed;
                --stats_.outstanding;
                --stats_.queued;
            } else {
                if(last_)last_->next=object;else first_=object;
                last_=object;
            }
        }
        const auto elapsed=std::chrono::duration_cast<std::chrono::microseconds>(
            std::chrono::steady_clock::now()-started).count();
        ++stats_.slices;
        stats_.maxSliceMicroseconds=std::max(stats_.maxSliceMicroseconds,static_cast<std::uint64_t>(elapsed));
        stats_.maxSliceOperations=std::max(stats_.maxSliceOperations,static_cast<std::uint64_t>(budget.Operations()));
        if (!stopping_ && first_) {
            ++stats_.yields;
            // A timed gap creates breathing room even when the game and worker
            // are both runnable. New retirements do not cancel this gap.
            wake_.wait_for(lock,std::chrono::milliseconds(1),[this] {return stopping_;});
        }
    }
}
void NavigationReclaimer::DrainAndStop() noexcept {
    {std::lock_guard lock(mutex_); stopping_ = true;}
    wake_.notify_one();
    if (thread_.joinable()) thread_.join();
}
NavigationReclamationStats NavigationReclaimer::Stats() const {
    std::lock_guard lock(mutex_);
    return stats_;
}
std::shared_ptr<NavigationReclaimer> NavigationReclamationOwner() {
    std::lock_guard lock(serviceMutex);
    if (!service) service = std::make_shared<NavigationReclaimer>();
    return service;
}
}
NavigationReclamationStats NavigationReclamationStatistics() {
    std::shared_ptr<detail::NavigationReclaimer> owner;
    {std::lock_guard lock(serviceMutex); owner = service;}
    return owner ? owner->Stats() : NavigationReclamationStats{};
}
void ShutdownNavigationReclamation() noexcept {
    std::lock_guard lock(serviceMutex);
    if (service) service->DrainAndStop();
    service.reset();
}
}
