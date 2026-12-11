#pragma once
// Launcher-owned descriptor callback, reused from the road adapter. Native
// resources are staged later by the shared viewer scene, never by the registry.
#include "rail_preview_assets.h"
#include <algorithm>
#include <array>
#include <cmath>
#include <cstring>
#include <fstream>
#include <limits>
#include <map>
#include <optional>
#include <stdexcept>
namespace native_viewer {
namespace reg = wo_infrastructure::registry;
struct RailDescriptors final : RailPreviewAssetLookup {
    std::uintptr_t next{0x10000};
    std::map<void*,reg::LoadedAsset> assets;
    std::map<void*,std::array<std::filesystem::path,3>> seasonal_materials;
    static std::optional<reg::MeshLocalBounds> read_native_mesh_bounds(const std::filesystem::path& path) {
        std::ifstream file(path,std::ios::binary);
        if(!file)return std::nullopt;
        file.seekg(0,std::ios::end);
        const auto file_size=file.tellg();
        if(file_size<20 || file_size>64*1024*1024)return std::nullopt;
        std::vector<unsigned char> bytes(static_cast<std::size_t>(file_size));
        file.seekg(0,std::ios::beg);
        file.read(reinterpret_cast<char*>(bytes.data()),static_cast<std::streamsize>(bytes.size()));
        if(file.gcount()!=static_cast<std::streamsize>(bytes.size()))return std::nullopt;
        if(std::memcmp(bytes.data(),"B3DMH",5)!=0 && std::memcmp(bytes.data(),"fromObj",7)!=0)return std::nullopt;
        const auto require=[&](std::uint64_t at,std::uint64_t count){return at<=bytes.size() && count<=bytes.size()-at;};
        const auto u32=[&](std::uint64_t at){
            if(!require(at,4))throw std::runtime_error("truncated NMF integer");
            std::uint32_t value{};std::memcpy(&value,bytes.data()+at,4);return value;
        };
        const auto i32=[&](std::uint64_t at){return static_cast<std::int32_t>(u32(at));};
        const auto i16=[&](std::uint64_t at){
            if(!require(at,2))throw std::runtime_error("truncated NMF short");
            std::int16_t value{};std::memcpy(&value,bytes.data()+at,2);return value;
        };
        std::uint32_t material_count{},object_count{};
        try {
            material_count=u32(8);object_count=u32(12);
            std::uint64_t offset=20+static_cast<std::uint64_t>(material_count)*0x40;
            if(!require(20,static_cast<std::uint64_t>(material_count)*0x40))return std::nullopt;
            reg::MeshLocalBounds bounds{{std::numeric_limits<float>::infinity(),std::numeric_limits<float>::infinity(),std::numeric_limits<float>::infinity()},
                {-std::numeric_limits<float>::infinity(),-std::numeric_limits<float>::infinity(),-std::numeric_limits<float>::infinity()}};
            bool found_vertex=false;
            for(std::uint32_t record=0;record<object_count;++record) {
                if(!require(offset,0xE4+4))return std::nullopt;
                const auto type=i32(offset),length=i32(offset+4);
                if(type==1) { offset+=0xE4+0x40;continue; }
                if(type==2) { if(length<=0||!require(offset,static_cast<std::uint64_t>(length)))return std::nullopt;offset+=length;continue; }
                if(type!=0)return std::nullopt;
                const auto group_count=u32(offset+0xE4);
                std::uint64_t cursor=offset+0xE4+4;
                for(std::uint32_t group=0;group<group_count;++group) {
                    if(!require(cursor,0x1C))return std::nullopt;
                    const auto vertex_count=u32(cursor+4),raw_index_count=u32(cursor+8);
                    const auto index_count=raw_index_count-raw_index_count%3;
                    const auto subgroup_count=u32(cursor+12),extra_set_count=u32(cursor+16);
                    const auto flags=u32(cursor+20),extra_flags=u32(cursor+24);
                    cursor+=0x1C;
                    if(!require(cursor,static_cast<std::uint64_t>(index_count)*2))return std::nullopt;
                    cursor+=static_cast<std::uint64_t>(index_count)*2;
                    const auto position_bytes=static_cast<std::uint64_t>(vertex_count)*12;
                    if(!require(cursor,position_bytes))return std::nullopt;
                    for(std::uint32_t vertex=0;vertex<vertex_count;++vertex) {
                        float p[3]{};std::memcpy(p,bytes.data()+cursor+static_cast<std::uint64_t>(vertex)*12,sizeof(p));
                        if(!std::isfinite(p[0])||!std::isfinite(p[1])||!std::isfinite(p[2]))return std::nullopt;
                        bounds.minimum.x=std::min(bounds.minimum.x,p[0]);bounds.minimum.y=std::min(bounds.minimum.y,p[1]);bounds.minimum.z=std::min(bounds.minimum.z,p[2]);
                        bounds.maximum.x=std::max(bounds.maximum.x,p[0]);bounds.maximum.y=std::max(bounds.maximum.y,p[1]);bounds.maximum.z=std::max(bounds.maximum.z,p[2]);found_vertex=true;
                    }
                    cursor+=position_bytes;
                    const std::uint64_t stream_bytes=static_cast<std::uint64_t>(vertex_count)*
                        (((flags&0x00008)?12:0)+((flags&0x00010)?12:0)+((flags&0x00020)?12:0)+
                         ((flags&0x00100)?8:0)+((flags&0x00200)?8:0)+((flags&0x00400)?8:0)+
                         ((flags&0x00800)?8:0)+((flags&0x20000)?8:0)+((flags&0x10000)?4:0))+
                        static_cast<std::uint64_t>(index_count/3)*((flags&0x40000)?40:0);
                    if(!require(cursor,stream_bytes))return std::nullopt;cursor+=stream_bytes;
                    for(std::uint32_t set=0;set<extra_set_count;++set) {
                        const std::uint64_t extra_bytes=static_cast<std::uint64_t>(vertex_count)*(12+
                            ((extra_flags&0x00008)?12:0)+((extra_flags&0x00010)?16:0)+((extra_flags&0x00020)?12:0)+
                            ((extra_flags&0x00100)?8:0)+((extra_flags&0x00200)?8:0)+((extra_flags&0x00400)?8:0)+((extra_flags&0x00800)?8:0));
                        if(!require(cursor,extra_bytes))return std::nullopt;cursor+=extra_bytes;
                    }
                    for(std::uint32_t subgroup=0;subgroup<subgroup_count;++subgroup) {
                        if(!require(cursor,12))return std::nullopt;
                        const auto extra=i16(cursor+10);cursor+=12+(extra>0?static_cast<std::uint64_t>(extra)*2:0);
                        if(!require(cursor,0))return std::nullopt;
                    }
                }
                offset=cursor;
            }
            if(!found_vertex)return std::nullopt;
            return bounds;
        } catch(...) { return std::nullopt; }
    }
    static bool load(void* context,std::wstring_view,std::vector<reg::LoadedAsset>& assets,std::wstring& error) {
        auto& self=*static_cast<RailDescriptors*>(context);
        // Paired INI materials are loaded as part of their mesh by C3D, so the
        // registry deliberately does not request a separate native object.
        // This offline adapter still needs their path descriptors to bind the
        // scene's model/material pair. Catalogue references already have a
        // descriptor with their selected texture rotation.
        for(auto& asset:assets) if(asset.createNativeObject ||
            (!asset.nativeObject && asset.runtimeResource && asset.kind==reg::AssetKind::Material)) {
            if(asset.kind==reg::AssetKind::Mesh && !asset.meshLocalBounds) {
                asset.meshLocalBounds=read_native_mesh_bounds(asset.absolutePath);
                if(asset.meshLocalBounds && asset.meshMirrorX) {
                    const float low=-asset.meshLocalBounds->maximum.x,high=-asset.meshLocalBounds->minimum.x;
                    asset.meshLocalBounds->minimum.x=low;asset.meshLocalBounds->maximum.x=high;
                }
            }
            asset.nativeObject=reinterpret_cast<void*>(++self.next);
            self.assets.emplace(asset.nativeObject,asset);
        }
        for(auto& asset:assets) if(asset.nativeObject && asset.kind==reg::AssetKind::Mesh) {
            std::wstring material_role=asset.meshMaterialObjectRole;
            if(material_role.empty()) {
                if(asset.meshMaterialOverride)continue;
                // INI bridge parts use paired roles rather than catalogue-only
                // meshMaterialObjectRole: PRIMARY/SECONDARY/PILLAR_MODEL and,
                // only when authored, the corresponding MODEL_SIDE parts.
                material_role=asset.role;
                const auto model=material_role.rfind(L"MODEL");
                if(model==std::wstring::npos)continue;
                material_role.replace(model,5,L"MATERIAL");
                // Road/foot tunnels pair ENTRANCE_MODEL with ENTRANCE_MATERIAL;
                // rail FORM TUNNEL instead requires PORTAL_MATERIAL. Keep the
                // ordinary pair when present and never replace explicit mesh
                // material roles/overrides with this parser-contract fallback.
                if(asset.role==L"ENTRANCE_MODEL" &&
                    std::none_of(assets.begin(),assets.end(),[](const auto& sibling){
                        return sibling.role==L"ENTRANCE_MATERIAL" && sibling.kind==reg::AssetKind::Material;
                    })) material_role=L"PORTAL_MATERIAL";
            }
            for(const auto& sibling:assets) if(sibling.role==material_role &&
                sibling.kind==reg::AssetKind::Material && sibling.nativeObject) {
                self.assets[asset.nativeObject].meshMaterialOverride=sibling.nativeObject; break;
            }
        }
        // Roles are scoped to this entry/era's load batch. The same role names
        // recur in unrelated catalogue entries, so never search the global map.
        for(const auto& asset:assets) if(asset.createNativeObject && asset.nativeObject &&
            std::any_of(asset.seasonalMaterialRoles.begin(),asset.seasonalMaterialRoles.end(),[](const auto& role){return !role.empty();})) {
            std::array<std::filesystem::path,3> variants;
            for(std::size_t i=0;i<variants.size();++i) {
                const reg::LoadedAsset* match=nullptr;
                for(const auto& sibling:assets) if(!asset.seasonalMaterialRoles[i].empty() &&
                    sibling.role==asset.seasonalMaterialRoles[i] && sibling.kind==reg::AssetKind::Material && sibling.nativeObject) {
                    if(match){error=L"Ambiguous seasonal material role: "+asset.seasonalMaterialRoles[i];return false;}
                    match=&sibling;
                }
                if(!match){error=L"Missing seasonal material role: "+asset.seasonalMaterialRoles[i];return false;}
                variants[i]=match->absolutePath;
            }
            self.seasonal_materials[asset.nativeObject]=std::move(variants);
        }
        for(const auto& asset:assets) if(!asset.textureMaterialOwnerRole.empty()) {
            for(const auto& owner:assets) if(owner.role==asset.textureMaterialOwnerRole && owner.nativeObject)
                self.assets[owner.nativeObject].textureRotationDegrees=asset.textureRotationDegrees;
        }
        return true;
    }
    std::array<std::filesystem::path,3> seasonal_paths(void* handle) const override {
        const auto found=seasonal_materials.find(handle);
        return found==seasonal_materials.end()?std::array<std::filesystem::path,3>{}:found->second;
    }
    const reg::LoadedAsset& asset(void* handle) const override {
        const auto i=assets.find(handle);
        if(i==assets.end()) throw std::runtime_error("Preview resource descriptor unavailable.");
        return i->second;
    }
};
}
