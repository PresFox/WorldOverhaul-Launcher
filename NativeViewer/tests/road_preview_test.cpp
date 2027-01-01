#include "road_preview.h"
#include "rail_preview_descriptors.h"
#include "vehicle_preview.h"
#include "registry/tests/registry_test_fixture.h"
#include <algorithm>
#include <iostream>
#include <cmath>
#include <optional>
#include <stdexcept>
#include <fstream>
#include <iterator>
#include <cstring>
#include <set>

namespace {
void check_borrowed_bridge_material() {
    namespace reg = wo_infrastructure::registry;
    native_viewer::RailDescriptors descriptors;
    std::vector<reg::LoadedAsset> catalogue(2);
    auto& material = catalogue[0];
    material.kind = reg::AssetKind::Material;
    material.role = L"surface180";
    material.runtimeResource = material.createNativeObject = true;
    auto& slot = catalogue[1];
    slot.kind = reg::AssetKind::Texture;
    slot.role = L"surface180/slot0";
    slot.textureMaterialOwnerRole = material.role;
    slot.textureMaterialSlot = 0;
    slot.textureRotationDegrees = 180;
    slot.runtimeResource = slot.createNativeObject = true;
    std::wstring error;
    if (!descriptors.load(&descriptors, L"catalogue", catalogue, error))
        throw std::runtime_error("Could not load the bridge fixture's catalogue MTL.");

    // A bridge borrows the catalogue MTL. Its slot has already registered
    // the rotation on that material's descriptor.
    std::vector<reg::LoadedAsset> bridge{material, {}};
    bridge[0].role = L"LANE_1_SURFACE_TEXTURE";
    bridge[0].createNativeObject = false;
    bridge[1].role = L"PRIMARY_MATERIAL";
    bridge[1].kind = reg::AssetKind::Material;
    bridge[1].runtimeResource = true;
    if (!descriptors.load(&descriptors, L"bridge", bridge, error) ||
        !material.nativeObject || bridge[0].nativeObject != material.nativeObject ||
        descriptors.asset(bridge[0].nativeObject).textureRotationDegrees != 180 ||
        !bridge[1].nativeObject || bridge[1].nativeObject == material.nativeObject)
        throw std::runtime_error("Bridge lost its borrowed MTL rotation or failed to bind its paired MTL.");
}

void check_surface_uv_preview() {
    check_borrowed_bridge_material();
    wo_infrastructure::registry::testing::RegistryFixture fixture;
    const std::filesystem::path road_dir="config/roads/custom/surface_uv";
    const std::filesystem::path catalogue_dir="vfx/content/surfaces/fixture_surface_1";
    const std::filesystem::path alternate_dir="vfx/content/surfaces/alternate_surface_2";
    const auto dds_header=[](std::uint32_t width,std::uint32_t height) {
        std::string header(128,'\0');
        std::memcpy(header.data(),"DDS ",4);
        const std::uint32_t size=124;
        std::memcpy(header.data()+4,&size,4);
        std::memcpy(header.data()+12,&height,4);
        std::memcpy(header.data()+16,&width,4);
        return header;
    };
    for(const auto& directory:{road_dir,catalogue_dir,alternate_dir}) {
        fixture.Write(directory/"diffuse.dds",dds_header(512,2048));
        fixture.Write(directory/"normal.dds",dds_header(128,128));
        fixture.Write(directory/"spec.dds",dds_header(256,128));
        // Read the diffuse slot even when the MTL lists the other maps first.
        fixture.Write(directory/"pavement.mtl","$SUBMATERIAL pavement\n$TEXTURE_MTL 2 normal.dds\n"
            "$TEXTURE_MTL 0 diffuse.dds\n$TEXTURE_MTL 1 spec.dds\n$END\n");
    }
    fixture.Write(road_dir/"alternate.mtl","$SUBMATERIAL alternate\n$TEXTURE_MTL 0 diffuse.dds\n"
        "$TEXTURE_MTL 1 spec.dds\n$TEXTURE_MTL 2 normal.dds\n$END\n");
    fixture.Write(alternate_dir/"surface.dds",dds_header(512,2048));
    fixture.Write("vfx/content/surfaces/surfaces.json",R"({"eraSupported":0,"surfaces":[
        {"id":1,"internal_name":"fixture_surface","asset_directory":"fixture_surface_1","material":"pavement.mtl","blueprint":"surface.dds"},
        {"id":2,"internal_name":"alternate_surface","asset_directory":"alternate_surface_2","material":"pavement.mtl","blueprint":"surface.dds"}]})");
    fixture.Write(road_dir/"icon.png","offline icon");
    for(bool catalogue:{false,true}) {
        const std::string surface=catalogue?"$SURFACE fixture_surface_1":"$SURFACE_TEXTURE pavement.mtl";
        const std::string alternate=catalogue?"$SURFACE alternate_surface_2":"$SURFACE_TEXTURE alternate.mtl";
        const std::string foundation=catalogue?"$FOUNDATION_SURFACE fixture_surface_1":"$FOUNDATION_TEXTURE diffuse.dds";
        const auto lane=[](const std::string& material, const std::string& direction) {
            return "$LANE\n$WIDTH 4.6\n$DIRECTION "+direction+"\n"+material+"\n$SUPPORTS PEDESTRIANS\n$LANE_ADD\n";
        };
        const auto preview=[&](const std::string& lanes) {
            fixture.Write(road_dir/"surface_uv.ini","$INTERNAL_NAME surface_uv\n$NAME_STR Pavement\n$CATEGORY_ROAD_TWOWAY_SMALL\n"
                "$SUBCATEGORY_REGULAR\n$ICON icon.png\n$MAX_DRIVING_SPEED 90\n$MAX_WALKING_SPEED 80\n"+foundation+
                "\n$ROAD_LAYOUT_START\n"+lanes+"$ROAD_LAYOUT_END\n$INSTANT_CONSTRUCTION\n");
            return native_viewer::prepare_road_preview(fixture.root/"config",fixture.root/road_dir/"surface_uv.ini",
                fixture.root/"vfx",fixture.root/"media",L"default",120);
        };
        const auto result=preview(lane(surface,"A_TO_B")+lane(surface,"B_TO_A"));
        const std::string source=catalogue?"Catalogue":"Direct";
        if(result.layers.size()!=3)throw std::runtime_error(source+" preview lost its foundation or one of the two lane surfaces.");
        for(std::size_t index=0;index<result.layers.size();++index) {
            const auto& layer=result.layers[index];
            const bool direct_texture=index==0&&!catalogue;
            const auto expected_path=fixture.root/(catalogue?catalogue_dir:road_dir)/(direct_texture?"diffuse.dds":"pavement.mtl");
            const int expected_rotation=index==2?180:0;
            if(layer.material_path!=expected_path||layer.material_is_texture!=direct_texture||!layer.native_uv||layer.texture_rotation_degrees!=expected_rotation)
                throw std::runtime_error(source+" preview changed the authored pavement material or orientation on layer "+std::to_string(index));
            if(layer.vertices.size()<4)throw std::runtime_error(source+" preview produced an incomplete ribbon.");
            const auto& start=layer.vertices.front();
            const auto& right=layer.vertices[1];
            const auto& end=layer.vertices[layer.vertices.size()-2];
            const float width=index==0?9.2f:4.6f;
            const float period=width*4.f; // 2048 px along the road / 512 px across.
            const float phase=index==2?.61803399f:0.f;
            const float leftU=index==1?-1.f:0.f;
            if(std::abs(start.u-leftU)>.0001f||std::abs(right.x-start.x-width)>.0001f||std::abs(right.u-start.u-1.f)>.0001f||
                std::abs(end.z-start.z-120.f)>.0001f||std::abs(start.v-phase)>.0001f||
                std::abs(end.v-start.v-120.f/period)>.0001f)
                throw std::runtime_error(source+" preview used the wrong UV span or diffuse repeat on layer "+std::to_string(index));
        }

        // Neither a direction change nor the global lane index sets the rotation.
        // Switching materials starts a fresh run, even when returning to a prior material.
        const auto runs=preview(lane(surface,"A_TO_B")+lane(surface,"A_TO_B")+lane(surface,"B_TO_A")+
            lane(alternate,"B_TO_A")+lane(alternate,"A_TO_B")+lane(surface,"B_TO_A"));
        // Foundation, AAA, BB, A.
        constexpr std::array rotations{0, 0,180,0, 0,180, 0};
        if(runs.layers.size()!=rotations.size())throw std::runtime_error(source+" fixture lost a pavement ribbon.");
        for(std::size_t i=0;i<runs.layers.size();++i) {
            const auto& layer=runs.layers[i];
            if(layer.texture_rotation_degrees!=rotations[i])
                throw std::runtime_error(source+" consecutive-material rotation mismatch on layer "+std::to_string(i));
            const float phase=i==0?0.f:static_cast<float>(std::fmod((i-1)*0.6180339887498949,1.0));
            if(layer.vertices.empty()||std::abs(layer.vertices.front().v-phase)>.0001f)
                throw std::runtime_error(source+" longitudinal lane phase changed before rotation on layer "+std::to_string(i));
        }
    }
}

