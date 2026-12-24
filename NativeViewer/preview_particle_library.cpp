#include "preview_particle_library.h"
#include "native_texture_staging.h"
#include <charconv>
#include <cmath>
#include <fstream>
#include <set>

namespace native_viewer {
namespace {
namespace fs = std::filesystem;
using Names = std::set<std::string>;
using Tokens = std::vector<std::string>;
constexpr size_t file_limit = 16 * 1024 * 1024;
constexpr size_t name_limit = 66; // C3D system IDENT including the Workshop prefix, before its NUL.

void check(bool valid, const std::string& reason) {
    if (!valid) throw std::runtime_error(reason);
}

Tokens read_tokens(const fs::path& path) {
    check(fs::is_regular_file(fs::symlink_status(path)) && fs::file_size(path) <= file_limit,
          "missing, linked or oversized particle file");
    std::ifstream input(path);
    check(bool(input), "cannot open particle file");
    Tokens result;
    for (std::string line; std::getline(input, line);) {
        if (result.empty() && line.starts_with("\xef\xbb\xbf")) line.erase(0, 3);
        std::istringstream row(std::move(line));
        row >> std::ws;
        if (row.peek() == '#') continue;
        for (std::string token; row >> token;) {
            check(token.size() < 208 && std::ranges::all_of(token, [](unsigned char c){ return c>32 && c<127; }),
                  "invalid or oversized C3D particle token");
            check(result.empty() || result.back() != "$END", "content after particle file end");
            result.push_back(std::move(token));
        }
    }
    check(input.eof(), "cannot read particle file");
    if (!result.empty() && result.back()=="$END") result.pop_back();
    return result;
}

// C3D consumes fixed positional fields with scanf. Reject incomplete blocks
// and invalid values before any Workshop text reaches the native reader.
template<class T> T number(const std::string& token, int base=10) {
    T value{};
    const auto* start = token.data() + (token.front()=='+');
    const auto* end = token.data()+token.size();
    const auto parsed = [&]{
        if constexpr (std::is_floating_point_v<T>) return std::from_chars(start,end,value);
        else return std::from_chars(start,end,value,base);
    }();
    check(parsed.ec==std::errc{} && parsed.ptr==end && std::isfinite(value), "invalid particle number "+token);
    return value;
}

std::string qualify(const std::string& prefix, const std::string& name, const Names& taken, Names& added) {
    const auto full = prefix+name;
    check(!name.starts_with('$') && full.size()<=name_limit && !taken.contains(full) && added.insert(full).second,
          "invalid or duplicate particle name "+full);
    return full;
}

struct Composer {
    fs::path media, scratch;
    std::vector<fs::path> copies;
    std::map<fs::path,fs::path> staged;
    Names systems, effects;

    std::string logical(const fs::path& path) const {
        auto relative = path.lexically_relative(media);
        return relative.empty() ? std::string{} : relative.generic_string();
    }

    std::string texture(const fs::path& directory, const std::string& leaf) {
        const auto path = directory/leaf;
        const auto ext = path.extension().wstring();
        check(leaf.find_first_of("/\\:")==std::string::npos && leaf==path.filename().string() &&
              (!_wcsicmp(ext.c_str(),L".dds") || !_wcsicmp(ext.c_str(),L".png")) &&
              fs::is_regular_file(fs::symlink_status(path)), "expected a local DDS or PNG: "+leaf);
        return bounded_asset_path(path,scratch,copies,staged,[&](const auto& file){return logical(file);},126);
    }

    void add_systems(const VehicleParticleFolder& folder, Tokens& t, Names& added) {
        // Header, separator, 62 field tokens, terminator.
        for (size_t i=0; i<t.size(); i+=65) {
            check(i+64<t.size() && t[i]=="$PARTICLESYSTEM" && t[i+2]=="IDENT" && t[i+4]=="TYPE" &&
                  t[i+6]=="TEXTURE" && t[i+10]=="MAXNUMPARTICLES" && t[i+60]=="TAG" &&
                  t[i+64]=="$ENDPARTICLESYSTEM", "malformed particle system");
            for (size_t j=1; j<64; ++j) check(!t[i+j].starts_with('$'), "short particle system");
            t[i+3] = qualify(folder.prefix,t[i+3],systems,added);
            t[i+7] = texture(folder.path,t[i+7]);
            for (int j : {5,21,23,25,29,31,33,35,45,57,59,61,62,63}) number<int>(t[i+j]);
            for (int j : {8,9,11}) {
                const int value=number<int>(t[i+j]);
                check(value>0 && value<=1000000, "invalid particle pool or atlas size");
            }
            for (int j : {13,15}) number<unsigned>(t[i+j],16);
            for (int j : {17,19,27,37,39,40,41,43,47,49,51,53,55}) number<float>(t[i+j]);
        }
    }

