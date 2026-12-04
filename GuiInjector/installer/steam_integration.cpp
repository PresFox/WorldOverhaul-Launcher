#include "steam_integration.hpp"
#include <algorithm>
#include <chrono>
#include <cstring>
#include <ctime>
#include <fstream>
#include <set>
#include <sstream>
#include <stdexcept>
#include <system_error>
#include <thread>
#ifdef _WIN32
#include <windows.h>
#include <bcrypt.h>
#include <sddl.h>
#include <shlobj.h>
#include <tlhelp32.h>
#endif

namespace steam_integration {
namespace {

[[noreturn]] void fail(const std::string& what) { throw std::runtime_error(what); }

// Case-insensitive containment with a real path boundary, used to reject a
// recovery journal that names a catalogue or artwork file outside the Steam
// client selected in this session.
bool path_is_within(const fs::path& path, const fs::path& root) {
    const std::string child = canonical_path(path);
    const std::string parent = canonical_path(root);
    if (child.empty() || parent.empty() || child.size() <= parent.size()) return false;
    if (child.compare(0, parent.size(), parent) != 0) return false;
    const char boundary = child[parent.size()];
    return boundary == '\\' || boundary == '/';
}

std::string hex_bytes(const std::vector<uint8_t>& bytes) {
    static const char digits[] = "0123456789abcdef";
    std::string text;
    text.reserve(bytes.size() * 2);
    for (uint8_t byte : bytes) {
        text.push_back(digits[byte >> 4]);
        text.push_back(digits[byte & 0x0F]);
    }
    return text;
}

std::string trim(const std::string& value) {
    size_t begin = value.find_first_not_of(" \t\r\n");
    if (begin == std::string::npos) return {};
    size_t end = value.find_last_not_of(" \t\r\n");
    return value.substr(begin, end - begin + 1);
}

struct JsonReader {
    const std::string& text;
    size_t position = 0;

    [[noreturn]] void fail(const std::string& what) const {
        throw std::runtime_error(what + " at offset " + std::to_string(position));
    }
    void space() {
        while (position < text.size() && (text[position] == ' ' || text[position] == '\t' ||
               text[position] == '\r' || text[position] == '\n')) ++position;
    }
    char take() {
        if (position >= text.size()) fail("truncated JSON");
        return text[position++];
    }
    void expect(char value) {
        if (take() != value) fail("expected JSON token");
    }
    std::string literal(const char* value) {
        size_t length = std::strlen(value);
        if (text.compare(position, length, value) != 0) fail("invalid JSON literal");
        position += length;
        return value;
    }
    std::string string() {
        expect('"');
        std::string out;
        while (true) {
            char value = take();
            if (value == '"') return out;
            if (value != '\\') { out.push_back(value); continue; }
            char escape = take();
            switch (escape) {
                case '"': out.push_back('"'); break;
                case '\\': out.push_back('\\'); break;
                case '/': out.push_back('/'); break;
                case 'b': out.push_back('\b'); break;
                case 'f': out.push_back('\f'); break;
                case 'n': out.push_back('\n'); break;
                case 'r': out.push_back('\r'); break;
                case 't': out.push_back('\t'); break;
                case 'u': {
                    unsigned code = 0;
                    for (int i = 0; i < 4; ++i) {
                        char digit = take();
                        code <<= 4;
                        if (digit >= '0' && digit <= '9') code |= static_cast<unsigned>(digit - '0');
                        else if (digit >= 'a' && digit <= 'f') code |= static_cast<unsigned>(digit - 'a' + 10);
                        else if (digit >= 'A' && digit <= 'F') code |= static_cast<unsigned>(digit - 'A' + 10);
                        else fail("invalid JSON escape");
                    }
                    if (code < 0x80) out.push_back(static_cast<char>(code));
                    else if (code < 0x800) {
                        out.push_back(static_cast<char>(0xC0 | (code >> 6)));
                        out.push_back(static_cast<char>(0x80 | (code & 0x3F)));
                    } else {
                        out.push_back(static_cast<char>(0xE0 | (code >> 12)));
                        out.push_back(static_cast<char>(0x80 | ((code >> 6) & 0x3F)));
                        out.push_back(static_cast<char>(0x80 | (code & 0x3F)));
                    }
                    break;
                }
                default: fail("unsupported JSON escape");
            }
        }
    }
    Json value() {
        space();
        char next = position < text.size() ? text[position] : '\0';
        switch (next) {
            case '{': {
                ++position;
                Json object = Json::object();
                space();
                if (position < text.size() && text[position] == '}') { ++position; return object; }
                while (true) {
                    space();
                    if (position < text.size() && text[position] != '"') fail("expected JSON member name");
                    std::string name = string();
                    space();
                    expect(':');
                    object.members.emplace_back(std::move(name), value());
                    space();
                    char separator = take();
                    if (separator == ',') continue;
                    if (separator == '}') return object;
                    fail("expected ',' or '}'");
                }
            }
            case '[': {
                ++position;
                Json array = Json::array();
                space();
                if (position < text.size() && text[position] == ']') { ++position; return array; }
                while (true) {
                    array.items.push_back(value());
                    space();
                    char separator = take();
                    if (separator == ',') continue;
                    if (separator == ']') return array;
                    fail("expected ',' or ']'");
                }
            }
            case '"': {
                Json result = Json::string(string());
                return result;
            }
            case 't': literal("true"); { Json result; result.kind = Json::Kind::Boolean; result.boolean = true; return result; }
            case 'f': literal("false"); { Json result; result.kind = Json::Kind::Boolean; result.boolean = false; return result; }
            case 'n': literal("null"); return Json();
            default: break;
        }
        if (next == '-' || (next >= '0' && next <= '9')) {
            size_t begin = position;
            if (position < text.size() && text[position] == '-') ++position;
            while (position < text.size() && text[position] >= '0' && text[position] <= '9') ++position;
            if (position < text.size() && text[position] == '.') {
                ++position;
                while (position < text.size() && text[position] >= '0' && text[position] <= '9') ++position;
            }
            if (position < text.size() && (text[position] == 'e' || text[position] == 'E')) {
                ++position;
                if (position < text.size() && (text[position] == '+' || text[position] == '-')) ++position;
                while (position < text.size() && text[position] >= '0' && text[position] <= '9') ++position;
            }
            Json result;
            result.kind = Json::Kind::Number;
            result.number = std::strtod(text.substr(begin, position - begin).c_str(), nullptr);
            return result;
        }
        fail("unexpected JSON value");
    }
};

std::string escape_json(const std::string& value) {
    std::string out;
    out.reserve(value.size() + 8);
    for (char character : value) {
        switch (character) {
            case '"': out += "\\\""; break;
            case '\\': out += "\\\\"; break;
            case '\n': out += "\\n"; break;
            case '\r': out += "\\r"; break;
            case '\t': out += "\\t"; break;
            default:
                if (static_cast<unsigned char>(character) < 0x20) {
                    static const char digits[] = "0123456789abcdef";
                    out += "\\u00";
                    out.push_back(digits[(character >> 4) & 0x0F]);
                    out.push_back(digits[character & 0x0F]);
                } else {
                    out.push_back(character);
                }
        }
    }
    return out;
}

std::string number_text(double value) {
    if (value == static_cast<double>(static_cast<long long>(value)))
        return std::to_string(static_cast<long long>(value));
    std::ostringstream stream;
    stream.precision(17);
    stream << value;
    return stream.str();
}

void dump_into(const Json& value, std::string& out, int indent, int depth) {
    std::string pad = indent ? std::string((depth + 1) * indent, ' ') : std::string();
    std::string close = indent ? std::string(depth * indent, ' ') : std::string();
    switch (value.kind) {
        case Json::Kind::Null: out += "null"; break;
        case Json::Kind::Boolean: out += value.boolean ? "true" : "false"; break;
        case Json::Kind::Number: out += number_text(value.number); break;
        case Json::Kind::String: out += '"' + escape_json(value.text) + '"'; break;
        case Json::Kind::Array:
            if (value.items.empty()) { out += "[]"; break; }
            out += "[\n";
            for (size_t index = 0; index < value.items.size(); ++index) {
                out += pad;
                dump_into(value.items[index], out, indent, depth + 1);
                out += index + 1 == value.items.size() ? "\n" : ",\n";
            }
            out += close + "]";
            break;
        case Json::Kind::Object:
            if (value.members.empty()) { out += "{}"; break; }
            out += "{\n";
            for (size_t index = 0; index < value.members.size(); ++index) {
                out += pad + '"' + escape_json(value.members[index].first) + "\": ";
                dump_into(value.members[index].second, out, indent, depth + 1);
                out += index + 1 == value.members.size() ? "\n" : ",\n";
            }
            out += close + "}";
            break;
    }
}

#ifdef _WIN32
std::vector<uint8_t> sha256(const uint8_t* data, size_t size) {
    BCRYPT_ALG_HANDLE algorithm = nullptr;
    BCRYPT_HASH_HANDLE hash = nullptr;
    DWORD object_size = 0, hash_size = 0, produced = 0;
    if (BCryptOpenAlgorithmProvider(&algorithm, BCRYPT_SHA256_ALGORITHM, nullptr, 0) < 0)
        fail("cannot initialize SHA-256");
    if (BCryptGetProperty(algorithm, BCRYPT_OBJECT_LENGTH, reinterpret_cast<PUCHAR>(&object_size),
                          sizeof(object_size), &produced, 0) < 0 ||
        BCryptGetProperty(algorithm, BCRYPT_HASH_LENGTH, reinterpret_cast<PUCHAR>(&hash_size),
                          sizeof(hash_size), &produced, 0) < 0) {
        BCryptCloseAlgorithmProvider(algorithm, 0);
        fail("cannot size the SHA-256 state");
    }
    std::vector<uint8_t> object(object_size), digest(hash_size);
    if (BCryptCreateHash(algorithm, &hash, object.data(), object_size, nullptr, 0, 0) < 0) {
        BCryptCloseAlgorithmProvider(algorithm, 0);
        fail("cannot create a SHA-256 hash");
    }
    NTSTATUS status = size ? BCryptHashData(hash, const_cast<PUCHAR>(data), static_cast<ULONG>(size), 0) : 0;
    if (status >= 0) status = BCryptFinishHash(hash, digest.data(), hash_size, 0);
    BCryptDestroyHash(hash);
    BCryptCloseAlgorithmProvider(algorithm, 0);
    if (status < 0) fail("cannot compute the SHA-256 digest");
    return digest;
}
#else
std::vector<uint8_t> sha256(const uint8_t*, size_t) { fail("SHA-256 requires Windows"); }
#endif

// Tolerant text KeyValues reader for Steam's libraryfolders.vdf and appmanifest
// files. Keys are lowercased; comments are ignored. Protontricks and Steam own
// binary appinfo, so this never replaces the binary shortcut parser.
struct TextVdf {
    std::map<std::string, TextVdf> children;
    std::string value;
    bool has_value = false;

