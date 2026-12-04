#include "construction_registry.h"
#include "component_construction_snapshot.h"
#include <fstream>
#include <iostream>
#include <sstream>
using namespace world_overhaul::core::construction;
static std::string Read(const std::filesystem::path& p) {
    if(std::filesystem::file_size(p)>1024*1024)throw std::runtime_error("Settings file exceeds 1 MiB");
    std::ifstream in(p,std::ios::binary);if(!in)throw std::runtime_error("Cannot read settings");
    return {std::istreambuf_iterator<char>(in),{}};
}
int wmain(int argc,wchar_t** argv) {
    try {
        if(argc!=4&&argc!=8)throw std::runtime_error("Expected skills, phases, report and optional native skills, native phases, routines paths and registration selection (infrastructure or none)");
        PersistentIds ids; std::shared_ptr<const Registry> registry; Diagnostic error;
        const auto skills=Read(argv[1]),phases=Read(argv[2]);
        const auto nativeSkills=argc==8?Read(argv[4]):std::string{},nativePhases=argc==8?Read(argv[5]):std::string{},routines=argc==8?Read(argv[6]):std::string{};
        CoreTexts texts; texts.skills=skills;texts.phases=phases;texts.routines=routines;
        if(argc==8){texts.nativeSkills=nativeSkills;texts.nativePhases=nativePhases;}
        std::vector<Registration> registrations;
        if(argc==8){
            const std::wstring_view selection=argv[7];
            if(selection!=L"infrastructure"&&selection!=L"none")throw std::runtime_error("Unknown registration selection");
            if(selection==L"infrastructure")registrations.push_back({L"infrastructure",std::string(launcher_construction_snapshot::Skills),std::string(launcher_construction_snapshot::Phases)});
        }
        BuildReport report;
        if(!Parse(registrations,texts,ids,1,registry,error,&report)) {
            std::cerr<<error.file.string()<<":"<<error.line<<": "<<error.reason;return 1;
        }
        // Runtime tolerates refused native fields by retaining their compiled values.
        // A save validator must reject them rather than claim the edit took effect.
        for(const auto& notice:report.notices)if(notice.failure&&notice.reason.find("; link dropped, skill retained")==std::string::npos){
            std::cerr<<std::filesystem::path(notice.source).string()<<":"<<notice.line<<": "<<notice.reason;return 1;
        }
        std::ofstream out(argv[3],std::ios::binary);if(!out)throw std::runtime_error("Cannot write report");
        out<<"CORE_CATALOGUE_V2\n";
        auto owner=[](std::wstring_view value){std::string result;for(auto c:value)result.push_back(static_cast<char>(c));return result;};
        for(const auto& s:registry->Skills())out<<"SKILL|"<<s.name<<'|'<<s.token<<'|'<<s.native<<"||"<<owner(s.owner)<<'\n';
        for(const auto& p:registry->Phases()) {
            out<<"PHASE|"<<p.name<<'|'<<p.token<<'|'<<p.native<<'|';
            for(const auto& rule:p.skills)out<<registry->Skill(rule.skill)->name<<',';
            out<<'|'<<owner(p.owner)<<'\n';
        }
        // Parse allocates IDs in this process only. Never call Load or write runtime state.
        return out.good()?0:1;
    }catch(const std::exception& e){std::cerr<<e.what();return 1;}
}
