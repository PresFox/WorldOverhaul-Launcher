#include "preview_sound_profile.h"

#include <chrono>
#include <filesystem>
#include <fstream>
#include <iostream>
#include <stdexcept>
#include <string>

namespace fs = std::filesystem;
using native_viewer::read_preview_sound_profile;

namespace {
void require(bool condition, const char* message) {
    if (!condition) throw std::runtime_error(message);
}

void write(const fs::path& file, const std::string& contents) {
    fs::create_directories(file.parent_path());
    std::ofstream output(file, std::ios::binary);
    output << contents;
    require(static_cast<bool>(output), "cannot write fixture");
}
}

int main(int argc, char** argv) {
    const auto temp = fs::temp_directory_path() /
        ("wo_sound_profile_" + std::to_string(std::chrono::steady_clock::now().time_since_epoch().count()));
    struct Cleanup {
        fs::path path;
        ~Cleanup() { std::error_code error; fs::remove_all(path, error); }
    } cleanup{temp};

    try {
        const auto media = temp / "media_soviet";
        const auto script = temp / "Workshop vehicle" / "script.ini";
        write(media / "sounds/base profile.ini",
            "$TEXT sound_engine BaseEngine\n"
            "$TEXT sound_horn BaseHorn\n"
            "$FLOAT engine_frq_add +.75\n"
            "$FLOAT gear5_maxspeed 46\n"
            "$TEXT unsupported_key Ignored\n"
            "$FLOAT sound_engine 7\n");
        write(media / "sounds/override.ini",
            "$TEXT sound_engine Engine//NAME\n"
            "$TEXT sound_engine \"Steam//Engine\" // use exact case\n"
            "$FLOAT engine_frq_add nan\n"
            "$FLOAT underlay_rail_frq_min 0.5\n"
            "# $TEXT sound_horn Nope\n"
            "; $TEXT sound_horn Nope\n"
            "--$TEXT sound_horn Nope\n"
            "$END\n"
            "$TEXT sound_horn AfterEnd\n");
        write(script.parent_path() / "sound files/horn.ini",
            "$TEXT sound_horn WorkshopHorn\n"
            "$TEXT sound_brake \"\"\n");
        write(temp / "outside.ini", "$TEXT sound_engine Escaped\n");
        write(script,
            "\xEF\xBB\xBF$SOUND_PARAMS \"sounds\\base profile.ini\" // first profile\n"
            "--$SOUND_PARAMS commented_out.ini\n"
            "// $SOUND_PARAMS also_commented.ini\n"
            "$SOUND_PARAMS missing.ini\n"
            "$SOUND_PARAMS ../outside.ini\n"
            "$SOUND_PARAMS C:\\outside.ini\n"
            "$SOUND_PARAMS_WORKSHOP ../outside.ini\n"
            "$SOUND_PARAMS sounds/override.ini\n"
            "$SOUND_PARAMS_WORKSHOP \"sound files\\horn.ini\"\n"
            "end\n"
            "$SOUND_PARAMS missing_after_end.ini\n");

        const auto profile = read_preview_sound_profile(script, media);
        require(profile.events.size() == 3, "only supported text rows are returned");
        require(profile.events.at("sound_engine") == "Steam//Engine", "ordered override and quoted comment");
        require(profile.events.at("sound_horn") == "WorkshopHorn", "Workshop profile resolves to package directory");
        require(profile.events.at("sound_brake").empty(), "an explicitly empty event clears the role");
        require(profile.parameters.size() == 3, "only supported numeric rows are returned");
        require(profile.parameters.at("engine_frq_add") == 0.75f, "malformed value retains previous numeric tuning");
        require(profile.parameters.at("gear5_maxspeed") == 46.0f, "unmentioned keys retain prior tuning");
        require(profile.parameters.at("underlay_rail_frq_min") == 0.5f, "later profile contributes a numeric value");
        require(profile.diagnostics.size() == 5, "invalid paths and values are reported without stopping the scan");
        require(read_preview_sound_profile(temp / "missing_script.ini", media).diagnostics.size() == 1,
            "missing vehicle script is reported");

        if (argc > 1) {
            const auto installed = fs::path(argv[1]) / "media_soviet";
            const auto br80 = read_preview_sound_profile(installed / "dlc3/vehicles/br80/script.ini", installed);
            require(br80.diagnostics.empty(), "installed BR 80 profile references resolve cleanly");
            require(br80.events.at("sound_engine") == "steamlocos_engine_train_steam",
                "BR 80 selects the final steam engine event");
            require(br80.events.at("sound_underlay_rail") == "steamlocos_underlay_rail_steam_2",
                "BR 80 selects the final rail rolling event");
            require(br80.parameters.at("engine_frq_add") == 0.75f, "BR 80 retains initial engine tuning");
        }
    } catch (const std::exception& error) {
        std::cerr << error.what() << '\n';
        return 1;
    }
}
