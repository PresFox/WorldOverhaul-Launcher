#pragma once
#include <cstdint>
#include <filesystem>
#include <string>
#include <vector>

namespace native_viewer {
struct TreeCatalogueType {
    std::int64_t id{};
    std::string internal_name, name;
    std::filesystem::path model, material;
    float preview_height{20}; // Camera framing only; not a Forestry scale input.
};
struct PreparedTreeCatalogue {
    std::filesystem::path types_file, empty_instances_file;
    std::string engine_types_path, engine_instances_path;
    std::vector<TreeCatalogueType> types;
    std::size_t copied_billboards{};
};
// JSON remains authoritative. Core's existing composer emits the private native
// Import adapter; no game types file or installed asset is modified. cache_directory
// must be a private subdirectory of game_root/WorldOverhaul/cache.
PreparedTreeCatalogue prepare_tree_catalogue(const std::filesystem::path& game_root,
    const std::filesystem::path& catalogue_path, const std::filesystem::path& cache_directory);
}
