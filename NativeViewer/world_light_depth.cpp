#include "world_light_depth.h"

#include "engine_host.h"
#include "world_light_layout.h"

#include <d3d11.h>
#include <wrl/client.h>

#include <algorithm>
#include <cmath>
#include <cstddef>
#include <cstring>
#include <stdexcept>
#include <utility>
#include <vector>

namespace native_viewer {
namespace {

using Microsoft::WRL::ComPtr;
constexpr unsigned scratch_edge = 512;
constexpr float empty_depth = 1.0e9f;

// C3DDLL64 1.2.0.9 layout used by Core's world-light picture renderer.
constexpr std::size_t middlepoint_shaders = 0x38;
constexpr std::size_t middlepoint_shadow = 0x48;
constexpr std::size_t middlepoint_shadow_index = 0x50;
constexpr std::size_t middlepoint_node = 0x58;
constexpr std::size_t shadow_single_matrix = 0xd4;
constexpr std::size_t shadow_cascades = 0x114;
constexpr std::size_t shader_technique = 0x198;
constexpr std::size_t shader_pass = 0x1a0;
constexpr std::size_t mesh_part_count = 0x44;

template<class T>
T read_at(const void* object, std::size_t offset) noexcept {
    T value;
    std::memcpy(&value, static_cast<const std::byte*>(object) + offset, sizeof(value));
    return value;
}

template<class T>
void write_at(void* object, std::size_t offset, const T& value) noexcept {
    std::memcpy(static_cast<std::byte*>(object) + offset, &value, sizeof(value));
}

class SavedTargets {
public:
    explicit SavedTargets(ID3D11DeviceContext* context) : context_(context) {
        context_->OMGetRenderTargets(static_cast<UINT>(targets_.size()), targets_.data(), depth_.GetAddressOf());
        context_->RSGetViewports(&viewport_count_, viewports_.data());
        context_->RSGetState(rasterizer_.GetAddressOf());
        context_->OMGetBlendState(blend_.GetAddressOf(), blend_factor_.data(), &sample_mask_);
        context_->OMGetDepthStencilState(depth_state_.GetAddressOf(), &stencil_ref_);
    }

    ~SavedTargets() {
        context_->OMSetRenderTargets(static_cast<UINT>(targets_.size()), targets_.data(), depth_.Get());
        context_->RSSetViewports(viewport_count_, viewports_.data());
        context_->RSSetState(rasterizer_.Get());
        context_->OMSetBlendState(blend_.Get(), blend_factor_.data(), sample_mask_);
        context_->OMSetDepthStencilState(depth_state_.Get(), stencil_ref_);
        for (auto* target : targets_)
            if (target) target->Release();
    }

private:
    ID3D11DeviceContext* context_;
    std::array<ID3D11RenderTargetView*, D3D11_SIMULTANEOUS_RENDER_TARGET_COUNT> targets_{};
    ComPtr<ID3D11DepthStencilView> depth_;
    std::array<D3D11_VIEWPORT, D3D11_VIEWPORT_AND_SCISSORRECT_OBJECT_COUNT_PER_PIPELINE> viewports_{};
    UINT viewport_count_{static_cast<UINT>(viewports_.size())};
    ComPtr<ID3D11RasterizerState> rasterizer_;
    ComPtr<ID3D11BlendState> blend_;
    std::array<float, 4> blend_factor_{};
    UINT sample_mask_{};
    ComPtr<ID3D11DepthStencilState> depth_state_;
    UINT stencil_ref_{};
};

ComPtr<ID3D11Texture2D> make_texture(ID3D11Device* device, DXGI_FORMAT format, UINT bind) {
    D3D11_TEXTURE2D_DESC desc{};
    desc.Width = scratch_edge;
    desc.Height = scratch_edge;
    desc.MipLevels = 1;
    desc.ArraySize = 1;
    desc.Format = format;
    desc.SampleDesc.Count = 1;
    desc.Usage = D3D11_USAGE_DEFAULT;
    desc.BindFlags = bind;
    ComPtr<ID3D11Texture2D> result;
    if (FAILED(device->CreateTexture2D(&desc, nullptr, result.GetAddressOf())))
        throw std::runtime_error("Cannot create a world light scratch texture");
    return result;
}

bool finite_matrix(const std::array<float, 16>& matrix) noexcept {
    return std::ranges::all_of(matrix, [](float value) { return std::isfinite(value); });
}

// Reject only boxes wholly outside a D3D clip plane. Core's lamp pictures
// have a guard band, already included in the projection matrix.
bool intersects(const WorldLightFace& face, const WorldLightCaster& caster) {
    const auto& m = face.view_projection;
    for (unsigned plane = 0; plane < 6; ++plane) {
        const unsigned axis = plane / 2;
        const float sign = plane % 2 ? -1.f : 1.f;
        const float w = plane == 4 ? 0.f : 1.f; // near plane is z >= 0
        float distance = w * m[15] + sign * m[12 + axis];
        for (unsigned i = 0; i < 3; ++i) {
            const float coefficient = w * m[i * 4 + 3] + sign * m[i * 4 + axis];
            distance += coefficient * caster.center[i] + std::abs(coefficient) * caster.extent[i];
        }
        if (distance < -0.001f) return false;
    }
    return true;
}

enum class CasterKind : std::size_t { building, mirror, tree };

CasterKind caster_kind(const WorldLightCaster& caster) noexcept {
    if (caster.tree_clip >= 0.f) return CasterKind::tree;
    return caster.mirrored ? CasterKind::mirror : CasterKind::building;
}

bool effect_member_valid(const void* object) noexcept {
    if (!object) return false;
    // Effects11 interfaces have IUnknown followed by IsValid.
    const auto* table = read_at<void* const*>(object, 0);
    using IsValidFn = bool(*)(const void*);
    const auto valid = table ? reinterpret_cast<IsValidFn>(table[3]) : nullptr;
    return valid && valid(object);
}

struct NativeState {
    void* shaders{};
    void* shadow{};
    int shadow_index{};
    void* node{};
    void* technique{};
    void* pass{};
};

enum class DrawResult { ok, mesh_batch_active, missing_technique, invalid_mesh_part, native_fault };

} // namespace

struct WorldLightDepth::Impl {
    using ObjectFn = void(*)(void*);
    using ConstructFn = void*(*)(void*);
    using PairFn = void(*)(void*, void*);

