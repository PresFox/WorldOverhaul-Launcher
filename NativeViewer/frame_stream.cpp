#include "frame_stream.h"
#include "light_plan_matte.h"
#include <windows.h>
#include <d3d11.h>
#include <wrl/client.h>
#include <algorithm>
#include <cstddef>
#include <stdexcept>
#include <string_view>
#include <system_error>
#include <vector>

namespace native_viewer {
namespace {
using Microsoft::WRL::ComPtr;
struct alignas(64) FrameHeader {
    LONG64 sequence;
    unsigned width, height, stride, reserved;
    std::int64_t request_id;
};
static_assert(sizeof(FrameHeader) == 64 && offsetof(FrameHeader, request_id) == 24);

bool valid_mapping_name(std::string_view name) {
    constexpr std::string_view prefix = "Local\\WO-Building-";
    if (!name.starts_with(prefix)) return false;
    auto id = name.substr(prefix.size());
    return id.size() == 32 && std::all_of(id.begin(), id.end(), [](char c) {
        return (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
    });
}

void check_hr(HRESULT result, const char* operation) {
    if (FAILED(result)) throw std::system_error(static_cast<int>(result), std::system_category(), operation);
}

ComPtr<ID3D11Texture2D> bound_color_texture(ID3D11DeviceContext* context) {
    ComPtr<ID3D11RenderTargetView> target;
    context->OMGetRenderTargets(1, &target, nullptr);
    if (!target) throw std::runtime_error("C3D has no active color render target");
    ComPtr<ID3D11Resource> resource;
    target->GetResource(&resource);
    ComPtr<ID3D11Texture2D> texture;
    check_hr(resource.As(&texture), "Get C3D color texture");
    return texture;
}
}

struct FrameReadback::Impl {
    explicit Impl(ID3D11Resource* resource) {
        if (!resource) throw std::runtime_error("C3D has no D3D11 texture resource");
        resource->GetDevice(&device);
        device->GetImmediateContext(&context);
    }
    unsigned width{}, height{};
    ComPtr<ID3D11Device> device;
    ComPtr<ID3D11DeviceContext> context;
    ComPtr<ID3D11Texture2D> staging;
    D3D11_MAPPED_SUBRESOURCE mapped{};
    DXGI_FORMAT staging_format{DXGI_FORMAT_UNKNOWN};
    bool rgba{};
};

FrameReadback::FrameReadback(unsigned width, unsigned height, ID3D11Resource* resource)
    : impl_(std::make_unique<Impl>(resource)) {
    if (!width || width > 8192 || !height || height > 8192) throw std::invalid_argument("Invalid frame dimensions");
    impl_->width = width;
    impl_->height = height;
}
FrameReadback::FrameReadback(ID3D11Resource* resource) : impl_(std::make_unique<Impl>(resource)) {
    D3D11_TEXTURE2D_DESC desc{};
    bound_color_texture(impl_->context.Get())->GetDesc(&desc);
    impl_->width = desc.Width;
    impl_->height = desc.Height;
}
FrameReadback::~FrameReadback() = default;
unsigned FrameReadback::width() const noexcept { return impl_->width; }
unsigned FrameReadback::height() const noexcept { return impl_->height; }

struct FrameStream::Impl {
    Impl(unsigned width, unsigned height, ID3D11Resource* resource)
        : width(width), height(height), readback(width, height, resource) {}
    HANDLE mapping{};
    FrameHeader* header{};
    unsigned width{}, height{};
    LONG64 sequence{};
    FrameReadback readback;
    ~Impl() {
        if (header) UnmapViewOfFile(header);
        if (mapping) CloseHandle(mapping);
    }
};

FrameStream::FrameStream(const std::string& name, unsigned width, unsigned height, ID3D11Resource* resource,
                         std::int64_t initial_sequence)
    : impl_() {
    if (!valid_mapping_name(name)) throw std::invalid_argument("Invalid editor frame mapping name");
    impl_ = std::make_unique<Impl>(width, height, resource);
    auto& s = *impl_;
    s.mapping = OpenFileMappingA(FILE_MAP_WRITE, FALSE, name.c_str());
    if (!s.mapping) throw std::system_error(GetLastError(), std::system_category(), "Open editor frame mapping");
    const size_t size = sizeof(FrameHeader) + size_t(width) * height * 4;
    s.header = static_cast<FrameHeader*>(MapViewOfFile(s.mapping, FILE_MAP_WRITE, 0, 0, size));
    if (!s.header) throw std::system_error(GetLastError(), std::system_category(), "Map editor frame pixels");
    s.sequence = initial_sequence;
    InterlockedExchange64(&s.header->sequence, s.sequence);
}
FrameStream::~FrameStream() = default;
std::int64_t FrameStream::sequence() const noexcept { return impl_->sequence; }

FrameReadback::Mapping FrameReadback::map(bool center_crop) {
    auto& s = *impl_;
    if (s.mapped.pData) throw std::logic_error("The previous C3D frame is still mapped");
    // C3D finishes its scene on the default target. Obtain the actual bound texture
    // through COM, using the device of an existing C3D-owned resource.
    auto texture = bound_color_texture(s.context.Get());
    D3D11_TEXTURE2D_DESC desc{};
    texture->GetDesc(&desc);
    if (desc.Width < s.width || desc.Height < s.height || desc.SampleDesc.Count != 1 ||
        (!center_crop && (desc.Width != s.width || desc.Height != s.height)))
        throw std::runtime_error("C3D color target does not match the requested frame dimensions");
    const UINT left = (desc.Width - s.width) / 2, top = (desc.Height - s.height) / 2;
    s.rgba = desc.Format == DXGI_FORMAT_R8G8B8A8_UNORM || desc.Format == DXGI_FORMAT_R8G8B8A8_UNORM_SRGB;
    const bool bgra = desc.Format == DXGI_FORMAT_B8G8R8A8_UNORM || desc.Format == DXGI_FORMAT_B8G8R8A8_UNORM_SRGB;
    if (!s.rgba && !bgra) throw std::runtime_error("Unsupported C3D color format " + std::to_string(desc.Format));
    if (!s.staging || s.staging_format != desc.Format) {
        desc.Width = s.width;
        desc.Height = s.height;
        desc.MipLevels = desc.ArraySize = 1;
        desc.Usage = D3D11_USAGE_STAGING;
        desc.CPUAccessFlags = D3D11_CPU_ACCESS_READ;
        desc.MiscFlags = desc.BindFlags = 0;
        check_hr(s.device->CreateTexture2D(&desc, nullptr, s.staging.ReleaseAndGetAddressOf()), "Create C3D frame readback texture");
        s.staging_format = desc.Format;
    }
    D3D11_BOX box{left,top,0,left+s.width,top+s.height,1};
    s.context->CopySubresourceRegion(s.staging.Get(),0,0,0,0,texture.Get(),0,&box);
    check_hr(s.context->Map(s.staging.Get(), 0, D3D11_MAP_READ, 0, &s.mapped), "Read C3D frame");
    return Mapping(*this);
}

FrameReadback::Mapping::~Mapping() {
    auto& s = *owner_.impl_;
    s.context->Unmap(s.staging.Get(), 0);
    s.mapped = {};
}

void FrameReadback::Mapping::copy_bgra(std::uint32_t* pixels, std::size_t stride_pixels) const noexcept {
    const auto& s = *owner_.impl_;
    for (unsigned y = 0; y < s.height; ++y) {
        const auto* row = reinterpret_cast<const std::uint32_t*>(static_cast<const std::byte*>(s.mapped.pData) + size_t(y) * s.mapped.RowPitch);
        auto* destination = pixels + y * stride_pixels;
        for (unsigned x = 0; x < s.width; ++x) {
            const auto p = row[x];
            destination[x] = s.rgba ? (0xff000000u | ((p & 0xffu) << 16) | (p & 0xff00u) | ((p >> 16) & 0xffu))
                                    : (p | 0xff000000u);
        }
    }
}

std::int64_t FrameStream::publish(std::int64_t request_id, bool center_crop) {
    const auto pixels=impl_->readback.map(center_crop);
    return write_pixels(request_id,[&](std::uint32_t* output){pixels.copy_bgra(output,impl_->width);});
}

std::int64_t FrameStream::publish_model_plan(std::int64_t request_id,const std::function<void(std::uint32_t)>& render_plate,bool flip_vertical) {
    auto& s=*impl_;
    std::vector<std::uint32_t> black(size_t(s.width)*s.height);
    render_plate(0xff000000);
    s.readback.map().copy_bgra(black.data(),s.width);
    render_plate(0xffffffff);
    const auto white=s.readback.map();
    return write_pixels(request_id,[&](std::uint32_t* output){
        white.copy_bgra(output,s.width);
        for(size_t i=0;i<black.size();++i)output[i]=light_plan_pixel(black[i],output[i]);
        // The native top camera has world +Z up. The road placement canvas has +Z down.
        for(unsigned y=0;flip_vertical&&y<s.height/2;++y){
            auto* row=output+size_t(s.width)*y;
            std::swap_ranges(row,row+s.width,output+size_t(s.width)*(s.height-1-y));
        }
    });
}

std::int64_t FrameStream::write_pixels(std::int64_t request_id,const std::function<void(std::uint32_t*)>& fill) {
    auto& s=*impl_;
    InterlockedExchange64(&s.header->sequence, ++s.sequence);
    s.header->width = s.width;
    s.header->height = s.height;
    s.header->stride = s.width * 4;
    s.header->request_id = request_id;
    fill(reinterpret_cast<std::uint32_t*>(s.header+1));
    InterlockedExchange64(&s.header->sequence, ++s.sequence);
    return s.sequence;
}
}
