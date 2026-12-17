#include "scene_vegetation.h"

#include <algorithm>
#include <cassert>
#include <cmath>
#include <map>
#include <random>
#include <stdexcept>
#include <string>

using namespace native_viewer;

namespace {
SceneVegetation rectangle(SceneVegetation::Kind kind,std::string id,float x,float z,float width,float length) {
    SceneVegetation v;v.kind=kind;v.id=std::move(id);v.type="synthetic_tree";
    v.x=x;v.z=z;v.width=width;v.length=length;return v;
}

void bounds_and_repeatability() {
    SceneFile file;file.size=200;
    auto patch=rectangle(SceneVegetation::Kind::Grass,"meadow",0,0,40,30);
    patch.seed=817;patch.density=.7f;file.vegetation.push_back(patch);
    RoadPreviewData network;
    auto grass=SceneGrass::plant(file,network);
    assert(network.trees.empty()&&!grass.empty());
    const auto first=grass.nearby(0,0);
    std::map<std::pair<float,float>,float> initial;
    for(const auto& c:first) {
        assert(c[0]>=-20&&c[0]<=20&&c[2]>=-15&&c[2]<=15);
        initial[{c[0],c[2]}]=c[3];
    }
    assert(!initial.empty());
    (void)grass.nearby(70,50);
    const auto returned=grass.nearby(0,0);
    std::map<std::pair<float,float>,float> repeated;
    for(const auto& c:returned)repeated[{c[0],c[2]}]=c[3];
    assert(initial==repeated);
    assert(grass.nearby(250,0).empty());
}

void grove_count_spacing_and_explicit_tree() {
    SceneFile file;file.size=200;
    SceneVegetation explicit_tree;explicit_tree.kind=SceneVegetation::Kind::Tree;
    explicit_tree.id="fixed";explicit_tree.type="oak";explicit_tree.x=30;explicit_tree.z=-12;
    file.vegetation.push_back(explicit_tree);
    auto grove=rectangle(SceneVegetation::Kind::Grove,"grove",-25,5,50,40);
    grove.count=24;grove.seed=19;file.vegetation.push_back(grove);
    RoadPreviewData a,b;
    auto grass_a=SceneGrass::plant(file,a);auto grass_b=SceneGrass::plant(file,b);
    assert(grass_a.empty()&&grass_b.empty());
    assert(a.trees.size()==25&&b.trees.size()==25);
    assert(a.trees[0].id=="fixed"&&a.trees[0].x==30&&a.trees[0].z==-12);
    const float spacing=std::min(3.f,.75f*std::sqrt(grove.half_width()*grove.half_length()/grove.count));
    for(size_t i=1;i<a.trees.size();++i) {
        const auto& t=a.trees[i];
        assert(t.x>=-50&&t.x<=0&&t.z>=-15&&t.z<=25);
        for(size_t j=0;j<i;++j) {
            const float dx=t.x-a.trees[j].x,dz=t.z-a.trees[j].z;
            assert(dx*dx+dz*dz>=spacing*spacing-1e-5f);
        }
        assert(t.id==b.trees[i].id&&t.x==b.trees[i].x&&t.z==b.trees[i].z);
    }
}

void seeded_groves_match_linear_placement() {
    using Kind=SceneVegetation::Kind;
    SceneFile file;file.size=120;
    auto rectangle_grove=rectangle(Kind::Grove,"rectangle",-5,4,50,40);
    rectangle_grove.count=193;rectangle_grove.seed=85;
    auto circle_grove=rectangle(Kind::Grove,"circle",3,-6,0,0);
    circle_grove.radius=23;circle_grove.count=377;circle_grove.seed=13;
    const auto rng_for=[](const SceneVegetation& grove){
        unsigned seed=2166136261u^grove.seed;
        for(unsigned char c:grove.id)seed=(seed^c)*16777619u;
        return std::mt19937(seed);
    };
    const auto unit=[](unsigned bits){return float(bits>>8)*(1.f/16777216.f);};
    auto first_rng=rng_for(rectangle_grove);
    const float fixed_x=rectangle_grove.x+(2*unit(first_rng())-1)*rectangle_grove.half_width();
    const float fixed_z=rectangle_grove.z+(2*unit(first_rng())-1)*rectangle_grove.half_length();
    auto fixed=rectangle(Kind::Tree,"fixed",fixed_x,fixed_z,0,0);
    file.vegetation={rectangle_grove,circle_grove,fixed};
    RoadPreviewData network;
    network.trees.push_back({"network","oak",5,10,-10});

    // Keep a small reference that scans every existing tree for each candidate.
    auto expected=network.trees;
    expected.push_back({fixed.id,fixed.type,fixed.x,0,fixed.z});
    for(const auto& grove:{rectangle_grove,circle_grove}) {
        auto rng=rng_for(grove);
        const float spacing=std::min(3.f,.75f*std::sqrt(grove.half_width()*grove.half_length()/grove.count));
        unsigned placed=0;
        for(unsigned tries=0;placed<grove.count&&tries<128*grove.count;++tries) {
            const float x=grove.x+(2*unit(rng())-1)*grove.half_width();
            const float z=grove.z+(2*unit(rng())-1)*grove.half_length();
            const float dx=x-grove.x,dz=z-grove.z;
            if(grove.radius>0?dx*dx+dz*dz>grove.radius*grove.radius:
               std::abs(dx)>grove.half_width()||std::abs(dz)>grove.half_length())continue;
            if(std::ranges::any_of(expected,[&](const RoadPreviewTree& tree){
                const float tx=tree.x-x,tz=tree.z-z;
                return tx*tx+tz*tz<spacing*spacing;
            }))continue;
            expected.push_back({grove.id+":"+std::to_string(++placed),grove.type,x,0,z});
        }
        assert(placed==grove.count);
    }

    (void)SceneGrass::plant(file,network);
    assert(network.trees.size()==expected.size());
    for(size_t i=0;i<expected.size();++i) {
        const auto& actual=network.trees[i];
        const auto& reference=expected[i];
        assert(actual.id==reference.id&&actual.type==reference.type);
        assert(actual.x==reference.x&&actual.y==reference.y&&actual.z==reference.z);
    }
}

void dense_grove_scales_to_50000() {
    SceneFile file;file.size=120;
    auto grove=rectangle(SceneVegetation::Kind::Grove,"forest",-1,2,4,3);
    grove.count=50000;grove.seed=951;file.vegetation.push_back(grove);
    RoadPreviewData network;
    (void)SceneGrass::plant(file,network);
    assert(network.trees.size()==50000);
    assert(network.trees.front().id=="forest:1"&&network.trees.back().id=="forest:50000");
}

void roads_clear_grass_and_grove_trees() {
    SceneFile file;file.size=120;
    auto lawn=rectangle(SceneVegetation::Kind::Grass,"lawn",0,0,50,50);
    lawn.density=1;file.vegetation.push_back(lawn);
    auto grove=rectangle(SceneVegetation::Kind::Grove,"grove",0,0,50,50);
    grove.count=30;grove.seed=23;file.vegetation.push_back(grove);

    RoadPreviewData network;
    RoadPreviewLayer road;road.shader_profile=SurfaceShaderProfile::Road;
    road.vertices={{-2,0,-30},{2,0,-30},{2,0,30},{-2,0,30}};
    road.indices={0,1,2,0,2,3};network.layers.push_back(road);
    const ModelBounds building{{6,10,6},{14,16,14}};
    auto grass=SceneGrass::plant(file,network,std::span(&building,1));
    assert(network.trees.size()==30);
    const auto clear=[](float x,float z){return std::abs(x)>2.5f&&(x<6||x>14||z<6||z>14);};
    for(const auto& c:grass.nearby(0,0))assert(clear(c[0],c[2]));
    for(const auto& t:network.trees)assert(clear(t.x,t.z));
}

void slope_and_water() {
    SceneFile file;file.size=120;file.water_level=0;
    file.vegetation.push_back(rectangle(SceneVegetation::Kind::Grass,"grass",0,0,50,50));
    auto grove=rectangle(SceneVegetation::Kind::Grove,"grove",0,0,50,50);
    grove.count=20;file.vegetation.push_back(grove);
    RoadPreviewData network;
    auto ground=[](float x,float){return preview_ground_elevation+.2f*x;};
    auto grass=SceneGrass::plant(file,network,{},ground);
    assert(!grass.nearby(0,0).empty()&&network.trees.size()==20);
    for(const auto& c:grass.nearby(0,0))assert(c[0]>0&&c[1]==ground(c[0],c[2]));
    for(const auto& t:network.trees)assert(t.x>0);
}

void zero_density_and_impossible_grove() {
    SceneFile file;file.size=100;
    auto zero=rectangle(SceneVegetation::Kind::Grass,"empty",0,0,30,30);zero.density=0;
    file.vegetation.push_back(zero);
    RoadPreviewData network;
    auto grass=SceneGrass::plant(file,network);
    assert(grass.empty()&&grass.nearby(0,0).empty());

    SceneFile impossible;impossible.size=100;
    auto crowded=rectangle(SceneVegetation::Kind::Grove,"crowded",0,0,2,2);
    impossible.vegetation.push_back(crowded);
    RoadPreviewData blocked;
    RoadPreviewLayer road;
    road.vertices={{-8,0,-8},{8,0,-8},{0,0,8}};
    road.indices={0,1,2};
    blocked.layers.push_back(road);
    bool threw=false;
    try {(void)SceneGrass::plant(impossible,blocked);}catch(const std::invalid_argument&){threw=true;}
    assert(threw);
}
}

int main() {
    bounds_and_repeatability();
    grove_count_spacing_and_explicit_tree();
    seeded_groves_match_linear_placement();
    dense_grove_scales_to_50000();
    roads_clear_grass_and_grove_trees();
    slope_and_water();
    zero_density_and_impossible_grove();
}
