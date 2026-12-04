#pragma once
#include "terrain_scene.h"
#include <d3d11.h>
#include <wrl/client.h>

namespace native_viewer {
// The installed border meshes are horizontal textured quads. Subdivide their
// footprints onto the actual collision surface, retaining the game's artwork
// and UV orientation when the island slopes or the editor digs into the pad.
class TerrainBorder {
public:
    void rebuild(EngineHost& host,void* terrain,ID3D11Resource* device_resource,
                 void* stripe_mesh,const ModelBounds& stripe,void* emblem_mesh,const ModelBounds& emblem);
    void draw(EngineHost& host,void* shader,void* world_node);
private:
    struct Batch {
        Microsoft::WRL::ComPtr<ID3D11Buffer> vertices;
        unsigned count{};
        void* material{};
        void* format{};
    };
    std::array<Batch,2> batches_;
};
}
