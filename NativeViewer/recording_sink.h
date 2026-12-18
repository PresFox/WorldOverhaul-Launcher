#pragma once

#include <cstdint>
#include <filesystem>
#include <memory>
#include <span>

namespace native_viewer {

// Use on one thread. Each frame has top-down BGRA pixels and 1,600 stereo
// PCM16 sample pairs. Only finish() publishes the MP4 at the requested path.
class RecordingSink {
public:
    RecordingSink(const std::filesystem::path& output, unsigned width, unsigned height);
    ~RecordingSink();
    RecordingSink(const RecordingSink&) = delete;
    RecordingSink& operator=(const RecordingSink&) = delete;

    void append(std::span<const std::uint32_t> bgra, std::span<const char> pcm);
    void finish();

private:
    struct Impl;
    std::unique_ptr<Impl> impl_;
};

}
