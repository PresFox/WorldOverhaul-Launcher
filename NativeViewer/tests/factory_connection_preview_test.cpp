#include "factory_connection_preview.h"
#include <cassert>

using namespace native_viewer;

int main() {
    FactoryConnectionPreview input;
    input.width=9.2f;
    input.vertical_offset=.38f;
    for (const auto role:factory_connection_material_roles)
        input.materials.emplace(role,std::string(role)+".mtl");

    const auto finished=factory_connection_layers(input);
    assert(finished.size()==4);
    assert(finished[0].id=="factory_connection_gravel");
    assert(finished[1].id=="factory_connection_edge");
    assert(finished[2].id=="factory_connection_surface");
    assert(finished[3].id=="factory_connection_arrows");
    const auto& surface=finished[2];
    assert(surface.native_uv && surface.shader_profile==SurfaceShaderProfile::Road);
    assert(surface.vertices.size()==27 && surface.indices.size()==96);
    assert(surface.vertices.front().x==-4.6f && surface.vertices.back().x==4.6f);
    assert(surface.vertices.front().y==preview_ground_elevation+.38f);
    assert(surface.vertices.front().z==-16.f && surface.vertices.back().z==16.f);
    assert(surface.vertices[0].u==0.f && surface.vertices[1].u==.5f && surface.vertices[2].u==1.f);
    assert(surface.vertices.front().v==0.f && surface.vertices.back().v==1.6f);
    assert(surface.vertices[0].tangent_x==0.f && surface.vertices[0].tangent_z==1.f);
    assert(surface.indices[0]==0 && surface.indices[1]==3 && surface.indices[2]==1);
    assert(finished[1].vertices.back().v==surface.vertices.back().v);

    input.selected_role="arrows_reverse";
    assert(factory_connection_layers(input).back().id=="factory_connection_arrows_reverse");
    input.selected_role="surface_blueprint";
    const auto blueprint=factory_connection_layers(input);
    assert(blueprint.size()==3);
    assert(blueprint[0].id=="factory_connection_edge_blueprint");
    assert(blueprint[1].id=="factory_connection_surface_blueprint");
    assert(blueprint[2].id=="factory_connection_arrows_blueprint");
    input.length=4.f;
    assert(factory_connection_layers(input).size()==2);

    input.selected_role="foundation";
    const auto foundation=factory_connection_layers(input);
    assert(foundation.size()==1 && foundation.front().id=="factory_connection_foundation");
    input.materials.clear();
    assert(factory_connection_layers(input).empty());
}
