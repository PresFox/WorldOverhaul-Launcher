#include "sheet_detail_facts.h"
#include "../InjectorUpdater/src/json.h"
#include <windows.h>
#include <array>
#include <charconv>
#include <limits>
#include <stdexcept>
#include <string_view>

namespace native_viewer {
namespace {
using updater::Json;
using Groups = std::vector<SheetDetailGroup>;

std::wstring wide(std::string_view text) {
    if (text.empty()) return {};
    if (text.size() > (std::numeric_limits<int>::max)())
        throw std::length_error("Sheet detail text is too long");
    const auto bytes = static_cast<int>(text.size());
    const int size = MultiByteToWideChar(CP_UTF8, MB_ERR_INVALID_CHARS, text.data(), bytes, nullptr, 0);
    if (!size) throw std::runtime_error("Invalid UTF-8 in sheet details");
    std::wstring output(size,L'\0');
    MultiByteToWideChar(CP_UTF8, MB_ERR_INVALID_CHARS, text.data(), bytes, output.data(), size);
    return output;
}

std::wstring display(const Json* value) {
    if (!value || value->is_null()) return L"Unavailable";
    if (value->is_bool()) return value->as_bool() ? L"On" : L"Off";
    if (value->is_string()) return value->as_string().empty() ? L"Empty" : wide(value->as_string());
    if (value->is_integer()) return std::to_wstring(value->as_int64());
    if (value->is_number()) {
        // Native shader and post parameters are floats stored in JSON doubles.
        // Print the shortest decimal that recovers the original native value.
        char chars[64];
        const double n = value->as_number();
        const float f = static_cast<float>(n);
        auto result = static_cast<double>(f) == n
            ? std::to_chars(chars,chars+sizeof(chars),f)
            : std::to_chars(chars,chars+sizeof(chars),n);
        if (result.ec != std::errc{}) throw std::runtime_error("Cannot format a sheet detail number");
        return wide(std::string_view(chars,static_cast<size_t>(result.ptr-chars)));
    }
    if (value->is_array()) {
        std::wstring text;
        for (const auto& item : value->items()) {
            if (!text.empty()) text += L", ";
            text += display(&item);
        }
        return text.empty() ? L"None" : text;
    }
    return wide(value->dump());
}

}

std::vector<SheetDetailGroup> model_sheet_luminance(const updater::Json& frames) {
    std::array<const Json*,11> captures{};
    for (const auto& frame : frames.items()) {
        const auto row=frame.at("sheetRow").as_int64(), col=frame.at("sheetColumn").as_int64();
        if (row<1 || row>4 || col<0 || col>2 || (row==4 && col==2))
            throw std::invalid_argument("Invalid model sheet coordinates in frame metadata");
        const auto index=static_cast<size_t>((row-1)*3+col);
        if (captures[index]) throw std::invalid_argument("Duplicate camera pose in model sheet metadata");
        captures[index]=&frame;
    }

    Groups luminance{{L"Day",{}},{L"Night",{}}};
    for (size_t index=0; index<captures.size(); ++index) {
        const auto* frame=captures[index];
        const size_t phase=index==captures.size()-1?1:0;
        if (!frame || frame->string_at("phase")!=(phase==0?"day":"night"))
            throw std::invalid_argument("Model sheet frame has an unexpected lighting phase");
        const auto pose=display(frame->find("pose"));
        const auto& post=frame->at("post");
        luminance[phase].lines.push_back({pose,
            display(post.find("measuredLuminance"))+L" / "+display(post.find("adaptedLuminance"))});
    }
    return luminance;
}
}