    void add_effects(const VehicleParticleFolder& folder, Tokens& t, Names& added) {
        size_t i=0;
        auto value = [&]() -> std::string& {
            check(i<t.size() && !t[i].starts_with('$'), "missing particle operand");
            return t[i++];
        };
        while (i<t.size()) {
            check(t[i++]=="$PARTICLEEFFECT", "expected $PARTICLEEFFECT");
            auto& name=value();
            name=qualify(folder.prefix,name,effects,added);
            int parts=0, refs=0;
            while (i<t.size() && t[i]!="$ENDPARTICLEEFFECT") {
                const auto& directive = t[i++];
                if (!directive.starts_with('$')) continue;
                if (directive=="$EFFECTPART") {
                    check(++parts<=5, "too many effect parts");
                    refs=0;
                } else if (directive=="$SPAWNFREQ") {
                    check(number<float>(value())>=0, "negative spawn interval");
                } else if (directive=="$PARTICLESYSTEM" && parts>0) {
                    auto& system=value();
                    if (systems.contains(folder.prefix+system)) system=folder.prefix+system;
                    check(++refs<=5 && systems.contains(system), "invalid particle system reference "+system);
                } else if (directive=="$SPAWNPARTICLES" && parts>0) {
                    check(number<int>(value())>=0, "negative particle count");
                } else if (directive=="$EMITTER" && parts>0) {
                    for (int field=0; field<30; ++field) {
                        value(); // label
                        if (field==0 || field==3 || field==4 || field==7 || (field>=11 && field%3==2))
                            number<int>(value());
                        else number<float>(value());
                    }
                } else throw std::runtime_error("invalid effect directive "+directive);
            }
            check(i<t.size() && parts>0, "incomplete particle effect "+name);
            ++i;
        }
    }

    size_t write(const std::vector<VehicleParticleFolder>& folders, std::string& file, bool is_system,
                 std::vector<std::string>& warnings) {
        const auto stock=media/file;
        auto& names=is_system ? systems : effects;
        const auto base=read_tokens(stock);
        const auto output=scratch/stock.filename();
        std::ofstream out(output);
        check(bool(out), "cannot create private particle file");
        for (size_t i=0; i<base.size(); ++i) {
            if (base[i]==(is_system?"IDENT":"$PARTICLEEFFECT") && i+1<base.size()) names.insert(base[i+1]);
            out<<base[i]<<' ';
        }
        size_t count=0;
        for (const auto& folder:folders) {
            const auto path=folder.path/stock.filename();
            try {
                if (!fs::exists(path)) continue;
                auto tokens=read_tokens(path);
                Names added;
                if (is_system) add_systems(folder,tokens,added);
                else add_effects(folder,tokens,added);
                count+=added.size();
                names.merge(added);
                out<<'\n';
                for (const auto& token:tokens) out<<token<<' ';
            } catch (const std::exception& e) {
                warnings.push_back(logical(path)+": "+e.what());
            }
        }
        out<<"\n$END\n";
        out.close();
        check(bool(out), "cannot write private particle definitions");
        file=logical(output);
        check(!file.empty() && file.size()<128, "private particle path is too long");
        return count;
    }
};
}

PreviewParticleLibrary compose_preview_particles(const fs::path& scratch,
    const std::vector<VehicleParticleFolder>& folders, std::vector<std::string>& warnings) {
    // EngineHost uses the selected game directory as its working directory.
    // TerrainCache owns this session directory and any staged long texture paths.
    Composer composer{fs::current_path()/"media_soviet",scratch};
    PreviewParticleLibrary result;
    composer.write(folders,result.systems,true,warnings);
    result.custom=composer.write(folders,result.effects,false,warnings)>0;
    return result;
}
}
