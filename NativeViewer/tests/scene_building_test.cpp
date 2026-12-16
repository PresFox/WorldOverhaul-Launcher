#include "../scene_building.h"

#include <cassert>
#include <chrono>
#include <filesystem>
#include <fstream>
#include <iostream>
#include <stdexcept>
#include <string>

namespace fs = std::filesystem;

namespace {
fs::path unique_folder() {
    auto root=fs::temp_directory_path()/("wo-building-"+std::to_string(std::chrono::steady_clock::now().time_since_epoch().count()));
    if(!fs::create_directory(root))throw std::runtime_error("Cannot create building fixture directory");
    return root;
}

void write_file(const fs::path& path, const std::string& contents = "fixture\n") {
    fs::create_directories(path.parent_path());
    std::ofstream output(path, std::ios::binary);
    if (!output) throw std::runtime_error("Unable to create test fixture: " + path.string());
    output << contents;
}

fs::path normal(const fs::path& path) {
    return fs::absolute(path).lexically_normal();
}

void test_isolated_renderconfig() {
    const auto root = unique_folder();
    std::error_code ec;
    const auto definition = root / "media_soviet/cwc/buildings/sample";
    write_file(definition / "renderconfig.ini",
        "\xEF\xBB\xBF" "MODEL \"model/main.nmf\" ; primary\n"
        "MODEL_LOD model/lod.nmf 500\n"
        "MODEL_LOD2 model/lod2.nmf 1200\n"
        "MATERIAL material/main.mtl\n"
        "MATERIALEMISSIVE material/emissive.mtl\n"
        "MODELEMISSIVE model/emissive.nmf\n"
        "PLANESHADOW\nEND\n");
    write_file(definition / "building.ini", "$NAME 1\n");
    write_file(definition / "model/main.nmf");
    write_file(definition / "model/lod.nmf");
    write_file(definition / "model/lod2.nmf");
    write_file(definition / "model/emissive.nmf");
    write_file(definition / "material/main.mtl");
    write_file(definition / "material/emissive.mtl");

    const auto instances = native_viewer::read_scene_building(root,
        fs::path("media_soviet/cwc/buildings/sample/renderconfig.ini"), "sample-7");
    assert(instances.size() == 1);
    const auto& instance = instances.front();
    assert(instance.id == "sample-7:main");
    assert(normal(instance.model) == normal(definition / "model/main.nmf"));
    assert(normal(instance.material) == normal(definition / "material/main.mtl"));
    for (const auto& seasonal : instance.seasonal_materials)
        assert(normal(seasonal) == normal(definition / "material/main.mtl"));
    assert(normal(instance.building_definition) == normal(definition / "building.ini"));
    assert(instance.position.x == 0 && instance.position.y == 0 && instance.position.z == 0);
    assert(instance.rotation.x == 0 && instance.rotation.y == 0 && instance.rotation.z == 0);
    assert(instance.scale == 1);
    fs::remove_all(root, ec);
}

void test_missing_principal_material_is_reported() {
    const auto root = unique_folder();
    std::error_code ec;
    const auto definition = root / "media_soviet/buildings/missing";
    write_file(definition / "renderconfig.ini", "MODEL main.nmf\nMATERIAL absent.mtl\n");
    write_file(definition / "main.nmf");
    bool threw = false;
    try { (void)native_viewer::read_scene_building(root, definition / "renderconfig.ini", "missing"); }
    catch (const std::runtime_error&) { threw = true; }
    assert(threw);
    fs::remove_all(root, ec);
}

void test_real_cwc_kiosk(const fs::path& game_root) {
    const auto instances = native_viewer::read_scene_building(game_root,
        fs::path("media_soviet/cwc/buildings/kiosk_food_noheating/renderconfig.ini"), "kiosk");
    assert(instances.size() == 1);
    const auto& instance = instances.front();
    const auto media = normal(game_root / "media_soviet");
    assert(instance.id == "kiosk:kiosk_food");
    assert(normal(instance.model) == media / "buildings/kiosk_food.nmf");
    assert(normal(instance.material) == media / "buildings/kiosk_food.mtl");
    assert(normal(instance.building_definition) == media / "cwc/buildings/kiosk_food_noheating/building.ini");
    assert(fs::is_regular_file(media / "buildings/kiosk_food_e.mtl")); // Native emissive MTL is discovered but not drawn.
}

} // namespace

int main(int argc, char** argv) {
    test_isolated_renderconfig();
    test_missing_principal_material_is_reported();
    if (argc == 2) test_real_cwc_kiosk(fs::u8path(argv[1]));
    else if (argc > 2) throw std::invalid_argument("Usage: scene_building_tests [game-root]");
    std::cout << "NativeViewer building scene tests passed\n";
}
