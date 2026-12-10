#pragma once
#include <algorithm>
#include <cstdint>

namespace native_viewer {
// A black plate stores coverage * colour. On white, the uncovered fraction adds
// the same brightness to each channel. Taking the median suppresses roundoff.
inline std::uint32_t light_plan_pixel(std::uint32_t black, std::uint32_t white) {
    const auto component=[](std::uint32_t value,unsigned shift){return int((value>>shift)&255);};
    int transmission[3];
    for(unsigned i=0;i<3;++i)
        transmission[i]=std::clamp(component(white,8*i)-component(black,8*i),0,255);
    std::sort(transmission,transmission+3);
    const int alpha=255-transmission[1];
    if(alpha==0)return 0;
    std::uint32_t pixel=std::uint32_t(alpha)<<24;
    for(unsigned i=0;i<3;++i)
        pixel|=std::uint32_t(std::min(255,(component(black,8*i)*255+alpha/2)/alpha))<<(8*i);
    return pixel;
}
}
