#include "settings.h"
#include "util.h"

#include <map>
#include <set>
#include <stdexcept>
#include <vector>

namespace updater {
namespace {

// Keep the same supported encodings as the managed manifest reader. Unmarked
// files are UTF-8. Never replace invalid input with substitution characters.
struct SettingsText {
    std::wstring text;
    std::string bom;
    unsigned width = 1;
    bool big_endian = false;

    explicit SettingsText(std::string_view bytes) {
        using namespace std::string_view_literals;
        if (bytes.starts_with("\xff\xfe\0\0"sv)) width = 4;
        else if (bytes.starts_with("\0\0\xfe\xff"sv)) { width = 4; big_endian = true; }
        else if (bytes.starts_with("\xff\xfe"sv)) width = 2;
        else if (bytes.starts_with("\xfe\xff"sv)) { width = 2; big_endian = true; }
        const auto prefix = width > 1 ? width : bytes.starts_with("\xef\xbb\xbf"sv) ? 3u : 0u;
        bom = bytes.substr(0, prefix);
        bytes.remove_prefix(prefix);
        if (width == 1) text = ToWide(bytes);
        else {
            if (bytes.size() % width) throw std::runtime_error("incomplete Unicode settings character");
            for (std::size_t i = 0; i < bytes.size(); i += width) {
                unsigned ch = 0;
                for (unsigned j = 0; j < width; ++j)
                    ch = (ch << 8) | static_cast<unsigned char>(bytes[i + (big_endian ? j : width - j - 1)]);
                if (width == 4 && (ch > 0x10ffff || (ch >= 0xd800 && ch <= 0xdfff)))
                    throw std::runtime_error("invalid UTF-32 settings character");
                if (ch > 0xffff) {
                    ch -= 0x10000;
                    text += static_cast<wchar_t>(0xd800 + (ch >> 10));
                    ch = 0xdc00 + (ch & 0x3ff);
                }
                text += static_cast<wchar_t>(ch);
            }
            if (width == 2 && ToWide(ToUtf8(text)) != text) throw std::runtime_error("invalid UTF-16 settings character");
        }
        if (text.find(L'\0') != std::wstring::npos) throw std::runtime_error("settings contain a NUL character");
    }

    std::string Encode(const std::wstring& updated) const {
        if (width == 1) return bom + ToUtf8(updated);
        std::string bytes = bom;
        for (std::size_t i = 0; i < updated.size(); ++i) {
            unsigned ch = updated[i];
            if (width == 4 && ch >= 0xd800 && ch <= 0xdbff)
                ch = 0x10000 + ((ch - 0xd800) << 10) + (updated.at(++i) - 0xdc00);
            for (unsigned j = 0; j < width; ++j)
                bytes += static_cast<char>(ch >> (8 * (big_endian ? width - j - 1 : j)));
        }
        return bytes;
    }
};

std::wstring_view TrimRow(std::wstring_view value) {
    constexpr auto space = L" \t\f\v";
    const auto first = value.find_first_not_of(space);
    if (first == value.npos) return {};
    return value.substr(first, value.find_last_not_of(space) - first + 1);
}

struct Row {
    std::wstring key;
    std::size_t begin, end;
    std::wstring_view line;
};
struct Section {
    std::wstring name;
    std::set<std::wstring> keys;
    std::vector<Row> rows;
    std::size_t end = 0;
};

// Rows refer to the unmodified text. The end of a section is the insertion
// point for its new settings, including the unnamed section at the top.
struct Settings {
    std::map<std::wstring, Section> sections;
    std::vector<std::wstring> order;