    void* middlepoint{};
    ComPtr<ID3D11Device> device;
    ComPtr<ID3D11Texture2D> scratch;
    ComPtr<ID3D11RenderTargetView> scratch_target;
    ComPtr<ID3D11DepthStencilView> scratch_depth;
    ObjectFn destroy_shadow{};
    bool (*in_mesh_batch)(void*){};
    void (*set_shadow)(void*, void*, int){};
    PairFn set_node{};
    void (*set_shaders)(void*, void*, const char*){};
    unsigned (*start)(void*){};
    void (*start_pass)(void*, int, int){};
    ObjectFn end_pass{}, end{};
    void (*create_node)(void*, const float*, bool, bool, bool, const float*){};
    void* (*get_material)(void*){};
    PairFn set_material{};
    const char* (*get_handle)(void*, const char*){};
    void (*set_float)(void*, const char*, float){};
    void (*render_mesh)(void*, int, bool, bool, int, int, void*, bool, void*,
                        unsigned, unsigned, void*, unsigned, unsigned, float){};
    alignas(16) std::array<std::byte, 0x290> shadow{};
    alignas(16) std::array<std::byte, 0x100> node{};

    ~Impl() {
        if (destroy_shadow) destroy_shadow(shadow.data());
    }

    void initialize(EngineHost& host, ID3D11Device* native_device) {
        middlepoint = host.middlepoint();
        if (!middlepoint || !native_device) throw std::runtime_error("World light depth requires a native device");
        device = native_device;
        in_mesh_batch = host.resolve<decltype(in_mesh_batch)>("?IsMeshBatchEnabled@C3D_MIDDLEPOINT@@QEAA_NXZ");
        set_shadow = host.resolve<decltype(set_shadow)>("?RenderingSetShadow@C3D_MIDDLEPOINT@@QEAAXPEAVC3D_SHADOW@@H@Z");
        set_node = host.resolve<PairFn>("?RenderingSetNodeShadow@C3D_MIDDLEPOINT@@QEAAXPEAVC3D_NODE@@@Z");
        set_shaders = host.resolve<decltype(set_shaders)>("?RenderingSetShaderPair@C3D_MIDDLEPOINT@@QEAAXPEAVC3DAPI_SHADERS@@PEBD@Z");
        start = host.resolve<decltype(start)>("?Start@C3DAPI_D3D11_SHADERS@@UEAAIXZ");
        start_pass = host.resolve<decltype(start_pass)>("?StartPass@C3DAPI_D3D11_SHADERS@@UEAAXHH@Z");
        end_pass = host.resolve<ObjectFn>("?EndPass@C3DAPI_D3D11_SHADERS@@UEAAXXZ");
        end = host.resolve<ObjectFn>("?End@C3DAPI_D3D11_SHADERS@@UEAAXXZ");
        create_node = host.resolve<decltype(create_node)>("?CreateFromMatrix@C3D_NODE@@QEAAXVC3DMATRIX@@_N11VC3DVECTOR3@@@Z");
        get_material = host.resolve<decltype(get_material)>("?GetMaterial@C3D_MESH@@QEAAPEAVC3D_MATERIAL@@XZ");
        set_material = host.resolve<PairFn>("?SetMaterial@C3D_MESH@@QEAAXPEAVC3D_MATERIAL@@@Z");
        get_handle = host.resolve<decltype(get_handle)>("?GetHandle@C3DAPI_D3D11_SHADERS@@UEAAPEBDPEBD@Z");
        set_float = host.resolve<decltype(set_float)>("?SetFloat@C3DAPI_D3D11_SHADERS@@UEAAXPEBDM@Z");
        render_mesh = host.resolve<decltype(render_mesh)>("?Render@C3D_MESH@@QEAAXH_N0HHPEAVC3DAPI_SHADERS@@0PEAVC3DAPI_BUFFER@@II2IIM@Z");
        const auto construct_shadow = host.resolve<ConstructFn>("??0C3D_SHADOW@@QEAA@XZ");
        const auto destruct_shadow = host.resolve<ObjectFn>("??1C3D_SHADOW@@QEAA@XZ");
        const auto construct_node = host.resolve<ConstructFn>("??0C3D_NODE@@QEAA@XZ");

        scratch = make_texture(native_device, DXGI_FORMAT_R32_FLOAT, D3D11_BIND_RENDER_TARGET);
        if (FAILED(native_device->CreateRenderTargetView(scratch.Get(), nullptr, scratch_target.GetAddressOf())))
            throw std::runtime_error("Cannot create the world light scratch render target");
        auto depth = make_texture(native_device, DXGI_FORMAT_D32_FLOAT, D3D11_BIND_DEPTH_STENCIL);
        if (FAILED(native_device->CreateDepthStencilView(depth.Get(), nullptr, scratch_depth.GetAddressOf())))
            throw std::runtime_error("Cannot create the world light scratch depth view");

        if (!construct_native(construct_shadow, destruct_shadow, construct_node))
            throw std::runtime_error("C3D could not construct world light depth state");
    }

