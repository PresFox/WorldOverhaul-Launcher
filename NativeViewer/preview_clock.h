#pragma once
#include <algorithm>
#include <chrono>
#include <cstdint>
#include <stdexcept>

namespace native_viewer {
// Independent of the hour of day. A frame index avoids floating point drift.
struct PreviewTime {
    bool controlled{}, playing{}, realtime{};
    std::int64_t frame{}, delta{};
    int fps{30};
    bool restart{};
    double seconds() const { return double(frame)/fps; }
    double elapsed() const { return double(delta)/fps; }
};

class PreviewClock {
public:
    using Clock=std::chrono::steady_clock;
    using Point=Clock::time_point;
    const PreviewTime& state() const { return time_; }
    void reset() { *this=PreviewClock{}; }
    void configure(std::int64_t fps, std::int64_t frame=0) {
        if(fps<1 || fps>240)throw std::invalid_argument("Playback fps must be 1..240");
        validate(frame);
        time_={true,false,false,frame,0,static_cast<int>(fps),true};
        first_=true;
    }
    void play(bool realtime,Point now=Clock::now()) {
        if(!time_.controlled)configure(time_.fps);
        time_.playing=true;
        time_.realtime=realtime;
        origin_=now;
        origin_frame_=time_.frame;
        first_=true;
    }
    void pause() {
        if(!time_.controlled)configure(time_.fps);
        time_.playing=false;
    }
    void seek(std::int64_t frame) {
        validate(frame);
        pause();
        time_.restart|=frame<time_.frame;
        time_.frame=frame;
    }
    void step(std::int64_t count=1) {
        if(count < -time_.frame || count > limit-time_.frame)
            throw std::invalid_argument("Playback step outside timeline");
        seek(time_.frame+count);
    }
    PreviewTime sample(Point now=Clock::now()) {
        if(!time_.controlled)return {};
        if(time_.playing){
            if(time_.realtime){
                const double frames=std::chrono::duration<double>(now-origin_).count()*time_.fps;
                time_.frame=origin_frame_+static_cast<std::int64_t>(std::clamp(frames,0.,double(limit-origin_frame_)));
            }else if(!first_ && time_.frame<limit)++time_.frame;
            if(time_.frame==limit)time_.playing=false;
        }
        first_=false;
        time_.delta=time_.frame-(time_.restart?0:drawn_);
        drawn_=time_.frame;
        const auto result=time_;
        time_.restart=false;
        return result;
    }
private:
    static constexpr std::int64_t limit=2147483647;
    static void validate(std::int64_t frame) {
        if(frame<0 || frame>limit)throw std::invalid_argument("Playback frame must be 0..2147483647");
    }
    PreviewTime time_;
    Point origin_{};
    std::int64_t origin_frame_{},drawn_{};
    bool first_{true};
};
}
