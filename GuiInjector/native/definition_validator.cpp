// CLI for the launcher-owned compiled catalogue/definition reader.
#include "registry/offline_content.h"
#include <iostream>
#include <stdexcept>

int wmain(int argc, wchar_t** argv) {
    try {
        if(argc==7&&std::wstring(argv[1])==L"--catalogues")return wo_infrastructure::registry::ValidateEditorCatalogues(argv[2],argv[3],argv[4],argv[5],argv[6]);
        if(argc==8&&std::wstring(argv[1])==L"--costs")return wo_infrastructure::registry::ValidateEditorDefinition(argv[2],argv[3],argv[4],argv[5],argv[7],argv[6],true);
        if (argc == 5 && std::wstring(argv[1]) == L"--rail-classes") return wo_infrastructure::registry::ValidateEditorRailClasses(argv[2], argv[3], argv[4]);
        if (argc != 6) throw std::runtime_error("Expected staged-config candidate.bak vfx-root media-root result-file.");
        return wo_infrastructure::registry::ValidateEditorDefinition(argv[1], argv[2], argv[3], argv[4], argv[5]);
    } catch (const std::exception& error) { std::cerr << error.what() << '\n'; return 1; }
}