    const TextVdf* child(const std::string& key) const {
        auto found = children.find(key);
        return found == children.end() ? nullptr : &found->second;
    }
    std::string text() const { return value; }
};

std::vector<std::string> tokenize_vdf(const std::string& text) {
    std::vector<std::string> tokens;
    size_t position = 0;
    while (position < text.size()) {
        char current = text[position];
        if (current == ' ' || current == '\t' || current == '\r' || current == '\n' || current == '\0') {
            ++position;
            continue;
        }
        if (current == '/' && position + 1 < text.size() && text[position + 1] == '/') {
            while (position < text.size() && text[position] != '\n') ++position;
            continue;
        }
        if (current == '{' || current == '}') {
            tokens.emplace_back(1, current);
            ++position;
            continue;
        }
        if (current == '"') {
            ++position;
            std::string value;
            while (position < text.size() && text[position] != '"') {
                // Only the two escapes Steam emits are unescaped; a lone backslash
                // in a Windows path must survive unchanged.
                if (text[position] == '\\' && position + 1 < text.size() &&
                    (text[position + 1] == '\\' || text[position + 1] == '"'))
                    ++position;
                value.push_back(text[position++]);
            }
            if (position >= text.size()) fail("unterminated string in Steam metadata");
            ++position;
            tokens.push_back(std::move(value));
            continue;
        }
        std::string bare;
        while (position < text.size() && !std::strchr(" \t\r\n{}", text[position])) bare.push_back(text[position++]);
        tokens.push_back(std::move(bare));
    }
    return tokens;
}

TextVdf parse_text_vdf(const std::string& text) {
    std::vector<std::string> tokens = tokenize_vdf(text);
    TextVdf root;
    std::vector<TextVdf*> stack{&root};
    std::string pending;
    for (const auto& token : tokens) {
        if (token == "{") {
            if (pending.empty()) fail("malformed Steam metadata");
            TextVdf& child = stack.back()->children[lower_ascii(pending)];
            stack.push_back(&child);
            pending.clear();
        } else if (token == "}") {
            if (stack.size() < 2 || !pending.empty()) fail("malformed Steam metadata");
            stack.pop_back();
        } else if (pending.empty()) {
            pending = token;
        } else {
            stack.back()->value = token;
            stack.back()->has_value = true;
            pending.clear();
        }
    }
    if (stack.size() != 1 || !pending.empty()) fail("incomplete Steam metadata");
    return root;
}

std::string read_text_file(const fs::path& path) {
    std::ifstream stream(path, std::ios::binary);
    if (!stream) fail("cannot read " + to_utf8(path.native()));
    std::ostringstream buffer;
    buffer << stream.rdbuf();
    return buffer.str();
}

std::string join_path(const std::string& base, const std::string& leaf) {
    if (base.empty()) return leaf;
    if (leaf.empty()) return base;
    char last = base.back();
    if (last == '/' || last == '\\') return base + leaf;
    return base + "\\" + leaf;
}

}  // namespace
Json Json::object() { Json value; value.kind = Kind::Object; return value; }
Json Json::array() { Json value; value.kind = Kind::Array; return value; }
Json Json::string(std::string text) { Json value; value.kind = Kind::String; value.text = std::move(text); return value; }
Json Json::integer(long long number) { Json value; value.kind = Kind::Number; value.number = static_cast<double>(number); return value; }

const Json* Json::member(const std::string& key) const {
    for (const auto& entry : members)
        if (entry.first == key) return &entry.second;
    return nullptr;
}
void Json::set(const std::string& key, Json value) {
    for (auto& entry : members) {
        if (entry.first == key) { entry.second = std::move(value); return; }
    }
    members.emplace_back(key, std::move(value));
}
std::string Json::string_or(const std::string& key, const std::string& fallback) const {
    const Json* found = member(key);
    return found && found->kind == Kind::String ? found->text : fallback;
}
long long Json::integer_or(const std::string& key, long long fallback) const {
    const Json* found = member(key);
    return found && found->kind == Kind::Number ? static_cast<long long>(found->number) : fallback;
}

Json parse_json(const std::string& text) {
    JsonReader reader{text};
    Json value = reader.value();
    reader.space();
    if (reader.position != text.size()) reader.fail("trailing JSON content");
    return value;
}

std::string dump_json(const Json& value, int indent) {
    std::string out;
    dump_into(value, out, indent, 0);
    if (indent) out += "\n";
    return out;
}

std::string to_utf8(const std::wstring& text) {
#ifdef _WIN32
    if (text.empty()) return {};
    int length = WideCharToMultiByte(CP_UTF8, 0, text.data(), static_cast<int>(text.size()),
                                     nullptr, 0, nullptr, nullptr);
    if (length <= 0) return {};
    std::string out(static_cast<size_t>(length), '\0');
    WideCharToMultiByte(CP_UTF8, 0, text.data(), static_cast<int>(text.size()), out.data(), length, nullptr, nullptr);
    return out;
#else
    return std::string(text.begin(), text.end());
#endif
}

std::wstring to_wide(const std::string& text) {
#ifdef _WIN32
    if (text.empty()) return {};
    int length = MultiByteToWideChar(CP_UTF8, 0, text.data(), static_cast<int>(text.size()), nullptr, 0);
    if (length <= 0) return {};
    std::wstring out(static_cast<size_t>(length), L'\0');
    MultiByteToWideChar(CP_UTF8, 0, text.data(), static_cast<int>(text.size()), out.data(), length);
    return out;
#else
    return std::wstring(text.begin(), text.end());
#endif
}

std::string lower_ascii(std::string text) {
    for (char& character : text)
        if (character >= 'A' && character <= 'Z') character = static_cast<char>(character - 'A' + 'a');
    return text;
}

std::vector<uint8_t> read_bytes(const fs::path& path) {
    std::ifstream stream(path, std::ios::binary);
    if (!stream) fail("cannot read " + to_utf8(path.native()));
    return std::vector<uint8_t>(std::istreambuf_iterator<char>(stream), std::istreambuf_iterator<char>());
}

void write_bytes(const fs::path& path, const std::vector<uint8_t>& bytes) {
    if (path.has_parent_path()) fs::create_directories(path.parent_path());
    std::ofstream stream(path, std::ios::binary | std::ios::trunc);
    if (!stream) fail("cannot write " + to_utf8(path.native()));
    if (!bytes.empty()) stream.write(reinterpret_cast<const char*>(bytes.data()), static_cast<std::streamsize>(bytes.size()));
    stream.flush();
    if (!stream) fail("cannot write " + to_utf8(path.native()));
}

std::string sha256_bytes(const std::vector<uint8_t>& bytes) {
    return hex_bytes(sha256(bytes.data(), bytes.size()));
}

std::string sha256_file(const fs::path& path) {
    return sha256_bytes(read_bytes(path));
}

std::string canonical_path(const fs::path& path) {
    std::string text = to_utf8(path.lexically_normal().native());
    for (char& character : text) if (character == '/') character = '\\';
    while (text.size() > 1 && text.back() == '\\') text.pop_back();
    return lower_ascii(text);
}

namespace {

std::string now_stamp() {
    return std::to_string(static_cast<long long>(std::time(nullptr)));
}

void atomic_replace(const fs::path& target, const std::vector<uint8_t>& bytes) {
    if (target.has_parent_path()) fs::create_directories(target.parent_path());
    fs::path staging = target;
    staging += ".worldoverhaul-new";
    write_bytes(staging, bytes);
#ifdef _WIN32
    if (!MoveFileExW(staging.c_str(), target.c_str(), MOVEFILE_REPLACE_EXISTING | MOVEFILE_WRITE_THROUGH)) {
        std::error_code ignored;
        fs::remove(staging, ignored);
        fail("cannot replace " + to_utf8(target.native()));
    }
#else
    fs::rename(staging, target);
#endif
}

std::string hash_or_empty(const fs::path& path) {
    std::error_code error;
    if (!fs::exists(path, error)) return {};
    // An empty hash means "nothing there yet" to every caller. A path that
    // exists but cannot be read as a regular file must never be reported that
    // way, because the write plans would then treat its content as absent and
    // overwrite whatever is really there. That case fails closed instead.
    if (error) fail("WorldOverhaul could not inspect " + to_utf8(path.native()) + " (" + error.message() +
                    "); nothing was changed.");
    if (!fs::is_regular_file(path, error))
        fail("WorldOverhaul found something other than a file at " + to_utf8(path.native()) + "; nothing was changed.");
    return sha256_file(path);  // throws when the file exists but cannot be read
}

std::string json_text(const Json& value) { return dump_json(value, 2); }

std::string journal_state(const fs::path& state_file) { return to_utf8(state_file.native()); }

}  // namespace

// --- shortcut catalogue ---------------------------------------------------
Catalogue load_catalogue(const fs::path& shortcuts) {
    Catalogue result;
    std::error_code error;
    if (!fs::is_regular_file(shortcuts, error)) return result;
    result.raw = read_bytes(shortcuts);
    result.hash = sha256_bytes(result.raw);
    result.entries = steam_vdf::parse(result.raw);  // throws on malformed/unsupported input
    result.exists = true;
    return result;
}

std::string next_key(const std::vector<Node>& entries) {
    long long highest = -1;
    for (const auto& entry : entries) {
        if (entry.key.empty()) continue;
        bool digits = std::all_of(entry.key.begin(), entry.key.end(),
                                  [](char value) { return value >= '0' && value <= '9'; });
        if (!digits) continue;
        try { highest = std::max(highest, std::stoll(entry.key)); } catch (const std::exception&) {}
    }
    return std::to_string(highest + 1);
}

uint32_t unsigned_id(int32_t stored) { return static_cast<uint32_t>(stored); }

int32_t allocate_id(const std::vector<Node>& entries, const std::string& seed) {
    std::set<uint32_t> used;
    for (const auto& entry : entries) {
        int32_t value = 0;
        if (steam_vdf::int_of(entry.children, "appid", value)) used.insert(unsigned_id(value));
    }
    used.insert(static_cast<uint32_t>(base_game_id));
    uint32_t candidate = steam_vdf::crc32(seed) | 0x80000000u;
    for (int attempt = 0; used.count(candidate) && attempt < 4096; ++attempt)
        candidate = steam_vdf::crc32(seed + "#" + std::to_string(attempt)) | 0x80000000u;
    while (used.count(candidate)) ++candidate;  // last-resort linear probe
    return static_cast<int32_t>(candidate);
}

namespace {
std::string quoted_executable(const fs::path& executable) {
    return "\"" + to_utf8(executable.native()) + "\"";
}
std::string quoted_directory(const fs::path& directory) {
    std::string text = to_utf8(directory.native());
    if (text.empty() || (text.back() != '\\' && text.back() != '/')) text += "\\";
    return "\"" + text + "\"";
}
}  // namespace

Node make_entry(const std::string& key, const fs::path& executable, const fs::path& start_directory,
                const std::string& name, const std::string& launch_options, const fs::path& icon,
                int32_t id) {
    Node entry = Node::object(key);
    entry.children.push_back(Node::number("appid", id));
    entry.children.push_back(Node::text("AppName", name));
    entry.children.push_back(Node::text("Exe", quoted_executable(executable)));
    entry.children.push_back(Node::text("StartDir", quoted_directory(start_directory)));
    entry.children.push_back(Node::text("icon", to_utf8(icon.native())));
    entry.children.push_back(Node::text("ShortcutPath", ""));
    entry.children.push_back(Node::text("LaunchOptions", launch_options));
    entry.children.push_back(Node::number("IsHidden", 0));
    entry.children.push_back(Node::number("AllowDesktopConfig", 1));
    entry.children.push_back(Node::number("AllowOverlay", 1));
    entry.children.push_back(Node::number("OpenVR", 0));
    entry.children.push_back(Node::number("Devkit", 0));
    entry.children.push_back(Node::text("DevkitGameID", ""));
    entry.children.push_back(Node::number("DevkitOverrideAppID", 0));
    entry.children.push_back(Node::number("LastPlayTime", 0));
    entry.children.push_back(Node::text("FlatpakAppID", ""));
    entry.children.push_back(Node::object("tags"));
    return entry;
}

// --- discovery ------------------------------------------------------------
std::string Target::label() const {
    std::string text = to_utf8(root.native());
    return account.empty() ? text + " (Steam account not selected)" : text + " (user " + account + ")";
}
fs::path Target::userdata() const { return root / "userdata" / to_wide(account); }

namespace {
#ifdef _WIN32
std::wstring registry_string(HKEY hive, const wchar_t* subkey, const wchar_t* name) {
    DWORD type = 0, size = 0;
    if (RegGetValueW(hive, subkey, name, RRF_RT_REG_SZ | RRF_RT_REG_EXPAND_SZ, &type, nullptr, &size) != ERROR_SUCCESS ||
        size < sizeof(wchar_t))
        return {};
    std::wstring value(size / sizeof(wchar_t), L'\0');
    if (RegGetValueW(hive, subkey, name, RRF_RT_REG_SZ | RRF_RT_REG_EXPAND_SZ, &type, value.data(), &size) != ERROR_SUCCESS)
        return {};
    while (!value.empty() && value.back() == L'\0') value.pop_back();
    return value;
}
#endif

void add_unique_path(std::vector<fs::path>& paths, const fs::path& candidate) {
    if (candidate.empty()) return;
    std::string key = canonical_path(candidate);
    for (const auto& path : paths) if (canonical_path(path) == key) return;
    paths.push_back(candidate.lexically_normal());
}
}  // namespace

std::vector<fs::path> steam_roots() {
    std::vector<fs::path> roots;
#ifdef _WIN32
    std::wstring current = registry_string(HKEY_CURRENT_USER, L"Software\\Valve\\Steam", L"SteamPath");
    if (!current.empty()) add_unique_path(roots, fs::path(current));
    std::wstring machine = registry_string(HKEY_LOCAL_MACHINE, L"SOFTWARE\\WOW6432Node\\Valve\\Steam", L"InstallPath");
    if (machine.empty()) machine = registry_string(HKEY_LOCAL_MACHINE, L"SOFTWARE\\Valve\\Steam", L"InstallPath");
    if (!machine.empty()) add_unique_path(roots, fs::path(machine));
    for (const wchar_t* variable : {L"ProgramFiles(x86)", L"ProgramFiles", L"ProgramW6432"}) {
        DWORD size = GetEnvironmentVariableW(variable, nullptr, 0);
        if (!size) continue;
        std::wstring value(size, L'\0');
        DWORD written = GetEnvironmentVariableW(variable, value.data(), size);
        if (!written || written >= size) continue;
        value.resize(written);
        add_unique_path(roots, fs::path(value) / L"Steam");
    }
#endif
    std::vector<fs::path> present;
    for (const auto& path : roots) {
        std::error_code error;
        if (fs::is_directory(path, error)) present.push_back(path);
    }
    return present;
}

std::vector<Target> registration_targets(const std::vector<fs::path>& roots) {
    std::vector<Target> targets;
    std::set<std::string> seen;
    for (const auto& root : roots) {
        std::vector<std::string> accounts;
        std::error_code error;
        fs::path userdata = root / "userdata";
        if (fs::is_directory(userdata, error)) {
            for (const auto& entry : fs::directory_iterator(userdata, error)) {
                if (!entry.is_directory()) continue;
                std::string name = to_utf8(entry.path().filename().native());
                if (name.empty() || !std::all_of(name.begin(), name.end(),
                                                 [](char value) { return value >= '0' && value <= '9'; }))
                    continue;
                accounts.push_back(name);
            }
        }
        std::sort(accounts.begin(), accounts.end());
        if (accounts.empty()) {
            Target target{root, ""};
            if (seen.insert(canonical_path(root)).second) targets.push_back(target);
        } else {
            for (const auto& account : accounts) {
                Target target{root, account};
                if (seen.insert(canonical_path(root) + "\\" + account).second) targets.push_back(target);
            }
        }
    }
    return targets;
}

std::vector<fs::path> detect_game_executables(const std::vector<std::string>& registered,
                                             const std::vector<fs::path>& roots) {
    std::vector<fs::path> found;
    for (const std::string& value : registered) {
        if (value.empty()) continue;
        fs::path exe = to_wide(value);
        if (lower_ascii(to_utf8(exe.filename().native())) != "soviet64.exe") continue;
        std::error_code error;
        if (fs::is_regular_file(exe, error)) add_unique_path(found, exe);
    }
    for (const auto& root : roots) {
        std::vector<fs::path> libraries{root};
        try {
            TextVdf index = parse_text_vdf(read_text_file(root / "steamapps" / "libraryfolders.vdf"));
            if (const TextVdf* section = index.child("libraryfolders")) {
                for (const auto& item : section->children) {
                    const TextVdf& entry = item.second;
                    if (entry.has_value) {
                        add_unique_path(libraries, to_wide(entry.value));
                        continue;
                    }
                    if (const TextVdf* path = entry.child("path"))
                        if (path->has_value) add_unique_path(libraries, to_wide(path->value));
                }
            }
        } catch (const std::exception&) {
            // A missing or unreadable library index is not fatal: the standard
            // SteamApps/common location below still applies.
        }
        for (const auto& library : libraries) {
            fs::path steamapps = library / "steamapps";
            std::error_code error;
            if (fs::is_directory(steamapps, error)) {
                for (const auto& entry : fs::directory_iterator(steamapps, error)) {
                    std::string name = lower_ascii(to_utf8(entry.path().filename().native()));
                    if (name.rfind("appmanifest_", 0) != 0 || !entry.is_regular_file()) continue;
                    try {
                        TextVdf manifest = parse_text_vdf(read_text_file(entry.path()));
                        const TextVdf* app = manifest.child("appstate");
                        const TextVdf* install = app ? app->child("installdir") : nullptr;
                        if (!install || !install->has_value) continue;
                        fs::path exe = steamapps / "common" / to_wide(install->value) / "SOVIET64.exe";
                        if (fs::is_regular_file(exe, error)) add_unique_path(found, exe);
                    } catch (const std::exception&) {
                        // Ignore a single unreadable manifest; other libraries still count.
                    }
                }
            }
            std::error_code ignored;
            fs::path standard = steamapps / "common" / "SovietRepublic" / "SOVIET64.exe";
            if (fs::is_regular_file(standard, ignored)) add_unique_path(found, standard);
        }
    }
    return found;
}// --- Steam client processes -----------------------------------------------
namespace {
#ifdef _WIN32
std::wstring token_sid(HANDLE token) {
    DWORD size = 0;
    // The sizing probe normally fails with ERROR_INSUFFICIENT_BUFFER and fills in
    // the length; any other outcome means the buffer size cannot be trusted.
    if (!GetTokenInformation(token, TokenUser, nullptr, 0, &size) &&
        GetLastError() != ERROR_INSUFFICIENT_BUFFER)
        return {};
    if (!size) return {};
    std::vector<uint8_t> buffer(size);
    if (!GetTokenInformation(token, TokenUser, buffer.data(), size, &size)) return {};
    auto* user = reinterpret_cast<TOKEN_USER*>(buffer.data());
    LPWSTR text = nullptr;
    if (!ConvertSidToStringSidW(user->User.Sid, &text)) return {};
    std::wstring sid = text;
    LocalFree(text);
    return sid;
}
std::wstring current_user_sid() {
    HANDLE token = nullptr;
    if (!OpenProcessToken(GetCurrentProcess(), TOKEN_QUERY, &token)) return {};
    std::wstring sid = token_sid(token);
    CloseHandle(token);
    return sid;
}
std::wstring process_user_sid(DWORD pid) {
    HANDLE process = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, FALSE, pid);
    if (!process) return {};
    HANDLE token = nullptr;
    std::wstring sid;
    if (OpenProcessToken(process, TOKEN_QUERY, &token)) {
        sid = token_sid(token);
        CloseHandle(token);
    }
    CloseHandle(process);
    return sid;
}
bool process_alive(DWORD pid) {
    HANDLE process = OpenProcess(SYNCHRONIZE | PROCESS_QUERY_LIMITED_INFORMATION, FALSE, pid);
    if (!process) return false;
    DWORD code = 0;
    bool alive = !GetExitCodeProcess(process, &code) || code == STILL_ACTIVE;
    CloseHandle(process);
    return alive;
}
struct CloseContext { DWORD pid = 0; std::size_t posted = 0; };
BOOL CALLBACK close_window(HWND window, LPARAM parameter) {
    auto* context = reinterpret_cast<CloseContext*>(parameter);
    DWORD pid = 0;
    GetWindowThreadProcessId(window, &pid);
    if (pid == context->pid && IsWindowVisible(window)) {
        if (PostMessageW(window, WM_CLOSE, 0, 0)) ++context->posted;
    }
    return TRUE;
}
#endif
}  // namespace

