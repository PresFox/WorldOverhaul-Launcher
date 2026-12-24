#include "vehicle_motion_script.h"
#include "preview_particle_library.h"

#include <chrono>
#include <cmath>
#include <filesystem>
#include <fstream>
#include <iostream>
#include <stdexcept>

namespace fs = std::filesystem;
using native_viewer::read_vehicle_motion_script;
using native_viewer::VehicleMotionKind;
using native_viewer::VehicleParticleFolder;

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

void particle_library(const fs::path& media) {
    const auto pack = media/"workshop_wip/42";
    const auto scratch = media.parent_path()/"scratch";
    fs::create_directories(scratch);
    write(media/"particleeffect/particlesystems.ini", "IDENT smoke\n$END\n");
    write(media/"particleeffect/particleeffects.ini", "$PARTICLEEFFECT train $ENDPARTICLEEFFECT\n$END\n");
    write(pack/"fx/card.dds", "");
    write(pack/"fx/particlesystems.ini",
        "# example\n$PARTICLESYSTEM ==== IDENT card TYPE 0 TEXTURE card.dds 4 1 MAXNUMPARTICLES 64 "
        "SRCCOLOR ffffffff DSTCOLOR 00ffffff SRCSIZE 1 DSTSIZE .5 SRCFRAME 0 DSTFRAME 3 "
        "LIFETIME 106 ROTATIONSPEED 0 INTERPOLATIONMODE 0 COLORINTERPOLATIONMODE 1 "
        "FLIPMODE 0 RANDROTATION 0 RANDROTATIONFACTOR 1 GRAVITY 0 0 0 DEACCELERATEFACTOR 0 "
        "LIGHTEMITTING 1 SMOOTHLENGTH .03 DEPTHOFFSET 0 FADEINTIME 3 COLORFADEINTIME 0 "
        "SIZEFADEINTIME 0 DISABLESORTING 0 DISABLEOPTIMIZER 1 TAG 0 0 0 $ENDPARTICLESYSTEM\n$END");
    std::string recipe = "$PARTICLEEFFECT wake $SPAWNFREQ 0 $EFFECTPART $PARTICLESYSTEM card "
                         "$PARTICLESYSTEM smoke $SPAWNPARTICLES 1 $EMITTER ";
    for (int j=0; j<30; ++j) recipe+="field 0 ";
    recipe+="$ENDPARTICLEEFFECT\n$END";
    write(pack/"effects/particleeffects.ini",recipe);
    write(pack/"invalid/particleeffects.ini", "$PARTICLEEFFECT bad $EFFECTPART $EMITTER short 0 $END");
    struct RestoreDirectory {
        fs::path previous{fs::current_path()};
        ~RestoreDirectory() { fs::current_path(previous); }
    } restore;
    fs::current_path(media.parent_path());
    std::vector<std::string> warnings;
    const auto library=native_viewer::compose_preview_particles(scratch,
        {{pack/"effects","42_"},{pack/"invalid","42_"},{pack/"fx","42_"}},warnings);
    require(library.custom && warnings.size()==1,"a short emitter is isolated from other folders");
    const auto read=[](const fs::path& file) {
        std::ifstream input(file);
        return std::string(std::istreambuf_iterator<char>(input),{});
    };
    const auto systems=read(media/library.systems), effects=read(media/library.effects);
    require(systems.find("IDENT 42_card TYPE 0 TEXTURE workshop_wip/42/fx/card.dds")!=std::string::npos &&
        effects.find("$PARTICLEEFFECT 42_wake $SPAWNFREQ 0 $EFFECTPART $PARTICLESYSTEM 42_card $PARTICLESYSTEM smoke")!=std::string::npos &&
        effects.find("bad")==std::string::npos && effects.find("$PARTICLEEFFECT train")!=std::string::npos &&
        effects.find("$END\n")==effects.size()-5 && read(pack/"effects/particleeffects.ini")==recipe,
        "the private library qualifies local references, retains stock systems and preserves source files");
}

