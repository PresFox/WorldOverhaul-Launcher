// A few threads that share one loop. Run hands out the numbers 0 to count - 1 and returns when all are done; the caller works too.
#pragma once

#include <windows.h>

#include <atomic>
#include <cstdint>
#include <functional>
#include <thread>
#include <vector>

namespace world_overhaul::water {

class Helpers {
public:
    explicit Helpers(const int count) {
        for (int i = 0; i < count; ++i) threads_.emplace_back([this] { Loop(); });
    }
    ~Helpers() {
        ending_ = true;
        round_.fetch_add(1);
        round_.notify_all();
        for (std::thread& thread : threads_) thread.join();
    }
    Helpers(const Helpers&) = delete;
    Helpers& operator=(const Helpers&) = delete;

    void Run(const int count, const std::function<void(int)>& work) {
        if (threads_.empty() || count < 4 * Portion) {
            for (int i = 0; i < count; ++i) work(i);
            return;
        }
        work_ = &work;
        count_ = count;
        next_ = 0;
        busy_ = static_cast<int>(threads_.size());
        round_.fetch_add(1);
        round_.notify_all();
        Share();
        for (int left = busy_.load(); left != 0; left = busy_.load()) busy_.wait(left);
    }

private:
    static constexpr int Portion = 16;
    void Share() {
        for (int first = next_.fetch_add(Portion); first < count_; first = next_.fetch_add(Portion))
            for (int i = first; i < first + Portion && i < count_; ++i) (*work_)(i);
    }
    void Loop() {
        SetThreadPriority(GetCurrentThread(), THREAD_PRIORITY_BELOW_NORMAL);   // the game goes first
        for (std::uint32_t seen = 0;;) {
            round_.wait(seen);
            seen = round_.load();
            if (ending_) return;
            Share();
            if (busy_.fetch_sub(1) == 1) busy_.notify_all();
        }
    }

    std::vector<std::thread> threads_;
    std::atomic<std::uint32_t> round_{0};
    std::atomic<int> next_{0};
    std::atomic<int> busy_{0};
    std::atomic<bool> ending_{false};
    const std::function<void(int)>* work_ = nullptr;
    int count_ = 0;
};

}  // namespace world_overhaul::water
