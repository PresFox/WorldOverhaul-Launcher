#include "citizen_preview.h"

#include "../NativeSupport/core/citizens/looks_data.h"
#include "../NativeSupport/core/citizens/looks_pick.h"
#include "../NativeSupport/core/citizens/rig_check.h"
#include "../NativeSupport/core/assets/asset_paths.h"

#include <algorithm>
#include <cmath>
#include <fstream>
#include <map>
#include <mutex>
#include <sstream>
#include <stdexcept>
#ifndef NOMINMAX
#define NOMINMAX
#endif
#include <windows.h>

namespace native_viewer {
namespace {
namespace fs = std::filesystem;
namespace looks = world_overhaul::core::citizens::looks;
namespace rig = world_overhaul::core::citizens::rig;
namespace assets = world_overhaul::core::assets;

thread_local std::vector<std::string>* parse_messages{};
void capture(int, const wchar_t* text) noexcept {
    try {
        if (!parse_messages || parse_messages->size() >= 32) return;
        std::string message;
        for (; *text; ++text) message.push_back(*text >= 0 && *text < 128 ? static_cast<char>(*text) : '?');
        parse_messages->push_back(std::move(message));
    } catch (...) {}
}

std::string read(const fs::path& file, std::uintmax_t limit) {
    std::error_code error;
    const auto bytes = fs::file_size(file, error);
    if (error || bytes > limit) throw std::runtime_error("missing, unreadable or oversized file: " + file.string());
    std::ifstream stream(file, std::ios::binary);
    std::string text(static_cast<std::size_t>(bytes), '\0');
    if (!stream || (bytes && !stream.read(text.data(), static_cast<std::streamsize>(bytes))))
        throw std::runtime_error("cannot read file: " + file.string());
    return text;
}

bool within(const fs::path& file, const fs::path& root) {
    const auto canonical_file = fs::weakly_canonical(file), canonical_root = fs::weakly_canonical(root);
    auto f = canonical_file.begin();
    for (auto r = canonical_root.begin(); r != canonical_root.end(); ++r, ++f) {
        if (f == canonical_file.end()) return false;
        auto left = f->wstring(), right = r->wstring();
        const auto lower = [](wchar_t c) { return c >= L'A' && c <= L'Z' ? static_cast<wchar_t>(c + L'a' - L'A') : c; };
        std::transform(left.begin(), left.end(), left.begin(), lower);
        std::transform(right.begin(), right.end(), right.begin(), lower);
        if (left != right) return false;
    }
    return f != canonical_file.end();
}

bool engine_safe(const fs::path& file, const fs::path& media) {
    (void)media;
    // This standalone viewer gives meshes short private manager keys and loads
    // absolute paths; Core's 128-byte *manager key* limit is not its contract.
    // Match TerrainScene's short-path load limit, retaining ASCII validation.
    std::wstring short_name(32768,L'\0');
    const auto count=GetShortPathNameW(file.c_str(),short_name.data(),static_cast<DWORD>(short_name.size()));
    if(count&&count<short_name.size())short_name.resize(count);else short_name=file.wstring();
    return !short_name.empty()&&short_name.size()<=190&&std::all_of(short_name.begin(),short_name.end(),
        [](wchar_t c){return c>=0x20&&c<=0x7e;});
}

std::uint64_t next(std::uint64_t& state) noexcept {
    auto x = (state += 0x9e3779b97f4a7c15ull);
    x = (x ^ (x >> 30)) * 0xbf58476d1ce4e5b9ull;
    x = (x ^ (x >> 27)) * 0x94d049bb133111ebull;
    return x ^ (x >> 31);
}
thread_local std::uint64_t random_state{};
float random_real(float low, float high) noexcept {
    const auto unit = static_cast<float>(next(random_state) >> 40) / 16777216.0f;
    return low + (high - low) * unit;
}
std::uint32_t random_integer(std::uint32_t count) noexcept {
    return count ? static_cast<std::uint32_t>(next(random_state) % count) : 0;
}

std::uint8_t era_value(std::wstring era) {
    std::transform(era.begin(), era.end(), era.begin(), [](wchar_t c) {
        return c >= L'A' && c <= L'Z' ? static_cast<wchar_t>(c + L'a' - L'A') : c;
    });
    if (era == L"default") return 0;
    if (era == L"old") return 1;
    if (era == L"mid") return 2;
    if (era == L"late") return 3;
    throw std::invalid_argument("Citizen preview era must be default, old, mid or late");
}
} // namespace

struct CitizenPreviewCatalogue::Impl {
    struct Model {
        fs::path mesh;
        std::vector<std::string> bones;
        std::vector<fs::path> skins;
    };
    struct Clip {
        fs::path path;
        std::vector<std::string> tracks;
        std::map<std::uint32_t,bool> fits;
    };
    struct PathLess {
        bool operator()(const fs::path& a, const fs::path& b) const noexcept {
            return CompareStringOrdinal(a.c_str(),-1,b.c_str(),-1,TRUE) == CSTR_LESS_THAN;
        }
    };
    fs::path media, world, local;
    looks::Data data;
    std::vector<std::string> messages;
    std::vector<Model> models;
    std::map<fs::path,std::uint32_t,PathLess> model_paths;
    std::map<const looks::FileRef*, fs::path> materials;
    std::map<std::wstring, bool> material_validity;
    mutable std::mutex clip_mutex;
    mutable std::map<const looks::FileRef*,Clip> clips;

