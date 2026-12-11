#ifdef NDEBUG
#undef NDEBUG
#endif
#include "terrain_preset.h"
#include <cassert>
#include <limits>
#include <string_view>

using namespace native_viewer;
int main() {
    for(float x:{-500.f,-30.f,0.f,30.f,500.f})
        for(float z:{-500.f,0.f,500.f})assert(terrain_preset_height(TerrainPreset::Flat,x,z)==10.f);
    assert(terrain_preset_height(TerrainPreset::River,0,0)==-4.f);
    assert(terrain_preset_height(TerrainPreset::River,-30,0)==0.f);
    assert(terrain_preset_height(TerrainPreset::River,30,0)==0.f);
    assert(terrain_preset_height(TerrainPreset::River,50,0)==10.f);
    // Shore positions survive bilinear sampling on the native 512/1000 m grid.
    constexpr float grid=1000.f/512.f;
    const float a=15*grid,b=16*grid;
    const float ya=terrain_preset_height(TerrainPreset::River,a,0),yb=terrain_preset_height(TerrainPreset::River,b,0);
    const float shore=a+(b-a)*(-ya)/(yb-ya);
    assert(std::abs(shore*2-60.f)<.0001f);
    for(float x:{-60.f,-30.f,-20.f,0.f,20.f,30.f,60.f}) {
        assert(terrain_preset_height(TerrainPreset::River,x,-400)==terrain_preset_height(TerrainPreset::River,x,400));
        assert(terrain_preset_height(TerrainPreset::River,x,0)==terrain_preset_height(TerrainPreset::River,-x,0));
    }
    assert(terrain_preset_height(TerrainPreset::Coast,-100,0)==10.f);
    assert(terrain_preset_height(TerrainPreset::Coast,0,0)==0.f);
    assert(terrain_preset_height(TerrainPreset::Coast,100,0)==-6.f);
    for(float z:{-400.f,0.f,400.f})assert(terrain_preset_height(TerrainPreset::Coast,0,z)==0.f);
    constexpr auto bridge_asset=TerrainPreset::BridgeAsset;
    assert(parse_terrain_preset(terrain_preset_name(bridge_asset))==bridge_asset);
    assert(terrain_preset_default_water(bridge_asset));
    assert(terrain_preset_height(TerrainPreset::Bridge,0,85)==0.f);
    // Both heightmap samples bracketing each rail landing must reach the
    // trackbed, including where the curved course ends short of Z = 100 m.
    for (float end_z : {100.f, 250.f * std::sin(.4f)}) {
        const RailBridgeTerrain site{end_z - grid, 19.98f};
        assert(terrain_preset_height(TerrainPreset::Bridge,0,0,{},site) < 0.f);
        for (float sign : {-1.f,1.f}) {
            const float sample = std::floor(sign * end_z / grid) * grid;
            for (float z : {sample, sample + grid})
                assert(terrain_preset_height(TerrainPreset::Bridge,0,z,{},site) == site.bank_elevation);
        }
    }
    for(const BridgeAssetTerrain site: {BridgeAssetTerrain{3.f,.5f}, BridgeAssetTerrain{14.f,8.f},
                                        BridgeAssetTerrain{42.f,16.f}, BridgeAssetTerrain{400.f,128.f}}) {
        validate_bridge_asset_terrain(site);
        for(float x:{-300.f,0.f,300.f}) {
            assert(bridge_asset_height(site,x,0)==bridge_asset_riverbed_elevation);
            assert(bridge_asset_height(site,x,site.half_length*.5f)<0);
            assert(bridge_asset_height(site,x,site.half_length*.75f)>0);
            for(float direction:{-1.f,1.f}) {
                const float end=direction*site.half_length;
                assert(bridge_asset_height(site,x,end)==site.bank_elevation);
                assert(bridge_asset_height(site,x,end*.95f)==site.bank_elevation);
                // Native collision interpolates the uploaded samples; even a
                // very short crossing must reach dry ground on both ends.
                const float low=std::floor(end/grid)*grid;
                const float sampled=std::lerp(bridge_asset_height(site,x,low),
                    bridge_asset_height(site,x,low+grid),(end-low)/grid);
                assert(sampled>0);
            }
        }
        for(float z=-500.f;z<=500.f;z+=grid) {
            const float normalized=(bridge_asset_height(site,0,z)-terrain_preset_base(bridge_asset))/
                terrain_preset_scale(bridge_asset);
            assert(normalized>=0 && normalized<=1);
        }
    }
    bool invalid_site=false;
    try {validate_bridge_asset_terrain({20.f,std::numeric_limits<float>::quiet_NaN()});}
    catch(const std::invalid_argument&) {invalid_site=true;}
    assert(invalid_site);
    for(auto preset:{TerrainPreset::BuildingPlain,TerrainPreset::BuildingCoast,TerrainPreset::BuildingMountains,TerrainPreset::BuildingBorder}) {
        assert(parse_terrain_preset(terrain_preset_name(preset))==preset);
        assert(terrain_preset_extent(preset)==2000.f);
        assert(terrain_preset_default_water(preset));
        assert(terrain_preset_height(preset,0,0)==building_terrain_pad_elevation(preset));
        const int pad_min=preset==TerrainPreset::BuildingMountains ? -85 : -250;
        for(int z=pad_min;z<=pad_min+500;z+=5)for(int x=pad_min;x<=pad_min+500;x+=5)
            assert(terrain_preset_height(preset,float(x),float(z))==building_terrain_pad_elevation(preset));
        for(int z=-1000;z<=1000;z+=10)for(int x=-1000;x<=1000;x+=10) {
            const float h=terrain_preset_height(preset,float(x),float(z));
            if(preset==TerrainPreset::BuildingBorder)assert(h==terrain_preset_height(TerrainPreset::BuildingPlain,float(x),float(z)));
            const float normalized=(h-terrain_preset_base(preset))/terrain_preset_scale(preset);
            assert(normalized>=0 && normalized<=1);
            if(std::abs(x)>=950||std::abs(z)>=950)assert(h==building_coast_bed);
        }
    }
    const auto coast=TerrainPreset::BuildingCoast;
    for(int x=-150;x<=150;++x) {
        assert(terrain_preset_height(coast,float(x),-275)==0.f);
        assert(terrain_preset_height(coast,float(x),-270)==1.f);
        assert(terrain_preset_height(coast,float(x),-280)==-1.f);
    }
    // Neither tangent accidentally continues outside its 300 m segment.
    for(float x:{-151.f,151.f})assert(terrain_preset_height(coast,x,-275)>0.f);
    for(float x:{-250.f,250.f})assert(terrain_preset_height(coast,x,-275)==4.f);
    const float step=terrain_preset_extent(coast)/2048.f;
    const float sample0=-1000.f+std::floor(725.f/step)*step,sample1=sample0+step;
    const float h0=terrain_preset_height(coast,0,sample0),h1=terrain_preset_height(coast,0,sample1);
    assert(std::abs(sample0-step*h0/(h1-h0)+275.f)<.0001f);
    const auto mountain=TerrainPreset::BuildingMountains;
    assert(terrain_preset_height(mountain,-90,-110)>55.f);
    assert(terrain_preset_height(mountain,-142,-157)>190.f);
    assert(terrain_preset_height(mountain,-290,-250)>140.f);
    assert(terrain_preset_height(mountain,-200,-250)<80.f);
    assert(parse_terrain_preset("river")==TerrainPreset::River);
    assert(std::string_view(terrain_preset_name(TerrainPreset::Coast))=="coast");
    bool invalid=false;try{parse_terrain_preset("unknown");}catch(const std::invalid_argument&){invalid=true;}assert(invalid);
    invalid=false;try{terrain_preset_height(TerrainPreset::River,std::numeric_limits<float>::infinity(),0);}catch(const std::invalid_argument&){invalid=true;}assert(invalid);
}
