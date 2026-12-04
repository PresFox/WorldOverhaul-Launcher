#include "../tree_catalogue.h"
#include "../../NativeSupport/core/json.h"

#include <fstream>
#include <iostream>
#include <set>
#include <stdexcept>
#include <string>
#include <windows.h>

namespace fs = std::filesystem;

namespace {
std::string read(const fs::path& path) {
    std::ifstream in(path, std::ios::binary);
    if (!in) throw std::runtime_error("cannot read " + path.string());
    return {std::istreambuf_iterator<char>(in), {}};
}

void write(const fs::path& path, const std::string& contents) {
    std::ofstream out(path, std::ios::binary | std::ios::trunc);
    out.write(contents.data(), static_cast<std::streamsize>(contents.size()));
    if (!out) throw std::runtime_error("cannot write " + path.string());
}

void require(bool condition, const char* message) {
    if (!condition) throw std::runtime_error(message);
}

template<class F> void must_reject(F&& action, const char* message) {
    bool rejected = false;
    try { action(); } catch (const std::exception&) { rejected = true; }
    require(rejected, message);
}
}

int wmain(int argc, wchar_t** argv) {
    if (argc != 2) {
        std::wcerr << L"usage: native_viewer_tree_catalogue_tests <tester-game-root>\n";
        return 2;
    }
    fs::path test_root;
    try {
        const fs::path game_root = fs::canonical(argv[1]);
        const fs::path catalogue = game_root / L"WorldOverhaul/vfx/core/trees/trees.json";
        const fs::path media = game_root / L"media_soviet";
        require(fs::is_regular_file(catalogue), "tester trees.json is missing");
        const auto catalogue_before = read(catalogue);
        const auto white = media / L"trees/white.dds";
        const auto white_before = read(white);
        const auto representative_model = media / L"trees/afghan_leaved1a.nmf";
        const auto model_before = read(representative_model);

        test_root = game_root / (L"WorldOverhaul/cache/nv-trees/test-" + std::to_wstring(GetCurrentProcessId()));
        fs::create_directories(test_root);
        const fs::path output = test_root / L"prepared";
        const auto prepared = native_viewer::prepare_tree_catalogue(game_root, catalogue, output);
        world_overhaul::core::json::Json document;
        std::string error;
        auto catalogue_json = catalogue_before;
        if (catalogue_json.starts_with("\xef\xbb\xbf")) catalogue_json.erase(0, 3);
        require(world_overhaul::core::json::ParseJson(catalogue_json, document, error),
            "fixture tree catalogue is invalid JSON");
        const auto* entries = document.Find("trees");
        require(entries && entries->IsArray() && !entries->Items().empty(), "fixture has no trees");
        require(prepared.types.size() == entries->Items().size(), "not all fixture tree entries were prepared");
        require(prepared.types_file == output / L"types.ini", "unexpected generated INI path");
        require(prepared.empty_instances_file == output / L"empty.bin", "unexpected empty instances path");
        require(!prepared.engine_types_path.empty() && !prepared.engine_instances_path.empty(), "missing engine paths");
        require(prepared.copied_billboards > 0, "no native billboard textures were staged");
        require(read(prepared.types_file).find("$END\n") != std::string::npos, "generated native INI lacks $END");
        require(read(prepared.empty_instances_file) == std::string(8, '\0'), "empty native instances file is not an empty header");
        require(fs::is_regular_file(output / L"white.dds"), "white billboard fallback was not staged");
        std::set<std::int64_t> ids;
        for (const auto& type : prepared.types) require(ids.insert(type.id).second, "duplicate ID in prepared types");

        const fs::path malformed = test_root / L"malformed.json";
        write(malformed, "{\"trees\":[");
        must_reject([&] { (void)native_viewer::prepare_tree_catalogue(game_root, malformed, test_root / L"malformed-out"); },
            "malformed JSON was accepted");

        auto missing_asset_json = catalogue_before;
        const auto existing = missing_asset_json.find("trees/afghan_leaved1a.nmf");
        require(existing != std::string::npos, "test catalogue no longer has the expected first model");
        missing_asset_json.replace(existing, std::string("trees/afghan_leaved1a.nmf").size(), "trees/not-present.nmf");
        const fs::path missing_asset = test_root / L"missing-asset.json";
        write(missing_asset, missing_asset_json);
        must_reject([&] { (void)native_viewer::prepare_tree_catalogue(game_root, missing_asset, test_root / L"missing-out"); },
            "missing native model was accepted");

        const fs::path duplicate_id = test_root / L"duplicate-id.json";
        auto duplicate_json = catalogue_before;
        const auto second_id = duplicate_json.find("\"id\": 2");
        require(second_id != std::string::npos, "test catalogue no longer has ID 2");
        duplicate_json.replace(second_id, std::string("\"id\": 2").size(), "\"id\": 1");
        write(duplicate_id, duplicate_json);
        must_reject([&] { (void)native_viewer::prepare_tree_catalogue(game_root, duplicate_id, test_root / L"duplicate-out"); },
            "duplicate tree ID was accepted");

        must_reject([&] { (void)native_viewer::prepare_tree_catalogue(game_root, catalogue, game_root / L"WorldOverhaul/cache"); },
            "cache root itself was accepted instead of a private subdirectory");

        require(read(catalogue) == catalogue_before, "source catalogue was modified");
        require(read(white) == white_before, "source white billboard was modified");
        require(read(representative_model) == model_before, "source native model was modified");
        std::wcout << L"PASS native trees=" << prepared.types.size() << L" copied_billboards=" << prepared.copied_billboards << L"\n";
        fs::remove_all(test_root);
        return 0;
    } catch (const std::exception& error) {
        std::cerr << error.what() << '\n';
        if (!test_root.empty()) {
            std::error_code ignored;
            fs::remove_all(test_root, ignored);
        }
        return 1;
    }
}
