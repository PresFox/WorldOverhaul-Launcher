#include "vehicle_trainset.h"

#include <chrono>
#include <fstream>
#include <iostream>
#include <stdexcept>
#include <string_view>
#include <system_error>

namespace {

namespace fs = std::filesystem;
using native_viewer::resolve_train_member;

void check(bool condition, const char* message) {
    if (!condition) throw std::runtime_error(message);
}

fs::path write_script(const fs::path& directory) {
    fs::create_directories(directory);
    const auto path = directory / "script.ini";
    std::ofstream file(path);
    // The test only needs a regular file. The resolver must not parse it.
    file << "$TRAINSET broken_child_reference\n";
    check(static_cast<bool>(file), "cannot write trainset test fixture");
    return path;
}

void resolves(const fs::path& head, const fs::path& media, const std::string& reference, const fs::path& expected) {
    if (!fs::equivalent(resolve_train_member(head, media, reference), expected))
        throw std::runtime_error("incorrect script for " + reference);
}

void rejects(const fs::path& head, const fs::path& media, const std::string& reference, std::string_view message) {
    try {
        (void)resolve_train_member(head, media, reference);
    } catch (const std::exception& error) {
        if (std::string_view(error.what()).find(message) != std::string_view::npos) return;
        throw;
    }
    throw std::runtime_error("unexpectedly resolved " + reference);
}

void test_stock(const fs::path& media) {
    const auto head = write_script(media / "trains/russian_set_e57");
    const auto wagon = write_script(media / "trains/russian_set_e57_v");
    const auto road = write_script(media / "vehicles/road_vehicle");
    resolves(head, media, "russian_set_e57_v", wagon);
    resolves(head, media, "russian_set_e57", head);
    resolves(head, media, "vehicles/road_vehicle/script.ini", road);
    const auto dlc = write_script(media / "dlc3/vehicles/russian_metro_ABv");
    resolves(head, media, "DLC3_russian_metro_ABv", dlc);
    resolves(head, media, "DLC3\\vehicles\\russian_metro_ABv", dlc);
    const auto cwc_head = write_script(media / "cwc/vehicles/ej460_head");
    const auto cwc_wagon = write_script(media / "cwc/vehicles/ej460_wagon");
    for (const auto* member : {"CWC_ej460_wagon", "CWC_ej460_wagon", "CWC_ej460_head"}) {
        const auto& expected = member == std::string_view("CWC_ej460_head") ? cwc_head : cwc_wagon;
        resolves(cwc_head, media, member, expected);
    }
}

void test_workshop(const fs::path& test_root, const fs::path& media) {
    const auto head = write_script(media / "workshop_wip/9000000046/er200_head");
    const auto motor = write_script(media / "workshop_wip/9000000046/er200_motor");
    resolves(head, media, "9000000046/er200_motor", motor);
    resolves(head, media, "9000000046/er200_head", head);
    resolves(head, media, "workshop_wip/9000000046/er200_head", head);
    resolves(head, media, "../er200_motor/script.ini", motor);
    resolves(head, media, "./script.ini", head);
    resolves(head, media, ".", head);
    const auto subscribed = write_script(media / "workshop_subscribed/1234567890/car");
    resolves(head, media, "1234567890/car", subscribed);

    const auto external = test_root / "authoring/9000000046";
    const auto draft_head = write_script(external / "er200_head");
    const auto draft_motor = write_script(external / "er200_motor");
    const auto draft_trailer = write_script(external / "er200_head/local/trailer");
    resolves(draft_head, media, "9000000046/er200_motor", draft_motor);
    resolves(draft_head, media, "9000000046/er200_head", draft_head);
    resolves(draft_head, media, "local/trailer", draft_trailer);
    resolves(draft_head, media, "../er200_motor", draft_motor);
    resolves(draft_head, media, "DLC3_russian_metro_ABv", media / "dlc3/vehicles/russian_metro_ABv/script.ini");
    rejects(draft_head, media, "9000000046/../elsewhere", "escapes");
    rejects(draft_head, media, "../../elsewhere", "escapes");
    rejects(draft_head, media, "trains/../outside", "escapes");
    rejects(draft_head, media, "missing_member", "Cannot resolve trainset member 'missing_member'");
    for (const auto* unsafe : {"", "C:\\outside", "\\\\server\\share", "/absolute", "member:stream", "../car.", "../car "})
        rejects(draft_head, media, unsafe, "Unsafe trainset member reference");
    rejects(draft_head, media, std::string("x\0y", 3), "Unsafe trainset member reference");
}

void test_mounts(const fs::path& test_root) {
    const auto media = test_root / "mounted_media";
    fs::create_directories(media / "dlc3");
    const auto head = write_script(media / "vehicles/head");
    const auto mounted_stock = test_root / "stock_train_data";
    const auto stock_wagon = write_script(mounted_stock / "stock_wagon");
    const auto mounted_dlc = test_root / "dlc_train_data";
    const auto dlc_wagon = write_script(mounted_dlc / "dlc_wagon");
    std::error_code error;
    fs::create_directory_symlink(mounted_stock, media / "trains", error);
    if (error == std::errc::permission_denied || error == std::errc::operation_not_permitted || error.value() == 1314) {
        std::cout << "Mounted trainset cases require permission to create directory links\n";
        return;
    }
    if (error) throw std::system_error(error, "cannot link stock train fixture");
    fs::create_directory_symlink(mounted_dlc, media / "dlc3/vehicles");
    resolves(head, media, "stock_wagon", stock_wagon);
    check(resolve_train_member(head, media, "stock_wagon") == media / "trains/stock_wagon/script.ini",
        "retain logical mount to resolve script assets");
    resolves(head, media, "trains/stock_wagon/script.ini", stock_wagon);
    resolves(head, media, "DLC3_dlc_wagon", dlc_wagon);
    const auto outside = write_script(test_root / "not_in_a_vehicle_mount");
    fs::create_directory_symlink(outside.parent_path(), mounted_stock / "escaped_wagon");
    rejects(head, media, "escaped_wagon", "escapes through a link");
}

} // namespace

