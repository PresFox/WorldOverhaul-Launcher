#pragma once

#include "flow.h"
#include "../flow_simulation.h"

namespace world_overhaul::water {

// Returns the number of wet cells outside the fixed sea.
std::size_t DrawPicture(const Flow& flow, std::vector<native_viewer::FlowPixel>& pixels);

} // namespace world_overhaul::water
