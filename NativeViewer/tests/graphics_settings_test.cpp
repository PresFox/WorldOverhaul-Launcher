#include "graphics_settings.h"

#include <chrono>
#include <iostream>

int main() {
    namespace fs = std::filesystem;
    using native_viewer::GraphicsSettings;
    const auto id = std::chrono::steady_clock::now().time_since_epoch().count();
    const auto dir = fs::temp_directory_path() / ("viewer-graphics-settings-" + std::to_string(id));
    if (!fs::create_directory(dir)) return 1;
    struct Cleanup {
        fs::path path;
        ~Cleanup() { std::error_code ignored; fs::remove_all(path, ignored); }
    } cleanup{dir};
    std::ofstream(dir / "config_default.ini")
        << "$INT GRAPHIC_AA 2\n$INT GRAPHIC_SHADOWDETAIL 1\n$INT GRAPHIC_DOFDETAIL 1\n"
           "$INT GRAPHIC_VSYNC 1\n$INT GRAPHIC_SSAO 1\n";
    const auto defaults = GraphicsSettings::load(dir);
    if (defaults.aa != 2 || defaults.dof_detail != 1 || defaults.smooth_particles != 0) return 1;
    std::ofstream(dir / "config.ini")
        << "\xEF\xBB\xBF$INT GRAPHIC_AA -1\n$INT GRAPHIC_AA 4\n$TEXT GRAPHIC_DOFDETAIL off\n"
           "$INT GRAPHIC_VSYNC 0\n$INT GRAPHIC_SHADOWDETAIL 4\n$INT GRAPHIC_SSAO 2\n"
           "$INT GRAPHIC_SMOOTHPARTICLES 1\n$INT GRAPHIC_TERRAINDETAIL 2\n"
           "$INT GRAPHIC_DRAWDISTANCE 7000\n$INT OPTIMIZATION_SAVE_VRAM_TEXTURES 1\n";
    const auto mixed = GraphicsSettings::load(dir);
    if (mixed.aa != -1 || mixed.dof_detail != 1 || mixed.ssao != 2 || mixed.shadow_detail != 4 ||
        mixed.smooth_particles != 1 || mixed.terrain_detail != 2 || mixed.draw_distance != 7000 ||
        mixed.vsync != 0 || mixed.save_vram_textures != 1) {
        std::cerr << "Unexpected settings after merging the game and default configurations\n";
        return 1;
    }
}
