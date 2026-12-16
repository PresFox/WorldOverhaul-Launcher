#include "vehicle_motion_script.h"

#include <chrono>
#include <filesystem>
#include <fstream>
#include <iostream>
#include <stdexcept>

namespace fs = std::filesystem;
using native_viewer::read_vehicle_motion_script;
using native_viewer::VehicleMotionKind;

namespace {
void require(bool condition, const char* message) {
    if (!condition) throw std::runtime_error(message);
}

void write(const fs::path& file, const std::string& contents) {
    fs::create_directories(file.parent_path());
    std::ofstream output(file, std::ios::binary);
    output << contents;
    require(static_cast<bool>(output), "cannot write fixture");
}

void installed_fixtures(const fs::path& media) {
    const auto br80 = read_vehicle_motion_script(media / "dlc3/vehicles/br80/script.ini", media);
    require(br80.diagnostics.empty(), "BR 80 assets resolve cleanly");
    require(br80.kind == VehicleMotionKind::RailLocomotive && br80.speed_kmh == 45 && br80.steam,
        "BR 80 is a 45 km/h locomotive");
    require(br80.animation && br80.animation->rate == 300
        && br80.animation->clip_path.filename() == "wheels.naf", "BR 80 authored animation");
    require(br80.particles.size() == 3 && br80.particles[0].effect == "trainsteam_black"
        && br80.particles[1].effect == "trainsteam_white", "BR 80 steam records");

    const auto diesel = read_vehicle_motion_script(media / "trains/russian_loco_060da/script.ini", media);
    require(diesel.diagnostics.empty() && diesel.kind == VehicleMotionKind::RailLocomotive
        && diesel.speed_kmh == 115 && !diesel.steam && !diesel.animation && diesel.particles.size() == 2,
        "060DA can use its procedural running gear and two exhausts");
    require(diesel.particles[0].effect == "train_medium", "060DA effect name is authored in the script");

    const auto wagon = read_vehicle_motion_script(media / "trains/russian_vagon_box066/script.ini", media);
    require(wagon.diagnostics.empty() && wagon.kind == VehicleMotionKind::RailWagon && !wagon.speed_kmh,
        "unpowered wagon can omit movement speed");
    require(wagon.train.forward_bbox_correction == -.13f && wagon.train.backward_bbox_correction == .13f,
        "wagon bounding-box corrections keep their authored signs");

    const auto truck = read_vehicle_motion_script(media / "vehicles/covered_kmz_5320/script.ini", media);
    require(truck.diagnostics.empty() && truck.kind == VehicleMotionKind::Road && truck.speed_kmh == 95,
        "covered KmZ identifies as a road vehicle");
    require(truck.particles.size() == 1 && truck.particles[0].effect == "vehicle_medium"
        && truck.particles[0].x == .8764f, "covered KmZ exhaust keeps the authored local position");
}
}

int main(int argc, char** argv) {
    const auto temp = fs::temp_directory_path() /
        ("wo_vehicle_motion_" + std::to_string(std::chrono::steady_clock::now().time_since_epoch().count()));
    struct Cleanup {
        fs::path path;
        ~Cleanup() { std::error_code error; fs::remove_all(path, error); }
    } cleanup{temp};

    try {
        const auto media = temp / "media_soviet";
        const auto stock = media / "dlc3/vehicles/steam";
        write(stock / "main.nmf", "");
        write(stock / "material.mtl", "");
        write(stock / "wheel assets/rods.nmf", "");
        write(stock / "wheel assets/rods.naf", "");
        write(stock / "script.ini",
            "\xEF\xBB\xBF$type vehicletype_rail_locomotive\r\n"
            "$MOVEMENT_SPEED +45 // km/h\r\n"
            "--$MOVEMENT_SPEED 99\r\n"
            "$MOVEMENT_SPEED inf\r\n"
            "$PARTICLE_MOVEMENT_JOINT trainsteam_white -1,25 .707 2.3\r\n"
            "$PARTICLE_MOVEMENT trainsteam_black 0 3.7 2.34\r\n"
            "$PARTICLE_MOVEMENT discarded 1 2\r\n"
            "$MOVEMENT_ANIM \"dlc3\\vehicles\\steam\\wheel assets\\rods.nmf\" 300 // rods\r\n"
            "$TRAIN_BACKWARD_AXIS_DISTANCE -.3\r\n"
            "$END\r\n$MOVEMENT_SPEED 200\r\n");
        const auto steam = read_vehicle_motion_script(stock / "script.ini", media);
        require(steam.kind == VehicleMotionKind::RailLocomotive && steam.speed_kmh == 45,
            "BOM, case, active directives, valid speed and script terminator");
        require(steam.mesh_path == stock / "main.nmf" && steam.material_path == stock / "material.mtl",
            "body and material resolve beside the definition");
        require(steam.particles.size() == 2 && steam.particles[0].joint
            && steam.particles[0].x == -1.25f && !steam.particles[1].joint, "valid exhaust records in authored order");
        require(steam.animation && steam.animation->rate == 300
            && steam.animation->clip_path == stock / "wheel assets/rods.naf", "stock path and derived NAF");
        require(steam.train.backward_axis_distance == -.3f && !steam.train.forward_axis_distance,
            "signed optional rail-axis distances");
        require(steam.diagnostics.size() == 2, "invalid records are reported and skipped");

        const auto workshop = temp / "Workshop vehicle";
        write(workshop / "main.nmf", "");
        write(workshop / "material.mtl", "");
        write(workshop / "rider.nmf", "");
        write(workshop / "rider.naf", "");
        write(workshop / "script.ini",
            "$TYPE VEHICLETYPE_ROAD\n"
            "$MOVEMENT_ANIM rider.nmf 0\n"
            "$MOVEMENT_ANIM ../outside.nmf 1\n"
            "$MOVEMENT_ANIM C:\\outside.nmf 1\n"
            "$MOVEMENT_ANIM missing.nmf 1\n");
        const auto rider = read_vehicle_motion_script(workshop / "script.ini", media);
        require(rider.kind == VehicleMotionKind::Road && !rider.speed_kmh, "Workshop road type and optional speed");
        require(rider.animation && rider.animation->rate == 0
            && rider.animation->clip_path == workshop / "rider.naf", "Workshop-local animation and held rate");
        require(rider.diagnostics.size() == 3, "missing, absolute and escaped animation references are reported");

        write(workshop / "script.ini", "$TYPE VEHICLETYPE_ROAD\n$MOVEMENT_ANIM rider.nmf\n");
        const auto default_rate = read_vehicle_motion_script(workshop / "script.ini", media);
        require(default_rate.animation && default_rate.animation->rate == 30, "omitted native movement rate");

        write(workshop / "script.ini", "$TYPE VEHICLETYPE_SHIP\n");
        const auto unsupported = read_vehicle_motion_script(workshop / "script.ini", media);
        require(unsupported.kind == VehicleMotionKind::Unsupported && unsupported.mesh_path.empty()
            && !unsupported.diagnostics.empty(), "other classes do not expose a road/rail body");
        write(workshop / "script.ini", "$TYPE VEHICLETYPE_ROAD\n" + std::string(512 * 1024, 'x'));
        const auto oversized = read_vehicle_motion_script(workshop / "script.ini", media);
        require(oversized.kind == VehicleMotionKind::Unsupported && !oversized.diagnostics.empty(),
            "oversized script is rejected");

        if (argc > 1) installed_fixtures(fs::path(argv[1]) / "media_soviet");
    } catch (const std::exception& error) {
        std::cerr << error.what() << '\n';
        return 1;
    }
}
