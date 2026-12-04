#pragma once
#include "road_preview.h"
#include "registry/infrastructure_registry.h"

namespace native_viewer {
// Descriptor handles live only during CPU preparation; output owns filenames.
class RailPreviewAssetLookup {
public:
    virtual ~RailPreviewAssetLookup() = default;
    virtual const wo_infrastructure::registry::LoadedAsset& asset(void* handle) const = 0;
    virtual std::array<std::filesystem::path,3> seasonal_paths(void*) const { return {}; }
    RoadPreviewAccessory model(void* handle, std::string id,
        float x, float y, float z, float yaw = 0) const;
};
}