namespace {
#ifdef _WIN32
// Re-opens a process by PID and re-checks that the same handle is still the
// image and the user observed earlier, so a recycled PID never causes an
// unrelated process to be asked to close or to be terminated.
bool same_process_identity(unsigned long pid, const fs::path& image, const std::wstring& expected_sid) {
    HANDLE process = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, FALSE, static_cast<DWORD>(pid));
    if (!process) return false;
    wchar_t buffer[32768]; DWORD length = 32768;
    bool named = QueryFullProcessImageNameW(process, 0, buffer, &length) != FALSE;
    std::wstring sid;
    HANDLE token = nullptr;
    if (OpenProcessToken(process, TOKEN_QUERY, &token)) { sid = token_sid(token); CloseHandle(token); }
    CloseHandle(process);
    return named && !sid.empty() && sid == expected_sid && canonical_path(fs::path(buffer)) == canonical_path(image);
}
#endif
}  // namespace

std::vector<SteamProcess> running_steam(const fs::path& root) {
    std::vector<SteamProcess> processes;
#ifdef _WIN32
    // Fail closed: an unverifiable process list must never be mistaken for
    // "Steam is closed", because the catalogue is only rewritten while the
    // selected client is stopped.
    const std::string root_key = canonical_path(root);
    if (root_key.empty())
        fail("the selected Steam installation path is unknown, so WorldOverhaul cannot tell whether Steam is running");
    const std::wstring self = current_user_sid();
    if (self.empty())
        fail("Windows could not identify the current user, so WorldOverhaul cannot tell whether the selected Steam client is running");
    HANDLE snapshot = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
    if (snapshot == INVALID_HANDLE_VALUE)
        fail("Windows could not list the running processes, so WorldOverhaul cannot tell whether Steam is running");
    std::string blocked;
    PROCESSENTRY32W entry{};
    entry.dwSize = sizeof(entry);
    if (Process32FirstW(snapshot, &entry)) do {
        if (_wcsicmp(entry.szExeFile, L"steam.exe")) continue;
        HANDLE process = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, FALSE, entry.th32ProcessID);
        if (!process) { blocked = "a running Steam process could not be inspected"; break; }
        wchar_t buffer[32768]; DWORD length = 32768;
        std::wstring path;
        if (QueryFullProcessImageNameW(process, 0, buffer, &length)) path.assign(buffer, length);
        std::wstring sid;
        HANDLE token = nullptr;
        if (OpenProcessToken(process, TOKEN_QUERY, &token)) { sid = token_sid(token); CloseHandle(token); }
        CloseHandle(process);
        if (path.empty()) { blocked = "Windows did not report the path of a running Steam process"; break; }
        const std::string image_key = canonical_path(fs::path(path));
        // Only the client that owns the selected root. A different Steam
        // installation is a separate client and may stay open, and the
        // comparison requires a real path boundary so "<root>extra" is never
        // mistaken for a client inside "<root>".
        if (image_key.size() <= root_key.size() || image_key.compare(0, root_key.size(), root_key) != 0 ||
            (image_key[root_key.size()] != '\\' && image_key[root_key.size()] != '/'))
            continue;
        if (sid.empty()) { blocked = "the owner of a running Steam process could not be identified"; break; }
        if (sid != self) continue;  // another user's client is not this installation's Steam
        processes.push_back({entry.th32ProcessID, fs::path(path)});
    } while (Process32NextW(snapshot, &entry));
    CloseHandle(snapshot);
    if (!blocked.empty())
        fail("WorldOverhaul could not verify whether the selected Steam client is closed: " + blocked +
             ". Close every Steam client and run setup again; nothing was changed.");
