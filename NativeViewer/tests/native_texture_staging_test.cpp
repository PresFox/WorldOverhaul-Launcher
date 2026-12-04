#include "native_texture_staging.h"
#include <chrono>
#include <fstream>
#include <iostream>
#include <iterator>
#include <set>

namespace {
namespace fs = std::filesystem;
void check(bool condition, const char* explanation) {
    if (!condition) throw std::runtime_error(explanation);
}
void write(const fs::path& path, const std::string& bytes) {
    fs::create_directories(path.parent_path());
    std::ofstream out(path, std::ios::binary);
    out.write(bytes.data(), static_cast<std::streamsize>(bytes.size()));
    check(static_cast<bool>(out), "Could not create texture fixture");
}
std::string read(const fs::path& path) {
    std::ifstream in(path, std::ios::binary);
    check(static_cast<bool>(in), "Could not read texture fixture");
    return {std::istreambuf_iterator<char>(in), std::istreambuf_iterator<char>()};
}
struct Fixture {
    fs::path root = fs::temp_directory_path() / ("wo-tex-test-" + std::to_string(
        std::chrono::steady_clock::now().time_since_epoch().count()));
    Fixture() { fs::create_directories(root / "staged"); }
    ~Fixture() { std::error_code ignored; fs::remove_all(root, ignored); }
};
}

int main() {
    try {
        Fixture fixture;
        const auto staging = fixture.root / "staged";
        const auto source_a = fixture.root / "a" / "shared.dds";
        const auto source_b = fixture.root / "b" / "shared.dds";
        const std::string bytes_a{"DDS \0\1\2\xFF\x80\n\r", 11};
        const std::string bytes_b{"DDS different\0data", 18};
        write(source_a, bytes_a);
        write(source_b, bytes_b);
        std::vector<fs::path> owned;
        std::map<fs::path, fs::path> staged;

        // The engine path resolver supplies the token. Exercise its exact
        // boundary without depending on the machine's temp/8.3 path lengths.
        const auto fits = [](const fs::path&) { return std::string(120, 'a'); };
        check(native_viewer::material_texture_path(source_a, staging, owned, staged, fits).size() == 120,
            "A token exactly at the limit should remain unchanged");
        check(owned.empty() && staged.empty() && fs::is_empty(staging),
            "A fitting token must not create private copies");

        const auto resolve = [&](const fs::path& path) {
            return path.parent_path() == staging ? path.filename().generic_string() : std::string(121, 'a');
        };
        const auto token_a = native_viewer::material_texture_path(source_a, staging, owned, staged, resolve);
        check(owned.size() == 1 && staged.size() == 1, "A long token should create one owned copy");
        const auto copy_a = staged.at(source_a);
        check(copy_a.parent_path() == staging && copy_a.extension() == ".dds", "Private copy escaped staging or changed type");
        check(token_a == copy_a.filename().generic_string(), "Returned token is not the resolved private copy");
        check(read(copy_a) == bytes_a && read(source_a) == bytes_a, "Texture bytes changed during staging");
        check(native_viewer::material_texture_path(source_a, staging, owned, staged, resolve) == token_a,
            "Repeated source should reuse the staged token");
        check(owned.size() == 1 && staged.size() == 1, "Repeated source created a duplicate private copy");

        // Different source directories can legitimately use the same basename.
        // Separate resolver types also share the process-wide allocation counter.
        const auto resolve_other = [&](const fs::path& path) {
            return path.parent_path() == staging ? path.filename().generic_string() : std::string(130, 'b');
        };
        native_viewer::material_texture_path(source_b, staging, owned, staged, resolve_other);
        const auto copy_b = staged.at(source_b);
        check(copy_a != copy_b && owned.size() == 2 && staged.size() == 2,
            "Same-basename sources collided");
        check(read(copy_a) == bytes_a && read(copy_b) == bytes_b && read(source_b) == bytes_b,
            "One staged texture overwrote another source's bytes");

        // The helper does not remove textures while a native material may still
        // be using them. All copied paths remain available to caller cleanup.
        check(fs::exists(copy_a) && fs::exists(copy_b), "Staged textures did not survive helper return");
        const auto source_c = fixture.root / "c" / "shared.dds";
        write(source_c, "third source");
        bool rejected = false;
        try {
            native_viewer::material_texture_path(source_c, staging, owned, staged,
                [](const fs::path&) { return std::string(121, 'c'); });
        } catch (const std::invalid_argument&) { rejected = true; }
        check(rejected && owned.size() == 3 && staged.size() == 3,
            "Oversized private token was accepted or lost its cleanup owner");
        check(std::set<fs::path>(owned.begin(), owned.end()).size() == 3,
            "Private copy allocation is not unique across resolver types");
        for (const auto& path : owned) check(fs::remove(path), "Caller could not remove an owned staged file");
        owned.clear();
        staged.clear();
        check(fs::is_empty(staging), "Caller cleanup left staged texture files behind");
        check(read(source_a) == bytes_a && read(source_b) == bytes_b && read(source_c) == "third source",
            "Caller cleanup modified source assets");
        std::cout << "Native texture staging: all checks passed\n";
        return 0;
    } catch (const std::exception& error) {
        std::cerr << "Native texture staging test failed: " << error.what() << '\n';
        return 1;
    }
}
