#include "road_junction_controls.h"
#include <chrono>
#include <cmath>
#include <cstring>
#include <fstream>
#include <iostream>
#include <limits>
#include <stdexcept>

namespace {
void check(bool value,const char* message) {if(!value)throw std::runtime_error(message);}
template<class T> void put(std::vector<unsigned char>& bytes,std::size_t at,T value) {
    std::memcpy(bytes.data()+at,&value,sizeof(value));
}
std::vector<unsigned char> fixture() {
    // Two native geometric records with deliberately non-authoritative length
    // fields. C3D walks stream flags/counts rather than those length fields.
    constexpr std::size_t record_size=0xe8+0x1c+6+36;
    std::vector<unsigned char> bytes(20+2*record_size);
    std::memcpy(bytes.data(),"B3DMH\0" "10",8);
    put<std::uint32_t>(bytes,12,2);
    put<std::uint32_t>(bytes,16,static_cast<std::uint32_t>(bytes.size()));
    for(unsigned i=0;i<2;++i) {
        const auto at=20+i*record_size;
        const char* name=i?"extendible":"fixed";
        std::memcpy(bytes.data()+at+8,name,std::strlen(name));
        put<std::uint32_t>(bytes,at+4,1);
        const float bounds[]{-2.f-i,-1,0,4.f+i,5,6};
        std::memcpy(bytes.data()+at+0xcc,bounds,sizeof(bounds));
        put<std::uint32_t>(bytes,at+0xe4,1);
        put<std::uint32_t>(bytes,at+0xe8+4,3);
        put<std::uint32_t>(bytes,at+0xe8+8,3);
    }
    return bytes;
}
void write(const std::filesystem::path& path,const std::vector<unsigned char>& bytes) {
    std::ofstream file(path,std::ios::binary|std::ios::trunc);
    file.write(reinterpret_cast<const char*>(bytes.data()),static_cast<std::streamsize>(bytes.size()));
    check(file.good(),"fixture write failed");
}
void rejected(const std::filesystem::path& path,const char* message) {
    bool failed=false;
    try {(void)native_viewer::read_road_junction_mesh_parts(path,false);}
    catch(const std::runtime_error&) {failed=true;}
    check(failed,message);
}
}
int main(int argc,char** argv) try {
    const auto path=std::filesystem::temp_directory_path()/
        ("wo_junction_parts_"+std::to_string(std::chrono::steady_clock::now().time_since_epoch().count())+".nmf");
    struct Remove {std::filesystem::path path;~Remove(){std::error_code error;std::filesystem::remove(path,error);}} remove{path};
    auto bytes=fixture();write(path,bytes);
    const auto parts=native_viewer::read_road_junction_mesh_parts(path,false);
    check(parts.size()==2&&parts[0].index==0&&parts[1].index==1,"authored part indices changed");
    check(parts[0].name=="fixed"&&parts[1].name=="extendible","authored part names changed");
    check(parts[0].minimum.x==-2&&parts[0].maximum.x==4&&parts[1].minimum.x==-3&&parts[1].maximum.x==5,
        "native header bounds changed");
    const auto mirrored=native_viewer::read_road_junction_mesh_parts(path,true);
    check(mirrored[1].minimum.x==-5&&mirrored[1].maximum.x==3&&mirrored[1].minimum.y==-1&&mirrored[1].maximum.y==5,
        "loaded mirror bounds are wrong");
    bytes.pop_back();write(path,bytes);rejected(path,"truncated final vertex stream was accepted");
    bytes=fixture();put<float>(bytes,20+0xcc,std::numeric_limits<float>::infinity());write(path,bytes);
    rejected(path,"non-finite part bounds were accepted");
    bytes=fixture();put<std::uint32_t>(bytes,12,257);write(path,bytes);rejected(path,"oversized part count was accepted");
    bytes=fixture();put<std::uint32_t>(bytes,20,1);write(path,bytes);rejected(path,"non-geometric signal node was accepted");
    if(argc>1)for(const auto* era:{"default","old","mid","late"}) {
        const auto directory=std::filesystem::u8path(argv[1])/era;
        const auto pole=native_viewer::read_road_junction_mesh_parts(directory/"pole.nmf",false);
        const auto flipped=native_viewer::read_road_junction_mesh_parts(directory/"pole.nmf",true);
        const auto head=native_viewer::read_road_junction_mesh_parts(directory/"semaphore.nmf",false);
        check(pole.size()==2&&pole[1].name=="extendible"&&head.size()==1,"native era signal part contract changed");
        check(flipped[1].minimum.x==-pole[1].maximum.x&&flipped[1].maximum.x==-pole[1].minimum.x,
            "native era signal mirror bounds differ");
    }
    std::cout<<"junction mesh metadata checks passed\n";return 0;
} catch(const std::exception& error) {std::cerr<<error.what()<<'\n';return 1;}
