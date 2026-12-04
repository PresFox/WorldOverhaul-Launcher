#pragma once
#include <chrono>
#include <cstddef>
#include <condition_variable>
#include <cstdint>
#include <memory>
#include <mutex>
#include <thread>
#include <utility>

namespace wo_infrastructure::traffic {
struct NavigationReclamationStats {
    std::uint64_t allocated{}, retired{}, destroyed{}, outstanding{};
    std::uint64_t slices{}, yields{}, queued{}, peakQueued{};
    std::uint64_t maxSliceMicroseconds{}, maxSliceOperations{};
    std::thread::id thread;
};
namespace detail {
struct ReclamationCursor {std::uint32_t stage{};};
// Soft time limit: an individual allocator call cannot be interrupted. The
// operation cap also bounds work when the clock has not reached the deadline.
struct ReclamationBudget {
    explicit ReclamationBudget(std::size_t maximumOperations = 512,
        std::chrono::microseconds duration = std::chrono::milliseconds(1)) noexcept
        : maximum_(maximumOperations), deadline_(std::chrono::steady_clock::now()+duration) {}
    bool Take() noexcept {
        if (operations_ >= maximum_) return false;
        if ((operations_ & 15u) == 0 && std::chrono::steady_clock::now() >= deadline_) return false;
        ++operations_;return true;
    }
    std::size_t Operations() const noexcept {return operations_;}
private:
    std::size_t maximum_{}, operations_{};
    std::chrono::steady_clock::time_point deadline_;
};
struct RetiredNavigationObject {
    RetiredNavigationObject* next{};
    bool (*reclaim)(RetiredNavigationObject*, ReclamationBudget&) noexcept{};
};
class NavigationReclaimer {
public:
    NavigationReclaimer();
    ~NavigationReclaimer();
    void Register();
    void Retire(RetiredNavigationObject* object) noexcept;
    void DrainAndStop() noexcept;
    NavigationReclamationStats Stats() const;
private:
    void Run() noexcept;
    mutable std::mutex mutex_;
    std::condition_variable wake_;
    RetiredNavigationObject* first_{};
    RetiredNavigationObject* last_{};
    bool stopping_{};
    NavigationReclamationStats stats_;
    std::thread thread_;
};
std::shared_ptr<NavigationReclaimer> NavigationReclamationOwner();
template<class T>
bool ReclaimNavigationObject(T&,ReclamationCursor&,ReclamationBudget&) noexcept {return true;}
}
}

#include "router/navigation/navigation_reclamation_steps.h"

namespace wo_infrastructure::traffic {

// The retirement link is allocated with the object, before it can escape the
// builder. Last-reference release cannot allocate or fall back to deleting a
// graph on its caller. The queue outlives workers and retained old-world readers.
template<class T, class... Args>
std::shared_ptr<T> MakeNavigationOwnedWithCleanup(
    bool (*cleanup)(T&,detail::ReclamationCursor&,detail::ReclamationBudget&) noexcept,
    Args&&... args) {
    struct Object final : detail::RetiredNavigationObject {
        explicit Object(decltype(cleanup) step, Args&&... values)
            : cleanup(step), value(std::forward<Args>(values)...) {
            reclaim = [](detail::RetiredNavigationObject* base, detail::ReclamationBudget& budget) noexcept {
                auto* object=static_cast<Object*>(base);
                if (!object->cleanup(object->value,object->cursor,budget)) return false;
                delete object;
                return true;
            };
        }
        decltype(cleanup) cleanup;
        detail::ReclamationCursor cursor;
        T value;
    };
    auto owner = detail::NavigationReclamationOwner();
    auto object = std::make_unique<Object>(cleanup,std::forward<Args>(args)...);
    owner->Register();
    auto* retained = object.release();
    // shared_ptr invokes this same deleter if control-block allocation fails.
    return std::shared_ptr<T>(&retained->value,
        [owner = std::move(owner), retained](T*) noexcept {owner->Retire(retained);});
}

template<class T, class... Args>
std::shared_ptr<T> MakeNavigationOwned(Args&&... args) {
    return MakeNavigationOwnedWithCleanup<T>(
        [](T& object,detail::ReclamationCursor& cursor,detail::ReclamationBudget& budget) noexcept {
            return detail::ReclaimNavigationObject(object,cursor,budget);
        },std::forward<Args>(args)...);
}

NavigationReclamationStats NavigationReclamationStatistics();
// Lifecycle only, never DllMain or a world-reset/frame callback. First stop all
// builders and release every component graph/navigation owner. Then drain and
// join before DLL unload. This also covers objects retired while draining.
void ShutdownNavigationReclamation() noexcept;
}
