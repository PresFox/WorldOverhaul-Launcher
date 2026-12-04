// Generates a surface blueprint texture: white paper with black structural
// linework, matching the native blueprints in media_soviet/paths.
//
// Those natives are fully desaturated white fill carrying 7-13% black ink, with
// alpha used as a coverage mask rather than as part of the drawing. The runtime
// generator in infrastructureNew/blueprint_texture.cpp instead inverts
// luminance, which produces a grey photographic negative and flips polarity with
// source brightness, so a dark asphalt lane turns near white while bright
// concrete turns near black. This tool is the authoring-side replacement that
// extracts structure instead of remapping tone.
//
// Recipe, with no per-surface parameters:
//   1. band-pass the luminance (difference of gaussians)
//   2. keep the dark side at an absolute contrast threshold
//   3. close small gaps so a dashed seam becomes one run
//   4. drop connected components too small to be structure
//
// A patterned surface keeps its outline; a featureless one falls to plain white
// on its own, which is the wanted outcome - an asphalt blueprint should be
// blank. Step 2 must stay an absolute threshold: selecting a fixed percentage
// of darkest pixels instead forces a quota and scrapes noise out of a texture
// that has no structure at all.
//
// Usage: WorldOverhaul.SurfaceBlueprint.exe <source.dds> <blueprint.dds>

#include <Windows.h>

#include <DirectXTex.h>
#include <objbase.h>

#include <algorithm>
#include <cmath>
#include <cstdint>
#include <exception>
#include <iostream>
#include <numeric>
#include <stdexcept>
#include <string>
#include <vector>

namespace {

// Expressed for a 512-pixel-wide surface and scaled by the real width, so a
// 1024-wide texture is judged at the same feature size rather than twice it.
constexpr float kReferenceWidth = 512.0f;
constexpr float kSigma = 1.6f;
constexpr float kBaseSigmaFactor = 4.0f;
// Luminance levels a seam must be darker than its surroundings.
constexpr float kThreshold = 7.0f;
// Minimum component size in pixels. This scales linearly, not by area:
// structure is lines, whose pixel count grows linearly with resolution, so an
// area-scaled floor silently discards thin mortar seams on wide textures.
constexpr float kMinComponent = 90.0f;
constexpr float kCloseSpan = 3.0f;
constexpr float kEdgeSoftness = 0.6f;

struct Plane {
    size_t width = 0;
    size_t height = 0;
    std::vector<float> value;

