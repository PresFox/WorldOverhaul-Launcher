#include "fog_policy.h"
#include <iostream>
#include <limits>
#include <stdexcept>

namespace {
void require(bool value,const char* message){if(!value)throw std::runtime_error(message);}
template<class F>void rejects(F run){try{run();}catch(const std::invalid_argument&){return;}throw std::runtime_error("Invalid fog value accepted");}
float amount(float depth,const native_viewer::PreviewFogParameters& p){return 1.f-std::exp(-std::pow(depth*p.density,p.power));}
}
int main(){try{
    using namespace native_viewer;
    PreviewFogState state;
    require(!preview_fog_parameters(state,0,40,-100,0,-.2f).enabled,"Other viewers opt out by default");
    state.enabled=true;
    const auto low=preview_fog_parameters(state,0,11,-120,0,0);
    require(low.enabled&&low.clear_depth>=230,"Whole road remains in protected low-angle area");
    require(amount(low.clear_depth,low)<.0151f,"Road boundary keeps its material response");
    require(amount(low.clear_depth*2.5f,low)>.97f,"Distant terrain fades strongly");
    require(amount(low.clear_depth*.5f,low)<.0003f,"Nearby models are clear");
    const auto side=preview_fog_parameters(state,-50,11,0,1.570796327f,0);
    require(side.clear_depth<low.clear_depth&&side.density>low.density,"Side view uses width instead of distant road end");
    const auto zoomed_out=preview_fog_parameters(state,0,90,-250,0,-.4f);
    require(zoomed_out.clear_depth>low.clear_depth&&zoomed_out.density<low.density,"Zoom out extends protected area");
    state.width=90;
    const auto wide=preview_fog_parameters(state,-50,11,0,1.570796327f,0);
    require(wide.clear_depth>side.clear_depth&&wide.density<side.density,"Widening the road moves fog away");
    require(!preview_fog_parameters(state,0,100,0,0,-1.570796327f).enabled,"Top view avoids uniform ground haze");
    state.center_x=200;state.center_z=-60;
    const auto shifted=preview_fog_parameters(state,150,11,-60,1.570796327f,0);
    require(std::abs(shifted.clear_depth-wide.clear_depth)<.001f,"Reusable translated area is equivalent");
    for(float invalid:{0.f,-1.f,10001.f,std::numeric_limits<float>::infinity(),std::numeric_limits<float>::quiet_NaN()}){
        auto bad=state;bad.width=invalid;rejects([&]{validate_preview_fog(bad);});
    }
    rejects([&]{preview_fog_parameters(state,0,0,0,0,std::numeric_limits<float>::quiet_NaN());});
    std::cout<<"Preview fog policy passed: opt-in, clear road, horizon fade, orbit/zoom/width, top view and invalid state\n";
    return 0;
}catch(const std::exception& e){std::cerr<<e.what()<<'\n';return 1;}}
