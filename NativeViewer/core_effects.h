#pragma once

#include <filesystem>
#include <map>
#include <optional>
#include <set>
#include <string>
#include <string_view>

namespace native_viewer {

// A malformed or repeated declaration cannot identify a compatible shader.
std::optional<unsigned> world_light_shader_contract(std::string_view text);

// Compile a bundled effect only into this viewer's private terrain directory.
std::string stage_flow_effect(const std::filesystem::path& directory, std::string_view source);

class CoreEffects {
public:
    void initialize(const std::filesystem::path& game_root,
                    const std::filesystem::path& private_directory);
    std::string resolve(std::string_view game_name) const;
    std::string fallback(std::string_view game_name) const;
    bool lit(std::string_view game_name) const;
    bool selected(std::string_view name) const { return lit_effects_.contains(name); }
    const std::set<std::string>& rejected() const { return rejected_; }

private:
    struct StagedEffect {
        std::string name;
        std::filesystem::path text;
        std::filesystem::path binary;
        std::filesystem::file_time_type text_time;
        std::filesystem::file_time_type binary_time;
    };

    std::map<std::string, StagedEffect, std::less<>> lit_effects_;
    std::set<std::string> rejected_;
    std::filesystem::path shader_directory_;
    std::filesystem::path installed_road_;
    std::filesystem::path private_road_;
    mutable std::optional<std::string> unlit_road_;
};

} // namespace native_viewer
