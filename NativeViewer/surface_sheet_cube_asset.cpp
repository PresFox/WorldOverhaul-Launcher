#include "surface_sheet_cube_asset.h"

#include <windows.h>
#include <fstream>
#include <stdexcept>

namespace native_viewer {
std::filesystem::path stage_surface_sheet_cube(const std::filesystem::path& private_directory) {
    const HMODULE module = GetModuleHandleW(nullptr);
    const HRSRC resource = FindResourceW(module, L"SURFACE_SHEET_CUBE", RT_RCDATA);
    if (!resource) throw std::runtime_error("Cannot find the embedded surface preview cube");
    const DWORD size = SizeofResource(module, resource);
    const HGLOBAL loaded = LoadResource(module, resource);
    const auto* bytes = loaded ? static_cast<const char*>(LockResource(loaded)) : nullptr;
    if (!size || !bytes) throw std::runtime_error("Cannot read the embedded surface preview cube");

    const auto path = private_directory / L"testcube.nmf";
    std::ofstream file(path, std::ios::binary);
    file.write(bytes, size);
    file.close();
    if (!file) throw std::runtime_error("Cannot stage the surface preview cube");
    return path;
}
}
