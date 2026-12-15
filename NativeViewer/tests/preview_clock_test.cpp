#include "preview_clock.h"
#include <cassert>
#include <limits>
using namespace std::chrono_literals;
int main(){
    native_viewer::PreviewClock clock;
    const native_viewer::PreviewClock::Point start{};
    assert(!clock.sample().controlled);
    clock.configure(60);
    clock.play(false,start);
    assert(clock.sample(start).frame==0);
    for(int i=1;i<=600;++i)assert(clock.sample(start+1h).frame==i);
    clock.pause();
    assert(clock.sample().elapsed()==0 && clock.state().seconds()==10.);
    clock.seek(60);
    auto t=clock.sample();
    assert(t.restart && t.seconds()==1.);
    clock.step(3);
    assert(clock.sample().delta==3);
    assert(clock.sample().delta==0);
    clock.play(true,start);
    assert(clock.sample(start+500ms).frame==93);
    clock.step(-33);
    assert(clock.sample().frame==60);
    auto rejects=[](auto operation){try{operation();}catch(const std::invalid_argument&){return true;}return false;};
    assert(rejects([&]{clock.step(std::numeric_limits<std::int64_t>::max());}));
    assert(rejects([&]{clock.configure(0);}));
    assert(rejects([&]{clock.configure(241);}));
    assert(rejects([&]{clock.seek(-1);}));
    assert(clock.state().frame==60 && clock.state().fps==60);
    clock.reset();
    assert(!clock.sample().controlled);
}
