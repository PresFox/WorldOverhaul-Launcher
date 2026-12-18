#include "../scene_audio.h"
#include "../audio_zoom.h"

#include <chrono>
#include <cmath>
#include <cstdint>
#include <filesystem>
#include <fstream>
#include <iostream>
#include <span>
#include <stdexcept>
#include <string>
#include <vector>

namespace fs = std::filesystem;
namespace {
constexpr native_viewer::CameraState origin{0,0,0,0,0};
void require(bool ok,const char* message){if(!ok)throw std::runtime_error(message);}
void put16(std::ostream& out,std::uint16_t v){out.put(static_cast<char>(v));out.put(static_cast<char>(v>>8));}
void put32(std::ostream& out,std::uint32_t v){for(int i=0;i<4;++i)out.put(static_cast<char>(v>>(8*i)));}
void write_fixture(const fs::path& media) {
    fs::create_directories(media/"sounds"/"wav");
    {
        std::ofstream bank(media/"sounds"/"script.ini");
        bank << "$CURVE_NEW rolloff\n$CURVE_ADD_POINT rolloff 0 1\n$CURVE_ADD_POINT rolloff 0.2 0\n"
                "$CURVE_SET_FOR_VOLUME rolloff\n"
                "$EVENT3D test_loop\n DISTANCE_HEAR 100\n VOLUME 1\n VARIATIONS 1\n"
                " CAPACITY_PER_VARIATION 2\n sounds/wav/constant.wav\n$END\n";
    }
    constexpr std::uint32_t frames=48000;
    std::ofstream wav(media/"sounds"/"wav"/"constant.wav",std::ios::binary);
    wav.write("RIFF",4);put32(wav,36+frames*2);wav.write("WAVEfmt ",8);put32(wav,16);
    put16(wav,1);put16(wav,1);put32(wav,48000);put32(wav,96000);put16(wav,2);put16(wav,16);
    wav.write("data",4);put32(wav,frames*2);
    for(std::uint32_t i=0;i<frames;++i)put16(wav,8192);
}
std::string read_bytes(const fs::path& path) {
    std::ifstream in(path,std::ios::binary|std::ios::ate);const auto n=in.tellg();
    if(n<0)throw std::runtime_error("cannot read output");
    std::string b(static_cast<std::size_t>(n),'\0');in.seekg(0);in.read(b.data(),n);return b;
}
std::uint32_t read32(const std::string& b,std::size_t p){
    return static_cast<unsigned char>(b[p])|(std::uint32_t(static_cast<unsigned char>(b[p+1]))<<8)|
        (std::uint32_t(static_cast<unsigned char>(b[p+2]))<<16)|(std::uint32_t(static_cast<unsigned char>(b[p+3]))<<24);
}
std::int16_t read16(const std::string& b,std::size_t p){return static_cast<std::int16_t>(
    static_cast<unsigned char>(b[p])|(std::uint16_t(static_cast<unsigned char>(b[p+1]))<<8));}
void render(const fs::path& media,const fs::path& out,int fps,int frames,bool duplicate=false,float x=0,
            const std::string& event="test_loop") {
    native_viewer::SceneAudio audio(media,out,fps);
    const native_viewer::FilmVoice voice{"vehicle-1",event,x,0,0,1.0f,1.0f,false};
    for(int i=0;i<frames;++i) {
        if(duplicate) { const native_viewer::FilmVoice copies[]{voice,voice}; audio.append(origin,copies); }
        else { const native_viewer::FilmVoice voices[]{voice}; audio.append(origin,voices); }
    }
    audio.finish();
}
}

