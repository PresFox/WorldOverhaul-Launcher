#pragma once

#include "capture_post_effect.h"

namespace native_viewer {

struct CaptureBloom {
    float requested_multiplier{1.f};
    const char* status{};
    std::optional<float> native, applied;

    void record(updater::Json& post) const {
        if (!status) return;
        using updater::Json;
        post.set("adaptedLuminanceCorrectionStatus", Json::String(status));
        post.set("requestedAdaptedLuminanceMultiplier", Json::Number(requested_multiplier));
        post.set("adaptedLuminanceMultiplier", Json::Number(applied ? requested_multiplier : 1.f));
        if (native) {
            const auto restored = post.at("adaptedLuminance");
            if (restored.is_number() && restored.as_number() != *native)
                throw std::runtime_error("Capture bloom did not restore the native adapted-luminance texture");
            post.set("adaptedLuminanceHistoryVerified", restored.is_number() ? Json::Bool(true) : Json::Null());
            post.set("nativeAdaptedLuminance", restored.is_number() ? restored : Json::Number(*native));
        }
        if (applied) post.set("adaptedLuminance", Json::Number(*applied));
    }
};

// EndNormal has already measured this frame, advanced adaptation and produced
// a complete native fallback. Only replay the downstream stages on capture.
inline CaptureBloom render_capture_bloom(const EngineHost& host, void* post, float multiplier) {
    using namespace capture_post_detail;
    CaptureBloom result{multiplier, "unsupportedNativeLayout"};
    if (!known_post_effect_layout(host.module())) return result;

    using Stage = void(*)(void*);
    const auto stage = [&](const char* symbol) {
        return reinterpret_cast<Stage>(GetProcAddress(host.module(), symbol));
    };
    const auto bright_pass = stage("?SceneScaled_To_BrightPass@C3D_POSTEFFECT@@AEAAXXZ");
    const auto bloom_source = stage("?BrightPass_To_BloomSource@C3D_POSTEFFECT@@AEAAXXZ");
    const auto bloom = stage("?RenderBloom@C3D_POSTEFFECT@@AEAAXXZ");
    const auto hdr_to_final = stage("?RenderHDRDOFIntoFinalTex@C3D_POSTEFFECT@@AEAAXXZ");
    const auto fxaa_to_final = stage("?RenderFXAAIntoFinalTex@C3D_POSTEFFECT@@QEAAXXZ");
    if (!bright_pass || !bloom_source || !bloom || !hdr_to_final || !fxaa_to_final) {
        result.status = "missingPostEffectStages";
        return result;
    }

    result.status = "unsupportedAdaptedTexture";
    const std::array source{luminance_texture(host, post, adapted_texture_offset)};
    if (!source[0]) return result;
    D3D11_TEXTURE2D_DESC desc{};
    source[0]->GetDesc(&desc);
    if (desc.Usage != D3D11_USAGE_DEFAULT) return result;
    const auto original = read_texels(source);
    if (!original) {
        result.status = "luminanceReadbackFailed";
        return result;
    }
    const float native = (*original)[0];
    const float target = native * multiplier;
    if (!std::isfinite(native) || native < 0.f || !std::isfinite(target)) {
        result.status = "invalidLuminance";
        return result;
    }
    result.native = native;

    Microsoft::WRL::ComPtr<ID3D11Device> device;
    Microsoft::WRL::ComPtr<ID3D11DeviceContext> context;
    source[0]->GetDevice(&device);
    device->GetImmediateContext(&context);
    {
        // The same texel becomes the input to the next frame's adaptation.
        // Queue its exact restoration immediately after the draw that samples it.
        struct RestoreTexel {
            ID3D11DeviceContext* context;
            ID3D11Texture2D* texture;
            float original;
            ~RestoreTexel() {
                context->UpdateSubresource(texture, 0, nullptr, &original, sizeof(float), sizeof(float));
            }
        } restore{context.Get(), source[0].Get(), native};
        context->UpdateSubresource(source[0].Get(), 0, nullptr, &target, sizeof(float), sizeof(float));
        const auto uploaded = read_texels(source);
        if (!uploaded || (*uploaded)[0] != target) {
            result.status = "luminanceWriteVerificationFailed";
            return result;
        }
        bright_pass(post);
        result.applied = (*uploaded)[0];
    }
    bloom_source(post);
    bloom(post);

    // EndNormal caches the composite when zoom blur or FXAA is active.
    // RenderFinal subsequently uses the same targets as for an ordinary frame.
    const auto* fields = static_cast<const std::byte*>(post);
    float zoom_blur{};
    std::memcpy(&zoom_blur, fields + 0x224, sizeof(zoom_blur));
    const bool fxaa = fields[0x239] != std::byte{};
    if (zoom_blur > 0.f || fxaa) hdr_to_final(post);
    if (zoom_blur > 0.f && fxaa) fxaa_to_final(post);
    result.status = "applied";
    return result;
}

} // namespace native_viewer
