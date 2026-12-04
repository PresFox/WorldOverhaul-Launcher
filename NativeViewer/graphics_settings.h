#pragma once

#include <array>
#include <filesystem>
#include <fstream>
#include <sstream>
#include <string>

namespace native_viewer {

struct GraphicsSettings {
    int aa{};
    int dof_detail{};
    int draw_distance{};
    int ssao{};
    int smooth_particles{};
    int shadow_detail{};
    int tree_detail{};
    int terrain_detail{};
    int clouds_detail{};
    int vsync{};
    int save_vram_textures{};

    static GraphicsSettings load(const std::filesystem::path& media_directory) {
        struct Setting {
            const char* key;
            int GraphicsSettings::* value;
            bool found{};
        };
        std::array fields{
            Setting{"GRAPHIC_AA", &GraphicsSettings::aa},
            Setting{"GRAPHIC_DOFDETAIL", &GraphicsSettings::dof_detail},
            Setting{"GRAPHIC_DRAWDISTANCE", &GraphicsSettings::draw_distance},
            Setting{"GRAPHIC_SSAO", &GraphicsSettings::ssao},
            Setting{"GRAPHIC_SMOOTHPARTICLES", &GraphicsSettings::smooth_particles},
            Setting{"GRAPHIC_SHADOWDETAIL", &GraphicsSettings::shadow_detail},
            Setting{"GRAPHIC_TREEDETAIL", &GraphicsSettings::tree_detail},
            Setting{"GRAPHIC_TERRAINDETAIL", &GraphicsSettings::terrain_detail},
            Setting{"GRAPHIC_CLOUDSDETAIL", &GraphicsSettings::clouds_detail},
            Setting{"GRAPHIC_VSYNC", &GraphicsSettings::vsync},
            Setting{"OPTIMIZATION_SAVE_VRAM_TEXTURES", &GraphicsSettings::save_vram_textures}
        };
        // C3D's config reader keeps the first integer for each key and fills
        // missing keys from the shipped defaults. An absent integer reads as 0.
        GraphicsSettings settings;
        for (const char* filename : {"config.ini", "config_default.ini"}) {
            std::ifstream file(media_directory / filename);
            std::string line;
            while (std::getline(file, line)) {
                if (line.starts_with("\xEF\xBB\xBF"))
                    line.erase(0, 3);
                std::istringstream row(line);
                std::string type, key;
                int value;
                if (!(row >> type >> key) || type != "$INT" || !(row >> value))
                    continue;
                for (auto& field : fields) {
                    if (!field.found && key == field.key) {
                        settings.*field.value = value;
                        field.found = true;
                        break;
                    }
                }
            }
        }
        return settings;
    }
};

} // namespace native_viewer
