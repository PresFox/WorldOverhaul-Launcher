#include "surface_sheet_texture.h"

#include <d3d11.h>
#include <d3dcompiler.h>
#include <wrl/client.h>
#include <cstddef>
#include <cstring>
#include <stdexcept>
#include <system_error>
#include <utility>

namespace native_viewer {
namespace {
using Microsoft::WRL::ComPtr;

void check(HRESULT hr, const char* action) {
    if (FAILED(hr)) throw std::system_error(static_cast<int>(hr), std::system_category(), action);
}

// C3D already decoded the MTL textures onto this device. Sample their colour
// channels without scene lighting, material tints, blending or normal unpacking.
constexpr char shader[] = R"(
    struct Vertex { float4 position : SV_Position; float2 uv : TEXCOORD0; };
    Vertex vs(uint id : SV_VertexID) {
        Vertex v;
        v.uv = float2((id << 1) & 2, id & 2);
        v.position = float4(v.uv * float2(2, -2) + float2(-1, 1), 0, 1);
        return v;
    }
    Texture2D map : register(t0);
    SamplerState linearClamp : register(s0);
    float4 ps(Vertex v) : SV_Target {
        return float4(map.SampleLevel(linearClamp, v.uv, 0).rgb, 1);
    }
)";

ComPtr<ID3DBlob> compile(const char* entry, const char* target) {
    ComPtr<ID3DBlob> code;
    check(D3DCompile(shader, sizeof(shader) - 1, nullptr, nullptr, nullptr, entry, target, 0, 0,
                     code.GetAddressOf(), nullptr), "Compile surface map preview shader");
    return code;
}

DXGI_FORMAT texture_view_format(DXGI_FORMAT format) {
    switch (format) {
    case DXGI_FORMAT_BC1_TYPELESS: return DXGI_FORMAT_BC1_UNORM;
    case DXGI_FORMAT_BC2_TYPELESS: return DXGI_FORMAT_BC2_UNORM;
    case DXGI_FORMAT_BC3_TYPELESS: return DXGI_FORMAT_BC3_UNORM;
    case DXGI_FORMAT_BC4_TYPELESS: return DXGI_FORMAT_BC4_UNORM;
    case DXGI_FORMAT_BC5_TYPELESS: return DXGI_FORMAT_BC5_UNORM;
    case DXGI_FORMAT_BC6H_TYPELESS: return DXGI_FORMAT_BC6H_UF16;
    case DXGI_FORMAT_BC7_TYPELESS: return DXGI_FORMAT_BC7_UNORM;
    case DXGI_FORMAT_R8_TYPELESS: return DXGI_FORMAT_R8_UNORM;
    case DXGI_FORMAT_R8G8_TYPELESS: return DXGI_FORMAT_R8G8_UNORM;
    case DXGI_FORMAT_R8G8B8A8_TYPELESS: return DXGI_FORMAT_R8G8B8A8_UNORM;
    case DXGI_FORMAT_B8G8R8A8_TYPELESS: return DXGI_FORMAT_B8G8R8A8_UNORM;
    case DXGI_FORMAT_B8G8R8X8_TYPELESS: return DXGI_FORMAT_B8G8R8X8_UNORM;
    default: return format;
    }
}

bool is_srgb(DXGI_FORMAT format) {
    return format == DXGI_FORMAT_BC1_UNORM_SRGB || format == DXGI_FORMAT_BC2_UNORM_SRGB ||
           format == DXGI_FORMAT_BC3_UNORM_SRGB || format == DXGI_FORMAT_BC7_UNORM_SRGB ||
           format == DXGI_FORMAT_R8G8B8A8_UNORM_SRGB || format == DXGI_FORMAT_B8G8R8A8_UNORM_SRGB ||
           format == DXGI_FORMAT_B8G8R8X8_UNORM_SRGB;
}
}

