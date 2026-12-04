#include "time_of_day.h"
#include <iostream>
#include <limits>
#include <stdexcept>
#include <string>

namespace {
void require(bool value,const char* label){if(!value)throw std::runtime_error(label);}
bool close(float a,float b){return std::abs(a-b)<.00001f;}
template<class Fn> void rejects(Fn fn,const char* label){try{fn();}catch(const std::invalid_argument&){return;}throw std::runtime_error(label);}
}
int main(){try{
    using namespace native_viewer;
    require(normalize_time_of_day(24)==0,"24 wraps to midnight");
    require(normalize_time_of_day(12)==12,"noon unchanged");
    for(float h:{-1.f,24.01f,std::numeric_limits<float>::infinity(),std::numeric_limits<float>::quiet_NaN()})
        rejects([&]{normalize_time_of_day(h);},"invalid hour rejected");
    for(const auto [value,expected]:{std::pair{"00:00",0.f},{"24:00",0.f},{"06:30",6.5f},{"12:00",12.f},{"18:45",18.75f},{"18.5",18.5f},{"24",0.f}})
        require(close(parse_time_of_day(value),expected),"clock parse");
    for(const auto* value:{"","6:00","24:01","23:60","25:00","12:3","00:00:00","-1","24.0000001","nan","inf","12junk"," 12","12 ","0x12"})
        rejects([&]{parse_time_of_day(value);},"invalid clock text rejected");
    require(close(time_daylight(12),0),"noon day endpoint");
    require(close(time_daylight(0),1),"midnight night endpoint");
    require(close(time_daylight(6),.5f)&&close(time_daylight(18),.5f),"dawn and dusk sunset preset");
    require(close(daylight_time(0),12)&&close(daylight_time(.5f),18)&&close(daylight_time(1),0),"legacy daylight mapping");
    for(int i=0;i<=100;++i){const float v=i/100.f;require(close(time_daylight(daylight_time(v)),v),"legacy daylight roundtrip");}
    for(float value:{-.01f,1.01f,std::numeric_limits<float>::infinity(),std::numeric_limits<float>::quiet_NaN()})
        rejects([&]{daylight_time(value);},"legacy invalid input rejected");
    for(float date:{-.01f,13.01f,std::numeric_limits<float>::infinity(),std::numeric_limits<float>::quiet_NaN()}) {
        rejects([&]{native_cycle_hour(date);},"invalid native cycle date rejected");
        rejects([&]{native_cycle_lighting(date);},"invalid direct native date rejected");
    }
    require(close(native_cycle_hour(0),native_cycle_hour(13)),"cycle date 13 wraps to 0");
    require(native_cycle_lighting(13).cycle_date==0,"direct sampling wraps the final date");
    for(int minute=0;minute<=1440;++minute){
        const float h=minute/60.f;
        const auto state=native_clock_lighting(h);
        require(state.cycle_date>=0 && state.cycle_date<13,"wrapped native visual date");
        require(close(native_cycle_hour(state.cycle_date),normalize_time_of_day(h)),"clock to native date round trip");
        const auto direction=state.direction;
        require(close(direction.x*direction.x+direction.y*direction.y+direction.z*direction.z,1),"unit directional light");
        require(direction.y>=.13249f && direction.y<=.70711f && close(direction.z,.70710678f),
                "native folded sun and moon arcs stay above horizon");
        const auto light=time_daylight(h);require(light>=0&&light<=1,"bounded daylight blend");
    }
    using P=ClockPreset;
    using G=GamePhase;
    struct NamedSample { G phase; std::string_view name; float date; P preset; float darkness; SceneVector direction; };
    // Actual C3D vectors recorded with the game's four named captures.
    for(const auto& sample:std::array{
            NamedSample{G::Day,"day",1.75f,P::Day,0,{-3.0908619663705394e-8f,.7071067690849304f,.7071067690849304f}},
            NamedSample{G::Dusk,"dusk",6.5f,P::Sunset,0,{-.680885374546051f,.1907750368118286f,.7071067690849304f}},
            NamedSample{G::Night,"night",8.25f,P::Night,1,{-3.0908619663705394e-8f,.7071067690849304f,.7071067690849304f}},
            NamedSample{G::Dawn,"dawn",9.5f,P::Sunset,0,{.6945819854736328f,.1324985921382904f,.7071067690849304f}}}) {
        require(parse_game_phase(sample.name)==sample.phase&&game_phase_name(sample.phase)==sample.name,
                "canonical game phase name");
        const auto state=game_phase_lighting(sample.phase);
        require(game_phase_date(sample.phase)==sample.date&&state.cycle_date==sample.date,
                "named phase retains the exact native date");
        require(state.source==sample.preset&&state.destination==sample.preset&&
                state.factor==0&&state.darkness==sample.darkness,"named phase preset and lamp activity");
        require(std::abs(state.direction.x-sample.direction.x)<1e-6f&&
                std::abs(state.direction.y-sample.direction.y)<1e-6f&&
                std::abs(state.direction.z-sample.direction.z)<1e-6f,"recorded C3D direction for named phase");
        const auto orbit=native_cycle_lighting(sample.date).direction;
        require(state.direction.x==orbit.x&&state.direction.y==orbit.y&&state.direction.z==orbit.z,
                "named phase and native clock seek use the same moving light");
    }
    for(const auto* name:{"","sunset","DAY"," dawn","midnight"})
        rejects([&]{parse_game_phase(name);},"invalid named phase rejected");
    const float after_dusk_start=std::nextafter(6.f,7.f);
    const auto edge=native_cycle_lighting(after_dusk_start);
    require(edge.cycle_date==after_dusk_start&&edge.source==P::Day&&edge.destination==P::Sunset&&
            edge.factor==(after_dusk_start-6.f)*4.f,"direct native sampling preserves sub-clock transition precision");
    struct Sample { float hour,date; P preset; float darkness,x,y; };
    for(const auto& sample:std::array{
            Sample{0,8.25f,P::Night,1,0,.70710678f},
            Sample{6,9.25f,P::Sunset,0,.69458198f,.13249860f},
            Sample{6.5f,9.708333f,P::Sunset,0,.69390967f,.13597562f},
            Sample{12,1.75f,P::Day,0,0,.70710678f},
            Sample{18,6.25f,P::Sunset,0,-.66627909f,.23679564f},
            Sample{24,8.25f,P::Night,1,0,.70710678f}}) {
        const auto state=native_clock_lighting(sample.hour);
        require(close(state.cycle_date,sample.date)&&state.source==sample.preset&&
                state.destination==sample.preset&&state.factor==0,"pure weather landmarks");
        require(close(state.darkness,sample.darkness)&&close(state.direction.x,sample.x)&&
                close(state.direction.y,sample.y),"native direction and activity at landmark");
    }
    struct Transition { float day; P from,to; float middle_darkness; };
    for(const auto& change:std::array{
            Transition{6,P::Day,P::Sunset,0},Transition{7,P::Sunset,P::Night,.5f},
            Transition{9,P::Night,P::Sunset,.5f},Transition{10,P::Sunset,P::Day,0}}) {
        const auto start=native_cycle_lighting(change.day);
        const auto middle=native_cycle_lighting(change.day+.125f);
        const auto end=native_cycle_lighting(change.day+.25f);
        require(start.source==change.from&&start.destination==change.from&&close(start.factor,0),"transition start");
        require(middle.source==change.from&&middle.destination==change.to&&close(middle.factor,.5f)&&
                close(middle.darkness,change.middle_darkness),"ordered 7.5-second midpoint");
        require(end.source==change.to&&end.destination==change.to&&close(end.factor,0),"transition end at 15 seconds");
    }
    std::cout<<"Native clock landmarks, weather transitions, sun/moon directions and legacy controls passed\n";
    return 0;
}catch(const std::exception& error){std::cerr<<error.what()<<'\n';return 1;}}
