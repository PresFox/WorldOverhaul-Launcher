#include "builder/junctions/managed_junction_geometry.h"
#include <tesselator.h>
#include <algorithm>
#include <array>
#include <cmath>
#include <memory>

namespace wo_infrastructure::builder::segment_ownership {
namespace {
bool Finite(const ManagedFloat3& p) noexcept {
    return std::isfinite(p.x) && std::isfinite(p.y) && std::isfinite(p.z);
}

ManagedFloat3 Add(const ManagedFloat3& a, const ManagedFloat3& b) noexcept {
    return {a.x + b.x, a.y + b.y, a.z + b.z};
}

ManagedFloat3 Scale(const ManagedFloat3& value, const float scale) noexcept {
    return {value.x * scale, value.y * scale, value.z * scale};
}

float Cross2D(const ManagedFloat3& a, const ManagedFloat3& b,
    const ManagedFloat3& c) noexcept {
    return (b.x - a.x) * (c.z - b.z) -
        (b.z - a.z) * (c.x - b.x);
}

} // namespace

bool TriangulateManagedJunctionSurface(ManagedJunctionSurface& surface) noexcept {
    try {
        if (surface.contours.empty() || surface.contours.front().size()<3) return false;
        const auto origin=surface.contours.front().front();
        std::unique_ptr<TESStesselator,decltype(&tessDeleteTess)> tess(tessNewTess(nullptr),tessDeleteTess);
        if (!tess) return false;
        for (const auto& ring : surface.contours) {
            if (ring.size()<3) return false;
            std::vector<std::array<TESSreal,3>> contour;
            for (std::size_t i=0;i<ring.size();++i) {
                const auto& p=ring[i];
                if (!Finite(p)) return false;
                contour.push_back({p.x-origin.x,p.z-origin.z,p.y-origin.y});
            }
            tessAddContour(tess.get(),3,contour.data(),sizeof(contour.front()),static_cast<int>(contour.size()));
        }
        // Project onto X/Z, while carrying elevation through generated vertices.
        const TESSreal normal[3]={0,0,1};
        if (!tessTesselate(tess.get(),TESS_WINDING_POSITIVE,TESS_POLYGONS,3,3,normal)) return false;
        const auto count=tessGetVertexCount(tess.get());
        const auto* points=tessGetVertices(tess.get());
        const auto elements=tessGetElementCount(tess.get());
        const auto* indices=tessGetElements(tess.get());
        if (count<3 || elements<1 || !points || !indices) return false;
        std::vector<ManagedFloat3> vertices;
        std::vector<std::uint32_t> triangles;
        ManagedFloat3 center{};
        for (int i=0;i<count;++i) {
            const ManagedFloat3 point{static_cast<float>(points[i*3]+origin.x),
                static_cast<float>(points[i*3+2]+origin.y),static_cast<float>(points[i*3+1]+origin.z)};
            if (!Finite(point)) return false;
            vertices.push_back(point);
            center=Add(center,point);
        }
        for (int i=0;i<elements;++i) {
            auto a=indices[i*3],b=indices[i*3+1],c=indices[i*3+2];
            if (a<0 || b<0 || c<0 || a>=count || b>=count || c>=count) return false;
            const float cross=Cross2D(vertices[a],vertices[b],vertices[c]);
            if (std::abs(cross)<=0.00000001f) continue;
            if (cross>0) std::swap(b,c);
            triangles.insert(triangles.end(),{static_cast<std::uint32_t>(a),
                static_cast<std::uint32_t>(b),static_cast<std::uint32_t>(c)});
        }
        if (triangles.empty()) return false;
        surface.center=Scale(center,1.0f/static_cast<float>(vertices.size()));
        surface.boundary=std::move(vertices);
        surface.triangleIndices=std::move(triangles);
        return true;
    } catch (...) { return false; }
}

} // namespace wo_infrastructure::builder::segment_ownership