#endif
    return processes;
}

LaunchOutcome restart_steam(const Target& target, int seconds) {
    LaunchOutcome outcome;
#ifdef _WIN32
    if (target.root.empty()) {
        outcome.message = "The selected Steam installation is unknown, so Steam could not be started again.";
        return outcome;
    }
    // A running process, and the account profile directory it leaves behind,
    // both survive an earlier session, so neither proves that this run finished
    // signing in. Readiness is therefore never claimed from them; the caller
    // asks the player to confirm it.
    if (!running_steam(target.root).empty()) {
        outcome.ok = true;
        outcome.message = "Steam is running again, but setup cannot confirm that it finished signing in. "
                          "If Steam shows a sign-in window, sign in there before starting WorldOverhaul.";
        return outcome;
    }
    const fs::path executable = target.root / L"steam.exe";
    std::error_code error;
    if (!fs::is_regular_file(executable, error)) {
        outcome.message = "Steam's client (steam.exe) was not found under " + to_utf8(target.root.wstring()) +
                          ". Start Steam yourself, sign in, then start WorldOverhaul.";
        return outcome;
    }
    const std::wstring command = L"\"" + executable.wstring() + L"\"";
    std::vector<wchar_t> line(command.begin(), command.end());
    line.push_back(L'\0');
    STARTUPINFOW startup{};
    startup.cb = sizeof(startup);
    PROCESS_INFORMATION info{};
    if (!CreateProcessW(executable.c_str(), line.data(), nullptr, nullptr, FALSE, CREATE_NEW_PROCESS_GROUP, nullptr,
                        target.root.c_str(), &startup, &info)) {
        outcome.message = "Steam could not be started from " + to_utf8(executable.wstring()) +
                          ". Start Steam yourself, sign in, then start WorldOverhaul.";
        return outcome;
    }
    CloseHandle(info.hThread);
    CloseHandle(info.hProcess);
    // Wait only for the client process to come back; sign-in is the player's to
    // confirm, so it is never inferred here. A client that does not come back is
    // not "ready" either, so setup never lets the launcher start on top of a
    // Steam process that has already exited.
    const auto deadline = std::chrono::steady_clock::now() + std::chrono::seconds(std::max(0, seconds));
    bool visible = !running_steam(target.root).empty();
    while (!visible && std::chrono::steady_clock::now() < deadline) {
        std::this_thread::sleep_for(std::chrono::milliseconds(250));
        visible = !running_steam(target.root).empty();
    }
    if (!visible) {
        outcome.message = "Steam was started, but it is not running now. Start Steam yourself, sign in, "
                          "then start WorldOverhaul.";
        return outcome;
    }
    outcome.ok = true;
    outcome.message = "Steam was started again, but setup cannot confirm that it finished signing in. "
                      "If Steam shows a sign-in window, sign in there before starting WorldOverhaul.";
    return outcome;
#else
    (void)target;
    (void)seconds;
    outcome.message = "Steam restart is only available on Windows.";
    return outcome;
#endif
}

std::size_t request_graceful_close(const std::vector<SteamProcess>& processes) {
    std::size_t asked = 0;
#ifdef _WIN32
    // Ask the client to shut itself down exactly as "steam.exe -shutdown" does.
    // Posting WM_CLOSE to its windows only minimises it in current Steam
    // builds, so it is deliberately not used.
    const std::wstring self = current_user_sid();
    if (self.empty()) return 0;
    std::set<std::string> clients;
    for (const auto& process : processes) {
        if (process.image.empty()) continue;
        if (!clients.insert(canonical_path(process.image)).second) continue;
        // Only a client that is still the same image and user is asked to close,
        // so an already-exited Steam is never restarted by this call.
        if (!same_process_identity(process.pid, process.image, self)) continue;
        const std::wstring command = L"\"" + process.image.wstring() + L"\" -shutdown";
        std::vector<wchar_t> line(command.begin(), command.end());
        line.push_back(L'\0');
        STARTUPINFOW startup{};
        startup.cb = sizeof(STARTUPINFOW);
        PROCESS_INFORMATION info{};
        if (CreateProcessW(process.image.c_str(), line.data(), nullptr, nullptr, FALSE, CREATE_NO_WINDOW, nullptr,
                           process.image.parent_path().c_str(), &startup, &info)) {
            CloseHandle(info.hThread);
            CloseHandle(info.hProcess);
            ++asked;
        }
    }
#endif
    return asked;
}

std::size_t force_close(const std::vector<SteamProcess>& processes) {
    std::size_t closed = 0;
#ifdef _WIN32
    // Explicit user choice only. The image and the owner are re-verified on the
    // very handle that is terminated, so a recycled PID cannot kill anything
    // that is not the selected client.
    const std::wstring self = current_user_sid();
    if (self.empty())
        fail("Windows could not identify the current user, so WorldOverhaul will not close Steam");
    for (const auto& process : processes) {
        if (process.image.empty()) continue;
        HANDLE handle = OpenProcess(PROCESS_TERMINATE | PROCESS_QUERY_LIMITED_INFORMATION, FALSE,
                                    static_cast<DWORD>(process.pid));
        if (!handle) continue;
        wchar_t buffer[32768]; DWORD length = 32768;
        const bool named = QueryFullProcessImageNameW(handle, 0, buffer, &length) != FALSE;
        std::wstring sid;
        HANDLE token = nullptr;
        if (OpenProcessToken(handle, TOKEN_QUERY, &token)) { sid = token_sid(token); CloseHandle(token); }
        const bool ours = named && !sid.empty() && sid == self &&
                          canonical_path(fs::path(buffer)) == canonical_path(process.image);
        if (ours && TerminateProcess(handle, 1)) ++closed;
        CloseHandle(handle);
    }
#endif
    return closed;
}

bool wait_for_exit(const std::vector<SteamProcess>& processes, int seconds) {
#ifdef _WIN32
    const auto deadline = std::chrono::steady_clock::now() +
                          std::chrono::seconds(std::max(0, seconds));
    for (;;) {
        bool alive = false;
        for (const auto& process : processes) {
            try {
                // Follow the selected client, not only the original PID: Steam
                // can replace a process while finishing its shutdown.
                if (!running_steam(process.image.parent_path()).empty()) alive = true;
            } catch (const std::exception&) {
                alive = true;  // Temporarily unreadable is unknown; keep waiting.
            }
        }
        if (!alive) return true;
        const auto now = std::chrono::steady_clock::now();
        if (now >= deadline) return false;
        std::this_thread::sleep_for(std::min(std::chrono::milliseconds(200),
            std::chrono::duration_cast<std::chrono::milliseconds>(deadline - now)));
    }
#else
    (void)processes; (void)seconds;
    return true;
#endif
}

// --- five artwork slots ---------------------------------------------------
std::vector<std::string> artwork_slots() { return {"cover", "landscape", "hero", "logo", "icon"}; }

