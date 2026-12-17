#include "scene_heightmap.h"

#include <objbase.h>
#include <wincodec.h>
#include <wrl/client.h>
#include <algorithm>
#include <cmath>
#include <limits>
#include <sstream>
#include <stdexcept>
#include <string>
#include <vector>

namespace native_viewer {
namespace {
using Microsoft::WRL::ComPtr;

std::string path_text(const std::filesystem::path& path) {
    const auto value=path.u8string();
    return {value.begin(),value.end()};
}

void check_wic(HRESULT result, const char* operation, const std::filesystem::path& path) {
    if (SUCCEEDED(result)) return;
    std::ostringstream message;
    message << operation << " for heightmap '" << path_text(path) << "' failed (HRESULT 0x"
            << std::hex << static_cast<unsigned long>(result) << ").";
    throw std::runtime_error(message.str());
}

constexpr std::uint32_t image_size_limit = 4096;

class ComInitialization final {
public:
    ComInitialization() {
        const HRESULT result = CoInitializeEx(nullptr, COINIT_MULTITHREADED);
        if (result == RPC_E_CHANGED_MODE) return;
        if (FAILED(result)) throw std::runtime_error("Initializing COM for heightmap decoding failed.");
        initialized_ = true;
    }
    ~ComInitialization() { if (initialized_) CoUninitialize(); }
    ComInitialization(const ComInitialization&) = delete;
    ComInitialization& operator=(const ComInitialization&) = delete;
private:
    bool initialized_{};
};
}

SceneHeightmap::SceneHeightmap(std::uint32_t width, std::uint32_t height, float size,
                               float min_height, float max_height, std::uint32_t sample_max,
                               std::vector<std::uint16_t> samples)
    : width_(width), height_(height), size_(size), min_height_(min_height), max_height_(max_height),
      sample_max_(sample_max), samples_(std::move(samples)) {}

std::shared_ptr<const SceneHeightmap> SceneHeightmap::load(
    const std::filesystem::path& path, float size, float min_height, float max_height) {
    if (!std::isfinite(size) || size <= 0.f)
        throw std::invalid_argument("Heightmap world size must be a finite positive number.");
    if (!std::isfinite(min_height) || !std::isfinite(max_height) || min_height >= max_height)
        throw std::invalid_argument("Heightmap maximum must exceed minimum and both must be finite.");
    if (path.empty()) throw std::invalid_argument("Heightmap image path is empty.");

    ComInitialization com;
    ComPtr<IWICImagingFactory> factory;
    check_wic(CoCreateInstance(CLSID_WICImagingFactory, nullptr, CLSCTX_INPROC_SERVER,
                               IID_PPV_ARGS(&factory)), "Creating the WIC image reader", path);
    ComPtr<IWICBitmapDecoder> decoder;
    check_wic(factory->CreateDecoderFromFilename(path.c_str(), nullptr, GENERIC_READ,
        WICDecodeMetadataCacheOnDemand, &decoder), "Opening the heightmap image", path);
    GUID container{};
    check_wic(decoder->GetContainerFormat(&container), "Reading the heightmap container format", path);
    if (!IsEqualGUID(container, GUID_ContainerFormatPng))
        throw std::runtime_error("Heightmap '" + path_text(path) + "' must be a PNG image.");
    ComPtr<IWICBitmapFrameDecode> frame;
    check_wic(decoder->GetFrame(0, &frame), "Reading the heightmap image frame", path);

    UINT width{}, height{};
    check_wic(frame->GetSize(&width, &height), "Reading heightmap dimensions", path);
    if (width < 2 || height < 2 || width > image_size_limit || height > image_size_limit)
        throw std::runtime_error("Heightmap '" + path_text(path) +
            "' must be between 2 and 4096 pixels wide and high.");

    WICPixelFormatGUID format{};
    check_wic(frame->GetPixelFormat(&format), "Reading the heightmap pixel format", path);
    const bool eight_bit = IsEqualGUID(format, GUID_WICPixelFormat8bppGray) != FALSE;
    const bool sixteen_bit = IsEqualGUID(format, GUID_WICPixelFormat16bppGray) != FALSE;
    if (!eight_bit && !sixteen_bit)
        throw std::runtime_error("Heightmap '" + path_text(path) +
            "' must be a non-indexed, single-channel 8-bit or 16-bit grayscale PNG.");

    const std::uint64_t bytes_per_pixel = sixteen_bit ? 2u : 1u;
    const std::uint64_t stride64 = static_cast<std::uint64_t>(width) * bytes_per_pixel;
    const std::uint64_t byte_count64 = stride64 * height;
    if (byte_count64 > std::numeric_limits<UINT>::max())
        throw std::runtime_error("Heightmap '" + path_text(path) + "' is too large to decode.");
    std::vector<BYTE> bytes(static_cast<std::size_t>(byte_count64));
    check_wic(frame->CopyPixels(nullptr, static_cast<UINT>(stride64), static_cast<UINT>(byte_count64), bytes.data()),
              "Decoding heightmap grayscale samples", path);

    std::vector<std::uint16_t> samples(static_cast<std::size_t>(width) * height);
    if (eight_bit) {
        for (std::size_t i = 0; i < samples.size(); ++i) samples[i] = bytes[i];
    } else {
        for (std::size_t i = 0; i < samples.size(); ++i)
            samples[i] = static_cast<std::uint16_t>(bytes[i * 2] | (static_cast<std::uint16_t>(bytes[i * 2 + 1]) << 8));
    }
    return std::shared_ptr<const SceneHeightmap>(new SceneHeightmap(width, height, size,
        min_height, max_height, sixteen_bit ? 65535u : 255u, std::move(samples)));
}

float SceneHeightmap::offset(float x, float z) const noexcept {
    if (!std::isfinite(x) || !std::isfinite(z)) return min_height_;
    const float half_size = size_ * .5f;
    const float pixel_x = std::clamp((x + half_size) * (static_cast<float>(width_ - 1) / size_),
                                     0.f, static_cast<float>(width_ - 1));
    const float pixel_y = std::clamp((half_size - z) * (static_cast<float>(height_ - 1) / size_),
                                     0.f, static_cast<float>(height_ - 1));
    const auto x0 = static_cast<std::uint32_t>(pixel_x);
    const auto y0 = static_cast<std::uint32_t>(pixel_y);
    const auto x1 = std::min(x0 + 1, width_ - 1);
    const auto y1 = std::min(y0 + 1, height_ - 1);
    const float tx = pixel_x - static_cast<float>(x0);
    const float ty = pixel_y - static_cast<float>(y0);
    const auto sample = [this](std::uint32_t sx, std::uint32_t sy) {
        const float normalized = static_cast<float>(samples_[static_cast<std::size_t>(sy) * width_ + sx]) /
                                 static_cast<float>(sample_max_);
        return std::lerp(min_height_, max_height_, normalized);
    };
    const float top = std::lerp(sample(x0, y0), sample(x1, y0), tx);
    const float bottom = std::lerp(sample(x0, y1), sample(x1, y1), tx);
    return std::lerp(top, bottom, ty);
}

} // namespace native_viewer
