#include "rendering/c3d_geometry_runtime.h"
#include <cmath>
#include <limits>

namespace wo_infrastructure::rendering::c3d_geometry {
namespace {
bool Finite(const float value) noexcept { return std::isfinite(value); }
}

bool FlattenLayer(const builder::geometry_probe::RoadProbeLayer& layer,
    std::vector<NativeInfrastructureVertex>& output) noexcept {
    output.clear();
    try {
        if (layer.indices.empty() || layer.indices.size() % 3 != 0 ||
            !Finite(layer.longitudinalTexturePhase)) return false;
        // Native infrastructure buffers are triangle strips.  The CPU probe
        // stores ordinary indexed quad triangles so geometry can be validated
        // without depending on C3D. Convert each six-index quad to the native
        // strip order and bridge disjoint (dashed-line) quads with degenerate
        // vertices.
        output.reserve(layer.indices.size() + layer.indices.size() / 6 * 2);
        const auto appendVertex = [&](const std::uint32_t index) {
            if (index >= layer.vertices.size()) return false;
            const auto& source = layer.vertices[index];
            if (!Finite(source.x) || !Finite(source.y) || !Finite(source.z) ||
                !Finite(source.u) || !Finite(source.v) ||
                !Finite(source.tangentX) || !Finite(source.tangentZ)) return false;
            output.push_back(RoadSurfaceVertex(source, layer.longitudinalTexturePhase));
            return true;
        };

        std::uint32_t previousLeft{};
        std::uint32_t previousRight{};
        bool havePrevious{};
        for (std::size_t offset = 0; offset < layer.indices.size(); offset += 6) {
            const auto leftStart = layer.indices[offset];
            const auto rightStart = layer.indices[offset + 1];
            const auto leftEnd = layer.indices[offset + 2];
            const auto rightEnd = layer.indices[offset + 4];
            if (layer.indices[offset + 3] != rightStart ||
                layer.indices[offset + 5] != leftEnd) return false;

            if (!havePrevious) {
                if (!appendVertex(leftStart) || !appendVertex(rightStart) ||
                    !appendVertex(leftEnd) || !appendVertex(rightEnd)) return false;
                havePrevious = true;
            } else if (leftStart == previousLeft &&
                       rightStart == previousRight) {
                if (!appendVertex(leftEnd) || !appendVertex(rightEnd)) return false;
            } else {
                // End the previous strip and begin the next one without
                // emitting visible connector triangles.
                if (!appendVertex(previousRight) || !appendVertex(leftStart) ||
                    !appendVertex(leftStart) || !appendVertex(rightStart) ||
                    !appendVertex(leftEnd) || !appendVertex(rightEnd)) return false;
            }
            previousLeft = leftEnd;
            previousRight = rightEnd;
        }
        return !output.empty() &&
            output.size() <= (std::numeric_limits<std::int32_t>::max)() /
                sizeof(NativeInfrastructureVertex);
    } catch (...) {
        output.clear();
        return false;
    }
}

} // namespace wo_infrastructure::rendering::c3d_geometry
