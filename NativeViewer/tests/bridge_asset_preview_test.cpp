#include "bridge_asset_preview.h"
#include <algorithm>
#include <array>
#include <cassert>
#include <chrono>
#include <cmath>
#include <cstring>
#include <fstream>

using namespace native_viewer;

namespace {
bool near(float a,float b) {return std::abs(a-b)<.001f;}

// A minimal NMF vertex stream for the placement reader. Rendering validation
// uses the authored meshes separately.
ModelInstanceState fixture(const std::filesystem::path& root,const std::string& role,
                           SceneVector low,SceneVector high) {
    constexpr std::size_t object=20, group=object+0xe8, indices=group+0x1c, vertices=indices+6;
    std::array<char,vertices+36> bytes{};
    const auto put=[&]<typename Data>(std::size_t offset,const Data& value) {
        std::memcpy(bytes.data()+offset,&value,sizeof(value));
    };
    std::memcpy(bytes.data(),"B3DMH",5);
    put(12,1u); // Object count
    put(object+0xcc,low);
    put(object+0xd8,high);
    put(object+0xe4,1u); // Groups in the mesh
    put(group+4,3u); // Vertices
    put(group+8,3u); // Indices
    put(indices,std::array<std::uint16_t,3>{0,1,2});
    put(vertices,low);
    put(vertices+12,high);
    put(vertices+24,SceneVector{low.x,high.y,low.z});
    const auto path=root/(role+".nmf");
    std::ofstream(path,std::ios::binary).write(bytes.data(),static_cast<std::streamsize>(bytes.size()));
    ModelInstanceState asset;
    asset.id=role;
    asset.model=path.string();
    asset.material=(root/(role+".mtl")).string();
    asset.transient_model=true;
    return asset;
}

std::vector<ModelInstanceState> models(const std::vector<ModelInstanceState>& whole,std::string_view role) {
    std::vector<ModelInstanceState> selected;
    for (const auto& model:whole)
        if (model.id.starts_with(std::string(role)+"-")) selected.push_back(model);
    return selected;
}
}

int main() {
    const auto stamp=std::chrono::steady_clock::now().time_since_epoch().count();
    const auto root=std::filesystem::temp_directory_path()/("wo-bridge-placement-"+std::to_string(stamp));
    std::filesystem::create_directory(root);
    struct Cleanup {
        std::filesystem::path root;
        ~Cleanup(){std::error_code error;std::filesystem::remove_all(root,error);}
    } cleanup{root};
    BridgeAssetPlacement input;
    input.half_length=41.f;
    input.bank_elevation=8.f;
    input.pillar_spacing=12.f;
    input.deck_vertical_offset=.65f;
    input.primary=fixture(root,"primary",{-3,-.25f,-6},{3,.25f,6});
    input.secondary=fixture(root,"secondary",{-3,-.25f,-2},{3,.25f,2});
    input.pillar=fixture(root,"pillar",{-1,-3,-1},{1,0,1});
    input.primary_side=fixture(root,"wallprimary",{-.12f,0,-6},{.12f,1,6});
    input.secondary_side=fixture(root,"wallsecondary",{.2f,0,-2},{.42f,1,2});
    input.secondary_side->mirror_x=true;
    input.allow_merge=true;
    input.side_offsets={-3.f,3.f};
    const auto terrain=[&](float x,float z){return bridge_asset_height({input.half_length,input.bank_elevation},x,z);};

    const auto straight=place_road_bridge_asset(input,{},terrain);
    const auto primaries=models(straight,"primary");
    const auto secondaries=models(straight,"secondary");
    const auto walls=models(straight,"wallsecondary");
    const auto pillars=models(straight,"pillar");
    assert(primaries.size()==6 && secondaries.size()==2 && walls.size()==4 && pillars.size()>3);
    assert(near(secondaries[0].position.z,-38.5f) && near(secondaries[1].position.z,38.5f));
    assert(near(std::abs(secondaries[0].rotation.y),3.14159265f) && near(secondaries[1].rotation.y,0.f));
    assert(near(secondaries[0].axis_scale.z,1.25f));
    assert(near(walls[0].position.x,-3.f) && near(walls[1].position.x,3.f));
    assert(walls[0].mirror_x && walls[1].mirror_x);
    // The asymmetric wall's local +X centroid moves inward at the reversed
    // A end, while its model origin still sits on the authored left offset.
    const auto centroid_x=[](const ModelInstanceState& wall) {
        return wall.position.x+(wall.mirror_x?-.31f:.31f)*std::cos(wall.rotation.y);
    };
    assert(near(centroid_x(walls[0]),-2.69f) && near(centroid_x(walls[2]),-3.31f));
    assert(near(primaries[0].position.y,8.38f));
    assert(near(pillars[0].position.y,8.38f-.65f));

    input.curved_alignment=true;
    input.smooth_curves=false;
    const auto raw=place_road_bridge_asset(input,{},terrain);
    const auto sections=models(raw,"secondary");
    const auto side_models=models(raw,"wallsecondary");
    assert(models(raw,"primary").empty() && sections.size()>10 && side_models.size()==2*sections.size());
    assert(sections.front().rotation.y>0.f && sections.back().rotation.y<0.f);
    assert(sections[sections.size()/2].position.x>7.f);
    assert(near(side_models.front().axis_scale.z,sections.front().axis_scale.z));
    assert(std::abs(side_models.front().position.z-sections.front().position.z)>.1f);
    const auto& middle=sections[sections.size()/2];
    assert(middle.axis_scale.z>1.f && middle.axis_scale.z<1.26f);

    input.smooth_curves=true;
    const auto refined=place_road_bridge_asset(input,{},terrain);
    const auto fitted=models(refined,"secondary");
    assert(fitted.size()==sections.size());
    assert(!near(fitted[1].axis_scale.z,sections[1].axis_scale.z));
    const auto refined_pillars=models(refined,"pillar");
    const auto raw_pillars=models(raw,"pillar");
    assert(refined_pillars.size()==raw_pillars.size());
    for (std::size_t i=0;i<refined_pillars.size();++i) {
        const auto& a=refined_pillars[i];
        const auto& b=raw_pillars[i];
        assert(near(a.position.x,b.position.x) && near(a.position.y,b.position.y) &&
               near(a.position.z,b.position.z) && near(a.rotation.y,b.rotation.y));
    }
    for (const auto& model:refined)
        assert(model.scale==1.f && model.axis_scale.x==1.f && model.axis_scale.y==1.f &&
               model.rotation.z==0.f && model.transient_model);
}
