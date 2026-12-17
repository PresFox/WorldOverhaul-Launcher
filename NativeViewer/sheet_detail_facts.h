#pragma once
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
std::vector<SheetDetailGroup> model_sheet_luminance(const updater::Json& frames);
}
