#include "../citizen_preview.h"

#include <filesystem>
#include <fstream>
#include <iostream>
#include <set>
#include <stdexcept>

namespace fs = std::filesystem;
namespace {
void require(bool condition, const char* why) { if (!condition) throw std::runtime_error(why); }
void write(const fs::path& file, const std::string& text) {
    fs::create_directories(file.parent_path());
    std::ofstream out(file, std::ios::binary);
    out << text;
    if (!out) throw std::runtime_error("cannot write fixture");
}
void copy_fixture_asset(const fs::path& source, const fs::path& destination) {
    fs::create_directories(destination.parent_path());
    fs::copy_file(source, destination, fs::copy_options::overwrite_existing);
}
std::string read(const fs::path& source) {
    std::ifstream in(source, std::ios::binary);
    return {std::istreambuf_iterator<char>(in), {}};
}
}

int wmain(int argc, wchar_t** argv) {
    try {
        require(argc == 3, "usage: citizen_preview_test <tester-game-root> <isolated-fixture-root>");
        const auto tester = fs::canonical(argv[1]), fixture = fs::absolute(argv[2]);
        require(!fixture.has_filename() || fixture.filename() != L"SovietRepublic", "fixture cannot be tester root");
        const auto source = tester / "WorldOverhaul/vfx/core/citizens/citizens.json";
        const auto source_before = read(source);
        const auto media = fixture / "media_soviet", world = fixture / "WorldOverhaul";
        const auto local = world / "vfx/core/citizens";
        copy_fixture_asset(tester / "media_soviet/workers2/worker1.nmf", media / "native.nmf");
        copy_fixture_asset(tester / "media_soviet/workers2/worker2.nmf", local / "winter.nmf");
        copy_fixture_asset(tester / "media_soviet/workers2/workerin1.nmf", world / "custom/citizen/folder.nmf");
        for (const auto* file : {"root", "old", "mid", "late", "winter", "variant"}) {
            write(local / (std::string(file) + ".mtl"), "$SUBMATERIAL citizen\n$TEXTURE_MTL 0 skin.dds\n$END\n");
        }
        copy_fixture_asset(tester / "media_soviet/workers2/worker1.dds", local / "skin.dds");
        write(world / "custom/citizen/folder.mtl", "$SUBMATERIAL citizen\n$TEXTURE 0 native.dds\n$END\n");
        copy_fixture_asset(tester / "media_soviet/workers2/worker1.dds", media / "native.dds");
        const std::string models = R"("models":[
            {"id":"native","mesh":"native.nmf"},
            {"id":"winter","location":"local","mesh":"winter.nmf"},
            {"id":"folder","location":"folder","folder":"custom/citizen","mesh":"folder.nmf"}],)";
        const auto json_file = local / "citizens.json";
        write(json_file, "{" + models + R"("tree":{
            "looks":[{"model":"native","location":"local","materials":["root.mtl"]}],
            "era":{
              "OLD":{"looks":[{"model":"native","location":"local","materials":["old.mtl"]}],
                "season":{"WINTER":{"looks":[{"model":"winter","location":"local","materials":["winter.mtl"]}]}}},
              "MID":{"looks":[{"model":"native","location":"local","materials":["mid.mtl"]}]},
              "LATE":{"looks":[{"model":"folder","location":"folder","folder":"custom/citizen","materials":["folder.mtl"]}]}
            }}})");
        native_viewer::CitizenPreviewCatalogue catalogue(media, world);
        require(catalogue.usable(), "fixture catalogue unusable");
        const auto root = catalogue.select(L"default", 1, 42);
        const auto old = catalogue.select(L"old", 1, 42);
        const auto mid = catalogue.select(L"mid", 2, 42);
        const auto winter = catalogue.select(L"old", 3, 42);
        const auto late = catalogue.select(L"late", 1, 42);
        require(root && old && mid && winter && late, "era or season selection omitted valid look");
        require(root->material_path.filename() == "root.mtl", "default did not retain Core root semantics");
        require(old->material_path.filename() == "old.mtl", "Old material mismatch");
        require(mid->material_path.filename() == "mid.mtl", "Mid material mismatch");
        require(winter->model_id == "winter" && winter->material_path.filename() == "winter.mtl", "winter mesh/material mismatch");
        require(late->model_id == "folder" && late->mesh_path == world / "custom/citizen/folder.nmf", "folder root resolution mismatch");
        require(root->scale == .1f && winter->scale == .1f, "native citizen scale changed");
        const auto again = catalogue.select(L"old", 3, 42);
        require(again && again->mesh_path == winter->mesh_path && again->material_path == winter->material_path, "same seed not deterministic");
        require(!catalogue.select(L"invalid", 1, 42) && !catalogue.select(L"mid", 0, 42), "invalid viewing options accepted");

        // Core's usable-look fallback skips a missing texture dependency; no
        // unrelated outfit/material pairing is manufactured by the adapter.
        write(local / "winter.mtl", "$SUBMATERIAL citizen $TEXTURE_MTL 0 missing.dds $END");
        native_viewer::CitizenPreviewCatalogue missing_texture(media, world);
        const auto fallback = missing_texture.select(L"old", 3, 42);
        require(fallback && fallback->material_path.filename() == "old.mtl", "missing winter texture did not fall back to parent look");
        require(missing_texture.diagnostic_count() > 0, "missing dependency had no diagnostic");

        write(json_file, "{" + models + R"("tree":{"looks":[
            {"model":"native","location":"local","materials":["root.mtl","variant.mtl"],"weight":2},
            {"model":"folder","location":"folder","folder":"custom/citizen","materials":["folder.mtl"],"weight":1}]}})");
        native_viewer::CitizenPreviewCatalogue varied(media, world);
        std::set<std::string> variants;
        for (std::uint64_t seed = 0; seed < 80; ++seed) {
            const auto look = varied.select(L"mid", 1, seed);
            require(look.has_value(), "weighted look omitted");
            variants.insert(look->model_id + ":" + look->material_path.filename().string());
        }
        require(variants.size() == 3, "weighted model/material variation collapsed");

        write(json_file, "{" + models + R"("tree":{"looks":[
            {"model":"native","location":"local","materials":["skin.dds"]}]}})");
        const auto direct_texture = native_viewer::CitizenPreviewCatalogue(media, world).select(L"mid", 1, 17);
        require(direct_texture && direct_texture->material_is_texture && direct_texture->material_path.filename() == "skin.dds",
            "Core's direct DDS material reference was lost");

        write(json_file, R"({"models":[{"id":"escape","location":"local","mesh":"../outside.nmf"}],
          "tree":{"looks":[{"model":"escape","location":"local","materials":["root.mtl"]}]}})");
        require(!native_viewer::CitizenPreviewCatalogue(media, world).usable(), "escaped model path accepted");
        write(json_file, R"({"models":[],"tree":{},"tree":{}})");
        require(!native_viewer::CitizenPreviewCatalogue(media, world).usable(), "duplicate JSON member accepted");
        require(!native_viewer::CitizenPreviewCatalogue(media, world, local / "absent.json").usable(), "missing catalogue accepted");

        // The actual installed source is read only. Observe variety in every
        // viewing era and prove that winter changes at least one mesh as well
        // as the material, without pinning this test to catalogue row counts.
        native_viewer::CitizenPreviewCatalogue actual(tester / "media_soviet", tester / "WorldOverhaul");
        require(actual.usable(), "tester citizen catalogue unavailable");
        bool winter_mesh_changed = false;
        std::size_t actual_variants = 0;
        for (const auto* era : {L"default", L"old", L"mid", L"late"}) {
            std::set<std::string> looks;
            for (std::uint64_t seed = 0; seed < 80; ++seed) for (int season = 1; season <= 3; ++season) {
                const auto selected = actual.select(era, season, seed);
                require(selected.has_value(), "tester catalogue failed an era/season selection");
                require(fs::is_regular_file(selected->mesh_path) && fs::is_regular_file(selected->material_path), "tester look asset missing");
                looks.insert(selected->model_id + ":" + selected->material_path.string());
                if (season == 3) {
                    const auto summer = actual.select(era, 1, seed);
                    winter_mesh_changed |= summer && summer->mesh_path != selected->mesh_path;
                }
            }
            require(looks.size() > 5, "tester citizen variety too small");
            actual_variants += looks.size();
        }
        require(winter_mesh_changed, "tester winter only changed material, never model");
        require(read(source) == source_before, "tester catalogue was modified");
        std::cout << "PASS citizen preview: roots, era/season, weighted variety, deterministic seed, missing texture fallback, path/JSON refusal; actual_variants="
                  << actual_variants << " diagnostics=" << actual.diagnostic_count() << '\n';
        return 0;
    } catch (const std::exception& error) {
        std::cerr << "FAIL " << error.what() << '\n';
        return 1;
    }
}