    fs::path physical(const looks::FileRef& file) const {
        fs::path root;
        switch (file.location) {
        case looks::Location::Native: root = media; break;
        case looks::Location::Local: root = local; break;
        case looks::Location::Folder: root = world / fs::path(file.folder); break;
        }
        const auto path = (root / fs::path(file.path)).lexically_normal();
        // Core validates the spelling; canonical containment also excludes a
        // link that resolves outside the declared asset root.
        if (!within(path, root) || !fs::is_regular_file(path) || !engine_safe(path, media)) return {};
        return path;
    }

    bool valid_material(const fs::path& path) {
        if (const auto found = material_validity.find(path.wstring()); found != material_validity.end())
            return found->second;
        bool valid = true;
        try {
            if (!assets::HasExtension(path.string(), ".dds")) {
                // Same native whitespace-token scan used by road_preview's
                // optional examples. $TEXTURE_MTL is material-relative;
                // $TEXTURE/$TEXTURECUBE are media-root-relative. Unlike Core's
                // full staging service this adapter never creates asset files.
                std::istringstream tokens(read(path, 4u << 20));
                std::string token;
                std::vector<std::pair<std::string, bool>> references;
                int submaterials = 0;
                while (tokens >> token) {
                    if (token == "$END") break;
                    if (token.size() >= 128) { valid = false; break; }
                    if (token == "$SUBMATERIAL") {
                        if (!(tokens >> token) || token.size() >= 128) { valid = false; break; }
                        ++submaterials;
                        continue;
                    }
                    const bool relative = token == "$TEXTURE_MTL" || token == "$TEXTURE_NOMIP_MTL";
                    const bool rooted = token == "$TEXTURE" || token == "$TEXTURE_NOMIP" || token == "$TEXTURECUBE";
                    if (!relative && !rooted) continue;
                    std::string slot, texture;
                    if (!(tokens >> slot >> texture) || slot.size() >= 128 || texture.size() >= 128) { valid = false; break; }
                    references.emplace_back(texture, relative);
                }
                valid = valid && submaterials > 0;
                const auto check = [&](const std::string& texture, const fs::path& owner) {
                    const fs::path relative(texture);
                    const auto physical_texture = (owner / relative).lexically_normal();
                    return !relative.has_root_path() && within(physical_texture, owner) &&
                        fs::is_regular_file(physical_texture) && engine_safe(physical_texture, media);
                };
                for (const auto& [texture, relative] : references)
                    valid = valid && check(texture, relative ? path.parent_path() : media);
            }
        } catch (...) { valid = false; }
        material_validity.emplace(path.wstring(), valid);
        if (!valid) messages.push_back("Citizen preview material or texture dependency unavailable: " + path.string());
        return valid;
    }

    static bool model_available(const void* context, std::uint32_t index) noexcept {
        const auto& self = *static_cast<const Impl*>(context);
        return index < self.models.size() && !self.models[index].mesh.empty();
    }
    static bool material_available(const void* context, const looks::FileRef& file) noexcept {
        return static_cast<const Impl*>(context)->materials.contains(&file);
    }

