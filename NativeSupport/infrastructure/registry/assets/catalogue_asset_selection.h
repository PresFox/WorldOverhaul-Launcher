#pragma once
#include <string>

namespace wo_infrastructure::registry {

// One complete design per family. Era selection happens within that design.
struct CatalogueSetSelection {
    std::wstring levelCrossingsId{L"native_1"};
    std::wstring junctionsId{L"native_1"};
    std::wstring railSignalsId{L"native_1"};
};

} // namespace wo_infrastructure::registry
