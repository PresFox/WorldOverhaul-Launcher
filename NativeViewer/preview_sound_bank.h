#pragma once

#include <algorithm>
#include <cstdint>
#include <filesystem>
#include <fstream>
#include <sstream>
#include <stdexcept>
#include <string>
#include <string_view>

namespace native_viewer {
namespace preview_bank_detail {
// C3D 1.2.0.9 copies an 18-byte WAVEFORMATEX even for 16-byte PCM fmt chunks.
// Make cbSize explicit so the next RIFF tag cannot become an extension length
// when XAudio2 creates the source voice. Keep all samples and other chunks.
inline void stage_wave(const std::filesystem::path& source,const std::filesystem::path& output) {
    std::ifstream in(source,std::ios::binary|std::ios::ate);
    const auto size=in.tellg();
    if(size<44||size>128*1024*1024)throw std::runtime_error("Missing or oversized preview WAV: "+source.string());
    std::string bytes(static_cast<std::size_t>(size),'\0');
    in.seekg(0);
    if(!in.read(bytes.data(),size)||!bytes.starts_with("RIFF")||bytes.compare(8,4,"WAVE"))
        throw std::runtime_error("Expected RIFF WAVE audio");
    const auto value=[&](std::size_t at,unsigned length){
        std::uint32_t number{};
        for(unsigned j=0;j<length;++j)number|=std::uint32_t(static_cast<unsigned char>(bytes[at+j]))<<(8*j);
        return number;
    };
    bool format=false,samples=false;
    for(std::size_t at=12;at+8<=bytes.size();){
        auto length=value(at+4,4);
        const auto start=at+8;
        if(length>bytes.size()-start)throw std::runtime_error("Truncated WAV chunk");
        if(!bytes.compare(at,4,"fmt ")){
            if(format||length<16||value(start+2,2)!=1||
               (value(start,2)!=1&&value(start,2)!=3))
                throw std::runtime_error("C3D positional audio requires a mono PCM or float WAV");
            if(length==16){
                bytes.insert(start+16,2,'\0');
                bytes[at+4]=18;
                length=18;
                const auto riff=bytes.size()-8;
                for(unsigned j=0;j<4;++j)bytes[4+j]=static_cast<char>(riff>>(8*j));
            }
            if(length<18||value(start+16,2))throw std::runtime_error("Unsupported extended WAV format");
            format=true;
        }
        if(!bytes.compare(at,4,"data")&&length)samples=true;
        at=start+length+(length&1);
    }
    if(!format||!samples)throw std::runtime_error("Missing WAV format or samples");
    std::ofstream out(output,std::ios::binary);
    out.write(bytes.data(),bytes.size());
    out.close();
    if(!out)throw std::runtime_error("Cannot stage preview WAV");
}
}

// C3D eagerly constructs every voice listed in its input. Preserve the stock
// curves, doppler settings and event variations, with one slot per variation.
// The caller assigns a distinct staging name per event for the mixer lifetime.
inline void prepare_sound_bank(const std::filesystem::path& media,const std::filesystem::path& directory,
                               const std::string& event,const std::string& staging_name) {
    std::ifstream input(media/"sounds/script.ini");
    if(!input)throw std::runtime_error("Cannot read the installed sound bank");
    std::ostringstream bank;
    std::string line;
    unsigned variations=0,files=0;
    bool selected=false;
    while(std::getline(input,line)){
        std::istringstream row(line.substr(0,line.find("//")));
        std::string key,arg;
        if(!(row>>key))continue;
        if(key.starts_with("$")&&selected)break;
        row>>arg;
        if(key=="$END")break;
        if(key=="$EVENT3D"){
            if(arg==event&&arg.size()<64){
                selected=true;
                bank<<key<<" "<<arg<<"\n";
            }
        }else if(key.starts_with("$CURVE_")||key=="$ACTUAL_DOPPLER_SCALER"){
            bank<<line<<"\n";
        }else if(selected){
            if(key=="DISTANCE_HEAR"||key=="VOLUME")bank<<key<<" "<<arg<<"\n";
            else if(key=="VARIATIONS"){
                std::istringstream count(arg);
                if(!(count>>variations)||!variations||variations>128)
                    throw std::runtime_error("Invalid sound variation count");
                bank<<"VARIATIONS "<<variations<<"\n";
            }else if(key=="CAPACITY_PER_VARIATION")bank<<"CAPACITY_PER_VARIATION 1\n";
            else {
                const auto relative=std::filesystem::path(key).lexically_normal();
                if(relative.has_root_path()||*relative.begin()==".."||files>=variations)
                    throw std::runtime_error("Invalid sound variation path");
                // C3D keys its process-wide sample cache by the unprefixed filename.
                const auto name=staging_name+"_"+std::to_string(files++)+".wav";
                preview_bank_detail::stage_wave(media/relative,directory/name);
                bank<<name<<"\n";
            }
        }
    }
    if(!selected||!files||files!=variations)throw std::runtime_error("C3D 3D sound event is unavailable: "+event);
    std::ofstream out(directory/(staging_name+".ini"));
    out<<bank.str()<<"$END\n";
    out.close();
    if(!out)throw std::runtime_error("Cannot stage preview sound bank");
}
}
