#include "vehicle_preview.h"
#include <algorithm>
#include <array>
#include <cassert>
#include <chrono>
#include <fstream>
#include <iostream>
#include <set>
#include <string>

namespace fs=std::filesystem;
using namespace native_viewer;
namespace {
void write(const fs::path& file,const std::string& text) {fs::create_directories(file.parent_path());std::ofstream stream(file,std::ios::binary);stream<<text;assert(stream.good());}
void mesh(const fs::path& file) {std::string bytes(20,'\0');bytes.replace(0,5,"B3DMH");write(file,bytes);}
void material(const fs::path& file) {write(file,"# comment\n$SUBMATERIAL body\n$TEXTURE 0 \"textures/a.dds\" // native media-relative\n$END\n");}
void example(const fs::path& media,const std::string& directory,int start,int end,const std::string& extra={}) {
    const auto path=media/directory;mesh(path/"main.nmf");material(path/"material.mtl");
    write(path/"script.ini","# comment\n$TYPE VEHICLETYPE_ROAD\n$RESOURCE_TRANSPORT_TYPE RESOURCE_TRANSPORT_OPEN\n$AVAILABLE "+std::to_string(start)+" "+std::to_string(end)+"\n"+extra+"\nend\n");
}
void settings(const fs::path& runtime,const std::string& text="old=BEFORE_1930\nmid=1930_1979\nlate=FROM_1980\nhideDLC=\n") {write(runtime/"config/core/settings.ini",text);}
void require(bool success,const std::string& message) {if(!success)throw std::runtime_error(message);}
}
int main(int argc,char** argv) {
    const auto temporary=fs::temp_directory_path()/("wo_vehicle_preview_"+std::to_string(std::chrono::steady_clock::now().time_since_epoch().count()));
    struct Cleanup {fs::path path;~Cleanup(){std::error_code ec;fs::remove_all(path,ec);}} cleanup{temporary};
    try {
        const auto media=temporary/"media_soviet",runtime=temporary/"WorldOverhaul";write(media/"textures/a.dds","texture");settings(runtime);
        const auto vehicle_model=media/"trains/wagon/main.nmf";mesh(vehicle_model);
        write(vehicle_model.parent_path()/"script.ini","// native wagon declaration\n$TYPE VEHICLETYPE_RAIL_VAGON\n");
        const auto road_model=media/"vehicles/truck/main.nmf";mesh(road_model);
        write(road_model.parent_path()/"script.ini","$TYPE VEHICLETYPE_ROAD // native road vehicle\n");
        const auto generic_model=media/"buildings/house/main.nmf";mesh(generic_model);
        write(generic_model.parent_path()/"script.ini","$TYPE BUILDINGTYPE_RESIDENTIAL\n");
        const auto invalid_model=media/"vehicles/invalid/main.nmf";mesh(invalid_model);
        write(invalid_model.parent_path()/"script.ini","$TYPE VEHICLETYPE_ROAD\n$TYPE BUILDINGTYPE_RESIDENTIAL\n");
        const auto loose_model=media/"loose/model.nmf";mesh(loose_model);
        require(is_vehicle_model(vehicle_model),"rail wagon script is detected as vehicle");
        require(is_vehicle_model(road_model),"road vehicle script is detected as vehicle");
        require(!is_vehicle_model(generic_model),"building script remains generic");
        require(!is_vehicle_model(invalid_model),"duplicate type script remains generic");
        require(!is_vehicle_model(loose_model),"model without sibling script remains generic");
        example(media,"vehicles/open_early",1929,1988);
        example(media,"vehicles/open_mid",1930,2001);
        example(media,"vehicles/open_midlast",1979,1999);
        example(media,"vehicles/open_late",1980,3000);
        material(media/"vehicles/open_mid/material_2.mtl");
        write(media/"vehicles/open_late/local texture.dds","texture");
        write(media/"vehicles/open_late/material.mtl","$SUBMATERIAL body\n$TEXTURE_MTL 0 \"local texture.dds\" // material-relative native texture\n$END\n");
        example(media,"vehicles/open_invalid",1982,3000,"$AVAILABLE 1980 2000\n");
        example(media,"vehicles/open_escaped",1985,3000);write(media/"vehicles/open_escaped/material.mtl","$TEXTURE 0 ../outside.dds\n");
        example(media,"vehicles/open_missing",1987,3000);fs::remove(media/"vehicles/open_missing/main.nmf");
        example(media,"vehicles/bust_test",1981,2000);write(media/"vehicles/bust_test/script.ini","$TYPE VEHICLETYPE_ROAD\n$RESOURCE_TRANSPORT_TYPE RESOURCE_TRANSPORT_PASSANGER\n$AVAILABLE 1981 2000\n");
        example(media,"trains/test_tram",1962,2000);write(media/"trains/test_tram/script.ini","$TYPE VEHICLETYPE_RAIL_LOCOMOTIVE\n$TRAINGROUP_TRAM\n$MOVEMENT_POWER_KW 100\n$AVAILABLE 1962 2000\n");
        example(media,"dlc3/vehicles/h_open",1850,1937,"$JOINT dlc3/vehicles/h_open/joint.nmf 1.25 -0.35\n$HORSE 0.6 0.0 2.75 DLC3_h_single\n$HORSE -0.6 0.0 2.75 DLC3_h_single\n");mesh(media/"dlc3/vehicles/h_open/joint.nmf");
        write(media/"dlc3/vehicles/h_single/script.ini","$HORSE 0 0 0 single\n$HORSE_MATERIAL dlc3/horse/material1.mtl\n$HORSE_MESH 0 dlc3/horse/horse_0.nmf dlc3/horse/horse_0.naf // idle\n");
        mesh(media/"dlc3/horse/horse_0.nmf");material(media/"dlc3/horse/material1.mtl");
        VehiclePreviewCatalogue::clear_cache();VehiclePreviewCatalogue catalogue(media,runtime);
        require(catalogue.candidates(VehiclePreviewKind::Truck,L"old").size()==2,"old starts only (including complete horse cart)");
        require(catalogue.candidates(VehiclePreviewKind::Truck,L"mid").size()==3,"mid inclusive and material variants");
        require(catalogue.candidates(VehiclePreviewKind::Truck,L"late").size()==1,"late starts only and invalid assets rejected");
        require(catalogue.candidates(VehiclePreviewKind::Truck,L"default").size()==3,"Default follows configured Mid");
        require(catalogue.candidates(VehiclePreviewKind::Truck,L"unknown").empty(),"unknown era must not pick fallback");
        require(!catalogue.select(VehiclePreviewKind::Trolley,L"old",1),"no newer-era trolley fallback");
        require(catalogue.select(VehiclePreviewKind::Trolley,L"late",1)->start_year==1981,"trolley matching");
        require(catalogue.select(VehiclePreviewKind::Tram,L"mid",1)->start_year==1962,"powered tram matching");
        for(std::uint64_t seed=0;seed<20;++seed)require(catalogue.select(VehiclePreviewKind::Truck,L"mid",seed)->id==catalogue.select(VehiclePreviewKind::Truck,L"mid",seed)->id,"deterministic selection");
        const auto old=catalogue.candidates(VehiclePreviewKind::Truck,L"old");
        const auto horse=std::find_if(old.begin(),old.end(),[](const auto& value){return value.id.starts_with("dlc3/");});
        require(horse!=old.end()&&horse->parts.size()==4,"cart requires body joint and both horses");
        require(horse->parts[1].joint_offset==1.25f,"joint longitudinal offset retained");
        require(horse->parts[2].x==-.6f&&horse->parts[3].x==.6f&&horse->parts[2].z==2.75f,"native horse positions mirror with vehicle X");
        require(catalogue.diagnostics().size()>=3,"invalid candidates report bounded diagnostic");
        // Runtime ranges are deliberately reread even while immutable native
        // metadata is cached; a selected installation can customize its years.
        settings(runtime,"old=BEFORE_1940\nmid=1940_1989\nlate=FROM_1990\n");VehiclePreviewCatalogue changed(media,runtime);
        require(changed.candidates(VehiclePreviewKind::Truck,L"old").size()==4,"custom boundary takes effect");
        require(changed.candidates(VehiclePreviewKind::Truck,L"late").empty(),"availability end does not create late eligibility");
        settings(runtime,"old=BEFORE_1930\nmid=1935_1979\nlate=FROM_1980\n");VehiclePreviewCatalogue invalid(media,runtime);
        require(invalid.candidates(VehiclePreviewKind::Truck,L"old").empty()&&!invalid.diagnostics().empty(),"invalid range cannot substitute display years");
        settings(runtime,"old=BEFORE_1930\nmid=1930_1979\nlate=FROM_1980\nold=BEFORE_1930\n");VehiclePreviewCatalogue duplicate(media,runtime);
        require(duplicate.candidates(VehiclePreviewKind::Truck,L"mid").empty(),"duplicate Core keys rejected");
        std::cout<<"Vehicle preview fixture checks passed\n";
        if(argc>1) {
            const auto installation=fs::path(argv[1]);VehiclePreviewCatalogue real(installation/"media_soviet",installation/"WorldOverhaul");
            for(const auto* era:{L"old",L"mid",L"late"}) {
                const auto trucks=real.candidates(VehiclePreviewKind::Truck,era),trams=real.candidates(VehiclePreviewKind::Tram,era),trolleys=real.candidates(VehiclePreviewKind::Trolley,era);
                require(!trucks.empty(),"tester must have truck examples for every configured era");
                require(!trams.empty(),"tester must have tram examples for every configured era");
                require(!trolleys.empty(),"tester must have trolley examples for every configured era");
                std::wcout<<era<<L": trucks="<<trucks.size()<<L", trams="<<trams.size()<<L", trolleys="<<trolleys.size()<<L"\n";
            }
            const auto choices=real.candidates(VehiclePreviewKind::Truck,L"old");
            const auto cart=std::find_if(choices.begin(),choices.end(),[](const auto& value){return value.id.starts_with("dlc3/vehicles/h_open:");});
            require(cart!=choices.end()&&cart->parts.size()==6,"tester h_open must include joint and all four horses");
            std::cout<<"Tester catalogue read-only checks passed; diagnostics="<<real.diagnostics().size()<<"\n";
            for(const auto& message:real.diagnostics())std::cout<<message<<'\n';
        }
        return 0;
    } catch(const std::exception& error){std::cerr<<"Vehicle preview test failed: "<<error.what()<<'\n';return 1;}
}
