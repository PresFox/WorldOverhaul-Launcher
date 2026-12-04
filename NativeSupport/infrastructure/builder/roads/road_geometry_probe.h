#pragma once

#include "registry/infrastructure_registry.h"

#include <cstddef>
#include <cstdint>
#include <string>
#include <vector>

namespace wo_infrastructure::builder::geometry_probe {

enum class RoadProbeLayerKind : std::uint8_t {
    Foundation,
    LaneSurface,
    LaneOverlay,
    LaneOverheadWire,
    RoadLine,
};

struct RoadProbeVertex {
    float x{};
    float y{};
    float z{};
    float u{};
    float v{};
    float tangentX{};
    float tangentZ{};
};

struct RoadProbeBounds {
    float minimumX{};
    float minimumY{};
    float minimumZ{};
    float maximumX{};
    float maximumY{};
    float maximumZ{};
};

struct RoadProbeLayer {
    RoadProbeLayerKind kind{RoadProbeLayerKind::LaneSurface};
    std::uint32_t sourceIndex{};
    void* material{};
    void* blueprintMaterial{};
    float centerOffsetMeters{};
    float widthMeters{};
    float verticalOffsetMeters{};
    float longitudinalRepeatMeters{1.0f};
    // Applied only at upload: CPU U remains a distance coordinate for cuts.
    float longitudinalTexturePhase{};
    // Road-line pattern metadata survives CPU geometry generation so an
    // endpoint-owned junction can continue the registry line without turning
    // a dashed marking into a solid ribbon.
    bool dashed{};
    float stripeLengthMeters{};
    float gapLengthMeters{};
    std::vector<RoadProbeVertex> vertices;
    std::vector<std::uint32_t> indices;
    RoadProbeBounds bounds;
};

struct RoadProbeSample {
    float x{};
    float y{};
    float z{};
    float normalX{};
    float normalZ{};
};

// Repair unreliable native side directions at concatenation seams in the
// managed copy. Positions and sample indices are preserved exactly.
[[nodiscard]] bool RepairRoadSampleFrames(std::vector<RoadProbeSample>& samples) noexcept;

// Cumulative 3D distance at each point, including physical approach origins.
// Invalid input leaves the caller's output unchanged.
[[nodiscard]] bool MeasureRoadSampleDistances(
    const std::vector<RoadProbeSample>& samples,
    std::vector<float>& distances) noexcept;

struct RoadGeometryProbeBatch {
    void* segment{};
    wo_infrastructure::registry::InfrastructureIdentity identity{};
    std::wstring internalName;
    std::size_t sampleCount{};
    float declaredWidthMeters{};
    float generatedMinimumOffsetMeters{};
    float generatedMaximumOffsetMeters{};
    std::size_t expectedFoundationLayers{};
    std::size_t expectedBlueprintMaterialLayers{};
    std::size_t expectedLaneSurfaceLayers{};
    std::size_t expectedOverlayLayers{};
    std::size_t expectedLineLayers{};
    std::vector<RoadProbeSample> samples;
    // Aligned with samples. UINT32_MAX marks synthesized endpoint samples
    // which have no entry in the native segment's 0x18-byte sample vector.
    std::vector<std::uint32_t> nativeSampleIndices;
    std::vector<RoadProbeLayer> layers;
};

[[nodiscard]] bool BuildRoadGeometryProbeBatch(
    const wo_infrastructure::registry::InfrastructureDefinition& definition,
    const std::vector<RoadProbeSample>& samples,
    RoadGeometryProbeBatch& output) noexcept;

[[nodiscard]] bool ValidateRoadGeometryProbeBatch(
    const RoadGeometryProbeBatch& batch) noexcept;

// Retain alignment at a shared point when a ribbon is rebuilt or split.
// Unrelated/reversed ribbons leave the destination's deterministic phase intact.
[[nodiscard]] bool InheritRoadSurfaceTexturePhase(
    RoadProbeLayer& destination, const RoadProbeLayer& source) noexcept;

}  // namespace wo_infrastructure::builder::geometry_probe