void check_tree_preview() {
    using wo_infrastructure::registry::testing::RegistryFixture;
    RegistryFixture fixture;fixture.Assets("config/roads/custom/trees");
    const std::string prefix="$INTERNAL_NAME trees\n$NAME_STR Trees\n$CATEGORY_ROAD_TWOWAY_SMALL\n$SUBCATEGORY_REGULAR\n$ICON icon.png\n"
        "$MAX_DRIVING_SPEED 90\n$MAX_WALKING_SPEED 80\n$FOUNDATION_SURFACE fixture_surface_1\n"
        "$ROAD_LAYOUT_START\n$LANE\n$WIDTH 4\n$DIRECTION BOTH\n$SURFACE fixture_surface_1\n$SUPPORTS PEDESTRIANS\n";
    const std::string suffix="$LANE_ADD\n$ROAD_LAYOUT_END\n$INSTANT_CONSTRUCTION\n";
    const auto prepare=[&](const std::string& blocks) {
        fixture.Write("config/roads/custom/trees/trees.ini",prefix+blocks+suffix);
        return native_viewer::prepare_road_preview(fixture.root/"config",fixture.root/"config/roads/custom/trees/trees.ini",fixture.root/"vfx",fixture.root/"media");
    };
    const auto result=prepare(
        "$TREE\n$POSITION LEFT\n$OFFSET 0.3\n$TREE_TYPE BirchExactCase\n$DISTANCE 40\n$SIZE 1\n$GROWTH 0\n$TREE_ADD\n"
        "$TREE\n$POSITION RIGHT\n$OFFSET 0.4\n$TREE_TYPE Pine\n$TREE_HOLE_MODEL tree_hole_plain_6\n$DISTANCE 40\n$SIZE 125\n$GROWTH 1\n$TREE_ADD\n"
        "$TREE\n$POSITION CENTER\n$OFFSET -0.2\n$TREE_TYPE Oak\n$TREE_HOLE_MODEL tree_hole_native_5\n$DISTANCE 40\n$SIZE 60\n$GROWTH 0\n$TREE_ADD\n");
    // Three rows spaced 40 m from station zero through the default 250 m road.
    if(result.trees.size()!=21||result.accessories.size()!=21)throw std::runtime_error("Tree and surround placement counts differ.");
    std::set<std::string> ids;
    for(std::size_t i=0;i<result.trees.size();++i) {
        const auto& tree=result.trees[i];const auto& hole=result.accessories[i];
        if(!ids.insert(tree.id).second||tree.x!=hole.x||tree.y!=hole.y||tree.z!=hole.z)
            throw std::runtime_error("Tree is not paired with its own surround or has a duplicate identity.");
        const float expected=tree.type=="BirchExactCase"?-1.7f:tree.type=="Pine"?1.6f:tree.type=="Oak"?-.2f:1000.f;
        if(std::abs(tree.x-expected)>.001f)throw std::runtime_error("Tree lane anchor/offset or exact type name changed.");
    }
    if(!prepare("").trees.empty())throw std::runtime_error("Removed trees remain in road preview.");
    for(const auto* selector:{"$TREE_HOLE_MODEL missing_hole", "$PROP_MODEL fixture_prop_1"}) {
        bool rejected=false;
        try{(void)prepare(std::string("$TREE\n$POSITION CENTER\n$TREE_TYPE Oak\n")+selector+"\n$TREE_ADD\n");}
        catch(const std::exception&){rejected=true;}
        if(!rejected)throw std::runtime_error("Invalid tree-hole selector was accepted.");
    }
}
std::string preview_fixture_mesh() {
    // Minimal readable native position stream; this test never loads a GPU mesh.
    std::string mesh(20+0xE8+0x1C+36,'\0');std::memcpy(mesh.data(),"B3DMH",5);
    const auto integer=[&](std::size_t offset,std::uint32_t value){std::memcpy(mesh.data()+offset,&value,4);};
    integer(12,1);integer(20+0xE4,1);integer(20+0xE8+4,3);
    // Off-center X bounds expose incorrect recentering after native mirroring.
    const float points[]{-.1f,-.2f,-2.f,.5f,1.8f,2.f,.2f,0,0};
    std::memcpy(mesh.data()+20+0xE8+0x1C,points,sizeof(points));
    return mesh;
}
void check_footpath_preview() {
    wo_infrastructure::registry::testing::RegistryFixture fixture;
    fixture.Write("vfx/content/lights/fixture_lamp_1/primary.nmf",preview_fixture_mesh());
    // A new footpath has only a logical destination until Save. Its edited
    // text and icon live in the preview overlay; its surface and lamp come
    // from the real catalogue binding path.
    fixture.Write("cache/footpath-preview/draft.ini",
        "$INTERNAL_NAME walk\n$NAME_STR Walk\n$CATEGORY_PEDESTRIAN\n$SUBCATEGORY_ASPHALT\n$ICON path-icon.png\n"
        "$MAX_DRIVING_SPEED 25\n$MAX_WALKING_SPEED 80\n$FOUNDATION_SURFACE fixture_surface_1\n"
        "$LANE\n$WIDTH 3\n$DIRECTION BOTH\n$SURFACE fixture_surface_1\n$SUPPORTS PEDESTRIANS SERVICE_VEHICLES\n"
        "$CROSSING PEDESTRIANS SERVICE_VEHICLES\n$LIGHTS\n$POSITION LEFT\n$OFFSET 0.3\n$DISTANCE 14\n"
        "$LIGHT_MODEL fixture_lamp_1\n$LIGHTS_ADD\n$LANE_ADD\n$INSTANT_CONSTRUCTION\n");
    fixture.Write("cache/footpath-preview/path-icon.png","staged footpath icon");
    const auto path=native_viewer::prepare_road_preview(fixture.root/"config",fixture.root/"cache/footpath-preview/draft.ini",
        fixture.root/"vfx",fixture.root/"media",L"mid",100,fixture.root/"config/footpaths/custom/walk/walk.ini",true);
    const auto targets=[&](std::string_view kind) {
        return std::count_if(path.edit_targets.begin(),path.edit_targets.end(),[&](const auto& t){return t.kind==kind&&t.lane_index==0;});
    };
    if(path.width!=3||path.junction_scene||!path.crossing_stations.empty()||path.layers.size()!=2||
        path.accessories.size()!=8||path.lights.size()!=8||targets("light")!=8||targets("surface")!=3)
        throw std::runtime_error("Edited footpath lost its surface, lamp spacing or first-person targets.");
    for(const auto& lamp:path.accessories)
        if(lamp.shader_profile!=native_viewer::ModelShaderProfile::Roadside)
            throw std::runtime_error("Footpath streetlights must use the roadside model shader.");
}
void check_unwired_tram_preview() {
    using namespace native_viewer;
    wo_infrastructure::registry::testing::RegistryFixture fixture;
    const std::filesystem::path road="config/roads/custom/tram_test";
    fixture.Assets(road);
    fixture.Write("vfx/content/overlays/overlays.json",R"({"eraSupported":0,"overlays":[{
        "id":1,"internal_name":"tram","asset_directory":"tram_1","lane_token":"$LANE_SPECIAL_TRAM",
        "width_m":3.171,"textures":{"primary":"surface.dds","secondary":"surface.dds"},"blueprint_texture":"surface.dds"}]})");
    fixture.Write("vfx/tram_tracks_blueprint.dds","track blueprint");
    const std::string unwired="$LANE_SPECIAL_TRAM_UNWIRED\n$WIDTH 4.6\n$DIRECTION A_TO_B\n"
        "$SURFACE fixture_surface_1\n$SUPPORTS TRAMS\n$RENDER_CHANNEL 2\n";
    const std::string wired="$LANE_SPECIAL_TRAM\n$WIDTH 5.382\n$DIRECTION B_TO_A\n"
        "$SURFACE fixture_surface_1\n$SUPPORTS TRAMS\n$POLE_MODEL tram_fixture_tram_1\n$WIRES_TEXTURE wires.dds\n$LANE_ADD\n";
    const auto preview=[&](const std::string& extra, bool mixed=false) {
        fixture.Write(road/"tram_test.ini",std::string("$INTERNAL_NAME tram_test\n$NAME_STR Tram\n$CATEGORY_ROAD_TWOWAY_SMALL\n")+
            (mixed?"$SUBCATEGORY_TRAM\n":"$SUBCATEGORY_TRAM_UNWIRED\n")+
            "$ICON icon.png\n$MAX_DRIVING_SPEED 60\n$MAX_WALKING_SPEED 80\n$FOUNDATION_SURFACE fixture_surface_1\n"
            "$ROAD_LAYOUT_START\n"+unwired+extra+"$LANE_ADD\n"+(mixed?wired:"")+"$ROAD_LAYOUT_END\n$INSTANT_CONSTRUCTION\n");
        return prepare_road_preview(fixture.root/"config",fixture.root/road/"tram_test.ini",
            fixture.root/"vfx",fixture.root/"media",L"default",120);
    };
    const auto check=[&](const RoadPreviewData& data,bool mixed) {
        unsigned tracks{},wires{},poles{};
        for(const auto& layer:data.layers) {
            if(layer.shader_profile==SurfaceShaderProfile::Wire)++wires;
            if(layer.material_path!=fixture.root/"vfx/content/overlays/tram_1/surface.dds")continue;
            if(layer.vertices.size()<4)throw std::runtime_error("Tram preview has no track geometry.");
            const float a=layer.vertices[0].x,b=layer.vertices[1].x;
            const float center=mixed?(tracks==0?-5.382f:4.6f)*.5f:0.f;
            if(std::abs(std::abs(a-b)-3.171f)>.001f || std::abs((a+b)*.5f-center)>.001f)
                throw std::runtime_error("Tram track lost its catalogue width or lane centre.");
            ++tracks;
        }
        for(const auto& target:data.edit_targets)if(target.kind=="pole") {
            if(target.lane_index!=1)throw std::runtime_error("Unwired tram lane acquired a pole.");
            ++poles;
        }
        if(tracks!=(mixed?2:1)||wires!=(mixed?1:0)||(poles>0)!=mixed)
            throw std::runtime_error("Tram preview has incorrect track, wire or pole counts.");
    };
    // Neither a wire material nor a fallback pole exists for the unwired case.
    check(preview(""),false);
    fixture.Write(road/"wires.dds","wire texture");
    fixture.Write("vfx/wires_blueprint.dds","wire blueprint");
    check(preview("",true),true);
    for(const auto* equipment:{"$POLE_MODEL tram_fixture_tram_1","$POLE_MATERIAL mesh.mtl","$WIRES_TEXTURE wires.dds",
                              "$POSITION RIGHT","$DISTANCE 20","$ROTATION 90","$START_SPACING 5"}) {
        try {(void)preview(std::string(equipment)+"\n");}
        catch(const std::runtime_error& error) {
            if(std::string_view(error.what()).find("lane with wire")!=std::string_view::npos)continue;
            throw;
        }
        throw std::runtime_error(std::string("Unwired tram lane accepted ")+equipment);
    }
}
void check_traffic_preview() {
    if(native_viewer::parse_model_shader_profile("vehicle")!=native_viewer::ModelShaderProfile::Vehicle||
        std::string_view(native_viewer::shader_profile_name(native_viewer::ModelShaderProfile::Vehicle))!="vehicle")
        throw std::runtime_error("Vehicle shader profile does not round-trip through the command contract.");
    using wo_infrastructure::registry::testing::RegistryFixture;
    RegistryFixture fixture;fixture.Assets("config/roads/custom/traffic");
    fixture.Write("media/white.dds","CPU-only white texture");
    // The selected junction entry now supplies the crossing material.
    fixture.Assets("vfx/content/junctions/native_1");
    fixture.Write("vfx/content/junctions/native_1/pedestrian_crossing.dds","CPU-only crossing texture");
    std::string junction_catalogue=R"({"eraSupported":1,"junctions":[{
        "id":1,"internal_name":"native","name":"fixture","asset_directory":"native_1","era":{"default":{
        "pole_model":"primary.nmf","pole_material":"mesh.mtl","light_model":"secondary.nmf","light_material":"mesh.mtl",
        "glow":1,"lights":[{"light":"wait","offset":[0,0,0],"emissive":"surface.dds"}],
        "priority_main":{"pole_model":"primary.nmf","pole_material":"mesh.mtl","model":"secondary.nmf",
            "material":"mesh.mtl","offset":[0,0,0],"rotation":[0,0,0]},
        "priority_giveway":{"pole_model":"primary.nmf","pole_material":"mesh.mtl","model":"secondary.nmf",
            "material":"mesh.mtl","offset":[0,0,0],"rotation":[0,0,0]},
        "markings":[{"name":"pedestrian_crossing","texture":"pedestrian_crossing.dds"}],
        "construction_phases":[]}}}]})";
    fixture.Write("vfx/content/junctions/junctions.json",junction_catalogue);
    fixture.Write("config/core/settings.ini","eraOn=1\nold=BEFORE_1930\nmid=1930_1979\nlate=FROM_1980\n");
    auto mesh=preview_fixture_mesh();
    for(const auto* directory:{"vehicles/open_v3s","vehicles/gravel_t138","vehicles/open_avi","vehicles/bust_skd_14Tr","trains/russian_tram_t3"}) {
        fixture.Write(std::filesystem::path("media")/directory/"main.nmf",mesh);
        fixture.Write(std::filesystem::path("media")/directory/"material.mtl","$SUBMATERIAL example\n$TEXTURE 0 white.dds\n$END\n");
        if(std::string_view(directory)=="vehicles/open_avi")
            fixture.Write(std::filesystem::path("media")/directory/"material_2.mtl","$SUBMATERIAL example\n$TEXTURE 0 white.dds\n$END\n");
        const bool tram=std::string_view(directory).starts_with("trains/");
        const bool trolley=std::string_view(directory).find("bust_")!=std::string_view::npos;
        fixture.Write(std::filesystem::path("media")/directory/"script.ini",
            std::string("$TYPE ")+(tram?"VEHICLETYPE_TRAIN":"VEHICLETYPE_ROAD")+"\n$AVAILABLE 1950 1999\n"+
            (tram?"$TRAINGROUP_TRAM\n$MOVEMENT_POWER_KW 120\n":
                trolley?"$RESOURCE_TRANSPORT_TYPE RESOURCE_TRANSPORT_PASSANGER\n":"$RESOURCE_TRANSPORT_TYPE RESOURCE_TRANSPORT_OPEN\n"));
    }
    // One real-layout transform record before the position stream makes this
    // a readable citizen rig for Core's production ReadMeshBones validator.
    auto citizen_mesh=mesh;citizen_mesh.insert(20,0x124,'\0');
    std::uint32_t two=2,one=1;std::memcpy(citizen_mesh.data()+12,&two,4);std::memcpy(citizen_mesh.data()+20,&one,4);
    std::memcpy(citizen_mesh.data()+28,"DEF-head",8);
    const float citizen_points[]{-4.5f,-2.f,-3.f,8.5f,18.f,3.f,2.f,0,0}; // 1.3 m wide, 0.6 m deep after native scale.
    std::memcpy(citizen_mesh.data()+20+0x124+0xE8+0x1C,citizen_points,sizeof(citizen_points));
    for(const auto* name:{"worker1.nmf","worker2.nmf","workerin2.nmf","winter.nmf"})fixture.Write(std::filesystem::path("media/workers2")/name,citizen_mesh);
    for(const auto* name:{"worker1.mtl","worker4.mtl","workerin2_1.mtl","winter.mtl"})
        fixture.Write(std::filesystem::path("media/workers2")/name,"$SUBMATERIAL example\n$TEXTURE 0 white.dds\n$END\n");
    fixture.Write("vfx/core/citizens/citizens.json",R"({"models":[
        {"id":"one","mesh":"workers2/worker1.nmf"},{"id":"two","mesh":"workers2/worker2.nmf"},
        {"id":"woman","mesh":"workers2/workerin2.nmf"},{"id":"winter","mesh":"workers2/winter.nmf"}],
        "tree":{"looks":[{"model":"one","materials":["workers2/worker1.mtl"]},
          {"model":"two","materials":["workers2/worker4.mtl"]},{"model":"woman","materials":["workers2/workerin2_1.mtl"]}],
          "season":{"WINTER":{"looks":[{"model":"winter","materials":["workers2/winter.mtl"]}]}}}})");
    native_viewer::VehiclePreviewCatalogue::clear_cache();
    const auto lane=[](const char* width,const char* direction,const char* supports,bool divider=false,const char* crossing="NONE") {
        return std::string(divider?"$LANE_SPECIAL_DIVIDER\n":"$LANE\n")+"$WIDTH "+width+"\n$DIRECTION "+direction+"\n$SURFACE fixture_surface_1\n$SUPPORTS "+supports+"\n"+
            (crossing?std::string("$CROSSING ")+crossing+"\n":"")+"$LANE_ADD\n";
    };
    const auto prepare=[&](const std::string& lanes,native_viewer::RoadPreviewSceneOptions scene={}) {
        fixture.Write("config/roads/custom/traffic/traffic.ini","$INTERNAL_NAME traffic\n$NAME_STR Traffic\n$CATEGORY_ROAD_TWOWAY_SMALL\n$SUBCATEGORY_REGULAR\n$ICON icon.png\n$MAX_DRIVING_SPEED 90\n$MAX_WALKING_SPEED 80\n$FOUNDATION_SURFACE fixture_surface_1\n$ROAD_LAYOUT_START\n"+lanes+"$ROAD_LAYOUT_END\n$INSTANT_CONSTRUCTION\n");
        // The density and crossing assertions below use a fixed 200 m stretch.
        return native_viewer::prepare_road_preview(fixture.root/"config",fixture.root/"config/roads/custom/traffic/traffic.ini",fixture.root/"vfx",fixture.root/"media",L"default",200,{},false,{},scene);
    };
    const auto result=prepare(lane("1.8","BOTH","PEDESTRIANS")+lane("4.6","A_TO_B","ROAD_VEHICLES")+
        lane("4.6","B_TO_A","ROAD_VEHICLES")+lane("4.6","B_TO_A","TRAMS")+lane("4.6","A_TO_B","TROLLEYBUSES")+lane("1","NONE","NONE",true));
    const std::array<float,5> centers{-9.7f,-6.5f,-1.9f,2.7f,7.3f};
    const std::array<const char*,5> kinds{"citizen","truck","truck","tram","trolley"};
    std::array<unsigned,5> counts{};bool forward_citizen=false,reverse_citizen=false;
    std::set<std::filesystem::path> citizen_models,citizen_materials;
    for(const auto& object:result.accessories) {
        if(!object.id.starts_with("road_traffic_lane_"))throw std::runtime_error("Unexpected traffic fixture accessory.");
        const auto lane_index=static_cast<unsigned>(object.id[18]-'0');
        if(lane_index>=counts.size()||object.id.find(kinds[lane_index])==std::string::npos)throw std::runtime_error("Representative ignores lane access.");
        ++counts[lane_index];
        const float transformed_center=object.x+(object.yaw_degrees==0?1:-1)*(object.mirror_x?-.2f:.2f);
        if(std::abs(transformed_center-centers[lane_index])>.001f)throw std::runtime_error("Representative is not centered in its definition lane after mirroring.");
        if(!object.mirror_x||object.shader_profile!=native_viewer::ModelShaderProfile::Vehicle)
            throw std::runtime_error("Vehicle example lost native X mirroring or its glass shader.");
        if(object.yaw_degrees!=(lane_index==2||lane_index==3?180.f:0.f))throw std::runtime_error("Representative nose disagrees with authored direction.");
        if(object.y<=.2f)throw std::runtime_error("Representative did not account for surface elevation and model minY.");
    }
    const auto citizen_center=[](const native_viewer::RoadPreviewAccessory& object) {
        return object.x+.2f*std::cos(object.yaw_degrees*3.14159265359f/180.f);
    };
    const auto citizen_footprint=[&](const native_viewer::RoadPreviewAccessory& object) {
        const float yaw=object.yaw_degrees*3.14159265359f/180.f;
        const float x=citizen_center(object),z=object.z-.2f*std::sin(yaw);
        const float half_x=.65f*std::abs(std::cos(yaw))+.3f*std::abs(std::sin(yaw));
        const float half_z=.3f*std::abs(std::cos(yaw))+.65f*std::abs(std::sin(yaw));
        return std::array<float,4>{x,z,half_x,half_z};
    };
    const auto check_crowd=[&](const native_viewer::RoadPreviewData& road) {
        if(road.seasonal_citizens[0].size()!=road.seasonal_citizens[1].size()||road.seasonal_citizens[0].size()!=road.seasonal_citizens[2].size())
            throw std::runtime_error("Citizen density changes with viewing season.");
        for(std::size_t i=0;i<road.seasonal_citizens[0].size();++i) {
            const auto& base=road.seasonal_citizens[0][i];
            if(base.mirror_x||base.shader_profile!=native_viewer::ModelShaderProfile::Generic||base.scale!=.1f)
                throw std::runtime_error("Citizen acquired a vehicle profile or wrong native scale.");
            for(const auto& season:road.seasonal_citizens) {
                const auto& person=season[i];
                if(person.id!=base.id||person.x!=base.x||person.y!=base.y||person.z!=base.z||person.yaw_degrees!=base.yaw_degrees)
                    throw std::runtime_error("Viewing season changed citizen identity or placement.");
            }
            for(std::size_t j=0;j<i;++j) {
                const auto& other=road.seasonal_citizens[0][j];
                const auto a=citizen_footprint(base),b=citizen_footprint(other);
                if(std::abs(a[0]-b[0])<a[2]+b[2]+.149f&&std::abs(a[1]-b[1])<a[3]+b[3]+.149f)
                    throw std::runtime_error("Citizens overlap one another.");
            }
        }
    };
    check_crowd(result);
    for(const auto& object:result.seasonal_citizens[0]) {
        if(!object.id.starts_with("road_traffic_lane_0_citizen_"))throw std::runtime_error("Citizen placed in a lane without pedestrian access.");
        ++counts[0];forward_citizen|=object.yaw_degrees==0;reverse_citizen|=object.yaw_degrees==180;
        citizen_models.insert(object.mesh_path);citizen_materials.insert(object.material_path);
        if(std::abs(citizen_center(object)-centers[0])+.65f> .9f-.059f)throw std::runtime_error("Citizen body escaped its lane.");
    }
    // One truck per 40 m, up to two complete public transport vehicles per lane.
    if(counts!=std::array<unsigned,5>{20,5,5,2,2}||!forward_citizen||!reverse_citizen)
        throw std::runtime_error("Missing road users or bidirectional citizens at the new density.");
    if(citizen_models.size()!=3||citizen_materials.size()<3)throw std::runtime_error("Citizens lack different meshes and outfits.");
    std::array<std::set<std::filesystem::path>,2> truck_models;
    std::array<std::vector<float>,2> truck_stations;
    for(const auto& object:result.accessories)if(object.id.find("_truck_")!=std::string::npos) {
        const auto index=static_cast<unsigned>(object.id[18]-'1');
        truck_models[index].insert(object.mesh_path);truck_stations[index].push_back(object.z);
    }
    std::set<std::filesystem::path> all_trucks=truck_models[0];all_trucks.insert(truck_models[1].begin(),truck_models[1].end());
    if(all_trucks.size()<2)throw std::runtime_error("Road users lack varied truck silhouettes.");
    // At 40 m spacing the stagger is 13 * 40/70 m between these lanes.
    for(float a:truck_stations[0])for(float b:truck_stations[1])if(std::abs(a-b)<13.f*40.f/70.f-.001f)
        throw std::runtime_error("Adjacent lane examples form side-by-side rows.");
    unsigned arrow_layers=0;
    for(const auto& arrows:result.layers)if(arrows.id.starts_with("road_direction_lane_")) {
        if(arrows.id=="road_direction_lane_0_")throw std::runtime_error("Pedestrian-only lane has direction arrows.");
        ++arrow_layers;
        for(std::size_t i=0;i<arrows.indices.size();i+=3) {
            const auto& a=arrows.vertices[arrows.indices[i]],&b=arrows.vertices[arrows.indices[i+1]],&c=arrows.vertices[arrows.indices[i+2]];
            if((b.z-a.z)*(c.x-a.x)-(b.x-a.x)*(c.z-a.z)<=0)throw std::runtime_error("Preview arrow does not face upward.");
        }
    }
    if(arrow_layers!=4)throw std::runtime_error("Only vehicle-access lanes need arrows; pedestrian lanes and dividers must not receive them.");
    if(!result.crossing_stations.empty())throw std::runtime_error("Explicit crossing opt-out still has preview crossing scenes.");
    const auto crossing_lanes=[&](const char* policy) {
        return lane("1.8","BOTH","PEDESTRIANS",false,"PEDESTRIANS")+
            lane("4.6","B_TO_A","ROAD_VEHICLES",false,policy)+lane("4.6","A_TO_B","ROAD_VEHICLES",false,policy)+
            lane("1.8","BOTH","PEDESTRIANS",false,"PEDESTRIANS");
    };
    for(const auto* policy:{"PEDESTRIANS",static_cast<const char*>(nullptr)}) {
        const auto crossing=prepare(crossing_lanes(policy));
        if(crossing.crossing_stations.size()!=2||std::abs(crossing.crossing_stations[0]+crossing.length/6)>1e-4f||
            std::abs(crossing.crossing_stations[1]-crossing.length/6)>1e-4f)
            throw std::runtime_error("Enabled/default crossings are not at one-third and two-thirds of the preview road.");
        unsigned marks=0,stopped=0,crossers=0;bool across_left=false,across_right=false;
        for(const auto& layer:crossing.layers)if(layer.id.starts_with("road_crossing_")) {
            ++marks;if(!layer.native_uv||layer.material_path.filename()!=L"pedestrian_crossing.dds")throw std::runtime_error("Crossing lost production UVs or its authored texture.");
        }
        if(marks!=4)throw std::runtime_error("Crosswalk paint must cover both travel lanes at both stations.");
        for(const auto& object:crossing.accessories)if(object.id.starts_with("road_traffic_")) {
            const float sign=object.yaw_degrees==0?1.f:-1.f;
            const auto station=*std::min_element(crossing.crossing_stations.begin(),crossing.crossing_stations.end(),[&](float a,float b){return std::abs(object.z-a)<std::abs(object.z-b);});
            const float front=object.z+sign*2.f;
            // The preview also places distributed traffic away from the stop lines.
            if(std::abs(station-front)>crossing.crossing_width*.5f+2.f)continue;
            ++stopped;
            if(std::abs((station-front)*sign-(crossing.crossing_width*.5f+1.2f))>1e-3f)
                throw std::runtime_error("Vehicle nose is not waiting before its crossing in the lane's travel direction.");
        }
        for(const auto& object:crossing.seasonal_citizens[0])if(object.id.find("_crossing_")!=std::string::npos) {
            ++crossers;across_left|=object.yaw_degrees==270;across_right|=object.yaw_degrees==90;
            const float sign=object.yaw_degrees==90?1.f:-1.f;
            const float center_z=object.z-sign*.2f;
            if(std::none_of(crossing.crossing_stations.begin(),crossing.crossing_stations.end(),[&](float z){return std::abs(center_z-z)<1e-3f;}))
                throw std::runtime_error("Crossing citizen's off-centre mesh is not anchored on the crossing.");
            for(const auto& season:crossing.seasonal_citizens) {
                const auto same=std::find_if(season.begin(),season.end(),[&](const auto& p){return p.id==object.id;});
                if(same==season.end()||same->x!=object.x||same->z!=object.z||same->yaw_degrees!=object.yaw_degrees)
                    throw std::runtime_error("Season change moved or removed a crossing citizen.");
            }
        }
        if(stopped!=4||crossers!=4||!across_left||!across_right)throw std::runtime_error("Both crossings require stopped traffic and citizens crossing in both directions.");
    }
    const std::string legacy=R"("texture":"pedestrian_crossing.dds")";
    junction_catalogue.replace(junction_catalogue.find(legacy),legacy.size(),R"("material":"mesh.mtl")");
    fixture.Write("vfx/content/junctions/junctions.json",junction_catalogue);
    const auto mtl_crossing=prepare(crossing_lanes("PEDESTRIANS"));
    if(std::none_of(mtl_crossing.layers.begin(),mtl_crossing.layers.end(),[](const auto& layer){
        return layer.id.starts_with("road_crossing_") && !layer.material_is_texture && layer.material_path.filename()==L"mesh.mtl";
    }))throw std::runtime_error("The installed junction format must resolve the crossing MTL.");
    if(!prepare(crossing_lanes("NONE")).crossing_stations.empty())throw std::runtime_error("Sidewalk traversal overrode the road-wide crossing opt-out.");
    const auto narrow=prepare(lane("1","BOTH","PEDESTRIANS"));
    for(const auto& season:narrow.seasonal_citizens)if(!season.empty())
        throw std::runtime_error("Narrow lane shrank a citizen or forced an overwide body into the lane.");
    const auto reverse=prepare(lane("4.6","B_TO_A","ROAD_VEHICLES"));
    for(const auto& object:reverse.accessories)if(object.yaw_degrees!=180)throw std::runtime_error("One-way normalization erased the editor's authored reverse direction.");
    const auto arrow=std::find_if(reverse.layers.begin(),reverse.layers.end(),[](const auto& layer){return layer.id.starts_with("road_direction_");});
    if(arrow==reverse.layers.end()||arrow->vertices[6].z>=arrow->vertices[0].z)throw std::runtime_error("Reverse-only lane arrows do not follow authored direction.");
    const auto shared=prepare(lane("4.6","A_TO_B","ROAD_VEHICLES PEDESTRIANS"));
    unsigned shared_people=0,shared_cars=0;
    check_crowd(shared);
    if(shared.crossing_stations.size()!=2)throw std::runtime_error("Shared pedestrian access must retain native crossing permission.");
    for(const auto& object:shared.seasonal_citizens[0]) {
        if(object.id.find("_crossing_")!=std::string::npos)continue;
        ++shared_people;if(std::abs(citizen_center(object))<1.58f)throw std::runtime_error("Shared-lane citizens overlap the vehicle center.");
    }
    for(const auto& object:shared.accessories)if(object.id.find("truck")!=std::string::npos)++shared_cars;
    if(shared_people!=20||shared_cars!=5)throw std::runtime_error("Shared-lane preview lost an allowed road-user kind.");
    const auto paired_shared=prepare(lane("4.6","B_TO_A","ROAD_VEHICLES PEDESTRIANS")+lane("4.6","A_TO_B","ROAD_VEHICLES PEDESTRIANS"));
    std::array<unsigned,2> outer_people{};std::array<bool,2> outer_forward{},outer_reverse{};
    check_crowd(paired_shared);
    for(const auto& object:paired_shared.seasonal_citizens[0]) {
        if(object.id.find("_crossing_")!=std::string::npos)continue;
        const auto index=static_cast<unsigned>(object.id[18]-'0');
        const float center=object.x+(object.yaw_degrees==0?.2f:-.2f);
        if(index>1||(index==0?center>-3.88f:center<3.88f))throw std::runtime_error("Shared-lane citizens moved toward the road center instead of the outer edge.");
        ++outer_people[index];outer_forward[index]|=object.yaw_degrees==0;outer_reverse[index]|=object.yaw_degrees==180;
    }
    if(outer_people!=std::array<unsigned,2>{20,20}||!outer_forward[0]||!outer_forward[1]||!outer_reverse[0]||!outer_reverse[1])throw std::runtime_error("Outer-edge citizens must face both ways on each shared lane.");
    // Authored lane objects occupy their ground before walkers are sampled.
    // Use real-layout synthetic bounds, rather than the registry's placeholder
    // meshes, to exercise prop/tree-hole footprints as well as lamp bases.
    for(const auto* owned:{"vfx/content/props/fixture_prop_1/primary.nmf",
        "vfx/content/lights/fixture_lamp_1/primary.nmf","vfx/content/tree_holes/tree_hole_native_5/primary.nmf"})
        fixture.Write(owned,mesh);
    // Divider paths reserve full ground extents, including repeats whose
    // origins are outside the painted crossing. No installed fixture writes.
    fixture.Write("config/builder_constants.ini","$ROAD_REPEATED_OBJECT_START_FRACTION 0\n");
    for(const auto* kind:{"prop","lamp","tree"}) for(const int rotation:{0,90}) {
        if(std::string(kind)=="tree"&&rotation!=0)continue; // native TREE blocks have no rotation token
        const std::string start=std::string(kind)=="prop"?"$MESH":std::string(kind)=="lamp"?"$LIGHTS":"$TREE";
        const std::string model=std::string(kind)=="prop"?"$PROP_MODEL fixture_prop_1":std::string(kind)=="lamp"?
            "$LIGHT_MODEL fixture_lamp_1":"$TREE_TYPE Oak\n$TREE_HOLE_MODEL tree_hole_native_5\n$SIZE 100\n$GROWTH 0";
        const auto prepare_divider=[&](const char* policy,native_viewer::RoadPreviewSceneOptions scene={}) {
            auto divider=lane("4","NONE","NONE",true,policy);
            divider.insert(divider.find("$LANE_ADD"),start+"\n$POSITION CENTER\n$OFFSET 0\n$DISTANCE 66\n"+
                (std::string(kind)=="tree"?std::string{}:"$ROTATION "+std::to_string(rotation)+"\n")+model+"\n"+start+"_ADD\n");
            return prepare(lane("4.6","B_TO_A","ROAD_VEHICLES",false,policy)+divider+
                lane("4.6","A_TO_B","ROAD_VEHICLES",false,policy),scene);
        };
        // A 200 m bend has repeats at 0, 66, 132 and 198 m. The third is
        // on a railway. The last lies beyond the length of the chord.
        native_viewer::RoadPreviewSceneOptions scene{native_viewer::RoadPreviewScene::Curve};
        scene.curve=90;
        scene.rail_openings.push_back({32,5,0});
        const auto curved=prepare_divider("PEDESTRIANS",scene);
        if(curved.accessories.size()!=3||!curved.crossing_stations.empty()||curved.motion_routes.empty()||
           curved.trees.size()!=(std::string(kind)=="tree"?3:0)||curved.lights.size()!=(std::string(kind)=="lamp"?3:0))
            throw std::runtime_error("Scene road lost repeats, left an orphan at the crossing or added editor examples.");
        scene.roadside_objects=false;
        const auto bare=prepare_divider("PEDESTRIANS",scene);
        if(!bare.accessories.empty()||!bare.lights.empty()||!bare.trees.empty()||bare.motion_routes.size()!=curved.motion_routes.size())
            throw std::runtime_error("Disabling scene road objects must leave the traffic routes intact.");
        const auto off=prepare_divider("NONE"),on=prepare_divider("PEDESTRIANS");
        if(std::count_if(on.layers.begin(),on.layers.end(),[](const auto& p){return p.id.starts_with("road_divider_passage_");})!=2||
            std::any_of(off.layers.begin(),off.layers.end(),[](const auto& p){return p.id.starts_with("road_divider_passage_");}))
            throw std::runtime_error("Divider paving does not follow pedestrian crossing permission.");
        unsigned kept=0,removed=0;
        for(const auto& original:off.accessories) {
            if(!original.id.starts_with("road_object_"))continue;
            float minx=original.x-.3f,maxx=original.x+.3f,minz=original.z-.3f,maxz=original.z+.3f;
            if(std::string(kind)!="lamp") {
                if(std::string(kind)!="tree") { minx=minz=1e6f;maxx=maxz=-1e6f; }
                const float angle=original.yaw_degrees*3.14159265359f/180;
                for(float x:{-.1f,.5f})for(float z:{-2.f,2.f}) {
                    const float local=original.mirror_x?-x:x;
                    const float px=original.x+std::cos(angle)*local+std::sin(angle)*z;
                    const float pz=original.z-std::sin(angle)*local+std::cos(angle)*z;
                    minx=std::min(minx,px);maxx=std::max(maxx,px);minz=std::min(minz,pz);maxz=std::max(maxz,pz);
                }
            }
            const bool blocked=minx<2.15f&&maxx> -2.15f&&std::any_of(on.crossing_stations.begin(),on.crossing_stations.end(),
                [&](float s){return minz<s+.65f&&maxz>s-.65f;});
            const bool present=std::any_of(on.accessories.begin(),on.accessories.end(),[&](const auto& p){return p.id.starts_with("road_object_")&&
                p.x==original.x&&p.z==original.z&&p.yaw_degrees==original.yaw_degrees;});
            if(present==blocked)throw std::runtime_error("Divider obstruction remained or a distant repeat moved/disappeared.");
            present?++kept:++removed;
        }
        if(!kept||!removed)throw std::runtime_error("Divider fixture must exercise both removed and preserved objects.");
        if(std::string(kind)=="tree"&&on.trees.size()!=kept)throw std::runtime_error("Tree and surround were not omitted together.");
        if(std::string(kind)=="lamp"&&on.lights.size()!=kept)throw std::runtime_error("Removed lamp left a floating light effect.");
    }
    fixture.Write("config/builder_constants.ini","");
    const auto baseline=prepare(lane("1.8","BOTH","PEDESTRIANS"));
    for(const auto* kind:{"prop","lamp","tree"}) {
        const std::string selected=std::string(kind)=="prop"?
            "$MESH\n$POSITION CENTER\n$OFFSET 0\n$DISTANCE 10\n$PROP_MODEL fixture_prop_1\n$MESH_ADD\n":std::string(kind)=="lamp"?
            "$LIGHTS\n$POSITION CENTER\n$OFFSET 0\n$DISTANCE 10\n$LIGHT_MODEL fixture_lamp_1\n$LIGHTS_ADD\n":
            "$TREE\n$POSITION CENTER\n$OFFSET 0\n$DISTANCE 10\n$TREE_TYPE Oak\n$TREE_HOLE_MODEL tree_hole_native_5\n$SIZE 100\n$GROWTH 0\n$TREE_ADD\n";
        auto content_lane=lane("1.8","BOTH","PEDESTRIANS");
        content_lane.insert(content_lane.find("$LANE_ADD"),selected);
        const auto content=prepare(content_lane);check_crowd(content);
        if(content.accessories.empty())throw std::runtime_error("Obstacle test did not load any lane content.");
        bool changed=content.seasonal_citizens[0].size()!=baseline.seasonal_citizens[0].size();
        for(const auto& person:content.seasonal_citizens[0]) {
            const auto original=std::find_if(baseline.seasonal_citizens[0].begin(),baseline.seasonal_citizens[0].end(),[&](const auto& old){return old.id==person.id;});
            changed|=original==baseline.seasonal_citizens[0].end()||original->z!=person.z;
            for(const auto& obstacle:content.accessories) {
                float low_x=obstacle.x-.3f,high_x=obstacle.x+.3f,low_z=obstacle.z-.3f,high_z=obstacle.z+.3f;
                if(std::string(kind)!="lamp") {
                    low_x=low_z=1e6f;high_x=high_z=-1e6f;
                    const float radians=obstacle.yaw_degrees*3.14159265359f/180;
                    for(float px:{-.1f,.5f})for(float pz:{-2.f,2.f}) {
                        const float x=obstacle.x+std::cos(radians)*px-std::sin(radians)*pz;
                        const float z=obstacle.z+std::sin(radians)*px+std::cos(radians)*pz;
                        low_x=std::min(low_x,x);high_x=std::max(high_x,x);low_z=std::min(low_z,z);high_z=std::max(high_z,z);
                    }
                }
                const float cx=citizen_center(person);
                if(cx-.65f<high_x+.149f&&cx+.65f+.149f>low_x&&person.z-.3f<high_z+.149f&&person.z+.3f+.149f>low_z)
                    throw std::runtime_error(std::string("Citizen overlaps ")+kind+" ground footprint.");
            }
        }
        if(!changed)throw std::runtime_error("Lane content did not displace or reduce overlapping pedestrians.");
    }
    fixture.Write("config/roads/custom/traffic/wires.dds","CPU-only contact wire texture");
    fixture.Write("vfx/wires_blueprint.dds","CPU-only shared contact wire blueprint");
    fixture.Write("vfx/tram_tracks_blueprint.dds","CPU-only shared tram track blueprint");
    for(const auto* type:{"TRAM","TROLLEY"}) {
        const auto wired=prepare(std::string("$LANE_SPECIAL_")+type+"\n$WIDTH 4.6\n$DIRECTION A_TO_B\n$SURFACE fixture_surface_1\n$SUPPORTS ROAD_VEHICLES\n$POLE_MODEL rail_catenary_fixture_pole_1\n$WIRES_TEXTURE wires.dds\n$LANE_ADD\n");
        bool has_overhead_wire=false,has_arrows=false,has_traffic=false;
        for(const auto& layer:wired.layers)for(const auto& vertex:layer.vertices) {
            if(layer.id.starts_with("road_direction_")) {
                has_arrows=true;if(vertex.y>2)throw std::runtime_error("Special-lane direction arrow was placed on overhead wires.");
            }else has_overhead_wire|=vertex.y>4;
        }
        for(const auto& object:wired.accessories)if(object.id.starts_with("road_traffic_")) {
            has_traffic=true;if(object.y>2)throw std::runtime_error("Special-lane vehicle was placed on overhead wires.");
        }
        if(!has_overhead_wire||!has_arrows||!has_traffic)throw std::runtime_error("Special-lane elevation regression did not exercise wires, arrows and vehicles.");
    }
    // Missing texture dependencies are optional illustration failures, not road failures.
    for(const auto* material:{"vehicles/open_v3s/material.mtl","vehicles/gravel_t138/material.mtl","vehicles/open_avi/material.mtl","vehicles/open_avi/material_2.mtl"})
        fixture.Write(std::filesystem::path("media")/material,"$SUBMATERIAL example\n$TEXTURE 0 missing.dds\n$END\n");
    native_viewer::VehiclePreviewCatalogue::clear_cache();
    if(!prepare(lane("4.6","A_TO_B","ROAD_VEHICLES")).accessories.empty())throw std::runtime_error("Missing representative textures were not skipped.");
}
void add_seasonal_fixture_props(const wo_infrastructure::registry::testing::RegistryFixture& fixture) {
    const auto catalogue_file=fixture.root/"vfx/content/props/props.json";
    std::ifstream input(catalogue_file,std::ios::binary);
    std::string catalogue{std::istreambuf_iterator<char>(input),{}};
    const auto end=catalogue.rfind("]}");
    if(end==std::string::npos)throw std::runtime_error("Unexpected fixture catalogue shape.");
    std::string records;
    // Both entries deliberately reuse the same roles, while materials live
    // away from the mesh directory. Binding must use the owning load batch.
    for(unsigned id:{2u,3u}) {
        const auto directory="fixture_seasonal_"+std::to_string(id);
        records+=",{\"id\":"+std::to_string(id)+",\"internal_name\":\"fixture_seasonal\",\"asset_directory\":\""+directory+"\",\"seasonal\":true,\"era\":{";
        bool first=true;
        for(const auto* era:{"default","old","mid","late"}) {
            if(!first)records+=',';first=false;
            const auto prefix=std::string(era)+"/";
            const auto asset_root=std::filesystem::path("vfx/content/props")/directory;
            fixture.Assets(asset_root/era);
            fixture.Write(asset_root/prefix/"variants/surface.dds","offline seasonal texture fixture");
            fixture.Write(asset_root/prefix/"models/primary.nmf","offline seasonal mesh fixture");
            records+="\""+std::string(era)+"\":{\"model\":\""+prefix+"models/primary.nmf\",\"construction_phases\":[],\"material_variants\":{";
            bool first_season=true;
            for(const auto* season:{"grow","harvest","winter"}) {
                if(!first_season)records+=',';first_season=false;
                const auto material=prefix+"variants/"+season+".mtl";
                fixture.Write(asset_root/material,"$SUBMATERIAL fixture\n$TEXTURE_MTL 0 surface.dds\n$TEXTURE_MTL 1 surface.dds\n$TEXTURE_MTL 2 surface.dds\n$END\n");
                records+="\""+std::string(season)+"\":\""+material+"\"";
            }
            records+="}}";
        }
        records+="}}";
    }
    catalogue.insert(end,records);
    fixture.Write("vfx/content/props/props.json",catalogue);
}
// Each fixture prop starts at station zero and repeats every 10 m, including the end.
std::size_t prop_count(float length) {return 1+static_cast<std::size_t>(length/10.f);}
void check_seasonal_accessories(const native_viewer::RoadPreviewData& result,const std::wstring& era) {
    std::size_t seasonal_count=0,normal_count=0;
    for(const auto& object:result.accessories) {
        const auto& variants=object.seasonal_material_paths;
        if(variants[0].empty()) {
            if(!variants[1].empty()||!variants[2].empty()||object.material_path.filename()!=L"mesh.mtl")
                throw std::runtime_error("Nonseasonal prop acquired seasonal data.");
            ++normal_count;continue;
        }
        const auto era_root=object.mesh_path.parent_path().parent_path();
        if(era_root.filename()!=era)throw std::runtime_error("Seasonal model resolved the wrong era.");
        const auto owner=era_root.parent_path().filename().wstring();
        if(owner!=L"fixture_seasonal_2"&&owner!=L"fixture_seasonal_3")throw std::runtime_error("Unexpected seasonal fixture owner.");
        const std::array<std::wstring,3> names{L"grow",L"harvest",L"winter"};
        for(std::size_t i=0;i<variants.size();++i)
            if(variants[i]!=(era_root/L"variants"/(names[i]+L".mtl"))||!std::filesystem::is_regular_file(variants[i]))
                throw std::runtime_error("Seasonal material escaped its owning entry/era or is missing.");
        if(object.material_path!=variants[1])throw std::runtime_error("Seasonal preview does not initially use harvest.");
        ++seasonal_count;
    }
    if(seasonal_count!=2*prop_count(result.length)||normal_count!=prop_count(result.length))
        throw std::runtime_error("Seasonal/nonseasonal fixture placement counts changed.");
}
}
int wmain(int argc,wchar_t** argv) {
    if(argc==2&&std::wstring_view(argv[1])==L"--tram-unwired") {
        try {check_unwired_tram_preview();std::cout<<"PASS tram lanes with and without overhead wires.\n";return 0;}
        catch(const std::exception& e){std::cerr<<e.what()<<'\n';return 1;}
    }
    if(argc==2&&std::wstring_view(argv[1])==L"--surface-uv") {
        try {check_surface_uv_preview();std::cout<<"PASS direct and catalogue pavement UVs.\n";return 0;}
        catch(const std::exception& e){std::cerr<<e.what()<<'\n';return 1;}
    }
    if(argc==2&&std::wstring_view(argv[1])==L"--footpath") {
        try {check_footpath_preview();std::cout<<"PASS edited footpath overlay, geometry, lights and edit targets.\n";return 0;}
        catch(const std::exception& e){std::cerr<<e.what()<<'\n';return 1;}
    }
    std::unique_ptr<wo_infrastructure::registry::testing::RegistryFixture> fixture;
    std::vector<std::wstring> args; std::vector<wchar_t*> pointers;
    if(argc==1) {
        fixture=std::make_unique<wo_infrastructure::registry::testing::RegistryFixture>();
        add_seasonal_fixture_props(*fixture);
        fixture->Assets("config/roads/custom/test");
        fixture->Write("config/roads/custom/test/test.ini",
            "$INTERNAL_NAME test\n$NAME_STR Test\n$CATEGORY_ROAD_TWOWAY_SMALL\n$SUBCATEGORY_REGULAR\n$ICON icon.png\n"
            "$MAX_DRIVING_SPEED 90\n$MAX_WALKING_SPEED 80\n$FOUNDATION_SURFACE fixture_surface_1\n"
            "$ROAD_LAYOUT_START\n$LANE\n$WIDTH 4\n$DIRECTION BOTH\n$SURFACE fixture_surface_1\n$SUPPORTS PEDESTRIANS\n"
            "$MESH\n$POSITION RIGHT\n$OFFSET 0\n$DISTANCE 10\n$PROP_MODEL fixture_prop_1\n$MESH_ADD\n"
            "$MESH\n$POSITION LEFT\n$OFFSET 0\n$DISTANCE 10\n$PROP_MODEL fixture_seasonal_2\n$MESH_ADD\n"
            "$MESH\n$POSITION RIGHT\n$OFFSET 0.5\n$DISTANCE 10\n$PROP_MODEL fixture_seasonal_3\n$MESH_ADD\n"
            "$LANE_ADD\n$ROAD_LAYOUT_END\n$INSTANT_CONSTRUCTION\n");
        args={L"test",(fixture->root/L"config").wstring(),(fixture->root/L"config/roads/custom/test/test.ini").wstring(),
            (fixture->root/L"vfx").wstring(),(fixture->root/L"media").wstring()};
        for(auto& arg:args) pointers.push_back(arg.data()); argv=pointers.data();argc=5;
    }
    if(argc!=5&&argc!=6) {std::cerr<<"usage: road_preview_tests config definition vfx media [logical-source]\n";return 2;}
    try {
        auto result=native_viewer::prepare_road_preview(argv[1],argv[2],argv[3],argv[4],L"default",
            native_viewer::default_road_length_meters,argc==6?std::filesystem::path(argv[5]):std::filesystem::path{});
        if(result.length!=250.f)throw std::runtime_error("Road preview default length is not 250m.");
        if(result.layers.empty() || !(result.width>0)) throw std::runtime_error("Missing road surfaces.");
        if(fixture && (result.layers.size()!=2 || result.accessories.size()!=3*prop_count(result.length) || result.width!=4))
            throw std::runtime_error("Fixture geometry/spacing changed: layers="+std::to_string(result.layers.size())+
                " accessories="+std::to_string(result.accessories.size())+" width="+std::to_string(result.width));
        if(fixture) {
            check_unwired_tram_preview();
            check_surface_uv_preview();
            check_footpath_preview();
            check_tree_preview();
            check_traffic_preview();
            check_seasonal_accessories(result,L"default");
            for(const auto* era:{L"old",L"mid",L"late"})
                check_seasonal_accessories(native_viewer::prepare_road_preview(argv[1],argv[2],argv[3],argv[4],era),era);
            const auto original=std::filesystem::path(argv[2]);
            const auto read=[](const std::filesystem::path& path){std::ifstream input(path,std::ios::binary);return std::string(std::istreambuf_iterator<char>(input),{});};
            const auto saved=read(original);
            auto draft=saved;const auto width=draft.find("$WIDTH 4\n");
            if(width==std::string::npos)throw std::runtime_error("Missing fixture width.");
            draft.replace(width,std::string("$WIDTH 4\n").size(),"$WIDTH 6\n");
            fixture->Write("cache/road-preview/draft.ini",draft);
            const auto cached=fixture->root/"cache/road-preview/draft.ini";
            auto edited=native_viewer::prepare_road_preview(argv[1],cached,argv[3],argv[4],L"old",200,original);
            if(edited.width!=6||edited.internal_name!=result.internal_name||read(original)!=saved||read(cached)!=draft)
                throw std::runtime_error("Unsaved road preview changed source/cache or lost its edited width/identity.");
            check_seasonal_accessories(edited,L"old");
            bool bad_source_rejected=false;
            try{(void)native_viewer::prepare_road_preview(argv[1],cached,argv[3],argv[4],L"default",200,fixture->root/"outside/roads/custom/test.ini");}
            catch(const std::exception&){bad_source_rejected=true;}
            if(!bad_source_rejected)throw std::runtime_error("Accepted a road source path outside the infrastructure config root.");
        }
        if(!fixture && result.internal_name==L"road_asphaltside") {
            std::optional<float> left_yaw,right_yaw;
            for(const auto& accessory:result.accessories) {
                if(accessory.id.starts_with("road_traffic_"))continue;
                auto& yaw=accessory.x<0 ? left_yaw : right_yaw;
                if(yaw && std::abs(*yaw-accessory.yaw_degrees)>0.001f)
                    throw std::runtime_error("Same-side tester streetlights do not share one authored orientation.");
                yaw=accessory.yaw_degrees;
            }
            if(!left_yaw || !right_yaw) throw std::runtime_error("Tester road is missing a left or right streetlight row.");
            float difference=std::fmod(std::abs(*left_yaw-*right_yaw),360.0f);
            difference=std::min(difference,360.0f-difference);
            if(std::abs(difference-180.0f)>0.01f)
                throw std::runtime_error("Left and right tester streetlight rows do not face inward in opposite directions.");
        }
        std::size_t triangles=0;
        for(const auto& layer:result.layers) {
            if(!std::filesystem::is_regular_file(layer.material_path)) throw std::runtime_error("Missing material source.");
            if(layer.indices.empty() || layer.indices.size()%3) throw std::runtime_error("Invalid triangle count.");
            for(auto index:layer.indices) if(index>=layer.vertices.size()) throw std::runtime_error("Out-of-range index.");
            for(auto v:layer.vertices) if(!std::isfinite(v.x)||!std::isfinite(v.y)||!std::isfinite(v.z)||!std::isfinite(v.u)||!std::isfinite(v.v)) throw std::runtime_error("Nonfinite vertex.");
            triangles+=layer.indices.size()/3;
        }
        std::size_t seasonal=0;
        for(const auto& object:result.accessories) {
            if(!std::filesystem::is_regular_file(object.mesh_path)||!std::filesystem::is_regular_file(object.material_path)) throw std::runtime_error("Missing accessory model or material.");
            if(!object.seasonal_material_paths[0].empty()) {
                ++seasonal;
                for(const auto& material:object.seasonal_material_paths)if(!std::filesystem::is_regular_file(material))throw std::runtime_error("Missing seasonal accessory material.");
                if(object.material_path!=object.seasonal_material_paths[1])throw std::runtime_error("Incorrect initial seasonal material.");
            }
        }
        if(!fixture && seasonal) {
            const native_viewer::RoadPreviewAccessory* nearest=nullptr;
            for(const auto& object:result.accessories)if(!object.seasonal_material_paths[0].empty() &&
                (!nearest||std::abs(object.z)<std::abs(nearest->z)))nearest=&object;
            std::cout<<"Seasonal sample "<<nearest->id<<" position="<<nearest->x<<','<<nearest->y<<','<<nearest->z
                <<" rotation="<<nearest->yaw_degrees<<'\n';
            for(const auto& material:nearest->seasonal_material_paths)std::wcout<<L"  "<<material.wstring()<<L'\n';
        }
        bool rejected=false;
        try { (void)native_viewer::prepare_road_preview(argv[1],argv[2],argv[3],argv[4],L"default",-1); } catch(...) {rejected=true;}
        if(!rejected) throw std::runtime_error("Invalid length accepted.");
        std::cout<<"PASS layers="<<result.layers.size()<<" triangles="<<triangles<<" accessories="<<result.accessories.size()<<" seasonal="<<seasonal<<" lights="<<result.lights.size()<<'\n';return 0;
    }catch(const std::exception& e){std::cerr<<e.what()<<'\n';return 1;}
}