    float& At(size_t x, size_t y) { return value[y * width + x]; }
    float At(size_t x, size_t y) const { return value[y * width + x]; }
};

std::vector<float> GaussianKernel(float sigma) {
    const int radius = std::max(1, static_cast<int>(std::ceil(sigma * 3.0f)));
    std::vector<float> kernel(static_cast<size_t>(radius) * 2 + 1);
    const float denominator = 2.0f * sigma * sigma;
    for (int i = -radius; i <= radius; ++i) {
        kernel[static_cast<size_t>(i + radius)] =
            std::exp(-static_cast<float>(i * i) / denominator);
    }
    const float sum = std::accumulate(kernel.begin(), kernel.end(), 0.0f);
    for (float& weight : kernel) weight /= sum;
    return kernel;
}

// Separable blur with clamped edges. Clamping rather than wrapping keeps a
// surface's own border from bleeding across the texture; the tiling seam is not
// structure we want to draw.
Plane Blur(const Plane& source, float sigma) {
    const std::vector<float> kernel = GaussianKernel(sigma);
    const int radius = static_cast<int>(kernel.size() / 2);
    Plane horizontal{source.width, source.height,
                     std::vector<float>(source.value.size(), 0.0f)};
    for (size_t y = 0; y < source.height; ++y) {
        for (size_t x = 0; x < source.width; ++x) {
            float total = 0.0f;
            for (int k = -radius; k <= radius; ++k) {
                const long long sampled = static_cast<long long>(x) + k;
                const size_t clamped = static_cast<size_t>(std::clamp<long long>(
                    sampled, 0, static_cast<long long>(source.width) - 1));
                total += kernel[static_cast<size_t>(k + radius)] * source.At(clamped, y);
            }
            horizontal.At(x, y) = total;
        }
    }
    Plane result{source.width, source.height,
                 std::vector<float>(source.value.size(), 0.0f)};
    for (size_t y = 0; y < source.height; ++y) {
        for (size_t x = 0; x < source.width; ++x) {
            float total = 0.0f;
            for (int k = -radius; k <= radius; ++k) {
                const long long sampled = static_cast<long long>(y) + k;
                const size_t clamped = static_cast<size_t>(std::clamp<long long>(
                    sampled, 0, static_cast<long long>(source.height) - 1));
                total += kernel[static_cast<size_t>(k + radius)] * horizontal.At(x, clamped);
            }
            result.At(x, y) = total;
        }
    }
    return result;
}

std::vector<uint8_t> Dilate(const std::vector<uint8_t>& mask, size_t width,
                            size_t height, int span) {
    std::vector<uint8_t> result(mask.size(), 0);
    const int reach = span / 2;
    for (size_t y = 0; y < height; ++y) {
        for (size_t x = 0; x < width; ++x) {
            bool set = false;
            for (int dy = -reach; dy <= reach && !set; ++dy) {
                for (int dx = -reach; dx <= reach && !set; ++dx) {
                    const long long sx = static_cast<long long>(x) + dx;
                    const long long sy = static_cast<long long>(y) + dy;
                    if (sx < 0 || sy < 0 || sx >= static_cast<long long>(width) ||
                        sy >= static_cast<long long>(height)) continue;
                    if (mask[static_cast<size_t>(sy) * width + static_cast<size_t>(sx)])
                        set = true;
                }
            }
            result[y * width + x] = set ? 1u : 0u;
        }
    }
    return result;
}

std::vector<uint8_t> Erode(const std::vector<uint8_t>& mask, size_t width,
                           size_t height, int span) {
    std::vector<uint8_t> result(mask.size(), 0);
    const int reach = span / 2;
    for (size_t y = 0; y < height; ++y) {
        for (size_t x = 0; x < width; ++x) {
            bool all = true;
            for (int dy = -reach; dy <= reach && all; ++dy) {
                for (int dx = -reach; dx <= reach && all; ++dx) {
                    const long long sx = static_cast<long long>(x) + dx;
                    const long long sy = static_cast<long long>(y) + dy;
                    // Outside the image counts as set, so erosion does not eat
                    // the border back after the matching dilation.
                    if (sx < 0 || sy < 0 || sx >= static_cast<long long>(width) ||
                        sy >= static_cast<long long>(height)) continue;
                    if (!mask[static_cast<size_t>(sy) * width + static_cast<size_t>(sx)])
                        all = false;
                }
            }
            result[y * width + x] = all ? 1u : 0u;
        }
    }
    return result;
}

// Eight-connected labelling with an explicit stack; recursion would overflow on
// a full-width seam running the length of a 2048-pixel texture.
void DropSmallComponents(std::vector<uint8_t>& mask, size_t width, size_t height,
                         size_t minimum) {
    std::vector<uint8_t> visited(mask.size(), 0);
    std::vector<size_t> stack;
    std::vector<size_t> component;
    for (size_t start = 0; start < mask.size(); ++start) {
        if (!mask[start] || visited[start]) continue;
        stack.assign(1, start);
        visited[start] = 1;
        component.clear();
        while (!stack.empty()) {
            const size_t index = stack.back();
            stack.pop_back();
            component.push_back(index);
            const size_t x = index % width;
            const size_t y = index / width;
            for (int dy = -1; dy <= 1; ++dy) {
                for (int dx = -1; dx <= 1; ++dx) {
                    if (dx == 0 && dy == 0) continue;
                    const long long sx = static_cast<long long>(x) + dx;
                    const long long sy = static_cast<long long>(y) + dy;
                    if (sx < 0 || sy < 0 || sx >= static_cast<long long>(width) ||
                        sy >= static_cast<long long>(height)) continue;
                    const size_t neighbour =
                        static_cast<size_t>(sy) * width + static_cast<size_t>(sx);
                    if (mask[neighbour] && !visited[neighbour]) {
                        visited[neighbour] = 1;
                        stack.push_back(neighbour);
                    }
                }
            }
        }
        if (component.size() < minimum)
            for (const size_t index : component) mask[index] = 0;
    }
}

DirectX::ScratchImage LoadAsRgba(const wchar_t* path, DirectX::TexMetadata& metadata) {
    DirectX::ScratchImage loaded;
    if (FAILED(DirectX::LoadFromDDSFile(path, DirectX::DDS_FLAGS_NONE, &metadata, loaded)))
        throw std::runtime_error("cannot read the source DDS");
    if (metadata.width == 0 || metadata.height == 0)
        throw std::runtime_error("source DDS has no pixels");

    DirectX::ScratchImage rgba;
    if (DirectX::IsCompressed(metadata.format)) {
        if (FAILED(DirectX::Decompress(*loaded.GetImage(0, 0, 0),
                                       DXGI_FORMAT_R8G8B8A8_UNORM, rgba)))
            throw std::runtime_error("cannot decompress the source DDS");
    } else if (metadata.format != DXGI_FORMAT_R8G8B8A8_UNORM) {
        if (FAILED(DirectX::Convert(*loaded.GetImage(0, 0, 0),
                                    DXGI_FORMAT_R8G8B8A8_UNORM,
                                    DirectX::TEX_FILTER_DEFAULT,
                                    DirectX::TEX_THRESHOLD_DEFAULT, rgba)))
            throw std::runtime_error("cannot convert the source DDS to RGBA8");
    } else {
        if (FAILED(rgba.InitializeFromImage(*loaded.GetImage(0, 0, 0))))
            throw std::runtime_error("cannot copy the source image");
    }
    return rgba;
}

int Run(const wchar_t* sourcePath, const wchar_t* outputPath) {
    DirectX::TexMetadata metadata{};
    DirectX::ScratchImage rgba = LoadAsRgba(sourcePath, metadata);
    const DirectX::Image& image = *rgba.GetImage(0, 0, 0);
    const size_t width = image.width;
    const size_t height = image.height;

    const float scale = static_cast<float>(width) / kReferenceWidth;
    const float sigma = kSigma * scale;

    Plane luminance{width, height, std::vector<float>(width * height, 0.0f)};
    for (size_t y = 0; y < height; ++y) {
        const uint8_t* row = image.pixels + y * image.rowPitch;
        for (size_t x = 0; x < width; ++x) {
            const uint8_t* pixel = row + x * 4;
            luminance.At(x, y) = 0.2126f * pixel[0] + 0.7152f * pixel[1] +
                                 0.0722f * pixel[2];
        }
    }

    const Plane detail = Blur(luminance, sigma);
    const Plane base = Blur(luminance, sigma * kBaseSigmaFactor);

    std::vector<uint8_t> ink(width * height, 0);
    for (size_t i = 0; i < ink.size(); ++i)
        ink[i] = (detail.value[i] - base.value[i]) <= -kThreshold ? 1u : 0u;

    const int span = std::max(1, static_cast<int>(std::lround(kCloseSpan * scale)));
    if (span > 1) {
        std::vector<uint8_t> closed = Erode(Dilate(ink, width, height, span),
                                            width, height, span);
        // Keep what either the raw threshold or the closing found, so closing
        // only ever joins structure and never thins it.
        for (size_t i = 0; i < ink.size(); ++i)
            closed[i] = (closed[i] || ink[i]) ? 1u : 0u;
        ink.swap(closed);
    }

    DropSmallComponents(ink, width, height,
                        static_cast<size_t>(std::max(1.0f, kMinComponent * scale)));

    // Soften the hard mask so the lines keep an antialiased edge like the
    // native art, then paint it as black ink on white paper.
    Plane coverage{width, height, std::vector<float>(width * height, 0.0f)};
    for (size_t i = 0; i < ink.size(); ++i)
        coverage.value[i] = ink[i] ? 1.0f : 0.0f;
    const Plane soft = Blur(coverage, std::max(0.3f, kEdgeSoftness * scale));

    size_t inked = 0;
    for (size_t y = 0; y < height; ++y) {
        uint8_t* row = image.pixels + y * image.rowPitch;
        for (size_t x = 0; x < width; ++x) {
            uint8_t* pixel = row + x * 4;
            const float paper = std::clamp(1.0f - soft.At(x, y), 0.0f, 1.0f);
            const auto level = static_cast<uint8_t>(paper * 255.0f + 0.5f);
            pixel[0] = level;
            pixel[1] = level;
            pixel[2] = level;
            // pixel[3] is left as the source alpha: the native blueprints use
            // it as a coverage mask, so the blueprint must cover exactly what
            // the surface covers.
            if (ink[y * width + x]) ++inked;
        }
    }

    // Box rather than the default filter: the default routes through WIC, and a
    // plain average is what linework wants when it is minified anyway.
    DirectX::ScratchImage mips;
    if (FAILED(DirectX::GenerateMipMaps(image, DirectX::TEX_FILTER_BOX, 0, mips)))
        throw std::runtime_error("cannot generate the mip chain");

    DirectX::ScratchImage compressed;
    if (FAILED(DirectX::Compress(mips.GetImages(), mips.GetImageCount(),
                                 mips.GetMetadata(), DXGI_FORMAT_BC3_UNORM,
                                 DirectX::TEX_COMPRESS_DEFAULT,
                                 DirectX::TEX_THRESHOLD_DEFAULT, compressed)))
        throw std::runtime_error("cannot compress the blueprint to BC3");

    if (FAILED(DirectX::SaveToDDSFile(compressed.GetImages(), compressed.GetImageCount(),
                                      compressed.GetMetadata(),
                                      DirectX::DDS_FLAGS_NONE, outputPath)))
        throw std::runtime_error("cannot write the blueprint DDS");

    const double percent = 100.0 * static_cast<double>(inked) /
                           static_cast<double>(width * height);
    std::cout << width << "x" << height << " black " << percent << "%\n";
    return 0;
}

}  // namespace

int wmain(int argc, wchar_t** argv) {
    // DirectXTex reaches WIC for some operations; initialise COM for the whole
    // run and release it on every exit path.
    const HRESULT com = CoInitializeEx(nullptr, COINIT_MULTITHREADED);
    const bool owned = SUCCEEDED(com);
    struct ComScope {
        bool owned;
        ~ComScope() { if (owned) CoUninitialize(); }
    } scope{owned};

    try {
        if (argc != 3) {
            std::cerr << "Expected a source DDS and an output blueprint DDS path";
            return 1;
        }
        return Run(argv[1], argv[2]);
    } catch (const std::exception& error) {
        std::cerr << error.what();
        return 1;
    } catch (...) {
        std::cerr << "unknown failure while generating the blueprint";
        return 1;
    }
}
