#include "core_effects.h"
#include "world_light_layout.h"

#include <windows.h>
#include <bcrypt.h>
#include <d3dcompiler.h>
#include <wrl/client.h>

#include <algorithm>
#include <array>
#include <charconv>
#include <fstream>
#include <iostream>
#include <sstream>

namespace native_viewer {
namespace {

namespace fs = std::filesystem;

constexpr std::string_view road_name = "world_overhaul_road.ini";
constexpr auto stock_road_name = "default_road.ini";
constexpr std::string_view road_marker = "//#include \"wo_world_light.hlsli\"";

// Core's World Lights technical guide, section 2. The verified engine build
// fixes the C3D effect and device layouts used when publishing light variables.
constexpr std::string_view engine_hash = "3cda80ab81ba3f30acfb972c3c71caf460fdc618548f9f87e88d0aab2b96fa26";
constexpr std::string_view building_body_hash = "1492f184818ce5a5be551e463e356d645390c092b7a654710496420cc21b2bc3";
struct StockEffect {
    std::string_view name;
    std::string_view binary_hash;
    std::string_view source_hash;
};
constexpr StockEffect stock_effects[] = {
    {"default_perpixel.ini", "0e35562d8b68c94871c1f1569e3ea576b868a8e7514cb79d0a7f26fac73b07b7", {}},
    {"default_perpixel2.ini", "b4c81c09c2b4cc67836846e3fb98b91aca3531a3a3326acebe2a5c02ebfcd6c2",
     "d05e4314dec20f2adb9e4c28a79a98e774baed1ce290e48a649c3be043c394a7"},
    {"default_trees.ini", "bcc2d41b656aaa797eb825f1d1743b26a5c90508149306790eb9658d23e8e2f0", {}},
    {"default_grass.ini", "83d3e84bf02453719d42929fd4bca332a46b284aa172b7ad801f070edf8608b3", {}},
    {"default_terrain.ini", "1314b510ee1cfb44dafadfe0490c34a53232f65517b50ab94cdeb5b167c8534b", {}},
    {"default_terrain_old.ini", "cc314cbae6746ed4b7c2a82d8273c257e55a76061d792c42c96d046791966f8e",
     "46fc511f20af0fecab4a10eb50a17bf6d86f0ae2cc03953d71bf2d75307a2752"},
    {"default_water.ini", "25ae4105e4de01b30c2b4d6eb9b2e2129ff6cf4858184787185d51e97bd084c4", {}},
};

std::string read_file(const fs::path& file) {
    std::ifstream input(file, std::ios::binary | std::ios::ate);
    const std::streamoff size = input.tellg();
    if (size <= 0 || size > 16 * 1024 * 1024) return {};
    std::string bytes(static_cast<std::size_t>(size), '\0');
    input.seekg(0);
    if (!input.read(bytes.data(), static_cast<std::streamsize>(bytes.size()))) return {};
    return bytes;
}

bool matches_hash(const fs::path& file, std::string_view expected) {
    auto bytes = read_file(file);
    if (bytes.empty()) return false;
    std::array<unsigned char, 32> digest{};
    BCRYPT_ALG_HANDLE sha256{};
    if (BCryptOpenAlgorithmProvider(&sha256, BCRYPT_SHA256_ALGORITHM, nullptr, 0) < 0) return false;
    const auto result = BCryptHash(sha256, nullptr, 0, reinterpret_cast<PUCHAR>(bytes.data()),
                                   static_cast<ULONG>(bytes.size()), digest.data(),
                                   static_cast<ULONG>(digest.size()));
    BCryptCloseAlgorithmProvider(sha256, 0);
    if (result < 0) return false;
    constexpr char hex[] = "0123456789abcdef";
    std::string actual;
    actual.reserve(digest.size() * 2);
    for (const auto byte : digest) {
        actual.push_back(hex[byte >> 4]);
        actual.push_back(hex[byte & 15]);
    }
    return actual == expected;
}

std::string c3d_name(const fs::path& shader_directory, const fs::path& text) {
    const auto relative = text.lexically_normal().lexically_relative(shader_directory.lexically_normal());
    const auto name = relative.generic_u8string();
    if (relative.empty() || relative.is_absolute() || name.size() >= 128 ||
        !std::all_of(name.begin(), name.end(), [](char8_t ch) { return ch >= 32 && ch < 127; }))
        return {};
    return {name.begin(), name.end()};
}

std::optional<fs::file_time_type> last_write(const fs::path& path) {
    std::error_code error;
    const auto time = fs::last_write_time(path, error);
    if (error) return {};
    return time;
}

bool has_light_variables(std::string_view bytes, bool compiled) {
    if (compiled && !bytes.starts_with("\x01\x20\xff\xfe")) return false; // fx_5_0 effect container
    for (std::string_view name : {"WL_Grid", "WL_State", "WLLightTex", "WLGridTex", "WLAtlasTex"}) {
        if (compiled) {
            auto variable = std::string(name);
            variable.push_back('\0');
            if (bytes.find(variable) == std::string_view::npos) return false;
        } else if (bytes.find(name) == std::string_view::npos) return false;
    }
    return true;
}

bool current_core_road(std::string_view staged, std::string_view installed) {
    std::size_t begin = 0;
    while (begin < installed.size()) {
        const auto newline = installed.find('\n', begin);
        const auto end = newline == std::string_view::npos ? installed.size() : newline;
        auto line = installed.substr(begin, end - begin);
        const auto first = line.find_first_not_of(" \t\r");
        const auto last = line.find_last_not_of(" \t\r");
        if (first != std::string_view::npos && line.substr(first, last - first + 1) == road_marker) {
            // Core preserves the installed road text outside the one marker line.
            const auto prefix = installed.substr(0, begin);
            const auto suffix = installed.substr(std::min(end + 1, installed.size()));
            return staged.size() > installed.size() && staged.starts_with(prefix) && staged.ends_with(suffix) &&
                   staged.substr(begin).starts_with("#define WO_WORLD_LIGHT 1");
        }
        begin = end + 1;
    }
    return false;
}

bool compile_effect(std::string_view bytes, const fs::path& destination) {
    if (bytes.empty()) return false;
    Microsoft::WRL::ComPtr<ID3DBlob> effect;
    Microsoft::WRL::ComPtr<ID3DBlob> errors;
    if (FAILED(D3DCompile(bytes.data(), bytes.size(), nullptr, nullptr, D3D_COMPILE_STANDARD_FILE_INCLUDE,
                          nullptr, "fx_5_0", 0, 0, effect.GetAddressOf(), &errors)) || !effect) {
        if (errors) std::cerr << static_cast<const char*>(errors->GetBufferPointer()) << '\n';
        return false;
    }

    auto binary = destination;
    binary += L"x";
    auto temporary = binary;
    temporary += L".tmp";
    std::ofstream output(temporary, std::ios::binary | std::ios::trunc);
    output.write(static_cast<const char*>(effect->GetBufferPointer()),
                 static_cast<std::streamsize>(effect->GetBufferSize()));
    output.close();
    if (output && MoveFileExW(temporary.c_str(), binary.c_str(), MOVEFILE_REPLACE_EXISTING)) return true;
    std::error_code ignored;
    fs::remove(temporary, ignored);
    return false;
}

} // namespace

std::string stage_flow_effect(const fs::path& directory, std::string_view source) {
    const auto file = directory / "flowing_water.ini";
    auto name = c3d_name(fs::current_path() / "media_soviet/shaders_d3d11", file);
    // The directory is private to this process. A resize or scene reload uses
    // the same embedded source and can reuse the atomically published effect.
    auto binary = file;
    binary += L"x";
    if (name.empty() || (!fs::is_regular_file(binary) && !compile_effect(source, file)))
        throw std::runtime_error("Cannot prepare the miningOverhaul flowing water effect");
    return name;
}

std::optional<unsigned> world_light_shader_contract(std::string_view text) {
    // Core guide 4.6. Only the road has WO_WORLD_LIGHT 1. The contract
    // directive may be anywhere in a composed receiver, including before the block.
    constexpr std::string_view marker = "WO_WORLD_LIGHT_CONTRACT";
    std::optional<unsigned> declared;
    for (auto at = text.find(marker); at != text.npos; at = text.find(marker, at + marker.size())) {
        const auto start = text.rfind('\n', at);
        const auto begin = start == text.npos ? 0 : start + 1;
        std::istringstream line{std::string(text.substr(begin, text.find('\n', at) - begin))};
        char hash{};
        std::string directive, name, value, extra;
        if (!(line >> hash >> directive >> name) || hash != '#' || directive != "define" || name != marker)
            continue;
        if (declared || !(line >> value) || line >> extra) return std::nullopt;
        unsigned version{};
        const auto parsed = std::from_chars(value.data(), value.data() + value.size(), version);
        if (parsed.ec != std::errc{} || parsed.ptr != value.data() + value.size()) return std::nullopt;
        declared = version;
    }
    return declared;
}

void CoreEffects::initialize(const fs::path& game_root, const fs::path& private_directory) {
    lit_effects_.clear();
    rejected_.clear();
    unlit_road_.reset();
    shader_directory_ = game_root / L"media_soviet/shaders_d3d11";
    const auto world_overhaul = game_root / L"WorldOverhaul";
    const auto core_cache = world_overhaul / L"cache/core";
    installed_road_ = world_overhaul / L"vfx/infrastructure/shaders" / road_name;
    private_road_ = private_directory / L"road-unlit.ini";

    // A stock game has no Core cache. Only report an attempted substitution
    // if the installation actually supplied a shader or its compiled half.
    const auto candidate = [&](std::string_view name, const fs::path& text) {
        auto binary = text;
        binary += L"x";
        if (last_write(text) || last_write(binary)) rejected_.emplace(name);
    };
    for (const auto& stock : stock_effects)
        candidate(stock.name, core_cache / L"shaders/core" / ("wo_" + std::string(stock.name)));
    candidate(road_name, core_cache / L"shaders/infrastructure" / road_name);

    const auto add_effect = [&](std::string_view game_name, const fs::path& text, const auto& is_current) {
        auto name = c3d_name(shader_directory_, text);
        if (name.empty()) return;
        auto binary = text;
        binary += L"x";
        const auto text_time = last_write(text);
        const auto binary_time = last_write(binary);
        if (!text_time || !binary_time || *binary_time < *text_time) return;
        const auto staged = read_file(text);
        if (!has_light_variables(staged, false) || !is_current(staged)) return;
        const auto contract = world_light_shader_contract(staged);
        if (contract != world_light_row_contract) {
            std::cerr << "World lights disabled for " << game_name << " (shader contract "
                      << (contract ? std::to_string(*contract) : "invalid")
                      << ", viewer rows " << world_light_row_contract << ")\n";
            return;
        }
        if (!has_light_variables(read_file(binary), true) ||
            text_time != last_write(text) || binary_time != last_write(binary)) return;
        rejected_.erase(std::string(game_name));
        lit_effects_.emplace(game_name, StagedEffect{std::move(name), text, std::move(binary), *text_time, *binary_time});
    };

    if (matches_hash(game_root / L"C3DDLL64.dll", engine_hash)) {
        const bool building_body_matches = matches_hash(shader_directory_ / L"default_perpixel_body.ini", building_body_hash);
        for (const auto& stock : stock_effects) {
            if (stock.name.starts_with("default_perpixel") && !building_body_matches) continue;
            const auto stock_source = shader_directory_ / stock.name;
            if ((!stock.source_hash.empty() && !matches_hash(stock_source, stock.source_hash)) ||
                !matches_hash(shader_directory_ / (std::string(stock.name) + "x"), stock.binary_hash)) continue;
            const auto core_name = "wo_" + std::string(stock.name);
            add_effect(stock.name, core_cache / L"shaders/core" / core_name, [&](std::string_view staged) {
                return staged == read_file(core_cache / L"world_light" / core_name);
            });
        }
        add_effect(road_name, core_cache / L"shaders/infrastructure" / road_name, [&](std::string_view staged) {
            return current_core_road(staged, read_file(installed_road_));
        });
    }
}

std::string CoreEffects::resolve(std::string_view game_name) const {
    if (lit(game_name)) return lit_effects_.find(game_name)->second.name;
    return fallback(game_name);
}

std::string CoreEffects::fallback(std::string_view game_name) const {
    if (game_name != road_name) return std::string(game_name);
    if (!unlit_road_) {
        auto name = c3d_name(shader_directory_, private_road_);
        if (!name.empty() && compile_effect(read_file(installed_road_), private_road_)) unlit_road_ = std::move(name);
        else unlit_road_ = stock_road_name;
    }
    return *unlit_road_;
}

bool CoreEffects::lit(std::string_view game_name) const {
    const auto found = lit_effects_.find(game_name);
    if (found == lit_effects_.end()) return false;
    const auto& effect = found->second;
    // Core can replace its cache while the viewer process is open. Only use
    // the same pair that passed validation at initialization.
    return last_write(effect.text) == effect.text_time && last_write(effect.binary) == effect.binary_time;
}

} // namespace native_viewer
