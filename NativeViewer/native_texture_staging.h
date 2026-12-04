#pragma once
#include <windows.h>
#include <algorithm>
#include <atomic>
#include <filesystem>
#include <map>
#include <sstream>
#include <string>
#include <stdexcept>
#include <vector>

namespace native_viewer {
// EngineHost makes the game directory the working directory. Relative asset
// names keep private staging and installed game paths within C3D token limits.
inline std::string native_asset_path(const std::filesystem::path& path) {
    const auto ascii = [](const std::wstring& name) {
        return std::all_of(name.begin(), name.end(), [](wchar_t c) { return c >= 32 && c < 127; });
    };
    const auto relative = path.lexically_relative(std::filesystem::current_path());
    if (!relative.empty() && *relative.begin() != L".." && ascii(relative.native()))
        return relative.generic_string();
    std::wstring name(32768, L'\0');
    const auto size = GetShortPathNameW(path.c_str(), name.data(), static_cast<DWORD>(name.size()));
    if (size && size < name.size()) name.resize(size);
    else name = path.wstring();
    return ascii(name) ? std::filesystem::path(name).generic_string() : std::string{};
}
inline std::atomic<unsigned long long> staged_texture_serial{0};
// Resolve first without applying C3D's length limit: an overlong source is the
// reason to stage a copy, not a reason to reject before staging can run.
// The caller's existing material staging cleanup owns these paths as well.
template<class Resolve>
std::string bounded_asset_path(const std::filesystem::path& source,
    const std::filesystem::path& directory, std::vector<std::filesystem::path>& owned,
    std::map<std::filesystem::path,std::filesystem::path>& staged, Resolve resolve,
    std::size_t capacity) {
    auto token=resolve(source);
    if(!token.empty()&&token.size()<=capacity&&token.find_first_of(" \t\r\n")==std::string::npos)return token;
    auto found=staged.find(source);
    if(found==staged.end()) {
        // C3D keeps textures after their staging files are removed. A long
        // basename's recycled NTFS short alias can therefore retrieve a prior
        // scene's different texture (including a normal map as diffuse).
        // Keep the process-wide identity in the filename itself, never an alias.
        const auto identity=++staged_texture_serial;
        if(identity>0xffffffffULL)throw std::runtime_error("Viewer asset staging identities exhausted");
        std::ostringstream name;name<<std::hex<<identity;
        const auto target=directory/(name.str()+source.extension().string());
        std::filesystem::copy_file(source,target,std::filesystem::copy_options::none);
        owned.push_back(target);
        found=staged.emplace(source,target).first;
    }
    token=resolve(found->second);
    if(token.empty())throw std::invalid_argument("Private asset path cannot be represented by the native loader");
    if(token.size()>capacity)throw std::invalid_argument("Private asset path exceeds native path capacity");
    token=(std::filesystem::path(token).parent_path()/found->second.filename()).generic_string();
    if(token.size()>capacity||token.find_first_of(" \t\r\n")!=std::string::npos)
        throw std::invalid_argument("Private asset path exceeds native path capacity");
    return token;
}
// The engine's MTL tokenizer is shorter than its ordinary asset path buffer.
template<class Resolve>
std::string material_texture_path(const std::filesystem::path& source,
    const std::filesystem::path& directory, std::vector<std::filesystem::path>& owned,
    std::map<std::filesystem::path,std::filesystem::path>& staged, Resolve resolve) {
    return bounded_asset_path(source,directory,owned,staged,resolve,120);
}
}
