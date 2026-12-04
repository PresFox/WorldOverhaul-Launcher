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
SheetDetailPanels sheet_detail_panels(const updater::Json& material, const updater::Json& frames);
}
