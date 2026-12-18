#include "fixture_scene.h"
#include "../InjectorUpdater/src/json.h"
#include <cmath>
#include <iostream>
#include <stdexcept>

using namespace native_viewer;
using updater::Json;

namespace {
void require(bool condition, const char* message) {
    if (!condition) throw std::runtime_error(message);
}
template<class F> void reject(F fn) {
    try { fn(); } catch (const std::exception&) { return; }
    throw std::runtime_error("Invalid fixture request accepted");
}

const auto lamp = R"({"part":"light","shape":"rect","mode":"always","group":"West_1",
"position":{"x":0,"y":1,"z":2},"direction":{"x":0,"y":0,"z":1},"up":{"x":0,"y":1,"z":0},
"horizontalAngle":50,"verticalAngle":20,"strength":4,"range":10,"color":{"r":1,"g":0,"b":0}})";

void run() {
    // The parser resolves files but never opens a native mesh. Use this file as a portable stand-in.
    const auto source = std::filesystem::absolute(__FILE__);
    const auto file = Json::String(source.filename().string()).dump();
    const auto fixture = [&](std::string id, std::string parts, std::string emitter) {
        return R"({"id":")"+id+R"(","buildingId":"house","model":)"+file+R"(,"material":)"+file+
            R"(,"parts":[)"+parts+R"(],"lights":[)"+emitter+"]}";
    };
    const auto read = [&](std::string fixtures) {
        return read_fixture_scene(Json::Parse(R"({"fixtures":[)"+fixtures+"]}"),source.parent_path());
    };
    const std::string parts = R"({"id":"base","node":"mount"},{"id":"light","node":"light","parent":"base"})";
    auto scene = read(fixture("A",parts,lamp)+","+fixture("B",parts,lamp));
    const auto edit = [&](const char* json) { return scene.edit(Json::Parse(json)); };
    require(!scene.replace_authored,"fixtures alone keep authored building lamps");
    auto absent = scene.place({},true);
    require(absent.lights.empty() && absent.draws.empty() && absent.missing_bindings==2,"absent building");
    std::map<std::string,FixtureAnchor> anchors{{"house",{}}};
    anchors.at("house").building[12]=21;
    auto frame = scene.place(anchors,true);
    require(frame.draws.size()==4 && frame.lights.size()==2 && frame.lights[0].fixture_part==2 &&
            frame.lights[1].fixture_part==4,"IDs must be unique across fixtures");
    edit(R"({"command":"setFixtureTurn","fixture":"A","part":"base","turn":{"yaw":90}})");
    frame=scene.place(anchors,true);
    require(std::abs(frame.lights[0].position[0]-23)<.0001f && frame.lights[0].direction[0]>.9999f &&
            frame.lights[1].position[0]==21 && frame.lights[0].up[1]==1,"turn or instance isolation");
    const auto& beam=frame.lights[0];
    require(beam.horizontal_angle==50 && beam.vertical_angle==20,"lost rectangular optics");
    require(!beam.no_shadows, "existing lamp lost its shadows");
    require(edit(R"({"command":"setWorldLightGroup","group":"west_1","noShadows":true})")==2 &&
            scene.place(anchors,true).lights[1].no_shadows, "group noShadows");
    edit(R"({"command":"setWorldLightPower","buildingId":"house","powered":false})");
    require(scene.place(anchors,true).lights.empty() && scene.place(anchors,false).lights.size()==2,"power gating");
    require(edit(R"({"command":"setWorldLightGroup","group":"west_1","needsPower":false,"strength":17})")==2,"group");
    require(scene.place(anchors,true).lights[1].strength==17,"backup power");
    reject([&]{edit(R"({"command":"setWorldLightGroup","group":"WEST_1","mode":"off","strength":12001})");});
    require(scene.place(anchors,true).lights.size()==2,"bad edit changed membership or mode");
    edit(R"({"command":"setWorldLightGroup","group":"WEST_1","mode":"off"})");
    require(scene.place(anchors,true).lights.empty() && scene.place(anchors,true).draws.size()==4,"off hid parts");
    auto missing=read(fixture("M",R"({"id":"base"})",lamp)).place(anchors,true);
    require(missing.lights.empty() && missing.missing_bindings==1 && missing.draws.size()==1,"orphan lamp");
    reject([&]{read(fixture("A",parts,lamp)+","+fixture("A",parts,lamp));});
    reject([&]{read(fixture("A",R"({"id":"base","parent":"base"})",lamp));});
    reject([&]{read(fixture("A",parts+R"(,{"id":"other"})",lamp));});
    reject([&]{read(fixture("A",parts+R"(,{"id":"light","node":"x"})",lamp));});
    reject([&]{edit(R"({"command":"setFixtureTurn","fixture":"A","part":"light","turn":{"x":90}})");});
    require(read_fixture_scene(Json::Parse(R"({"lights":[]})")).replace_authored,"explicit clear");
    const auto spot = R"({"part":"light","shape":"spot","coneAngle":55,"strength":1150,"apertureRadius":0.08,"noShadows":true,
        "colorSrgb":{"r":128,"g":0,"b":255},"position":{"x":0,"y":1,"z":0},"direction":{"x":0,"y":0,"z":1}})";
    auto mounted = read(fixture("spot",parts,spot)).place(anchors,true);
    require(mounted.lights.size()==1 && mounted.lights[0].no_shadows && mounted.lights[0].range==0 && mounted.lights[0].strength==1150 &&
        mounted.lights[0].aperture_radius==.08f && std::abs(mounted.lights[0].color[0]-.21586f)<.00001f,
        "mounted light uses physical aperture and linearized sRGB");
    std::string full;
    for (int i=0;i<64;++i) full+=(i?",":"")+fixture(std::to_string(i),parts,spot);
    require(read(full).place(anchors,true).draws.size()==128,"64 fixtures have independent node lists");
    reject([&]{read(full+","+fixture("extra",parts,spot));});
}
}
int main() {
    try { run(); }
    catch (const std::exception& e) { std::cerr<<e.what()<<'\n'; return 1; }
    return 0;
}
