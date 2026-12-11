#pragma once

#include "rail_preview_descriptors.h"
#include "registry/offline_content.h"

namespace native_viewer {

inline void append_preview_rail_signal(RoadPreviewData& result, const RailDescriptors& descriptors,
    const reg::CatalogueRailSignal& signal, const char* id, std::wstring_view aspect,
    float x, float y, float z, float yaw = 0.f) {
    if (!signal.model) return;
    constexpr float radians_per_degree = 3.14159265358979323846f / 180.f;
    const float angle = yaw * radians_per_degree;
    const float sine = std::sin(angle), cosine = std::cos(angle);
    result.accessories.push_back(descriptors.model(signal.model, id, x, y, z, yaw));
    for (const auto& lens : signal.lights) {
        if (lens.light != aspect || !lens.emissive || signal.glow <= 0.f) continue;
        RoadPreviewLight light;
        light.x = x + cosine * lens.offset.x + sine * lens.offset.z + lens.worldOffsetMeters.x;
        light.y = y + lens.offset.y + lens.worldOffsetMeters.y;
        light.z = z - sine * lens.offset.x + cosine * lens.offset.z + lens.worldOffsetMeters.z;
        light.signal_texture = descriptors.asset(lens.emissive).absolutePath;
        light.signal_size = signal.glow;
        const float lens_angle = angle + lens.yawRadians;
        light.signal_forward = {std::sin(lens_angle), 0.f, std::cos(lens_angle)};
        light.ground_patch = false;
        result.lights.push_back(std::move(light));
    }
}

inline void append_rail_class_equipment(RoadPreviewData& result, const RailDescriptors& descriptors,
    const reg::RailClassDefinition& profile, const reg::CatalogueAssetRegistry& catalogue,
    std::wstring_view tram_pole_id, float track_height, bool use_default_signals) {
    const auto* signals = catalogue.RailSignals();
    if (signals && (use_default_signals || !profile.signalModel.empty())) {
        const float lateral = profile.signalPostLateralMeters.value_or(2.f);
        const float separation = std::min(result.length * .22f, 4.f);
        // Both sample heads face the same approach, at separate stations.
        if (signals->railSignal)
            append_preview_rail_signal(result, descriptors, *signals->railSignal,
                "rail_signal_regular", L"green", lateral, track_height, separation);
        if (signals->chainSignal)
            append_preview_rail_signal(result, descriptors, *signals->chainSignal,
                "rail_signal_chain", L"blue", lateral, track_height, -separation);
    }

    if (tram_pole_id.empty()) return;
    const auto* record = catalogue.Find(L"tram_poles", tram_pole_id);
    const auto* appearance = record ? record->ResolveAppearance() : nullptr;
    if (!appearance || !appearance->pole || !appearance->pole->model)
        throw std::runtime_error("Tram pole unavailable: " + reg::OfflineUtf8(std::wstring(tram_pole_id)));

    // Tram poles are road-tram equipment. Display the selected native pole on
    // the ground alongside this sample, away from the track's own catenary.
    const float lateral = -(result.width * .5f + 2.5f);
    result.accessories.push_back(descriptors.model(appearance->pole->model, "rail_tram_pole", lateral, 0.f, 0.f));
}

} // namespace native_viewer
