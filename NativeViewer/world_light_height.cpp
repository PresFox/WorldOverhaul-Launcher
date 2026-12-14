#include "world_light_height.h"

#include "engine_host.h"

#include <d3d11.h>
#include <wrl/client.h>

namespace native_viewer {
namespace {

using Microsoft::WRL::ComPtr;

template<class Fn>
Fn find_export(HMODULE module, const char* name) noexcept {
    return reinterpret_cast<Fn>(GetProcAddress(module, name));
}

struct NativeGetters {
    using Texture = void*(*)(void*);
    using Resource = ID3D11Resource*(*)(void*);
    using Dimension = int(*)(void*);
    using Height = float(*)(void*);
    // Both C3D vector getters take a hidden return-storage pointer after this.
    using Vector = void*(*)(void*, float*);

    Texture texture;
    Resource resource;
    Dimension size_x, size_z;
    Height height;
    Vector size, offset;
};

struct NativeHeight {
    WorldLightHeightMap map;
    ID3D11Resource* resource{};
};

bool read_height(HMODULE module, void* terrain, NativeHeight& out) noexcept {
    const NativeGetters native{
        find_export<NativeGetters::Texture>(module, "?GetHeightmapTexture@C3D_TERRAIN@@QEAAPEAVC3DAPI_TEXTURE@@XZ"),
        find_export<NativeGetters::Resource>(module, "?GetTextureResource@C3DAPI_D3D11_TEXTURE@@QEAAPEAUID3D11Resource@@XZ"),
        find_export<NativeGetters::Dimension>(module, "?GetHeightmapSizeX@C3D_TERRAIN@@QEAAHXZ"),
        find_export<NativeGetters::Dimension>(module, "?GetHeightmapSizeZ@C3D_TERRAIN@@QEAAHXZ"),
        find_export<NativeGetters::Height>(module, "?GetTerrainHeight@C3D_TERRAIN@@QEAAMXZ"),
        find_export<NativeGetters::Vector>(module, "?GetTerrainSize@C3D_TERRAIN@@QEAA?AVC3DVECTOR2@@XZ"),
        find_export<NativeGetters::Vector>(module, "?GetOffset@C3D_TERRAIN@@QEAA?AVC3DVECTOR3@@XZ"),
    };
    if (!native.texture || !native.resource || !native.size_x || !native.size_z || !native.height ||
        !native.size || !native.offset) return false;
    // The pinned getters are read-only. Keep SEH in a function with trivial locals (MSVC C2712).
    __try {
        void* const texture = native.texture(terrain);
        if (!texture) return false;
        out.resource = native.resource(texture);
        if (!out.resource) return false;
        out.map.api_texels = {native.size_x(terrain), native.size_z(terrain)};
        out.map.height_scale = native.height(terrain);
        native.size(terrain, out.map.size.data());
        native.offset(terrain, out.map.offset.data());
        return true;
    } __except (EXCEPTION_EXECUTE_HANDLER) {
        return false;
    }
}

bool query_height_texture(ID3D11Resource* resource, ID3D11Texture2D** texture) noexcept {
    __try {
        return SUCCEEDED(resource->QueryInterface(IID_PPV_ARGS(texture))) && *texture;
    } __except (EXCEPTION_EXECUTE_HANDLER) {
        return false;
    }
}

bool describe_height_texture(ID3D11Texture2D* texture, D3D11_TEXTURE2D_DESC& desc,
                             ID3D11Device** owner) noexcept {
    __try {
        texture->GetDesc(&desc);
        texture->GetDevice(owner);
        return *owner != nullptr;
    } __except (EXCEPTION_EXECUTE_HANDLER) {
        return false;
    }
}

DXGI_FORMAT height_view_format(DXGI_FORMAT format) noexcept {
    switch (format) {
    case DXGI_FORMAT_R32_FLOAT:
    case DXGI_FORMAT_R32_TYPELESS: return DXGI_FORMAT_R32_FLOAT;
    case DXGI_FORMAT_R16_FLOAT: return DXGI_FORMAT_R16_FLOAT;
    default: return DXGI_FORMAT_UNKNOWN;
    }
}

bool make_height_view(NativeHeight& raw, ID3D11Device* device, int taps,
                      WorldLightHeightConstants& constants, ID3D11ShaderResourceView** view) noexcept {
    ComPtr<ID3D11Texture2D> texture;
    if (!query_height_texture(raw.resource, texture.GetAddressOf())) return false;
    D3D11_TEXTURE2D_DESC desc{};
    ComPtr<ID3D11Device> owner;
    if (!describe_height_texture(texture.Get(), desc, owner.GetAddressOf()) || owner.Get() != device) return false;
    const DXGI_FORMAT format = height_view_format(desc.Format);
    if (format == DXGI_FORMAT_UNKNOWN || !(desc.BindFlags & D3D11_BIND_SHADER_RESOURCE) ||
        desc.MipLevels != 1 || desc.ArraySize != 1 || desc.SampleDesc.Count != 1) return false;

    raw.map.texels = {desc.Width, desc.Height};
    if (!make_world_light_height_constants(raw.map, taps, constants)) return false;
    UINT support{};
    constexpr UINT required = D3D11_FORMAT_SUPPORT_TEXTURE2D | D3D11_FORMAT_SUPPORT_SHADER_SAMPLE;
    if (FAILED(device->CheckFormatSupport(format, &support)) || (support & required) != required) return false;

    D3D11_SHADER_RESOURCE_VIEW_DESC view_desc{};
    view_desc.Format = format;
    view_desc.ViewDimension = D3D11_SRV_DIMENSION_TEXTURE2D;
    view_desc.Texture2D.MipLevels = 1;
    return SUCCEEDED(device->CreateShaderResourceView(texture.Get(), &view_desc, view)) && *view;
}

} // namespace

WorldLightHeight::~WorldLightHeight() {
    reset();
}

void WorldLightHeight::reset() noexcept {
    if (view_) view_->Release();
    view_ = nullptr;
    resource_key_ = nullptr;
    device_key_ = nullptr;
    texels_ = {};
    constants_ = {};
}

bool WorldLightHeight::update(EngineHost& host, void* terrain, ID3D11Device* device, int taps) noexcept {
    NativeHeight raw{};
    const auto module = host.module();
    if (!module || !terrain || !device || !read_height(module, terrain, raw)) {
        reset();
        return false;
    }

    // In-place texture edits are visible through the SRV. Only a different
    // native resource or viewer device needs a new view.
    if (view_ && raw.resource == resource_key_ && device == device_key_) {
        raw.map.texels = texels_;
        if (make_world_light_height_constants(raw.map, taps, constants_)) return true;
        reset();
        return false;
    }

    ComPtr<ID3D11ShaderResourceView> view;
    WorldLightHeightConstants constants;
    const bool ready = make_height_view(raw, device, taps, constants, view.GetAddressOf());
    reset();
    if (!ready) return false;
    view_ = view.Detach();
    resource_key_ = raw.resource;
    device_key_ = device;
    texels_ = raw.map.texels;
    constants_ = constants;
    return true;
}

} // namespace native_viewer
