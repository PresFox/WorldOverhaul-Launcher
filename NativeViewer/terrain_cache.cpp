#include "terrain_cache.h"
#include "enhanced_visuals.h"
#include <windows.h>
#include <fstream>
#include <map>
#include <sstream>

namespace native_viewer {
namespace fs = std::filesystem;
namespace {
bool grid_setting(const std::string& key) {
    return key=="$HEIGHTMAPSIZE" || key=="$QUADTREESTARTSIZE" || key=="$QUADTREEENDSIZE" ||
           key=="$COLLISIONFACTOR" || key=="$COLLISIONNORMALFACTOR";
}
bool tile_setting(const std::string& key) {
    return key=="$TILESIZE1" || key=="$TILESIZE2" || key=="$TILESIZE3" ||
           key=="$TILESIZE4" || key=="$DETAILTILESIZE";
}

// Both formats allow quoted texture names. Replace only the path so spacing,
// quotes, comments and texture slots in the private copy stay as authored.
template<class Resolve>
void redirect_texture(std::string& line, std::istream& row, Resolve resolve) {
    row >> std::ws;
    const auto position = row.tellg();
    if (position == std::streampos(-1)) return;
    auto begin = static_cast<std::size_t>(position);
    if (begin >= line.size()) return;
    const bool quoted = line[begin] == '"';
    if (quoted) ++begin;
    auto end = quoted ? line.find('"', begin) : line.find_first_of(" \t\r\n;#", begin);
    if (quoted && end == std::string::npos) return;
    if (end == std::string::npos) end = line.size();
    const auto path = line.substr(begin, end - begin);
    if (path.empty()) return;
    auto replacement = resolve(path);
    if (replacement == path) return;
    if (!quoted && replacement.find_first_of(" \t;#") != std::string::npos)
        replacement = '"' + replacement + '"';
    line.replace(begin, end - begin, replacement);
}

void prepare_material(const fs::path& source, const fs::path& destination,
                      const fs::path& media, const EnhancedVisuals& visuals) {
    if (!visuals.enabled()) {
        fs::copy_file(source, destination, fs::copy_options::overwrite_existing);
        return;
    }
    std::ifstream input(source, std::ios::binary);
    std::ofstream output(destination, std::ios::binary | std::ios::trunc);
    if (!input || !output) throw std::runtime_error("Cannot open native preview terrain material");
    const auto source_base = source.parent_path().lexically_relative(media);
    std::string line;
    while (std::getline(input, line)) {
        std::istringstream row(line);
        if (line.starts_with("\xef\xbb\xbf")) row.seekg(3);
        std::string token;
        row >> token;
        const bool local = token == "$TEXTURE_MTL" || token == "$TEXTURE_NOMIP_MTL";
        if (local || token == "$TEXTURE" || token == "$TEXTURE_NOMIP" || token == "$TEXTURECUBE") {
            unsigned slot;
            if (row >> slot) redirect_texture(line, row, [&](const std::string& path) {
                if (!local) return visuals.texture(path);
                const auto logical = (source_base / path).lexically_normal().generic_string();
                const auto replacement = visuals.texture(logical);
                if (replacement == logical) return path;
                return (media / replacement).lexically_normal()
                    .lexically_relative(destination.parent_path().lexically_normal()).generic_string();
            });
        }
        output << line;
        if (!input.eof()) output.put('\n');
    }
    output.close();
    if (input.bad() || !output) throw std::runtime_error("Cannot prepare private terrain material");
}

void prepare_script(const fs::path& media,const fs::path& destination,TerrainPreset preset,
                    const EnhancedVisuals& visuals) {
    std::ifstream reference(media/"terrainblank/script.ini");
    std::ifstream source(media/"terrain_editor/script.ini");
    std::ofstream output(destination/"script.ini",std::ios::trunc);
    if(!reference || !source || !output)throw std::runtime_error("Cannot open native preview terrain settings");
    std::map<std::string,float> reference_sizes;
    std::map<std::string,std::string> reference_grid;
    std::string line,key;float value{};
    while(std::getline(reference,line)) {
        std::istringstream row(line);
        if(row>>key>>value) {
            if(grid_setting(key))reference_grid[key]=line;
            if(key=="$WORLDSIZE" || tile_setting(key))reference_sizes[key]=value;
        }
    }
    if(reference_sizes["$WORLDSIZE"]<=0)throw std::runtime_error("Invalid native terrain template world size");
    const float extent=terrain_preset_extent(preset);
    while(std::getline(source,line)) {
        key.clear();
        std::istringstream row(line);
        if (line.starts_with("\xef\xbb\xbf")) row.seekg(3);
        row>>key;
        if (visuals.enabled() && (key=="$GRASSDIFFUSE" || key=="$GRASSALPHA"))
            redirect_texture(line, row, [&](const std::string& path) { return visuals.texture(path); });
        if(key=="$WORLDSIZE")output<<key<<" "<<extent<<" "<<extent;
        else if(key=="$WORLDPOSITION")output<<key<<" 0 "<<terrain_preset_base(preset)<<" 0";
        else if(key=="$HEIGHTSCALE")output<<key<<" "<<terrain_preset_scale(preset);
        else if(is_building_terrain(preset) && grid_setting(key))output<<reference_grid.at(key);
        else if(tile_setting(key))output<<key<<" "<<reference_sizes.at(key)*extent/reference_sizes.at("$WORLDSIZE");
        else output<<line;
        output<<"\n";
    }
    output.close();
    if(!output)throw std::runtime_error("Cannot write the private terrain settings");
}
}

TerrainCache::TerrainCache(const fs::path& game_root):media_(game_root/"media_soviet") {
    const auto parent=game_root/"WorldOverhaul/cache/nv-terrain";
    fs::create_directories(parent);
    directory_=parent/(std::to_string(GetCurrentProcessId())+"-"+std::to_string(GetTickCount64()));
    if(!fs::create_directory(directory_))throw std::runtime_error("Cannot reserve a private viewer terrain directory");
}

TerrainCache::~TerrainCache() {
    std::error_code ignored;
    fs::remove_all(directory_,ignored);
}

const std::string& TerrainCache::path_for(TerrainPreset preset, const EnhancedVisuals& visuals) {
    const bool building=is_building_terrain(preset);
    auto& cached=paths_[building?1:0];
    if(!cached.empty())return cached;
    const auto destination=directory_/(building?"site":"preview");
    const auto logical=fs::relative(destination,media_).generic_string();
    if(std::string("media_soviet/").size()+logical.size()+std::string("/material_winter.mtl").size()>=128)
        throw std::runtime_error("Viewer path exceeds C3D's 128-byte terrain path limit");
    fs::create_directories(destination);
    const auto editor=media_/"terrain_editor",blank=media_/"terrainblank";
    for(const auto& entry:fs::directory_iterator(editor)) {
        const auto name=entry.path().filename();
        if(name=="script.ini" || name=="material.mtl" || name=="material_fall.mtl" || name=="material_winter.mtl")continue;
        // Take the native 2048-sample heightmap and both matching spatial data
        // files together. The normal viewer keeps its original 512-sample grid.
        const bool large_grid=building && (name=="heightmap.dds" || name=="collision.dta" || name=="quadtree.dta");
        fs::copy(large_grid?blank/name:entry.path(),destination/name,
                 fs::copy_options::recursive|fs::copy_options::overwrite_existing);
    }
    for(const auto* name:{"material.mtl","material_fall.mtl","material_winter.mtl"}) {
        const auto source = fs::is_regular_file(editor/name) ? editor/name : blank/name;
        prepare_material(source, destination/name, media_, visuals);
    }
    prepare_script(media_,destination,preset,visuals);
    cached=logical;
    return cached;
}
}
