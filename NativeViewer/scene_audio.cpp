#include "scene_audio.h"
#include "audio_zoom.h"
#include "preview_sound_bank.h"

#include <algorithm>
#include <array>
#include <bit>
#include <cmath>
#include <cstdint>
#include <fstream>
#include <limits>
#include <map>
#include <set>
#include <sstream>
#include <stdexcept>
#include <string_view>
#include <utility>
#include <vector>

namespace native_viewer {
namespace {
constexpr std::uint32_t kRate = 48000;
constexpr std::uint64_t kMaxDataBytes = 1ull << 30;
constexpr double kSoundSpeed = 343.0;

std::uint16_t u16(const std::string& b, std::size_t p) {
    return static_cast<std::uint16_t>(static_cast<unsigned char>(b[p]) |
        (static_cast<unsigned char>(b[p + 1]) << 8));
}
std::uint32_t u32(const std::string& b, std::size_t p) {
    return static_cast<std::uint32_t>(static_cast<unsigned char>(b[p])) |
        (static_cast<std::uint32_t>(static_cast<unsigned char>(b[p + 1])) << 8) |
        (static_cast<std::uint32_t>(static_cast<unsigned char>(b[p + 2])) << 16) |
        (static_cast<std::uint32_t>(static_cast<unsigned char>(b[p + 3])) << 24);
}
void put32(std::ostream& out, std::uint32_t v) {
    const std::array<char,4> b{static_cast<char>(v),static_cast<char>(v>>8),
        static_cast<char>(v>>16),static_cast<char>(v>>24)};
    out.write(b.data(), b.size());
}
std::string trim_comment(std::string line) {
    if (const auto p = line.find("//"); p != std::string::npos) line.resize(p);
    return line;
}
std::uint64_t hash_text(std::string_view s, std::uint64_t h = 1469598103934665603ull) {
    for (unsigned char c : s) { h ^= c; h *= 1099511628211ull; }
    return h;
}

struct Sample {
    std::uint32_t rate{};
    std::vector<float> mono;
};
Sample load_wave(const std::filesystem::path& path) {
    std::ifstream in(path, std::ios::binary | std::ios::ate);
    const auto end = in.tellg();
    if (!in || end < 44 || end > 128 * 1024 * 1024)
        throw std::runtime_error("Missing or oversized scene WAV: " + path.string());
    std::string b(static_cast<std::size_t>(end), '\0');
    in.seekg(0);
    if (!in.read(b.data(), static_cast<std::streamsize>(b.size())) || b.compare(0,4,"RIFF") || b.compare(8,4,"WAVE"))
        throw std::runtime_error("Expected RIFF/WAVE scene audio: " + path.string());
    bool have_fmt = false;
    std::uint16_t format{}, channels{}, bits{}, align{};
    std::uint32_t rate{};
    std::size_t data = 0, bytes = 0;
    for (std::size_t p = 12; p + 8 <= b.size();) {
        const auto n = static_cast<std::size_t>(u32(b,p+4));
        const auto start = p + 8;
        if (n > b.size() - start) throw std::runtime_error("Truncated WAV chunk: " + path.string());
        if (!b.compare(p,4,"fmt ")) {
            if (have_fmt || n < 16) throw std::runtime_error("Invalid WAV format chunk: " + path.string());
            format=u16(b,start); channels=u16(b,start+2); rate=u32(b,start+4);
            align=u16(b,start+12); bits=u16(b,start+14); have_fmt=true;
        } else if (!b.compare(p,4,"data")) { data=start; bytes=n; }
        const auto step = 8ull + n + (n & 1u);
        if (step > b.size() - p) break;
        p += static_cast<std::size_t>(step);
    }
    if (!have_fmt || !data || !bytes || !rate || (channels != 1 && channels != 2) ||
        (format != 1 && format != 3) || (format == 1 && bits != 8 && bits != 16 && bits != 24 && bits != 32) ||
        (format == 3 && bits != 32) || align != channels * (bits / 8) || bytes % align)
        throw std::runtime_error("Unsupported or empty PCM/float WAV: " + path.string());
    const auto frames = bytes / align;
    Sample result; result.rate = rate; result.mono.reserve(frames);
    const auto one = [&](std::size_t p) -> float {
        if (format == 3) {
            const auto v = std::bit_cast<float>(u32(b,p));
            return std::isfinite(v) ? std::clamp(v,-1.0f,1.0f) : 0.0f;
        }
        if (bits == 8) return (static_cast<unsigned char>(b[p]) - 128) / 128.0f;
        if (bits == 16) return static_cast<std::int16_t>(u16(b,p)) / 32768.0f;
        std::int32_t v{};
        if (bits == 24) {
            v = static_cast<std::int32_t>(static_cast<unsigned char>(b[p])) |
                (static_cast<std::int32_t>(static_cast<unsigned char>(b[p+1])) << 8) |
                (static_cast<std::int32_t>(static_cast<unsigned char>(b[p+2])) << 16);
            if (v & 0x800000) v |= ~0xffffff;
            return v / 8388608.0f;
        }
        return static_cast<std::int32_t>(u32(b,p)) / 2147483648.0f;
    };
    for (std::size_t i=0; i<frames; ++i) {
        const auto p=data+i*align;
        const auto l=one(p);
        result.mono.push_back(channels==1 ? l : (l+one(p+bits/8))*0.5f);
    }
    return result;
}

using Curve=std::map<double,double>;
double interpolate(const Curve& curve,double t,double fallback) {
    if(curve.empty())return fallback;
    const auto next=curve.upper_bound(t);
    if(next==curve.begin())return next->second;
    const auto prev=std::prev(next);
    if(next==curve.end())return prev->second;
    return std::lerp(prev->second,next->second,(t-prev->first)/(next->first-prev->first));
}
struct Event {
    double distance{300.0};
    double gain{1.0};
    double doppler{1.0};
    Curve attenuation,lowpass;
    std::vector<std::filesystem::path> paths;
};
using Bank = std::map<std::string,Event>;
Bank read_bank(const std::filesystem::path& media, const preview_bank_detail::WorkshopSoundEvent* workshop=nullptr) {
    const auto file=workshop?workshop->bank_file:media/"sounds"/"script.ini";
    std::ifstream in(file);
    if (!in) throw std::runtime_error("Cannot read installed sound bank: " + file.string());
    Bank bank; Event* event=nullptr; unsigned variation_count=0; std::string line;
    std::map<std::string,Curve> curves;
    std::string attenuation,lowpass;
    double doppler=1;
    while (std::getline(in,line)) {
        std::istringstream row(trim_comment(std::move(line)));
        std::string key,arg; if (!(row>>key)) continue;
        if (key=="$END")break;
        if (key.starts_with("$"))event=nullptr;
        if (key=="$CURVE_NEW" && (row>>arg))curves[arg].clear();
        if (key=="$CURVE_ADD_POINT") {
            double x,y;
            if(row>>arg>>x>>y&&std::isfinite(x)&&std::isfinite(y))curves[arg][x]=y;
        }
        if (key=="$CURVE_SET_FOR_VOLUME")row>>attenuation;
        if (key=="$CURVE_SET_FOR_LOWPASS")row>>lowpass;
        if (key=="$CURVE_SET_DEFAULT_FOR_VOLUME")attenuation.clear();
        if (key=="$CURVE_SET_DEFAULT_FOR_LOWPASS")lowpass.clear();
        if (key=="$ACTUAL_DOPPLER_SCALER") {
            double value;
            if(row>>value&&std::isfinite(value)&&value>=0)doppler=value;
        }
        if (key=="$EVENT3D") {
            if (!(row>>arg) || arg.empty()) { event=nullptr; continue; }
            if (workshop && arg!=workshop->local_event) continue;
            event=&bank[arg]; *event=Event{}; variation_count=0;
            event->attenuation=curves[attenuation];event->lowpass=curves[lowpass];event->doppler=doppler;
            continue;
        }
        if (!event) continue;
        if (key=="DISTANCE_HEAR") { if (row>>arg) { try { event->distance=std::stod(arg); } catch(...) {} } }
        else if (key=="VOLUME") { if (row>>arg) { try { event->gain=std::stod(arg); } catch(...) {} } }
        else if (key=="VARIATIONS") { if (row>>arg) { try { variation_count=std::stoul(arg); } catch(...) { variation_count=0; } } }
        else if (key=="CAPACITY_PER_VARIATION") { continue; }
        else {
            if (!key.empty() && key[0]=='-') continue;
            if (variation_count && event->paths.size() >= variation_count) continue;
            if (event->paths.size() >= 128) continue;
            std::replace(key.begin(),key.end(),'\\','/');
            const std::filesystem::path relative(key);
            const auto normalized=relative.lexically_normal();
            if (relative.has_root_path() || normalized.empty() || *normalized.begin()=="..") continue;
            event->paths.push_back(workshop ? preview_bank_detail::local_file(workshop->package_root,key) : media / normalized);
        }
    }
    for (auto it=bank.begin();it!=bank.end();) {
        auto& e=it->second;
        if (e.paths.empty() || !std::isfinite(e.distance) || e.distance<=0 || !std::isfinite(e.gain)) it=bank.erase(it);
        else { if (e.paths.size()>128) e.paths.resize(128); ++it; }
    }
    return bank;
}

struct Vec { double x{},y{},z{}; };
Vec operator-(Vec a,Vec b){return {a.x-b.x,a.y-b.y,a.z-b.z};}
Vec operator*(Vec a,double s){return {a.x*s,a.y*s,a.z*s};}
double dot(Vec a,Vec b){return a.x*b.x+a.y*b.y+a.z*b.z;}
double length(Vec a){return std::sqrt(dot(a,a));}
Vec clamp_speed(Vec v){const auto n=length(v); return n>120.0 ? v*(120.0/n) : v;}
}

struct SceneAudio::Impl {
    struct VoiceState {
        std::string event;
        double phase{};
        Vec position{}, velocity{};
        bool have_position{}, ended{};
        float doppler{1.0f};
        double left{},right{},filtered{},step{};
        bool have_gain{};
    };
    std::filesystem::path media;
    int fps{};
    std::ofstream out;
    Bank bank;
    std::map<std::filesystem::path,Sample> samples;
    std::set<std::string> workshop_resolved;
    std::map<std::string,VoiceState> active;
    std::vector<double> left_buffer,right_buffer;
    std::vector<char> pcm_buffer;
    std::uint64_t frame{}, data_bytes{};
    Vec camera{};
    bool have_camera{}, finished{};
    Vec camera_velocity{};
    double limiter_gain{1.};