void workshop_particles(const fs::path& media) {
    const auto item = media / "workshop_wip/9000000047";
    const auto vehicle = item / "aerotrain_i80_hv";
    const auto shared = media / "workshop_subscribed/12345/common/steam";
    write(vehicle / "main.nmf", "");
    write(vehicle / "material.mtl", "");
    write(vehicle / "fx/particlesystems.ini", "");
    write(vehicle / "fx/particleeffects.ini", "");
    write(item / "vapour/particlesystems.ini", "");
    write(shared / "particleeffects.ini", "");
    write(vehicle / "script.ini",
        "$TYPE VEHICLETYPE_RAIL_LOCOMOTIVE\n"
        "$CORE.ADD_PARTICLE_EFFECTS %ITEM_ROOT%/fx\n"
        "$CORE.MOVING_PARTICLE aerotrain_i80.flame_mouth 0 2.82 -15.25 0.95 1 speed=2-48\n"
        "$CORE.MOVING_PARTICLE aerotrain_i80.flame_tail 0 2.82 -15.25 1 1 speed=12-500 per=0.48\n"
        "$CORE.MOVING_PARTICLE aerotrain_i80.jet_heat 0 2.82 -15.25 0.24 1 speed=12-500 per=0.8\n"
        "$core.add_particle_effects %ws_root%\\vapour\n"
        "$CORE.ADD_PARTICLE_EFFECTS 12345/common//steam/\n"
        "$core.moving_particle_joint Steam 0 0 0 PER=.1 SPEED=0-65\n"
        "$CORE.MOVING_PARTICLE soot 0 0 0 .4 2.5\n"
        "$PARTICLE_MOVEMENT train_medium 0 1 0\n");
    const auto jet = read_vehicle_motion_script(vehicle / "script.ini", media);
    require(jet.diagnostics.empty() && jet.particle_folders == std::vector<VehicleParticleFolder>{
        {vehicle / "fx", "9000000047_"}, {item / "vapour", "9000000047_"}, {shared, "12345_"}},
        "Workshop roots and shared effects resolve in line order with each item's namespace");
    require(jet.particles.size() == 6, "all stock and Core emitters coexist");
    const auto& mouth = jet.particles[0];
    require(mouth.core_moving && !mouth.joint && mouth.effect == "aerotrain_i80.flame_mouth" &&
        mouth.y == 2.82f && mouth.z == -15.25f && mouth.alpha == .95f && mouth.size == 1 &&
        mouth.min_kmh == 2 && mouth.max_kmh == 48 && mouth.per_m == 0, "time-based nozzle");
    require(jet.particles[1].per_m == .48f && jet.particles[2].per_m == .8f &&
        jet.particles[2].alpha == .24f && jet.particles[2].min_kmh == 12 && jet.particles[2].max_kmh == 500,
        "separate tail and heat spacing, opacity and speed gates");
    require(jet.particles[3].joint && jet.particles[3].effect == "Steam" && jet.particles[3].alpha == 1 &&
        jet.particles[3].size == 1 && jet.particles[3].per_m == .1f && jet.particles[4].size == 2.5f &&
        !jet.particles[5].core_moving, "Core joint defaults, optional size and stock movement remain distinct");

    write(vehicle / "script.ini",
        "$TYPE VEHICLETYPE_RAIL_LOCOMOTIVE\n"
        "$CORE.ADD_PARTICLE_EFFECTS %ITEM_ROOT%/../vapour\n"
        "$CORE.ADD_PARTICLE_EFFECTS %BAD%/fx\n"
        "$CORE.ADD_PARTICLE_EFFECTS %ITEM_ROOT%/fx extra\n"
        "$CORE.ADD_PARTICLE_EFFECTS %ITEM_ROOT%/missing\n"
        "$CORE.MOVING_PARTICLE invalid 0 0 0 speed=10-2\n"
        "$CORE.MOVING_PARTICLE invalid 0 0 0 speed=2-10 speed=3-5\n"
        "$CORE.MOVING_PARTICLE invalid 0 0 0 per=.09\n"
        "$CORE.MOVING_PARTICLE invalid 0 0 0 per=1001\n"
        "$CORE.MOVING_PARTICLE invalid 0 0 0 per=1 per=2\n"
        "$CORE.MOVING_PARTICLE invalid 0 0 0 +.5\n"
        "$CORE.MOVING_PARTICLE invalid 0 0 0 nan\n"
        "$CORE.MOVING_PARTICLE invalid 0 0 0 1 1 extra\n"
        "$CORE.MOVING_PARTICLE train_medium 1 0 0 per=1000\n");
    const auto invalid = read_vehicle_motion_script(vehicle / "script.ini", media);
    require(invalid.particle_folders.empty() && invalid.particles.size() == 1 &&
        invalid.particles[0].per_m == 1000 && invalid.diagnostics.size() == 12,
        "unsafe paths and malformed Core lines are diagnosed individually without dropping the vehicle");
}