int main() {
    const auto id = std::chrono::steady_clock::now().time_since_epoch().count();
    const auto test_root = fs::temp_directory_path() / ("wo_vehicle_trainset_" + std::to_string(id));
    struct Cleanup {
        fs::path root;
        ~Cleanup() { std::error_code error; fs::remove_all(root, error); }
    };
    try {
        check(fs::create_directory(test_root), "trainset test fixture directory already exists");
        const Cleanup cleanup{test_root};
        const auto media = test_root / "media_soviet";
        const auto pack=media/"dlc3/vehicles";
        fs::create_directories(pack/"cab");
        std::ofstream(pack/"cab/diffuse.dds")<<"sample";
        check(native_viewer::vehicle_pack_texture(pack/"car/material.mtl","trains/cab/diffuse.dds")
            ==pack/"cab/diffuse.dds","DLC stock train material uses a pack sibling");
        check(native_viewer::vehicle_pack_texture(media/"vehicles/car/material.mtl","trains/cab/diffuse.dds").empty(),
            "a vehicle outside its DLC must not borrow a pack texture");
        fs::create_directories(pack/"car");
        std::ofstream(pack/"car/material.mtl")<<"$SUBMATERIAL base\n$TEXTURE_MTL 0 ../cab/diffuse.dds\n"
            "$SUBMATERIAL extra\n$TEXTURE_MTL 0 extra.dds\n";
        std::ofstream(pack/"cab/extra.dds")<<"sample";
        std::ofstream(pack/"cab/material.mtl")<<"$SUBMATERIAL extra\n$TEXTURE_MTL 0 extra.dds\n";
        check(native_viewer::vehicle_pack_texture(pack/"car/material.mtl","extra.dds")==pack/"cab/extra.dds",
            "a shared local DDS can be supplied by a linked sibling with the same binding");
        std::ofstream(pack/"cab/material.mtl")<<"$SUBMATERIAL wrong\n$TEXTURE_MTL 0 extra.dds\n";
        check(native_viewer::vehicle_pack_texture(pack/"car/material.mtl","extra.dds").empty(),
            "a matching basename alone cannot supply a missing slot");
        test_stock(media);
        test_workshop(test_root, media);
        test_mounts(test_root);
    } catch (const std::exception& e) {
        std::cerr << e.what() << '\n';
        return 1;
    }
    return 0;
}
