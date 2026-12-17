#include "road_crossing_preview.h"
#include "builder/core/builder_constants.h"
#include "rendering/road_markings.h"
#include <cassert>
#include <cmath>
#include <iostream>
#include <limits>

namespace reg = wo_infrastructure::registry;
namespace probe = wo_infrastructure::builder::geometry_probe;
namespace constants = wo_infrastructure::builder::builder_core::constants;
namespace paint = wo_infrastructure::rendering::road_markings;
namespace so = wo_infrastructure::builder::segment_ownership;
constants::Table tuning = constants::Defaults();
const constants::Table* values() noexcept { return &tuning; }
bool approximately(float a, float b) { return std::abs(a-b) < .0002f; }

void divider_passages() {
    reg::RoadDefinitionData road;
    for(unsigned i=0;i<5;++i) {
        reg::LaneDefinition lane;
        lane.widthMeters=i==0?2.f:i==1?4.f:i==3?.4f:4.6f;
        lane.kind=i==1||i==3?L"LANE_SPECIAL_DIVIDER":L"LANE_GENERAL";
        lane.supports={i==0?L"PEDESTRIANS":i==1||i==3?L"NONE":L"ROAD_VEHICLES"};
        lane.surface.normal=reinterpret_cast<C3D_MATERIAL*>(std::uintptr_t(100+i));
        lane.surfaceLongitudinalRepeatMeters=3.f+i;
        road.layout.totalWidthMeters+=lane.widthMeters;
        road.layout.lanes.push_back(lane);
    }
    reg::InfrastructureDefinition definition;
    definition.domain=reg::InfrastructureDomain::Roads;
    definition.domainData=road;
    probe::RoadGeometryProbeBatch geometry;
    assert(probe::BuildRoadGeometryProbeBatch(definition,{{0,2,-100,1,0},{0,2,100,1,0}},geometry));
    const std::array<float,2> stations{-100.f/3,100.f/3};
    const auto passages=native_viewer::build_divider_passages(road,geometry,stations);
    assert(passages.size()==4);
    for(const auto& passage:passages) {
        const auto& p=passage.surface;
        const auto& divider=geometry.layers[p.sourceIndex];
        assert(p.material==road.layout.lanes[0].surface.normal); // sidewalk preferred over nearer vehicle lane
        assert(approximately(p.bounds.minimumX,divider.centerOffsetMeters-divider.widthMeters/2));
        assert(approximately(p.bounds.maximumX,divider.centerOffsetMeters+divider.widthMeters/2));
        assert(approximately(p.bounds.minimumZ,stations[passage.crossing_index]-.5f));
        assert(approximately(p.bounds.maximumZ,stations[passage.crossing_index]+.5f));
        assert(approximately(p.bounds.minimumY,2+divider.verticalOffsetMeters+
            float(tuning.Get(constants::Key::ROAD_MARKING_HEIGHT_OFFSET).value())));
        assert(approximately(p.longitudinalRepeatMeters,3));
        assert(approximately(p.vertices.front().v,-.25f)); // donor metres-per-texel retained
        for(std::size_t i=0;i<p.indices.size();i+=3) {
            const auto& a=p.vertices[p.indices[i]],&b=p.vertices[p.indices[i+1]],&c=p.vertices[p.indices[i+2]];
            assert((b.x-a.x)*(c.z-a.z)-(b.z-a.z)*(c.x-a.x)>0); // production road/footpath probe winding
        }
    }
    assert(native_viewer::build_divider_passages(road,geometry,{}).empty());
    road.layout.lanes[0].supports={L"ROAD_VEHICLES"};
    const auto fallback=native_viewer::build_divider_passages(road,geometry,stations);
    assert(fallback[0].surface.material==road.layout.lanes[0].surface.normal);
    assert(fallback[2].surface.material==road.layout.lanes[2].surface.normal);
    bool rejected=false;
    try { const std::array<float,1> invalid{std::numeric_limits<float>::infinity()};
        (void)native_viewer::build_divider_passages(road,geometry,invalid); }
    catch(const std::invalid_argument&) { rejected=true; }
    assert(rejected);
}