    Settings(std::wstring_view text, bool defaults) {
        order.emplace_back();
        auto* current = &sections[L""];
        for (std::size_t start = 0; start < text.size();) {
            const auto begin = start;
            auto end = text.find_first_of(L"\r\n", start);
            if (end == text.npos) end = text.size();
            start = end;
            if (start < text.size() && text[start] == L'\r') ++start;
            if (start < text.size() && text[start] == L'\n') ++start;
            const auto raw = text.substr(begin, end - begin);
            const auto line = TrimRow(raw);
            if (line.empty() || line.front() == L'#' || line.front() == L';' || line.starts_with(L"//")) continue;
            if (line.front() == L'[') {
                const auto close = line.find(L']');
                if (close == line.npos || TrimRow(line.substr(1, close - 1)).empty())
                    throw std::runtime_error("invalid settings section");
                current->end = begin;
                const auto name = TrimRow(line.substr(1, close - 1));
                const auto [it, added] = sections.try_emplace(ToLower(name));
                current = &it->second;
                if (added) {
                    order.push_back(it->first);
                    current->name = name;
                }
                continue;
            }
            const auto split = line.front() == L'$' ? line.find_first_of(L" \t=") : line.find(L'=');
            if (split == line.npos || !split) {
                if (defaults) throw std::runtime_error("expected key=value or $TOKEN value in defaults");
                continue;
            }
            const auto key = ToLower(TrimRow(line.substr(0, split)));
            if (!current->keys.insert(key).second && defaults)
                throw std::runtime_error("duplicate default setting: " + ToUtf8(key));
            current->rows.push_back({key, begin, start, raw});
        }
        current->end = text.size();
    }
};

std::wstring Merge(const std::wstring& text, const Settings& defaults, const std::wstring& supplied) {
    const Settings local(text, false);
    const auto first = text.find_first_of(L"\r\n");
    const std::wstring newline = first == text.npos ? (supplied.find(L"\r\n") == supplied.npos ? L"\n" : L"\r\n")
        : text.substr(first, text.compare(first, 2, L"\r\n") == 0 ? 2 : 1);
    struct Edit { std::size_t skip = 0; std::wstring add; };
    std::map<std::size_t, Edit> edits;
    for (const auto& [name, section] : local.sections) {
        const auto found = defaults.sections.find(name);
        for (const auto& row : section.rows)
            if (found == defaults.sections.end() || !found->second.keys.contains(row.key))
                edits[row.begin].skip = row.end - row.begin;
    }
    std::wstring new_sections;
    for (const auto& name : defaults.order) {
        const auto& section = defaults.sections.at(name);
        const auto found = local.sections.find(name);
        if (found == local.sections.end()) {
            if (section.rows.empty()) continue;
            new_sections += L"[" + section.name + L"]" + newline;
            for (const auto& row : section.rows) new_sections.append(row.line).append(newline);
        } else {
            for (const auto& row : section.rows)
                if (!found->second.keys.contains(row.key))
                    edits[found->second.end].add.append(row.line).append(newline);
        }
    }
    if (!new_sections.empty()) edits[text.size()].add += new_sections;
    std::wstring result;
    std::size_t cursor = 0;
    for (const auto& [at, edit] : edits) {
        result.append(text, cursor, at - cursor);
        if (!edit.add.empty() && !result.empty() && result.back() != L'\n' && result.back() != L'\r') result += newline;
        result += edit.add;
        cursor = at + edit.skip;
    }
    return result.append(text, cursor);
}

} // namespace

bool CompareSettingsFile(const std::wstring& source, const std::wstring& destination, const std::string& sha256,
                         CompareMode mode, std::string& error) {
    try {
        const auto bytes = ReadFileBytes(source);
        if (Sha256HexOfBuffer(bytes) != sha256) throw std::runtime_error("defaults do not match the manifest SHA-256");
        const SettingsText supplied(bytes);
        const Settings defaults(supplied.text, true);
        const auto info = QueryFileInfo(destination);
        if (!info.exists) {
            if (info.query_error != ERROR_FILE_NOT_FOUND && info.query_error != ERROR_PATH_NOT_FOUND)
                throw std::runtime_error(FormatWindowsError(info.query_error));
            if (mode == CompareMode::Inspect) return true;
            const auto temporary = WriteTemporarySibling(destination, bytes);
            if (!MoveFileIfAbsent(temporary, destination)) {
                const auto failure = GetLastError();
                DeleteFileIfExists(temporary);
                throw std::runtime_error("cannot install defaults: " + FormatWindowsError(failure));
            }
            if (ReadFileBytes(destination) != bytes) throw std::runtime_error("installed defaults changed during update");
        } else {
            if (info.is_directory || info.is_reparse_point) throw std::runtime_error("expected a regular settings file");
            const auto original = ReadFileBytes(destination);
            const SettingsText local(original);
            const auto merged = Merge(local.text, defaults, supplied.text);
            if (mode == CompareMode::Inspect || merged == local.text) return true;
            const auto updated = local.Encode(merged);
            WriteFileBytesAtomic(destination, updated, &original);
            if (ReadFileBytes(destination) != updated) throw std::runtime_error("merged settings changed during update");
        }
        return true;
    } catch (const std::exception& failure) {
        error = failure.what();
        return false;
    }
}
} // namespace updater
