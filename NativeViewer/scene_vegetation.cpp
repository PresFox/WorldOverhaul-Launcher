#include "scene_vegetation.h"
#include <algorithm>
#include <cmath>
#include <cstdint>
#include <random>
#include <stdexcept>
#include <unordered_map>

namespace native_viewer {
namespace {
// Resolve a patch by its seed and name, independently of XML order.
unsigned seed_of(const SceneVegetation& v) {
    unsigned h=2166136261u^v.seed;
    for(unsigned char c:v.id)h=(h^c)*16777619u;
    return h;
}
unsigned mix(unsigned h) {
    h^=h>>16; h*=0x7feb352du; h^=h>>15; h*=0x846ca68bu; return h^(h>>16);
}
float unit(unsigned bits){return float(bits>>8)*(1.f/16777216.f);}
bool contains(const SceneVegetation& v,float x,float z) {
    x-=v.x;z-=v.z;
    return v.radius>0?x*x+z*z<=v.radius*v.radius:std::abs(x)<=v.half_width()&&std::abs(z)<=v.half_length();
}
std::uint64_t tree_cell_key(int x,int z) {
    return (std::uint64_t(std::uint32_t(x))<<32)|std::uint32_t(z);
}
}

void SceneGrass::mark_footprints(const RoadPreviewData& network,std::span<const ModelBounds> buildings) {
    // Half-metre cells. Rasterize the actual lane and ballast triangles,
    // including cut junction mouths and curved sections. Ignore overhead wires.
    if(network.layers.empty()&&buildings.empty())return;
    blocked_.resize(4*half_*half_);
    for(const auto& b:buildings) {
        const float ground=elevation((b.minimum.x+b.maximum.x)*.5f,(b.minimum.z+b.maximum.z)*.5f);
        if(b.minimum.y>ground+1.f||b.maximum.y<ground-.05f)continue;
        const auto cell=[&](float v){return int(std::clamp(std::floor(2*v)+half_,0.f,2.f*half_-1));};
        const auto left=cell(b.minimum.x),right=cell(b.maximum.x);
        for(int j=cell(b.minimum.z);j<=cell(b.maximum.z);++j) {
            const auto row=blocked_.begin()+2*half_*j;
            std::fill(row+left,row+right+1,true);
        }
    }
    for(const auto& layer:network.layers) {
        if(layer.shader_profile!=SurfaceShaderProfile::Road&&layer.shader_profile!=SurfaceShaderProfile::RailBallast&&
           layer.shader_profile!=SurfaceShaderProfile::RailTrack&&layer.shader_profile!=SurfaceShaderProfile::RailRibbon)continue;
        const auto& ix=layer.indices;
        for(size_t n=0;n+2<ix.size();n+=3) {
            const auto& a=layer.vertices.at(ix[n]);
            const auto& b=layer.vertices.at(ix[n+1]);
            const auto& c=layer.vertices.at(ix[n+2]);
            const auto cross=[](const auto& p,const auto& q,float x,float z){
                return (q.x-p.x)*(z-p.z)-(q.z-p.z)*(x-p.x);
            };
            const float area=cross(a,b,c.x,c.z);
            if(std::abs(area)<1e-6f)continue;
            const float sign=area>0?1.f:-1.f;
            const auto low=[&](float v){return std::max(-half_,int(std::floor(2*v))-1);};
            const auto high=[&](float v){return std::min(half_-1,int(std::ceil(2*v))+1);};
            const auto x0=low(std::min({a.x,b.x,c.x})),x1=high(std::max({a.x,b.x,c.x}));
            const auto z0=low(std::min({a.z,b.z,c.z})),z1=high(std::max({a.z,b.z,c.z}));
            const auto pad=[](const auto& p,const auto& q){return -.5f*(std::abs(q.x-p.x)+std::abs(q.z-p.z));};
            const float ab=pad(a,b),bc=pad(b,c),ca=pad(c,a);
            for(int j=z0;j<=z1;++j)for(int i=x0;i<=x1;++i) {
                const float x=i*.5f+.25f,z=j*.5f+.25f;
                if(sign*cross(a,b,x,z)>=ab&&sign*cross(b,c,x,z)>=bc&&sign*cross(c,a,x,z)>=ca)
                    blocked_[(j+half_)*2*half_+i+half_]=true;
            }
        }
    }
}
bool SceneGrass::blocked(float x,float z,int margin) const {
    if(blocked_.empty())return false;
    const int i=int(std::floor(2*x))+half_,j=int(std::floor(2*z))+half_;
    for(int y=std::max(0,j-margin);y<=std::min(j+margin,2*half_-1);++y)
        for(int k=std::max(0,i-margin);k<=std::min(i+margin,2*half_-1);++k)
            if(blocked_[y*2*half_+k])return true;
    return false;
}

SceneGrass SceneGrass::plant(const SceneFile& file,RoadPreviewData& network,std::span<const ModelBounds> buildings,Ground ground) {
    SceneGrass grass;
    if(file.vegetation.empty())return grass;
    grass.ground_=std::move(ground);
    if(file.water_level)grass.water_=preview_ground_elevation+*file.water_level;
    grass.half_=int(std::ceil(file.size));
    grass.mark_footprints(network,buildings);
    using Kind=SceneVegetation::Kind;
    for(const auto& v:file.vegetation) {
        if(v.kind==Kind::Tree)network.trees.push_back({v.id,v.type,v.x,0,v.z});
        if(v.kind==Kind::Grass&&v.density>0)grass.patches_.push_back(v);
    }
    for(const auto& v:file.vegetation)if(v.kind==Kind::Grove) {
        std::mt19937 rng(seed_of(v));
        const float spacing=std::min(3.f,.75f*std::sqrt(v.half_width()*v.half_length()/v.count));
        const float spacing_squared=spacing*spacing;
        // Use this grove's spacing so dense groves still have few trees per cell.
        // A cell wider than the spacing confines the check to its eight neighbors.
        const double cell_width=spacing>0?2.0*spacing:1.0;
        const auto cell=[&](float coordinate){return int(std::floor(coordinate/cell_width));};
        std::unordered_map<std::uint64_t,std::vector<size_t>> cells;
        const auto& trees=network.trees;
        const double left=double(v.x-v.half_width())-spacing,right=double(v.x+v.half_width())+spacing;
        const double back=double(v.z-v.half_length())-spacing,front=double(v.z+v.half_length())+spacing;
        for(size_t i=0;i<trees.size();++i) {
            const auto& t=trees[i];
            if(t.x>=left&&t.x<=right&&t.z>=back&&t.z<=front)
                cells[tree_cell_key(cell(t.x),cell(t.z))].push_back(i);
        }
        const auto too_close=[&](float x,float z,int cx,int cz){
            for(int j=cz-1;j<=cz+1;++j)for(int i=cx-1;i<=cx+1;++i) {
                const auto bin=cells.find(tree_cell_key(i,j));
                if(bin==cells.end())continue;
                for(size_t index:bin->second) {
                    const auto& tree=trees[index];
                    const float dx=tree.x-x,dz=tree.z-z;
                    if(dx*dx+dz*dz<spacing_squared)return true;
                }
            }
            return false;
        };
        unsigned placed=0;
        for(unsigned tries=0;placed<v.count&&tries<128*v.count;++tries) {
            const float x=v.x+(2*unit(rng())-1)*v.half_width();
            const float z=v.z+(2*unit(rng())-1)*v.half_length();
            if(!contains(v,x,z)||grass.blocked(x,z,3))continue;
            if(grass.water_&&grass.elevation(x,z)<=*grass.water_)continue;
            const int cx=cell(x),cz=cell(z);
            if(too_close(x,z,cx,cz))continue;
            cells[tree_cell_key(cx,cz)].push_back(trees.size());
            network.trees.push_back({v.id+":"+std::to_string(++placed),v.type,x,0,z});
        }
        if(placed<v.count)throw std::invalid_argument("Grove "+v.id+" has insufficient clear ground for "+std::to_string(v.count)+" trees");
    }
    return grass;
}

std::span<const SceneGrass::Clump> SceneGrass::nearby(float x,float z) {
    if(empty()||std::abs(x)>half_+100||std::abs(z)>half_+100)return {};
    const int cx=int(std::floor(x/4))*4,cz=int(std::floor(z/4))*4;
    if(cx==last_x_&&cz==last_z_)return clumps_;
    clumps_.clear();
    // One candidate per 0.75 m square. Jitter, scale and coverage stay
    // independent of camera movement, season, playback and other patches.
    constexpr float step=.75f;
    constexpr int radius=draw_distance+6;
    const int left=int(std::floor((cx-radius)/step)),right=int(std::ceil((cx+radius)/step));
    const int bottom=int(std::floor((cz-radius)/step)),top=int(std::ceil((cz+radius)/step));
    std::vector<bool> used((right-left)*(top-bottom));
    for(const auto& v:patches_) {
        const unsigned seed=seed_of(v);
        const int x0=std::max(left,int(std::floor((v.x-v.half_width())/step)));
        const int x1=std::min(right,int(std::ceil((v.x+v.half_width())/step)));
        const int z0=std::max(bottom,int(std::floor((v.z-v.half_length())/step)));
        const int z1=std::min(top,int(std::ceil((v.z+v.half_length())/step)));
        for(int j=z0;j<z1;++j)for(int i=x0;i<x1;++i) {
            const auto cell=(j-bottom)*(right-left)+i-left;
            if(used[cell])continue;
            const auto h=mix(seed^mix(unsigned(i))^(unsigned(j)*0x9e3779b9u));
            if(unit(h)>=v.density)continue;
            const float px=(i+unit(mix(h+1)))*step,pz=(j+unit(mix(h+2)))*step;
            if(!contains(v,px,pz)||blocked(px,pz,1))continue;
            const float y=elevation(px,pz);
            if(water_&&y<=*water_)continue;
            clumps_.push_back({px,y,pz,.52f+.36f*unit(mix(h+3))});
            used[cell]=true;
        }
    }
    last_x_=cx;last_z_=cz;
    return clumps_;
}
}
