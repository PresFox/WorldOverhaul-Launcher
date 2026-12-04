#include "capture_weather.h"
#include "engine_host.h"
#include "enhanced_visuals.h"
#include <array>
#include <cmath>
#include <cstddef>
#include <cstdint>
#include <cstring>
#include <fstream>
#include <locale>
#include <sstream>
#include <string_view>
#include <type_traits>

namespace native_viewer {
namespace {
using updater::Json;

std::string path_text(const std::filesystem::path& path) {
    const auto utf8 = path.generic_u8string();
    return {utf8.begin(), utf8.end()};
}

Json number(float value) {
    return std::isfinite(value) ? Json::Number(value) : Json::Null();
}

Json vector_value(const std::array<float, 4>& values) {
    auto result = Json::Array();
    for (const float value : values) result.push(number(value));
    return result;
}

bool readable(const void* data, size_t length) {
    if (!data) return false;
    auto address = reinterpret_cast<uintptr_t>(data);
    while (length) {
        MEMORY_BASIC_INFORMATION region{};
        if (!VirtualQuery(reinterpret_cast<const void*>(address), &region, sizeof(region)) ||
            region.State != MEM_COMMIT || !region.Protect || (region.Protect & (PAGE_NOACCESS | PAGE_GUARD)) ||
            (region.Protect & 0xff) == PAGE_EXECUTE) return false;
        const size_t available = region.RegionSize - (address - reinterpret_cast<uintptr_t>(region.BaseAddress));
        if (length <= available) return true;
        length -= available;
        address += available;
    }
    return true;
}

bool verified_tables(HMODULE module) {
    // Use the same six export checks as Core camera/shot_state.cpp. Together they
    // witness both vector bounds, strides, name positions and numeric value offsets.
    using namespace std::literals::string_view_literals;
    const auto matches = [module](const char* method, size_t offset, std::string_view expected) {
        const auto fn = GetProcAddress(module, method);
        if (!fn) return false;
        const auto* p = reinterpret_cast<const std::byte*>(fn) + offset;
        return readable(p, expected.size()) && std::memcmp(p, expected.data(), expected.size()) == 0;
    };
    constexpr auto floats_named = "?CustomFloatGet@C3D_LIGHTING@@QEAAMPEBD@Z";
    constexpr auto vectors_named = "?CustomVectorGet@C3D_LIGHTING@@QEAA?AVC3DVECTOR4@@PEBD@Z";
    return matches("?CustomFloatGet@C3D_LIGHTING@@QEAAMI@Z", 0,
                   "\x8B\xC2\x48\x8D\x14\x80\x48\x8B\x81\xD0\x01\x00\x00\xF3\x0F\x10\x44\xD0\x04\xC3"sv) &&
           matches("?CustomVectorGet@C3D_LIGHTING@@QEAA?AVC3DVECTOR4@@I@Z", 0,
                   "\x41\x8B\xC0\x4C\x6B\xC0\x34\x48\x8B\x81\xB8\x01\x00\x00\x41\x0F\x10\x44\x00\x04"sv) &&
           matches(floats_named, 0x0a, "\x4C\x8B\x81\xD8\x01\x00\x00"sv) &&
           matches(floats_named, 0x50, "\x4A\x8D\x0C\x85\x01\x00\x00\x00\x49\x03\xC8\x4C\x8B\xC3\x49\x8D\x0C\xCA"sv) &&
           matches(vectors_named, 0x14, "\x4C\x8B\x89\xC0\x01\x00\x00"sv) &&
           matches(vectors_named, 0x60, "\x49\x6B\xC0\x34\x49\x8D\x49\x14"sv);
}

template<typename Value>
struct ShaderEntry {
    unsigned char enabled;
    Value value;
    char name[32];
};
static_assert(sizeof(ShaderEntry<float>) == 0x28 && sizeof(ShaderEntry<std::array<float, 4>>) == 0x34);

template<typename Value>
bool read_table(const void* lighting, size_t offset, Json& values, Json& disabled) {
    using Entry = ShaderEntry<Value>;
    std::array<uintptr_t, 2> bounds{};
    const auto* table = static_cast<const std::byte*>(lighting) + offset;
    if (!readable(table, sizeof(bounds))) return false;
    std::memcpy(bounds.data(), table, sizeof(bounds));
    if (bounds[0] == bounds[1]) return true;
    if (bounds[1] < bounds[0]) return false;
    const auto bytes = bounds[1] - bounds[0];
    if (bytes % sizeof(Entry) || bytes / sizeof(Entry) > 1024 ||
        !readable(reinterpret_cast<const void*>(bounds[0]), bytes)) return false;
    for (auto at = bounds[0]; at < bounds[1]; at += sizeof(Entry)) {
        Entry entry{};
        std::memcpy(&entry, reinterpret_cast<const void*>(at), sizeof(entry));
        std::string name;
        for (const unsigned char c : entry.name) {
            if (!c) break;
            name += c >= 32 && c < 127 ? static_cast<char>(c) : '?';
        }
        if (!entry.enabled) disabled.push(Json::String(std::move(name)));
        else if constexpr (std::is_same_v<Value, float>) values.set(std::move(name), number(entry.value));
        else values.set(std::move(name), vector_value(entry.value));
    }
    return true;
}

struct Endpoint {
    Json file = Json::Object();
    Json floats = Json::Object();
    Json vectors = Json::Object();
};

Endpoint endpoint(const EnhancedVisuals& visuals, const std::string& loaded_name) {
    Endpoint result;
    result.file.set("file", Json::String(loaded_name));
    if (loaded_name.empty()) return result;
    const auto loaded_path = (visuals.media_root() / std::filesystem::u8path(loaded_name)).lexically_normal();
    result.file.set("authoredFile", Json::String(path_text(visuals.weather_source_file(loaded_name))));
    std::ifstream input(loaded_path);
    result.file.set("fileReadable", Json::Bool(input.is_open()));
    if (!input) return result;

    Json fields = Json::Object();
    Json textures = Json::Object();
    std::string line;
    while (std::getline(input, line)) {
        std::istringstream row(line);
        row.imbue(std::locale::classic());
        std::string directive, name;
        if (!(row >> directive) || !directive.starts_with('$')) continue;
        if (directive == "$END") break;
        if (directive == "$CUSTOMFLOAT") {
            float value{};
            if (row >> name >> value) result.floats.set(name, number(value));
        } else if (directive == "$CUSTOMVECTOR") {
            std::array<float, 4> values{};
            if (row >> name >> values[0] >> values[1] >> values[2] >> values[3])
                result.vectors.set(name, vector_value(values));
        } else if (directive == "$TEXTURE" || directive == "$TEXTURE_NOMIP" || directive == "$TEXTURECUBE") {
            int slot{};
            std::string path;
            if (row >> name >> slot >> path) {
                auto texture = Json::Object();
                texture.set("type", Json::String(directive.substr(1)));
                texture.set("slot", Json::Integer(slot));
                texture.set("path", Json::String(path));
                textures.set(name, std::move(texture));
            }
        } else {
            // Retain the authored tokens, including string-valued FX/SFX directives.
            std::string values;
            if (std::getline(row >> std::ws, values) && !values.empty())
                fields.set(directive.substr(1), Json::String(std::move(values)));
        }
    }
    result.file.set("settings", std::move(fields));
    result.file.set("textures", std::move(textures));
    result.file.set("customFloats", result.floats);
    result.file.set("customVectors", result.vectors);
    return result;
}
}

updater::Json capture_weather(const EngineHost& host, void* active_lighting, const EnhancedVisuals& visuals,
                             const std::string& loaded_source, const std::string& loaded_destination, float fade) {
    auto from = endpoint(visuals, loaded_source);
    auto to = loaded_destination == loaded_source ? from : endpoint(visuals, loaded_destination);
    auto weather = Json::Object();
    weather.set("source", std::move(from.file));
    weather.set("destination", std::move(to.file));
    weather.set("fade", number(fade));
    auto result = Json::Object();
    result.set("weather", std::move(weather));
    if (!active_lighting) {
        result.set("shaderFloats", Json::Null());
        result.set("shaderVectors", Json::Null());
        result.set("shaderDisabled", Json::Null());
        result.set("shaderValueSource", Json::String("unavailable"));
        return result;
    }

    auto floats = Json::Object();
    auto vectors = Json::Object();
    auto disabled = Json::Array();
    if (verified_tables(host.module()) &&
        read_table<float>(active_lighting, 0x1d0, floats, disabled) &&
        read_table<std::array<float, 4>>(active_lighting, 0x1b8, vectors, disabled)) {
        result.set("shaderFloats", std::move(floats));
        result.set("shaderVectors", std::move(vectors));
        result.set("shaderDisabled", std::move(disabled));
        result.set("shaderValueSource", Json::String("nativeLightingTables"));
        return result;
    }

    // The public getters support other engine versions too, but do not report
    // entry enablement. Query only names declared by the active preset.
    using GetFloat = float(*)(void*, const char*);
    using GetVector = void*(*)(void*, std::array<float, 4>*, const char*);
    const auto get_float = reinterpret_cast<GetFloat>(GetProcAddress(host.module(), "?CustomFloatGet@C3D_LIGHTING@@QEAAMPEBD@Z"));
    const auto get_vector = reinterpret_cast<GetVector>(GetProcAddress(host.module(), "?CustomVectorGet@C3D_LIGHTING@@QEAA?AVC3DVECTOR4@@PEBD@Z"));
    if (!get_float || !get_vector) {
        result.set("shaderFloats", Json::Null());
        result.set("shaderVectors", Json::Null());
        result.set("shaderDisabled", Json::Null());
        result.set("shaderValueSource", Json::String("unavailable"));
        return result;
    }
    floats = Json::Object();
    vectors = Json::Object();
    for (const auto& entry : from.floats.members())
        floats.set(entry.first, number(get_float(active_lighting, entry.first.c_str())));
    for (const auto& entry : from.vectors.members()) {
        std::array<float, 4> v{};
        get_vector(active_lighting, &v, entry.first.c_str());
        vectors.set(entry.first, vector_value(v));
    }
    result.set("shaderFloats", std::move(floats));
    result.set("shaderVectors", std::move(vectors));
    result.set("shaderDisabled", Json::Null());
    result.set("shaderValueSource", Json::String("weatherNamesWithNativeGetters"));
    return result;
}
}
