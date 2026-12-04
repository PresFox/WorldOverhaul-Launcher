#pragma once

#include <algorithm>
#include <initializer_list>
#include <memory>
#include <utility>
#include <vector>

namespace wo_infrastructure::builder::segment_ownership {

// Graph snapshots copy these small arrays many times. Reads never expose a
// mutable alias; each explicit edit detaches before touching shared storage.
// Independently owned copies may be read/edited on different threads. As with
// std::vector, concurrent mutation of the same value requires synchronization.
template<class T>
class SharedGraphVector final {
public:
    using value_type = T;
    using size_type = typename std::vector<T>::size_type;
    using const_iterator = typename std::vector<T>::const_iterator;
    using iterator = const_iterator;

    SharedGraphVector() noexcept = default;
    SharedGraphVector(const SharedGraphVector&) noexcept = default;
    SharedGraphVector(SharedGraphVector&&) noexcept = default;
    SharedGraphVector& operator=(const SharedGraphVector&) noexcept = default;
    SharedGraphVector& operator=(SharedGraphVector&&) noexcept = default;
    SharedGraphVector(std::initializer_list<T> values) { assign(values.begin(), values.end()); }
    SharedGraphVector(const std::vector<T>& values) { assign(values.begin(), values.end()); }
    SharedGraphVector(std::vector<T>&& values) {
        if (!values.empty()) storage_ = std::make_shared<std::vector<T>>(std::move(values));
    }
    SharedGraphVector& operator=(std::initializer_list<T> values) {
        assign(values.begin(), values.end()); return *this;
    }
    SharedGraphVector& operator=(const std::vector<T>& values) {
        assign(values.begin(), values.end()); return *this;
    }
    SharedGraphVector& operator=(std::vector<T>&& values) {
        SharedGraphVector next(std::move(values)); swap(next); return *this;
    }

    [[nodiscard]] const std::vector<T>& values() const noexcept {
        static const std::vector<T> empty;
        return storage_ ? *storage_ : empty;
    }
    // Existing vector readers and std::span's contiguous-range constructor
    // retain their read-only interfaces; neither conversion copies the array.
    operator const std::vector<T>&() const noexcept { return values(); }
    [[nodiscard]] bool empty() const noexcept { return !storage_ || storage_->empty(); }
    [[nodiscard]] size_type size() const noexcept { return storage_ ? storage_->size() : 0; }
    [[nodiscard]] const T* data() const noexcept { return values().data(); }
    [[nodiscard]] const T& operator[](size_type index) const noexcept { return values()[index]; }
    [[nodiscard]] const T& front() const noexcept { return values().front(); }
    [[nodiscard]] const T& back() const noexcept { return values().back(); }
    [[nodiscard]] const_iterator begin() const noexcept { return values().begin(); }
    [[nodiscard]] const_iterator end() const noexcept { return values().end(); }
    [[nodiscard]] const_iterator cbegin() const noexcept { return begin(); }
    [[nodiscard]] const_iterator cend() const noexcept { return end(); }

    void clear() noexcept { storage_.reset(); }
    void swap(SharedGraphVector& other) noexcept { storage_.swap(other.storage_); }
    template<class Iterator> void assign(Iterator first, Iterator last) {
        if (first == last) { clear(); return; }
        // Construct before replacement: the input range may refer to this value.
        auto next = std::make_shared<std::vector<T>>(first, last);
        storage_ = std::move(next);
    }
    void push_back(T value) { writable().push_back(std::move(value)); }
    void set(size_type index, T value) { writable()[index] = std::move(value); }
    void reverse() {
        if (size() < 2) return;
        auto& next = writable(); std::reverse(next.begin(), next.end());
    }
    template<class F> void transform(F&& f) {
        for (size_type i = 0; i < size(); ++i) set(i, f((*this)[i]));
    }

    friend bool operator==(const SharedGraphVector& a, const SharedGraphVector& b) {
        return a.storage_ == b.storage_ || a.values() == b.values();
    }
    friend bool operator==(const SharedGraphVector& a, const std::vector<T>& b) {
        return a.values() == b;
    }
    friend bool operator==(const std::vector<T>& a, const SharedGraphVector& b) {
        return a == b.values();
    }

private:
    std::vector<T>& writable() {
        if (!storage_) storage_ = std::make_shared<std::vector<T>>();
        else if (storage_.use_count() != 1) storage_ = std::make_shared<std::vector<T>>(*storage_);
        return *storage_;
    }
    std::shared_ptr<std::vector<T>> storage_;
};

} // namespace wo_infrastructure::builder::segment_ownership
