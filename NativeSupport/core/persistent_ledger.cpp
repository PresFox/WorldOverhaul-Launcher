#include "persistent_ledger.h"

#include <Windows.h>

#include <algorithm>
#include <fstream>
#include <limits>
#include <set>
#include <sstream>
#include <stdexcept>

// Moved here from construction_registry.cpp (2026-10-20) unchanged, so the
// construction ledgers and the building type ledger share one implementation.
namespace world_overhaul::core::ledger {

std::string Canonical(const std::string_view text) {
    std::string value(text);
    for (auto& c : value) if (c >= 'a' && c <= 'z') c -= 'a' - 'A';
    return value;
}

bool Identifier(const std::string_view value) noexcept {
    return !value.empty() && std::all_of(value.begin(), value.end(), [](const char c) {
        return (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '_';
    });
}

bool LedgerName(const std::string_view value) noexcept {
    const auto dot = value.find('.');
    if (dot == std::string_view::npos) return Identifier(value);
    return Identifier(value.substr(0, dot)) && Identifier(value.substr(dot + 1));
}

std::vector<Row> Rows(std::string_view text) {
    if (text.starts_with("\xEF\xBB\xBF")) text.remove_prefix(3);
    std::istringstream input{std::string(text)};
    std::vector<Row> result;
    std::string line;
    std::size_t number{};
    while (std::getline(input, line)) {
        ++number;
        const auto start = line.find_first_not_of(" \t\r");
        if (start == std::string::npos || line[start] == '#') continue;
        std::istringstream fields(line);
        Row row{number, {}};
        std::string word;
        while (fields >> word) row.words.push_back(Canonical(word));
        result.push_back(std::move(row));
    }
    return result;
}

std::string ReadFile(const std::filesystem::path& file) {
    std::ifstream input(file, std::ios::binary);
    if (!input) throw std::runtime_error("cannot read file");
    std::ostringstream text;
    text << input.rdbuf();
    if (input.bad()) throw std::runtime_error("file read failed");
    return text.str();
}

void WriteFileAtomic(const std::filesystem::path& file, const std::string_view text) {
    if (std::filesystem::exists(file) && ReadFile(file) == text) return;
    auto temporary = file;
    temporary += L".tmp";
    {
        std::ofstream output(temporary, std::ios::binary | std::ios::trunc);
        if (!output || !output.write(text.data(), static_cast<std::streamsize>(text.size())) ||
            !output.flush()) throw std::runtime_error("temporary state write failed");
    }
    if (ReadFile(temporary) != text) throw std::runtime_error("temporary state verification failed");
    if (!MoveFileExW(temporary.c_str(), file.c_str(), MOVEFILE_REPLACE_EXISTING | MOVEFILE_WRITE_THROUGH))
        throw std::runtime_error("atomic file replacement failed");
}

void ValidateIdentities(const std::vector<Identity>& ids, const int minimum) {
    std::set<std::string> names;
    std::set<int> numbers;
    for (const auto& identity : ids) {
        if (!(LedgerName(identity.name) && identity.name == Canonical(identity.name) &&
                identity.id >= minimum && names.insert(identity.name).second &&
                numbers.insert(identity.id).second))
            throw Failure{0, "corrupt or conflicting persistent identity; IDs will not be regenerated"};
    }
}

int Allocate(std::vector<Identity>& ids, const std::string& name, const int minimum) {
    int next = minimum;
    for (const auto& identity : ids) {
        if (identity.name == name) return identity.id;
        if (identity.id >= std::numeric_limits<int>::max()) throw Failure{0, "persistent ID space exhausted"};
        next = std::max(next, identity.id + 1);
    }
    ids.push_back({name, next});
    return next;
}

}  // namespace world_overhaul::core::ledger
