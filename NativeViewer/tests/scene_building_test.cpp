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
        "materialemissive 'material/emissive.mtl' # first skin\n"
        "MATERIAL material/alternate.mtl\n"
        "MATERIALEMISSIVE material/alternate_emissive.mtl\n"
        "MODELEMISSIVE model/emissive.nmf\n"
        "LIGHT -3.5 5.25 -15 12\n"
        "Light_RGB\t-33 6.5 29.5 4 1 0.5 0.25 // sign\n"
        "LIGHT_RGB 1 2 3 4 1 0.5\n"
        "LIGHT 1 2 3 -4\n"
        "LIGHT_RGB 1 2 3 4 2 0.5 0.25\n"
        "LIGHT 1 2 3 4 5\n"
        "PLANESHADOW\nEND\n");
    write_file(definition / "building.ini", "$NAME 1\n");
    write_file(definition / "model/main.nmf");
    write_file(definition / "model/lod.nmf");
    write_file(definition / "model/lod2.nmf");
    write_file(definition / "model/emissive.nmf");
    write_file(definition / "material/main.mtl");
    write_file(definition / "material/emissive.mtl");
    write_file(definition / "material/alternate.mtl");
    write_file(definition / "material/alternate_emissive.mtl");

    std::vector<native_viewer::SceneBuildingLight> lights;
    const auto instances = native_viewer::read_scene_building(root,
        fs::path("media_soviet/cwc/buildings/sample/renderconfig.ini"), "sample-7", &lights);
    assert(instances.size() == 1);
    const auto& instance = instances.front();
    assert(instance.id == "sample-7:main");
    assert(normal(instance.model) == normal(definition / "model/main.nmf"));
    assert(normal(instance.material) == normal(definition / "material/main.mtl"));
    assert(normal(instance.emissive_model) == normal(definition / "model/emissive.nmf"));
    assert(normal(instance.emissive_material) == normal(definition / "material/emissive.mtl"));
    for (const auto& seasonal : instance.seasonal_materials)
        assert(normal(seasonal) == normal(definition / "material/main.mtl"));
    assert(normal(instance.building_definition) == normal(definition / "building.ini"));
    assert(instance.position.x == 0 && instance.position.y == 0 && instance.position.z == 0);
    assert(instance.rotation.x == 0 && instance.rotation.y == 0 && instance.rotation.z == 0);
    assert(instance.scale == 1);
    assert(lights.size() == 2);
    const auto& white = lights[0];
    assert(white.x == -3.5f && white.y == 5.25f && white.z == -15 && white.radius == 12);
    assert(white.red == 1 && white.green == 1 && white.blue == 1);
    const auto& colored = lights[1];
    assert(!white.colored && colored.colored);
    assert(colored.x == -33 && colored.y == 6.5f && colored.z == 29.5f && colored.radius == 4);
    assert(colored.red == 1 && colored.green == 0.5f && colored.blue == 0.25f);
    fs::remove_all(root, ec);
}

void test_optional_night_assets() {
    const auto root = unique_folder();
    std::error_code ec;
    const auto definition = root / "media_soviet/buildings/sample";
    const auto config = definition / "renderconfig.ini";
    const std::string principal = "MODEL main.nmf\nMATERIAL main.mtl\n";
    write_file(definition / "main.nmf");
    write_file(definition / "main.mtl");
    write_file(definition / "emissive.mtl");

    const auto check_unlit = [&](const std::string& extra) {
        write_file(config, principal + extra);
        std::vector<native_viewer::SceneBuildingLight> lights(1);
        const auto instances = native_viewer::read_scene_building(root, config, "sample", &lights);
        assert(instances.size() == 1);
        assert(normal(instances.front().model) == normal(definition / "main.nmf"));
        assert(normal(instances.front().material) == normal(definition / "main.mtl"));
        assert(instances.front().emissive_model.empty());
        assert(instances.front().emissive_material.empty());
        assert(lights.empty());
    };
    check_unlit("");
    check_unlit("MATERIALEMISSIVE absent.mtl\n");
    check_unlit("MATERIALEMISSIVE emissive.mtl\nMODELEMISSIVE absent.nmf\n");
    check_unlit("MATERIAL alternate.mtl\nMATERIALEMISSIVE emissive.mtl\n");

    write_file(config, principal + "MATERIALEMISSIVE emissive.mtl\n");
    const auto instances = native_viewer::read_scene_building(root, config, "sample");
    assert(instances.size() == 1);
    assert(instances.front().emissive_model.empty());
    assert(normal(instances.front().emissive_material) == normal(definition / "emissive.mtl"));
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
    assert(instance.emissive_model.empty());
    assert(normal(instance.emissive_material) == media / "buildings/kiosk_food_e.mtl");
}

} // namespace

int main(int argc, char** argv) {
    test_isolated_renderconfig();
    test_optional_night_assets();
    test_missing_principal_material_is_reported();
    if (argc == 2) test_real_cwc_kiosk(fs::u8path(argv[1]));
    else if (argc > 2) throw std::invalid_argument("Usage: scene_building_tests [game-root]");
    std::cout << "NativeViewer building scene tests passed\n";
}
