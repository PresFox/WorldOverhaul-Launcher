#include "scene_heightmap.h"

#include <objbase.h>
#include <wincodec.h>
#include <wrl/client.h>
#include <array>
#include <cmath>
#include <filesystem>
#include <iostream>
#include <stdexcept>
#include <string>
#include <vector>

namespace {
using Microsoft::WRL::ComPtr;
using namespace native_viewer;

void require(bool condition, const char* message) {
    if (!condition) throw std::runtime_error(message);
}

void check(HRESULT hr, const char* operation) {
    if (FAILED(hr)) throw std::runtime_error(std::string(operation) + " failed");
}

struct ComScope {
    HRESULT result{CoInitializeEx(nullptr, COINIT_MULTITHREADED)};
    ~ComScope() { if (SUCCEEDED(result)) CoUninitialize(); }
    void verify() const {
        if (FAILED(result)) throw std::runtime_error("Could not initialize COM for the heightmap test");
    }
};

struct TempFiles {
    std::filesystem::path root;
    TempFiles() {
        GUID id{};
        check(CoCreateGuid(&id), "Create unique test folder ID");
        wchar_t text[39]{};
        if (!StringFromGUID2(id, text, 39)) throw std::runtime_error("Could not format test folder ID");
        root = std::filesystem::temp_directory_path() / (std::wstring(L"wo-scene-heightmap-") + text);
        std::filesystem::create_directories(root);
    }
    ~TempFiles() {
        std::error_code ec;
        std::filesystem::remove_all(root, ec);
    }
};

void write_png(IWICImagingFactory* factory, const std::filesystem::path& path,
               UINT width, UINT height, const WICPixelFormatGUID& format,
               UINT stride, const std::vector<BYTE>& pixels) {
    ComPtr<IWICStream> stream;
    check(factory->CreateStream(&stream), "Create image stream");
    check(stream->InitializeFromFilename(path.c_str(), GENERIC_WRITE), "Open image stream");
    ComPtr<IWICBitmapEncoder> encoder;
    check(factory->CreateEncoder(GUID_ContainerFormatPng, nullptr, &encoder), "Create PNG encoder");
    check(encoder->Initialize(stream.Get(), WICBitmapEncoderNoCache), "Initialize PNG encoder");
    ComPtr<IWICBitmapFrameEncode> frame;
    check(encoder->CreateNewFrame(&frame, nullptr), "Create PNG frame");
    check(frame->Initialize(nullptr), "Initialize PNG frame");
    check(frame->SetSize(width, height), "Set PNG image size");
    WICPixelFormatGUID output_format = format;
    check(frame->SetPixelFormat(&output_format), "Set PNG pixel format");
    require(IsEqualGUID(output_format, format), "PNG encoder changed the requested test pixel format");
    check(frame->WritePixels(height, stride, static_cast<UINT>(pixels.size()),
                             const_cast<BYTE*>(pixels.data())), "Write PNG pixels");
    check(frame->Commit(), "Commit PNG frame");
    check(encoder->Commit(), "Commit PNG encoder");
}

void grayscale8_test(IWICImagingFactory* factory, const std::filesystem::path& root) {
    const auto path = root / L"gray8.png";
    write_png(factory, path, 2, 2, GUID_WICPixelFormat8bppGray, 2,
              {0, 255, 128, 64});
    const auto map = SceneHeightmap::load(path, 2.f, -10.f, 10.f);
    require(map->width() == 2 && map->height() == 2, "8-bit dimensions were not retained");
    require(map->min_height() == -10.f && map->max_height() == 10.f, "height range accessors are wrong");
    require(std::abs(map->offset(-1.f, 1.f) - (-10.f)) < 1e-5f, "top-left pixel should map to negative X and positive Z");
    require(std::abs(map->offset(1.f, 1.f) - 10.f) < 1e-5f, "top-right pixel orientation is wrong");
    require(std::abs(map->offset(-1.f, -1.f) - (20.f * 128.f / 255.f - 10.f)) < 1e-4f,
            "bottom-left pixel orientation or 8-bit scaling is wrong");
    require(std::abs(map->offset(0.f, 0.f) - (20.f * (255.f + 128.f + 64.f) / (4.f * 255.f) - 10.f)) < 1e-4f,
            "bilinear center interpolation is wrong");
    require(std::abs(map->offset(-5.f, 5.f) - (-10.f)) < 1e-5f, "sampling beyond an edge should clamp");
}

void grayscale16_test(IWICImagingFactory* factory, const std::filesystem::path& root) {
    const auto path = root / L"gray16.png";
    const std::array<std::uint16_t, 4> values{0, 65535, 32768, 16384};
    std::vector<BYTE> pixels;
    for (auto value : values) {
        pixels.push_back(static_cast<BYTE>(value & 0xff));
        pixels.push_back(static_cast<BYTE>(value >> 8));
    }
    write_png(factory, path, 2, 2, GUID_WICPixelFormat16bppGray, 4, pixels);
    const auto map = SceneHeightmap::load(path, 2.f, 0.f, 100.f);
    require(std::abs(map->offset(1.f, 1.f) - 100.f) < 1e-5f, "16-bit maximum was not preserved");
    require(std::abs(map->offset(-1.f, -1.f) - (100.f * 32768.f / 65535.f)) < 1e-4f,
            "16-bit precision or image orientation is wrong");
}

void invalid_image_tests(IWICImagingFactory* factory, const std::filesystem::path& root) {
    const auto rgb = root / L"rgb.png";
    write_png(factory, rgb, 2, 2, GUID_WICPixelFormat24bppBGR, 6,
              {0,0,0, 255,255,255, 64,64,64, 128,128,128});
    bool rejected{};
    try { (void)SceneHeightmap::load(rgb, 2.f, 0.f, 1.f); }
    catch (const std::runtime_error& error) {
        rejected = std::string(error.what()).find("grayscale PNG") != std::string::npos;
    }
    require(rejected, "RGB image should be rejected with a grayscale-specific error");

    rejected = false;
    try { (void)SceneHeightmap::load(root / L"missing.png", 2.f, 0.f, 1.f); }
    catch (const std::runtime_error& error) {
        rejected = std::string(error.what()).find("missing.png") != std::string::npos;
    }
    require(rejected, "missing image should report its path");

    rejected = false;
    try { (void)SceneHeightmap::load(rgb, 0.f, 0.f, 1.f); }
    catch (const std::invalid_argument&) { rejected = true; }
    require(rejected, "invalid world size should be rejected");
}
}

int main() {
    try {
        ComScope com;
        com.verify();
        ComPtr<IWICImagingFactory> factory;
        check(CoCreateInstance(CLSID_WICImagingFactory, nullptr, CLSCTX_INPROC_SERVER,
                              IID_PPV_ARGS(&factory)), "Create WIC factory");
        TempFiles files;
        grayscale8_test(factory.Get(), files.root);
        grayscale16_test(factory.Get(), files.root);
        invalid_image_tests(factory.Get(), files.root);
        std::cout << "Scene heightmap tests passed\n";
        return 0;
    } catch (const std::exception& error) {
        std::cerr << error.what() << '\n';
        return 1;
    }
}