    // Keep SEH in leaf paths without local C++ objects requiring unwinding. The
    // outer draw can then throw with its D3D state guard still on the stack.
    bool construct_native(ConstructFn construct_shadow, ObjectFn destruct_shadow, ConstructFn construct_node) noexcept {
        __try {
            construct_shadow(shadow.data());
            destroy_shadow = destruct_shadow;
            construct_node(node.data());
            return true;
        } __except (EXCEPTION_EXECUTE_HANDLER) {
            return false;
        }
    }

    bool restore_material(void* mesh, void* material) const noexcept {
        __try {
            set_material(mesh, material);
            return true;
        } __except (EXCEPTION_EXECUTE_HANDLER) {
            return false;
        }
    }

    bool close_pass(void* effect, ObjectFn close) const noexcept {
        __try {
            close(effect);
            return true;
        } __except (EXCEPTION_EXECUTE_HANDLER) {
            return false;
        }
    }

    bool restore_clip(void* effect, const char* handle, float value) const noexcept {
        __try {
            set_float(effect, handle, value);
            return true;
        } __except (EXCEPTION_EXECUTE_HANDLER) {
            return false;
        }
    }

    bool read_clip(const char* handle, float& value) const noexcept {
        if (!effect_member_valid(handle)) return false;
        // Effects11's AsScalar at +0x68 and GetFloat immediately after SetFloat at +0xf8.
        using AsScalarFn = void*(*)(const char*);
        using GetFloatFn = HRESULT(*)(void*, float*);
        const auto as_scalar = reinterpret_cast<AsScalarFn>(read_at<void*>(read_at<void*>(handle, 0), 0x68));
        if (!as_scalar) return false;
        auto* scalar = as_scalar(handle);
        if (!effect_member_valid(scalar)) return false;
        const auto get_float = reinterpret_cast<GetFloatFn>(read_at<void*>(read_at<void*>(scalar, 0), 0x100));
        return get_float && SUCCEEDED(get_float(scalar, &value));
    }

