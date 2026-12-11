#pragma once
#include <cstddef>
#include <cstdint>
#include <memory>
#include <string>
#include <functional>

struct ID3D11Resource;

namespace native_viewer {
// Render-thread readback of the active C3D target. Keep a mapping within the
// reader's lifetime, and release it before mapping the next frame.
class FrameReadback {
public:
    FrameReadback(unsigned width, unsigned height, ID3D11Resource* device_resource);
    // Read the entire bound color target at its actual native dimensions.
    explicit FrameReadback(ID3D11Resource* device_resource);
    unsigned width() const noexcept;
    unsigned height() const noexcept;
    ~FrameReadback();
    class Mapping {
    public:
        Mapping(const Mapping&) = delete;
        Mapping& operator=(const Mapping&) = delete;
        ~Mapping();
        void copy_bgra(std::uint32_t* destination, std::size_t stride_pixels) const noexcept;
    private:
        friend class FrameReadback;
        explicit Mapping(FrameReadback& owner) : owner_(owner) {}
        FrameReadback& owner_;
    };
    [[nodiscard]] Mapping map(bool center_crop = false);
private:
    struct Impl;
    std::unique_ptr<Impl> impl_;
};

// One slot shared with the editor. Commands and D3D work execute on the render thread.
class FrameStream {
public:
    FrameStream(const std::string& name, unsigned width, unsigned height, ID3D11Resource* device_resource,
                std::int64_t initial_sequence = 0);
    ~FrameStream();
    FrameStream(const FrameStream&) = delete;
    FrameStream& operator=(const FrameStream&) = delete;
    std::int64_t publish(std::int64_t request_id, bool center_crop = false);
    std::int64_t publish_model_plan(std::int64_t request_id,const std::function<void(std::uint32_t)>& render_plate,
                                    bool flip_vertical = true);
    std::int64_t sequence() const noexcept;
private:
    std::int64_t write_pixels(std::int64_t request_id,const std::function<void(std::uint32_t*)>& fill);
    struct Impl;
    std::unique_ptr<Impl> impl_;
};
}
