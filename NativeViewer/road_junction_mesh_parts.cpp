#include "road_junction_controls.h"
#include "preview_nmf_validation.h"
#include <algorithm>
#include <cmath>
#include <cstring>
#include <fstream>
#include <stdexcept>

namespace native_viewer {
namespace render=wo_infrastructure::rendering;
namespace {
constexpr std::uint32_t known_vertex_streams=0x70f3b;
constexpr std::uint32_t known_extra_streams=0xf38;

std::vector<render::c3d_nodes::MeshPart> read_mesh(
    const std::filesystem::path& path,bool junction,bool mirror_x,bool collect_parts) {
    std::ifstream file(path,std::ios::binary|std::ios::ate);
    if(!file)throw std::runtime_error("NMF mesh cannot be opened.");
    const auto size=file.tellg();
    if(size<20||size>64*1024*1024)throw std::runtime_error("NMF mesh has invalid size.");
    std::vector<unsigned char> bytes(static_cast<std::size_t>(size));
    file.seekg(0);file.read(reinterpret_cast<char*>(bytes.data()),static_cast<std::streamsize>(bytes.size()));
    const bool native=std::memcmp(bytes.data(),"B3DMH",junction?5:6)==0;
    const bool converted=std::memcmp(bytes.data(),"fromObj",junction?7:8)==0;
    if(file.gcount()!=static_cast<std::streamsize>(bytes.size())||(!native&&!converted))
        throw std::runtime_error("NMF mesh has an invalid signature or header.");
    const auto require=[&](std::uint64_t at,std::uint64_t length) {
        if(at>bytes.size()||length>bytes.size()-at)throw std::runtime_error("NMF mesh is truncated.");
    };
    const auto u32=[&](std::uint64_t at) {
        require(at,4);std::uint32_t value{};std::memcpy(&value,bytes.data()+at,4);return value;
    };
    const auto i16=[&](std::uint64_t at) {
        require(at,2);std::int16_t value{};std::memcpy(&value,bytes.data()+at,2);return value;
    };
    const auto count=u32(12);
    if(junction&&(!count||count>256))throw std::runtime_error("NMF mesh part count is invalid.");
    std::uint64_t offset=20+static_cast<std::uint64_t>(u32(8))*64;
    require(20,offset-20);
    if(!junction&&count>(bytes.size()-offset)/0xe4+1)
        throw std::runtime_error("NMF mesh part count exceeds file size.");
    std::vector<render::c3d_nodes::MeshPart> parts;
    bool drawable=false;
    for(std::uint32_t index=0;index<count;++index) {
        // The native loader tolerates a short final helper record. A geometry
        // record with a complete header must still have all of its streams.
        if(!junction&&native&&index==count-1&&bytes.size()-offset<0xe4&&bytes.size()-offset>=4&&
            (u32(offset)==1||u32(offset)==2)) break;
        require(offset,0xe4);
        const auto type=u32(offset);
        if(!junction&&(type==1||type==2)) {
            const auto length=type==1?0xe4+0x40:u32(offset+4);
            if(length<0xe4)throw std::runtime_error("NMF mesh helper record has an invalid length.");
            require(offset,length);offset+=length;
            continue;
        }
        require(offset,0xe8);
        if(type!=0)throw std::runtime_error("NMF mesh has an unsupported record type.");
        render::c3d_nodes::MeshPart part;part.index=static_cast<int>(index);
        const auto* name=reinterpret_cast<const char*>(bytes.data()+offset+8);
        part.name.assign(name,std::find(name,name+64,'\0'));
        std::memcpy(&part.minimum,bytes.data()+offset+0xcc,12);
        std::memcpy(&part.maximum,bytes.data()+offset+0xd8,12);
        for(float value:{part.minimum.x,part.minimum.y,part.minimum.z,part.maximum.x,part.maximum.y,part.maximum.z})
            if(!std::isfinite(value))throw std::runtime_error("NMF mesh part bounds are non-finite.");
        if(part.minimum.x>part.maximum.x||part.minimum.y>part.maximum.y||part.minimum.z>part.maximum.z)
            throw std::runtime_error("NMF mesh part bounds are inverted.");
        if(mirror_x) {
            const float minimum=-part.maximum.x;part.maximum.x=-part.minimum.x;part.minimum.x=minimum;
        }
        const auto groups=u32(offset+0xe4);
        if((junction&&!groups)||groups>65536)throw std::runtime_error("NMF mesh draw-group count is invalid.");
        auto cursor=offset+0xe8;
        bool part_drawable=false;
        // Follow the native streams, not record length: authored exporters use
        // both record-byte and historical record-byte-plus-four conventions.
        for(std::uint32_t group=0;group<groups;++group) {
            require(cursor,0x1c);
            const std::uint64_t vertices=u32(cursor+4),raw_indices=u32(cursor+8);
            const auto subgroups=u32(cursor+12),extras=u32(cursor+16),flags=u32(cursor+20),extra_flags=u32(cursor+24);
            if(subgroups>65536||extras>65536)throw std::runtime_error("NMF mesh stream count is invalid.");
            if(!junction&&((flags&~known_vertex_streams)||(extras&&(extra_flags&~known_extra_streams))))
                throw std::runtime_error("NMF mesh uses unsupported vertex streams.");
            const auto indices=raw_indices-raw_indices%3;
            cursor+=0x1c;
            const std::uint64_t vertex_stride=12+((flags&8)?12:0)+((flags&16)?12:0)+((flags&32)?12:0)+
                ((flags&0x100)?8:0)+((flags&0x200)?8:0)+((flags&0x400)?8:0)+((flags&0x800)?8:0)+
                ((flags&0x20000)?8:0)+((flags&0x10000)?4:0);
            const auto stream_bytes=indices*2+vertices*vertex_stride+indices/3*((flags&0x40000)?40:0);
            require(cursor,stream_bytes);
            if(!junction) {
                for(std::uint64_t i=0;i<indices;++i) {
                    std::uint16_t vertex{};
                    std::memcpy(&vertex,bytes.data()+cursor+i*2,sizeof(vertex));
                    if(vertex>=vertices)throw std::runtime_error("NMF mesh has an out-of-range vertex index.");
                }
                const auto position_start=cursor+indices*2;
                for(std::uint64_t i=0;i<vertices*3;++i) {
                    float component{};
                    std::memcpy(&component,bytes.data()+position_start+i*4,sizeof(component));
                    if(!std::isfinite(component))throw std::runtime_error("NMF mesh has a non-finite vertex.");
                }
                part_drawable=part_drawable||indices>=3;
            }
            cursor+=stream_bytes;
            const std::uint64_t extra_stride=12+((extra_flags&8)?12:0)+((extra_flags&16)?16:0)+((extra_flags&32)?12:0)+
                ((extra_flags&0x100)?8:0)+((extra_flags&0x200)?8:0)+((extra_flags&0x400)?8:0)+((extra_flags&0x800)?8:0);
            const auto extra_bytes=vertices*extra_stride*extras;
            require(cursor,extra_bytes);cursor+=extra_bytes;
            for(std::uint32_t subgroup=0;subgroup<subgroups;++subgroup) {
                require(cursor,12);const auto nodes=i16(cursor+10);
                const auto bytes_in_group=12+(nodes>0?static_cast<std::uint64_t>(nodes)*2:0);
                require(cursor,bytes_in_group);cursor+=bytes_in_group;
            }
        }
        offset=cursor;
        drawable=drawable||part_drawable;
        if(junction || (collect_parts&&part_drawable)) parts.push_back(std::move(part));
    }
    if(!junction&&!drawable)throw std::runtime_error("NMF mesh has no drawable triangles.");
    return parts;
}
}

std::vector<render::c3d_nodes::MeshPart> read_road_junction_mesh_parts(
    const std::filesystem::path& path,bool mirror_x) {
    return read_mesh(path,true,mirror_x,true);
}

std::vector<render::c3d_nodes::MeshPart> read_preview_nmf_parts(const std::filesystem::path& path) {
    return read_mesh(path,false,false,true);
}

void validate_preview_nmf(const std::filesystem::path& path) {
    (void)read_mesh(path,false,false,false);
}

} // namespace native_viewer
