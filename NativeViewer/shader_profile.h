#pragma once
#include <stdexcept>
#include <string_view>
#include <initializer_list>

namespace native_viewer {
// Select native effect contracts by rendered part, not by the ambiguous name
// "Bump". The default preserves the existing road and generic model API.
enum class SurfaceShaderProfile { Road, BridgeDeck, RailBallast, RailTrack, RailRibbon, RailWire, Wire, Fence };
enum class ModelShaderProfile { Generic, Infrastructure, Sleeper, Vehicle, Roadside };

inline const char* shader_profile_name(SurfaceShaderProfile profile) {
    switch(profile) {
    case SurfaceShaderProfile::Road:return "road";
    case SurfaceShaderProfile::BridgeDeck:return "bridgeDeck";
    case SurfaceShaderProfile::RailBallast:return "railBallast";
    case SurfaceShaderProfile::RailTrack:return "railTrack";
    case SurfaceShaderProfile::RailRibbon:return "railRibbon";
    case SurfaceShaderProfile::RailWire:return "railWire";
    case SurfaceShaderProfile::Wire:return "wire";
    case SurfaceShaderProfile::Fence:return "fence";
    }throw std::invalid_argument("Unknown surface shader profile");
}
inline const char* shader_profile_name(ModelShaderProfile profile) {
    switch(profile) {
    case ModelShaderProfile::Generic:return "generic";
    case ModelShaderProfile::Infrastructure:return "infrastructure";
    case ModelShaderProfile::Sleeper:return "sleeper";
    case ModelShaderProfile::Vehicle:return "vehicle";
    case ModelShaderProfile::Roadside:return "roadside";
    }throw std::invalid_argument("Unknown model shader profile");
}
inline SurfaceShaderProfile parse_surface_shader_profile(std::string_view value) {
    for(auto profile:{SurfaceShaderProfile::Road,SurfaceShaderProfile::BridgeDeck,SurfaceShaderProfile::RailBallast,
        SurfaceShaderProfile::RailTrack,SurfaceShaderProfile::RailRibbon,SurfaceShaderProfile::RailWire,SurfaceShaderProfile::Wire,SurfaceShaderProfile::Fence})
        if(value==shader_profile_name(profile))return profile;
    throw std::invalid_argument("Unknown surface shader profile");
}
inline ModelShaderProfile parse_model_shader_profile(std::string_view value) {
    for(auto profile:{ModelShaderProfile::Generic,ModelShaderProfile::Infrastructure,ModelShaderProfile::Sleeper,ModelShaderProfile::Vehicle,ModelShaderProfile::Roadside})
        if(value==shader_profile_name(profile))return profile;
    throw std::invalid_argument("Unknown model shader profile");
}
struct SurfaceShaderPolicy {
    const char* technique;
    float clip_start,clip_end;
    bool before_structures;
    int order;
};
inline SurfaceShaderPolicy surface_shader_policy(SurfaceShaderProfile profile) {
    // Native 14058ACE0 draws biased roads before structural meshes and tracks;
    // 140588E60 draws non-biased deck/ballast surfaces then fading ribbons.
    switch(profile) {
    case SurfaceShaderProfile::Road:return {"BumpBias",900,1000,true,0};
    case SurfaceShaderProfile::RailTrack:return {"BumpRailTrack",100,110,false,0};
    case SurfaceShaderProfile::Wire:return {"BumpWires",900,1000,false,1};
    case SurfaceShaderProfile::RailWire:return {"BumpRailWires",900,1000,false,2};
    case SurfaceShaderProfile::BridgeDeck:return {"Bump",900,1000,false,3};
    case SurfaceShaderProfile::RailBallast:return {"Bump",900,1000,false,3};
    case SurfaceShaderProfile::RailRibbon:return {"BumpDistanceClip",60,70,false,4};
    case SurfaceShaderProfile::Fence:return {"BumpFences",900,1000,false,5};
    }throw std::invalid_argument("Unknown surface shader profile");
}
inline const char* surface_shader_technique(SurfaceShaderProfile profile,bool winter) {
    if(winter) {
        if(profile==SurfaceShaderProfile::Road)return "BumpBiasSnow";
        if(profile==SurfaceShaderProfile::BridgeDeck||profile==SurfaceShaderProfile::RailBallast)return "BumpSnow";
    }
    return surface_shader_policy(profile).technique;
}
}