    fs::path first_clip(std::uint32_t model, const looks::ClipCandidates& candidates) const {
        // The parsed catalogue owns each FileRef, including references shared through
        // clipOwner. Read tracks on first use and check each distinct skeleton once.
        const std::lock_guard lock(clip_mutex);
        for (const auto* file : candidates.files) {
            if (!file) continue;
            auto [entry,added] = clips.try_emplace(file);
            auto& clip = entry->second;
            if (added) {
                auto path = physical(*file);
                std::uint32_t frames{};
                if (!path.empty() && rig::ReadClipTracks(path,clip.tracks,frames)) clip.path = std::move(path);
            }
            if (clip.path.empty()) continue;
            auto [fit,unchecked] = clip.fits.try_emplace(model,false);
            if (unchecked) fit->second = rig::Fits(models[model].bones,clip.tracks);
            if (fit->second) return clip.path;
        }
        return {};
    }

    std::optional<CitizenPreviewLook> named(std::uint32_t index, std::uint64_t seed) const {
        if (!model_available(this,index)) return std::nullopt;
        const auto& model = models[index];
        CitizenPreviewLook look;
        look.mesh_path = model.mesh;
        look.model_id = data.models[index].id;
        if (!model.skins.empty()) look.material_path = model.skins[next(seed) % model.skins.size()];
        if (const auto* walk = looks::FindPurpose(data,"walk"))
            look.walk_clip_path = first_clip(index,looks::ClipsFor(data,index,*walk,nullptr));
        if (const auto* idle = looks::FindPurpose(data,"idle"))
            look.idle_clip_path = first_clip(index,looks::ClipsFor(data,index,*idle,nullptr));
        return look;
    }
};

CitizenPreviewCatalogue::CitizenPreviewCatalogue(const fs::path& media_root, const fs::path& worldoverhaul_root,
    const fs::path& source_file) : impl_(std::make_shared<Impl>()) {
    auto& self = *impl_;
    try {
        self.media = fs::absolute(media_root).lexically_normal();
        self.world = fs::absolute(worldoverhaul_root).lexically_normal();
        self.local = self.world / "vfx/core/citizens";
        const auto source = source_file.empty() ? self.local / "citizens.json" : fs::absolute(source_file);
        auto text = read(source, looks::MaxFileBytes);
        if (text.starts_with("\xef\xbb\xbf")) text.erase(0, 3);
        auto* previous = parse_messages;
        parse_messages = &self.messages;
        self.data = looks::Parse(text, {.log = capture});
        parse_messages = previous;
        if (!self.data.usable) {
            self.messages.push_back("Citizen preview catalogue has no usable root look: " + source.string());
            return;
        }
        self.models.resize(self.data.models.size());
        for (std::size_t i = 0; i < self.data.models.size(); ++i) {
            auto path = self.physical(self.data.models[i].mesh);
            auto& model = self.models[i];
            if (!path.empty() && rig::ReadMeshBones(path,model.bones)) {
                model.mesh = std::move(path);
                self.model_paths.emplace(model.mesh,static_cast<std::uint32_t>(i));
                self.model_paths.emplace(fs::weakly_canonical(model.mesh),static_cast<std::uint32_t>(i));
            } else self.messages.push_back("Citizen preview mesh unavailable: " + self.data.models[i].mesh.path);
        }
        // FileRefs belong to immutable parsed nodes and remain stable for the
        // lifetime of this adapter. Core's availability callbacks skip missing
        // looks and retain its deepest-usable-node fallback semantics.
        for (const auto& node : self.data.nodes) for (const auto& outfit : node.looks)
            for (const auto& file : outfit.materials) {
                auto path = self.physical(file);
                if (!path.empty() && self.valid_material(path)) {
                    if (outfit.model < self.models.size() && assets::HasExtension(file.path,".mtl")) {
                        auto& skins = self.models[outfit.model].skins;
                        if (std::ranges::find(skins,path) == skins.end()) skins.push_back(path);
                    }
                    self.materials.emplace(&file,std::move(path));
                } else if (path.empty()) self.messages.push_back("Citizen preview material unavailable: " + file.path);
            }
    } catch (const std::exception& error) {
        self.data.usable = false;
        self.messages.push_back(std::string("Citizen preview catalogue: ") + error.what());
    }
}

bool CitizenPreviewCatalogue::usable() const noexcept { return impl_ && impl_->data.usable; }
const std::vector<std::string>& CitizenPreviewCatalogue::diagnostics() const noexcept { return impl_->messages; }
std::size_t CitizenPreviewCatalogue::diagnostic_count() const noexcept { return impl_->messages.size(); }

std::optional<CitizenPreviewLook> CitizenPreviewCatalogue::select(const std::wstring& era, int season,
    std::uint64_t stable_seed, bool resolve_clips) const noexcept {
    try {
        if (!usable() || season < 1 || season > 3) return std::nullopt;
        const auto& self = *impl_;
        looks::Facts facts;
        facts.era = era_value(era);
        facts.season = static_cast<std::uint8_t>(season);
        facts.temperature = season == 3 ? -5.0f : season == 2 ? 8.0f : 18.0f;
        // Fixed identities: the same person changes clothes, not age or sex,
        // when the viewing season or era changes.
        auto identity = stable_seed;
        facts.female = (next(identity) & 1) != 0;
        const auto age_group = next(identity) % 6;
        facts.age = age_group == 0 ? 8.0f : age_group == 1 ? 67.0f : 23.0f + static_cast<float>(next(identity) % 32);
        facts.education = next(identity) % 3 == 0 ? 2.0f : 1.0f;
        facts.workplaceType = -1;
        facts.wet = false;
        const auto* purpose = looks::FindPurpose(self.data, "walk");
        if (!purpose) return std::nullopt;
        looks::CitizenLook state;
        const auto previous = random_state;
        random_state = stable_seed;
        const auto pick = looks::Choose(self.data, *purpose, facts, 0, state,
            {random_real, random_integer}, {&self, Impl::model_available, Impl::material_available});
        random_state = previous;
        if (pick.model >= self.models.size() || !pick.material) return std::nullopt;
        const auto material = self.materials.find(pick.material);
        if (material == self.materials.end()) return std::nullopt;
        CitizenPreviewLook look{self.models[pick.model].mesh, material->second, self.data.models[pick.model].id,
            0.1f, assets::HasExtension(material->second.string(), ".dds")};
        if (!resolve_clips) return look; // Static road crowds need no NAF reads.
        look.walk_clip_path = self.first_clip(pick.model,pick.clips);
        if (const auto* idle = looks::FindPurpose(self.data, "idle")) {
            const auto idle_path = looks::ResolvePurpose(self.data, *idle, facts, nullptr);
            const auto* path_clip = looks::DeepestClip(self.data, idle_path);
            look.idle_clip_path = self.first_clip(pick.model,looks::ClipsFor(self.data, pick.model, *idle, path_clip));
        }
        return look;
    } catch (...) { return std::nullopt; }
}

std::optional<CitizenPreviewLook> CitizenPreviewCatalogue::named(const std::string& id, std::uint64_t seed) const noexcept {
    try {
        if (!usable()) return std::nullopt;
        return impl_->named(looks::FindModel(impl_->data,id),seed);
    } catch (...) { return std::nullopt; }
}

std::optional<CitizenPreviewLook> CitizenPreviewCatalogue::named(const char* id, std::uint64_t seed) const noexcept {
    try {
        if (!id) return std::nullopt;
        return named(std::string(id),seed);
    } catch (...) { return std::nullopt; }
}

std::optional<CitizenPreviewLook> CitizenPreviewCatalogue::named(const fs::path& mesh, std::uint64_t seed) const noexcept {
    try {
        if (!usable() || mesh.empty()) return std::nullopt;
        const auto path = (impl_->media / mesh).lexically_normal();
        const auto& paths = impl_->model_paths;
        auto found = paths.find(path);
        if (found == paths.end()) found = paths.find(fs::weakly_canonical(path));
        if (found == paths.end()) return std::nullopt;
        return impl_->named(found->second,seed);
    } catch (...) { return std::nullopt; }
}
} // namespace native_viewer
