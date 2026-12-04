#pragma once
#include <wincodec.h>
#include <wrl/client.h>
#include <cstdint>
#include <filesystem>

namespace native_viewer {
// The render thread has already initialized COM. Input pixels are top-down
// BGRX; the unused display alpha is omitted from the RGB PNG.
Microsoft::WRL::ComPtr<IWICImagingFactory> create_capture_imaging_factory();
Microsoft::WRL::ComPtr<IWICBitmap> bitmap_from_pixels(IWICImagingFactory* factory,
    std::uint32_t* pixels, unsigned width, unsigned height);
void save_capture_png(IWICImagingFactory* factory, IWICBitmap* bitmap, const std::filesystem::path& output);
}
