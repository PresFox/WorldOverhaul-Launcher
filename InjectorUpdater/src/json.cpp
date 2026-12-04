#include "json.h"

#include <cmath>
#include <cstdio>
#include <limits>

namespace updater {
namespace {

constexpr int kMaxDepth = 64;
constexpr std::size_t kMaxInputBytes = 8u * 1024u * 1024u;

char LowerHex(unsigned value) {
    return static_cast<char>(value < 10 ? ('0' + value) : ('a' + (value - 10)));
}

void AppendUtf8(std::string& out, unsigned code_point) {
    if (code_point <= 0x7Fu) {
        out.push_back(static_cast<char>(code_point));
    } else if (code_point <= 0x7FFu) {
        out.push_back(static_cast<char>(0xC0u | (code_point >> 6)));
        out.push_back(static_cast<char>(0x80u | (code_point & 0x3Fu)));
    } else if (code_point <= 0xFFFFu) {
        out.push_back(static_cast<char>(0xE0u | (code_point >> 12)));
        out.push_back(static_cast<char>(0x80u | ((code_point >> 6) & 0x3Fu)));
        out.push_back(static_cast<char>(0x80u | (code_point & 0x3Fu)));
    } else {
        out.push_back(static_cast<char>(0xF0u | (code_point >> 18)));
        out.push_back(static_cast<char>(0x80u | ((code_point >> 12) & 0x3Fu)));
        out.push_back(static_cast<char>(0x80u | ((code_point >> 6) & 0x3Fu)));
        out.push_back(static_cast<char>(0x80u | (code_point & 0x3Fu)));
    }
}

class Parser final {
public:
    explicit Parser(std::string_view text) : text_(text) {}

    Json ParseDocument() {
        SkipWhitespace();
        Json value = ParseValue(0);
        SkipWhitespace();
        if (position_ != text_.size()) {
            Fail("unexpected trailing content");
        }
        return value;
    }

private:
    [[noreturn]] void Fail(const std::string& message) const {
        throw JsonError("JSON error at byte " + std::to_string(position_) + ": " + message);
    }

    bool AtEnd() const { return position_ >= text_.size(); }
    char Peek() const {
        if (AtEnd()) {
            Fail("unexpected end of input");
        }
        return text_[position_];
    }

    void SkipWhitespace() {
        while (!AtEnd()) {
            const char c = text_[position_];
            if (c == ' ' || c == '\t' || c == '\n' || c == '\r') {
                ++position_;
                continue;
            }
            break;
        }
    }

    void Expect(char expected) {
        if (AtEnd() || text_[position_] != expected) {
            Fail(std::string("expected '") + expected + "'");
        }
        ++position_;
    }

    bool ConsumeLiteral(std::string_view literal) {
        if (text_.size() - position_ < literal.size()) {
            return false;
        }
        if (text_.compare(position_, literal.size(), literal) != 0) {
            return false;
        }
        position_ += literal.size();
        return true;
    }

    Json ParseValue(int depth) {
        if (depth > kMaxDepth) {
            Fail("nesting depth limit exceeded");
        }
        switch (Peek()) {
            case '{': return ParseObject(depth);
            case '[': return ParseArray(depth);
            case '"': return Json::String(ParseString());
            case 't':
                if (ConsumeLiteral("true")) {
                    return Json::Bool(true);
                }
                Fail("invalid literal");
            case 'f':
                if (ConsumeLiteral("false")) {
                    return Json::Bool(false);
                }
                Fail("invalid literal");
            case 'n':
                if (ConsumeLiteral("null")) {
                    return Json::Null();
                }
                Fail("invalid literal");
            default: return ParseNumber();
        }
    }

