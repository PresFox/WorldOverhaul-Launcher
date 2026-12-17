#include "capture_metadata.h"
#include "capture_post_effect.h"
#include "terrain_scene.h"
#include "time_of_day.h"
#include <windows.h>
#include <cmath>
#include <cstddef>
#include <cstdint>
#include <cstring>
#include <limits>
#include <optional>
#include <system_error>

namespace native_viewer {
using updater::Json;
namespace fs = std::filesystem;
namespace {
std::string filename_utf8(const fs::path& path) {
    const auto name = path.filename().u8string();
    return {name.begin(), name.end()};
}

template<class T> T native_field(const void* object, size_t offset) {
    T value{};
    std::memcpy(&value, static_cast<const std::byte*>(object) + offset, sizeof(value));
    return value;
}

std::optional<D3D11_TEXTURE2D_DESC> texture_description(ID3D11Resource* resource) {
    Microsoft::WRL::ComPtr<ID3D11Texture2D> texture;
    if (!resource || FAILED(resource->QueryInterface(IID_PPV_ARGS(texture.GetAddressOf()))))
        return std::nullopt;
    D3D11_TEXTURE2D_DESC desc{};
    texture->GetDesc(&desc);
    return desc;
}
}

// Exclusive publication preserves an existing sidecar on errors or concurrent captures.
void write_capture_json(const fs::path& path, const Json& value) {
    const std::string bytes = value.dump(2) + '\n';
    if (bytes.size() > std::numeric_limits<DWORD>::max()) throw std::length_error("Capture metadata is too large");
    HANDLE file = CreateFileW(path.c_str(), GENERIC_WRITE, 0, nullptr, CREATE_NEW, FILE_ATTRIBUTE_NORMAL, nullptr);
    if (file == INVALID_HANDLE_VALUE)
        throw fs::filesystem_error("Create capture metadata", path, std::error_code(GetLastError(), std::system_category()));
    DWORD written{};
    DWORD error = ERROR_SUCCESS;
    if (!WriteFile(file, bytes.data(), static_cast<DWORD>(bytes.size()), &written, nullptr)) error = GetLastError();
    else if (written != bytes.size()) error = ERROR_WRITE_FAULT;
    if (!CloseHandle(file) && !error) error = GetLastError();
    if (error) {
        DeleteFileW(path.c_str());
        throw fs::filesystem_error("Write capture metadata", path, std::error_code(error, std::system_category()));
    }
}

Json vector_json(const SceneVector& v) {
    auto result = Json::Object();
    result.set("x", Json::Number(v.x));
    result.set("y", Json::Number(v.y));
    result.set("z", Json::Number(v.z));
    return result;
}

Json capture_graphics(const EngineHost& host, void* post, void* terrain, const Json& post_metadata) {
    auto graphics = Json::Object();
    graphics.set("lowMaterialTextures", Json::Bool(host.resolve<bool(*)()>(
        "?Optimization_GetEnabledLowMTLTextures@@YA_NXZ")()));
    graphics.set("terrainTessellationLevel", Json::Integer(host.resolve<int(*)(void*)>(
        "?GetTesselationLevel@C3D_TERRAIN@@QEAAHXZ")(terrain)));
    graphics.set("depthMapRendered", Json::Bool(host.resolve<bool(*)(void*)>(
        "?IsDepthMapRendered@C3D_POSTEFFECT@@QEAA_NXZ")(post)));
    for (const auto* key : {"volumeFog", "smoothParticles", "heatParticles"})
        graphics.set(key, post_metadata.at(key));

    // GetDepthTexture returns the shader-readable depth map, not the MSAA HDR
    // render target. Read its actual DXGI precision separately.
    void* depth = host.resolve<void*(*)(void*)>("?GetDepthTexture@C3D_POSTEFFECT@@QEAAPEAVC3DAPI_TEXTURE@@XZ")(post);
    const auto get_resource = host.resolve<ID3D11Resource*(*)(void*)>(
        "?GetTextureResource@C3DAPI_D3D11_TEXTURE@@QEAAPEAUID3D11Resource@@XZ");
    const auto depth_desc = texture_description(depth ? get_resource(depth) : nullptr);
    graphics.set("depthTextureDxgiFormat", depth_desc ? Json::Integer(depth_desc->Format) : Json::Null());

    // These switches have setters but no exported getters. Read them only
    // for x64 builds whose stores have been verified.
    const bool known = capture_post_detail::known_post_effect_layout(host.module());
    const auto flag = [&](size_t offset) {
        return known ? Json::Bool(native_field<uint8_t>(post, offset) != 0) : Json::Null();
    };
    graphics.set("multiRenderTarget", flag(0x238));
    graphics.set("fxaa", flag(0x239));
    graphics.set("ssao", flag(0x218));
    graphics.set("ssaoHighQuality", flag(0x219));
    graphics.set("dofQuality", known ? Json::Integer(native_field<int>(post, 0x234)) : Json::Null());
    const float range = known ? native_field<float>(post, 0x1bc) : 0.f;
    graphics.set("dofRange", known && std::isfinite(range) ? Json::Number(range) : Json::Null());

    std::optional<D3D11_TEXTURE2D_DESC> scene_color;
    const void* device = known ? native_field<void*>(host.middlepoint(), 0) : nullptr;
    graphics.set("vsync", device ? Json::Bool(native_field<uint8_t>(device, 0x21) != 0) : Json::Null());
    if (known) {
        // C3D_POSTEFFECT::Initialize stores the HDRCOLOR scene render target
        // at +0x28. Its view exposes the resource's actual sample count.
        if (void* target = native_field<void*>(post, 0x28)) {
            auto* view = host.resolve<ID3D11RenderTargetView*(*)(void*)>(
                "?GetRenderTargetView@C3DAPI_D3D11_TEXTURE@@QEAAPEAUID3D11RenderTargetView@@XZ")(target);
            if (view) {
                Microsoft::WRL::ComPtr<ID3D11Resource> resource;
                view->GetResource(resource.GetAddressOf());
                scene_color = texture_description(resource.Get());
            }
        }
    }
    graphics.set("sceneColorSampleCount", scene_color ? Json::Integer(scene_color->SampleDesc.Count) : Json::Null());
    return graphics;
}

Json capture_frame_metadata(const TerrainScene& scene, const fs::path& image) {
    auto frame = scene.capture_lighting();
    frame.set("schemaVersion", Json::Integer(1));
    if (!image.empty()) frame.set("image", Json::String(filename_utf8(image)));
    const auto phase = scene.selected_phase();
    frame.set("phase", phase ? Json::String(game_phase_name(*phase)) : Json::Null());
    frame.set("season", Json::String(scene_season_name(scene.season())));
    frame.set("timeOfDay", Json::Number(scene.time_of_day()));
    const float date = scene.clock_lighting().cycle_date;
    frame.set("cycleDate", Json::Number(date));
    frame.set("movingLight", Json::String(clock_detail::moving_light_position(date) < clock_detail::moon_arc_start ? "sun" : "moon"));
    const auto view = scene.camera();
    auto camera = Json::Object();
    camera.set("x", Json::Number(view.x));
    camera.set("y", Json::Number(view.y));
    camera.set("z", Json::Number(view.z));
    camera.set("yawRadians", Json::Number(view.yaw));
    camera.set("pitchRadians", Json::Number(view.pitch));
    frame.set("camera", std::move(camera));
    return frame;
}

void record_sheet_frame(Json& frames, const TerrainScene& scene, unsigned row, unsigned column,
                         std::wstring_view pose, const fs::path& image, const Json* streetlights, const Json* road_layout) {
    auto frame = capture_frame_metadata(scene, image);
    frame.set("sheetRow", Json::Integer(row + 1)); // Render rows remain 1-based in comparison reports.
    frame.set("sheetColumn", Json::Integer(column));
    frame.set("pose", Json::String(filename_utf8(fs::path(pose))));
    frame.set("era", Json::String(std::string(surface_sheet_era)));
    if (streetlights) frame.set("streetlights", *streetlights);
    if (road_layout) frame.set("roadLayout", *road_layout);
    frames.push(std::move(frame));
}

void save_capture_with_metadata(const fs::path& image, const Json& metadata, const std::function<void()>& save_image) {
    const auto sidecar = fs::path(image).replace_extension(L".json");
    write_capture_json(sidecar, metadata);
    try {
        save_image();
    } catch (...) {
        DeleteFileW(sidecar.c_str());
        throw;
    }
}

void save_sheet_with_metadata(const fs::path& sheet, const Json& material, Json frames,
                              const std::function<void()>& save_images, const fs::path& model, ModelShaderProfile profile, Json vehicle) {
    for (const auto& frame : frames.items()) {
        // Only named comparisons have separate full-resolution images. These
        // sidecars are still inside the comparison's private staging directory.
        if (const auto* image = frame.optional_string("image")) {
            auto path = sheet.parent_path() / fs::u8path(*image);
            write_capture_json(path.replace_extension(L".json"), frame);
        }
    }
    auto metadata = Json::Object();
    metadata.set("schemaVersion", Json::Integer(1));
    metadata.set("image", Json::String(filename_utf8(sheet)));
    if (!model.empty()) {
        const auto path = model.u8string();
        metadata.set("model", Json::String(std::string(path.begin(), path.end())));
        metadata.set("modelShaderProfile", Json::String(shader_profile_name(profile)));
        metadata.set("mirrorX", Json::Bool(profile==ModelShaderProfile::Vehicle));
    }
    if(!vehicle.is_null())metadata.set("vehicleMotion",std::move(vehicle));
    metadata.set("material", material);
    metadata.set("frames", std::move(frames));
    save_capture_with_metadata(sheet, metadata, save_images);
}
}