std::vector<std::uint32_t> read_sheet_texture(ID3D11Resource* texture, unsigned width, unsigned height) {
    if (!texture || !width || !height || width > 8192 || height > 8192)
        throw std::invalid_argument("Invalid surface map preview dimensions or texture");
    ComPtr<ID3D11Texture2D> source;
    check(texture->QueryInterface(IID_PPV_ARGS(source.GetAddressOf())), "Get surface map texture");
    D3D11_TEXTURE2D_DESC src{};
    source->GetDesc(&src);
    if (src.SampleDesc.Count != 1)
        throw std::invalid_argument("A multisampled resource cannot be used as a road surface map");
    ComPtr<ID3D11Device> device;
    source->GetDevice(&device);
    ComPtr<ID3D11DeviceContext> draw;
    check(device->CreateDeferredContext(0, &draw), "Create isolated surface map drawing context");

    // A texture array/cube has the same first image a flat file preview would
    // show. Isolate that image if needed so it uses the same 2D shader.
    if (src.ArraySize != 1 || !(src.BindFlags & D3D11_BIND_SHADER_RESOURCE)) {
        src.ArraySize = src.MipLevels = 1;
        src.BindFlags = D3D11_BIND_SHADER_RESOURCE;
        src.Usage = D3D11_USAGE_DEFAULT;
        src.MiscFlags = src.CPUAccessFlags = 0;
        ComPtr<ID3D11Texture2D> first;
        check(device->CreateTexture2D(&src, nullptr, &first), "Create surface map image");
        draw->CopySubresourceRegion(first.Get(), 0, 0, 0, 0, source.Get(), 0, nullptr);
        source = std::move(first);
    }
    D3D11_SHADER_RESOURCE_VIEW_DESC srv{};
    srv.Format = texture_view_format(src.Format);
    srv.ViewDimension = D3D11_SRV_DIMENSION_TEXTURE2D;
    srv.Texture2D.MipLevels = 1;
    ComPtr<ID3D11ShaderResourceView> view;
    check(device->CreateShaderResourceView(source.Get(), &srv, &view), "Read the surface map channels");

    D3D11_TEXTURE2D_DESC target{};
    target.Width = width;
    target.Height = height;
    target.MipLevels = target.ArraySize = target.SampleDesc.Count = 1;
    // Writing back through an sRGB target preserves the source's encoded RGB.
    target.Format = is_srgb(srv.Format) ? DXGI_FORMAT_B8G8R8A8_UNORM_SRGB : DXGI_FORMAT_B8G8R8A8_UNORM;
    target.BindFlags = D3D11_BIND_RENDER_TARGET;
    ComPtr<ID3D11Texture2D> thumb;
    ComPtr<ID3D11RenderTargetView> rtv;
    check(device->CreateTexture2D(&target, nullptr, &thumb), "Create surface map thumbnail");
    check(device->CreateRenderTargetView(thumb.Get(), nullptr, &rtv), "Create surface map render target");

    static const auto vs_code = compile("vs", "vs_4_0");
    static const auto ps_code = compile("ps", "ps_4_0");
    ComPtr<ID3D11VertexShader> vs;
    ComPtr<ID3D11PixelShader> ps;
    check(device->CreateVertexShader(vs_code->GetBufferPointer(), vs_code->GetBufferSize(), nullptr, &vs), "Create surface map vertex shader");
    check(device->CreatePixelShader(ps_code->GetBufferPointer(), ps_code->GetBufferSize(), nullptr, &ps), "Create surface map pixel shader");
    D3D11_SAMPLER_DESC sampler_desc{};
    sampler_desc.Filter = D3D11_FILTER_MIN_MAG_MIP_LINEAR;
    sampler_desc.AddressU = sampler_desc.AddressV = sampler_desc.AddressW = D3D11_TEXTURE_ADDRESS_CLAMP;
    sampler_desc.ComparisonFunc = D3D11_COMPARISON_NEVER;
    sampler_desc.MaxAnisotropy = 1;
    ComPtr<ID3D11SamplerState> sampler;
    check(device->CreateSamplerState(&sampler_desc, &sampler), "Create surface map sampler");
    const D3D11_VIEWPORT viewport{0, 0, static_cast<float>(width), static_cast<float>(height), 0, 1};
    draw->RSSetViewports(1, &viewport);
    draw->OMSetRenderTargets(1, rtv.GetAddressOf(), nullptr);
    draw->IASetPrimitiveTopology(D3D11_PRIMITIVE_TOPOLOGY_TRIANGLELIST);
    draw->VSSetShader(vs.Get(), nullptr, 0);
    draw->PSSetShader(ps.Get(), nullptr, 0);
    draw->PSSetSamplers(0, 1, sampler.GetAddressOf());
    draw->PSSetShaderResources(0, 1, view.GetAddressOf());
    draw->Draw(3, 0);

    target.Usage = D3D11_USAGE_STAGING;
    target.BindFlags = 0;
    target.CPUAccessFlags = D3D11_CPU_ACCESS_READ;
    ComPtr<ID3D11Texture2D> staging;
    check(device->CreateTexture2D(&target, nullptr, &staging), "Create surface map readback");
    draw->CopyResource(staging.Get(), thumb.Get());
    ComPtr<ID3D11CommandList> commands;
    check(draw->FinishCommandList(FALSE, &commands), "Finish surface map drawing commands");
    ComPtr<ID3D11DeviceContext> immediate;
    device->GetImmediateContext(&immediate);
    immediate->ExecuteCommandList(commands.Get(), TRUE);

    std::vector<std::uint32_t> pixels(static_cast<size_t>(width) * height);
    D3D11_MAPPED_SUBRESOURCE mapped{};
    check(immediate->Map(staging.Get(), 0, D3D11_MAP_READ, 0, &mapped), "Read surface map thumbnail");
    const auto* row = static_cast<const std::byte*>(mapped.pData);
    for (unsigned y = 0; y < height; ++y, row += mapped.RowPitch)
        std::memcpy(pixels.data() + size_t(y) * width, row, size_t(width) * sizeof(pixels.front()));
    immediate->Unmap(staging.Get(), 0);
    return pixels;
}
}
