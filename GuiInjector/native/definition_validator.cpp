// CLI for the launcher-owned compiled catalogue/definition reader.
#include "registry/offline_content.h"
#include <iostream>
#include <stdexcept>

int wmain(int argc, wchar_t** argv) {
    try {
        if(argc==7&&std::wstring(argv[1])==L"--catalogues")return wo_infrastructure::registry::ValidateEditorCatalogues(argv[2],argv[3],argv[4],argv[5],argv[6]);
        if(argc==8&&std::wstring(argv[1])==L"--costs")return wo_infrastructure::registry::ValidateEditorDefinition(argv[2],argv[3],argv[4],argv[5],argv[7],argv[6],true);
        if (argc >= 5 && std::wstring(argv[1]) == L"--rail-classes") {
            using namespace wo_infrastructure::registry;
            CataloguePreviewFiles drafts;
            std::vector<RailClassAssetValidation> assets;
            for (int i = 5; i < argc;) {
                const std::wstring option(argv[i++]);
                if (option == L"--draft" && i + 1 < argc) {
                    const auto source = fs::absolute(argv[i]).lexically_normal();
                    const auto draft = fs::absolute(argv[i + 1]).lexically_normal();
                    if (!drafts.emplace(source, draft).second)
                        throw std::runtime_error("Duplicate rail catalogue draft.");
                    i += 2;
                } else if (option == L"--asset" && i + 2 < argc) {
                    assets.push_back({argv[i], argv[i + 1], argv[i + 2]});
                    i += 3;
                } else {
                    throw std::runtime_error("Invalid rail class validation option.");
                }
            }
            return ValidateEditorRailClasses(argv[2], argv[3], argv[4], drafts, assets);
        }
        if (argc != 6) throw std::runtime_error("Expected staged-config candidate.bak vfx-root media-root result-file.");
        return wo_infrastructure::registry::ValidateEditorDefinition(argv[1], argv[2], argv[3], argv[4], argv[5]);
    } catch (const std::exception& error) { std::cerr << error.what() << '\n'; return 1; }
}



