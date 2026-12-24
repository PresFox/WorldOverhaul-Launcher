#pragma once
#include "vehicle_motion_script.h"

namespace native_viewer {
struct PreviewParticleLibrary {
    std::string systems{"particleeffect/particlesystems.ini"};
    std::string effects{"particleeffect/particleeffects.ini"};
    bool custom{};
};

// Paths use C3D's media_soviet prefix. Scratch belongs to the viewer process.
PreviewParticleLibrary compose_preview_particles(const std::filesystem::path& scratch,
    const std::vector<VehicleParticleFolder>& folders, std::vector<std::string>& warnings);
}
