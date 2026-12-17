#include "preview_sound_profile.h"
#include "preview_sound_bank.h"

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
        const auto read=[](const fs::path& file){
            std::ifstream input(file,std::ios::binary);
            return std::string(std::istreambuf_iterator<char>(input),{});
        };
        using namespace std::string_literals;
        const auto wave="RIFF\x28\0\0\0WAVEfmt \x10\0\0\0\x01\0\x01\0\x44\xac\0\0"
                        "\x88\x58\x01\0\x02\0\x10\0data\x04\0\0\0abcd"s;
        write(media/"sounds/sample.wav",wave);
        write(media/"sounds/script.ini",
            "$CURVE_NEW test\n$EVENT3D other\n DISTANCE_HEAR 25\n VOLUME 1\n VARIATIONS 1\n"
            " CAPACITY_PER_VARIATION 4\n sounds/missing.wav\n$ACTUAL_DOPPLER_SCALER 1\n"
            "$EVENT3D target\n DISTANCE_HEAR 40\n VOLUME 0.8\n VARIATIONS 1\n"
            " CAPACITY_PER_VARIATION 35\n sounds/sample.wav\n"
            "$EVENT3D second\n DISTANCE_HEAR 25\n VOLUME 1\n VARIATIONS 1\n"
            " CAPACITY_PER_VARIATION 2\n sounds/sample.wav\n$END\n");
        native_viewer::prepare_sound_bank(media,temp,"target","wo_audio_1");
        const auto staged=read(temp/"wo_audio_1_0.wav");
        require(staged.size()==wave.size()+2&&staged[4]==42&&staged[16]==18&&staged[36]==0&&staged[37]==0,
            "private PCM copy includes a zero-length WAVEFORMATEX extension");
        require(staged.substr(38)==wave.substr(36)&&read(media/"sounds/sample.wav")==wave,
            "all sample bytes and the original file are unchanged");
        const auto bank=read(temp/"wo_audio_1.ini");
        require(bank.find("other")==std::string::npos&&bank.find("$EVENT3D target")!=std::string::npos&&
            bank.find("CAPACITY_PER_VARIATION 1")!=std::string::npos&&bank.find("$CURVE_NEW test")!=std::string::npos,
            "the private bank retains the event and curves and omits unrelated voices");
        auto extended_wave=staged;
        extended_wave.replace(extended_wave.size()-4,4,"wxyz");
        write(media/"sounds/sample.wav",extended_wave);
        native_viewer::prepare_sound_bank(media,temp,"second","wo_audio_2");
        require(read(temp/"wo_audio_2_0.wav")==extended_wave,"an extended WAV is never expanded twice");
        require(read(temp/"wo_audio_2.ini").find("wo_audio_2_0.wav")!=std::string::npos &&
            read(temp/"wo_audio_1.ini")==bank && read(temp/"wo_audio_1_0.wav")==staged,
            "staging a second event preserves the first bank and its cached sample name");

        const auto pack=media/"workshop_wip"/"9000000046";
        write(pack/"workshopconfig.ini",
            "$ITEM_ID 9000000046\n$ADD_CUSTOM_SOUNDS3D sounds/missing_bank.ini\n"
            "$ADD_CUSTOM_SOUNDS3D sounds/maglev_vehicle_bank.ini\n"
            "$ADD_CUSTOM_SOUNDS3D ../outside.ini\n");
        write(pack/"sounds/maglev_vehicle_bank.ini",
            "$CURVE_NEW workshop_rolloff\n$CURVE_ADD_POINT workshop_rolloff 0 1\n"
            "$CURVE_ADD_POINT workshop_rolloff 1 0\n$CURVE_SET_FOR_VOLUME workshop_rolloff\n"
            "$ACTUAL_DOPPLER_SCALER 0.75\n"
            "$EVENT3D cd71_transrapid_hum\nDISTANCE_HEAR 350\nVOLUME 0.10\nVARIATIONS 1\n"
            "CAPACITY_PER_VARIATION 32\nsounds/maglev/hum.wav\n"
            "$EVENT3D unrelated_event\nDISTANCE_HEAR 10\nVOLUME 1\nVARIATIONS 1\n"
            "sounds/maglev/hum.wav\n$END\n");
        write(pack/"sounds/maglev/hum.wav",wave);
        const auto workshop_event="9000000046/cd71_transrapid_hum";
        const auto resolved=native_viewer::preview_bank_detail::find_workshop_sound_event(media,workshop_event);
        require(resolved&&resolved->local_event=="cd71_transrapid_hum"&&
            resolved->bank_file==fs::canonical(pack/"sounds/maglev_vehicle_bank.ini"),
            "numeric Workshop IDs resolve only declared banks");
        require(!native_viewer::preview_bank_detail::find_workshop_sound_event(media,"9000000046/../outside"),
            "Workshop event path traversal is rejected");
        native_viewer::prepare_sound_bank(media,temp,workshop_event,"wo_workshop");
        const auto workshop_bank=read(temp/"wo_workshop.ini");
        require(workshop_bank.find("$EVENT3D 9000000046/cd71_transrapid_hum")!=std::string::npos&&
            workshop_bank.find("$EVENT3D unrelated_event")==std::string::npos&&
            workshop_bank.find("$CURVE_NEW workshop_rolloff")!=std::string::npos&&
            workshop_bank.find("$ACTUAL_DOPPLER_SCALER 0.75")!=std::string::npos&&
            read(temp/"wo_workshop_0.wav").size()==wave.size()+2&&
            read(temp/"wo_workshop_0.wav").substr(38)==wave.substr(36),
            "live staging preserves the full Workshop event name and stages only its sample");
        require(!native_viewer::preview_bank_detail::find_workshop_sound_event(media,"9000000046/not_declared"),
            "events absent from explicitly declared banks are not found");
        write(pack/"sounds/maglev_vehicle_bank.ini",
            "$EVENT3D cd71_transrapid_hum\nVARIATIONS 1\n../outside.wav\n$END\n");
        write(pack.parent_path()/"outside.wav",wave);
        bool escaped=false;
        try { native_viewer::prepare_sound_bank(media,temp,workshop_event,"unsafe"); }
        catch(const std::runtime_error&) { escaped=true; }
        require(escaped&&!fs::exists(temp/"unsafe_0.wav"),"Workshop samples cannot escape the declared package");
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
