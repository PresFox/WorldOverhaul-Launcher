#pragma once

#include <algorithm>
#include <cstdint>
#include <filesystem>
#include <fstream>
#include <iomanip>
#include <optional>
#include <sstream>
#include <stdexcept>
#include <string>
#include <string_view>

namespace native_viewer {
namespace preview_bank_detail {
struct WorkshopSoundEvent {
    std::string local_event;
    std::filesystem::path package_root;
    std::filesystem::path bank_file;
};

inline std::string uncomment(std::string line) {
    if (const auto p=line.find("//");p!=std::string::npos) line.resize(p);
    return line;
}

inline std::filesystem::path local_file(const std::filesystem::path& root,std::string name) {
    namespace fs=std::filesystem;
    std::replace(name.begin(),name.end(),'\\','/');
    const fs::path relative(name);
    if(relative.empty()||relative.has_root_path()||name.find(':')!=std::string::npos)
        throw std::runtime_error("Workshop sound path must be relative: "+name);
    const auto clean=relative.lexically_normal();
    if(clean.empty()||*clean.begin()=="..")throw std::runtime_error("Workshop sound path escapes its package: "+name);
    const auto base=fs::canonical(root);
    const auto path=fs::weakly_canonical(base/clean);
    const auto inside=path.lexically_relative(base);
    if(inside.empty()||inside.has_root_path()||*inside.begin()==".."||!fs::is_regular_file(path))
        throw std::runtime_error("Workshop sound file is unavailable inside its package: "+name);
    return path;
}

inline std::optional<WorkshopSoundEvent> find_workshop_sound_event(
    const std::filesystem::path& media,const std::string& full_event) {
    namespace fs=std::filesystem;
    const auto slash=full_event.find('/');
    if(slash==std::string::npos||slash==0||slash+1>=full_event.size()||full_event.size()>=64||
       full_event.find('/',slash+1)!=std::string::npos)
        return std::nullopt;
    const auto id=full_event.substr(0,slash);
    if(id.size()>20||!std::all_of(id.begin(),id.end(),[](unsigned char c){return c>='0'&&c<='9';}))
        return std::nullopt;
    const auto local=full_event.substr(slash+1);
    if(!std::all_of(local.begin(),local.end(),[](unsigned char c){return (c>='a'&&c<='z')||(c>='A'&&c<='Z')||
        (c>='0'&&c<='9')||c=='_'||c=='-';})) return std::nullopt;

    const auto package=media/"workshop_wip"/id;
    std::error_code ec;
    if(!fs::is_directory(package,ec)||ec) return std::nullopt;
    const auto workshop_root=fs::canonical(media/"workshop_wip");
    const auto package_root=fs::canonical(package);
    const auto package_inside=package_root.lexically_relative(workshop_root);
    if(package_inside.empty()||package_inside.has_root_path()||*package_inside.begin()=="..")
        return std::nullopt;
    if(!fs::is_regular_file(package/"workshopconfig.ini",ec))return std::nullopt;
    const auto config=local_file(package,"workshopconfig.ini");
    if(fs::file_size(config)>512*1024)throw std::runtime_error("Workshop config is too large");
    std::ifstream in(config);
    if(!in)throw std::runtime_error("Cannot read Workshop sound declarations");
    // Locate the declaration only. Let the usual live or film bank reader
    // interpret the event, including its curves, relative to this package.
    unsigned declarations=0;
    std::string line;
    while(std::getline(in,line)){
        std::istringstream row(uncomment(std::move(line)));
        std::string key,path;
        if(!(row>>key>>std::quoted(path))||key!="$ADD_CUSTOM_SOUNDS3D")continue;
        if(++declarations>128)throw std::runtime_error("Too many Workshop sound bank declarations");
        fs::path bank;
        try { bank=local_file(package_root,path); }
        catch(const std::runtime_error&) { continue; } // Unavailable or outside the pack.
        if(fs::file_size(bank)>512*1024)continue;
        std::ifstream entries(bank);
        std::string entry;
        while(std::getline(entries,entry)){
            std::istringstream event(uncomment(std::move(entry)));
            std::string token,name;
            if(!(event>>token))continue;
            if(token=="$END")break;
            if(token=="$EVENT3D" && event>>name && name==local)
                return WorkshopSoundEvent{local,package_root,bank};
        }
    }
    return std::nullopt;
}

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
    const auto workshop=preview_bank_detail::find_workshop_sound_event(media,event);
    const auto source=workshop?workshop->bank_file:media/"sounds"/"script.ini";
    const auto selected_event=workshop?workshop->local_event:event;
    std::ifstream input(source);
    if(!input)throw std::runtime_error(workshop?"Cannot read declared Workshop sound bank":"Cannot read the installed sound bank");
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
            if(arg==selected_event&&event.size()<64){
                selected=true;
                bank<<key<<" "<<event<<"\n";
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
                if(key.empty()||(workshop&&key[0]=='-'))continue;
                if(files>=variations)throw std::runtime_error("Invalid sound variation path");
                std::filesystem::path sample;
                if(workshop)sample=preview_bank_detail::local_file(workshop->package_root,key);
                else {
                    const auto relative=std::filesystem::path(key).lexically_normal();
                    if(relative.empty()||relative.has_root_path()||*relative.begin()=="..")
                        throw std::runtime_error("Invalid sound variation path");
                    sample=media/relative;
                }
                // C3D keys its process-wide sample cache by the unprefixed filename.
                const auto name=staging_name+"_"+std::to_string(files++)+".wav";
                preview_bank_detail::stage_wave(sample,directory/name);
                bank<<name<<"\n";
            }
        }
    }
    if(!selected||!files||files!=variations)
        throw std::runtime_error((workshop?"Declared Workshop":"C3D")+std::string(" 3D sound event is unavailable: ")+event);
    std::ofstream out(directory/(staging_name+".ini"));
    out<<bank.str()<<"$END\n";
    out.close();
    if(!out)throw std::runtime_error("Cannot stage preview sound bank");
}
}
