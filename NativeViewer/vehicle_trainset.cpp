#include "vehicle_trainset.h"

#include <algorithm>
#include <array>
#include <fstream>
#include <iomanip>
#include <set>
#include <sstream>
#include <stdexcept>
#include <string_view>

namespace native_viewer {
namespace {

namespace fs = std::filesystem;
using namespace std::string_view_literals;

// The native catalogue searches these unprefixed directories in this order.
constexpr std::array base_mounts{"vehicles"sv, "trains"sv, "ships"sv, "cabins"sv, "airplanes"sv,
    "containers"sv, "helicopters"sv};
constexpr std::array prefixed_mounts{"cwc/vehicles"sv, "dlc1/vehicles"sv, "dlc2/vehicles"sv, "dlc3/vehicles"sv,
    "dlc4/vehicles"sv, "dlc5/vehicles"sv};
constexpr std::array workshop_mounts{"workshop_wip"sv, "workshop_subscribed"sv};

std::string fold_ascii(std::string value) {
    for (char& ch : value) {
        if (ch >= 'A' && ch <= 'Z') ch += 'a' - 'A';
    }
    return value;
}

std::string utf8(const fs::path& path) {
    const auto value = path.generic_u8string();
    return {value.begin(), value.end()};
}

bool item_id(std::string_view value) {
    return !value.empty() && std::ranges::all_of(value, [](char ch) { return ch >= '0' && ch <= '9'; });
}

bool within(const fs::path& root, const fs::path& file) {
    const auto relative = file.lexically_relative(root);
    return !relative.empty() && !relative.has_root_path() && *relative.begin() != "..";
}

fs::path find_script(const fs::path& mount, fs::path relative) {
    if (fold_ascii(utf8(relative.filename())) != "script.ini") relative /= "script.ini";
    const auto normalized = (mount / relative).lexically_normal();
    if (!within(mount, normalized))
        throw std::runtime_error("Trainset member path escapes " + utf8(mount) + ": " + utf8(relative));

    // Stock folders and Workshop packages can be mounted outside media_soviet.
    // Resolve the mount itself, then keep every member inside that physical tree.
    std::error_code error;
    const auto root = fs::canonical(mount, error);
    if (error) return {};
    const auto path = fs::canonical(root / normalized.lexically_relative(mount), error);
    if (error) return {};
    if (!within(root, path))
        throw std::runtime_error("Trainset member path escapes through a link: " + utf8(normalized));
    // Retain the logical mount for any media-relative animation and texture paths.
    return fs::is_regular_file(path, error) && !error ? normalized : fs::path{};
}

std::string validate_reference(std::string value) {
    const auto invalid = [&]() { throw std::invalid_argument("Unsafe trainset member reference: " + value); };
    std::replace(value.begin(), value.end(), '\\', '/');
    if (value.empty() || value.front() == '/' || value.back() == '/' || value.find("//") != value.npos ||
        value.find_first_of(":*?\"<>|") != value.npos ||
        std::ranges::any_of(value, [](unsigned char ch) { return ch < 32 || ch == 127; })) invalid();
    for (const auto& component : fs::u8path(value)) {
        const auto name = utf8(component);
        if (name != "." && name != ".." && (name.back() == ' ' || name.back() == '.')) invalid();
    }
    return value;
}

} // namespace

fs::path resolve_train_member(const fs::path& head_script, const fs::path& media_root, const std::string& reference) {
    const auto value = validate_reference(reference);
    const auto folded = fold_ascii(value);
    const auto head_dir = fs::absolute(head_script).lexically_normal().parent_path();
    const auto parent = head_dir.parent_path();
    const auto package = parent == parent.root_path() ? head_dir : parent;
    const auto local_head = head_dir.lexically_relative(package);
    const auto media = fs::absolute(media_root).lexically_normal();
    const auto slash = value.find('/');
    const auto first = std::string_view(value).substr(0, slash);
    fs::path found;

    const auto search_workshop = [&](std::string_view id, const fs::path& member) {
        if (id == utf8(package.filename())) {
            if (const auto local = find_script(package, member); !local.empty()) return local;
        }
        for (const auto mount : workshop_mounts) {
            if (const auto installed = find_script(media / mount / fs::u8path(id), member); !installed.empty())
                return installed;
        }
        return fs::path{};
    };
    const auto search_mounts = [&](const auto& mounts) -> std::optional<fs::path> {
        for (const auto mount : mounts) {
            if (folded.starts_with(std::string(mount) + '/'))
                return find_script(media / mount, fs::u8path(value.substr(mount.size() + 1)));
        }
        return std::nullopt;
    };

    if (value == "." || value == "..") {
        found = find_script(package, local_head / fs::u8path(value));
    } else if (slash != value.npos && item_id(first)) {
        found = search_workshop(first, fs::u8path(value.substr(slash + 1)));
    } else if (slash != value.npos) {
        auto mounted = search_mounts(base_mounts);
        if (!mounted) mounted = search_mounts(prefixed_mounts);
        if (mounted) {
            found = *mounted;
        } else {
            // Explicit media-relative Workshop references use the same mounted item boundary.
            const auto directory = std::string_view(folded).substr(0, slash);
            const auto rest = std::string_view(value).substr(slash + 1);
            const auto separator = rest.find('/');
            const auto id = rest.substr(0, separator);
            if (std::ranges::find(workshop_mounts, directory) != workshop_mounts.end() &&
                separator != rest.npos && item_id(id)) {
                found = find_script(media / directory / fs::u8path(id), fs::u8path(rest.substr(separator + 1)));
            } else {
                found = find_script(package, local_head / fs::u8path(value));
            }
        }
    } else if (folded.starts_with("cwc_") ||
        (folded.size() >= 5 && folded.starts_with("dlc") && folded[3] >= '1' && folded[3] <= '5' && folded[4] == '_')) {
        const bool cwc = folded.starts_with("cwc_");
        const auto index = cwc ? 0u : static_cast<unsigned>(folded[3] - '0');
        const auto member = value.substr(cwc ? 4 : 5);
        if (!member.empty() && member != "." && member != "..")
            found = find_script(media / prefixed_mounts[index], fs::u8path(member));
    } else {
        for (const auto mount : base_mounts) {
            found = find_script(media / mount, fs::u8path(value));
            if (!found.empty()) break;
        }
        if (found.empty()) found = find_script(package, fs::u8path(value));
    }

    if (found.empty())
        throw std::runtime_error("Cannot resolve trainset member '" + reference + "' from " + utf8(head_script));
    return found;
}

fs::path vehicle_pack_texture(const fs::path& material,const fs::path& reference) {
    const auto family=material.parent_path().parent_path();
    const auto pack=family.parent_path();
    if(fold_ascii(utf8(family.filename()))!="vehicles" ||
       fold_ascii(utf8(pack.parent_path().filename()))!="media_soviet" ||
       std::ranges::find(prefixed_mounts,fold_ascii(utf8(pack.filename()))+"/vehicles")==prefixed_mounts.end())
        return {};
    if(!reference.has_parent_path()&&fold_ascii(utf8(reference.extension()))==".dds"){
        // A DLC wagon can reuse another wagon's material with a local DDS
        // omitted from its own directory. Accept only one explicitly linked
        // sibling with the same submaterial, texture slot and file name.
        std::set<fs::path> siblings;
        const auto binding=[&](const fs::path& file,bool collect){
            std::ifstream input(file);
            std::string line,part;
            std::pair<std::string,int> result{"",-1};
            while(std::getline(input,line)){
                std::istringstream row(line);
                std::string token,name;
                row>>token;
                if(token=="$END")break;
                if(token=="$SUBMATERIAL")row>>part;
                int slot;
                if(token!="$TEXTURE_MTL"||!(row>>slot>>std::quoted(name,'"','\0')))continue;
                const auto texture=fs::u8path(name);
                if(texture==reference)result={part,slot};
                const auto dir=texture.parent_path();
                if(collect&&dir.parent_path()==".."&&dir.filename()!=".."&&dir.filename()!=".")
                    siblings.insert(family/dir.filename());
            }
            return result;
        };
        const auto expected=binding(material,true);
        if(expected.first.empty())return {};
        fs::path found;
        for(const auto& sibling:siblings){
            if(!fs::is_regular_file(sibling/reference)||binding(sibling/material.filename(),false)!=expected)continue;
            if(!found.empty())return {};
            found=sibling/reference;
        }
        return found;
    }
    if(fold_ascii(utf8(reference.parent_path().parent_path()))!="trains"||
       reference.parent_path().filename()==".."||reference.filename()=="..")return {};
    const auto candidate=family/reference.parent_path().filename()/reference.filename();
    return fs::is_regular_file(candidate)?candidate:fs::path{};
}

} // namespace native_viewer