std::string artwork_destination(const std::string& logical, uint32_t id) {
    const std::string base = std::to_string(id);
    if (logical == "cover") return base + "p.png";
    if (logical == "landscape") return base + ".png";
    if (logical == "hero") return base + "_hero.png";
    if (logical == "logo") return base + "_logo.png";
    if (logical == "icon") return base + "_icon.png";
    fail("unknown artwork slot: " + logical);
}

namespace {
// Steam serves a grid image from either <id>...png or the same name with a .jpg
// extension. Both spellings of one of our five slots are the only grid names
// this installer may own, so both are accepted - and nothing else.
std::string artwork_sibling(const std::string& name) {
    const std::string suffix = ".png";
    if (name.size() <= suffix.size() || name.compare(name.size() - suffix.size(), suffix.size(), suffix) != 0)
        return {};
    return name.substr(0, name.size() - suffix.size()) + ".jpg";
}
bool owned_artwork_name(const std::string& name, int32_t id) {
    for (const std::string& slot : artwork_slots()) {
        const std::string png = artwork_destination(slot, unsigned_id(id));
        if (name == png || name == artwork_sibling(png)) return true;
    }
    return false;
}
fs::path shortcuts_file(const Target& target) { return target.userdata() / "config" / "shortcuts.vdf"; }
fs::path grid_directory(const Target& target) { return target.userdata() / "config" / "grid"; }
}  // namespace

// --- owned state ----------------------------------------------------------
StateEntry* State::find(const std::string& root, const std::string& account, const std::string& launcher) {
    for (auto& entry : entries)
        if (entry.root == root && entry.account == account && entry.launcher == launcher) return &entry;
    return nullptr;
}

// Reads the owned-artwork map out of an untrusted document. Only the grid file
// names this installer can own for that shortcut id are kept, so a damaged or
// hand-edited state file or journal can never make cleanup or removal touch an
// unrelated grid image.
std::map<std::string, std::string> read_owned_artwork(const Json* artwork, int32_t id) {
    std::map<std::string, std::string> owned;
    if (!artwork || artwork->kind != Json::Kind::Object) return owned;
    for (const auto& child : artwork->members) {
        if (child.second.kind != Json::Kind::String) continue;
        if (!owned_artwork_name(child.first, id)) continue;
        owned[child.first] = child.second.text;
    }
    return owned;
}

State load_state(const fs::path& file) {
    State state;
    std::error_code error;
    if (!fs::exists(file, error)) return state;
    // An existing state file that cannot be inspected, or that is not a file at
    // all, is an error. Returning an empty state would claim that nothing is
    // owned and would then overwrite a record this installer cannot see.
    if (error) fail("WorldOverhaul's Steam state could not be inspected: " + error.message());
    if (!fs::is_regular_file(file, error))
        fail("WorldOverhaul's Steam state path is not a file: " + to_utf8(file.native()));
    Json root = parse_json(read_text_file(file));
    const Json* entries = root.member("entries");
    if (!entries || entries->kind != Json::Kind::Array) fail("state file is not a WorldOverhaul state document");
    for (const Json& item : entries->items) {
        if (item.kind != Json::Kind::Object) continue;
        StateEntry entry;
        entry.root = item.string_or("root");
        entry.account = item.string_or("account");
        entry.launcher = item.string_or("launcher");
        entry.name = item.string_or("name");
        entry.id = static_cast<int32_t>(item.integer_or("id"));
        entry.catalogue = item.string_or("catalogue");
        entry.artwork = read_owned_artwork(item.member("artwork"), entry.id);
        if (const Json* fields = item.member("fields"); fields && fields->kind == Json::Kind::Object)
            for (const auto& item_child : fields->members)
                if (item_child.second.kind == Json::Kind::String) entry.fields[item_child.first] = item_child.second.text;
        state.entries.push_back(entry);
    }
    return state;
}

namespace {
Json state_entry_json(const StateEntry& entry) {
    Json item = Json::object();
    item.set("root", Json::string(entry.root));
    item.set("account", Json::string(entry.account));
    item.set("launcher", Json::string(entry.launcher));
    item.set("name", Json::string(entry.name));
    item.set("id", Json::integer(entry.id));
    item.set("catalogue", Json::string(entry.catalogue));
    Json art = Json::object();
    for (const auto& slot : entry.artwork) art.set(slot.first, Json::string(slot.second));
    item.set("artwork", art);
    Json fields = Json::object();
    for (const auto& field : entry.fields) fields.set(field.first, Json::string(field.second));
    item.set("fields", fields);
    return item;
}
// The exact bytes save_state writes, so recovery can rebuild and verify the
// ownership record it is about to produce without writing the state twice.
std::string state_text(const State& state) {
    Json root = Json::object();
    root.set("schema", Json::integer(1));
    Json entries = Json::array();
    for (const auto& entry : state.entries) entries.items.push_back(state_entry_json(entry));
    root.set("entries", entries);
    return dump_json(root, 2);
}
}  // namespace

void save_state(const fs::path& file, const State& state) {
    const std::string text = state_text(state);
    atomic_replace(file, std::vector<uint8_t>(text.begin(), text.end()));
}

std::string journal_path(const fs::path& state_file) { return to_utf8(state_file.native()) + ".journal"; }

// The Steam client root a recovery journal targets. Only a legible journal that
// names a <root>/userdata/<account>/config/shortcuts.vdf catalogue is
// recognised, so an absent, unreadable or misdirected journal can never widen
// the set of clients an uninstall is allowed to touch.
fs::path journal_target_root(const fs::path& journal) {
    std::error_code error;
    if (!fs::is_regular_file(journal, error)) return {};
    Json document;
    try {
        document = parse_json(read_text_file(journal));
    } catch (const std::exception&) {
        return {};
    }
    const fs::path catalogue = to_wide(document.string_or("catalogue"));
    if (catalogue.empty()) return {};
    if (_wcsicmp(catalogue.filename().c_str(), L"shortcuts.vdf") != 0) return {};
    if (_wcsicmp(catalogue.parent_path().filename().c_str(), L"config") != 0) return {};
    const fs::path account_directory = catalogue.parent_path().parent_path();
    const fs::path userdata = account_directory.parent_path();
    if (account_directory.filename().empty()) return {};
    if (_wcsicmp(userdata.filename().c_str(), L"userdata") != 0) return {};
    const fs::path root = userdata.parent_path();
    if (root.empty()) return {};
    return root;
}

// --- transactional registration ------------------------------------------
namespace {
struct ArtworkPlan {
    fs::path destination;
    fs::path source;
    std::vector<uint8_t> bytes;
    std::string source_hash;
    std::string previous_hash;  // hash before this run, empty when absent
    std::string backup;         // backup copy, empty when none was needed
    bool write = false;
};
}  // namespace

namespace {
std::string recorded_field(const StateEntry* owned, const char* name) {
    if (!owned) return {};
    auto found = owned->fields.find(name);
    return found == owned->fields.end() ? std::string() : found->second;
}
bool same_text(const std::string& a, const std::string& b) { return lower_ascii(a) == lower_ascii(b); }
}  // namespace

