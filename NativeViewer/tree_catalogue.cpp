#include "tree_catalogue.h"
#include "../NativeSupport/core/assets/tree_types_composer.h"
#include "../NativeSupport/core/assets/asset_paths.h"
#include "../NativeSupport/core/json.h"
#include <windows.h>
#include <algorithm>
#include <cctype>
#include <cmath>
#include <fstream>
#include <iterator>
#include <stdexcept>

namespace native_viewer {
namespace {
namespace fs = std::filesystem;
namespace assets = world_overhaul::core::assets;
namespace trees = assets::tree_types;
namespace json = world_overhaul::core::json;
thread_local std::string* compose_error{};
void capture(int, const wchar_t* message) noexcept {
    try { if(compose_error) { for(;*message;++message) compose_error->push_back(*message<128?static_cast<char>(*message):'?'); compose_error->push_back('\n'); } } catch(...) {}
}
bool exists(void* context,std::string_view path) noexcept {
    try { return fs::is_regular_file(*static_cast<fs::path*>(context)/fs::path(path)); } catch(...) {return false;}
}
bool within(const fs::path& candidate,const fs::path& parent) {
    auto c=fs::weakly_canonical(candidate),p=fs::weakly_canonical(parent);
    auto ci=c.begin();
    for(auto pi=p.begin();pi!=p.end();++pi,++ci)
        if(ci==c.end()||_wcsicmp(ci->c_str(),pi->c_str())!=0)return false;
    return ci!=c.end();
}
std::string read(const fs::path& file) {
    std::ifstream in(file,std::ios::binary); if(!in)throw std::runtime_error("Cannot read "+file.string());
    return {std::istreambuf_iterator<char>(in),{}};
}
void write(const fs::path& file,const std::string& data) {
    if(fs::is_regular_file(file)&&read(file)==data)return;
    const auto temporary=fs::path(file.wstring()+L".tmp");
    {std::ofstream out(temporary,std::ios::binary|std::ios::trunc);out.write(data.data(),static_cast<std::streamsize>(data.size()));out.close();
        if(!out)throw std::runtime_error("Cannot write viewer tree cache: "+temporary.string());}
    if(!MoveFileExW(temporary.c_str(),file.c_str(),MOVEFILE_REPLACE_EXISTING|MOVEFILE_WRITE_THROUGH))
        throw std::runtime_error("Cannot publish viewer tree cache: "+file.string());
}
std::string engine_path(const fs::path& file,const fs::path& media) {
    std::string relative,canonical;const char* why=nullptr;
    if(!assets::MediaRelativePath(file,media,relative,&why)||!assets::CanonicalEnginePath(relative,canonical,&why))
        throw std::runtime_error("Tree path cannot be represented by C3D: "+file.string()+" ("+(why?why:"unknown reason")+")");
    return canonical;
}
}
PreparedTreeCatalogue prepare_tree_catalogue(const fs::path& game_root,const fs::path& catalogue_path,const fs::path& cache_directory) {
    const auto root=fs::canonical(game_root),source=fs::canonical(catalogue_path),cache=fs::weakly_canonical(cache_directory);
    auto media=root/L"media_soviet";
    if(!within(cache,root/L"WorldOverhaul/cache"))throw std::runtime_error("Tree cache must be a private directory inside the selected installation's WorldOverhaul/cache");
    if(!fs::is_regular_file(source)||fs::file_size(source)>trees::MaxFileBytes)
        throw std::runtime_error("Tree catalogue is missing or larger than 1 MiB: "+source.string());
    auto text=read(source);if(text.starts_with("\xef\xbb\xbf"))text.erase(0,3);
    std::string local,why;
    if(!assets::MediaRelativePath(source.parent_path(),media,local))throw std::runtime_error("Cannot resolve tree catalogue directory: "+source.string());
    std::string diagnostics;compose_error=&diagnostics;
    auto composition=trees::Compose(text,local,exists,&media,capture);compose_error=nullptr;
    if(!composition.usable||composition.rejected)throw std::runtime_error("Tree catalogue rejected: "+source.string()+"\n"+diagnostics);
    PreparedTreeCatalogue result;
    result.types_file=cache/L"types.ini";result.empty_instances_file=cache/L"empty.bin";
    result.engine_types_path=engine_path(result.types_file,media);result.engine_instances_path=engine_path(result.empty_instances_file,media);
    // GenerateOrLoadBillboards builds this longest suffix in char[128].
    for(const auto& billboard:composition.billboards)
        (void)engine_path(cache/(billboard.name+"_diffuse4_winter.dds"),media);
    json::Json document;
    if(!json::ParseJson(text,document,why))throw std::runtime_error(source.string()+": "+why);
    for(const auto& item:document.Find("trees")->Items()) {
        TreeCatalogueType t;t.id=item.Find("id")->AsInteger();t.internal_name=item.Find("internal_name")->AsText();
        const auto* display=item.Find("name");t.name=display&&display->IsText()?display->AsText():t.internal_name;
        std::string location=item.Find("location")->AsText();std::transform(location.begin(),location.end(),location.begin(),[](unsigned char c){return static_cast<char>(std::tolower(c));});
        const auto owner=location=="native"?media:source.parent_path()/(t.internal_name+"_"+std::to_string(t.id));
        t.model=(owner/item.Find("model")->AsText()).lexically_normal();t.material=(owner/item.Find("material")->AsText()).lexically_normal();
        if(const auto* h=item.Find("mature_height_m");h&&h->IsNumber()&&std::isfinite(h->AsReal())&&h->AsReal()>0&&h->AsReal()<=1000)
            t.preview_height=static_cast<float>(h->AsReal());
        result.types.push_back(std::move(t));
    }
    fs::create_directories(cache);
    // Native Import reads two uint32 fields before the variable-size payload.
    write(result.empty_instances_file,std::string(8,'\0'));
    fs::copy_file(media/L"trees/white.dds",cache/L"white.dds",fs::copy_options::overwrite_existing);
    for(const auto& source_set:composition.billboards) {
        for(const auto& file:fs::directory_iterator(media/source_set.folder)) {
            if(!file.is_regular_file())continue;
            const auto filename=file.path().filename().string();const auto owner=trees::BillboardOwner(filename);
            if(owner.size()!=source_set.name.size()||_strnicmp(owner.data(),source_set.name.c_str(),owner.size())!=0)continue;
            fs::copy_file(file.path(),cache/file.path().filename(),fs::copy_options::overwrite_existing);++result.copied_billboards;
        }
    }
    write(result.types_file,composition.text);
    return result;
}
}
