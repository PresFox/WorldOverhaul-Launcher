#include "registry/tests/registry_test_fixture.h"
#include <iostream>
namespace reg = wo_infrastructure::registry;
namespace wo_infrastructure::registry {
int ValidateEditorDefinition(const std::filesystem::path&, const std::filesystem::path&,
    const std::filesystem::path&, const std::filesystem::path&, const std::filesystem::path&,
    const std::wstring&, bool);
}
int main() {
    for (const auto& [extra, expected] : std::vector<std::pair<std::string, bool>>{
        {"$BRIDGE_BUILDING_SIDE_CLEARANCE 0\n",true},
        {"$BRIDGE_BUILDING_SIDE_CLEARANCE 1\n",true},
        {"$BRIDGE_BUILDING_SIDE_CLEARANCE -1\n",false},
        {"$BRIDGE_BUILDING_SIDE_CLEARANCE nan\n",false},
        {"$BRIDGE_BUILDING_SIDE_CLEARANCE inf\n",false},
        {"$BRIDGE_BUILDING_SIDE_CLEARANCE 1\n$BRIDGE_BUILDING_SIDE_CLEARANCE 1\n",false}}) {
        reg::testing::RegistryFixture fixture;
        fixture.RailClasses();
        const auto path=fixture.root/"config/rails/profiles/rail_classes.ini";
        std::ifstream input(path);
        std::string text((std::istreambuf_iterator<char>(input)),{}); input.close();
        text.insert(text.find("$RAIL_CLASS_PROFILE_ADD"),extra);
        fixture.Write("config/rails/profiles/rail_classes.ini",text);
        const auto result=reg::testing::BuildFixtureRegistry(fixture.Paths());
        const auto* profile=result.registry?result.registry->FindRailClass(L"CONVENTIONAL"):nullptr;
        if((profile!=nullptr)!=expected) return 91;
        if(profile&&profile->bridgeBuildingSideClearanceMeters!=(extra.find(" 0")!=std::string::npos?0.0f:1.0f))return 92;
    }
    std::cout<<"6 rail class building side clearance cases passed\n";
    struct Case { const char* extra; bool bridge; bool valid; };
    const Case cases[] = {
        {"",true,true},
        {"$PILLARS_INSIDE_BUILDINGS_ONLY\n$MAX_SPAN_LENGTH 0\n",true,true},
        {"$MAX_SPAN_LENGTH 123.5\n$PILLARS_INSIDE_BUILDINGS_ONLY\n",true,true},
        {"$PILLARS_INSIDE_BUILDINGS_ONLY\n",true,false},
        {"$MAX_SPAN_LENGTH 10\n",true,false},
        {"$PILLARS_INSIDE_BUILDINGS_ONLY 1\n$MAX_SPAN_LENGTH 10\n",true,false},
        {"$PILLARS_INSIDE_BUILDINGS_ONLY\n$MAX_SPAN_LENGTH -1\n",true,false},
        {"$PILLARS_INSIDE_BUILDINGS_ONLY\n$MAX_SPAN_LENGTH nan\n",true,false},
        {"$PILLARS_INSIDE_BUILDINGS_ONLY\n$MAX_SPAN_LENGTH inf\n",true,false},
        {"$PILLARS_INSIDE_BUILDINGS_ONLY\n$MAX_SPAN_LENGTH 10\n$MAX_SPAN_LENGTH 12\n",true,false},
        {"$PILLARS_INSIDE_BUILDINGS_ONLY\n$PILLARS_INSIDE_BUILDINGS_ONLY\n$MAX_SPAN_LENGTH 10\n",true,false},
        {"$PILLARS_INSIDE_BUILDINGS_ONLY\n$MAX_SPAN_LENGTH 10\n",false,false},
        {"$OMIT_CONCRETE_IF_ENDPOINT_USES_CONCRETE\n",false,true},
    };
    int index=0;
    for (const auto& c: cases) {
        reg::testing::RegistryFixture fixture;
        fixture.RailClasses(); fixture.Rail("contract",false,c.bridge,c.extra);
        const auto result=reg::testing::BuildFixtureRegistry(fixture.Paths());
        bool accepted=false;
        if(result.registry) for(const auto& d:result.registry->Definitions())
            if(d.internalName==L"contract") {
                accepted=true;
                if(c.bridge) {
                    const auto& bridge=std::get<reg::RailBridgeDefinitionData>(d.domainData);
                    const bool present=std::string(c.extra).find("PILLARS_INSIDE")!=std::string::npos;
                    if(bridge.pillarsInsideBuildingsOnly!=present || bridge.maxSpanLengthMeters.has_value()!=present) return 90;
                }
            }
        if(accepted!=c.valid) {
            std::cerr<<"Case "<<index<<" unexpected acceptance "<<accepted<<'\n';
            for(const auto& issue:result.issues) std::wcerr<<issue.message<<'\n';
            return 1;
        }
        ++index;
    }
    for (const auto family : {"conveyors", "factory_connections", "rails"}) {
        reg::testing::RegistryFixture fixture;
        fixture.RailClasses();
        std::filesystem::path file;
        const bool rail=std::string(family)=="rails";
        if(rail) file=fixture.Rail("costs");
        else {
            const auto relative=std::filesystem::path("config")/family/"custom/costs/costs.ini";
            const bool conveyor=std::string(family)=="conveyors";
            fixture.Assets(relative.parent_path());
            fixture.Write(relative, std::string("$INTERNAL_NAME costs\n$NAME_STR Costs\n$ICON icon.png\n")+
                (conveyor ? "$CONVEYOR_MODEL fixture_conveyor_1\n" : "$FACTORY_CONNECTION_MODEL fixture_factory_1\n")+
                (conveyor ? "$TRANSPORT_FAMILY AGGREGATE\n$PILLAR_VERTICAL_OFFSET 0\n$PILLAR_FOOTPRINT_FACTOR 1\n$PILLAR_END_CLEARANCE 0\n$CONNECTOR_ANGLE_LIMIT 1\n$CARGO_VERTICAL_OFFSET 0\n$CARGO_VISUAL_SCALE 1\n" : "$MIN_CURVE_RADIUS 1\n$DEFAULT_CURVE_RADIUS 2\n$MAX_CURVE_RADIUS 3\n$FORKLIFT_MAX_SAMPLES 32\n$MAX_SLOPE_COMPONENT 1\n")+
                "$SAMPLE_DISTANCE 1\n$MAX_SAMPLES 32\n$PLACEMENT_CLEARANCE 0\n$PHASE SOVIET_CONSTRUCTION_GROUNDWORKS\n$COST_RESOURCE workers 999\n");
            file=fixture.root/relative;
        }
        const auto paths=fixture.Paths(); const auto report=fixture.root/"costs.json";
        if(reg::ValidateEditorDefinition(paths.configRoot,file,paths.vfxRoot,paths.mediaRoot,report,L"mid",true)!=0) {
            std::ifstream input(report); std::cerr<<input.rdbuf(); return 2;
        }
        std::ifstream input(report); const std::string json((std::istreambuf_iterator<char>(input)),{});
        if(json.find(rail ? "\"constructionOwnership\":\"definition\"" : "\"constructionOwnership\":\"catalogue\"")==std::string::npos) return 3;
        if(!rail && (json.find("999")!=std::string::npos || json.find("\"base\":[]")==std::string::npos || json.find("\"amount\":1")==std::string::npos)) return 4;
    }
    std::cout<<"3 cost ownership/recipe projections passed\n";
    std::cout<<index<<" rail bridge contract cases passed\n";
}
