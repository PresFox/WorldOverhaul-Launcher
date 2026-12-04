#pragma once

// Launcher-owned mesh metadata; native node services belong to the game runtime.
#include "builder/network/managed_segment_tail.h"
#include <string>

namespace wo_infrastructure::rendering::c3d_nodes {

struct MeshPart {
    int index{};
    std::string name;
    builder::segment_ownership::ManagedFloat3 minimum, maximum;
};

}  // namespace wo_infrastructure::rendering::c3d_nodes
