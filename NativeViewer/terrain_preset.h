#pragma once
#include <algorithm>
#include <cmath>
#include <optional>
#include <stdexcept>
#include <string_view>
#include <vector>

namespace native_viewer {
class EngineHost;
class SceneHeightmap;
// Engine Y at zero relief for scene terrain and all ground-relative content.
inline constexpr float preview_ground_elevation=10.0f;
enum class TerrainPreset { Flat, River, Coast, Bridge, BridgeAsset, BuildingPlain, BuildingCoast, BuildingMountains, BuildingBorder, ElectricityLine, Scene };
inline constexpr float terrain_preset_base_elevation=-6.f;
inline constexpr float terrain_preset_height_scale=16.f;
inline constexpr float bridge_asset_riverbed_elevation=-4.f;

struct BridgeAssetTerrain {
    float half_length=42.f;
    float bank_elevation=8.f;
    bool operator==(const BridgeAssetTerrain&) const=default;
};

// Rail fixtures may exceed the bounds of the managed road asset command.
struct RailBridgeTerrain {
    float half_length{};
    float bank_elevation{};
    bool operator==(const RailBridgeTerrain&) const=default;
};

inline void validate_bridge_asset_terrain(BridgeAssetTerrain site) {
    if(!(site.half_length>=3.f && site.half_length<=400.f))
        throw std::invalid_argument("Bridge asset terrain half-length must be within 3..400 metres");
    if(!(site.bank_elevation>=.5f && site.bank_elevation<=128.f))
        throw std::invalid_argument("Bridge asset terrain bank elevation must be within 0.5..128 metres");
}

inline constexpr float building_ocean_extent=4000.f;
inline constexpr float building_plain_elevation=50.f;
inline constexpr float building_coast_elevation=4.f;
inline constexpr float building_coast_bed=-6.f;
inline constexpr float building_shoreline_z=-275.f;
inline constexpr float building_straight_shore_half_length=150.f;

inline constexpr bool is_building_terrain(TerrainPreset preset) {
    return preset==TerrainPreset::BuildingPlain || preset==TerrainPreset::BuildingCoast ||
        preset==TerrainPreset::BuildingMountains || preset==TerrainPreset::BuildingBorder;
}
inline constexpr float building_terrain_pad_elevation(TerrainPreset preset) {
    return preset==TerrainPreset::BuildingCoast ? building_coast_elevation : building_plain_elevation;
}
inline constexpr float terrain_preset_extent(TerrainPreset preset) {
    if(preset==TerrainPreset::ElectricityLine)return 4000.f;
    return is_building_terrain(preset) ? 2000.f : 1000.f;
}
inline constexpr float terrain_preset_base(TerrainPreset preset) {
    return is_building_terrain(preset) ? -14.f : terrain_preset_base_elevation;
}
inline constexpr float terrain_preset_scale(TerrainPreset preset) {
    // Both building pad elevations and the bridge asset banks fit in this floating-point height range.
    return is_building_terrain(preset) || preset==TerrainPreset::BridgeAsset ? 256.f : terrain_preset_height_scale;
}
inline constexpr bool terrain_preset_default_water(TerrainPreset preset) {
    return preset==TerrainPreset::River || preset==TerrainPreset::Coast ||
        preset==TerrainPreset::Bridge || preset==TerrainPreset::BridgeAsset || is_building_terrain(preset);
}

inline const char* terrain_preset_name(TerrainPreset preset) {
    switch(preset) {
    case TerrainPreset::Flat:return "flat";
    case TerrainPreset::River:return "river";
    case TerrainPreset::Coast:return "coast";
    case TerrainPreset::Bridge:return "bridge";
    case TerrainPreset::BridgeAsset:return "bridge-asset";
    case TerrainPreset::BuildingPlain:return "building-plain";
    case TerrainPreset::BuildingCoast:return "building-coast";
    case TerrainPreset::BuildingMountains:return "building-mountains";
    case TerrainPreset::BuildingBorder:return "building-border";
    case TerrainPreset::ElectricityLine:return "electricity-line";
    case TerrainPreset::Scene:return "scene";
    }
    throw std::invalid_argument("Unknown terrain preset");
}
inline TerrainPreset parse_terrain_preset(std::string_view value) {
    if(value=="flat")return TerrainPreset::Flat;
    if(value=="river")return TerrainPreset::River;
    if(value=="coast")return TerrainPreset::Coast;
    if(value=="bridge")return TerrainPreset::Bridge;
    if(value=="bridge-asset")return TerrainPreset::BridgeAsset;
    if(value=="building-plain")return TerrainPreset::BuildingPlain;
    if(value=="building-coast")return TerrainPreset::BuildingCoast;
    if(value=="building-mountains")return TerrainPreset::BuildingMountains;
    if(value=="building-border")return TerrainPreset::BuildingBorder;
    if(value=="electricity-line")return TerrainPreset::ElectricityLine;
    throw std::invalid_argument("Unknown terrain preset: expected flat, river, coast, bridge, bridge-asset, building-plain, building-coast, building-mountains, building-border or electricity-line");
}

inline float terrain_smoothstep(float t) {
    t=std::clamp(t,0.f,1.f);
    return t*t*(3.f-2.f*t);
}

// Shore distance is positive inland. The middle of the beach is linear through
// sea level, so native heightmap interpolation preserves the measured waterline.
// Ease the grade into the level building land and ocean bed at either end.
inline float building_bank_height(float distance,float pad_height) {
    const float magnitude=std::abs(distance);
    const float grade=pad_height==building_coast_elevation ? .20f : .24f;
    const float limit=distance<0.f ? -building_coast_bed : pad_height;
    const float shoulder=distance<0.f ? 16.f : (pad_height==building_coast_elevation ? 4.f : 54.f);
    const float end=limit/grade+shoulder*.5f;
    if(magnitude>=end)return std::copysign(limit,distance);
    if(magnitude<=end-shoulder)return grade*distance;
    const float remaining=end-magnitude;
    return std::copysign(limit-grade*remaining*remaining/(2.f*shoulder),distance);
}

inline float building_island_height(TerrainPreset preset,float x,float z) {
    const float pad=building_terrain_pad_elevation(preset);
    const float dx=(x-45.f)*1.04f, dz=(z-65.f)*.99f;
    const float radius_squared=dx*dx+dz*dz;
    // Avoid evaluating shoreline detail for the deep-water ring and high inland pad.
    if(radius_squared>870.f*870.f)return building_coast_bed;
    if(preset!=TerrainPreset::BuildingCoast && radius_squared<490.f*490.f)return pad;
    float distance=760.f-std::sqrt(radius_squared);
    if(radius_squared>490.f*490.f) {
        const float coves=32.f*std::sin(.008f*x+.006f*z)+18.f*std::sin(.015f*x-.011f*z)
                         +9.f*std::sin(.022f*z+.004f*x);
        distance+=coves*terrain_smoothstep((270.f-distance)/120.f);
    }
    if(preset==TerrainPreset::BuildingCoast) {
        const float beyond=std::max(0.f,std::abs(x)-building_straight_shore_half_length);
        // At each end the shoreline leaves its tangent immediately, then curls
        // seaward around the headlands. A smooth minimum joins the island sides.
        const float bend=(.62f+.18f*std::sin(.012f*x)+.08f*std::sin(.031f*x))*beyond*beyond/(beyond+35.f);
        const float south=z-building_shoreline_z+bend;
        const float blend=std::max(0.f,1.f-std::abs(distance-south)/35.f);
        distance=std::min(distance,south)-8.75f*blend*blend;
    }
    return building_bank_height(distance,pad);
}

// The mountain site keeps a continuous level 500 m square from -85 to +415
// on both axes. Its near ridge curls around the southwest corner, ahead of
// the default editor camera, while the building itself stays at the origin.
inline float building_mountain_relief(float x,float z) {
    if(x< -535.f||x>200.f||z< -545.f||z>60.f)return 0.f;
    const float along=x+168.f, forward=-z+.30f*std::max(0.f,-x-100.f);
    if(forward<=88.f)return 0.f;
    const float foot=88.f+7.f*(1.f+std::sin(x*.025f));
    if(forward<=foot)return 0.f;
    const float envelope=terrain_smoothstep((forward-foot)/58.f)
        *terrain_smoothstep((365.f-std::abs(along))/112.f)*terrain_smoothstep((545.f-forward)/132.f);
    if(envelope==0.f)return 0.f;
    const float wx=along+6.f*std::sin(z*.075f+x*.017f)+3.f*std::sin(x*.086f-z*.04f);
    const float wz=forward+65.f+4.f*std::sin(x*.065f)+2.5f*std::sin(z*.064f+x*.033f);
    const auto spur=[&](float cx,float cz,float west,float east,float depth,float lean,float height) {
        const float dz=wz-cz;
        const float dx=wx-cx-lean*dz;
        const float u=dx/(dx<0.f?west:east),v=dz/depth;
        return height*std::exp(-1.45f*(u*u+v*v));
    };
    // Short steep faces meet longer shoulders. The western saddle and the pair of
    // offset spurs on the eastern side break up the skyline when seen from the pad.
    const float west=std::max(spur(-205,243,68,51,68,.48f,70),
                              spur(-79,213,38,79,47,-.50f,95));
    const float center=std::max(spur(-10,248,57,32,53,.65f,73),
                                spur(27,234,69,32,72,-.31f,134));
    const float east=std::max(spur(135,241,75,48,60,.52f,79),
                              spur(212,219,37,63,44,-.82f,97));
    const float back=std::max(spur(-119,372,117,84,96,.32f,90),spur(96,352,91,130,110,-.48f,96));
    const float mass=std::max({west,center,east,back});
    const float drainage=std::sin(wx*.09f+wz*.083f+1.7f*std::sin(wz*.049f-wx*.021f));
    const float gullies=9.f*std::pow(std::abs(drainage),5.f);
    const float weathering=3.5f*std::sin(wx*.17f-wz*.09f)*std::sin(wz*.112f+wx*.037f);
    return envelope*(12.f+mass+weathering-gullies);
}

// Native water and shoreline shading use absolute sea level zero. Banks remain
// at the established viewer ground elevation of 10 m. River runs north/south;
// coast has land west and water east. Bridge crosses water along its Z axis.
inline float bridge_channel_height(float z,float half_length,float bank_elevation) {
    const float distance=std::abs(z)/half_length;
    constexpr float bed_edge=.46f,waterline=.65f,bank_edge=.86f;
    if(distance<=waterline)
        return std::lerp(bridge_asset_riverbed_elevation,0.f,
            std::clamp((distance-bed_edge)/(waterline-bed_edge),0.f,1.f));
    return bank_elevation*std::min((distance-waterline)/(bank_edge-waterline),1.f);
}

inline float terrain_preset_height(TerrainPreset preset,float x,float z,BridgeAssetTerrain bridge_asset={},
                                   std::optional<RailBridgeTerrain> rail_bridge={}) {
    if(!std::isfinite(x)||!std::isfinite(z))throw std::invalid_argument("Non-finite terrain coordinate");
    switch(preset) {
    case TerrainPreset::BuildingPlain:
    case TerrainPreset::BuildingBorder:
    case TerrainPreset::BuildingCoast:return building_island_height(preset,x,z);
    case TerrainPreset::BuildingMountains:
        return building_island_height(preset,x,z)+building_mountain_relief(x,z);
    case TerrainPreset::Flat:
    case TerrainPreset::Scene:
    case TerrainPreset::ElectricityLine:return 10.f;
    case TerrainPreset::River: {
        const float distance=std::abs(x);
        // Linear banks cross zero at +/-30 m even when the crossing lies
        // between heightmap samples. A 1:2 slope reaches level ground at 50 m.
        return std::clamp((distance-30.f)*.5f,-4.f,10.f);
    }
    case TerrainPreset::Coast:
        return std::clamp(-x*.5f,-6.f,10.f);
    case TerrainPreset::Bridge:
        if(rail_bridge)return bridge_channel_height(z,rail_bridge->half_length,rail_bridge->bank_elevation);
        // The editor's 250 m bridge runs along Z, with 20 m dry approaches.
        // Cross the waterline at +/-85 m and meet the approaches at +/-105 m.
        return std::clamp((std::abs(z)-85.f)*.5f,-4.f,10.f);
    case TerrainPreset::BridgeAsset:
        // The channel runs along X. Place broad, level banks inside the span ends
        // so dry ground survives interpolation on the native heightmap grid.
        return bridge_channel_height(z,bridge_asset.half_length,bridge_asset.bank_elevation);
    }
    throw std::invalid_argument("Unknown terrain preset");
}

inline float bridge_asset_height(const BridgeAssetTerrain& site,float x,float z) {
    return terrain_preset_height(TerrainPreset::BridgeAsset,x,z,site);
}

// Each changed site keeps at most one native heightmap's worth of overrides.
// Values are normalized floats exactly as read from the native brush result.
class BuildingTerrainEdits {
public:
    bool empty() const noexcept { return !changed_; }
    bool below_water() const noexcept { return below_water_; }
    float sample_height(TerrainPreset preset,float x,float z) const;
    float sample_lowering(TerrainPreset preset,float x,float z) const;
private:
    friend bool lower_building_terrain(EngineHost&,void*,TerrainPreset,BuildingTerrainEdits&,float,float,float,float);
    friend void apply_terrain_preset(EngineHost&,void*,TerrainPreset,const BuildingTerrainEdits*,BridgeAssetTerrain,
                                     std::optional<RailBridgeTerrain>,float,const SceneHeightmap*);
    float sample(TerrainPreset preset,float x,float z,bool lowering) const;

    TerrainPreset preset_{};
    int columns_{}, rows_{};
    float origin_x_{}, origin_z_{};
    bool changed_{}, below_water_{};
    std::vector<float> samples_; // -1 means the authored sample has never been changed.
};

// Mutates the caller-owned native terrain in memory. Restoring a previously
// edited site writes its retained samples during the same bulk upload.
void apply_terrain_preset(EngineHost& host,void* terrain,TerrainPreset preset,const BuildingTerrainEdits* edits=nullptr,
                          BridgeAssetTerrain bridge_asset={},std::optional<RailBridgeTerrain> rail_bridge={},float scene_size=1000.f,
                          const SceneHeightmap* heightmap=nullptr);
bool lower_building_terrain(EngineHost& host,void* terrain,TerrainPreset preset,BuildingTerrainEdits& edits,
                            float world_x,float world_z,float radius,float depth);
}