int main() {
    const auto temp=fs::temp_directory_path()/("wo_scene_audio_"+
        std::to_string(std::chrono::steady_clock::now().time_since_epoch().count()));
    struct Cleanup{fs::path p;~Cleanup(){std::error_code e;fs::remove_all(p,e);}} cleanup{temp};
    try {
        const auto media=temp/"media";fs::create_directories(temp);write_fixture(media);
        const auto one=temp/"one.wav",two=temp/"two.wav",right=temp/"right.wav",workshop=temp/"workshop.wav";
        const auto package=media/"workshop_wip"/"9000000046";
        fs::create_directories(package/"sounds"/"maglev");
        { std::ofstream cfg(package/"workshopconfig.ini");cfg<<"$ADD_CUSTOM_SOUNDS3D sounds/maglev_vehicle_bank.ini\n"; }
        { std::ofstream bank(package/"sounds"/"maglev_vehicle_bank.ini");
          bank<<"$CURVE_NEW workshop_rolloff\n$CURVE_ADD_POINT workshop_rolloff 0 1\n"
                "$CURVE_ADD_POINT workshop_rolloff 1 0\n$CURVE_SET_FOR_VOLUME workshop_rolloff\n"
                "$EVENT3D cd71_transrapid_hum\nDISTANCE_HEAR 350\nVOLUME 0.1\nVARIATIONS 1\n"
                "sounds/maglev/hum.wav\n$END\n"; }
        fs::copy_file(media/"sounds"/"wav"/"constant.wav",package/"sounds"/"maglev"/"hum.wav");
        // Forty frames at 29 fps test rational boundaries and one-shot lifetime.
        render(media,one,29,40);
        render(media,two,29,40,true);
        render(media,right,30,31,false,10.0f);
        render(media,workshop,30,1,false,35,"9000000046/cd71_transrapid_hum");
        const auto a=read_bytes(one),b=read_bytes(two),p=read_bytes(right),w=read_bytes(workshop);
        const auto samples=std::uint64_t(40)*48000/29;
        require(a.size()==44+samples*4 && read32(a,4)==a.size()-8 && read32(a,40)==samples*4,
            "output uses exact rational frame sample counts and patched RIFF sizes");
        require(a==b,"duplicate vehicle IDs do not start a voice twice");
        require(std::abs(read16(a,44))>1000,"nearby one-shot audio is mixed");
        for(std::size_t i=44+48000*4;i<a.size();i+=4)
            require(read16(a,i)==0&&read16(a,i+2)==0,"non-looping voice ends once and stays silent");
        require(std::abs(read16(p,44+2))>std::abs(read16(p,44)),"right-side source is panned to the right channel");
        require(read16(p,46)==4096,"installed attenuation curve is interpolated at 10% of the hearing radius");
        native_viewer::SceneAudio live(media,30);
        const native_viewer::FilmVoice voices[]{{"vehicle-1","test_loop",10,0,0,1.0f,1.0f,false}};
        std::string recording;
        for(int i=0;i<31;++i) {
            const auto pcm=live.mix(origin,voices);
            require(pcm.size()==1600*4,"30 fps delivers exactly 1600 stereo PCM16 pairs per frame");
            recording.append(pcm.data(),pcm.size());
        }
        live.finish();
        require(recording==p.substr(44),"live PCM matches WAV samples across one-shot completion");
        auto zoom=origin;
        using native_viewer::audio_zoom_for_source;
        const auto plain=audio_zoom_for_source(zoom,0,0,10);
        require(plain.distance_scale==1 && plain.gain==1,"normal lens keeps the original mix");
        zoom.fov=15;
        const auto centre=audio_zoom_for_source(zoom,0,0,10);
        require(centre.distance_scale>.31 && centre.distance_scale<.32 && centre.gain>1,
                "on-axis magnification follows the lens");
        require(audio_zoom_for_source(zoom,0,0,-10).gain==1 && audio_zoom_for_source(zoom,10,0,0).gain==1,
                "rear and side voices keep their original gain");
        require(audio_zoom_for_source(zoom,0,0,0).gain==1,"coincident source stays finite");
        const auto shoulder=audio_zoom_for_source(zoom,2,0,10);
        require(shoulder.distance_scale>centre.distance_scale && shoulder.distance_scale<1 &&
                shoulder.gain>1 && shoulder.gain<centre.gain,"zoom fades out beyond the centre");
        zoom.yaw=1.5707963f;
        zoom.pitch=-.7853982f;
        require(audio_zoom_for_source(zoom,10,-10,0).gain==centre.gain && audio_zoom_for_source(zoom,10,0,0).gain==1,
                "focus follows the camera yaw and pitch");
        zoom=origin;
        zoom.fov=native_viewer::camera_min_fov_degrees;
        const auto max_zoom=audio_zoom_for_source(zoom,0,0,10);
        require(std::abs(max_zoom.distance_scale-.04)<1.e-6 && std::abs(20.*std::log10(max_zoom.gain)-12.)<1.e-5,
                "25x lens adds 12 dB on the optical axis");
        native_viewer::SceneAudio loud(media,30);
        const native_viewer::FilmVoice pair[]{{"one","test_loop",0,0,10,1,1},{"two","test_loop",0,0,10,1,1}};
        const auto hot=loud.mix(zoom,pair);
        const std::string limited(hot.data(),hot.size());
        for(std::size_t i=0;i<limited.size();i+=4)
            require(read16(limited,i)==read16(limited,i+2) && read16(limited,i)>27000 &&
                    read16(limited,i)<28000,"stereo limiter protects a loud, centred pair");
        require(read16(w,46)>730&&read16(w,46)<745,
            "film mixer resolves the Workshop sample, event gain, and authored attenuation curve");
        bool bad_fps=false;
        try { native_viewer::SceneAudio invalid(media,temp/"bad.wav",241); }
        catch(const std::invalid_argument&) { bad_fps=true; }
        require(bad_fps,"invalid frame rates fail clearly");
        std::cout << "scene audio mixer tests passed\n";
        return 0;
    } catch(const std::exception& e) {
        std::cerr << e.what() << '\n';return 1;
    }
}
