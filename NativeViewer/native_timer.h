#pragma once
#include "engine_host.h"
#include <cmath>

namespace native_viewer {
// The timer is owned by this viewer. Power(1,false,false) returns 30 times
// elapsed seconds. Only use exported C3D methods, including for single steps.
inline void set_native_interval(EngineHost& host, void* timer, double seconds) {
    using Method=void(*)(void*);
    if(seconds<=0) {
        host.resolve<Method>("?PauseTimer@C3D_TIMER@@QEAAXXZ")(timer);
        return;
    }
    host.resolve<Method>("?ResumeTimer@C3D_TIMER@@QEAAXXZ")(timer);
    auto current=host.resolve<float(*)(void*)>("?GetFloatFPS@C3D_TIMER@@QEAAMXZ")(timer);
    if(!std::isfinite(current)||current<=0)
        throw std::runtime_error("C3D timer has no usable frame rate");
    host.resolve<void(*)(void*,float)>("?MultiplyFPS@C3D_TIMER@@QEAAXM@Z")(timer,static_cast<float>(1./(seconds*current)));
}
}