    Json ParseObject(int depth) {
        Expect('{');
        Json object = Json::Object();
        SkipWhitespace();
        if (!AtEnd() && text_[position_] == '}') {
            ++position_;
            return object;
        }
        for (;;) {
            SkipWhitespace();
            if (AtEnd() || text_[position_] != '"') {
                Fail("expected object member name");
            }
            std::string key = ParseString();
            SkipWhitespace();
            Expect(':');
            SkipWhitespace();
            Json value = ParseValue(depth + 1);
            if (object.find(key) != nullptr) {
                Fail("duplicate object member '" + key + "'");
            }
            object.set(std::move(key), std::move(value));
            SkipWhitespace();
            if (AtEnd()) {
                Fail("unterminated object");
            }
            if (text_[position_] == ',') {
                ++position_;
                continue;
            }
            if (text_[position_] == '}') {
                ++position_;
                return object;
            }
            Fail("expected ',' or '}'");
        }
    }

    Json ParseArray(int depth) {
        Expect('[');
        Json array = Json::Array();
        SkipWhitespace();
        if (!AtEnd() && text_[position_] == ']') {
            ++position_;
            return array;
        }
        for (;;) {
            SkipWhitespace();
            array.push(ParseValue(depth + 1));
            SkipWhitespace();
            if (AtEnd()) {
                Fail("unterminated array");
            }
            if (text_[position_] == ',') {
                ++position_;
                continue;
            }
            if (text_[position_] == ']') {
                ++position_;
                return array;
            }
            Fail("expected ',' or ']'");
        }
    }

    unsigned ParseHex4() {
        if (text_.size() - position_ < 4) {
            Fail("truncated \\u escape");
        }
        unsigned value = 0;
        for (int index = 0; index < 4; ++index) {
            const char c = text_[position_++];
            value <<= 4;
            if (c >= '0' && c <= '9') {
                value |= static_cast<unsigned>(c - '0');
            } else if (c >= 'a' && c <= 'f') {
                value |= static_cast<unsigned>(c - 'a' + 10);
            } else if (c >= 'A' && c <= 'F') {
                value |= static_cast<unsigned>(c - 'A' + 10);
            } else {
                Fail("invalid \\u escape digit");
            }
        }
        return value;
    }

    std::string ParseString() {
        Expect('"');
        std::string out;
        for (;;) {
            if (AtEnd()) {
                Fail("unterminated string");
            }
            const unsigned char raw = static_cast<unsigned char>(text_[position_]);
            if (raw == '"') {
                ++position_;
                return out;
            }
            if (raw == '\\') {
                ++position_;
                if (AtEnd()) {
                    Fail("unterminated escape");
                }
                const char escape = text_[position_++];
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
                        unsigned code_point = ParseHex4();
                        if (code_point >= 0xD800u && code_point <= 0xDBFFu) {
                            if (text_.size() - position_ < 2 || text_[position_] != '\\' ||
                                text_[position_ + 1] != 'u') {
                                Fail("high surrogate without a low surrogate");
                            }
                            position_ += 2;
                            const unsigned low = ParseHex4();
                            if (low < 0xDC00u || low > 0xDFFFu) {
                                Fail("invalid low surrogate");
                            }
                            code_point = 0x10000u + ((code_point - 0xD800u) << 10) + (low - 0xDC00u);
                        } else if (code_point >= 0xDC00u && code_point <= 0xDFFFu) {
                            Fail("lone low surrogate");
                        }
                        AppendUtf8(out, code_point);
                        break;
                    }
                    default: Fail("invalid escape character");
                }
                continue;
            }
            if (raw < 0x20u) {
                Fail("unescaped control character in string");
            }
            out.push_back(static_cast<char>(raw));
            ++position_;
        }
    }