int main() {
    constants::SetProvider(values, nullptr);
    divider_passages();
    reg::RoadDefinitionData road;
    probe::RoadGeometryProbeBatch geometry;
    geometry.declaredWidthMeters = 12.8f;
    geometry.samples = {{0,0,-100,1,0}, {0,0,100,1,0}};
    float edge = -6.4f;
    for (unsigned i=0;i<4;++i) {
        reg::LaneDefinition lane;
        lane.kind=L"LANE_GENERAL";
        lane.widthMeters = i==0||i==3 ? 1.8f:4.6f;
        lane.supports = {i==0||i==3?L"PEDESTRIANS":L"ROAD_VEHICLES"};
        road.layout.lanes.push_back(lane);
        probe::RoadProbeLayer surface;
        surface.sourceIndex=i;
        surface.kind=probe::RoadProbeLayerKind::LaneSurface;
        surface.widthMeters=lane.widthMeters;
        surface.centerOffsetMeters=edge+lane.widthMeters*.5f;
        surface.verticalOffsetMeters=.04f;
        geometry.layers.push_back(surface);
        edge+=lane.widthMeters;
    }
    const std::array<float,2> stations{-100.f/3,100.f/3};
    const auto layers = native_viewer::build_crossing_preview(road,geometry,stations,L"pedestrian_crossing.dds");
    assert(layers.size()==4);
    const auto material_layers = native_viewer::build_crossing_preview(road,geometry,stations,L"pedestrian_crossing.MTL");
    assert(material_layers.size()==layers.size());
    for (const auto& layer:material_layers)
        assert(!layer.material_is_texture && layer.material_path==L"pedestrian_crossing.MTL");
    const float width=float(tuning.Get(constants::Key::ROAD_MARKING_CROSSING_WIDTH).value());
    const float repeat=float(tuning.Get(constants::Key::ROAD_MARKING_CROSSING_TEXTURE_REPEAT).value());
    const float height=float(tuning.Get(constants::Key::ROAD_MARKING_HEIGHT_OFFSET).value());
    for (std::size_t li=0;li<layers.size();++li) {
        const auto& layer=layers[li];
        assert(layer.native_uv && layer.material_is_texture && layer.indices.size()%3==0);
        float area=0;
        for(std::size_t i=0;i<layer.indices.size();i+=3) {
            const auto& a=layer.vertices[layer.indices[i]],&b=layer.vertices[layer.indices[i+1]],&c=layer.vertices[layer.indices[i+2]];
            const float cross=(b.x-a.x)*(c.z-a.z)-(b.z-a.z)*(c.x-a.x);
            assert(cross<0); // same top-facing winding as production's native strip
            area-=cross*.5f;
        }
        assert(approximately(area,4.6f*width));
        for(const auto& vertex:layer.vertices) {
            assert(vertex.x>=-4.6001f && vertex.x<=4.6001f); // no sidewalk paint
            assert(std::abs(vertex.z-stations[li/2])<=width*.5f+.0001f);
            assert(approximately(vertex.y,.04f+height));
            assert(approximately(vertex.v,1-(vertex.x+7.4f)/repeat)); // stripe phase continues across lane seam
            assert(vertex.u>=-.0001f && vertex.u<=1.0001f);
        }
    }
    road.layout.lanes[1].supportsRoadMarkings=false;
    assert(native_viewer::build_crossing_preview(road,geometry,stations,L"crossing.dds").size()==2);
    road.layout.lanes[2].kind=L"LANE_DIVIDER";
    assert(native_viewer::build_crossing_preview(road,geometry,stations,L"crossing.dds").empty());
    road.layout.lanes[2].kind=L"LANE_GENERAL";
    road.layout.lanes[2].supports={L"TRAMS"};
    assert(native_viewer::build_crossing_preview(road,geometry,stations,L"crossing.dds").size()==2);
    bool rejected=false;
    try {
        const std::array<float,1> invalid{std::numeric_limits<float>::quiet_NaN()};
        (void)native_viewer::build_crossing_preview(road,geometry,invalid,L"crossing.dds");
    } catch(const std::invalid_argument&) { rejected=true; }
    assert(rejected);

    // Failed local geometry never destroys a caller's previous publication.
    std::vector<paint::Decal> retained(1);
    retained.front().lane=42;
    so::ManagedSegmentSnapshot invalid;
    const std::array<so::ManagedFloat3,2> path{{{-1,0,0},{1,0,0}}};
    assert(!paint::BuildCrossingPreview(invalid,path,reinterpret_cast<void*>(1),retained));
    assert(retained.size()==1 && retained.front().lane==42);
    constants::SetProvider(nullptr,nullptr);
    std::cout << "Crossing production geometry, lane isolation, UV continuity, height and rejection passed.\n";
}
