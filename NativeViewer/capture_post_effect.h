#pragma once

#include "engine_host.h"
#include "../InjectorUpdater/src/json.h"
#include <d3d11.h>
#include <wrl/client.h>
#include <array>
#include <cmath>
#include <cstddef>
#include <cstring>
#include <optional>

namespace native_viewer {
namespace capture_post_detail {

// These x64 builds share the post-effect layout, including the Initialize and
// setter stores used by graphics readback and the luminance textures used by
// CalculateAdaptation, SceneScaled_To_BrightPass and RenderHDRDOF.
inline bool known_post_effect_layout(HMODULE module) {
    const auto* base = reinterpret_cast<const std::byte*>(module);
    const auto* dos = reinterpret_cast<const IMAGE_DOS_HEADER*>(base);
    const auto* nt = reinterpret_cast<const IMAGE_NT_HEADERS64*>(base + dos->e_lfanew);
    if (nt->FileHeader.Machine != IMAGE_FILE_MACHINE_AMD64) return false;
    const auto size = nt->OptionalHeader.SizeOfImage;
    const auto timestamp = nt->FileHeader.TimeDateStamp;
    return (size == 0x1f2000 && (timestamp == 0x6a8b496d || timestamp == 0x6a3e75bc)) ||
           (size == 0x1f3000 && timestamp == 0x6b05a4a4); // 1.2.0.9
}

using LuminanceTexture = Microsoft::WRL::ComPtr<ID3D11Texture2D>;
// After EndNormal, RenderHDRDOF binds the measured texture at stage 3.
// The bright pass binds the current (already swapped) adapted texture at stage 1.
inline constexpr std::size_t measured_texture_offset = 0x130;
inline constexpr std::size_t adapted_texture_offset = 0xd0;

inline LuminanceTexture luminance_texture(const EngineHost& host, const void* post, std::size_t offset) {
    using GetResource = ID3D11Resource*(*)(void*);
    const auto get_resource = reinterpret_cast<GetResource>(GetProcAddress(host.module(),
        "?GetTextureResource@C3DAPI_D3D11_TEXTURE@@QEAAPEAUID3D11Resource@@XZ"));
    void* texture{};
    std::memcpy(&texture, static_cast<const std::byte*>(post) + offset, sizeof(texture));
    ID3D11Resource* resource = texture && get_resource ? get_resource(texture) : nullptr;
    LuminanceTexture source;
    if (!resource || FAILED(resource->QueryInterface(IID_PPV_ARGS(source.GetAddressOf())))) return {};
    D3D11_TEXTURE2D_DESC desc{};
    source->GetDesc(&desc);
    if (desc.Width != 1 || desc.Height != 1 || desc.Format != DXGI_FORMAT_R32_FLOAT ||
        desc.SampleDesc.Count != 1 || desc.MipLevels != 1 || desc.ArraySize != 1) return {};
    return source;
}

template<std::size_t N>
inline std::optional<std::array<float, N>> read_texels(const std::array<LuminanceTexture, N>& sources) {
    using Microsoft::WRL::ComPtr;
    for (const auto& source : sources) if (!source) return std::nullopt;
    // Pack the 1x1 inputs into one row for a single GPU wait.
    ComPtr<ID3D11Device> device;
    sources.front()->GetDevice(&device);
    D3D11_TEXTURE2D_DESC readback{};
    readback.Width = static_cast<UINT>(sources.size());
    readback.Height = readback.MipLevels = readback.ArraySize = readback.SampleDesc.Count = 1;
    readback.Format = DXGI_FORMAT_R32_FLOAT;
    readback.Usage = D3D11_USAGE_STAGING;
    readback.CPUAccessFlags = D3D11_CPU_ACCESS_READ;
    ComPtr<ID3D11Texture2D> staging;
    if (FAILED(device->CreateTexture2D(&readback, nullptr, &staging))) return std::nullopt;
    ComPtr<ID3D11DeviceContext> context;
    device->GetImmediateContext(&context);
    for (UINT i = 0; i < readback.Width; ++i)
        context->CopySubresourceRegion(staging.Get(), 0, i, 0, 0, sources[i].Get(), 0, nullptr);
    D3D11_MAPPED_SUBRESOURCE mapped{};
    if (FAILED(context->Map(staging.Get(), 0, D3D11_MAP_READ, 0, &mapped))) return std::nullopt;
    std::array<float, N> values{};
    std::memcpy(values.data(), mapped.pData, sizeof(float) * values.size());
    context->Unmap(staging.Get(), 0);
    return values;
}

inline std::optional<std::array<float, 2>> read_luminance(const EngineHost& host, const void* post) {
    if (!known_post_effect_layout(host.module())) return std::nullopt;
    return read_texels(std::array{luminance_texture(host, post, measured_texture_offset),
                                  luminance_texture(host, post, adapted_texture_offset)});
}

} // namespace capture_post_detail

// Call after the frame's post processing and before drawing another frame.
inline updater::Json capture_post_effect(const EngineHost& host, void* post) {
    using updater::Json;
    const auto number = [](float value) { return std::isfinite(value) ? Json::Number(value) : Json::Null(); };
    const auto scalar = [&](const char* getter) { return number(host.resolve<float(*)(void*)>(getter)(post)); };
    const auto flag = [&](const char* getter) { return Json::Bool(host.resolve<bool(*)(void*)>(getter)(post)); };
    // Keep common names identical to Diagnostics' game screenshot post-effect fields.
    auto result = Json::Object();
    result.set("middleGray", scalar("?GetMiddleGray@C3D_POSTEFFECT@@QEAAMXZ"));
    result.set("bloomScale", scalar("?GetBloomScale@C3D_POSTEFFECT@@QEAAMXZ"));
    result.set("brightThreshold", scalar("?GetBrightTreshold@C3D_POSTEFFECT@@QEAAMXZ"));
    result.set("brightOffset", scalar("?GetBrightOffset@C3D_POSTEFFECT@@QEAAMXZ"));
    result.set("volumeFog", flag("?GetVolumeFogEnabled@C3D_POSTEFFECT@@QEAA_NXZ"));
    result.set("smoothParticles", flag("?GetSmoothParticlesEnabled@C3D_POSTEFFECT@@QEAA_NXZ"));
    result.set("heatParticles", flag("?GetHeatParticlesEnabled@C3D_POSTEFFECT@@QEAA_NXZ"));
    const auto luminance = capture_post_detail::read_luminance(host, post);
    result.set("measuredLuminance", luminance ? number((*luminance)[0]) : Json::Null());
    result.set("adaptedLuminance", luminance ? number((*luminance)[1]) : Json::Null());
    return result;
}

} // namespace native_viewer