Outcome register_shortcut(const Target& target, const Install& install, const fs::path& state_file,
                          const fs::path& backup_dir, bool restore_artwork) {
    Outcome outcome;
    try {
        if (target.account.empty())
            fail("Steam needs an account selection before WorldOverhaul can be added to the library.");
        if (install.launcher.empty()) fail("the installed launcher path is unknown");
        std::error_code error;
        if (!fs::is_regular_file(install.launcher, error))
            fail("the installed launcher was not found at " + to_utf8(install.launcher.native()));

        const fs::path shortcuts = shortcuts_file(target);
        Catalogue catalogue = load_catalogue(shortcuts);
        State state = load_state(state_file);
        const std::string state_before = hash_or_empty(state_file);
        const std::string root_key = canonical_path(target.root);
        const std::string launcher_key = canonical_path(install.launcher);
        StateEntry* owned = state.find(root_key, target.account, launcher_key);
        const std::string quoted_launcher = quoted_executable(install.launcher);

        int32_t id = 0;
        bool have_id = false;
        if (owned) { id = owned->id; have_id = true; }

        Node* existing = nullptr;
        if (have_id) {
            for (Node& entry : catalogue.entries) {
                int32_t value = 0;
                if (!steam_vdf::int_of(entry.children, "appid", value) || unsigned_id(value) != unsigned_id(id))
                    continue;
                // Positive ownership: an entry that merely reuses our numeric id is
                // somebody else's shortcut. Refuse instead of overwriting it.
                const std::string* exe = steam_vdf::text_of(entry.children, "Exe");
                if (!exe || !same_text(*exe, quoted_launcher))
                    fail("Steam shortcut id " + std::to_string(unsigned_id(id)) + " is used by a different entry (" +
                         (exe ? *exe : std::string("no executable recorded")) +
                         "). Nothing was changed; remove or rename that shortcut in Steam and run setup again.");
                existing = &entry;
                break;
            }
        }
        // No fallback adoption. An entry is ours only when the recorded id and
        // the exact launcher both agree, which is checked above. A shortcut the
        // player created by hand - whatever it is called, including an empty
        // name or our own default - is never taken over, renamed or overwritten;
        // a fresh entry is allocated and appended beside it instead.
        if (!have_id) id = allocate_id(catalogue.entries, launcher_key);

        std::string name = install.name;
        if (existing) {
            // Identity is appid plus executable; a user-renamed entry still
            // belongs to WorldOverhaul, so keep the name the user chose.
            if (const std::string* recorded = steam_vdf::text_of(existing->children, "AppName"); recorded && !recorded->empty())
                name = *recorded;
        }

        const fs::path icon = grid_directory(target) / to_wide(artwork_destination("icon", unsigned_id(id)));
        const std::string start_dir = quoted_directory(install.start_dir);
        // Steam's per-shortcut fields are the player's too. Only a value that still
        // matches what this installer last wrote is ours to replace; anything else
        // is a user edit and stays untouched.
        auto preserve = [&](const char* field, const std::string& ours) -> std::string {
            if (!existing) return ours;
            const std::string* current = steam_vdf::text_of(existing->children, field);
            if (!current || same_text(*current, ours)) return ours;
            // A value that still matches what this installer last wrote is ours
            // to replace. Anything else, including a field no earlier run ever
            // recorded, belongs to the player and is kept.
            const std::string last = recorded_field(owned, field);
            if (!last.empty() && same_text(*current, last)) return ours;
            return *current;
        };
        const std::string icon_text = preserve("icon", to_utf8(icon.native()));
        const std::string launch_options = install.launch_options.empty()
                                               ? std::string()
                                               : preserve("LaunchOptions", install.launch_options);

        if (existing) {
            steam_vdf::write_int(existing->children, "appid", id);
            steam_vdf::write_text(existing->children, "AppName", name);
            steam_vdf::write_text(existing->children, "Exe", quoted_launcher);
            steam_vdf::write_text(existing->children, "StartDir", preserve("StartDir", start_dir));
            steam_vdf::write_text(existing->children, "icon", icon_text);
            if (!launch_options.empty()) steam_vdf::write_text(existing->children, "LaunchOptions", launch_options);
        } else {
            catalogue.entries.push_back(make_entry(next_key(catalogue.entries), install.launcher, install.start_dir,
                                                   name, launch_options, fs::path(to_wide(icon_text)), id));
        }
        const std::vector<uint8_t> bytes = steam_vdf::serialize(catalogue.entries);
        const std::string target_hash = sha256_bytes(bytes);
        const bool catalogue_change = catalogue.hash != target_hash;

        std::vector<ArtworkPlan> artwork;
        for (const std::string& logical : artwork_slots()) {
            const fs::path source = install.artwork_dir / to_wide(logical + ".png");
            if (!fs::is_regular_file(source, error)) continue;
            ArtworkPlan plan;
            plan.source = source;
            const std::string name = artwork_destination(logical, unsigned_id(id));
            plan.destination = grid_directory(target) / to_wide(name);
            plan.bytes = read_bytes(source);
            plan.source_hash = sha256_bytes(plan.bytes);
            plan.previous_hash = hash_or_empty(plan.destination);
            const auto recorded_for = [&](const std::string& file) -> std::string {
                if (!owned) return {};
                auto found = owned->artwork.find(file);
                return found == owned->artwork.end() ? std::string() : found->second;
            };
            const std::string recorded = recorded_for(name);
            // Steam serves either <id>...png or the same name with a .jpg
            // extension. A .jpg this installer never wrote is the player's own
            // artwork: it stays, and no conflicting PNG is created beside it.
            const std::string sibling = artwork_sibling(name);
            const std::string sibling_hash = hash_or_empty(grid_directory(target) / to_wide(sibling));
            const std::string recorded_sibling = recorded_for(sibling);
            const bool sibling_is_user =
                !sibling_hash.empty() && (recorded_sibling.empty() || recorded_sibling != sibling_hash);
            if (sibling_is_user) plan.write = false;
            else if (plan.previous_hash.empty()) plan.write = true;
            else if (plan.previous_hash == plan.source_hash) plan.write = false;
            else if (!recorded.empty() && recorded == plan.previous_hash) plan.write = true;
            else plan.write = restore_artwork;  // user replacement: preserved unless asked otherwise
            artwork.push_back(std::move(plan));
        }
        const bool artwork_change = std::any_of(artwork.begin(), artwork.end(),
                                                [](const ArtworkPlan& plan) { return plan.write; });

        StateEntry entry;
        entry.root = root_key;
        entry.account = target.account;
        entry.launcher = launcher_key;
        entry.name = name;
        entry.id = id;
        entry.catalogue = target_hash;
        entry.fields["AppName"] = name;
        entry.fields["Exe"] = quoted_launcher;
        entry.fields["StartDir"] = start_dir;
        // Record what this installer means to own, never the value that was
        // preserved: adopting a user's value as ours would let the next
        // update treat it as replaceable and silently overwrite it.
        entry.fields["icon"] = to_utf8(icon.native());
        entry.fields["LaunchOptions"] = install.launch_options;
        if (owned) entry.artwork = owned->artwork;
        for (const auto& plan : artwork) {
            const std::string file = to_utf8(plan.destination.filename().native());
            if (plan.write || plan.previous_hash == plan.source_hash) entry.artwork[file] = plan.source_hash;
        }

        if (!catalogue_change && !artwork_change) {
            if (owned) *owned = entry; else state.entries.push_back(entry);
            if (hash_or_empty(state_file) != state_before)
                fail("WorldOverhaul's Steam state changed while it was being updated. Nothing was modified.");
            save_state(state_file, state);
            outcome.ok = true;
            outcome.changed = false;
            outcome.message = "The WorldOverhaul shortcut was already up to date.";
            return outcome;
        }

        const fs::path journal_file = to_wide(journal_path(state_file));
        std::string catalogue_backup;
        if (catalogue_change && !catalogue.raw.empty()) {
            fs::create_directories(backup_dir);
            fs::path backup = backup_dir / (to_utf8(shortcuts.filename().native()) + "." + now_stamp() + ".bak");
            write_bytes(backup, catalogue.raw);
            catalogue_backup = to_utf8(backup.native());
        }
        for (auto& plan : artwork) {
            if (!plan.write || plan.previous_hash.empty()) continue;
            fs::create_directories(backup_dir);
            fs::path backup = backup_dir / (to_utf8(plan.destination.filename().native()) + "." + now_stamp() + ".bak");
            write_bytes(backup, read_bytes(plan.destination));
            plan.backup = to_utf8(backup.native());
        }

        Json journal = Json::object();
        journal.set("schema", Json::integer(1));
        journal.set("operation", Json::string("register"));
        journal.set("state", Json::string(journal_state(state_file)));
        journal.set("statePrevious", Json::string(state_before));
        journal.set("catalogue", Json::string(to_utf8(shortcuts.native())));
        journal.set("previous", Json::string(catalogue.hash));
        journal.set("target", Json::string(target_hash));
        journal.set("backup", Json::string(catalogue_backup));
        journal.set("entry", state_entry_json(entry));
        Json files = Json::array();
        for (const auto& plan : artwork) {
            if (!plan.write) continue;
            Json item = Json::object();
            item.set("path", Json::string(to_utf8(plan.destination.native())));
            item.set("source", Json::string(to_utf8(plan.source.native())));
            item.set("previous", Json::string(plan.previous_hash));
            item.set("target", Json::string(plan.source_hash));
            item.set("backup", Json::string(plan.backup));
            files.items.push_back(item);
        }
        journal.set("artwork", files);
        const std::string journal_text = dump_json(journal, 2);
        atomic_replace(journal_file, std::vector<uint8_t>(journal_text.begin(), journal_text.end()));

        // Original-hash recheck of every mutable file, and Steam must still be
        // closed, immediately before the replacement begins.
        Catalogue current = load_catalogue(shortcuts);
        if (current.hash != catalogue.hash)
            fail("Steam changed shortcuts.vdf while WorldOverhaul was updating it. Nothing was modified.");
        for (const auto& plan : artwork)
            if (plan.write && hash_or_empty(plan.destination) != plan.previous_hash)
                fail("Steam artwork changed while WorldOverhaul was updating it. Nothing was modified.");
        if (hash_or_empty(state_file) != state_before)
            fail("WorldOverhaul's Steam state changed while it was being updated. Nothing was modified.");
        if (!running_steam(target.root).empty())
            fail("Steam started again while the shortcut was being prepared. Close Steam and run setup again.");

        bool changed = false;
        if (catalogue_change) { atomic_replace(shortcuts, bytes); changed = true; }
        for (const auto& plan : artwork) if (plan.write) { atomic_replace(plan.destination, plan.bytes); changed = true; }

        // Post-write verification before ownership is recorded.
        Catalogue verify = load_catalogue(shortcuts);
        if (verify.hash != target_hash) fail("the written shortcuts catalogue did not verify");
        bool present = false;
        for (const Node& node : verify.entries) {
            int32_t value = 0;
            if (steam_vdf::int_of(node.children, "appid", value) && unsigned_id(value) == unsigned_id(id)) { present = true; break; }
        }
        if (!present) fail("the written catalogue is missing the WorldOverhaul shortcut");
        for (const auto& plan : artwork)
            if (plan.write && hash_or_empty(plan.destination) != plan.source_hash) fail("installed Steam artwork did not verify");
        if (!running_steam(target.root).empty())
            fail("Steam was started while the shortcut was being written; the next run will repair it.");
        if (hash_or_empty(state_file) != state_before)
            fail("WorldOverhaul's Steam state changed while the shortcut was being written.");

        if (StateEntry* recorded = state.find(root_key, target.account, launcher_key)) *recorded = entry;
        else state.entries.push_back(entry);
        save_state(state_file, state);
        fs::remove(journal_file, error);
        outcome.ok = true;
        outcome.changed = changed;
        outcome.message = "WorldOverhaul was added to the selected Steam library.";
    } catch (const std::exception& error) {
        outcome.ok = false;
        outcome.changed = false;
        outcome.message = error.what();
    }
    return outcome;
}

