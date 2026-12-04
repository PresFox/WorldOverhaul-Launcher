#pragma once
#include "fog_policy.h"
#include "../InjectorUpdater/src/json.h"

namespace native_viewer {
class EngineHost;
updater::Json capture_light(const EngineHost& host, void* lighting, bool is_weather,
                            const PreviewFogParameters& rendered_fog);
updater::Json capture_weather_fade(const EngineHost& host);
}
