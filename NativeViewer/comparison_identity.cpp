#include "comparison_identity.h"
#include "registry/offline_content.h"
#include <fstream>
#include <iomanip>
#include <locale>
#include <sstream>
#include <unordered_set>

namespace native_viewer {

std::optional<ComparisonToolIdentity> comparison_road_identity(const std::filesystem::path& runtime_root,
                                                              const std::wstring& card) {
    // Infrastructure records both native and allocated road identities here.
    // Reading this one ledger never allocates an ID or loads a material.
    std::ifstream input(runtime_root / L"state/infrastructure/roads/type_ids.state");
    if (!input || card.empty()) return std::nullopt;
    const auto wanted = wo_infrastructure::registry::OfflineUtf8(card);
    std::optional<ComparisonToolIdentity> found;
    std::unordered_set<std::string> names;
    std::string line;
    bool version_seen = false;
    while (std::getline(input, line)) {
        if (line.starts_with("\xEF\xBB\xBF")) line.erase(0, 3);
        std::istringstream row(line);
        row.imbue(std::locale::classic());
        std::string token;
        if (!(row >> token) || token.starts_with('#')) continue;
        for (char& c : token) if (c >= 'a' && c <= 'z') c -= 'a' - 'A';
        std::string extra;
        if (token == "$FORMAT_VERSION") {
            std::string version;
            if (version_seen || !(row >> version) || version != "1" || row >> extra) return std::nullopt;
            version_seen = true;
            continue;
        }
        std::string name;
        int main_type{}, sub_type{};
        if (token != "$ROAD_TYPE" || !(row >> std::quoted(name) >> main_type >> sub_type) ||
            sub_type < 0 || row >> extra || !names.insert(name).second) return std::nullopt;
        if (name == wanted) found = ComparisonToolIdentity{0, main_type, sub_type};
    }
    return input.bad() ? std::nullopt : found;
}
}
