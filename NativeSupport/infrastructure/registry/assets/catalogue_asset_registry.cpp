#include "registry/assets/catalogue_asset_registry.h"
#include "registry/assets/dds_dimensions.h"
#include <Windows.h>
#include <algorithm>
#include <array>
#include <atomic>
#include <charconv>
#include <cmath>
#include <fstream>
#include <iomanip>
#include <iterator>
#include <limits>
#include <set>
#include <sstream>
#include <stdexcept>

namespace wo_infrastructure::registry
{
namespace
{
using Json = CatalogueJson;
std::atomic<std::shared_ptr<const CatalogueAssetRegistry>> published;
std::wstring Lower(std::wstring value)
{
    for (auto &c : value)
        if (c >= L'A' && c <= L'Z')
            c += L'a' - L'A';
    return value;
}
bool IsPropMeshFamily(std::wstring_view family)
{
    return family == L"props" || family == L"tree_holes";
}
bool IsRailAssetFamily(std::wstring_view family)
{
    return family == L"ballast" || family == L"rail_materials" ||
           family == L"sleeper_models" || family == L"sleeper_materials" || family == L"rail_wires";
}
bool IsPoleAssetFamily(std::wstring_view family)
{
    return family == L"tram_poles" || family == L"trolley_poles" || family == L"rail_catenary";
}
std::wstring Decode(std::string_view bytes)
{
    if (bytes.empty())
        return {};
    const int n = MultiByteToWideChar(CP_UTF8, MB_ERR_INVALID_CHARS, bytes.data(),
                                      static_cast<int>(bytes.size()), nullptr, 0);
    if (!n)
        throw std::runtime_error("invalid UTF-8");
    std::wstring out(n, L'\0');
    MultiByteToWideChar(CP_UTF8, MB_ERR_INVALID_CHARS, bytes.data(), static_cast<int>(bytes.size()),
                        out.data(), n);
    return out;
}
std::string Encode(std::wstring_view text)
{
    if (text.empty())
        return {};
    const int n = WideCharToMultiByte(CP_UTF8, WC_ERR_INVALID_CHARS, text.data(),
                                      static_cast<int>(text.size()), nullptr, 0, nullptr, nullptr);
    if (!n)
        throw std::runtime_error("invalid UTF-16");
    std::string out(n, '\0');
    WideCharToMultiByte(CP_UTF8, WC_ERR_INVALID_CHARS, text.data(), static_cast<int>(text.size()), out.data(),
                        n, nullptr, nullptr);
    return out;
}
std::shared_ptr<const std::vector<std::byte>> Bytes(const fs::path &path,
                                                    std::uintmax_t limit = 512ull * 1024 * 1024)
{
    const auto length = fs::file_size(path);
    if (!length || length > limit)
        throw std::runtime_error("empty or oversized file: " + Encode(path.wstring()));
    auto bytes = std::make_shared<std::vector<std::byte>>(static_cast<std::size_t>(length));
    std::ifstream in(path, std::ios::binary);
    in.read(reinterpret_cast<char *>(bytes->data()), static_cast<std::streamsize>(length));
    if (!in)
        throw std::runtime_error("unreadable file: " + Encode(path.wstring()));
    return bytes;
}
std::wstring Text(const fs::path &path)
{
    const auto bytes = Bytes(path, 16 * 1024 * 1024);
    auto value = Decode({reinterpret_cast<const char *>(bytes->data()), bytes->size()});
    if (!value.empty() && value.front() == 0xfeff)
        value.erase(0, 1);
    return value;
}
class JsonParser
{
    std::wstring text_;
    std::size_t at_{};
    [[noreturn]] void Fail() const
    {
        throw std::runtime_error("malformed JSON at character " + std::to_string(at_));
    }
    void Space()
    {
        while (at_ < text_.size() &&
               (text_[at_] == L' ' || text_[at_] == L'\n' || text_[at_] == L'\r' || text_[at_] == L'\t'))
            ++at_;
    }
    bool Take(wchar_t c)
    {
        Space();
        if (at_ < text_.size() && text_[at_] == c)
        {
            ++at_;
            return true;
        }
        return false;
    }
    unsigned Hex()
    {
        unsigned value{};
        for (int i = 0; i < 4; ++i)
        {
            if (at_ == text_.size())
                Fail();
            const auto c = text_[at_++];
            value *= 16;
            if (c >= L'0' && c <= L'9')
                value += c - L'0';
            else if (c >= L'a' && c <= L'f')
                value += c - L'a' + 10;
            else if (c >= L'A' && c <= L'F')
                value += c - L'A' + 10;
            else
                Fail();
        }
        return value;
    }
    std::wstring String()
    {
        if (!Take(L'"'))
            Fail();
        std::wstring result;
        while (at_ < text_.size())
        {
            auto c = text_[at_++];
            if (c == L'"')
                return result;
            if (c < 0x20)
                Fail();
            if (c == L'\\')
            {
                if (at_ == text_.size())
                    Fail();
                c = text_[at_++];
                switch (c)
                {
                case L'"':
                case L'\\':
                case L'/':
                    result += c;
                    break;
                case L'b':
                    result += L'\b';
                    break;
                case L'f':
                    result += L'\f';
                    break;
                case L'n':
                    result += L'\n';
                    break;
                case L'r':
                    result += L'\r';
                    break;
                case L't':
                    result += L'\t';
                    break;
                case L'u': {
                    auto unit = Hex();
                    if (unit >= 0xd800 && unit <= 0xdbff)
                    {
                        result += static_cast<wchar_t>(unit);
                        if (at_ + 2 > text_.size() || text_[at_++] != L'\\' || text_[at_++] != L'u')
                            Fail();
                        unit = Hex();
                        if (unit < 0xdc00 || unit > 0xdfff)
                            Fail();
                    }
                    else if (unit >= 0xdc00 && unit <= 0xdfff)
                        Fail();
                    result += static_cast<wchar_t>(unit);
                    break;
                }
                default:
                    Fail();
                }
            }
            else
                result += c;
        }
        Fail();
    }
    Json Value(unsigned depth)
    {
        if (depth > 128)
            Fail();
        Space();
        if (at_ == text_.size())
            Fail();
        Json out;
        if (text_[at_] == L'"')
        {
            out.kind = Json::Kind::String;
            out.text = String();
            return out;
        }
        if (Take(L'{'))
        {
            out.kind = Json::Kind::Object;
            if (Take(L'}'))
                return out;
            do
            {
                auto key = String();
                if (!Take(L':'))
                    Fail();
                if (!out.object.emplace(std::move(key), Value(depth + 1)).second)
                    Fail();
                if (Take(L'}'))
                    return out;
            } while (Take(L','));
            Fail();
        }
        if (Take(L'['))
        {
            out.kind = Json::Kind::Array;
            if (Take(L']'))
                return out;
            do
            {
                out.array.push_back(Value(depth + 1));
                if (Take(L']'))
                    return out;
            } while (Take(L','));
            Fail();
        }
        for (const auto literal : {L"null", L"true", L"false"})
        {
            const std::wstring_view word(literal);
            if (text_.compare(at_, word.size(), word) == 0)
            {
                at_ += word.size();
                if (word != L"null")
                {
                    out.kind = Json::Kind::Boolean;
                    out.boolean = word == L"true";
                }
                return out;
            }
        }
        const auto begin = at_;
        if (text_[at_] == L'-')
            ++at_;
        const auto digit = [&] { return at_ < text_.size() && text_[at_] >= L'0' && text_[at_] <= L'9'; };
        if (!digit())
            Fail();
        if (text_[at_] == L'0')
            ++at_;
        else
            while (digit())
                ++at_;
        if (at_ < text_.size() && text_[at_] == L'.')
        {
            ++at_;
            if (!digit())
                Fail();
            while (digit())
                ++at_;
        }
        if (at_ < text_.size() && (text_[at_] == L'e' || text_[at_] == L'E'))
        {
            ++at_;
            if (at_ < text_.size() && (text_[at_] == L'+' || text_[at_] == L'-'))
                ++at_;
            if (!digit())
                Fail();
            while (digit())
                ++at_;
        }
        out.kind = Json::Kind::Number;
        out.text = text_.substr(begin, at_ - begin);
        const auto number = Encode(out.text);
        const auto parsed = std::from_chars(number.data(), number.data() + number.size(), out.number);
        // Retain valid JSON numeric spelling even outside double range. Typed
        // resource fields reject it; descriptive dimensions degrade locally.
        if (parsed.ec == std::errc::result_out_of_range)
            out.number = number.starts_with('-') ? -std::numeric_limits<double>::infinity()
                                                : std::numeric_limits<double>::infinity();
        else if (parsed.ec != std::errc{} || parsed.ptr != number.data() + number.size())
            Fail();
        return out;
    }

