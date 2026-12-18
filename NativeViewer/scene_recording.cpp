#include "scene_recording.h"
#include "terrain_scene.h"
#include "../InjectorUpdater/src/json.h"
#include <windows.h>
#include <thread>

namespace native_viewer {
SceneRecording::SceneRecording(TerrainScene& scene, const std::filesystem::path& media,
                               const std::filesystem::path& output, unsigned width, unsigned height)
    : scene_(scene), width_(width), readback_(width,height,scene.frame_device_resource()),
      pixels_(std::size_t(width)*height), audio_(media,PreviewClock::recording_fps),
      sink_(output,width,height), next_tick_(PreviewClock::Clock::now()) {
    scene_.playback().begin_recording();
    timer_=CreateWaitableTimerExW(nullptr,nullptr,CREATE_WAITABLE_TIMER_HIGH_RESOLUTION,
                                 TIMER_MODIFY_STATE|SYNCHRONIZE);
}

SceneRecording::~SceneRecording() {
    if(timer_)CloseHandle(timer_);
    scene_.playback().end_recording();
}

void SceneRecording::capture() {
    readback_.map().copy_bgra(pixels_.data(),width_);
    sink_.append(pixels_,scene_.mix_scene_audio(audio_));
}

void SceneRecording::wait_for_tick() {
    using namespace std::chrono;
    constexpr auto interval=nanoseconds(1'000'000'000 / PreviewClock::recording_fps);
    next_tick_+=interval;
    const auto now=PreviewClock::Clock::now();
    // Drop wall-clock debt when an encode stalls. Never skip a scene tick
    // or render a burst of catch-up frames.
    if(now>=next_tick_){next_tick_=now;return;}
    LARGE_INTEGER delay{};
    delay.QuadPart=-std::max<LONGLONG>(1,duration_cast<nanoseconds>(next_tick_-now).count()/100);
    if(timer_&&SetWaitableTimer(timer_,&delay,0,nullptr,nullptr,FALSE))
        WaitForSingleObject(timer_,100);
    else
        std::this_thread::sleep_until(next_tick_);
}

void SceneRecording::finish() { sink_.finish(); }

void RecordingSession::start(TerrainScene& scene,const std::filesystem::path& media,
                             const std::filesystem::path& output,unsigned width,unsigned height,
                             std::int64_t limit) {
    if(active())throw std::invalid_argument("Stop the current recording first");
    if(limit<0)throw std::invalid_argument("Recording frame count must be positive");
    auto next=std::make_unique<SceneRecording>(scene,media,output,width,height);
    path_=output;
    limit_=limit;
    frames_=0;
    error_.clear();
    take_=std::move(next);
}

void RecordingSession::stop() {
    if(!active())throw std::invalid_argument("No recording is running");
    auto take=std::move(take_);
    try { take->finish(); }
    catch(const std::exception& e){error_=e.what();throw;}
}

void RecordingSession::capture() {
    try { take_->capture();++frames_; }
    catch(const std::exception& e){take_.reset();error_=e.what();throw;}
}

updater::Json RecordingSession::status() const {
    using updater::Json;
    auto result=Json::Object();
    const auto path=path_.u8string();
    result.set("file",Json::String(std::string(path.begin(),path.end())));
    result.set("active",Json::Bool(active()));
    result.set("error",Json::String(error_));
    result.set("fps",Json::Integer(PreviewClock::recording_fps));
    result.set("frames",Json::Integer(frames_));
    result.set("samples",Json::Integer(frames_*48000/PreviewClock::recording_fps));
    return result;
}
}
