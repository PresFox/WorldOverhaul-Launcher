#include "builder/network/managed_segment_tail.h"

#include <atomic>

namespace wo_infrastructure::builder::segment_ownership {

struct ManagedSegmentContentSlot::State final {
    std::atomic<ManagedSegmentContentPtr> active;
};

ManagedSegmentContentSlot::ManagedSegmentContentSlot() noexcept = default;

ManagedNativeResource::ManagedNativeResource(void* const resource,
    void* const context, const ReleaseFn release) noexcept
    : resource_(resource), context_(context), release_(release) {
}

ManagedNativeResource::~ManagedNativeResource() noexcept {
    Reset();
}

ManagedNativeResource::ManagedNativeResource(
    ManagedNativeResource&& other) noexcept
    : resource_(other.resource_), context_(other.context_),
      release_(other.release_) {
    other.resource_ = nullptr;
    other.context_ = nullptr;
    other.release_ = nullptr;
}

ManagedNativeResource& ManagedNativeResource::operator=(
    ManagedNativeResource&& other) noexcept {
    if (this == &other) return *this;
    Reset();
    resource_ = other.resource_;
    context_ = other.context_;
    release_ = other.release_;
    other.resource_ = nullptr;
    other.context_ = nullptr;
    other.release_ = nullptr;
    return *this;
}

void* ManagedNativeResource::Get() const noexcept {
    return resource_;
}

ManagedNativeResource::operator bool() const noexcept {
    return resource_ != nullptr;
}

void* ManagedNativeResource::Release() noexcept {
    void* const resource = resource_;
    resource_ = nullptr;
    context_ = nullptr;
    release_ = nullptr;
    return resource;
}

void ManagedNativeResource::Reset(void* const resource, void* const context,
    const ReleaseFn release) noexcept {
    if (resource_ && release_) release_(context_, resource_);
    resource_ = resource;
    context_ = context;
    release_ = release;
}

ManagedSegmentContentSlot::~ManagedSegmentContentSlot() noexcept = default;

bool ManagedSegmentContentSlot::Initialize() noexcept {
    if (state_) return true;
    try {
        state_ = std::make_unique<State>();
        return true;
    } catch (...) {
        return false;
    }
}

ManagedSegmentContentPtr ManagedSegmentContentSlot::Snapshot() const noexcept {
    if (!state_) return {};
    return state_->active.load(std::memory_order_acquire);
}

bool ManagedSegmentContentSlot::Publish(
    ManagedSegmentContentPtr content) noexcept {
    if (!state_) return false;
    state_->active.store(std::move(content), std::memory_order_release);
    return true;
}

void ManagedSegmentContentSlot::Clear() noexcept {
    if (state_) state_->active.store({}, std::memory_order_release);
}

}  // namespace wo_infrastructure::builder::segment_ownership