  public:
    explicit JsonParser(std::wstring text) : text_(std::move(text))
    {
    }
    Json Parse()
    {
        auto out = Value(0);
        Space();
        if (at_ != text_.size())
            Fail();
        return out;
    }
};
void WriteJson(std::ostream &out, const Json &value)
{
    const auto quote = [&](std::wstring_view text) {
        out << '"';
        for (const auto c : Encode(text))
        {
            const auto u = static_cast<unsigned char>(c);
            if (c == '"' || c == '\\')
                out << '\\' << c;
            else if (u < 32)
                out << "\\u00" << std::hex << std::setw(2) << std::setfill('0') << static_cast<unsigned>(u)
                    << std::dec;
            else
                out << c;
        }
        out << '"';
    };
    switch (value.kind)
    {
    case Json::Kind::Null:
        out << "null";
        break;
    case Json::Kind::Boolean:
        out << (value.boolean ? "true" : "false");
        break;
    case Json::Kind::Number:
        out << Encode(value.text);
        break;
    case Json::Kind::String:
        quote(value.text);
        break;
    case Json::Kind::Array:
        out << '[';
        for (std::size_t i = 0; i < value.array.size(); ++i)
        {
            if (i)
                out << ',';
            WriteJson(out, value.array[i]);
        }
        out << ']';
        break;
    case Json::Kind::Object:
        out << '{';
        {
            bool first = true;
            for (const auto &[key, item] : value.object)
            {
                if (!first)
                    out << ',';
                first = false;
                quote(key);
                out << ':';
                WriteJson(out, item);
            }
        }
        out << '}';
        break;
    }
}
std::wstring String(const Json &value, std::wstring_view key)
{
    const auto *item = value.Find(key);
    if (!item)
        return {};
    if (item->kind != Json::Kind::String)
        throw std::runtime_error("expected string: " + Encode(key));
    return item->text;
}
// Merge role objects, but replace individual resource descriptors as units: an
// override using "file" must not retain the base descriptor's "material" key.
Json WithAppearance(Json base, const Json &override)
{
    if (override.kind != Json::Kind::Object)
        throw std::runtime_error("appearance must be object");
    for (const auto &[key, value] : override.object)
    {
        if ((key == L"materials" || key == L"models") && value.kind == Json::Kind::Object)
        {
            auto &roles = base.object[key];
            if (roles.kind != Json::Kind::Object)
                roles = Json{Json::Kind::Object};
            for (const auto &[role, resource] : value.object)
                roles.object[role] = resource;
        }
        else
            base.object[key] = value;
    }
    return base;
}
void TextureDimensions(LoadedAsset &asset)
{
    // DDS validation/upload belongs to the native adapter. Read only dimensions
    // here so MTL surfaces have the same texture-repeat metadata as direct DDS.
    if (!asset.bytes)
        return;
    const auto dimensions = ReadDdsDimensions(*asset.bytes);
    asset.textureWidth = dimensions.width;
    asset.textureHeight = dimensions.height;
}
bool Within(const fs::path &root, const fs::path &path)
{
    const auto relative = path.lexically_relative(root);
    return !relative.empty() && !relative.is_absolute() && *relative.begin() != L"..";
}
fs::path Scoped(const fs::path &root, const std::wstring &name, bool directory = false)
{
    const fs::path relative(name);
    if (name.empty() || relative.is_absolute() || relative.has_root_name())
        throw std::runtime_error("empty/absolute asset path");
    const auto base = fs::weakly_canonical(root);
    const auto path = fs::weakly_canonical(base / relative);
    if (!Within(base, path) || (directory ? !fs::is_directory(path) : !fs::is_regular_file(path)))
        throw std::runtime_error("missing or escaping asset: " + Encode(path.wstring()));
    return path;
}
std::wstring Join(std::wstring_view prefix, std::wstring_view role)
{
    return prefix.empty() ? std::wstring(role) : std::wstring(prefix) + L"/" + std::wstring(role);
}
} // namespace

std::shared_ptr<const CatalogueAssetRegistry> GetCatalogueAssetRegistry() noexcept
{
    return published.load(std::memory_order_acquire);
}
void PublishCatalogueAssetRegistry(std::shared_ptr<const CatalogueAssetRegistry> registry) noexcept
{
    published.store(std::move(registry), std::memory_order_release);
}
void ClearCatalogueAssetRegistry() noexcept
{
    published.store({}, std::memory_order_release);
}

// Builder deliberately owns no C3D service: every resource passes through the
// same generation adapter as legacy assets, with independent logical owners.
struct CatalogueRegistryBuilder
{
    const RegistryBuildPaths &paths;
    const RegistryNativeAssetLoader &loader;
    std::wstring requestedEra;
    CatalogueSetSelection selectedSets;
    fs::path stagedJunctionCatalogue;
    const CataloguePreviewFiles& previewFiles;
    fs::path activeSourceGroup, activeDraftGroup;
    CatalogueAssetBuildResult result;
    std::shared_ptr<CatalogueAssetRegistry> registry = std::make_shared<CatalogueAssetRegistry>();
    std::set<std::pair<std::wstring, std::wstring>> declaredIds;
    std::map<std::pair<std::wstring, std::uint64_t>, std::wstring> localIds;
    struct Binding
    {
        enum class Kind
        {
            Mesh,
            Material,
            Texture
        } kind;
        std::wstring role, assetRole;
    };
    struct EraBuild
    {
        std::vector<LoadedAsset> assets;
        std::vector<Binding> bindings;
    };
    void Issue(const fs::path &file, std::wstring message,
               RegistryIssueSeverity severity = RegistryIssueSeverity::Error)
    {
        registry->issues_.push_back({file, 0, message, severity});
        result.issues.push_back({file, 0, std::move(message), severity});
    }
    static void AppendReason(std::wstring &destination, const fs::path &file, std::wstring_view message)
    {
        const auto detail = file.wstring() + L" -> " + std::wstring(message);
        if (destination.find(detail) == std::wstring::npos)
        {
            if (!destination.empty())
                destination += L"; ";
            destination += detail;
        }
    }
    void Reject(const fs::path &file, const std::wstring &family, const std::wstring &id,
                const std::wstring &appearance, std::wstring message)
    {
        AppendReason(registry->unavailableReasons_[{Lower(family), Lower(id), Lower(appearance)}],
                     file, message);
        Issue(file, std::move(message));
    }
    void RejectFamily(const fs::path &file, const std::wstring &family, std::wstring message)
    {
        AppendReason(registry->familyFailures_[Lower(family)], file, message);
        Issue(file, std::move(message));
    }
    fs::path ResourcePath(const fs::path& directory, const std::wstring& name)
    {
        if (!activeDraftGroup.empty() && Within(activeSourceGroup, directory)) {
            const auto draftDirectory = activeDraftGroup / directory.lexically_relative(activeSourceGroup);
            const fs::path relative(name);
            const auto draft = fs::weakly_canonical(draftDirectory / relative);
            if (!relative.is_absolute() && !relative.has_root_name() &&
                Within(fs::weakly_canonical(draftDirectory), draft) && fs::is_regular_file(draft))
                return draft;
        }
        if (!activeDraftGroup.empty() && Within(activeDraftGroup, directory)) {
            const auto relative = directory.lexically_relative(activeDraftGroup);
            if (!fs::is_regular_file(directory / name))
                return Scoped(activeSourceGroup / relative, name);
        }
        return Scoped(directory, name);
    }
    LoadedAsset Asset(AssetKind kind, std::wstring role, const fs::path &directory, const std::wstring &name,
                      bool create = true)
    {
        try
        {
            return CheckedAsset(kind, role, directory, name, create);
        }
        catch (const std::exception &error)
        {
            throw std::runtime_error(Encode(role) + " -> " + Encode(name) + " -> " + error.what());
        }
    }
    LoadedAsset CheckedAsset(AssetKind kind, std::wstring role, const fs::path &directory,
                             const std::wstring &name, bool create)
    {
        const auto path = ResourcePath(directory, name);
        const auto ext = Lower(path.extension().wstring());
        const bool valid = kind == AssetKind::Mesh       ? ext == L".nmf"
                           : kind == AssetKind::Material ? ext == L".mtl"
                           : kind == AssetKind::Icon     ? (ext == L".png" || ext == L".dds")
                                                         : ext == L".dds";
        if (!valid)
            throw std::runtime_error("wrong asset extension: " + Encode(path.wstring()));
        auto relative = path.lexically_relative(fs::weakly_canonical(paths.mediaRoot));
        if (relative.empty() || relative.is_absolute()) {
            if (activeDraftGroup.empty() || !Within(activeDraftGroup, path))
                throw std::runtime_error("nonrelative C3D path");
            relative = path; // Offline C3D descriptors use the absolute path.
        }
        LoadedAsset asset{kind, std::move(role), name, path, relative, Bytes(path), true, create, nullptr};
        if (ext == L".dds")
            TextureDimensions(asset);
        return asset;
    }
    // The MTL consumed by C3D owns appearance. Validate every submaterial and
    // entry-local dependency without maintaining a second JSON definition.
    std::vector<std::wstring> Material(EraBuild &build, const fs::path &directory, const std::wstring &name,
                                       const std::wstring &role, bool create)
    {
        try
        {
            return CheckedMaterial(build, directory, name, role, create);
        }
        catch (const std::exception &error)
        {
            throw std::runtime_error(Encode(role) + " -> " + Encode(name) + " -> " + error.what());
        }
    }
    std::vector<std::wstring> CheckedMaterial(EraBuild &build, const fs::path &directory,
                                              const std::wstring &name, const std::wstring &role,
                                              bool create)
    {
        auto material = Asset(AssetKind::Material, role, directory, name, create);
        const auto exported = Text(material.absolutePath);
        std::wistringstream input(exported);
        std::wstring line;
        bool active = false, ended = false;
        std::array<bool, 3> slots{};
        std::vector<std::wstring> textures;
        const auto finish = [&] {
            if (active && (!slots[0] || !slots[1] || !slots[2]))
                throw std::runtime_error("material requires texture slots 0,1,2: " + Encode(name));
        };
        while (std::getline(input, line))
        {
            const auto comment = line.find(L"//");
            if (comment != std::wstring::npos)
                line.resize(comment);
            std::wistringstream row(line);
            std::wstring token;
            row >> token;
            if (token.empty() || token.front() == L'#')
                continue;
            if (token == L"$SUBMATERIAL")
            {
                finish();
                std::wstring sub, extra;
                if (!(row >> sub) || (row >> extra) || ended)
                    throw std::runtime_error("malformed submaterial");
                active = true;
                slots = {};
                textures.resize(textures.size() + 3);
            }
            else if (token == L"$END")
            {
                std::wstring extra;
                if ((row >> extra) || !active)
                    throw std::runtime_error("malformed material END");
                finish();
                ended = true;
                active = false;
            }
            else if (token == L"$TEXTURE_MTL" || token == L"$TEXTURE_NOMIP_MTL")
            {
                int slot;
                std::wstring texture, extra;
                if (!active || !(row >> slot >> texture) || (row >> extra) || slot < 0 || slot > 2 ||
                    slots[slot])
                    throw std::runtime_error("malformed material texture slot");
                slots[slot] = true;
                const auto index = textures.size() - 3 + static_cast<std::size_t>(slot);
                auto dependency = Asset(AssetKind::Texture, role + L"/dependency/" + std::to_wstring(index),
                                        material.absolutePath.parent_path(), texture, false);
                dependency.runtimeResource = false;
                if (index == 0)
                {
                    material.textureWidth = dependency.textureWidth;
                    material.textureHeight = dependency.textureHeight;
                }
                build.assets.push_back(std::move(dependency));
                textures[index] = texture;
            }
            else if (token == L"$DIFFUSECOLOR" || token == L"$SPECULARCOLOR" || token == L"$AMBIENTCOLOR" ||
                     token == L"$SPECULARPOWER")
            {
                if (!active)
                    throw std::runtime_error("material parameter outside submaterial");
                const int count = token == L"$SPECULARPOWER" ? 1 : 4;
                double value;
                for (int i = 0; i < count; ++i)
                    if (!(row >> value) || !std::isfinite(value))
                        throw std::runtime_error("malformed material parameter");
                std::wstring extra;
                if (row >> extra)
                    throw std::runtime_error("trailing material parameter");
            }
            else
                throw std::runtime_error("unsupported material directive: " + Encode(token));
        }
        finish();
        if (!ended)
            throw std::runtime_error("unterminated material: " + Encode(name));
        build.assets.push_back(std::move(material));
        return textures;
    }
    static std::wstring MaterialName(const Json *value)
    {
        if (!value)
            return {};
        if (value->kind == Json::Kind::String)
            return value->text;
        if (value->kind != Json::Kind::Object)
            throw std::runtime_error("invalid material record");
        auto name = String(*value, L"material");
        return name.empty() ? String(*value, L"file") : name;
    }
    void Mesh(EraBuild &build, const fs::path &directory, const std::wstring &role, const std::wstring &model,
              const std::wstring &material, bool mirror)
    {
        if (material.empty())
            throw std::runtime_error("mesh has no exact material: " + Encode(role));
        Material(build, directory, material, role + L"_MATERIAL", true);
        build.bindings.push_back({Binding::Kind::Material, role + L"_MATERIAL", role + L"_MATERIAL"});
        auto asset = Asset(AssetKind::Mesh, role + L"_MODEL", directory, model);
        asset.meshMirrorX = mirror;
        asset.meshMaterialObjectRole = role + L"_MATERIAL";
        build.assets.push_back(std::move(asset));
        build.bindings.push_back({Binding::Kind::Mesh, role, role + L"_MODEL"});
    }
    void Surface(EraBuild &build, const fs::path &directory, const std::wstring &role,
                 const std::wstring &file, bool rotate)
    {
        const bool mtl = Lower(fs::path(file).extension().wstring()) == L".mtl";
        std::vector<std::wstring> textures;
        if (mtl)
            textures = Material(build, directory, file, role, true);
        else
            build.assets.push_back(Asset(AssetKind::Texture, role, directory, file));
        build.bindings.push_back({Binding::Kind::Material, role, role});
        if (!rotate)
            return;
        const auto rotated = role + L"180";
        if (mtl)
        {
            Material(build, directory, file, rotated, true);
            if (textures.size() != 3)
                throw std::runtime_error("rotated surface requires one three-slot submaterial");
            for (std::size_t i = 0; i < 3; ++i)
            {
                auto texture = Asset(AssetKind::Texture, rotated + L"/slot" + std::to_wstring(i),
                                     ResourcePath(directory, file).parent_path(), textures[i]);
                texture.textureRotationDegrees = std::uint16_t{180};
                texture.textureMaterialOwnerRole = rotated;
                texture.textureMaterialSlot = static_cast<std::uint32_t>(i);
                build.assets.push_back(std::move(texture));
            }
        }
        else
        {
            auto texture = Asset(AssetKind::Texture, rotated, directory, file);
            texture.textureRotationDegrees = std::uint16_t{180};
            build.assets.push_back(std::move(texture));
        }
        build.bindings.push_back({Binding::Kind::Material, rotated, rotated});
    }
    void Texture(EraBuild &build, const fs::path &directory, const std::wstring &role,
                 const std::wstring &file)
    {
        auto asset = Asset(AssetKind::Icon, role, directory, file);
        build.assets.push_back(std::move(asset));
        build.bindings.push_back({Binding::Kind::Texture, role, role});
    }
    static bool Mirror(const Json &node)
    {
        const auto *options = node.Find(L"mesh_load");
        if (options && options->kind != Json::Kind::Object)
            throw std::runtime_error("mesh_load must be object");
        const auto *value = options ? options->Find(L"mirror_x") : nullptr;
        if (!value) value = node.Find(L"mirror_x");
        if (!value) return false;
        if (value->kind != Json::Kind::Boolean)
            throw std::runtime_error("mirror_x must be boolean");
        return value->boolean;
    }
    void AuxiliaryResources(EraBuild &build, const Json &node, const fs::path &directory,
                            const std::wstring &prefix)
    {
        // Listing images are validated filenames, never model decodes or GPU uploads.
        for (const auto *key : {L"preview", L"preview_top"})
            if (const auto value = String(node, key); !value.empty())
                ResourcePath(directory, value);
        const auto *textures = node.Find(L"textures");
        if (!textures) return;
        const auto dependency = [&](const Json &value, const std::wstring &role) {
            if (value.kind != Json::Kind::String)
                throw std::runtime_error("textures entries must be filenames");
            auto asset = Asset(AssetKind::Texture, Join(prefix, L"textures/" + role), directory, value.text, false);
            asset.runtimeResource = false;
            build.assets.push_back(std::move(asset));
        };
        if (textures->kind == Json::Kind::Array)
            for (std::size_t i = 0; i < textures->array.size(); ++i)
                dependency(textures->array[i], std::to_wstring(i));
        else if (textures->kind == Json::Kind::Object)
            for (const auto &[role, value] : textures->object) dependency(value, role);
        else throw std::runtime_error("textures must be an array or role object");
    }
    void Resources(EraBuild &build, const Json &node, const fs::path &directory, const std::wstring &prefix,
                   const std::wstring &family)
    {
        if (node.kind != Json::Kind::Object)
            throw std::runtime_error("resource payload must be an object");
        const bool mirror = Mirror(node);
        const auto *models = node.Find(L"models");
        const auto *materials = node.Find(L"materials");
        const auto common = MaterialName(node.Find(L"material"));
        if (materials && materials->kind != Json::Kind::Object)
            throw std::runtime_error("materials must be a role object");
        std::set<std::wstring> meshRoles;
        if (models)
        {
            if (models->kind != Json::Kind::Object)
                throw std::runtime_error("models must be a role object");
            for (const auto &[role, model] : models->object)
            {
                // Only declared model-role objects are resource containers.
                if (model.kind == Json::Kind::Object)
                    Resources(build, model, directory, Join(prefix, role), family);
                else
                {
                    if (model.kind != Json::Kind::String)
                        throw std::runtime_error("model role requires filename or model object");
                    const auto *material = materials ? materials->Find(role) : nullptr;
                    Mesh(build, directory, Join(prefix, role), model.text,
                         material ? MaterialName(material) : common, mirror);
                    if (material) AuxiliaryResources(build, *material, directory, Join(prefix, role + L"_MATERIAL"));
                }
                meshRoles.insert(role);
            }
        }
        const auto model = String(node, L"model");
        const auto *seasonalValue = IsPropMeshFamily(family) ? node.Find(L"seasonal") : nullptr;
        if (seasonalValue && seasonalValue->kind != Json::Kind::Boolean)
            throw std::runtime_error("seasonal must be boolean");
        const bool seasonal = seasonalValue && seasonalValue->boolean;
        if (seasonal)
        {
            if (model.empty()) throw std::runtime_error("seasonal prop requires model");
            const auto *variants = node.Find(L"material_variants");
            if (!variants || variants->kind != Json::Kind::Object)
                throw std::runtime_error("seasonal prop requires material_variants");
            auto mesh = Asset(AssetKind::Mesh, Join(prefix, L"model_MODEL"), directory, model);
            mesh.meshMirrorX = mirror;
            const std::array<std::wstring, 3> seasons{L"grow", L"harvest", L"winter"};
            for (std::size_t i = 0; i < seasons.size(); ++i)
            {
                const auto role = Join(prefix, L"material_variants/" + seasons[i]);
                const auto file = MaterialName(variants->Find(seasons[i]));
                if (file.empty()) throw std::runtime_error("missing seasonal material: " + Encode(seasons[i]));
                Material(build, directory, file, role, true);
                build.bindings.push_back({Binding::Kind::Material, role, role});
                mesh.seasonalMaterialRoles[i] = role;
            }
            // No normal material is authored or synthesized for seasonal props.
            build.assets.push_back(std::move(mesh));
            build.bindings.push_back({Binding::Kind::Mesh, Join(prefix, L"model"), Join(prefix, L"model_MODEL")});
        }
        else if (!model.empty())
            Mesh(build, directory, Join(prefix, L"model"), model, common, mirror);
        if (materials)
            for (const auto &[role, value] : materials->object)
                if (!meshRoles.contains(role))
                {
                    Surface(build, directory, Join(prefix, role), MaterialName(&value), false);
                    AuxiliaryResources(build, value, directory, Join(prefix, role));
                }
        if (!seasonal && model.empty() && (!models || models->object.empty()) && !common.empty())
            Surface(build, directory, Join(prefix, L"surface"), common,
                    family == L"surfaces" && prefix.empty());
        if (family == L"overlays")
        {
            const auto *textures = node.Find(L"textures");
            if (!textures || textures->kind != Json::Kind::Object)
                throw std::runtime_error("overlay textures must be a role object");
            for (const auto &[role, value] : textures->object)
            {
                if (value.kind != Json::Kind::String)
                    throw std::runtime_error("overlay texture requires filename");
                Surface(build, directory, Join(prefix, role), value.text, false);
            }
            if (const auto blueprint = String(node, L"blueprint_texture"); !blueprint.empty())
                Surface(build, directory, Join(prefix, L"blueprint/surface"), blueprint, false);
        }
        if (family == L"markings" || family == L"surfaces" || IsRailAssetFamily(family))
        {
            if (family == L"surfaces")
                for (const auto *role : {L"diffuse", L"bump", L"spec"})
                    if (const auto file = String(node, role); !file.empty())
                    {
                        auto asset = Asset(AssetKind::Texture, Join(prefix, role), directory, file, false);
                        asset.runtimeResource = false;
                        build.assets.push_back(std::move(asset));
                    }
            if (const auto texture = String(node, L"texture"); !texture.empty() && common.empty())
                Surface(build, directory, Join(prefix, L"surface"), texture,
                        family == L"surfaces" && prefix.empty());
            if (const auto *blueprint = node.Find(L"blueprint"))
            {
                if (blueprint->kind == Json::Kind::String)
                    Surface(build, directory, Join(prefix, L"blueprint/surface"), blueprint->text, false);
                else if (blueprint->kind == Json::Kind::Object)
                    Resources(build, *blueprint, directory, Join(prefix, L"blueprint"), family);
                else throw std::runtime_error("blueprint requires filename or resource object");
            }
        }
        // Icons are explicit runtime resources; previews remain listing metadata.
        if (const auto *icon = node.Find(L"icon"))
        {
            if (icon->kind == Json::Kind::String)
                Texture(build, directory, Join(prefix, L"icon"), icon->text);
            else if (icon->kind == Json::Kind::Object)
                for (const auto &[role, file] : icon->object)
                {
                    if (file.kind != Json::Kind::String) throw std::runtime_error("icon requires filename");
                    Texture(build, directory, Join(prefix, L"icon/" + role), file.text);
                }
            else throw std::runtime_error("icon requires filename or role object");
        }
        AuxiliaryResources(build, node, directory, prefix);
    }
    static std::wstring RequiredString(const Json &node, const wchar_t *key)
    {
        const auto value = String(node, key);
        if (value.empty()) throw std::runtime_error("missing equipment field: " + Encode(key));
        return value;
    }
    static float EquipmentNumber(const Json *value, const std::string &field)
    {
        if (!value || value->kind != Json::Kind::Number || !std::isfinite(value->number) ||
            std::abs(value->number) > (std::numeric_limits<float>::max)())
            throw std::runtime_error(field + " must be a finite float");
        return static_cast<float>(value->number);
    }
    static Float3 EquipmentVector(const Json *value, const std::string &field)
    {
        if (!value || value->kind != Json::Kind::Array || value->array.size() != 3)
            throw std::runtime_error(field + " must contain three coordinates");
        return {EquipmentNumber(&value->array[0], field + ".x"),
                EquipmentNumber(&value->array[1], field + ".y"),
                EquipmentNumber(&value->array[2], field + ".z")};
    }
    static float EquipmentGlow(const Json &metadata)
    {
        const auto glow = EquipmentNumber(metadata.Find(L"glow"), "glow");
        if (glow < 0) throw std::runtime_error("glow must be nonnegative");
        return glow;
    }
    std::vector<CatalogueSignalLight> SignalLights(EraBuild &build, const Json &metadata,
                                                  const fs::path &directory, bool crossing,
                                                  const std::wstring &prefix = {})
    {
        const auto *lights = metadata.Find(L"lights");
        if (crossing && !lights)
            return {};
        if (!lights || lights->kind != Json::Kind::Array || (!crossing && lights->array.empty()))
            throw std::runtime_error(crossing ? "lights must be an array" : "lights must be a nonempty array");
        std::vector<CatalogueSignalLight> parsedLights;
        for (std::size_t index = 0; index < lights->array.size(); ++index)
        {
            const auto &row = lights->array[index];
            const auto field = "lights[" + std::to_string(index) + "]";
            CatalogueSignalLight point;
            point.id = String(row, L"id");
            point.light = Lower(RequiredString(row, L"light"));
            point.offset = EquipmentVector(row.Find(L"offset"), field + ".offset");
            if (const auto *world = row.Find(L"world_offset_m"))
                point.worldOffsetMeters = EquipmentVector(world, field + ".world_offset_m");
            if (const auto *yaw = row.Find(crossing ? L"yaw" : L"yaw_radians"); yaw || crossing)
                point.yawRadians = EquipmentNumber(yaw, field + ".yaw_radians");
            if (const auto *phase = row.Find(L"flash_phase"); phase || crossing)
            {
                if (!phase || phase->kind != Json::Kind::Number || !std::isfinite(phase->number) ||
                    phase->number < 0 || phase->number > (std::numeric_limits<std::uint32_t>::max)() ||
                    std::floor(phase->number) != phase->number)
                    throw std::runtime_error(field + ".flash_phase must be a nonnegative 32-bit integer");
                point.flashPhase = static_cast<std::uint32_t>(phase->number);
            }
            const auto texture = RequiredString(row, L"emissive");
            if (Lower(fs::path(texture).extension().wstring()) != L".dds")
                throw std::runtime_error(field + ".emissive requires a DDS file");
            Texture(build, directory, Join(prefix, L"lights/" + std::to_wstring(index) + L"/emissive"), texture);
            parsedLights.push_back(std::move(point));
        }
        return parsedLights;
    }
    void EquipmentResources(EraBuild &build, CatalogueAssetEra &era,
                            const CatalogueAssetRecord &record, const Json &metadata)
    {
        const auto &directory = record.assetDirectory;
        if (record.family == L"junctions")
            JunctionResources(build, era, record, metadata);
        else if (IsPoleAssetFamily(record.family))
        {
            auto &pole = era.pole.emplace();
            if (const auto *height = metadata.Find(L"wire_height"))
            {
                pole.wireHeight = EquipmentNumber(height, "wire_height");
                if (*pole.wireHeight < 0) throw std::runtime_error("wire_height must be nonnegative");
            }
            pole.preview = String(metadata, L"preview");
            pole.previewTop = String(metadata, L"preview_top");
            if (const auto *wires = metadata.Find(L"wires"))
            {
                if (wires->kind != Json::Kind::Array) throw std::runtime_error("wires must be an array");
                std::set<std::wstring> names;
                for (std::size_t index = 0; index < wires->array.size(); ++index)
                {
                    const auto &row = wires->array[index];
                    CatalogueWireAttachment wire;
                    wire.wire = Lower(RequiredString(row, L"wire"));
                    if (!names.insert(wire.wire).second)
                        throw std::runtime_error("duplicate pole wire: " + Encode(wire.wire));
                    wire.offset = EquipmentVector(row.Find(L"offset"), "wires[" + std::to_string(index) + "].offset");
                    era.wireAttachments.push_back(wire.offset);
                    pole.wires.push_back(std::move(wire));
                }
            }
            Mesh(build, directory, L"pole", RequiredString(metadata, L"model"),
                 RequiredString(metadata, L"material"), Mirror(metadata));
        }
        else if (record.family == L"rail_signals")
        {
            for (const auto *name : {L"regular", L"chain"})
            {
                const auto *component = metadata.Find(name);
                if (!component || component->kind != Json::Kind::Object)
                    throw std::runtime_error("rail signal requires regular and chain objects");
                auto &signal = std::wstring_view(name) == L"regular" ? era.railSignal.emplace() : era.chainSignal.emplace();
                signal.mirrorX = Mirror(*component);
                signal.glow = EquipmentGlow(*component);
                signal.lights = SignalLights(build, *component, directory, false, name);
                if (const auto *support = component->Find(L"support"))
                {
                    if (support->kind != Json::Kind::Object)
                        throw std::runtime_error("support must be object");
                    signal.supportEmbeddedIn = String(*support, L"embedded_in");
                    if (const auto *required = support->Find(L"required"))
                    {
                        if (required->kind != Json::Kind::Boolean)
                            throw std::runtime_error("support.required must be boolean");
                        signal.supportRequired = required->boolean;
                    }
                }
                Mesh(build, directory, Join(name, L"model"), RequiredString(*component, L"model"),
                     RequiredString(*component, L"material"), signal.mirrorX);
                if (const auto *textures = component->Find(L"signal_textures"))
                {
                    if (textures->kind != Json::Kind::Object)
                        throw std::runtime_error("signal_textures must be object");
                    for (const auto &[color, file] : textures->object)
                    {
                        if (file.kind != Json::Kind::String)
                            throw std::runtime_error("signal texture requires filename");
                        Texture(build, directory, Join(name, L"signal_textures/" + color), file.text);
                    }
                }
                AuxiliaryResources(build, *component, directory, name);
            }
        }
        else if (record.family == L"rail_crossings")
        {
            auto &crossing = era.railCrossing.emplace();
            crossing.mirrorX = Mirror(metadata);
            crossing.glow = EquipmentGlow(metadata);
            const auto *barrier = metadata.Find(L"barrier");
            if (!barrier || barrier->kind != Json::Kind::Object)
                throw std::runtime_error("barrier must be a motion object");
            crossing.motion.pivot = EquipmentVector(barrier->Find(L"pivot"), "barrier.pivot");
            crossing.motion.axis = EquipmentVector(barrier->Find(L"axis"), "barrier.axis");
            const auto &axis = crossing.motion.axis;
            if (axis.x == 0 && axis.y == 0 && axis.z == 0)
                throw std::runtime_error("barrier.axis must be nonzero");
            crossing.motion.openAngleRadians = EquipmentNumber(barrier->Find(L"open_angle"), "barrier.open_angle");
            crossing.motion.closedAngleRadians = EquipmentNumber(barrier->Find(L"closed_angle"), "barrier.closed_angle");
            crossing.lights = SignalLights(build, metadata, directory, true);
            Mesh(build, directory, L"pole", RequiredString(metadata, L"pole_model"),
                 RequiredString(metadata, L"pole_material"), crossing.mirrorX);
            Mesh(build, directory, L"barrier", RequiredString(metadata, L"barrier_model"),
                 RequiredString(metadata, L"barrier_material"), crossing.mirrorX);
        }
        AuxiliaryResources(build, metadata, directory, L"");
    }
    std::vector<JunctionLightPoint> JunctionLights(EraBuild &build, const Json &metadata,
                                                   const fs::path &directory, const std::wstring &prefix)
    {
        const auto *lights = metadata.Find(L"lights");
        if (!lights || lights->kind != Json::Kind::Array || lights->array.empty())
            throw std::runtime_error("lights must be a nonempty array");
        std::vector<JunctionLightPoint> points;
        for (std::size_t index = 0; index < lights->array.size(); ++index)
        {
            const auto &row = lights->array[index];
            JunctionLightPoint point;
            point.id = String(row, L"id");
            point.face = String(row, L"face");
            point.light = Lower(RequiredString(row, L"light"));
            point.offset = EquipmentVector(row.Find(L"offset"), "junction light offset");
            if (const auto *rotation = row.Find(L"rotation"))
                point.rotationDegrees = EquipmentVector(rotation, "junction light rotation");
            const auto texture = RequiredString(row, L"emissive");
            if (Lower(fs::path(texture).extension().wstring()) != L".dds")
                throw std::runtime_error("emissive requires a DDS file");
            // Index identity preserves every face and every repeated phase.
            Texture(build, directory, Join(prefix, L"lights/" + std::to_wstring(index) + L"/emissive"), texture);
            points.push_back(std::move(point));
        }
        return points;
    }
    // Martijn 2026-11-18: pedestrian crossing signals are a sub entry of the junction
    // design, one selected design supplies lights, priority signs and crossing signals.
    // Strict when present: any failure rejects the era row (the default row is then tried).
    void CrossingResources(EraBuild &build, CatalogueAssetEra &era, const fs::path &directory,
                           const Json &metadata)
    {
        static const std::array<std::wstring_view, 4> groupNames{L"road_front", L"road_back", L"ped_left", L"ped_right"};
        if (metadata.kind != Json::Kind::Object)
            throw std::runtime_error("pedestrian_crossing must be an object");
        auto &crossing = era.pedestrianCrossing.emplace();
        crossing.glow = EquipmentGlow(metadata);
        crossing.lightOffsetOrigin = String(metadata, L"light_offset_origin");
        if (const auto *center = metadata.Find(L"light_model_center"))
            crossing.lightModelCenter = EquipmentVector(center, "light_model_center");
        const auto *groups = metadata.Find(L"lamp_groups");
        if (!groups || groups->kind != Json::Kind::Object || groups->object.size() != groupNames.size())
            throw std::runtime_error("lamp_groups must hold exactly road_front, road_back, ped_left and ped_right");
        for (std::size_t g = 0; g < groupNames.size(); ++g)
        {
            const auto *group = groups->Find(groupNames[g]);
            if (!group || group->kind != Json::Kind::Object)
                throw std::runtime_error("lamp_groups requires an object for every group");
            auto &out = crossing.groups[g];
            out.glow = group->Find(L"glow") ? EquipmentGlow(*group) : crossing.glow;
            if (const auto *size = group->Find(L"lens_size"))
            {
                const auto value = EquipmentNumber(size, "lens_size");
                if (!(value > 0)) throw std::runtime_error("lens_size must be positive");
                out.lensSize = value;
            }
        }
        crossing.lights = JunctionLights(build, metadata, directory, L"pedestrian_crossing");
        const auto &rows = metadata.Find(L"lights")->array;
        std::set<std::wstring> ids;
        std::array<std::set<std::wstring>, 4> phases;
        for (std::size_t index = 0; index < crossing.lights.size(); ++index)
        {
            const auto &point = crossing.lights[index];
            const auto name = RequiredString(rows[index], L"group");
            std::size_t g = groupNames.size();
            for (std::size_t k = 0; k < groupNames.size(); ++k)
                if (name == groupNames[k]) g = k;
            if (g == groupNames.size())
                throw std::runtime_error("pedestrian_crossing light group must be road_front, road_back, ped_left or ped_right");
            if (point.id.empty() || !ids.insert(point.id).second)
                throw std::runtime_error("pedestrian_crossing light id must be nonempty and unique");
            const bool pedestrian = g >= 2;
            if (point.light != L"wait" && point.light != L"go" && (pedestrian || point.light != L"pause"))
                throw std::runtime_error(pedestrian ? "pedestrian group light must be wait or go"
                                                    : "pedestrian_crossing light must be wait, pause or go");
            if (!phases[g].insert(point.light).second)
                throw std::runtime_error("pedestrian_crossing group repeats a phase");
            crossing.groups[g].lights.push_back(index);
        }
        for (std::size_t g = 0; g < groupNames.size(); ++g)
            if (!phases[g].count(L"wait") || !phases[g].count(L"go"))
                throw std::runtime_error("pedestrian_crossing group requires a wait and a go light");
        Mesh(build, directory, L"pedestrian_crossing/pole", RequiredString(metadata, L"pole_model"),
             RequiredString(metadata, L"pole_material"), Mirror(metadata));
        Mesh(build, directory, L"pedestrian_crossing/light", RequiredString(metadata, L"light_model"),
             RequiredString(metadata, L"light_material"), Mirror(metadata));
        AuxiliaryResources(build, metadata, directory, L"pedestrian_crossing");
    }
    // Match the native catalogue contract: malformed rows reject the era;
    // unknown or missing markings leave only that marking unpainted.
    void MarkingResources(EraBuild &build, const fs::path &directory, const Json &metadata)
    {
        if (metadata.kind != Json::Kind::Array)
            throw std::runtime_error("markings must be a list");
        std::set<std::wstring> names;
        for (const auto &entry : metadata.array)
        {
            if (entry.kind != Json::Kind::Object)
                throw std::runtime_error("a markings entry must be an object");
            const auto *name = entry.Find(L"name");
            const auto *material = entry.Find(L"material");
            const auto *resource = material ? material : entry.Find(L"texture");
            if (!name || name->kind != Json::Kind::String || name->text.empty() ||
                !resource || resource->kind != Json::Kind::String || resource->text.empty())
                throw std::runtime_error("a markings entry requires a name and a material or texture");
            if (!names.insert(name->text).second)
                throw std::runtime_error("markings repeats a name: " + Encode(name->text));
            const fs::path relative(resource->text);
            if (Lower(relative.extension().wstring()) != (material ? L".mtl" : L".dds"))
                throw std::runtime_error("expected a marking material (.mtl) or texture (.dds): " + Encode(resource->text));
            if (relative.is_absolute() || relative.has_root_name())
                throw std::runtime_error("a marking path must be relative to the asset directory");
            const auto base = fs::weakly_canonical(directory);
            const auto path = fs::weakly_canonical(base / relative);
            if (!Within(base, path))
                throw std::runtime_error("a marking path escapes the asset directory: " + Encode(resource->text));
            if (name->text != JunctionMarkingCrossing && name->text != JunctionMarkingStopLine &&
                name->text != JunctionMarkingGiveWay)
            {
                Issue(path, L"junction marking " + name->text + L" is not a known marking; it is not used",
                      RegistryIssueSeverity::Warning);
                continue;
            }
            if (!fs::is_regular_file(path))
            {
                Issue(path, L"junction marking " + name->text + L" file missing; that marking is not painted",
                      RegistryIssueSeverity::Warning);
                continue;
            }
            Surface(build, directory, Join(L"markings", name->text), resource->text, false);
        }
    }
    void JunctionResources(EraBuild &build, CatalogueAssetEra &era,
                           const CatalogueAssetRecord &record, const Json &metadata)
    {
        const auto &directory = record.assetDirectory;
        auto &traffic = era.trafficLight.emplace();
        traffic.glow = EquipmentGlow(metadata);
        traffic.lightOffsetOrigin = String(metadata, L"light_offset_origin");
        if (const auto *center = metadata.Find(L"light_model_center"))
            traffic.lightModelCenter = EquipmentVector(center, "light_model_center");
        traffic.lights = JunctionLights(build, metadata, directory, {});
        Mesh(build, directory, L"pole", RequiredString(metadata, L"pole_model"),
             RequiredString(metadata, L"pole_material"), Mirror(metadata));
        Mesh(build, directory, L"light", RequiredString(metadata, L"light_model"),
             RequiredString(metadata, L"light_material"), Mirror(metadata));
        for (const auto *name : {L"priority_main", L"priority_giveway"})
        {
            const auto *component = metadata.Find(name);
            if (!component || component->kind != Json::Kind::Object)
                throw std::runtime_error("junction requires both priority sign assemblies");
            auto &sign = std::wstring_view(name) == L"priority_main" ? era.priorityMain.emplace()
                                                                    : era.priorityGiveway.emplace();
            sign.offset = EquipmentVector(component->Find(L"offset"), "sign offset");
            sign.rotationDegrees = EquipmentVector(component->Find(L"rotation"), "sign rotation");
            Mesh(build, directory, Join(name, L"pole"), RequiredString(*component, L"pole_model"),
                 RequiredString(*component, L"pole_material"), Mirror(*component));
            Mesh(build, directory, Join(name, L"model"), RequiredString(*component, L"model"),
                 RequiredString(*component, L"material"), Mirror(*component));
            AuxiliaryResources(build, *component, directory, name);
        }
        if (!stagedJunctionCatalogue.empty())
            if (const auto *crossing = metadata.Find(L"pedestrian_crossing"))
                CrossingResources(build, era, directory, *crossing);
        if (const auto *markings = metadata.Find(L"markings"))
            MarkingResources(build, directory, *markings);
    }
    static bool NeedsMeshBounds(const CatalogueAssetRecord &record, const Json &metadata,
                                std::wstring_view role)
    {
        // Nested model objects add /model to their semantic role. Do not infer
        // bounds from filenames or request them for bridge side/railing meshes.
        if (role.ends_with(L"/model"))
            role.remove_suffix(6);
        if (record.family == L"bridges" || record.family == L"road_bridges" ||
            record.family == L"rail_bridges")
            return role == L"primary" || role == L"secondary" || role == L"pillar";
        if (record.family == L"foot_bridges" && role == L"model")
        {
            const auto category = Lower(String(metadata, L"category"));
            return category == L"primary" || category == L"secondary" || category == L"pillar";
        }
        if (role == L"pillar" || role == L"pylon")
            return true;
        // D2: the span or tube mesh the generators size their records from (fence_generator Prepare, pipe_generator
        // BoundsOf, the underground piece and trench of utility_blocks): a fence's, an industrial pipe's or a heating
        // pipe's primary mesh and an underground cable. The model_bounds_missing refusals read these.
        if ((record.family == L"fences" || record.family == L"industrial_pipes" || record.family == L"heating") &&
            role == L"primary")
            return true;
        if (record.family == L"electricity" && role == L"cable")
            return true;
        // Retain pole bounds for existing consumers; authored wire offsets are
        // model-local metres and are not translated by the registry.
        if (IsPoleAssetFamily(record.family) && role == L"pole")
            return true;
        // The barrier's hinge is authored from its bounds centre, and the arm reach is the bounds top above the hinge
        // (native_equipment_slots); the post's bounds are logged against the post inset constant.
        if (record.family == L"rail_crossings" && (role == L"barrier" || role == L"pole"))
            return true;
        if (record.family == L"plumbing" && role == L"model")
        {
            // A water or sewage pipe model (primary span, alternate underground piece) next to the pillar.
            const auto type = Lower(String(metadata, L"type"));
            return type == L"pillar" || type == L"pipe";
        }
        const bool tunnel = record.family == L"road_tunnels" || record.family == L"foot_tunnels" ||
            record.family == L"rail_tunnels";
        return tunnel && (role == L"portal" || role == L"entrance");
    }
    void Dimensions(CatalogueAssetEra &era, const CatalogueAssetRecord &record,
                    const Json &metadata, const std::wstring &prefix = {})
    {
        const auto read = [&](const Json &value, const std::wstring &role) {
            try
            {
                era.dimensions[role] = Float3{
                    EquipmentNumber(value.Find(L"width_m"), "dimensions.width_m"),
                    EquipmentNumber(value.Find(L"height_m"), "dimensions.height_m"),
                    EquipmentNumber(value.Find(L"length_m"), "dimensions.length_m")};
            }
            catch (const std::exception &error)
            {
                era.dimensions[role] = std::nullopt;
                Issue(record.catalogueFile, record.family + L"/" + record.identifier + L"/" + role +
                      L" descriptive dimensions unavailable: " + Decode(error.what()), RegistryIssueSeverity::Debug);
            }
        };
        if (const auto *value = metadata.Find(L"dimensions")) read(*value, Join(prefix, L"model"));
        if (const auto *values = metadata.Find(L"model_dimensions"))
        {
            if (values->kind != Json::Kind::Object)
                Issue(record.catalogueFile, record.family + L"/" + record.identifier +
                      L" descriptive model_dimensions unavailable: expected role object", RegistryIssueSeverity::Debug);
            else for (const auto &[role, value] : values->object) read(value, Join(prefix, role));
        }
        if (const auto *models = metadata.Find(L"models"); models && models->kind == Json::Kind::Object)
            for (const auto &[role, value] : models->object)
                if (value.kind == Json::Kind::Object) Dimensions(era, record, value, Join(prefix, role));
        if (prefix.empty() && record.family == L"rail_signals")
            for (const auto *name : {L"regular", L"chain"})
                if (const auto *value = metadata.Find(name)) Dimensions(era, record, *value, name);
        if (prefix.empty() && record.family == L"junctions")
            for (const auto *name : {L"priority_main", L"priority_giveway"})
                if (const auto *value = metadata.Find(name)) Dimensions(era, record, *value, name);
    }
    static std::vector<ConstructionPhase> Construction(const Json &metadata)
    {
        std::vector<ConstructionPhase> result;
        const auto *phases = metadata.Find(L"construction_phases");
        if (!phases) return result;
        if (phases->kind != Json::Kind::Array)
            throw std::runtime_error("construction_phases must be an array");
        const auto integer = [](const Json &value, const char *field) {
            if (value.kind != Json::Kind::Number || !std::isfinite(value.number) ||
                value.number < (std::numeric_limits<int>::min)() ||
                value.number > (std::numeric_limits<int>::max)() || std::floor(value.number) != value.number)
                throw std::runtime_error(std::string(field) + " must be an integer");
            return static_cast<int>(value.number);
        };
        for (const auto &row : phases->array)
        {
            ConstructionPhase phase;
            phase.phaseToken = RequiredString(row, L"phase");
            phase.amountBasis = String(row, L"amount_basis");
            if (const auto role = String(row, L"role"); !role.empty()) phase.catalogueRole = role;
            if (const auto *year = row.Find(L"active_from_year"))
                phase.activeFromYear = integer(*year, "active_from_year");
            if (const auto *year = row.Find(L"active_before_year"))
                phase.activeBeforeYear = integer(*year, "active_before_year");
            if (phase.activeFromYear && phase.activeBeforeYear && *phase.activeFromYear >= *phase.activeBeforeYear)
                throw std::runtime_error("construction year interval is empty");
            const auto channel = [&](const Json &value) {
                if (value.kind == Json::Kind::String && !value.text.empty())
                    phase.visualChannels.push_back(value.text);
                else
                {
                    const auto parsed = integer(value, "show_channel");
                    if (parsed < 0) throw std::runtime_error("show_channel must be nonnegative");
                    phase.visualChannels.push_back(std::to_wstring(parsed));
                }
            };
            if (const auto *value = row.Find(L"show_channel")) channel(*value);
            if (const auto *values = row.Find(L"show_channels"))
            {
                if (values->kind != Json::Kind::Array)
                    throw std::runtime_error("show_channels must be an array");
                for (const auto &value : values->array) channel(value);
            }
            const auto *cost = row.Find(L"cost");
            if (!cost || cost->kind != Json::Kind::Object)
                throw std::runtime_error("construction cost must be a resource object");
            for (const auto &[resource, amount] : cost->object)
            {
                const auto value = EquipmentNumber(&amount, "construction cost");
                if (resource.empty() || value < 0)
                    throw std::runtime_error("construction cost requires named nonnegative amounts");
                phase.resources.push_back({resource, value});
            }
            result.push_back(std::move(phase));
        }
        return result;
    }
    static void ValidateConsumedConstruction(const CatalogueAssetRecord &record,
                                             std::vector<ConstructionPhase> &phases)
    {
        const bool fullRecipe = record.family == L"factory_connections" || record.family == L"conveyors";
        const bool contribution = record.eraEnabled &&
            (record.family == L"lights" || IsPropMeshFamily(record.family) || IsPoleAssetFamily(record.family));
        if (!fullRecipe && !contribution) return;
        if (fullRecipe && phases.empty())
            throw std::runtime_error("full construction recipe must not be empty");
        for (auto &phase : phases)
        {
            if (phase.resources.empty())
                throw std::runtime_error("automatically consumed construction phase must have nonempty cost");
            if (!phase.amountBasis.empty() && Lower(phase.amountBasis) != L"segment_length")
                throw std::runtime_error("automatically consumed construction recipe requires SEGMENT_LENGTH basis");
            phase.amountBasis = L"SEGMENT_LENGTH";
        }
    }
    static void ValidateEraResources(const CatalogueAssetRecord &record, const CatalogueAssetEra &era,
                                     const EraBuild &build)
    {
        const auto has = [&](Binding::Kind kind, std::wstring_view role) {
            return std::any_of(build.bindings.begin(), build.bindings.end(), [&](const auto &binding) {
                return binding.kind == kind && binding.role == role;
            });
        };
        const auto require = [&](Binding::Kind kind, const wchar_t *role) {
            if (!has(kind, role)) throw std::runtime_error("incomplete era: missing resource role " + Encode(role));
        };
        // Split rail catalogues have a single resource contract even without eras.
        // Reject incomplete rows here so definition binding can try the fallback.
        if (IsRailAssetFamily(record.family))
        {
            if (record.family == L"sleeper_models")
            {
                require(Binding::Kind::Mesh, L"model");
                require(Binding::Kind::Material, L"model_MATERIAL");
            }
            else
            {
                require(Binding::Kind::Material, L"surface");
                if (record.family == L"sleeper_materials") require(Binding::Kind::Material, L"flat");
            }
            return;
        }
        if (!record.eraEnabled) return;
        if (record.family == L"lights")
        {
            require(Binding::Kind::Mesh, L"model");
            require(Binding::Kind::Material, L"model_MATERIAL");
            if (era.lamps.empty()) throw std::runtime_error("light era requires nonempty lamps");
        }
        else if (IsPropMeshFamily(record.family))
        {
            require(Binding::Kind::Mesh, L"model");
            if (era.seasonal)
                for (const auto *role : {L"material_variants/grow", L"material_variants/harvest", L"material_variants/winter"})
                    require(Binding::Kind::Material, role);
            else require(Binding::Kind::Material, L"model_MATERIAL");
        }
        else if (record.family == L"conveyors")
            for (const auto *role : {L"primary", L"secondary", L"pillar"}) require(Binding::Kind::Mesh, role);
        else if (record.family == L"factory_connections")
        {
            for (const auto *role : {L"foundation", L"gravel", L"surface", L"arrows", L"arrows_forward",
                                      L"arrows_reverse", L"surface_blueprint", L"arrows_blueprint"})
                require(Binding::Kind::Material, role);
            for (const auto *role : {L"edge", L"edge_blueprint"})
            {
                const auto alias = std::wstring_view(role) == L"edge" ? L"edges" : L"edges_blueprint";
                if (has(Binding::Kind::Material, role) == has(Binding::Kind::Material, alias))
                    throw std::runtime_error("incomplete or ambiguous factory material role: " + Encode(role));
            }
        }
    }
    CatalogueAssetEra Era(const CatalogueAssetRecord &record, const Json &metadata,
                          const std::wstring &era, bool equipmentRows)
    {
        CatalogueAssetEra resultEra;
        resultEra.metadata = metadata;
        resultEra.metadata.object.erase(L"era");
        resultEra.metadata.object.erase(L"variants");
        resultEra.construction = Construction(metadata);
        // Fail the complete selected row before resource allocation, allowing
        // the ordinary whole-default fallback to handle unusable recipes too.
        ValidateConsumedConstruction(record, resultEra.construction);
        Dimensions(resultEra, record, metadata);
        if (const auto *offset = metadata.Find(L"verticalOffset"))
            resultEra.verticalOffsetMeters = EquipmentNumber(offset, "verticalOffset");
        if (const auto *seasonal = IsPropMeshFamily(record.family) ? metadata.Find(L"seasonal") : nullptr)
        {
            if (seasonal->kind != Json::Kind::Boolean)
                throw std::runtime_error("seasonal must be boolean");
            resultEra.seasonal = seasonal->boolean;
        }
        if (record.family == L"lights")
            if (const auto *lamps = metadata.Find(L"lamps"))
            {
                if (lamps->kind != Json::Kind::Array)
                    throw std::runtime_error("lamps must be an array");
                for (std::size_t index = 0; index < lamps->array.size(); ++index)
                {
                    const auto &lamp = lamps->array[index];
                    const auto field = "lamps[" + std::to_string(index) + "].";
                    if (lamp.kind != Json::Kind::Object)
                        throw std::runtime_error(field + "expected a lamp object");
                    RepeatedObjectLightPoint point;
                    point.offsetMeters = {
                        EquipmentNumber(lamp.Find(L"offset_x"), field + "offset_x"),
                        EquipmentNumber(lamp.Find(L"offset_y"), field + "offset_y"),
                        EquipmentNumber(lamp.Find(L"offset_z"), field + "offset_z")};
                    point.radiusMeters = EquipmentNumber(lamp.Find(L"radius"), field + "radius");
                    if (point.radiusMeters <= 0)
                        throw std::runtime_error(field + "radius must be positive");
                    if (const auto *color = lamp.Find(L"color"))
                    {
                        if (color->kind != Json::Kind::Array || color->array.size() != 3)
                            throw std::runtime_error(field + "color must be an RGB array of three integers in 0..255");
                        const auto channel = [&](std::size_t component) {
                            const auto &value = color->array[component];
                            if (value.kind != Json::Kind::Number || !std::isfinite(value.number) ||
                                value.number < 0 || value.number > 255 || std::floor(value.number) != value.number)
                                throw std::runtime_error(field + "color[" + std::to_string(component) +
                                    "] must be an integer in 0..255");
                            return static_cast<std::uint8_t>(value.number);
                        };
                        point.color = {channel(0), channel(1), channel(2)};
                    }
                    if (const auto *strength = lamp.Find(L"strength"))
                    {
                        if (strength->kind != Json::Kind::Number || !std::isfinite(strength->number) ||
                            strength->number < MinimumLampStrength || strength->number > MaximumLampStrength)
                            throw std::runtime_error(field + "strength must be a number in 1..5");
                        point.strength = static_cast<float>(strength->number);
                    }
                    resultEra.lamps.push_back(point);
                }
            }
        if (record.family == L"electricity")
            if (const auto *points = metadata.Find(L"wire_attachments"))
            {
                if (points->kind != Json::Kind::Array)
                    throw std::runtime_error("wire_attachments must be an array of {x,y,z} points");
                for (std::size_t index = 0; index < points->array.size(); ++index)
                {
                    const auto &point = points->array[index];
                    const auto coordinate = [&](std::wstring_view axis) {
                        const auto *value = point.Find(axis);
                        if (point.kind != Json::Kind::Object || !value || value->kind != Json::Kind::Number ||
                            !std::isfinite(value->number) || std::abs(value->number) > (std::numeric_limits<float>::max)())
                            throw std::runtime_error("wire_attachments[" + std::to_string(index) + "]." + Encode(axis) +
                                                     " must be a finite float coordinate in metres");
                        return static_cast<float>(value->number);
                    };
                    resultEra.wireAttachments.push_back({coordinate(L"x"), coordinate(L"y"), coordinate(L"z")});
                }
            }
        EraBuild build;
        if (equipmentRows) EquipmentResources(build, resultEra, record, metadata);
        else Resources(build, metadata, record.assetDirectory, L"", record.family);
        ValidateEraResources(record, resultEra, build);
        if (build.bindings.empty() && String(metadata, L"geometry") != L"procedural_ribbon")
            throw std::runtime_error("era has no loadable assets");
        std::set<std::wstring> roles;
        for (const auto &binding : build.bindings)
        {
            if (!roles.insert(binding.assetRole).second)
                throw std::runtime_error("duplicate resource role");
            if (binding.kind == Binding::Kind::Mesh && NeedsMeshBounds(record, metadata, binding.role))
                for (auto &asset : build.assets)
                    if (asset.role == binding.assetRole)
                        asset.queryMeshLocalBounds = true;
        }
        std::wstring error;
        const auto owner = L"catalogue/" + record.family + L"/" + record.identifier + L"/" + era;
        const auto resourceContext = [&] {
            std::string context;
            for (const auto &asset : build.assets)
                if (asset.runtimeResource)
                {
                    if (!context.empty())
                        context += "; ";
                    context += Encode(asset.role) + " -> " + Encode(asset.absolutePath.wstring());
                }
            return context;
        };
        bool loaded = false;
        try
        {
            loaded = loader.loadDefinition(loader.context, owner, build.assets, error);
        }
        catch (const std::exception &exception)
        {
            throw std::runtime_error("C3D callback exception: " + std::string(exception.what()) +
                                     "; resources: " + resourceContext());
        }
        catch (...)
        {
            throw std::runtime_error("C3D callback exception; resources: " + resourceContext());
        }
        if (!loaded)
            throw std::runtime_error("C3D load failed: " + Encode(error) + "; resources: " + resourceContext());
        for (const auto &binding : build.bindings)
        {
            const auto found = std::find_if(build.assets.begin(), build.assets.end(), [&](const auto &asset) {
                return asset.role == binding.assetRole;
            });
            if (found == build.assets.end() || !found->nativeObject)
                throw std::runtime_error("C3D returned null for " + Encode(binding.role) + " -> " +
                                         (found == build.assets.end() ? "missing descriptor"
                                            : Encode(found->absolutePath.wstring())));
            switch (binding.kind)
            {
            case Binding::Kind::Mesh:
                resultEra.meshes.emplace(binding.role, static_cast<C3D_MESH *>(found->nativeObject));
                break;
            case Binding::Kind::Material:
                resultEra.materials.emplace(binding.role, static_cast<C3D_MATERIAL *>(found->nativeObject));
                break;
            case Binding::Kind::Texture:
                resultEra.textures.emplace(binding.role, static_cast<C3DAPI_TEXTURE *>(found->nativeObject));
                break;
            }
        }
        if (resultEra.trafficLight)
        {
            auto &traffic = *resultEra.trafficLight;
            traffic.pole = resultEra.meshes.at(L"pole");
            traffic.light = resultEra.meshes.at(L"light");
            for (std::size_t index = 0; index < traffic.lights.size(); ++index)
                traffic.lights[index].emissive = resultEra.textures.at(L"lights/" + std::to_wstring(index) + L"/emissive");
            const auto marking = [&](const wchar_t *name) -> C3D_MATERIAL * {
                const auto found = resultEra.materials.find(Join(L"markings", name));
                return found == resultEra.materials.end() ? nullptr : found->second;
            };
            resultEra.junctionMarkings = {marking(JunctionMarkingCrossing), marking(JunctionMarkingStopLine),
                                          marking(JunctionMarkingGiveWay)};
        }
        const auto bindSign = [&](auto &sign, const wchar_t *prefix) {
            if (!sign) return;
            sign->pole = resultEra.meshes.at(Join(prefix, L"pole"));
            sign->sign = resultEra.meshes.at(Join(prefix, L"model"));
        };
        bindSign(resultEra.priorityMain, L"priority_main");
        bindSign(resultEra.priorityGiveway, L"priority_giveway");
        if (resultEra.pedestrianCrossing)
        {
            auto &crossing = *resultEra.pedestrianCrossing;
            crossing.pole = resultEra.meshes.at(L"pedestrian_crossing/pole");
            crossing.light = resultEra.meshes.at(L"pedestrian_crossing/light");
            for (std::size_t index = 0; index < crossing.lights.size(); ++index)
                crossing.lights[index].emissive = resultEra.textures.at(
                    L"pedestrian_crossing/lights/" + std::to_wstring(index) + L"/emissive");
        }
        if (resultEra.pole) resultEra.pole->model = resultEra.meshes.at(L"pole");
        const auto bindLights = [&](auto &lights, const std::wstring &prefix = {}) {
            for (std::size_t index = 0; index < lights.size(); ++index)
                lights[index].emissive = resultEra.textures.at(Join(prefix, L"lights/" + std::to_wstring(index) + L"/emissive"));
        };
        if (resultEra.railSignal)
        {
            resultEra.railSignal->model = resultEra.meshes.at(L"regular/model");
            bindLights(resultEra.railSignal->lights, L"regular");
        }
        if (resultEra.chainSignal)
        {
            resultEra.chainSignal->model = resultEra.meshes.at(L"chain/model");
            bindLights(resultEra.chainSignal->lights, L"chain");
        }
        if (resultEra.railCrossing)
        {
            resultEra.railCrossing->pole = resultEra.meshes.at(L"pole");
            resultEra.railCrossing->barrier = resultEra.meshes.at(L"barrier");
            bindLights(resultEra.railCrossing->lights);
        }
        if (const auto found = resultEra.materials.find(L"surface"); found != resultEra.materials.end())
            resultEra.surfaceNormal = found->second;
        if (const auto found = resultEra.materials.find(L"surface180"); found != resultEra.materials.end())
            resultEra.surface180 = found->second;
        if (const auto found = resultEra.materials.find(L"blueprint/surface"); found != resultEra.materials.end())
            resultEra.surfaceBlueprint = found->second;
        const auto surface = std::find_if(build.assets.begin(), build.assets.end(), [](const auto &asset) {
            return asset.role == L"surface";
        });
        if (surface != build.assets.end())
        {
            resultEra.surfaceTextureWidth = surface->textureWidth;
            resultEra.surfaceTextureHeight = surface->textureHeight;
        }
        // The callback has finished rotations, uploads and material dimensions.
        // Also enforce cleanup for test/alternative adapters that retain bytes.
        // Appearance construction rereads its own sources; borrowing a completed
        // descriptor or composing a mesh requires only its validated file paths.
        for (auto &asset : build.assets) {
            if (asset.role == L"blueprint/surface") resultEra.surfaceBlueprintAsset = asset.coreAsset;
            if (asset.role == L"material_variants/grow")
            {
                resultEra.seasonalMaterials.grow = static_cast<C3D_MATERIAL *>(asset.nativeObject);
                resultEra.seasonalMaterials.growAsset = asset.coreAsset;
            }
            if (asset.role == L"material_variants/harvest")
            {
                resultEra.seasonalMaterials.harvest = static_cast<C3D_MATERIAL *>(asset.nativeObject);
                resultEra.seasonalMaterials.harvestAsset = asset.coreAsset;
            }
            if (asset.role == L"material_variants/winter")
            {
                resultEra.seasonalMaterials.winter = static_cast<C3D_MATERIAL *>(asset.nativeObject);
                resultEra.seasonalMaterials.winterAsset = asset.coreAsset;
            }
            asset.bytes.reset();
        }
        resultEra.assets = std::move(build.assets);
        return resultEra;
    }
    void Withdraw(const std::wstring &family, const std::wstring &identifier)
    {
        const auto previous = registry->index_.find({family, Lower(identifier)});
        if (previous == registry->index_.end()) return;
        registry->records_.erase(registry->records_.begin() + previous->second);
        --registry->counts_[family].accepted;
        registry->index_.clear();
        for (std::size_t index = 0; index < registry->records_.size(); ++index)
        {
            const auto &existing = registry->records_[index];
            registry->index_.emplace(std::pair{existing.family, Lower(existing.identifier)}, index);
        }
    }
    static bool ValidIdentifierSegment(std::wstring_view name)
    {
        return std::all_of(name.begin(), name.end(), [](wchar_t c) {
            return (c >= L'a' && c <= L'z') || (c >= L'A' && c <= L'Z') ||
                   (c >= L'0' && c <= L'9') || c == L'_' || c == L'-';
        });
    }
    static void ReadIdentity(const Json &entry, CatalogueAssetRecord &record, bool legacyFlat = false)
    {
        if (entry.kind != Json::Kind::Object) throw std::runtime_error("catalogue entry must be object");
        const auto *id = entry.Find(L"id");
        if (legacyFlat)
        {
            // Older flat catalogues use their string id verbatim
            // in definition tokens and directory names. They have no numeric id.
            if (!id || id->kind != Json::Kind::String || id->text.empty() || !ValidIdentifierSegment(id->text))
                throw std::runtime_error("flat catalogue id must be an identifier");
            record.internalName = id->text;
            record.identifier = Lower(id->text);
            return;
        }
        if (!id || id->kind != Json::Kind::Number)
            throw std::runtime_error("id must be a positive catalogue-local integer");
        const auto idText = Encode(id->text);
        const auto parsed = std::from_chars(idText.data(), idText.data() + idText.size(), record.localId);
        if (parsed.ec != std::errc{} || parsed.ptr != idText.data() + idText.size() || !record.localId)
            throw std::runtime_error("id must be a positive catalogue-local integer");
        record.internalName = RequiredString(entry, L"internal_name");
        record.category = String(entry, L"category");
        if (!ValidIdentifierSegment(record.internalName) || !ValidIdentifierSegment(record.category))
            throw std::runtime_error("internal_name/category must be identifier segments");
        record.identifier = Lower((record.category.empty() ? L"" : record.category + L"_") +
                                  record.internalName + L"_" + std::to_wstring(record.localId));
    }
    std::wstring *SelectedIdentifier(const std::wstring &family)
    {
        if (family == L"rail_crossings") return &registry->selectedSets_.levelCrossingsId;
        if (family == L"junctions") return &registry->selectedSets_.junctionsId;
        if (family == L"rail_signals") return &registry->selectedSets_.railSignalsId;
        return nullptr;
    }
    void SelectedRecord(const fs::path &file, const std::wstring &family, const Json &entries,
                        const Json &group, bool eraSupported, std::wstring &selectedId)
    {
        // Inspect identities only; unselected designs must never validate/load assets.
        std::vector<std::pair<const Json *, CatalogueAssetRecord>> identities;
        const Json *selected = nullptr;
        for (const auto &entry : entries.array)
        {
            CatalogueAssetRecord identity;
            try { ReadIdentity(entry, identity); }
            catch (const std::exception &) { continue; }
            if (identity.identifier == selectedId) selected = &entry;
            identities.emplace_back(&entry, std::move(identity));
        }
        if (!selected)
        {
            const auto requestedId = selectedId;
            selectedId = L"native_1";
            for (const auto &[entry, identity] : identities)
                if (identity.identifier == selectedId) selected = entry;
            if (!selected)
                throw std::runtime_error("selected set " + Encode(requestedId) +
                                         " missing; native_1 fallback is also missing");
            Issue(file, family + L" -> configured set " + requestedId +
                  L" missing; using native_1 fallback", RegistryIssueSeverity::Debug);
        }
        CatalogueAssetRecord identity;
        ReadIdentity(*selected, identity);
        const auto matches = std::count_if(identities.begin(), identities.end(), [&](const auto &candidate) {
            return candidate.second.localId == identity.localId || candidate.second.identifier == identity.identifier;
        });
        if (matches != 1)
        {
            Reject(file, family, selectedId, L"", family + L"/" + selectedId +
                   L" -> ambiguous duplicate selected catalogue identity; set suppressed");
            return;
        }
        Record(file, family, *selected, group, eraSupported);
    }
    void Record(const fs::path &file, const std::wstring &family, const Json &entry, const Json &group,
                bool eraSupported, bool legacyFlat = false)
    {
        auto &counts = registry->counts_[family];
        ++counts.discovered;
        CatalogueAssetRecord record;
        record.family = family;
        record.catalogueFile = file;
        record.groupMetadata = group;
        record.eraEnabled = eraSupported;
        const bool equipmentRows = family == L"junctions" || IsPoleAssetFamily(family) ||
                                   family == L"rail_signals" || family == L"rail_crossings";
        try
        {
            ReadIdentity(entry, record, legacyFlat);
            const auto key = std::pair{family, record.identifier};
            if (!legacyFlat)
            {
                const auto [local, inserted] = localIds.emplace(std::pair{family, record.localId}, record.identifier);
                if (!inserted)
                {
                    Withdraw(family, local->second);
                    Reject(file, family, local->second, L"", L"ambiguous duplicate catalogue-local id; all matches suppressed");
                    throw std::runtime_error("ambiguous duplicate catalogue-local id; all matches suppressed");
                }
            }
            if (!declaredIds.insert(key).second)
            {
                Withdraw(family, record.identifier);
                throw std::runtime_error("ambiguous duplicate combined identifier; all matches suppressed");
            }
            if (legacyFlat && family == L"markings" && !entry.Find(L"asset_directory")) {
                // The installed flat line catalogue keeps its DDS files beside markings.json.
                record.assetDirectory = file.parent_path();
            } else {
                const auto directory = RequiredString(entry, L"asset_directory");
                if (Lower(directory) != record.identifier)
                    throw std::runtime_error("asset_directory must match combined identifier: " + Encode(record.identifier));
                if (!activeDraftGroup.empty() && fs::is_directory(activeDraftGroup / directory))
                    record.assetDirectory = fs::weakly_canonical(file.parent_path() / directory);
                else
                    record.assetDirectory = Scoped(file.parent_path(), directory, true);
            }
            record.metadata = entry;
            record.metadata.object.erase(L"era");
            record.metadata.object.erase(L"variants");
            const auto *eras = entry.Find(L"era");
            if (eraSupported && (!eras || eras->kind != Json::Kind::Object))
                throw std::runtime_error("eraSupported catalogue entry requires era object");
            if (!eraSupported && eras)
                throw std::runtime_error("flat catalogue entry must not contain era rows");
            const auto findEra = [&](const std::wstring &wanted) -> const Json * {
                const Json *found = nullptr;
                for (const auto &[name, row] : eras->object)
                    if (Lower(name) == wanted)
                    {
                        if (found) throw std::runtime_error("duplicate normalized era: " + Encode(wanted));
                        found = &row;
                    }
                return found;
            };
            Json selectedMetadata;
            const auto load = [&](const std::wstring &name, const Json *row) {
                try
                {
                    Json metadata = entry;
                    metadata.object.erase(L"era");
                    if (row)
                    {
                        // Entry metadata is descriptive. Era-owned resources are
                        // replaced as a whole and cannot borrow root/other-era roles.
                        static const std::set<std::wstring> eraFields{
                            L"models", L"materials", L"model", L"material", L"material_variants",
                            L"textures", L"texture", L"diffuse", L"bump", L"spec", L"blueprint",
                            L"blueprint_texture", L"dimensions", L"model_dimensions", L"preview", L"preview_top",
                            L"construction_phases", L"lamps", L"wire_height", L"wires", L"wire_attachments",
                            L"pole_model", L"pole_material", L"light_model", L"light_material", L"glow", L"lights",
                            L"regular", L"chain", L"priority_main", L"priority_giveway", L"barrier", L"barrier_model",
                            L"barrier_material", L"mirror_x", L"mesh_load", L"light_offset_origin", L"light_model_center",
                            L"variants", L"signal_textures", L"icon", L"verticalOffset"};
                        for (const auto &field : eraFields) metadata.object.erase(field);
                        metadata = WithAppearance(std::move(metadata), *row);
                    }
                    auto loaded = Era(record, metadata, name, equipmentRows);
                    record.selectedEra = name;
                    selectedMetadata = std::move(metadata);
                    record.defaultAssets = std::move(loaded);
                    ++counts.erasLoaded;
                }
                catch (const std::exception &error)
                {
                    ++counts.erasFailed;
                    Reject(file, family, record.identifier, L"",
                          family + L"/" + record.identifier + L"/" + name + L" -> " + Decode(error.what()));
                }
                catch (...)
                {
                    ++counts.erasFailed;
                    Reject(file, family, record.identifier, L"",
                          family + L"/" + record.identifier + L"/" + name + L" -> asset callback exception");
                }
            };
            if (!eraSupported) load(L"default", nullptr);
            else
            {
                if (requestedEra != L"default")
                    if (const auto *selected = findEra(requestedEra)) load(requestedEra, selected);
                if (!record.defaultAssets)
                {
                    const auto *fallback = findEra(L"default");
                    if (!fallback) throw std::runtime_error("selected era unavailable and no default era; record suppressed");
                    load(L"default", fallback);
                }
            }
            if (!record.defaultAssets) throw std::runtime_error("no usable selected or default era; record suppressed");
            if (const auto *variants = selectedMetadata.Find(L"variants"); variants && !SelectedIdentifier(family))
            {
                if (variants->kind != Json::Kind::Array)
                    Reject(file, family, record.identifier, L"", family + L"/" + record.identifier + L" -> variants must be an array");
                else
                {
                    std::set<std::wstring> seen;
                    for (const auto &variant : variants->array)
                    {
                        std::wstring name;
                        try
                        {
                            name = Lower(RequiredString(variant, L"id"));
                            if (!seen.insert(name).second)
                            {
                                record.appearances.erase(name);
                                throw std::runtime_error("ambiguous duplicate appearance id");
                            }
                            auto merged = WithAppearance(selectedMetadata, variant);
                            merged.object.erase(L"variants");
                            record.appearances.emplace(name, Era(record, merged, L"appearance/" + name, equipmentRows));
                        }
                        catch (const std::exception &error)
                        {
                            Reject(file, family, record.identifier, name, family + L"/" + record.identifier +
                                   L"/appearance/" + name + L" -> " + Decode(error.what()));
                        }
                        catch (...)
                        {
                            Reject(file, family, record.identifier, name, family + L"/" + record.identifier +
                                   L"/appearance/" + name + L" -> asset callback exception");
                        }
                    }
                }
            }
            registry->index_.emplace(key, registry->records_.size());
            registry->records_.push_back(std::move(record));
            ++counts.accepted;
        }
        catch (const std::exception &error)
        {
            Reject(file, family, record.identifier, L"", family + L"/" + record.identifier + L" -> " + Decode(error.what()));
        }
    }
    CatalogueAssetBuildResult Build(std::uint64_t generation)
    {
        registry->generation_ = generation;
        registry->selectedSets_ = {Lower(selectedSets.levelCrossingsId), Lower(selectedSets.junctionsId),
                                   Lower(selectedSets.railSignalsId)};
        if (requestedEra != L"default" && requestedEra != L"old" &&
            requestedEra != L"mid" && requestedEra != L"late")
        {
            RejectFamily(paths.vfxRoot, L"", L"unsupported catalogue era selection: " + requestedEra);
            return std::move(result);
        }
        registry->requestedEra_ = requestedEra;
        if (!loader.loadDefinition)
        {
            RejectFamily(paths.vfxRoot, L"", L"catalogue requires native asset callback");
            return std::move(result);
        }
        const auto vfx = fs::weakly_canonical(paths.vfxRoot);
        const auto content = fs::weakly_canonical(vfx / L"content");
        static constexpr std::array<std::wstring_view, 26> families{
            L"surfaces", L"barriers", L"lights", L"markings", L"overlays", L"props", L"tree_holes",
            L"plumbing", L"heating", L"electricity", L"fences", L"foot_bridges",
            L"industrial_pipes", L"conveyors", L"factory_connections",
            L"ballast", L"rail_materials", L"sleeper_models", L"sleeper_materials", L"rail_wires",
            L"tram_poles", L"trolley_poles", L"rail_catenary", L"junctions", L"rail_signals", L"rail_crossings"};
        if (!fs::is_directory(content))
            RejectFamily(content, L"", L"catalogue content directory missing");
        std::size_t draftsRead{};
        for (const auto familyView : families)
        {
            const std::wstring family(familyView);
            const auto directory = IsRailAssetFamily(family) ? L"rails" :
                IsPoleAssetFamily(family) ? L"poles" : family;
            const bool staged = family == L"junctions" && !stagedJunctionCatalogue.empty();
            const auto file = staged ? stagedJunctionCatalogue : content / directory / (family + L".json");
            const auto replacement = previewFiles.find(file.lexically_normal());
            const bool hasDraft = replacement != previewFiles.end();
            const auto& input = hasDraft ? replacement->second : file;
            activeDraftGroup = hasDraft ? fs::weakly_canonical(input.parent_path()) : fs::path{};
            activeSourceGroup = file.parent_path();
            if (hasDraft) ++draftsRead;
            if (!fs::is_regular_file(input))
            {
                if (const auto *selected = SelectedIdentifier(family))
                    RejectFamily(file, family, L"selected set " + *selected + L" unavailable: catalogue file missing");
                continue;
            }
            try
            {
                if (!staged && !Within(content, fs::weakly_canonical(file)))
                    throw std::runtime_error("catalogue path escapes content root");
                auto document = JsonParser(Text(input)).Parse();
                if (document.kind != Json::Kind::Object)
                    throw std::runtime_error("catalogue root must be object");
                const auto *supported = document.Find(L"eraSupported");
                if (family == L"props" && !supported &&
                    !fs::is_regular_file(content / L"barriers" / L"barriers.json"))
                {
                    // The original combined prop catalogue identified barriers
                    // by type. Resolve their existing IDs under $BARRIER_MODEL.
                    const auto* entries = document.Find(L"props");
                    if (!entries || entries->kind != Json::Kind::Array)
                        throw std::runtime_error("catalogue array missing: props");
                    auto group = document;
                    group.object.erase(L"props");
                    for (auto entry : entries->array) {
                        if (String(entry, L"type") != L"barrier") continue;
                        // Old string era labels describe the design's appearance.
                        if (const auto* era = entry.Find(L"era"); era && era->kind == Json::Kind::String)
                            entry.object.erase(L"era");
                        Record(file, L"barriers", entry, group, false, true);
                    }
                    continue;
                }
                const bool legacyFlat = !supported && (family == L"surfaces" || family == L"lights" || family == L"markings");
                if (!legacyFlat && (!supported || supported->kind != Json::Kind::Number ||
                    (supported->number != 0 && supported->number != 1)))
                    throw std::runtime_error("eraSupported must be the integer 0 or 1");
                const bool eraSupported = supported && supported->number == 1;
                if (const auto *fallback = document.Find(L"fallback"))
                {
                    if (fallback->kind != Json::Kind::String || fallback->text.empty())
                        throw std::runtime_error("fallback must be an identifier or the string none");
                    registry->fallbacks_.emplace(family, Lower(fallback->text));
                }
                const auto *entries = document.Find(family);
                if (!entries || entries->kind != Json::Kind::Array)
                    throw std::runtime_error("catalogue array missing: " + Encode(family));
                auto group = document;
                group.object.erase(family);
                registry->documents_.emplace((content / directory / (family + L".json")).lexically_relative(vfx).generic_wstring(), group);
                registry->counts_.try_emplace(family);
                if (auto *selected = SelectedIdentifier(family))
                    SelectedRecord(file, family, *entries, group, eraSupported, *selected);
                else
                    for (const auto &entry : entries->array) Record(file, family, entry, group, eraSupported, legacyFlat);
            }
            catch (const std::exception &error)
            {
                RejectFamily(file, family, Decode(error.what()));
            }
        }
        if (draftsRead != previewFiles.size()) throw std::runtime_error("Unknown logical catalogue draft path.");
        // Index only accepted records after duplicate-ID/appearance rejection,
        // so a failed or withdrawn record cannot leak bounds into this snapshot.
        for (std::size_t index = 0; index < registry->records_.size(); ++index)
        {
            const auto &record = registry->records_[index];
            if (record.family == L"rail_crossings") registry->levelCrossingsIndex_ = index;
            else if (record.family == L"junctions") registry->junctionsIndex_ = index;
            else if (record.family == L"rail_signals") registry->railSignalsIndex_ = index;
            const auto indexBounds = [&](const auto &variant) {
                for (const auto &asset : variant.assets)
                    if (asset.kind == AssetKind::Mesh && asset.nativeObject && asset.meshLocalBounds)
                        registry->meshBounds_.insert_or_assign(
                            static_cast<C3D_MESH *>(asset.nativeObject), *asset.meshLocalBounds);
            };
            if (record.defaultAssets) indexBounds(*record.defaultAssets);
            for (const auto &[name, variant] : record.appearances) indexBounds(variant);
        }
        result.registry = registry;
        return std::move(result);
    }
};
CatalogueAssetBuildResult BuildCatalogueAssetRegistry(const RegistryBuildPaths &paths,
                                                      const RegistryNativeAssetLoader &loader,
                                                      std::uint64_t generation,
                                                      std::wstring_view requestedEra,
                                                      const CatalogueSetSelection &selectedSets,
                                                      const fs::path &stagedJunctionCatalogue,
                                                      const CataloguePreviewFiles &previewFiles)
{
    return CatalogueRegistryBuilder{paths, loader, Lower(std::wstring(requestedEra)), selectedSets, stagedJunctionCatalogue, previewFiles}.Build(generation);
}
bool WriteCatalogueAssetDump(const CatalogueAssetRegistry &registry, const fs::path &path,
                             std::wstring &error)
{
    try
    {
        std::ofstream out(path, std::ios::binary | std::ios::trunc);
        if (!out)
            throw std::runtime_error("cannot open catalogue dump");
        out << "generation=" << registry.Generation() << "\nrequested_era=" << Encode(std::wstring(registry.RequestedEra()))
            << "\nrecords=" << registry.Records().size() << '\n';
        const auto &sets = registry.SelectedSets();
        out << "level_crossings_id=" << Encode(sets.levelCrossingsId) << " ready=" << (registry.LevelCrossings() != nullptr)
            << "\njunctions_id=" << Encode(sets.junctionsId) << " ready=" << (registry.Junctions() != nullptr)
            << "\nrail_signals_id=" << Encode(sets.railSignalsId) << " ready=" << (registry.RailSignals() != nullptr) << '\n';
        for (const auto &[family, count] : registry.Counts())
            out << Encode(family) << " discovered=" << count.discovered << " accepted=" << count.accepted
                << " eras_loaded=" << count.erasLoaded << " eras_failed=" << count.erasFailed
                << " fallback=" << Encode(std::wstring(registry.FallbackIdentifier(family))) << '\n';
        for (const auto &issue : registry.Issues())
            out << "issue file=" << Encode(issue.file.generic_wstring()) << " line=" << issue.line
                << " severity=" << static_cast<unsigned>(issue.severity)
                << " detail=" << Encode(issue.message) << '\n';
        for (const auto &record : registry.Records())
        {
            out << "record=" << Encode(record.family) << '/' << Encode(record.identifier)
                << "\nlocal_id=" << record.localId << " internal_name=" << Encode(record.internalName)
                << " category=" << Encode(record.category)
                << "\neraEnabled=" << (record.eraEnabled ? 1 : 0)
                << "\nselected_era=" << Encode(record.selectedEra) << "\nmetadata=";
            WriteJson(out, record.metadata);
            out << "\ngroup=";
            WriteJson(out, record.groupMetadata);
            out << '\n';
            const auto writeAssets = [&](const CatalogueAssetEra &assets) {
                const auto vector = [&](const Float3 &value) { out << value.x << ',' << value.y << ',' << value.z; };
                out << "vertical_offset_m=" << assets.verticalOffsetMeters << '\n';
                out << "seasonal=" << assets.seasonal
                    << " grow_material=" << assets.seasonalMaterials.grow
                    << " harvest_material=" << assets.seasonalMaterials.harvest
                    << " winter_material=" << assets.seasonalMaterials.winter
                    << " grow_handle=" << assets.seasonalMaterials.growAsset.value
                    << " harvest_handle=" << assets.seasonalMaterials.harvestAsset.value
                    << " winter_handle=" << assets.seasonalMaterials.winterAsset.value << '\n';
                for (const auto &[role, dimensions] : assets.dimensions)
                {
                    out << "dimensions[" << Encode(role) << "]=";
                    if (dimensions) vector(*dimensions);
                    else out << "unavailable";
                    out << '\n';
                }
                out << "construction.count=" << assets.construction.size() << '\n';
                for (std::size_t index = 0; index < assets.construction.size(); ++index)
                {
                    const auto &phase = assets.construction[index];
                    out << "construction[" << index << "]=" << Encode(phase.phaseToken)
                        << " amount_basis=" << Encode(phase.amountBasis)
                        << " role=" << Encode(phase.catalogueRole.value_or(L"")) << " from_year=";
                    if (phase.activeFromYear) out << *phase.activeFromYear;
                    else out << "unset";
                    out << " before_year=";
                    if (phase.activeBeforeYear) out << *phase.activeBeforeYear;
                    else out << "unset";
                    out << " channels=";
                    for (const auto &channel : phase.visualChannels) out << Encode(channel) << ',';
                    out << " resources=";
                    for (const auto &resource : phase.resources)
                        out << Encode(resource.internalName) << ':' << resource.amount << ',';
                    out << '\n';
                }
                out << "lamps.count=" << assets.lamps.size() << '\n';
                for (std::size_t index = 0; index < assets.lamps.size(); ++index)
                {
                    const auto &lamp = assets.lamps[index];
                    out << "lamps[" << index << "] offset=" << lamp.offsetMeters.x << ','
                        << lamp.offsetMeters.y << ',' << lamp.offsetMeters.z << " radius=" << lamp.radiusMeters
                        << " color=" << static_cast<unsigned>(lamp.color.red) << ','
                        << static_cast<unsigned>(lamp.color.green) << ',' << static_cast<unsigned>(lamp.color.blue)
                        << " strength=" << lamp.strength << '\n';
                }
                const auto writeLights = [&](const char *prefix, const auto &lights) {
                    out << prefix << ".lights.count=" << lights.size() << '\n';
                    for (std::size_t index = 0; index < lights.size(); ++index)
                    {
                        const auto &point = lights[index];
                        out << prefix << ".lights[" << index << "]=" << Encode(point.light)
                            << " id=" << Encode(point.id)
                            << " offset=" << point.offset.x << ',' << point.offset.y << ',' << point.offset.z
                            << " world_offset_m=" << point.worldOffsetMeters.x << ','
                            << point.worldOffsetMeters.y << ',' << point.worldOffsetMeters.z
                            << " emissive=" << point.emissive << " yaw_rad=" << point.yawRadians
                            << " flash_phase=" << point.flashPhase << '\n';
                    }
                };
                if (assets.pole)
                {
                    const auto &pole = *assets.pole;
                    out << "pole.model=" << pole.model << " wire_height=";
                    if (pole.wireHeight) out << *pole.wireHeight;
                    else out << "unset";
                    out << " preview=" << Encode(pole.preview) << " preview_top=" << Encode(pole.previewTop)
                        << " wires.count=" << pole.wires.size() << '\n';
                    for (std::size_t index = 0; index < pole.wires.size(); ++index)
                    {
                        const auto &wire = pole.wires[index];
                        out << "pole.wires[" << index << "]=" << Encode(wire.wire)
                            << " offset=" << wire.offset.x << ',' << wire.offset.y << ',' << wire.offset.z << '\n';
                    }
                }
                const auto writeSignal = [&](const char *prefix, const auto &signal) {
                    if (!signal) return;
                    out << prefix << ".model=" << signal->model << " glow=" << signal->glow
                        << " mirror_x=" << signal->mirrorX
                        << " support_embedded_in=" << Encode(signal->supportEmbeddedIn)
                        << " support_required=" << signal->supportRequired << '\n';
                    writeLights(prefix, signal->lights);
                };
                writeSignal("rail_signal", assets.railSignal);
                writeSignal("chain_signal", assets.chainSignal);
                const auto writeSign = [&](const char *prefix, const auto &sign) {
                    if (!sign) return;
                    out << prefix << ".pole=" << sign->pole << " sign=" << sign->sign << " offset=";
                    vector(sign->offset);
                    out << " rotation_xyz_degrees=";
                    vector(sign->rotationDegrees);
                    out << '\n';
                };
                writeSign("priority_main", assets.priorityMain);
                writeSign("priority_giveway", assets.priorityGiveway);
                if (assets.railCrossing)
                {
                    const auto &crossing = *assets.railCrossing;
                    const auto &motion = crossing.motion;
                    out << "rail_crossing.pole=" << crossing.pole << " barrier=" << crossing.barrier
                        << " mirror_x=" << crossing.mirrorX << " glow=" << crossing.glow << '\n';
                    out << "rail_crossing.barrier.pivot=" << motion.pivot.x << ',' << motion.pivot.y << ',' << motion.pivot.z
                        << " axis=" << motion.axis.x << ',' << motion.axis.y << ',' << motion.axis.z
                        << " open_angle_rad=" << motion.openAngleRadians
                        << " closed_angle_rad=" << motion.closedAngleRadians << '\n';
                    writeLights("rail_crossing", crossing.lights);
                }
                if (assets.trafficLight)
                {
                    const auto &traffic = *assets.trafficLight;
                    out << "traffic_light.pole=" << traffic.pole << " light=" << traffic.light
                        << " glow=" << traffic.glow << " lights.count=" << traffic.lights.size()
                        << " light_offset_origin=" << Encode(traffic.lightOffsetOrigin) << " light_model_center=";
                    if (traffic.lightModelCenter) vector(*traffic.lightModelCenter);
                    else out << "unset";
                    out << '\n';
                    for (std::size_t index = 0; index < traffic.lights.size(); ++index)
                    {
                        const auto &point = traffic.lights[index];
                        out << "traffic_light.lights[" << index << "]=" << Encode(point.light)
                            << " id=" << Encode(point.id) << " face=" << Encode(point.face)
                            << " offset=" << point.offset.x << ',' << point.offset.y << ',' << point.offset.z
                            << " rotation_xyz_degrees=" << point.rotationDegrees.x << ','
                            << point.rotationDegrees.y << ',' << point.rotationDegrees.z
                            << " emissive=" << point.emissive << '\n';
                    }
                }
                out << "wire_attachments.count=" << assets.wireAttachments.size() << '\n';
                for (std::size_t index = 0; index < assets.wireAttachments.size(); ++index)
                {
                    const auto &point = assets.wireAttachments[index];
                    out << "wire_attachments[" << index << "]=" << point.x << ',' << point.y << ',' << point.z << '\n';
                }
                out << "surface_normal=" << assets.surfaceNormal
                    << " surface_180=" << assets.surface180
                    << " surface_blueprint=" << assets.surfaceBlueprint
                    << " texture_width=" << assets.surfaceTextureWidth
                    << " texture_height=" << assets.surfaceTextureHeight << '\n';
                for (const auto &[role, p] : assets.meshes)
                    out << "mesh " << Encode(role) << '=' << p << '\n';
                for (const auto &[role, p] : assets.materials)
                    out << "material " << Encode(role) << '=' << p << '\n';
                for (const auto &[role, p] : assets.textures)
                    out << "texture " << Encode(role) << '=' << p << '\n';
                for (const auto &asset : assets.assets)
                {
                    out << "resource role=" << Encode(asset.role)
                        << " path=" << Encode(asset.c3dRelativePath.generic_wstring())
                        << " pointer=" << asset.nativeObject
                        << " core_handle=" << asset.coreAsset.value
                        << " core_generation=" << asset.coreGeneration
                        << " width=" << asset.textureWidth << " height=" << asset.textureHeight
                        << " mirror_x=" << asset.meshMirrorX
                        << " rotation=" << asset.textureRotationDegrees.value_or(0)
                        << " material_role=" << Encode(asset.meshMaterialObjectRole)
                        << " seasonal_material_roles=" << Encode(asset.seasonalMaterialRoles[0]) << ','
                        << Encode(asset.seasonalMaterialRoles[1]) << ',' << Encode(asset.seasonalMaterialRoles[2])
                        << " source_bytes=" << (asset.bytes ? asset.bytes->size() : 0)
                        << " bounds_requested=" << asset.queryMeshLocalBounds;
                    if (asset.meshLocalBounds)
                    {
                        const auto &bounds = *asset.meshLocalBounds;
                        out << " bounds_min=" << bounds.minimum.x << ',' << bounds.minimum.y << ',' << bounds.minimum.z
                            << " bounds_max=" << bounds.maximum.x << ',' << bounds.maximum.y << ',' << bounds.maximum.z;
                    }
                    out << '\n';
                }
                out << "resolved_metadata=";
                WriteJson(out, assets.metadata);
                out << '\n';
            };
            if (record.defaultAssets)
            {
                out << "default_assets=1\n";
                writeAssets(*record.defaultAssets);
            }
            for (const auto &[appearance, assets] : record.appearances)
            {
                out << "appearance=" << Encode(appearance) << " era=default\n";
                writeAssets(assets);
            }
        }
        for (const auto &[file, document] : registry.Documents())
        {
            out << "document=" << Encode(file) << '\n';
            WriteJson(out, document);
            out << '\n';
        }
        if (!out)
            throw std::runtime_error("catalogue dump write failed");
        return true;
    }
    catch (const std::exception &exception)
    {
        error = Decode(exception.what());
        return false;
    }
}
} // namespace wo_infrastructure::registry
