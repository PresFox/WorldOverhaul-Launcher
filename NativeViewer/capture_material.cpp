#include "capture_material.h"
#include "engine_host.h"
#include <d3d11.h>
#include <wrl/client.h>
#include <cmath>
#include <cstdio>
#include <cstring>

namespace native_viewer {
namespace {
using updater::Json;
using Microsoft::WRL::ComPtr;

std::string utf8_path(const std::filesystem::path& path) {
    const auto bytes = path.u8string();
    return {bytes.begin(), bytes.end()};
}

Json native_name(const char* name) {
    if (!name) return Json::Null();
    if (!*name || MultiByteToWideChar(CP_UTF8, MB_ERR_INVALID_CHARS, name, -1, nullptr, 0))
        return Json::String(name);
    // Native char filenames can come from a legacy Windows code page.
    const int count = MultiByteToWideChar(CP_ACP, 0, name, -1, nullptr, 0);
    if (!count) return Json::Null();
    std::wstring wide(count, L'\0');
    if (!MultiByteToWideChar(CP_ACP, 0, name, -1, wide.data(), count)) return Json::Null();
    wide.resize(count - 1);
    return Json::String(utf8_path(wide));
}

Json number(float value) { return std::isfinite(value) ? Json::Number(value) : Json::Null(); }

Json native_address(const void* object) {
    char buffer[2 + sizeof(std::uintptr_t) * 2 + 1]{};
    std::snprintf(buffer, sizeof(buffer), "0x%llX",
        static_cast<unsigned long long>(reinterpret_cast<std::uintptr_t>(object)));
    return Json::String(buffer);
}

Json vector4(const std::array<float, 4>& values) {
    auto result = Json::Array();
    for (float value : values) result.push(number(value));
    return result;
}

Json custom_floats(const EngineHost& host, void* material, const std::set<std::string>& authored_names) {
    auto entries = Json::Array();
    const auto append = [&](const std::string& name, float value) {
        auto item = Json::Object();
        item.set("name", native_name(name.c_str()));
        item.set("value", number(value));
        entries.push(std::move(item));
    };
    const auto by_index = host.resolve<float(*)(void*, unsigned)>("?CustomFloatGet@C3D_MATERIAL@@QEAAMI@Z");
    const auto by_name = host.resolve<float(*)(void*, const char*)>("?CustomFloatGet@C3D_MATERIAL@@QEAAMPEBD@Z");
    // The exported getters have no count or name enumeration. The tester's
    // index getter reads float +4 in a 40-byte entry. The name getter uses
    // the vector's end at +0x218 and compares the name starting at entry +8.
    constexpr unsigned char index_body[]{0x4c,0x8b,0x41,0x18,0x8b,0xc2,0x48,0x8d,0x0c,0x80,
        0x49,0x8b,0x80,0x10,0x02,0x00,0x00,0xf3,0x0f,0x10,0x44,0xc8,0x04,0xc3};
    constexpr unsigned char vector_bounds[]{0x49,0x8b,0x8a,0x18,0x02,0x00,0x00,0x49,0x2b,0x8a,0x10,0x02,0x00,0x00};
    if (std::memcmp(reinterpret_cast<const void*>(by_index), index_body, sizeof(index_body)) == 0 &&
        std::memcmp(reinterpret_cast<const unsigned char*>(by_name) + 0x21, vector_bounds, sizeof(vector_bounds)) == 0) {
        const std::byte* selected{};
        std::memcpy(&selected, static_cast<const std::byte*>(material) + 0x18, sizeof(selected));
        if (selected) {
            std::uintptr_t begin{}, end{};
            std::memcpy(&begin, selected + 0x210, sizeof(begin));
            std::memcpy(&end, selected + 0x218, sizeof(end));
            constexpr unsigned stride = 40, name_offset = 8, max_entries = 256;
            if (begin == end) return entries;
            if (begin && end > begin && (end - begin) % stride == 0) {
                for (unsigned i = 0; i < max_entries && i < (end - begin) / stride; ++i) {
                    const auto* name = reinterpret_cast<const char*>(begin + i * stride + name_offset);
                    append(std::string(name, strnlen_s(name, stride - name_offset)), by_index(material, i));
                }
                return entries;
            }
        }
    }
    // On other C3D builds the public named getter still supplies real values.
    for (const auto& name : authored_names) append(name, by_name(material, name.c_str()));
    return entries;
}

// The numeric DXGI enum is always retained, including formats added in newer SDKs.
std::string format_name(DXGI_FORMAT format) {
#define CAPTURE_FORMAT(name) case DXGI_FORMAT_##name: return #name
    switch (format) {
        CAPTURE_FORMAT(UNKNOWN);
        CAPTURE_FORMAT(BC1_TYPELESS); CAPTURE_FORMAT(BC1_UNORM); CAPTURE_FORMAT(BC1_UNORM_SRGB);
        CAPTURE_FORMAT(BC2_TYPELESS); CAPTURE_FORMAT(BC2_UNORM); CAPTURE_FORMAT(BC2_UNORM_SRGB);
        CAPTURE_FORMAT(BC3_TYPELESS); CAPTURE_FORMAT(BC3_UNORM); CAPTURE_FORMAT(BC3_UNORM_SRGB);
        CAPTURE_FORMAT(BC4_TYPELESS); CAPTURE_FORMAT(BC4_UNORM); CAPTURE_FORMAT(BC4_SNORM);
        CAPTURE_FORMAT(BC5_TYPELESS); CAPTURE_FORMAT(BC5_UNORM); CAPTURE_FORMAT(BC5_SNORM);
        CAPTURE_FORMAT(BC6H_TYPELESS); CAPTURE_FORMAT(BC6H_UF16); CAPTURE_FORMAT(BC6H_SF16);
        CAPTURE_FORMAT(BC7_TYPELESS); CAPTURE_FORMAT(BC7_UNORM); CAPTURE_FORMAT(BC7_UNORM_SRGB);
        CAPTURE_FORMAT(R8_UNORM); CAPTURE_FORMAT(R8_TYPELESS); CAPTURE_FORMAT(A8_UNORM);
        CAPTURE_FORMAT(R8G8_UNORM); CAPTURE_FORMAT(R8G8_SNORM); CAPTURE_FORMAT(R8G8_TYPELESS);
        CAPTURE_FORMAT(R8G8B8A8_TYPELESS); CAPTURE_FORMAT(R8G8B8A8_UNORM); CAPTURE_FORMAT(R8G8B8A8_UNORM_SRGB);
        CAPTURE_FORMAT(B8G8R8A8_TYPELESS); CAPTURE_FORMAT(B8G8R8A8_UNORM); CAPTURE_FORMAT(B8G8R8A8_UNORM_SRGB);
        CAPTURE_FORMAT(B8G8R8X8_TYPELESS); CAPTURE_FORMAT(B8G8R8X8_UNORM); CAPTURE_FORMAT(B8G8R8X8_UNORM_SRGB);
        CAPTURE_FORMAT(R16_UNORM); CAPTURE_FORMAT(R16_FLOAT); CAPTURE_FORMAT(R16G16_FLOAT);
        CAPTURE_FORMAT(R16G16B16A16_FLOAT); CAPTURE_FORMAT(R16G16B16A16_UNORM); CAPTURE_FORMAT(R32_FLOAT);
        CAPTURE_FORMAT(B5G6R5_UNORM); CAPTURE_FORMAT(B5G5R5A1_UNORM); CAPTURE_FORMAT(B4G4R4A4_UNORM);
        default: return "DXGI " + std::to_string(static_cast<unsigned>(format));
    }
#undef CAPTURE_FORMAT
}

bool known_texture_view_layout(const EngineHost& host) {
    // C3DAPI_D3D11_TEXTURE::SetTexture (180018B70) passes this SRV to the shader
    // for 2D and cube textures. The narrower GetTextureResource only covers 2D.
    const auto set = reinterpret_cast<const unsigned char*>(GetProcAddress(host.module(),
        "?SetTexture@C3DAPI_D3D11_TEXTURE@@UEAAXIPEAVC3DAPI_SHADERS@@@Z"));
    constexpr unsigned char load_view[]{0x48, 0x8b, 0xab, 0x38, 0x01, 0x00, 0x00};
    return set && std::memcmp(set + 0x35, load_view, sizeof(load_view)) == 0 &&
           std::memcmp(set + 0x6e, load_view, sizeof(load_view)) == 0;
}

void add_resource_data(Json& result, const EngineHost& host, void* texture, int type, bool known_view) {
    auto* native_resource = host.resolve<ID3D11Resource*(*)(void*)>(
        "?GetTextureResource@C3DAPI_D3D11_TEXTURE@@QEAAPEAUID3D11Resource@@XZ")(texture);
    ComPtr<ID3D11Resource> resource(native_resource);
    if (known_view && (type == 1 || type == 2)) {
        ID3D11ShaderResourceView* view{};
        std::memcpy(&view, static_cast<const std::byte*>(texture) + 0x138, sizeof(view));
        result.set("hasShaderView", Json::Bool(view != nullptr));
        if (view) {
            D3D11_SHADER_RESOURCE_VIEW_DESC desc{};
            view->GetDesc(&desc);
            result.set("viewDxgiFormat", Json::Integer(desc.Format));
            result.set("viewFormatName", Json::String(format_name(desc.Format)));
            result.set("viewDimension", Json::Integer(desc.ViewDimension));
            if (!resource) view->GetResource(resource.GetAddressOf());
        }
    }
    result.set("hasResource", Json::Bool(resource.Get() != nullptr));
    if (!resource) return;
    D3D11_RESOURCE_DIMENSION dimension{};
    resource->GetType(&dimension);
    result.set("resourceDimension", Json::Integer(dimension));
    if (dimension != D3D11_RESOURCE_DIMENSION_TEXTURE2D) return;
    D3D11_TEXTURE2D_DESC desc{};
    static_cast<ID3D11Texture2D*>(resource.Get())->GetDesc(&desc);
    result.set("width", Json::Integer(desc.Width));
    result.set("height", Json::Integer(desc.Height));
    result.set("mipLevels", Json::Integer(desc.MipLevels));
    result.set("arraySize", Json::Integer(desc.ArraySize));
    result.set("dxgiFormat", Json::Integer(desc.Format));
    result.set("formatName", Json::String(format_name(desc.Format)));
    result.set("cube", Json::Bool((desc.MiscFlags & D3D11_RESOURCE_MISC_TEXTURECUBE) != 0));
    result.set("sampleCount", Json::Integer(desc.SampleDesc.Count));
    result.set("sampleQuality", Json::Integer(desc.SampleDesc.Quality));
    result.set("usage", Json::Integer(desc.Usage));
    result.set("bindFlags", Json::Integer(desc.BindFlags));
    result.set("cpuAccessFlags", Json::Integer(desc.CPUAccessFlags));
    result.set("miscFlags", Json::Integer(desc.MiscFlags));
}

Json capture_slot(const EngineHost& host, unsigned index, void* texture, const MaterialSlotSource& source, bool known_view) {
    auto result = Json::Object();
    result.set("slot", Json::Integer(index));
    result.set("bound", Json::Bool(texture != nullptr));
    if (!texture) return result;
    result.set("native", native_address(texture));
    auto text = [](const std::string& value) { return value.empty() ? Json::Null() : native_name(value.c_str()); };
    result.set("sourceFile", source.source_file.empty() ? Json::Null() : Json::String(utf8_path(source.source_file)));
    result.set("authoredToken", text(source.authored_token));
    result.set("authoredReference", text(source.authored_reference));
    result.set("loaderReference", text(source.loader_reference));
    result.set("fallback", Json::Bool(source.fallback));
    result.set("nativeFileName", native_name(host.resolve<const char*(*)(void*)>(
        "?GetTextureFileName@C3DAPI_TEXTURE@@QEAAPEADXZ")(texture)));
    const int type = host.resolve<int(*)(void*)>("?GetType@C3DAPI_TEXTURE@@QEAA?AW4_C3DTEXTURETYPE@@XZ")(texture);
    result.set("type", Json::Integer(type));
    // The file loader fills the C3D format for 2D textures only.
    result.set("c3dFormat", type == 1 ? Json::Integer(host.resolve<int(*)(void*)>(
        "?GetFormat@C3DAPI_TEXTURE@@QEAA?AW4_C3DFORMAT@@XZ")(texture)) : Json::Null());
    const auto dimension = [&](const char* getter) { return Json::Integer(host.resolve<unsigned(*)(void*)>(getter)(texture)); };
    result.set("c3dWidth", dimension("?GetTextureWidth@C3DAPI_TEXTURE@@QEAAIXZ"));
    result.set("c3dHeight", dimension("?GetTextureHeight@C3DAPI_TEXTURE@@QEAAIXZ"));
    // C3D leaves both *InMemory members uninitialized for file-loaded textures.
    // The D3D descriptor below supplies the allocated size for these resources.
    result.set("c3dWidthInMemory", Json::Null());
    result.set("c3dHeightInMemory", Json::Null());
    add_resource_data(result, host, texture, type, known_view);
    return result;
}
}

Json capture_material(const EngineHost& host, void* material, const std::filesystem::path& source_file,
                      const MaterialCaptureSources& sources) {
    auto result = Json::Object();
    result.set("native", native_address(material));
    result.set("sourceFile", Json::String(utf8_path(source_file)));
    result.set("nativeFileName", native_name(host.resolve<const char*(*)(void*)>(
        "?GetFileName@C3D_MATERIAL@@QEAAPEADXZ")(material)));
    result.set("submaterialIndex", Json::Integer(0)); // Selected by RoadLayer after Load.
    const unsigned count = host.resolve<unsigned(*)(void*)>("?GetNumSubMaterials@C3D_MATERIAL@@QEAAIXZ")(material);
    const auto ident = host.resolve<const char*(*)(void*, int)>("?GetSubMaterialIdent@C3D_MATERIAL@@QEAAPEADH@Z");
    auto names = Json::Array();
    for (unsigned index = 0; index < count && index < 64; ++index)
        names.push(native_name(ident(material, index)));
    result.set("submaterialName", names.items().at(0));
    result.set("submaterialNames", std::move(names));
    result.set("submaterialCount", Json::Integer(count));
    // x64 C3D returns C3DVECTOR4 through caller-owned storage in RDX.
    const auto color = [&](const char* getter) {
        std::array<float, 4> value{};
        host.resolve<float*(*)(void*, float*)>(getter)(material, value.data());
        return vector4(value);
    };
    result.set("diffuseColor", color("?GetDiffuseColor@C3D_MATERIAL@@QEAA?AVC3DVECTOR4@@XZ"));
    result.set("ambientColor", color("?GetAmbientColor@C3D_MATERIAL@@QEAA?AVC3DVECTOR4@@XZ"));
    result.set("specularColor", color("?GetSpecularColor@C3D_MATERIAL@@QEAA?AVC3DVECTOR4@@XZ"));
    result.set("specularPower", number(host.resolve<float(*)(void*)>("?GetSpecularPower@C3D_MATERIAL@@QEAAMXZ")(material)));
    auto entries = custom_floats(host, material, sources.custom_floats);
    auto floats = Json::Object();
    for (const auto& entry : entries.items()) {
        if (const auto* name = entry.optional_string("name")) floats.set(*name, entry.at("value"));
    }
    result.set("customFloats", std::move(floats));
    result.set("customFloatEntries", std::move(entries));
    auto vectors = Json::Object();
    for (const auto& key : sources.custom_vectors) {
        std::array<float, 4> value{};
        host.resolve<float*(*)(void*, float*, const char*)>(
            "?CustomVectorGet@C3D_MATERIAL@@QEAA?AVC3DVECTOR4@@PEBD@Z")(material, value.data(), key.c_str());
        vectors.set(native_name(key.c_str()).as_string(), vector4(value));
    }
    result.set("customVectors", std::move(vectors));
    auto slots = Json::Array();
    const auto get_texture = host.resolve<void*(*)(void*, unsigned)>(
        "?TextureGet@C3D_MATERIAL@@QEAAPEAVC3DAPI_TEXTURE@@I@Z");
    const bool known_view = known_texture_view_layout(host);
    for (unsigned i = 0; i < material_texture_slots; ++i)
        slots.push(capture_slot(host, i, get_texture(material, i), sources.slots[i], known_view));
    result.set("slots", std::move(slots));
    return result;
}
}
