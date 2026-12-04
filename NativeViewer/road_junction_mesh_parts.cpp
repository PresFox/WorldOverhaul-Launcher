#include "road_junction_controls.h"
#include <algorithm>
#include <cmath>
#include <cstring>
#include <fstream>
#include <stdexcept>

namespace native_viewer {
namespace render=wo_infrastructure::rendering;
std::vector<render::c3d_nodes::MeshPart> read_road_junction_mesh_parts(
    const std::filesystem::path& path,bool mirror_x) {
    std::ifstream file(path,std::ios::binary|std::ios::ate);
    if(!file)throw std::runtime_error("Junction mesh metadata cannot be opened: "+path.string());
    const auto size=file.tellg();
    if(size<20||size>64*1024*1024)throw std::runtime_error("Junction mesh metadata has invalid size.");
    std::vector<unsigned char> bytes(static_cast<std::size_t>(size));
    file.seekg(0);file.read(reinterpret_cast<char*>(bytes.data()),static_cast<std::streamsize>(bytes.size()));
    if(file.gcount()!=static_cast<std::streamsize>(bytes.size())||
        (std::memcmp(bytes.data(),"B3DMH",5)!=0&&std::memcmp(bytes.data(),"fromObj",7)!=0))
        throw std::runtime_error("Junction mesh metadata has invalid NMF header.");
    const auto require=[&](std::uint64_t at,std::uint64_t length) {
        if(at>bytes.size()||length>bytes.size()-at)throw std::runtime_error("Junction mesh metadata is truncated.");
    };
    const auto u32=[&](std::uint64_t at) {
        require(at,4);std::uint32_t value{};std::memcpy(&value,bytes.data()+at,4);return value;
    };
    const auto i16=[&](std::uint64_t at) {
        require(at,2);std::int16_t value{};std::memcpy(&value,bytes.data()+at,2);return value;
    };
    const auto count=u32(12);
    if(!count||count>256)throw std::runtime_error("Junction mesh part count is invalid.");
    std::uint64_t offset=20+static_cast<std::uint64_t>(u32(8))*64;
    require(20,offset-20);
    std::vector<render::c3d_nodes::MeshPart> parts;
    for(std::uint32_t index=0;index<count;++index) {
        require(offset,0xe8);
        if(u32(offset)!=0)throw std::runtime_error("Junction mesh has a non-geometric node.");
        render::c3d_nodes::MeshPart part;part.index=static_cast<int>(index);
        const auto* name=reinterpret_cast<const char*>(bytes.data()+offset+8);
        part.name.assign(name,std::find(name,name+64,'\0'));
        std::memcpy(&part.minimum,bytes.data()+offset+0xcc,12);
        std::memcpy(&part.maximum,bytes.data()+offset+0xd8,12);
        for(float value:{part.minimum.x,part.minimum.y,part.minimum.z,part.maximum.x,part.maximum.y,part.maximum.z})
            if(!std::isfinite(value))throw std::runtime_error("Junction mesh part bounds are non-finite.");
        if(part.minimum.x>part.maximum.x||part.minimum.y>part.maximum.y||part.minimum.z>part.maximum.z)
            throw std::runtime_error("Junction mesh part bounds are inverted.");
        if(mirror_x) {
            const float minimum=-part.maximum.x;part.maximum.x=-part.minimum.x;part.minimum.x=minimum;
        }
        const auto groups=u32(offset+0xe4);
        if(!groups||groups>65536)throw std::runtime_error("Junction mesh draw-group count is invalid.");
        auto cursor=offset+0xe8;
        // Follow the native streams, not record length: authored exporters use
        // both record-byte and historical record-byte-plus-four conventions.
        for(std::uint32_t group=0;group<groups;++group) {
            require(cursor,0x1c);
            const std::uint64_t vertices=u32(cursor+4),raw_indices=u32(cursor+8);
            const auto subgroups=u32(cursor+12),extras=u32(cursor+16),flags=u32(cursor+20),extra_flags=u32(cursor+24);
            if(subgroups>65536||extras>65536)throw std::runtime_error("Junction mesh stream count is invalid.");
            const auto indices=raw_indices-raw_indices%3;
            cursor+=0x1c;
            const std::uint64_t vertex_stride=12+((flags&8)?12:0)+((flags&16)?12:0)+((flags&32)?12:0)+
                ((flags&0x100)?8:0)+((flags&0x200)?8:0)+((flags&0x400)?8:0)+((flags&0x800)?8:0)+
                ((flags&0x20000)?8:0)+((flags&0x10000)?4:0);
            const auto stream_bytes=indices*2+vertices*vertex_stride+indices/3*((flags&0x40000)?40:0);
            require(cursor,stream_bytes);cursor+=stream_bytes;
            const std::uint64_t extra_stride=12+((extra_flags&8)?12:0)+((extra_flags&16)?16:0)+((extra_flags&32)?12:0)+
                ((extra_flags&0x100)?8:0)+((extra_flags&0x200)?8:0)+((extra_flags&0x400)?8:0)+((extra_flags&0x800)?8:0);
            for(std::uint32_t extra=0;extra<extras;++extra) {
                const auto extra_bytes=vertices*extra_stride;require(cursor,extra_bytes);cursor+=extra_bytes;
            }
            for(std::uint32_t subgroup=0;subgroup<subgroups;++subgroup) {
                require(cursor,12);const auto nodes=i16(cursor+10);
                const auto bytes_in_group=12+(nodes>0?static_cast<std::uint64_t>(nodes)*2:0);
                require(cursor,bytes_in_group);cursor+=bytes_in_group;
            }
        }
        offset=cursor;parts.push_back(std::move(part));
    }
    return parts;
}

} // namespace native_viewer
