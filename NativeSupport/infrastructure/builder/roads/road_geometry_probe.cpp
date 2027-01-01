#include "builder/roads/road_geometry_probe.h"

#include "builder/core/builder_constants.h"

#include <algorithm>
#include <cmath>
#include <cwctype>
#include <limits>
#include <type_traits>
#include <variant>

namespace wo_infrastructure::builder::geometry_probe {
bool RepairRoadSampleFrames(std::vector<RoadProbeSample>& samples) noexcept {
    try {
        if (samples.size() < 2) return false;
        std::vector<double> stations(samples.size());
        std::vector<double> steps;
        for (std::size_t i=0;i<samples.size();++i) {
            const auto& p=samples[i];
            if (!std::isfinite(p.x) || !std::isfinite(p.y) || !std::isfinite(p.z)) return false;
            if (!i) continue;
            const double length=std::hypot(static_cast<double>(p.x)-samples[i-1].x,
                static_cast<double>(p.z)-samples[i-1].z);
            stations[i]=stations[i-1]+length;
            if (length>=0.01) steps.push_back(length);
        }
        if (steps.empty()) return false;
        const auto median=steps.begin()+steps.size()/2;
        std::nth_element(steps.begin(),median,steps.end());
        const double span=std::clamp(*median*0.25,0.01,1.0);
        std::vector<std::pair<double,double>> normals(samples.size());
        double orientation{};
        for (std::size_t i=0;i<samples.size();++i) {
            // Skip sub-millimetre seam steps as sole tangent references.
            // Path-distance searches remain bounded O(log N).
            const auto before=std::upper_bound(stations.begin(),stations.begin()+i,
                stations[i]-span);
            const auto after=std::lower_bound(stations.begin()+i+1,stations.end(),
                stations[i]+span);
            const auto a=before==stations.begin()?0:static_cast<std::size_t>(before-stations.begin()-1);
            const auto b=after==stations.end()?samples.size()-1:static_cast<std::size_t>(after-stations.begin());
            const double x=static_cast<double>(samples[b].x)-samples[a].x;
            const double z=static_cast<double>(samples[b].z)-samples[a].z;
            const double length=std::hypot(x,z);
            if (length<0.00001) return false;
            normals[i]={-z/length,x/length};
            const auto& p=samples[i];
            const double nativeLength=std::hypot(p.normalX,p.normalZ);
            if (std::isfinite(nativeLength) && nativeLength>0.00001)
                orientation+=(p.normalX*normals[i].first+p.normalZ*normals[i].second)/nativeLength;
        }
        // Preserve the road's established lateral convention, including reversed
        // roads; never choose the sign independently at each seam.
        const double sign=orientation<0?-1:1;
        auto repaired=samples;
        for (std::size_t i=0;i<samples.size();++i) {
            const auto [x,z]=normals[i];
            const auto& p=samples[i];
            const double length=std::hypot(p.normalX,p.normalZ);
            const double alignment=sign*(p.normalX*x+p.normalZ*z)/length;
            if (!std::isfinite(alignment) || alignment<0.7071067811865476) {
                repaired[i].normalX=static_cast<float>(sign*x);
                repaired[i].normalZ=static_cast<float>(sign*z);
            }
        }
        samples=std::move(repaired);
        return true;
    } catch (...) { return false; }
}

bool MeasureRoadSampleDistances(const std::vector<RoadProbeSample>& samples,
    std::vector<float>& distances) noexcept {
    if (samples.size() < 2) return false;
    try {
        std::vector<float> measured(samples.size(), 0.0f);
        double length = 0.0;
        for (std::size_t i = 0; i < samples.size(); ++i) {
            const auto& point = samples[i];
            if (!std::isfinite(point.x) || !std::isfinite(point.y) ||
                !std::isfinite(point.z)) return false;
            if (i) {
                const auto& previous = samples[i - 1];
                const double dx = static_cast<double>(point.x) - previous.x;
                const double dy = static_cast<double>(point.y) - previous.y;
                const double dz = static_cast<double>(point.z) - previous.z;
                length += std::sqrt(dx * dx + dy * dy + dz * dz);
                if (!std::isfinite(length) || length > std::numeric_limits<float>::max())
                    return false;
                measured[i] = static_cast<float>(length);
            }
        }
        distances = std::move(measured);
        return true;
    } catch (...) {
        return false;
    }
}

namespace {

constexpr float MinimumWidth = 0.001f;
constexpr float MinimumSegmentLength = 0.0001f;

template <typename Material>
void* NormalMaterial(const Material& material) noexcept {
    if constexpr (std::is_pointer_v<Material>) {
        return material;
    } else if constexpr (requires { material.normal; }) {
        return material.normal;
    } else if constexpr (requires { material.finished; }) {
        return material.finished;
    } else {
        return nullptr;
    }
}

template <typename Material>
void* BlueprintMaterial(const Material& material) noexcept {
    if constexpr (std::is_pointer_v<Material>) {
        return nullptr;
    } else if constexpr (requires { material.blueprint; }) {
        return material.blueprint;
    } else {
        return nullptr;
    }
}

template <typename Surfaces>
void* FoundationBlueprint(const Surfaces& surfaces) noexcept {
    if constexpr (requires { surfaces.foundationBlueprint; }) {
        return surfaces.foundationBlueprint;
    } else {
        const auto paired = BlueprintMaterial(surfaces.foundation);
        if (paired) return paired;
        if constexpr (requires { surfaces.blueprint; }) {
            return NormalMaterial(surfaces.blueprint);
        } else {
            return nullptr;
        }
    }
}

template <typename Lane>
void* LaneBlueprint(const Lane& lane) noexcept {
    if constexpr (requires { lane.surfaceBlueprint; }) {
        return lane.surfaceBlueprint;
    } else {
        return BlueprintMaterial(lane.surface);
    }
}

template <typename Overlay>
void* OverlayBlueprint(const Overlay& overlay) noexcept {
    if constexpr (requires { overlay.blueprintMaterial; }) {
        return overlay.blueprintMaterial;
    } else {
        return BlueprintMaterial(overlay.materials);
    }
}

template <typename Line>
void* LineBlueprint(const Line& line) noexcept {
    if constexpr (requires { line.blueprintMaterial; }) {
        return line.blueprintMaterial;
    } else {
        return BlueprintMaterial(line.materials);
    }
}

bool Finite(const float value) noexcept {
    return std::isfinite(value);
}

bool IsDashed(std::wstring_view style) noexcept {
    static constexpr std::wstring_view Dashed = L"DASHED";
    if (style.size() != Dashed.size()) return false;
    for (std::size_t index = 0; index < style.size(); ++index) {
        if (std::towupper(style[index]) != Dashed[index]) return false;
    }
    return true;
}

RoadProbeSample Interpolate(const RoadProbeSample& a,
    const RoadProbeSample& b, const float amount) noexcept {
    RoadProbeSample result{
        std::lerp(a.x, b.x, amount),
        std::lerp(a.y, b.y, amount),
        std::lerp(a.z, b.z, amount),
        std::lerp(a.normalX, b.normalX, amount),
        std::lerp(a.normalZ, b.normalZ, amount),
    };
    const float normalLength = std::hypot(result.normalX, result.normalZ);
    if (normalLength > MinimumSegmentLength) {
        result.normalX /= normalLength;
        result.normalZ /= normalLength;
    }
    return result;
}

RoadProbeVertex MakeVertex(const RoadProbeSample& sample, const float offset,
    const float verticalOffset, const float u, const float v) noexcept {
    return {
        sample.x + sample.normalX * offset,
        sample.y + verticalOffset,
        sample.z + sample.normalZ * offset,
        u,
        v,
        -sample.normalZ,
        sample.normalX,
    };
}

void CalculateBounds(RoadProbeLayer& layer) noexcept {
    if (layer.vertices.empty()) return;
    RoadProbeBounds bounds{
        layer.vertices.front().x, layer.vertices.front().y,
        layer.vertices.front().z, layer.vertices.front().x,
        layer.vertices.front().y, layer.vertices.front().z};
    for (const auto& vertex : layer.vertices) {
        bounds.minimumX = std::min(bounds.minimumX, vertex.x);
        bounds.minimumY = std::min(bounds.minimumY, vertex.y);
        bounds.minimumZ = std::min(bounds.minimumZ, vertex.z);
        bounds.maximumX = std::max(bounds.maximumX, vertex.x);
        bounds.maximumY = std::max(bounds.maximumY, vertex.y);
        bounds.maximumZ = std::max(bounds.maximumZ, vertex.z);
    }
    layer.bounds = bounds;
}

bool AppendContinuousRibbon(const std::vector<RoadProbeSample>& samples,
    const float centerOffset, const float width, const float verticalOffset,
    const float longitudinalRepeatMeters, RoadProbeLayer& layer,
    const float lateralUvStart = 0.0f,
    const float lateralUvEnd = 1.0f) {
    if (samples.size() < 2 || !Finite(centerOffset) || !Finite(width) ||
        width < MinimumWidth || !Finite(verticalOffset) ||
        !Finite(longitudinalRepeatMeters) ||
        longitudinalRepeatMeters < MinimumWidth ||
        !Finite(lateralUvStart) || !Finite(lateralUvEnd)) {
        return false;
    }
    layer.vertices.reserve(samples.size() * 2);
    layer.indices.reserve((samples.size() - 1) * 6);
    float distance{};
    for (std::size_t index = 0; index < samples.size(); ++index) {
        if (index != 0) {
            distance += std::hypot(samples[index].x - samples[index - 1].x,
                samples[index].z - samples[index - 1].z);
        }
        layer.vertices.push_back(MakeVertex(samples[index],
            centerOffset - width * 0.5f, verticalOffset,
            distance / longitudinalRepeatMeters, lateralUvStart));
        layer.vertices.push_back(MakeVertex(samples[index],
            centerOffset + width * 0.5f, verticalOffset,
            distance / longitudinalRepeatMeters, lateralUvEnd));
        if (index == 0) continue;
        const auto base = static_cast<std::uint32_t>((index - 1) * 2);
        layer.indices.insert(layer.indices.end(), {
            base, base + 1, base + 2,
            base + 1, base + 3, base + 2});
    }
    CalculateBounds(layer);
    return !layer.indices.empty();
}

void AppendQuad(const RoadProbeSample& start, const RoadProbeSample& end,
    const float centerOffset, const float width, const float verticalOffset,
    const float uStart, const float uEnd, RoadProbeLayer& layer) {
    const auto base = static_cast<std::uint32_t>(layer.vertices.size());
    layer.vertices.push_back(MakeVertex(start, centerOffset - width * 0.5f,
        verticalOffset, uStart, 0.0f));
    layer.vertices.push_back(MakeVertex(start, centerOffset + width * 0.5f,
        verticalOffset, uStart, 1.0f));
    layer.vertices.push_back(MakeVertex(end, centerOffset - width * 0.5f,
        verticalOffset, uEnd, 0.0f));
    layer.vertices.push_back(MakeVertex(end, centerOffset + width * 0.5f,
        verticalOffset, uEnd, 1.0f));
    layer.indices.insert(layer.indices.end(), {
        base, base + 1, base + 2,
        base + 1, base + 3, base + 2});
}

bool AppendDashedRibbon(const std::vector<RoadProbeSample>& samples,
    const float centerOffset, const wo_infrastructure::registry::RoadLine& line,
    RoadProbeLayer& layer) {
    if (samples.size() < 2 || line.widthMeters < MinimumWidth ||
        line.stripeLengthMeters < MinimumWidth ||
        line.gapLengthMeters < 0.0f) {
        return false;
    }
    const float period = line.stripeLengthMeters + line.gapLengthMeters;
    if (period < MinimumWidth) return false;
    float pathDistance{};
    for (std::size_t index = 1; index < samples.size(); ++index) {
        const auto& start = samples[index - 1];
        const auto& end = samples[index];
        const float segmentLength = std::hypot(end.x - start.x, end.z - start.z);
        if (segmentLength < MinimumSegmentLength) continue;
        float local{};
        while (local < segmentLength) {
            const float phase = std::fmod(pathDistance + local, period);
            const bool stripe = phase < line.stripeLengthMeters;
            const float phaseRemaining = stripe ?
                line.stripeLengthMeters - phase : period - phase;
            const float next = std::min(segmentLength, local + phaseRemaining);
            if (stripe && next - local > MinimumSegmentLength) {
                AppendQuad(Interpolate(start, end, local / segmentLength),
                    Interpolate(start, end, next / segmentLength), centerOffset,
                    line.widthMeters, line.verticalOffsetMeters,
                    pathDistance + local, pathDistance + next, layer);
            }
            local = next;
        }
        pathDistance += segmentLength;
    }
    CalculateBounds(layer);
    return !layer.indices.empty();
}

bool AppendLayer(const std::vector<RoadProbeSample>& samples,
    const RoadProbeLayerKind kind, const std::uint32_t sourceIndex,
    void* const material, void* const blueprintMaterial,
    const float centerOffset, const float width,
    const float verticalOffset, const float longitudinalRepeatMeters,
    std::vector<RoadProbeLayer>& output,
    const float lateralUvStart = 0.0f,
    const float lateralUvEnd = 1.0f) {
    if (!material) return false;
    RoadProbeLayer layer;
    layer.kind = kind;
    layer.sourceIndex = sourceIndex;
    layer.material = material;
    layer.blueprintMaterial = blueprintMaterial;
    layer.centerOffsetMeters = centerOffset;
    layer.widthMeters = width;
    layer.verticalOffsetMeters = verticalOffset;
    layer.longitudinalRepeatMeters = longitudinalRepeatMeters;
    if (!AppendContinuousRibbon(samples, centerOffset, width, verticalOffset,
            longitudinalRepeatMeters, layer,
            lateralUvStart, lateralUvEnd)) {
        return false;
    }
    output.push_back(std::move(layer));
    return true;
}

}  // namespace

bool BuildRoadGeometryProbeBatch(
    const wo_infrastructure::registry::InfrastructureDefinition& definition,
    const std::vector<RoadProbeSample>& samples,
    RoadGeometryProbeBatch& output) noexcept {
    try {
        const wo_infrastructure::registry::LinearInfrastructureLayout* layout{};
        const wo_infrastructure::registry::RoadSurfaceAssets* surfaces{};
        const std::vector<wo_infrastructure::registry::RoadLine>* roadLines{};
        bool nodesOnly{};
        if (const auto* road =
                std::get_if<wo_infrastructure::registry::RoadDefinitionData>(
                    &definition.domainData)) {
            layout = &road->layout;
            surfaces = &road->surfaces;
            roadLines = &road->roadLines;
        } else if (const auto* bridge =
                std::get_if<wo_infrastructure::registry::RoadBridgeDefinitionData>(
                    &definition.domainData)) {
            layout = &bridge->layout;
            roadLines = &bridge->roadLines;
            // Road bridge DECK_VERTICAL_OFFSET controls support attachment.
            // Procedural surfaces remain on the axis, independent of support depth.
        } else if (const auto* tunnel =
                std::get_if<wo_infrastructure::registry::RoadTunnelDefinitionData>(
                    &definition.domainData)) {
            // P8c: road and foot tunnels (alias type). Lane surfaces and lines only;
            // the tube and portals stay native.
            layout = &tunnel->layout;
            surfaces = &tunnel->surfaces;
            roadLines = &tunnel->roadLines;
        } else if (const auto* footpath =
                std::get_if<wo_infrastructure::registry::FootpathDefinitionData>(
                    &definition.domainData)) {
            // The routed preview scene draws a footpath piece from its own surfaces and lanes (P9 §542); footpaths have
            // no road lines. Committed footpaths take the same batch for their managed layers
            // (derivation_authority.cpp AddFootpathRenderData); foot tunnels stay graph-only and native-drawn.
            static const std::vector<wo_infrastructure::registry::RoadLine> noLines;
            layout = &footpath->layout;
            surfaces = &footpath->surfaces;
            roadLines = &noLines;
        } else if (const auto* footBridge =
                std::get_if<wo_infrastructure::registry::FootBridgeDefinitionData>(
                    &definition.domainData)) {
            // A managed foot bridge looks like vanilla: the cloned native deck and pillar nodes only (BuildManagedRoadState
            // imports them), so the batch carries the samples and widths but no ribbon, foundation or lines.
            static const std::vector<wo_infrastructure::registry::RoadLine> noLines;
            layout = &footBridge->layout;
            roadLines = &noLines;
            nodesOnly = true;
        }
        if (!layout || !roadLines || samples.size() < 2 ||
            layout->lanes.empty()) return false;

        RoadGeometryProbeBatch batch;
        batch.identity = definition.identity;
        batch.internalName = definition.internalName;
        batch.sampleCount = samples.size();
        batch.samples = samples;
        batch.declaredWidthMeters = layout->totalWidthMeters;

        const float computedWidth = [layout]() {
            float width{};
            for (const auto& lane : layout->lanes) width += lane.widthMeters;
            return width;
        }();
        if (!Finite(computedWidth) || computedWidth < MinimumWidth) return false;
        const float halfWidth = computedWidth * 0.5f;
        batch.generatedMinimumOffsetMeters = -halfWidth;
        batch.generatedMaximumOffsetMeters = halfWidth;
        if (nodesOnly) {
            output = std::move(batch);
            return true;
        }

        // The builder constants of the layers (RB_CONTRACT.md §5 item 4): a missing key is reported by the helper
        // and no batch is built (the callers refuse the piece's content).
        namespace constants = builder_core::constants;
        const auto foundationOffset = constants::RequireFloat(constants::Key::ROAD_FOUNDATION_VERTICAL_OFFSET, "road_probe");
        const auto laneSurfaceOffset = constants::RequireFloat(constants::Key::ROAD_LANE_SURFACE_VERTICAL_OFFSET, "road_probe");
        const auto lineTextureRepeat = constants::RequireFloat(constants::Key::ROAD_MARKING_LINE_TEXTURE_REPEAT, "road_probe");
        if (!foundationOffset || !laneSurfaceOffset || !lineTextureRepeat) return false;

        if (surfaces && NormalMaterial(surfaces->foundation)) {
            batch.expectedFoundationLayers = 1;
            AppendLayer(samples, RoadProbeLayerKind::Foundation, 0,
                NormalMaterial(surfaces->foundation),
                FoundationBlueprint(*surfaces), 0.0f, computedWidth, *foundationOffset,
                surfaces->foundationLongitudinalRepeatMeters,
                batch.layers);
            if (FoundationBlueprint(*surfaces))
                ++batch.expectedBlueprintMaterialLayers;
        }

        float leftEdge = -halfWidth;
        for (std::size_t laneIndex = 0; laneIndex < layout->lanes.size();
            ++laneIndex) {
            const auto& lane = layout->lanes[laneIndex];
            if (!Finite(lane.widthMeters) || lane.widthMeters < MinimumWidth) {
                return false;
            }
            const float center = leftEdge + lane.widthMeters * 0.5f;
            if (NormalMaterial(lane.surface)) {
                ++batch.expectedLaneSurfaceLayers;
                // Keep adjacent equal-width lane surfaces in one lateral UV
                // coordinate space. Each lane remains independent geometry,
                // but the shared boundary samples the exact same texel rather
                // than resetting from texture edge 1 back to edge 0.
                const float lateralUvStart = leftEdge / lane.widthMeters;
                const float lateralUvEnd =
                    (leftEdge + lane.widthMeters) / lane.widthMeters;
                if (!AppendLayer(samples, RoadProbeLayerKind::LaneSurface,
                    static_cast<std::uint32_t>(laneIndex),
                    NormalMaterial(lane.surface), LaneBlueprint(lane), center,
                    lane.widthMeters, *laneSurfaceOffset,
                    lane.surfaceLongitudinalRepeatMeters, batch.layers,
                    lateralUvStart, lateralUvEnd)) return false;
                // One fixed phase per physical lane. Do not seed from segment
                // identity (splits allocate new IDs) or randomize per sample.
                batch.layers.back().longitudinalTexturePhase = static_cast<float>(
                    std::fmod(static_cast<double>(laneIndex) * 0.6180339887498949, 1.0));
                if (LaneBlueprint(lane))
                    ++batch.expectedBlueprintMaterialLayers;
            }
            for (std::size_t overlayIndex = 0;
                overlayIndex < lane.overlays.size(); ++overlayIndex) {
                const auto& overlay = lane.overlays[overlayIndex];
                if (!NormalMaterial(overlay.materials)) continue;
                ++batch.expectedOverlayLayers;
                const std::uint32_t source =
                    (static_cast<std::uint32_t>(laneIndex) << 16U) |
                    static_cast<std::uint32_t>(overlayIndex);
                const auto layerKind = overlay.kind ==
                    wo_infrastructure::registry::LaneOverlayKind::OverheadWire ?
                    RoadProbeLayerKind::LaneOverheadWire :
                    RoadProbeLayerKind::LaneOverlay;
                AppendLayer(samples, layerKind, source,
                    NormalMaterial(overlay.materials),
                    OverlayBlueprint(overlay), center, overlay.widthMeters,
                    overlay.verticalOffsetMeters,
                    overlay.longitudinalRepeatMeters,
                    batch.layers);
                if (OverlayBlueprint(overlay))
                    ++batch.expectedBlueprintMaterialLayers;
            }
            leftEdge += lane.widthMeters;
        }

        for (std::size_t lineIndex = 0; lineIndex < roadLines->size();
            ++lineIndex) {
            const auto& line = (*roadLines)[lineIndex];
            if (!NormalMaterial(line.materials)) continue;
            RoadProbeLayer layer;
            layer.kind = RoadProbeLayerKind::RoadLine;
            layer.sourceIndex = static_cast<std::uint32_t>(lineIndex);
            layer.material = NormalMaterial(line.materials);
            layer.blueprintMaterial = LineBlueprint(line);
            layer.centerOffsetMeters = line.centerOffsetMeters;
            layer.widthMeters = line.widthMeters;
            layer.verticalOffsetMeters = line.verticalOffsetMeters;
            layer.dashed = IsDashed(line.style);
            layer.stripeLengthMeters = line.stripeLengthMeters;
            layer.gapLengthMeters = line.gapLengthMeters;
            bool generated{};
            if (layer.dashed) {
                auto adjusted = line;
                adjusted.verticalOffsetMeters = layer.verticalOffsetMeters;
                generated = AppendDashedRibbon(samples,
                    line.centerOffsetMeters, adjusted, layer);
            } else {
                generated = AppendContinuousRibbon(samples,
                    line.centerOffsetMeters, line.widthMeters,
                    layer.verticalOffsetMeters, *lineTextureRepeat, layer);
            }
            if (!generated) return false;
            ++batch.expectedLineLayers;
            if (layer.blueprintMaterial)
                ++batch.expectedBlueprintMaterialLayers;
            batch.layers.push_back(std::move(layer));
        }

        if (!ValidateRoadGeometryProbeBatch(batch)) return false;
        output = std::move(batch);
        return true;
    } catch (...) {
        return false;
    }
}

bool InheritRoadSurfaceTexturePhase(RoadProbeLayer& destination,
    const RoadProbeLayer& source) noexcept {
    if (destination.kind != RoadProbeLayerKind::LaneSurface ||
        source.kind != destination.kind || source.sourceIndex != destination.sourceIndex ||
        source.vertices.size() < 4 || destination.vertices.size() < 4 ||
        source.vertices.size() % 2 || destination.vertices.size() % 2 ||
        source.longitudinalRepeatMeters != destination.longitudinalRepeatMeters ||
        source.widthMeters != destination.widthMeters) return false;
    const auto middle = [](const RoadProbeLayer& layer, const std::size_t i) {
        const auto& a = layer.vertices[i];
        const auto& b = layer.vertices[i+1];
        return RoadProbeSample{(a.x+b.x)*0.5f, (a.y+b.y)*0.5f,
            (a.z+b.z)*0.5f, 0, 0};
    };
    // First/second/last station cover ordinary rebuilds, trimmed split pieces,
    // and prepended extensions without a quadratic all-samples search.
    for (const auto j : {std::size_t{0}, std::size_t{2}, destination.vertices.size()-2}) {
        const auto point = middle(destination, j);
        for (std::size_t i=0; i+3<source.vertices.size(); i+=2) {
            const auto a=middle(source,i), b=middle(source,i+2);
            const double dx=b.x-a.x, dy=b.y-a.y, dz=b.z-a.z;
            const double length2=dx*dx+dy*dy+dz*dz;
            if (length2 < 0.00000001) continue;
            const double t=std::clamp(((point.x-a.x)*dx+(point.y-a.y)*dy+
                (point.z-a.z)*dz)/length2,0.0,1.0);
            const double ex=point.x-a.x-t*dx, ey=point.y-a.y-t*dy,
                ez=point.z-a.z-t*dz;
            if (ex*ex+ey*ey+ez*ez > 0.0004) continue;
            const auto& tangent=destination.vertices[j];
            if (dx*tangent.tangentX+dz*tangent.tangentZ <= 0) continue;
            const float phase=source.longitudinalTexturePhase +
                std::lerp(source.vertices[i].u,source.vertices[i+2].u,static_cast<float>(t))-
                destination.vertices[j].u;
            if (!std::isfinite(phase)) return false;
            destination.longitudinalTexturePhase=phase;
            return true;
        }
    }
    return false;
}

bool ValidateRoadGeometryProbeBatch(
    const RoadGeometryProbeBatch& batch) noexcept {
    const auto countKind = [&batch](const RoadProbeLayerKind kind) {
        return static_cast<std::size_t>(std::count_if(batch.layers.begin(),
            batch.layers.end(), [kind](const RoadProbeLayer& layer) {
                return layer.kind == kind;
            }));
    };
    if (countKind(RoadProbeLayerKind::Foundation) !=
            batch.expectedFoundationLayers ||
        countKind(RoadProbeLayerKind::LaneSurface) !=
            batch.expectedLaneSurfaceLayers ||
        countKind(RoadProbeLayerKind::LaneOverlay) +
            countKind(RoadProbeLayerKind::LaneOverheadWire) !=
                batch.expectedOverlayLayers ||
        countKind(RoadProbeLayerKind::RoadLine) != batch.expectedLineLayers) {
        return false;
    }
    if (static_cast<std::size_t>(std::count_if(batch.layers.begin(),
            batch.layers.end(), [](const RoadProbeLayer& layer) {
                return layer.blueprintMaterial != nullptr;
            })) != batch.expectedBlueprintMaterialLayers) {
        return false;
    }
    if (!Finite(batch.declaredWidthMeters) ||
        !Finite(batch.generatedMinimumOffsetMeters) ||
        !Finite(batch.generatedMaximumOffsetMeters)) {
        return false;
    }
    for (const auto& layer : batch.layers) {
        if (!layer.material || layer.vertices.empty() || layer.indices.empty() ||
            layer.indices.size() % 3 != 0) {
            return false;
        }
        for (const auto index : layer.indices) {
            if (index >= layer.vertices.size()) return false;
        }
        for (const auto& vertex : layer.vertices) {
            if (!Finite(vertex.x) || !Finite(vertex.y) || !Finite(vertex.z) ||
                !Finite(vertex.u) || !Finite(vertex.v)) {
                return false;
            }
        }
    }
    return true;
}

}  // namespace wo_infrastructure::builder::geometry_probe