void installed_fixtures(const fs::path& media) {
    const auto br80 = read_vehicle_motion_script(media / "dlc3/vehicles/br80/script.ini", media);
    require(br80.diagnostics.empty(), "BR 80 assets resolve cleanly");
    require(br80.kind == VehicleMotionKind::RailLocomotive && br80.speed_kmh == 45 && br80.steam,
        "BR 80 is a 45 km/h locomotive");
    require(br80.animation && br80.animation->rate == 300
        && br80.animation->clip_path.filename() == "wheels.naf", "BR 80 authored animation");
    require(br80.type == "VEHICLETYPE_RAIL_LOCOMOTIVE" && br80.name == "91030"
        && br80.animations.at("movement").clip_path == br80.animation->clip_path,
        "stock string ID and compatible movement animation");
    require(br80.particles.size() == 3 && br80.particles[0].effect == "trainsteam_black"
        && br80.particles[1].effect == "trainsteam_white", "BR 80 steam records");
    require(br80.blinkers.empty(), "rail lights do not become road turn indicators");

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
    require(truck.has_forward_lights && truck.blinkers.size() == 4
        && std::abs(truck.blinkers[0].x - .9499f) < .00001f
        && std::abs(truck.blinkers[1].x + .9499f) < .00001f
        && std::abs(truck.blinkers[2].x - .8064f) < .00001f,
        "stock KmZ blinkers derive from front and rear lights with the native outward shift");
    const auto bus = read_vehicle_motion_script(media / "vehicles/bus_ikr_66/script.ini", media);
    require(bus.has_forward_lights && bus.blinkers.size() == 6
        && bus.blinkers[0].x == -.81f && bus.blinkers[2].x == -1.3f,
        "stock Ikarus uses its authored blinkers instead of the headlight fallback");

    const auto garbage = read_vehicle_motion_script(media / "vehicles/garbage_big_kmz_5320/script.ini", media);
    require(garbage.animations.at("loading").clip_path.filename() == "loading.naf"
        && garbage.animations.at("unloading").clip_path.filename() == "unloading.naf"
        && garbage.animations.at("unloading2").clip_path.filename() == "tilting.naf",
        "stock garbage animation paths accept doubled separators");
    const auto articulated = read_vehicle_motion_script(media / "vehicles/covered_kmz_5410/script.ini", media);
    require(articulated.joint && articulated.joint->mesh_path.filename() == "joint.nmf"
        && articulated.joint->offset == 3 && articulated.joint->guide_offset == -.5f,
        "stock joint has signed placement and guide offsets");
    require(articulated.blinkers.size() == 4 && !articulated.blinkers[0].trailer
        && articulated.blinkers[2].trailer && articulated.blinkers[3].trailer,
        "fallback taillight indicators attach to the stock articulated trailer");
    const auto filtered = read_vehicle_motion_script(media / "vehicles/openwood_rmn_flat/script.ini", media);
    require(filtered.capacity == 13 && filtered.allowed_resources == std::vector<std::string>{"wood", "boards"},
        "stock filters retain all resource names in order");
    require(filtered.cargo.size() == 1, "stock cargo slot accompanies definition metadata");
    const auto metro = read_vehicle_motion_script(media / "trains/russian_metro_astra/script.ini", media);
    require(metro.members.size() == 3 && metro.members[0].reference == "russian_metro_astra_vagon"
        && !metro.members[0].reverse && metro.members[1].reverse
        && metro.members[2].reference == "russian_metro_astra" && metro.members[2].reverse,
        "stock trainset keeps ordered duplicate and reversed references");
    const auto excavator = read_vehicle_motion_script(media / "vehicles/service_exvacator_t815/script.ini", media);
    require(excavator.animations.at("working").offset_forward == 0
        && excavator.animations.at("working").offset_backward == -3,
        "stock work animation retains signed longitudinal offsets");
    const auto plane = read_vehicle_motion_script(media / "airplanes/b737/script.ini", media);
    require(plane.kind == VehicleMotionKind::Other && plane.type == "VEHICLETYPE_AIRPLANE"
        && plane.mesh_path.filename() == "main.nmf"
        && plane.animations.at("landingGear").clip_path.filename() == "wheels.naf",
        "stock aircraft resolves its body and landing gear");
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
        particle_library(media);
        workshop_particles(media);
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
            "$PARTICLE_MOVEMENT trainsteam_black 1.55.74 2.34\r\n"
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
            && steam.particles[0].x == -1.25f && !steam.particles[1].joint
            && steam.particles[1].x == 1.55f && steam.particles[1].y == .74f, "valid exhaust records in authored order");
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
        write(workshop / "work part.v2.nmf", "");
        write(workshop / "work part.v2.naf", "");
        write(workshop / "joint.nmf", "");
        write(workshop / "script.ini",
            "$TYPE VEHICLETYPE_ROAD\n"
            "$NAME 123\n"
            "$NAME_STR \"Workshop // rider\" // display name\n"
            "$RESOURCE_TRANSPORT_TYPE resource_transport_open\n"
            "$RESOURCE_CAPACITY 4.5\n"
            "$RESOURCE_CAPACITY\n"
            "$RESOURCE_ALLOW_ONLY steel\n"
            "$RESOURCE_ALLOW_ONLY boards\n"
            "$TRAINSET \"123456/Rail Coach\"\n"
            "$TRAINSET_REVERSE \"123456/Rail Coach\"\n"
            "$JOINT joint.nmf 1.25 -.25\n"
            "$WORKING_ANIM \"work part.v2.nmf\" 2 -3\n"
            "$MOVEMENT_ANIM rider.nmf 0\n"
            "$MOVEMENT_ANIM ../outside.nmf 1\n"
            "$MOVEMENT_ANIM C:\\outside.nmf 1\n"
            "$MOVEMENT_ANIM missing.nmf 1\n");
        const auto rider = read_vehicle_motion_script(workshop / "script.ini", media);
        require(rider.kind == VehicleMotionKind::Road && !rider.speed_kmh, "Workshop road type and optional speed");
        require(rider.animation && rider.animation->rate == 0
            && rider.animation->clip_path == workshop / "rider.naf", "Workshop-local animation and held rate");
        require(rider.name == "Workshop // rider" && rider.transport == "RESOURCE_TRANSPORT_OPEN"
            && rider.capacity == 4.5f && rider.allowed_resources == std::vector<std::string>{"steel", "boards"},
            "Workshop name, case-insensitive transport and cargo metadata");
        require(rider.members.size() == 2 && rider.members[0].reference == "123456/Rail Coach"
            && !rider.members[0].reverse && rider.members[1].reverse, "trainset reference spelling and direction");
        require(rider.joint && rider.joint->mesh_path == workshop / "joint.nmf"
            && rider.joint->offset == 1.25f && rider.joint->guide_offset == -.25f, "script-local joint");
        const auto& work = rider.animations.at("working");
        require(work.offset_forward == 2 && work.offset_backward == -3 && work.rate == 30
            && work.clip_path == workshop / "work part.v2.naf", "working offsets and full animation basename");
        require(rider.diagnostics.size() == 3, "missing, absolute and escaped animation references are reported");

        write(workshop / "script.ini",
            "$light_blinker -0.75 1 4\n"
            "$LIGHT_BLINKER_TRAILER +0.7 2 -3 +1.25 // optional phase\n"
            "--$LIGHT_BLINKER 0.9 1 4\n"
            "$LIGHT_BLINKER 0.6 1\n"
            "$LIGHT_FORWARD -0.8 1 5\n"
            "$LIGHT_BACKWARD 0.8 1 -5\n"
            "$TYPE VEHICLETYPE_ROAD\n"
            "$END\n$LIGHT_BLINKER 1 2 3\n");
        const auto indicator = read_vehicle_motion_script(workshop / "script.ini", media);
        require(indicator.has_forward_lights && indicator.blinkers.size() == 2 && indicator.diagnostics.size() == 1,
            "authored indicator mounts take precedence over headlights and independently tolerate an invalid row");
        const auto& left = indicator.blinkers[0];
        const auto& right = indicator.blinkers[1];
        require(left.x == -.75f && left.y == 1 && left.z == 4 && !left.trailer && left.phase == 0,
            "body indicator preserves native signed X and defaults the optional phase");
        require(right.x == .7f && right.y == 2 && right.z == -3 && right.trailer && right.phase == 1.25f,
            "trailer indicator keeps authored signed coordinates and phase");

        write(workshop / "script.ini", "$TYPE VEHICLETYPE_ROAD\n$LIGHT_BACKWARD 0 1 -5\n");
        const auto rear_only = read_vehicle_motion_script(workshop / "script.ini", media);
        require(!rear_only.has_forward_lights && rear_only.blinkers.size() == 1
            && rear_only.blinkers[0].x == -.1f && rear_only.blinkers[0].phase > 3.14f,
            "rear-only fallback retains the native render gate and centreline shift");

        write(workshop / "script.ini", "$TYPE VEHICLETYPE_ROAD\n$MOVEMENT_ANIM rider.nmf\n");
        const auto default_rate = read_vehicle_motion_script(workshop / "script.ini", media);
        require(default_rate.animation && default_rate.animation->rate == 30, "omitted native movement rate");

        write(workshop / "script.ini", "$TYPE VEHICLETYPE_SHIP\n$NAME_STR = Unquoted Workshop ship // comment\n");
        const auto ship = read_vehicle_motion_script(workshop / "script.ini", media);
        require(ship.kind == VehicleMotionKind::Other && ship.mesh_path == workshop / "main.nmf"
            && ship.name == "Unquoted Workshop ship", "other vehicle classes and unquoted display names");
        write(workshop / "script.ini", "$TYPE NON_VEHICLE\n");
        const auto unsupported = read_vehicle_motion_script(workshop / "script.ini", media);
        require(unsupported.kind == VehicleMotionKind::Unsupported && unsupported.mesh_path.empty()
            && !unsupported.diagnostics.empty(), "missing vehicle type namespace");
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
