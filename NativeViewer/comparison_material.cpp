#include "comparison_material.h"

namespace native_viewer {
namespace {
using updater::Json;
namespace fs = std::filesystem;

Json asset_filename(const Json& asset, const fs::path& game_root) {
    const auto* name = asset.optional_string("sourceFile");
    if (!name || name->empty()) return asset.at("nativeFileName");
    auto path = fs::path(std::u8string(name->begin(), name->end())).lexically_normal();
    const auto within_game = path.lexically_relative(game_root.lexically_normal());
    if (!within_game.empty() && *within_game.begin() != L"..") {
        // Infrastructure's C3D asset root is media_soviet. The viewer stages
        // short MTL/DDS aliases, but comparisons identify the source asset.
        path = path.lexically_relative(game_root.lexically_normal() / L"media_soviet");
    }
    const auto spelling = path.generic_u8string();
    return Json::String(std::string(spelling.begin(), spelling.end()));
}
}

Json comparison_material(const Json& material, const std::string& card, const fs::path& game_root,
                         std::optional<ComparisonToolIdentity> identity) {
    auto entry = Json::Object();
    entry.set("native", material.at("native"));
    entry.set("file", asset_filename(material, game_root));
    entry.set("submaterialCount", material.at("submaterialCount"));
    entry.set("submaterials", material.at("submaterialNames"));
    entry.set("diffuse", material.at("diffuseColor"));
    entry.set("ambient", material.at("ambientColor"));
    entry.set("specular", material.at("specularColor"));
    entry.set("specularPower", material.at("specularPower"));
    auto textures = Json::Array();
    for (const auto& slot : material.at("slots").items()) {
        // Diagnostics' comparison reader exports occupied slots 0 through 39.
        // The viewer's detailed sidecar retains all 41 native material slots.
        if (!slot.at("bound").as_bool() || slot.at("slot").as_int64() >= 40) continue;
        auto texture = Json::Object();
        texture.set("slot", slot.at("slot"));
        texture.set("file", asset_filename(slot, game_root));
        texture.set("format", slot.at("c3dFormat"));
        texture.set("width", slot.at("c3dWidth"));
        texture.set("height", slot.at("c3dHeight"));
        texture.set("widthInMemory", slot.at("c3dWidthInMemory"));
        texture.set("heightInMemory", slot.at("c3dHeightInMemory"));
        texture.set("native", slot.at("native"));
        textures.push(std::move(texture));
    }
    entry.set("textures", std::move(textures));
    entry.set("customFloats", material.at("customFloatEntries"));
    auto materials = Json::Array();
    // The material under test is shared by the two outer lanes.
    materials.push(std::move(entry));
    auto result = Json::Object();
    result.set("card", Json::String(card));
    result.set("lookup", Json::String("viewer.road.materials"));
    result.set("manager", Json::Integer(identity ? identity->manager : 0));
    result.set("main", identity ? Json::Integer(identity->main) : Json::Null());
    result.set("sub", identity ? Json::Integer(identity->sub) : Json::Null());
    result.set("materials", std::move(materials));
    return result;
}
}
