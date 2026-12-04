#pragma once
#include "../InjectorUpdater/src/json.h"
#include <string>

namespace native_viewer {
class EngineHost;
class EnhancedVisuals;

updater::Json capture_weather(const EngineHost& host, void* active_lighting,
                              const EnhancedVisuals& visuals, const std::string& loaded_source,
                              const std::string& loaded_destination, float fade);
}
