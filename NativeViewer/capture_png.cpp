#include "capture_png.h"
#include <objbase.h>
#include <shlwapi.h>
#include <limits>
#include <stdexcept>
#include <system_error>

namespace native_viewer {
namespace {
using Microsoft::WRL::ComPtr;

void check_hr(HRESULT result, const char* operation) {
    if (FAILED(result)) throw std::system_error(static_cast<int>(result), std::system_category(), operation);
}

struct PendingFile {
    std::filesystem::path path;
    bool owned{};
    ~PendingFile() { if (owned) DeleteFileW(path.c_str()); }
};
}

ComPtr<IWICImagingFactory> create_capture_imaging_factory() {
    ComPtr<IWICImagingFactory> factory;
    check_hr(CoCreateInstance(CLSID_WICImagingFactory, nullptr, CLSCTX_INPROC_SERVER,
                              IID_PPV_ARGS(&factory)), "Create the capture imaging factory");
    return factory;
}

ComPtr<IWICBitmap> bitmap_from_pixels(IWICImagingFactory* factory, std::uint32_t* pixels,
                                     unsigned width, unsigned height) {
    if (!width || !height || std::uint64_t(width) * height > std::numeric_limits<UINT>::max() / 4)
        throw std::invalid_argument("Invalid capture image dimensions");
    const UINT stride = width * 4;
    ComPtr<IWICBitmap> bitmap;
    check_hr(factory->CreateBitmapFromMemory(width, height, GUID_WICPixelFormat32bppBGR, stride,
                                            stride * height, reinterpret_cast<BYTE*>(pixels), &bitmap), "Read image pixels");
    return bitmap;
}

void save_capture_png(IWICImagingFactory* factory, IWICBitmap* bitmap, const std::filesystem::path& output) {
    if (_wcsicmp(output.extension().c_str(), L".png") != 0)
        throw std::invalid_argument("Capture output requires a .png extension");

    GUID guid{};
    check_hr(CoCreateGuid(&guid), "Create a private image filename");
    wchar_t identifier[39]{};
    StringFromGUID2(guid, identifier, 39);
    PendingFile pending{output.parent_path() / (std::wstring(identifier) + L".tmp")};
    {
        ComPtr<IStream> stream;
        check_hr(SHCreateStreamOnFileEx(pending.path.c_str(), STGM_WRITE | STGM_SHARE_EXCLUSIVE | STGM_FAILIFTHERE,
                                       FILE_ATTRIBUTE_NORMAL, TRUE, nullptr, &stream), "Create private image output");
        pending.owned = true;
        ComPtr<IWICBitmapSource> source;
        check_hr(WICConvertBitmapSource(GUID_WICPixelFormat24bppBGR, bitmap, &source), "Convert image pixels");
        ComPtr<IWICBitmapEncoder> encoder;
        check_hr(factory->CreateEncoder(GUID_ContainerFormatPng, nullptr, &encoder), "Create PNG encoder");
        check_hr(encoder->Initialize(stream.Get(), WICBitmapEncoderNoCache), "Open PNG output");
        ComPtr<IWICBitmapFrameEncode> frame;
        check_hr(encoder->CreateNewFrame(&frame, nullptr), "Create PNG frame");
        check_hr(frame->Initialize(nullptr), "Initialize PNG frame");
        UINT width{}, height{};
        check_hr(bitmap->GetSize(&width, &height), "Read image dimensions");
        check_hr(frame->SetSize(width, height), "Set PNG dimensions");
        WICPixelFormatGUID format = GUID_WICPixelFormat24bppBGR;
        check_hr(frame->SetPixelFormat(&format), "Set PNG pixel format");
        if (!IsEqualGUID(format, GUID_WICPixelFormat24bppBGR))
            throw std::runtime_error("The PNG encoder cannot preserve 24-bit RGB pixels");
        check_hr(frame->WriteSource(source.Get(), nullptr), "Encode PNG pixels");
        check_hr(frame->Commit(), "Finish PNG frame");
        check_hr(encoder->Commit(), "Finish PNG output");
        check_hr(stream->Commit(STGC_DEFAULT), "Flush PNG output");
    }
    // Publish atomically without replacing a file created by another writer.
    if (!MoveFileExW(pending.path.c_str(), output.c_str(), MOVEFILE_WRITE_THROUGH))
        throw std::system_error(GetLastError(), std::system_category(), "Publish PNG output");
    pending.owned = false;
}
}