Outcome remove_shortcut(const Target& target, const fs::path& launcher, const fs::path& state_file,
                        const fs::path& backup_dir) {
    Outcome outcome;
    try {
        if (target.account.empty())
            fail("Steam needs an account selection before WorldOverhaul can be removed.");
        if (launcher.empty()) fail("the launcher path to remove is unknown");
        std::error_code error;
        State state = load_state(state_file);
        const std::string root_key = canonical_path(target.root);
        const std::string launcher_key = canonical_path(launcher);
        // Ownership is root, account and the exact launcher, so a second
        // WorldOverhaul installation in the same account is never selected.
        auto owned = std::find_if(state.entries.begin(), state.entries.end(), [&](const StateEntry& item) {
            return item.root == root_key && item.account == target.account && item.launcher == launcher_key;
        });
        if (owned == state.entries.end()) {
            outcome.ok = true;
            outcome.message = "No WorldOverhaul Steam shortcut is recorded for this account.";
            return outcome;
        }
        const StateEntry record = *owned;
        const std::string quoted_launcher = quoted_executable(to_wide(record.launcher));
        const std::string state_before = hash_or_empty(state_file);
        const fs::path shortcuts = shortcuts_file(target);
        Catalogue catalogue = load_catalogue(shortcuts);

        // Everything this shortcut owns: its catalogue entry, and each artwork
        // file whose content is still exactly what the installer wrote. A file
        // the user changed is never part of the plan.
        std::vector<Node> remaining;
        bool remove_entry = false;
        if (catalogue.exists) {
            auto found = std::find_if(catalogue.entries.begin(), catalogue.entries.end(), [&](const Node& node) {
                int32_t value = 0;
                return steam_vdf::int_of(node.children, "appid", value) && unsigned_id(value) == unsigned_id(record.id);
            });
            if (found != catalogue.entries.end()) {
                const std::string* exe = steam_vdf::text_of(found->children, "Exe");
                if (!exe || !same_text(*exe, quoted_launcher)) {
                    outcome.ok = true;
                    outcome.changed = false;
                    outcome.message = "The Steam shortcut was changed by the user and was left in place.";
                    return outcome;
                }
                remaining.reserve(catalogue.entries.size());
                for (const Node& node : catalogue.entries) if (&node != &*found) remaining.push_back(node);
                remove_entry = true;
            }
        }
        const std::vector<uint8_t> bytes = remove_entry ? steam_vdf::serialize(remaining) : std::vector<uint8_t>();
        const std::string target_hash = remove_entry ? sha256_bytes(bytes) : std::string();

        struct RemovalFile {
            fs::path path;
            std::string previous;
            std::string backup;
        };
        std::vector<RemovalFile> artwork;
        for (const auto& slot : record.artwork) {
            if (slot.second.empty()) continue;
            // The image we recorded can sit at the PNG name or at its
            // Steam-supported .jpg sibling. Only a file whose content is still
            // exactly what this installer wrote is ours; a file the player
            // changed, or one we never recorded, stays where it is.
            for (const std::string& name : {slot.first, artwork_sibling(slot.first)}) {
                if (name.empty()) continue;
                const fs::path file = grid_directory(target) / to_wide(name);
                if (hash_or_empty(file) != slot.second) continue;  // user artwork is preserved
                artwork.push_back(RemovalFile{file, slot.second, std::string()});
            }
        }

        if (!remove_entry && artwork.empty()) {
            state.entries.erase(owned);
            if (hash_or_empty(state_file) != state_before)
                fail("WorldOverhaul's Steam state changed while it was being updated. Nothing was modified.");
            save_state(state_file, state);
            outcome.ok = true;
            outcome.changed = false;
            outcome.message = "Nothing needed removal.";
            return outcome;
        }

        // Backups are taken before anything is removed, and the journal names
        // every file so an interrupted removal can be finished or rolled back.
        const fs::path journal_file = to_wide(journal_path(state_file));
        std::string catalogue_backup;
        if (remove_entry && !catalogue.raw.empty()) {
            fs::create_directories(backup_dir);
            fs::path backup = backup_dir / (to_utf8(shortcuts.filename().native()) + "." + now_stamp() + ".bak");
            write_bytes(backup, catalogue.raw);
            catalogue_backup = to_utf8(backup.native());
        }
        for (auto& file : artwork) {
            fs::create_directories(backup_dir);
            fs::path backup = backup_dir / (to_utf8(file.path.filename().native()) + "." + now_stamp() + ".bak");
            write_bytes(backup, read_bytes(file.path));
            file.backup = to_utf8(backup.native());
        }

        Json journal = Json::object();
        journal.set("schema", Json::integer(1));
        journal.set("operation", Json::string("remove"));
        journal.set("state", Json::string(journal_state(state_file)));
        journal.set("statePrevious", Json::string(state_before));
        journal.set("catalogue", Json::string(to_utf8(shortcuts.native())));
        journal.set("previous", Json::string(catalogue.hash));
        journal.set("target", Json::string(target_hash));
        journal.set("backup", Json::string(catalogue_backup));
        journal.set("entry", state_entry_json(record));
        Json files = Json::array();
        for (const auto& file : artwork) {
            Json item = Json::object();
            item.set("path", Json::string(to_utf8(file.path.native())));
            item.set("previous", Json::string(file.previous));
            item.set("target", Json::string(std::string()));
            item.set("backup", Json::string(file.backup));
            files.items.push_back(item);
        }
        journal.set("artwork", files);
        const std::string journal_text = dump_json(journal, 2);
        atomic_replace(journal_file, std::vector<uint8_t>(journal_text.begin(), journal_text.end()));

        // Original-hash recheck of every mutable file, and the selected client
        // must still be stopped, immediately before anything is removed.
        Catalogue current = load_catalogue(shortcuts);
        if (current.hash != catalogue.hash)
            fail("Steam changed shortcuts.vdf while WorldOverhaul was removing it. Nothing was modified.");
        for (const auto& file : artwork)
            if (hash_or_empty(file.path) != file.previous)
                fail("Steam artwork changed while WorldOverhaul was removing it. Nothing was modified.");
        if (hash_or_empty(state_file) != state_before)
            fail("WorldOverhaul's Steam state changed while it was being updated. Nothing was modified.");
        if (!running_steam(target.root).empty())
            fail("Steam is running again, so the shortcut was left in place. Close Steam and run setup again.");

        bool changed = false;
        if (remove_entry) { atomic_replace(shortcuts, bytes); changed = true; }
        for (const auto& file : artwork) {
            std::error_code ignored;
            if (fs::remove(file.path, ignored)) changed = true;
        }

        if (remove_entry) {
            Catalogue verify = load_catalogue(shortcuts);
            if (verify.hash != target_hash) fail("the shortcut could not be removed cleanly");
        }
        for (const auto& file : artwork)
            if (fs::exists(file.path)) fail("the WorldOverhaul Steam artwork could not be removed cleanly");
        if (!running_steam(target.root).empty())
            fail("Steam was started while the shortcut was being removed; the next run will repair it.");
        if (hash_or_empty(state_file) != state_before)
            fail("WorldOverhaul's Steam state changed while the shortcut was being removed.");

        state.entries.erase(owned);
        save_state(state_file, state);
        fs::remove(journal_file, error);
        outcome.ok = true;
        outcome.changed = changed;
        outcome.message = changed ? "WorldOverhaul was removed from Steam." : "Nothing needed removal.";
    } catch (const std::exception& error) {
        outcome.ok = false;
        outcome.changed = false;
        outcome.message = error.what();
    }
    return outcome;
}

namespace {
struct RecoveryFile {
    fs::path path;
    std::string previous;
    std::string target;
    std::string backup;
};
std::string join_problems(const std::vector<std::string>& problems) {
    std::string text;
    for (const std::string& problem : problems) {
        if (!text.empty()) text += "; ";
        text += problem;
    }
    return text;
}
// Reproduces the recorded original of one file. An empty result means success;
// anything else explains why the original cannot be reproduced safely.
std::string restore_original(const RecoveryFile& file) {
    const std::string shown = to_utf8(file.path.native());
    if (file.previous.empty()) {
        std::error_code error;
        fs::remove(file.path, error);
        if (fs::exists(file.path)) return "the new file " + shown + " could not be removed";
        return {};
    }
    if (file.backup.empty()) return "no backup was recorded for " + shown;
    const fs::path backup = to_wide(file.backup);
    if (hash_or_empty(backup) != file.previous) return "the backup of " + shown + " no longer matches the recorded original";
    atomic_replace(file.path, read_bytes(backup));
    if (hash_or_empty(file.path) != file.previous) return "restoring " + shown + " did not verify";
    return {};
}
StateEntry state_entry_from_json(const Json& entry) {
    StateEntry restored;
    restored.root = entry.string_or("root");
    restored.account = entry.string_or("account");
    restored.launcher = entry.string_or("launcher");
    restored.name = entry.string_or("name");
    restored.id = static_cast<int32_t>(entry.integer_or("id"));
    restored.catalogue = entry.string_or("catalogue");
    restored.artwork = read_owned_artwork(entry.member("artwork"), restored.id);
    if (const Json* fields = entry.member("fields"); fields && fields->kind == Json::Kind::Object)
        for (const auto& child : fields->members)
            if (child.second.kind == Json::Kind::String) restored.fields[child.first] = child.second.text;
    return restored;
}
}  // namespace

namespace {
// The one catalogue shape this installer writes:
// <root>/userdata/<account>/config/shortcuts.vdf. A journal that names anything
// else - another config file, another userdata layout, or a catalogue inside a
// client the caller did not hand over - is refused rather than acted upon.
struct ScopedCatalogue {
    fs::path root;
    std::string account;
    fs::path grid;
};
bool resolve_scoped_catalogue(const fs::path& catalogue, const std::vector<fs::path>& allowed_roots,
                              ScopedCatalogue& resolved) {
    if (catalogue.empty()) return false;
    if (_wcsicmp(catalogue.filename().c_str(), L"shortcuts.vdf") != 0) return false;
    const fs::path config = catalogue.parent_path();
    if (_wcsicmp(config.filename().c_str(), L"config") != 0) return false;
    const fs::path account_directory = config.parent_path();
    const fs::path userdata = account_directory.parent_path();
    if (account_directory.filename().empty()) return false;
    if (_wcsicmp(account_directory.filename().c_str(), L"userdata") == 0) return false;
    if (_wcsicmp(userdata.filename().c_str(), L"userdata") != 0) return false;
    const fs::path root = userdata.parent_path();
    if (root.empty()) return false;
    for (const fs::path& allowed : allowed_roots) {
        if (canonical_path(root) != canonical_path(allowed)) continue;
        resolved.root = allowed;
        resolved.account = to_utf8(account_directory.filename().native());
        resolved.grid = config / L"grid";
        return true;
    }
    return false;
}
}  // namespace