    bool restore_native(void* effect, const NativeState& saved) const noexcept {
        __try {
            set_shadow(middlepoint, saved.shadow, saved.shadow_index);
            write_at(middlepoint, middlepoint_node, saved.node);
            write_at(middlepoint, middlepoint_shaders, saved.shaders);
            write_at(effect, shader_technique, saved.technique);
            write_at(effect, shader_pass, saved.pass);
            return true;
        } __except (EXCEPTION_EXECUTE_HANDLER) {
            return false;
        }
    }

    void set_face_matrix(const WorldLightFace& face) noexcept {
        write_at(shadow.data(), shadow_single_matrix, face.view_projection);
        for (std::size_t i = 0; i < 4; ++i)
            write_at(shadow.data(), shadow_cascades + i * sizeof(face.view_projection), face.view_projection);
    }

    DrawResult draw_native(void* effect, const char* technique, CasterKind kind,
                           std::span<const WorldLightCaster> casters) noexcept {
        NativeState saved{};
        volatile bool state_saved = false;
        volatile bool effect_open = false;
        volatile bool pass_open = false;
        void* volatile swapped_mesh = nullptr;
        void* volatile original_material = nullptr;
        const char* volatile saved_clip_handle = nullptr;
        float saved_clip{};
        DrawResult result = DrawResult::ok;
        __try {
            if (in_mesh_batch(middlepoint)) return DrawResult::mesh_batch_active;
            saved = {
                read_at<void*>(middlepoint, middlepoint_shaders),
                read_at<void*>(middlepoint, middlepoint_shadow),
                read_at<int>(middlepoint, middlepoint_shadow_index),
                read_at<void*>(middlepoint, middlepoint_node),
                read_at<void*>(effect, shader_technique),
                read_at<void*>(effect, shader_pass),
            };
            state_saved = true;
            set_shadow(middlepoint, shadow.data(), -1);
            set_shaders(middlepoint, effect, technique);
            const char* clip_handle = kind == CasterKind::tree ? get_handle(effect, "ClipOffset") : nullptr;
            if (!effect_member_valid(read_at<void*>(effect, shader_technique)) ||
                (kind == CasterKind::tree && !read_clip(clip_handle, saved_clip))) {
                result = DrawResult::missing_technique;
            } else {
                effect_open = true;
                const unsigned passes = start(effect);
                if (!passes) result = DrawResult::missing_technique;
                for (unsigned pass = 0; pass < passes && result == DrawResult::ok; ++pass) {
                    pass_open = true;
                    start_pass(effect, static_cast<int>(pass), -1);
                    float last_clip = -1.f;
                    for (const auto& caster : casters) {
                        if (caster_kind(caster) != kind) continue;
                        if (caster.mesh_part >= 0 && caster.mesh_part >= read_at<int>(caster.mesh, mesh_part_count)) {
                            result = DrawResult::invalid_mesh_part;
                            break;
                        }
                        if (clip_handle && caster.tree_clip != last_clip) {
                            saved_clip_handle = clip_handle;
                            set_float(effect, clip_handle, caster.tree_clip);
                            last_clip = caster.tree_clip;
                        }
                        if (caster.material) {
                            original_material = get_material(caster.mesh);
                            swapped_mesh = caster.mesh;
                            set_material(caster.mesh, caster.material);
                        }
                        // The viewer's matrix already includes the mirrored transform.
                        alignas(16) const auto matrix = caster.matrix;
                        alignas(16) constexpr float unit[]{1.0f, 1.0f, 1.0f};
                        create_node(node.data(), matrix.data(), true, true, false, unit);
                        set_node(middlepoint, node.data());
                        // useMaterial binds the diffuse alpha for the selected cut-out technique.
                        render_mesh(caster.mesh, 0, true, false, caster.mesh_part, -1, nullptr, true,
                                    nullptr, 0, 0, nullptr, 0, 0, -1.0f);
                        if (swapped_mesh) set_material(caster.mesh, original_material);
                        swapped_mesh = nullptr;
                    }
                    pass_open = false;
                    end_pass(effect);
                }
                effect_open = false;
                end(effect);
            }
        } __except (EXCEPTION_EXECUTE_HANDLER) {
            result = DrawResult::native_fault;
        }
        if (swapped_mesh && !restore_material(swapped_mesh, original_material)) result = DrawResult::native_fault;
        if (pass_open && !close_pass(effect, end_pass)) result = DrawResult::native_fault;
        if (effect_open && !close_pass(effect, end)) result = DrawResult::native_fault;
        if (saved_clip_handle && !restore_clip(effect, saved_clip_handle, saved_clip)) result = DrawResult::native_fault;
        if (state_saved && !restore_native(effect, saved)) result = DrawResult::native_fault;
        return result;
    }
};

WorldLightDepth::WorldLightDepth() = default;
WorldLightDepth::~WorldLightDepth() = default;

void WorldLightDepth::initialize(EngineHost& host, ID3D11Device* device) {
    if (impl_) throw std::runtime_error("World light depth is already initialized");
    auto depth = std::make_unique<Impl>();
    depth->initialize(host, device);
    impl_ = std::move(depth);
}

void WorldLightDepth::draw(ID3D11DeviceContext* context, ID3D11Texture2D* atlas, void* building_effect, void* tree_effect,
                           const WorldLightLayout& layout, std::span<const WorldLightCaster> casters) {
    const auto& faces = layout.faces;
    if (faces.empty() || casters.empty()) return;
    if (!impl_ || !context || !atlas || context->GetType() != D3D11_DEVICE_CONTEXT_IMMEDIATE)
        throw std::runtime_error("World light depth requires an initialized immediate context and atlas");

    auto& depth = *impl_;
    ComPtr<ID3D11Device> context_device, atlas_device;
    context->GetDevice(context_device.GetAddressOf());
    atlas->GetDevice(atlas_device.GetAddressOf());
    D3D11_TEXTURE2D_DESC atlas_desc{};
    atlas->GetDesc(&atlas_desc);
    if (context_device.Get() != depth.device.Get() || atlas_device.Get() != depth.device.Get() ||
        atlas_desc.Format != DXGI_FORMAT_R32_FLOAT || atlas_desc.Usage != D3D11_USAGE_DEFAULT ||
        atlas_desc.SampleDesc.Count != 1 || atlas_desc.MipLevels != 1 || atlas_desc.ArraySize != 1)
        throw std::runtime_error("World light depth requires a single-sample R32_FLOAT atlas on the native device");

    for (const auto& face : faces) {
        if (!face.edge || face.edge > scratch_edge || face.edge > atlas_desc.Width || face.edge > atlas_desc.Height ||
            face.x > atlas_desc.Width - face.edge || face.y > atlas_desc.Height - face.edge ||
            !finite_matrix(face.view_projection))
            throw std::runtime_error("Invalid world light face matrix or atlas rectangle");
    }
    for (const auto& caster : casters) {
        if (!std::isfinite(caster.tree_clip)) throw std::runtime_error("Invalid world light caster alpha threshold");
        if (caster_kind(caster) == CasterKind::tree && !tree_effect) continue;
        if (caster_kind(caster) != CasterKind::tree && !building_effect)
            throw std::runtime_error("The composed world light building effect is unavailable");
        if (!caster.mesh || (!caster.material && caster_kind(caster) != CasterKind::tree) ||
            caster.mesh_part < -1 || !finite_matrix(caster.matrix))
            throw std::runtime_error("Invalid world light caster");
    }

    // BeginNormal and the following native draws select their own effect passes and
    // mesh bindings. Keep the viewer's output targets and viewport through this pass.
    const SavedTargets saved(context);
    ID3D11RenderTargetView* target = depth.scratch_target.Get();
    constexpr float clear[]{empty_depth, empty_depth, empty_depth, empty_depth};
    std::vector<WorldLightCaster> visible;
    // Keep Core's nearest 400 trees per lamp. Reuse the same selection for
    // all six faces of a point lamp to avoid seams at the cube boundaries.
    constexpr std::size_t tree_limit = 400;
    std::vector<std::pair<float, std::size_t>> nearby_trees;
    std::vector<std::size_t> candidates;
    std::size_t row = 0, remaining_faces = 0;
    // This preview renders synchronously. Guard against overlapping many
    // thousands of casters in every tile, without publishing partial faces.
    unsigned draw_budget = 32768;
    constexpr std::array techniques{"WLDepth", "WLDepthMirror", "WLTreeDepth"};
    constexpr auto tree = static_cast<std::size_t>(CasterKind::tree);
    for (const auto& face : faces) {
        if (!remaining_faces) {
            const auto* lamp = layout.rows.data() + row++ * world_light_row_floats;
            remaining_faces = static_cast<unsigned>(lamp[25]);
            // Contract 2 stores the picture's apex, but the reach sphere is
            // centred on the lens and includes its rim (the corner for a flood).
            const float lens = lamp[27];
            const float reach = lamp[3] + lens * (lamp[7] == 1.f ? std::hypot(lamp[20],lamp[21]) : lamp[20]);
            candidates.clear();
            nearby_trees.clear();
            for (std::size_t i = 0; i < casters.size(); ++i) {
                const auto& caster = casters[i];
                // Every face of this lamp shares the same bound-part exclusion.
                if (face.excludes_caster(caster.fixture_part)) continue;
                float distance_sq = 0.f, nearest_sq = 0.f;
                for (unsigned axis = 0; axis < 3; ++axis) {
                    const float delta = std::abs(lamp[axis] + lamp[8 + axis] * lens - caster.center[axis]);
                    const float gap = std::max(0.f, delta - caster.extent[axis]);
                    distance_sq += delta * delta;
                    nearest_sq += gap * gap;
                }
                if (nearest_sq > reach * reach) continue;
                if (caster_kind(caster) == CasterKind::tree) nearby_trees.emplace_back(distance_sq, i);
                else candidates.push_back(i);
            }
            if (nearby_trees.size() > tree_limit) {
                std::nth_element(nearby_trees.begin(), nearby_trees.begin() + tree_limit, nearby_trees.end());
                nearby_trees.resize(tree_limit);
            }
            for (const auto& match : nearby_trees) candidates.push_back(match.second);
        }
        --remaining_faces;
        visible.clear();
        std::array<bool, techniques.size()> kinds{};
        for (const auto index : candidates) {
            const auto& caster = casters[index];
            const auto kind = static_cast<std::size_t>(caster_kind(caster));
            if (kind == tree && !tree_effect) continue;
            if (!intersects(face, caster)) continue;
            if (!draw_budget) throw std::runtime_error("Too many caster draws in this world light preview");
            --draw_budget;
            visible.push_back(caster);
            kinds[kind] = true;
        }
        if (visible.empty()) continue; // Atlas was cleared to empty_depth before this pass.
        context->OMSetRenderTargets(1, &target, depth.scratch_depth.Get());
        const float edge = static_cast<float>(face.edge);
        const D3D11_VIEWPORT viewport{0.0f, 0.0f, edge, edge, 0.0f, 1.0f};
        context->RSSetViewports(1, &viewport);
        context->ClearRenderTargetView(target, clear);
        context->ClearDepthStencilView(depth.scratch_depth.Get(), D3D11_CLEAR_DEPTH, 1.0f, 0);

        depth.set_face_matrix(face);
        for (std::size_t kind = 0; kind < kinds.size(); ++kind) {
            if (!kinds[kind]) continue;
            auto* effect = kind == tree ? tree_effect : building_effect;
            switch (depth.draw_native(effect, techniques[kind], static_cast<CasterKind>(kind), visible)) {
            case DrawResult::ok:
                break;
            case DrawResult::mesh_batch_active:
                throw std::runtime_error("Cannot draw world light depth inside a C3D mesh batch");
            case DrawResult::missing_technique:
                if (kind == tree) {
                    tree_effect = nullptr; // Keep the building picture if the tree effect is unavailable.
                    break;
                }
                throw std::runtime_error("The composed building effect is missing a world light depth technique");
            case DrawResult::invalid_mesh_part:
                throw std::runtime_error("World light caster part is outside the native mesh node table");
            case DrawResult::native_fault:
                throw std::runtime_error("C3D faulted while drawing a world light depth face");
            }
        }

        context->OMSetRenderTargets(0, nullptr, nullptr);
        const D3D11_BOX box{0, 0, 0, face.edge, face.edge, 1};
        context->CopySubresourceRegion(atlas, 0, face.x, face.y, 0, depth.scratch.Get(), 0, &box);
    }
    if (FAILED(depth.device->GetDeviceRemovedReason()))
        throw std::runtime_error("The native device was lost while drawing world light depth");
}

} // namespace native_viewer