    Json ParseNumber() {
        const std::size_t start = position_;
        if (!AtEnd() && text_[position_] == '-') {
            ++position_;
        }
        if (AtEnd()) {
            Fail("truncated number");
        }
        if (text_[position_] == '0') {
            ++position_;
        } else if (text_[position_] >= '1' && text_[position_] <= '9') {
            while (!AtEnd() && text_[position_] >= '0' && text_[position_] <= '9') {
                ++position_;
            }
        } else {
            Fail("invalid number");
        }
        bool integral = true;
        if (!AtEnd() && text_[position_] == '.') {
            integral = false;
            ++position_;
            if (AtEnd() || text_[position_] < '0' || text_[position_] > '9') {
                Fail("invalid fraction");
            }
            while (!AtEnd() && text_[position_] >= '0' && text_[position_] <= '9') {
                ++position_;
            }
        }
        if (!AtEnd() && (text_[position_] == 'e' || text_[position_] == 'E')) {
            integral = false;
            ++position_;
            if (!AtEnd() && (text_[position_] == '+' || text_[position_] == '-')) {
                ++position_;
            }
            if (AtEnd() || text_[position_] < '0' || text_[position_] > '9') {
                Fail("invalid exponent");
            }
            while (!AtEnd() && text_[position_] >= '0' && text_[position_] <= '9') {
                ++position_;
            }
        }
        const std::string literal(text_.substr(start, position_ - start));
        try {
            if (integral) {
                return Json::Integer(std::stoll(literal));
            }
            const double parsed = std::stod(literal);
            if (!std::isfinite(parsed)) {
                Fail("non-finite number");
            }
            return Json::Number(parsed);
        } catch (const JsonError&) {
            throw;
        } catch (...) {
            Fail("number out of range");
        }
    }

    std::string_view text_;
    std::size_t position_ = 0;
};

[[noreturn]] void TypeMismatch(const char* expected) {
    throw JsonError(std::string("expected JSON ") + expected);
}

}  // namespace

Json Json::Null() {
    Json value;
    value.type_ = Type::Null;
    return value;
}

Json Json::Bool(bool input) {
    Json value;
    value.type_ = Type::Bool;
    value.bool_ = input;
    return value;
}

Json Json::Number(double input) {
    Json value;
    value.type_ = Type::Number;
    value.number_ = input;
    return value;
}

Json Json::String(std::string input) {
    Json value;
    value.type_ = Type::String;
    value.string_ = std::move(input);
    return value;
}

Json Json::Integer(std::int64_t input) {
    Json value;
    value.type_ = Type::Number;
    value.number_ = static_cast<double>(input);
    value.is_integer_ = true;
    value.integer_ = input;
    return value;
}

Json Json::Array() {
    Json value;
    value.type_ = Type::Array;
    return value;
}

Json Json::Object() {
    Json value;
    value.type_ = Type::Object;
    return value;
}

Json Json::Parse(std::string_view utf8) {
    if (utf8.size() > kMaxInputBytes) {
        throw JsonError("JSON document exceeds the supported size");
    }
    Parser parser(utf8);
    return parser.ParseDocument();
}

bool Json::as_bool() const {
    if (type_ != Type::Bool) {
        TypeMismatch("boolean");
    }
    return bool_;
}

double Json::as_number() const {
    if (type_ != Type::Number) {
        TypeMismatch("number");
    }
    return number_;
}

std::int64_t Json::as_int64() const {
    if (type_ != Type::Number || !is_integer_) {
        TypeMismatch("integer");
    }
    return integer_;
}

const std::string& Json::as_string() const {
    if (type_ != Type::String) {
        TypeMismatch("string");
    }
    return string_;
}

const std::vector<Json>& Json::items() const {
    if (type_ != Type::Array) {
        TypeMismatch("array");
    }
    return array_;
}

const std::vector<std::pair<std::string, Json>>& Json::members() const {
    if (type_ != Type::Object) {
        TypeMismatch("object");
    }
    return object_;
}

const Json* Json::find(std::string_view key) const {
    if (type_ != Type::Object) {
        return nullptr;
    }
    for (const auto& member : object_) {
        if (member.first == key) {
            return &member.second;
        }
    }
    return nullptr;
}

const Json& Json::at(std::string_view key) const {
    const Json* found = find(key);
    if (found == nullptr) {
        throw JsonError("missing JSON member '" + std::string(key) + "'");
    }
    return *found;
}