Outcome recover_scoped(const fs::path& journal, const fs::path& expected_state_file,
                       const std::vector<fs::path>& allowed_roots) {
    Outcome outcome;
    try {
        std::error_code error;
        // A genuinely absent journal means the previous write finished; anything
        // else sitting at that path is refused rather than mistaken for "nothing
        // to do", so an unreadable or unsupported journal is never discarded.
        if (!fs::exists(journal, error)) {
            if (error)
                fail("WorldOverhaul could not inspect its Steam recovery journal: " + error.message());
            outcome.ok = true;
            outcome.message = "No interrupted Steam write to recover.";
            return outcome;
        }
        if (!fs::is_regular_file(journal, error) || error)
            fail("WorldOverhaul's Steam recovery journal is not a readable file; it was left for review: " +
                 to_utf8(journal.native()));
        std::string journal_text;
        try {
            journal_text = read_text_file(journal);
        } catch (const std::exception&) {
            fail("WorldOverhaul's Steam recovery journal could not be read; it was left for review: " +
                 to_utf8(journal.native()));
        }
        Json document;
        try {
            document = parse_json(journal_text);
        } catch (const std::exception&) {
            fail("WorldOverhaul did not recognise its Steam recovery journal; it was left for review: " +
                 to_utf8(journal.native()));
        }
        if (document.integer_or("schema", 1) != 1)
            fail("WorldOverhaul's Steam recovery journal was written by an unsupported version; it was left for review");
        const std::string operation = document.string_or("operation", "register");
        if (operation != "register" && operation != "remove")
            fail("WorldOverhaul's Steam recovery journal names an unknown operation (" + operation +
                 "); it was left for review");
        const fs::path catalogue = to_wide(document.string_or("catalogue"));
        const fs::path state_file = to_wide(document.string_or("state"));
        const std::string state_previous = document.string_or("statePrevious");
        if (catalogue.empty()) fail("the recovery journal does not name the Steam catalogue");
        if (!expected_state_file.empty() &&
            canonical_path(state_file) != canonical_path(expected_state_file))
            fail("the recovery journal names a different WorldOverhaul state file; it was left for review");

        // The journal's record of the shortcut it was writing. It is required to
        // finish ownership and to bound which grid files the journal may own.
        const Json* entry = document.member("entry");
        if (entry && entry->kind != Json::Kind::Object) entry = nullptr;

        // Scope: only the exact <root>/userdata/<account>/config catalogue of a
        // client the caller named. A journal that merely sits somewhere under the
        // client never widens what recovery is allowed to rewrite.
        ScopedCatalogue scoped;
        const bool have_scope = !allowed_roots.empty();
        if (have_scope && !resolve_scoped_catalogue(catalogue, allowed_roots, scoped))
            fail("the recovery journal names a Steam catalogue outside the selected client; it was left for review");

        std::vector<RecoveryFile> files;
        files.push_back(RecoveryFile{catalogue, document.string_or("previous"), document.string_or("target"),
                                     document.string_or("backup")});
        if (const Json* artwork = document.member("artwork"); artwork && artwork->kind == Json::Kind::Array) {
            for (const Json& item : artwork->items) {
                if (item.kind != Json::Kind::Object) continue;
                if (!item.member("previous") || !item.member("target")) continue;
                RecoveryFile plan;
                plan.path = to_wide(item.string_or("path"));
                plan.previous = item.string_or("previous");
                plan.target = item.string_or("target");
                plan.backup = item.string_or("backup");
                if (!plan.path.empty()) files.push_back(plan);
            }
        }
        if (have_scope) {
            // Grid artwork is only the file names this installer owns for the
            // recorded shortcut, directly inside the scoped grid directory.
            for (size_t index = 1; index < files.size(); ++index) {
                if (!entry)
                    fail("the recovery journal names Steam artwork without the shortcut it belongs to; it was left for review");
                const fs::path& path = files[index].path;
                if (canonical_path(path.parent_path()) != canonical_path(scoped.grid) ||
                    !owned_artwork_name(to_utf8(path.filename().native()),
                                        static_cast<int32_t>(entry->integer_or("id"))))
                    fail("the recovery journal names Steam artwork outside WorldOverhaul's grid files; it was left for review");
            }
            if (entry) {
                const StateEntry described = state_entry_from_json(*entry);
                if (canonical_path(to_wide(described.root)) != canonical_path(scoped.root) ||
                    described.account != scoped.account)
                    fail("the recovery journal records the shortcut against a different Steam client; it was left for review");
            }
        }
        if (!expected_state_file.empty()) {
            const fs::path backup_root = expected_state_file.parent_path() / L"steam-backups";
            for (const RecoveryFile& file : files) {
                if (file.backup.empty()) continue;
                if (!path_is_within(to_wide(file.backup), backup_root))
                    fail("the recovery journal names a backup outside WorldOverhaul's Steam backup directory; it was left for review");
            }
        }

        // Ownership consistency. The journal records the state hash it started
        // from, and the recorded shortcut rebuilds the exact state the write
        // meant to save, so the state file must match one of those two values.
        const std::string state_now = state_file.empty() ? std::string() : hash_or_empty(state_file);
        const bool have_entry = entry != nullptr && !state_file.empty();
        std::string state_expected;
        State planned_state;
        if (have_entry) {
            const StateEntry described = state_entry_from_json(*entry);
            planned_state = load_state(state_file);
            StateEntry* recorded = planned_state.find(described.root, described.account, described.launcher);
            if (operation == "remove") {
                if (recorded)
                    planned_state.entries.erase(planned_state.entries.begin() +
                                                (recorded - planned_state.entries.data()));
            } else if (recorded) {
                *recorded = described;
            } else {
                planned_state.entries.push_back(described);
            }
            const std::string text = state_text(planned_state);
            state_expected = sha256_bytes(std::vector<uint8_t>(text.begin(), text.end()));
        }
        const bool state_unapplied = state_now == state_previous;
        const bool state_applied = have_entry && state_now == state_expected;

        std::vector<std::string> current;
        current.reserve(files.size());
        for (const RecoveryFile& file : files) current.push_back(hash_or_empty(file.path));
        bool finished = true;
        bool untouched = true;
        for (size_t index = 0; index < files.size(); ++index) {
            if (current[index] != files[index].target) finished = false;
            if (current[index] != files[index].previous) untouched = false;
        }

        if (finished) {
            // Every file the journal owns is already in its final state; only the
            // ownership record can still be missing. It is written only while the
            // state file still matches the exact value this transaction produces,
            // and an ownership record that is already there is recognised as an
            // idempotent completion instead of being written a second time.
            if (state_file.empty()) {
                fs::remove(journal, error);
                outcome.ok = true;
                outcome.changed = true;
                outcome.message = "Finished an interrupted Steam write.";
                return outcome;
            }
            if (!have_entry)
                fail("the recovery journal does not record the shortcut it was writing; it was left for review");
            if (!state_unapplied && !state_applied)
                fail("WorldOverhaul's Steam state was changed by something else; the interrupted write was left for review");
            if (have_scope && !running_steam(scoped.root).empty())
                fail("Steam is running again, so the interrupted Steam write was left for review. "
                     "Close Steam and run setup again to retry.");
            for (size_t index = 0; index < files.size(); ++index)
                if (hash_or_empty(files[index].path) != current[index])
                    fail("Steam's files changed while the interrupted write was being finished; it was left for review");
            if (hash_or_empty(state_file) != state_now)
                fail("WorldOverhaul's Steam state changed while the interrupted write was being finished; it was left for review");
            if (state_unapplied) {
                if (hash_or_empty(state_file) != state_previous)
                    fail("WorldOverhaul's Steam state changed while the interrupted write was being finished; it was left for review");
                save_state(state_file, planned_state);
                if (hash_or_empty(state_file) != state_expected)
                    fail("WorldOverhaul's Steam state did not verify after the interrupted write was finished; it was left for review");
            }
            fs::remove(journal, error);
            outcome.ok = true;
            outcome.changed = true;
            outcome.message = "Finished an interrupted Steam write.";
            return outcome;
        }
        if (untouched) {
            // Nothing was applied to Steam's files. The journal is cleared, but
            // only while the state still matches what this transaction started
            // from or already finished as.
            if (!state_unapplied && !state_applied)
                fail("WorldOverhaul's Steam state was changed by something else; the interrupted write was left for review");
            fs::remove(journal, error);
            outcome.ok = true;
            outcome.changed = state_applied;
            outcome.message = state_applied ? "The interrupted Steam write was already finished."
                                            : "The interrupted Steam write had not been applied.";
            return outcome;
        }

        // A partially applied write. Every original must be reproducible before
        // anything is touched, so a third-party change is never overwritten and
        // a repair never becomes a new corruption.
        std::vector<std::string> problems;
        for (size_t index = 0; index < files.size(); ++index) {
            const RecoveryFile& file = files[index];
            if (current[index] == file.previous) continue;
            if (current[index] != file.target) {
                problems.push_back(to_utf8(file.path.native()) + " was changed by something else");
                continue;
            }
            if (file.previous.empty()) continue;  // a new file: removing it restores the original
            if (file.backup.empty()) {
                problems.push_back("no backup was recorded for " + to_utf8(file.path.native()));
                continue;
            }
            if (hash_or_empty(to_wide(file.backup)) != file.previous)
                problems.push_back("the backup of " + to_utf8(file.path.native()) + " no longer matches the recorded original");
        }
        // A half-applied write can only start from the state the journal
        // recorded; an ownership record that already names the shortcut would
        // mean the files and the state disagree, which is not this transaction.
        if (!state_unapplied)
            problems.push_back("WorldOverhaul's Steam state was changed by something else");
        if (!problems.empty()) {
            outcome.ok = false;
            outcome.message = "An interrupted Steam write could not be repaired safely (" + join_problems(problems) +
                              "); it was left for review.";
            return outcome;
        }
        if (have_scope && !running_steam(scoped.root).empty()) {
            outcome.ok = false;
            outcome.message = "Steam is running again, so the interrupted Steam write was left for review. "
                              "Close Steam and run setup again to retry.";
            return outcome;
        }
        // Final preflight on the exact bytes about to be replaced, immediately
        // before the first mutation.
        for (size_t index = 0; index < files.size(); ++index) {
            if (hash_or_empty(files[index].path) != current[index]) {
                outcome.ok = false;
                outcome.message = "An interrupted Steam write could not be repaired safely (" +
                                  to_utf8(files[index].path.native()) + " changed while it was being repaired); "
                                  "it was left for review.";
                return outcome;
            }
        }
        if (!state_file.empty() && hash_or_empty(state_file) != state_previous) {
            outcome.ok = false;
            outcome.message = "An interrupted Steam write could not be repaired safely (WorldOverhaul's Steam state "
                              "changed while it was being repaired); it was left for review.";
            return outcome;
        }
        std::vector<std::string> failures;
        for (size_t index = 0; index < files.size(); ++index) {
            if (current[index] != files[index].target) continue;
            const std::string problem = restore_original(files[index]);
            if (!problem.empty()) failures.push_back(problem);
        }
        if (failures.empty()) {
            for (size_t index = 0; index < files.size(); ++index)
                if (hash_or_empty(files[index].path) != files[index].previous)
                    failures.push_back(to_utf8(files[index].path.native()) + " did not return to its original content");
            if (!state_file.empty() && hash_or_empty(state_file) != state_previous)
                failures.push_back("WorldOverhaul's Steam state did not return to its original value");
        }
        if (!failures.empty()) {
            outcome.ok = false;
            outcome.message = "An interrupted Steam write could not be repaired safely (" + join_problems(failures) +
                              "); it was left for review.";
            return outcome;
        }
        fs::remove(journal, error);
        outcome.ok = true;
        outcome.changed = true;
        outcome.message = "Rolled back an interrupted Steam write.";
        return outcome;
    } catch (const std::exception& error) {
        outcome.ok = false;
        outcome.changed = false;
        outcome.message = error.what();
    }
    return outcome;
}

Outcome recover(const fs::path& journal) {
    return recover_scoped(journal, {}, {});
}

}  // namespace steam_integration
