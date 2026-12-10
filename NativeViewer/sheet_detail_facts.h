#pragma once
#include <array>
#include <string>
#include <vector>

namespace updater { class Json; }
namespace native_viewer {
struct SheetDetailLine {
    std::wstring label, value;
};
struct SheetDetailGroup {
    std::wstring title;
    std::vector<SheetDetailLine> lines;
};
using SheetDetailPanels = std::array<std::vector<SheetDetailGroup>,5>;
struct ModelSheetDetails {
    std::vector<SheetDetailGroup> material;
    std::array<std::vector<SheetDetailGroup>,2> lighting;
    std::array<std::wstring,2> lighting_titles;
    std::vector<SheetDetailGroup> luminance;
};
ModelSheetDetails model_sheet_details(const updater::Json& material, const updater::Json& frames);
SheetDetailPanels sheet_detail_panels(const updater::Json& material, const updater::Json& frames);
}