std::string Json::string_at(std::string_view key) const {
    const Json& value = at(key);
    if (!value.is_string()) {
        throw JsonError("JSON member '" + std::string(key) + "' must be a string");
    }
    return value.as_string();
}

const std::string* Json::optional_string(std::string_view key) const {
    const Json* found = find(key);
    if (found == nullptr || !found->is_string()) {
        return nullptr;
    }
    return &found->string_;
}

void Json::set(std::string key, Json value) {
    if (type_ != Type::Object) {
        throw JsonError("set() requires a JSON object");
    }
    for (auto& member : object_) {
        if (member.first == key) {
            member.second = std::move(value);
            return;
        }
    }
    object_.emplace_back(std::move(key), std::move(value));
}

void Json::push(Json value) {
    if (type_ != Type::Array) {
        throw JsonError("push() requires a JSON array");
    }
    array_.push_back(std::move(value));
}

namespace {

void DumpInto(const Json& value, int indent, int depth, std::string& out) {
    const bool pretty = indent >= 0;
    const std::string pad = pretty ? std::string(static_cast<std::size_t>(indent * (depth + 1)), ' ') : std::string();
    const std::string pad_close = pretty ? std::string(static_cast<std::size_t>(indent * depth), ' ') : std::string();
    const char* newline = pretty ? "\n" : "";
    switch (value.type()) {
        case Json::Type::Null: out += "null"; break;
        case Json::Type::Bool: out += value.as_bool() ? "true" : "false"; break;
        case Json::Type::Number: {
            if (value.is_integer()) {
                out += std::to_string(value.as_int64());
            } else {
                char buffer[64];
                std::snprintf(buffer, sizeof(buffer), "%.17g", value.as_number());
                out += buffer;
            }
            break;
        }
        case Json::Type::String: out += JsonEscape(value.as_string()); break;
        case Json::Type::Array: {
            const auto& items = value.items();
            if (items.empty()) {
                out += "[]";
                break;
            }
            out += '[';
            for (std::size_t index = 0; index < items.size(); ++index) {
                if (index != 0) {
                    out += ',';
                }
                out += newline;
                out += pad;
                DumpInto(items[index], indent, depth + 1, out);
            }
            out += newline;
            out += pad_close;
            out += ']';
            break;
        }
        case Json::Type::Object: {
            const auto& members = value.members();
            if (members.empty()) {
                out += "{}";
                break;
            }
            out += '{';
            for (std::size_t index = 0; index < members.size(); ++index) {
                if (index != 0) {
                    out += ',';
                }
                out += newline;
                out += pad;
                out += JsonEscape(members[index].first);
                out += pretty ? ": " : ":";
                DumpInto(members[index].second, indent, depth + 1, out);
            }
            out += newline;
            out += pad_close;
            out += '}';
            break;
        }
    }
}

}  // namespace

std::string Json::dump(int indent) const {
    std::string out;
    DumpInto(*this, indent, 0, out);
    return out;
}

std::string JsonEscape(std::string_view utf8) {
    std::string out;
    out.push_back('"');
    for (const char raw : utf8) {
        const unsigned char c = static_cast<unsigned char>(raw);
        switch (c) {
            case '"': out += "\\\""; break;
            case '\\': out += "\\\\"; break;
            case '\b': out += "\\b"; break;
            case '\f': out += "\\f"; break;
            case '\n': out += "\\n"; break;
            case '\r': out += "\\r"; break;
            case '\t': out += "\\t"; break;
            default:
                if (c < 0x20u) {
                    out += "\\u00";
                    out.push_back(LowerHex((c >> 4) & 0xFu));
                    out.push_back(LowerHex(c & 0xFu));
                } else {
                    out.push_back(raw);
                }
                break;
        }
    }
    out.push_back('"');
    return out;
}

}  // namespace updater