    Impl(const std::filesystem::path& m,int f):media(m),fps(f) {
        if (fps<1 || fps>240) throw std::invalid_argument("Scene audio frame rate must be from 1 through 240");
        bank=read_bank(media);
    }
    Impl(const std::filesystem::path& m,const std::filesystem::path& output,int f):Impl(m,f) {
        if (!output.parent_path().empty()) std::filesystem::create_directories(output.parent_path());
        out.open(output,std::ios::binary|std::ios::trunc);
        if (!out) throw std::runtime_error("Cannot create scene audio output: "+output.string());
        out.write("RIFF",4); put32(out,36); out.write("WAVEfmt ",8); put32(out,16);
        const std::array<char,4> pcm{1,0,2,0}; out.write(pcm.data(),pcm.size()); put32(out,kRate);
        put32(out,kRate*4); const std::array<char,4> fmt{4,0,16,0}; out.write(fmt.data(),fmt.size());
        out.write("data",4); put32(out,0);
        if (!out) throw std::runtime_error("Cannot write scene WAV header");
    }
    const Sample& event_sample(const std::filesystem::path& path) {
        if(auto found=samples.find(path);found!=samples.end())return found->second;
        return samples.emplace(path,load_wave(path)).first->second;
    }
    void finish() {
        if(finished) return;
        if(!out.is_open()) { finished=true; return; }
        if(data_bytes>std::numeric_limits<std::uint32_t>::max()-36) throw std::runtime_error("Scene WAV exceeds RIFF size limit");
        out.seekp(4); put32(out,static_cast<std::uint32_t>(36+data_bytes)); out.seekp(40); put32(out,static_cast<std::uint32_t>(data_bytes));
        out.flush(); if(!out) throw std::runtime_error("Failed to finalize scene WAV");
        out.close(); finished=true;
    }
};

SceneAudio::SceneAudio(const std::filesystem::path& media,int fps)
    :impl_(std::make_unique<Impl>(media,fps)) {}
SceneAudio::SceneAudio(const std::filesystem::path& media,const std::filesystem::path& output,int fps)
    :impl_(std::make_unique<Impl>(media,output,fps)) {}
SceneAudio::~SceneAudio() { if(impl_ && !impl_->finished) { try { impl_->finish(); } catch(...) {} } }

std::span<const char> SceneAudio::mix(const CameraState& camera,std::span<const FilmVoice> voices) {
    auto& s=*impl_;
    if(s.finished) throw std::logic_error("Cannot mix after scene audio finish");
    if(!std::isfinite(camera.x)||!std::isfinite(camera.y)||!std::isfinite(camera.z)||
       !std::isfinite(camera.yaw)||!std::isfinite(camera.pitch)||!std::isfinite(camera.fov))
        throw std::invalid_argument("Scene audio camera values must be finite");
    const Vec cam{camera.x,camera.y,camera.z};
    if(s.have_camera) s.camera_velocity=clamp_speed((cam-s.camera)*(double(s.fps)));
    else s.camera_velocity={};
    const double right_x=std::cos(camera.yaw), right_z=-std::sin(camera.yaw);
    const std::uint64_t start=(s.frame*kRate)/static_cast<unsigned>(s.fps);
    const std::uint64_t stop=((s.frame+1)*kRate)/static_cast<unsigned>(s.fps);
    const auto count=static_cast<std::size_t>(stop-start);
    auto& left=s.left_buffer;
    auto& right=s.right_buffer;
    left.assign(count,0.0);
    right.assign(count,0.0);
    std::set<std::string> seen;
    bool boosted=false;
    for(const auto& input:voices) {
        if(input.id.empty() || !seen.insert(input.id).second) continue;
        const Vec pos{input.x,input.y,input.z};
        if(!std::isfinite(pos.x)||!std::isfinite(pos.y)||!std::isfinite(pos.z)||
           !std::isfinite(input.pitch)||!std::isfinite(input.volume)) continue;
        auto state_it=s.active.find(input.id);
        if(state_it==s.active.end() || state_it->second.event!=input.event) {
            Impl::VoiceState fresh; fresh.event=input.event; fresh.position=pos; fresh.have_position=true;
            state_it=s.active.insert_or_assign(input.id,std::move(fresh)).first;
        }
        auto& state=state_it->second;
        if(state.have_position) {
            const auto delta=pos-state.position;
            // A large discontinuity is a scene cut or entity replacement.
            state.velocity=length(delta)>150.0 ? Vec{} : clamp_speed(delta*double(s.fps));
        }
        state.position=pos; state.have_position=true;
        if(state.ended) continue;
        auto ev=s.bank.find(input.event);
        if(ev==s.bank.end()&&s.workshop_resolved.insert(input.event).second){
            if(const auto workshop=preview_bank_detail::find_workshop_sound_event(s.media,input.event)){
                auto custom=read_bank(s.media,&*workshop);
                if(auto found=custom.find(workshop->local_event);found!=custom.end())
                    ev=s.bank.emplace(input.event,std::move(found->second)).first;
            }
        }
        if(ev==s.bank.end() || ev->second.paths.empty()) continue;
        const auto& paths=ev->second.paths;
        const auto selection=hash_text(input.id,hash_text(input.event))%paths.size();
        const auto& sample=s.event_sample(paths[selection]);
        const Vec rel=pos-cam; const double distance=length(rel);
        // Panning and Doppler below still use the physical positions.
        const auto focus=audio_zoom_for_source(camera,rel.x,rel.y,rel.z);
        const double heard_distance=distance*focus.distance_scale;
        if(heard_distance>=ev->second.distance) {
            state.left=state.right=state.filtered=0.0; state.have_gain=true;
            if(input.loop) {
                const double step=double(sample.rate)/kRate*std::clamp(double(input.pitch),0.25,4.0)*state.doppler;
                state.phase=std::fmod(state.phase+step*count,double(sample.mono.size()));
            } else {
                state.phase+=double(sample.rate)/kRate*std::clamp(double(input.pitch),0.25,4.0)*state.doppler*count;
                if(state.phase>=sample.mono.size()) state.ended=true;
            }
            continue;
        }
        const double pan=distance>1e-8 ? std::clamp((rel.x*right_x+rel.z*right_z)/distance,-1.0,1.0) : 0.0;
        const double angle=(pan+1.0)*0.7853981633974483;
        const double fraction=heard_distance/ev->second.distance;
        const double atten=std::max(0.,interpolate(ev->second.attenuation,fraction,(1-fraction)*(1-fraction)));
        // Approximate C3D's distance filtering with a single-pole low-pass.
        const double cutoff=std::clamp(interpolate(ev->second.lowpass,fraction,1.),0.,1.);
        const double filter=1.-std::pow(1.-cutoff,2.);
        const double target_gain=std::clamp(double(input.volume),0.0,4.0)*std::max(0.0,ev->second.gain)*atten*focus.gain;
        boosted|=focus.gain>1. && target_gain>0.;
        const double gl=target_gain*std::cos(angle),gr=target_gain*std::sin(angle);
        if(!state.have_gain){state.left=gl;state.right=gr;}
        const Vec to_listener=distance>1e-8 ? rel*(-1.0/distance) : Vec{};
        const double closing=std::clamp(dot(state.velocity-s.camera_velocity,to_listener)*ev->second.doppler,-100.0,100.0);
        const float target=static_cast<float>(std::clamp(kSoundSpeed/(kSoundSpeed-closing),0.75,1.35));
        // A short one-pole ramp avoids frame-to-frame pitch steps as velocity estimates settle.
        state.doppler += (target-state.doppler)*0.22f;
        const double base_pitch=std::clamp(double(input.pitch),0.25,4.0);
        const double step=double(sample.rate)/kRate*base_pitch*state.doppler;
        if(!state.step)state.step=step;
        for(std::size_t i=0;i<count;++i) {
            if(!input.loop && state.phase>=sample.mono.size()) { state.ended=true; break; }
            const auto index=static_cast<std::size_t>(state.phase);
            const auto next=input.loop ? (index+1)%sample.mono.size() : std::min(index+1,sample.mono.size()-1);
            const double frac=state.phase-index;
            const double v=sample.mono[index]*(1.0-frac)+sample.mono[next]*frac;
            const double blend=double(i+1)/count;
            state.filtered+=filter*(v-state.filtered);
            left[i]+=state.filtered*std::lerp(state.left,gl,blend);
            right[i]+=state.filtered*std::lerp(state.right,gr,blend);
            state.phase+=std::lerp(state.step,step,blend);
            if(input.loop && state.phase>=sample.mono.size()) state.phase=std::fmod(state.phase,double(sample.mono.size()));
        }
        state.left=gl;state.right=gr;state.step=step;state.have_gain=true;
    }
    for(auto it=s.active.begin();it!=s.active.end();) { if(!seen.contains(it->first)) it=s.active.erase(it); else ++it; }
    auto& pcm=s.pcm_buffer;
    pcm.resize(count*4);
    const auto encode=[](double v) {
        v=std::clamp(v,-2.0,2.0);
        const double a=std::abs(v);
        if(a>0.85) v=std::copysign(0.85+0.15*std::tanh((a-0.85)/0.15),v);
        return static_cast<std::int16_t>(std::lrint(std::clamp(v,-1.0,1.0)*32767.0));
    };
    for(std::size_t i=0;i<count;++i) {
        // Catch boosted peaks before soft clipping. Both channels share
        // the reduction to preserve pan, then recover over roughly 80 ms.
        if(boosted||s.limiter_gain<1.){
            const double peak=std::max(std::abs(left[i]),std::abs(right[i]));
            s.limiter_gain=std::min(1.,s.limiter_gain+1./(.080*kRate));
            if(peak*s.limiter_gain>.85)s.limiter_gain=.85/peak;
        }
        const auto l=static_cast<std::uint16_t>(encode(left[i]*s.limiter_gain));
        const auto r=static_cast<std::uint16_t>(encode(right[i]*s.limiter_gain));
        pcm[i*4]=static_cast<char>(l); pcm[i*4+1]=static_cast<char>(l>>8);
        pcm[i*4+2]=static_cast<char>(r); pcm[i*4+3]=static_cast<char>(r>>8);
    }
    ++s.frame; s.camera=cam; s.have_camera=true;
    return pcm;
}
void SceneAudio::append(const CameraState& camera,std::span<const FilmVoice> voices) {
    auto& s=*impl_;
    if(s.finished) throw std::logic_error("Cannot append after scene audio finish");
    if(!s.out.is_open()) throw std::logic_error("Scene audio append requires a WAV output");
    const auto pcm=mix(camera,voices);
    if((s.data_bytes+pcm.size())>kMaxDataBytes || (s.data_bytes+pcm.size())>std::numeric_limits<std::uint32_t>::max()-36)
        throw std::runtime_error("Scene audio output exceeds the supported WAV size limit");
    s.out.write(pcm.data(),static_cast<std::streamsize>(pcm.size()));
    if(!s.out) throw std::runtime_error("Failed while writing scene audio samples");
    s.data_bytes+=pcm.size();
}
void SceneAudio::finish() { impl_->finish(); }

}
