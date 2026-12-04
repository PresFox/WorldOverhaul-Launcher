// Core's JSON (json.h), taken from diagnostics' agent/json.cpp. The parser is
// a recursive descent over the bytes with an explicit nesting count; a number
// is checked against the JSON grammar first and then converted with
// std::from_chars. The writer is diagnostics' with a pretty layout added.

#include "json.h"

#include <charconv>
#include <cmath>
#include <cstdio>
#include <system_error>
#include <unordered_set>
#include <utility>

namespace world_overhaul::core::json {
namespace {

bool IsDigit(const char character) noexcept { return character >= '0' && character <= '9'; }

// The length of the UTF-8 sequence starting at text[index] (whose first byte
// is at least 0x80 or ASCII), or 0 when it is not a valid sequence: no
// overlong form, no UTF-16 surrogate, nothing above U+10FFFF, not cut off.
std::size_t Utf8SequenceLength(const std::string_view text, const std::size_t index) noexcept {
    const std::size_t left = text.size() - index;
    const auto at = [&text, index](const std::size_t offset) noexcept {
        return static_cast<unsigned>(static_cast<unsigned char>(text[index + offset]));
    };
    const auto continuation = [&at, left](const std::size_t offset) noexcept {
        return offset < left && (at(offset) & 0xC0u) == 0x80u;
    };
    const unsigned lead = at(0);
    if (lead < 0x80u) return 1;
    if (lead >= 0xC2u && lead <= 0xDFu) return continuation(1) ? 2 : 0;
    if (lead >= 0xE0u && lead <= 0xEFu) {
        if (!continuation(1) || !continuation(2)) return 0;
        if (lead == 0xE0u && at(1) < 0xA0u) return 0;  // overlong
        if (lead == 0xEDu && at(1) > 0x9Fu) return 0;  // a surrogate
        return 3;
    }
    if (lead >= 0xF0u && lead <= 0xF4u) {
        if (!continuation(1) || !continuation(2) || !continuation(3)) return 0;
        if (lead == 0xF0u && at(1) < 0x90u) return 0;  // overlong
        if (lead == 0xF4u && at(1) > 0x8Fu) return 0;  // above U+10FFFF
        return 4;
    }
    return 0;
}

void AppendUtf8(std::string& out, const std::uint32_t point) {
    if (point < 0x80u) {
        out.push_back(static_cast<char>(point));
    } else if (point < 0x800u) {
        out.push_back(static_cast<char>(0xC0u | (point >> 6)));
        out.push_back(static_cast<char>(0x80u | (point & 0x3Fu)));
    } else if (point < 0x10000u) {
        out.push_back(static_cast<char>(0xE0u | (point >> 12)));
        out.push_back(static_cast<char>(0x80u | ((point >> 6) & 0x3Fu)));
        out.push_back(static_cast<char>(0x80u | (point & 0x3Fu)));
    } else {
        out.push_back(static_cast<char>(0xF0u | (point >> 18)));
        out.push_back(static_cast<char>(0x80u | ((point >> 12) & 0x3Fu)));
        out.push_back(static_cast<char>(0x80u | ((point >> 6) & 0x3Fu)));
        out.push_back(static_cast<char>(0x80u | (point & 0x3Fu)));
    }
}

class Parser {
public:
    Parser(const std::string_view text, std::string& error) noexcept : text_(text), error_(error) {}

    bool Document(Json& value) {
        SkipSpace();
        if (!Value(value, 0)) return false;
        SkipSpace();
        if (position_ != text_.size()) return Fail("unexpected data after the value");
        return true;
    }

private:
    bool Fail(const char* const reason) {
        error_ = reason;
        error_ += " at offset ";
        error_ += std::to_string(position_);
        return false;
    }

    bool At(const char character) const noexcept {
        return position_ < text_.size() && text_[position_] == character;
    }

    void SkipSpace() noexcept {
        while (position_ < text_.size()) {
            const char character = text_[position_];
            if (character != ' ' && character != '\t' && character != '\n' && character != '\r') return;
            ++position_;
        }
    }

    // depth: the arrays and objects around this value.
    bool Value(Json& value, const std::size_t depth) {
        if (position_ >= text_.size()) return Fail("unexpected end of the text");
        const char character = text_[position_];
        switch (character) {
        case '{':
            return Object(value, depth + 1);
        case '[':
            return Array(value, depth + 1);
        case '"': {
            std::string text;
            if (!Text(text)) return false;
            value = Json::MakeText(std::move(text));
            return true;
        }
        case 't':
            return Literal("true", Json::MakeBool(true), value);
        case 'f':
            return Literal("false", Json::MakeBool(false), value);
        case 'n':
            return Literal("null", Json::MakeNull(), value);
        default:
            if (character == '-' || IsDigit(character)) return Number(value);
            return Fail("unexpected character");
        }
    }

    bool Literal(const std::string_view word, Json literal, Json& value) {
        if (text_.substr(position_, word.size()) != word) return Fail("invalid literal");
        position_ += word.size();
        value = std::move(literal);
        return true;
    }

    bool Digits() noexcept {
        if (position_ >= text_.size() || !IsDigit(text_[position_])) return false;
        while (position_ < text_.size() && IsDigit(text_[position_])) ++position_;
        return true;
    }

    bool Number(Json& value) {
        const std::size_t start = position_;
        bool integral = true;
        if (At('-')) ++position_;
        if (At('0')) {
            ++position_;
        } else if (!Digits()) {
            return Fail("invalid number");
        }
        if (At('.')) {
            integral = false;
            ++position_;
            if (!Digits()) return Fail("invalid number");
        }
        if (At('e') || At('E')) {
            integral = false;
            ++position_;
            if (At('+') || At('-')) ++position_;
            if (!Digits()) return Fail("invalid number");
        }
        const char* const first = text_.data() + start;
        const char* const last = text_.data() + position_;
        if (integral) {
            std::int64_t integer{};
            const std::from_chars_result parsed = std::from_chars(first, last, integer);
            if (parsed.ec == std::errc() && parsed.ptr == last) {
                value = Json::MakeInteger(integer);
                return true;
            }
            // Beyond int64: a Real, like any other number.
        }
        double real{};
        const std::from_chars_result parsed = std::from_chars(first, last, real);
        if (parsed.ec != std::errc() || parsed.ptr != last || !std::isfinite(real))
            return Fail("number out of range");
        value = Json::MakeReal(real);
        return true;
    }

    bool Hex4(std::uint32_t& unit) {
        if (text_.size() - position_ < 4) return Fail("invalid \\u escape");
        unit = 0;
        for (int index = 0; index < 4; ++index) {
            const char character = text_[position_ + static_cast<std::size_t>(index)];
            std::uint32_t digit{};
            if (character >= '0' && character <= '9')
                digit = static_cast<std::uint32_t>(character - '0');
            else if (character >= 'a' && character <= 'f')
                digit = static_cast<std::uint32_t>(character - 'a' + 10);
            else if (character >= 'A' && character <= 'F')
                digit = static_cast<std::uint32_t>(character - 'A' + 10);
            else
                return Fail("invalid \\u escape");
            unit = unit * 16u + digit;
        }
        position_ += 4;
        return true;
    }

    // position_ is just past the backslash.
    bool Escape(std::string& out) {
        if (position_ >= text_.size()) return Fail("unterminated escape");
        const char character = text_[position_++];
        switch (character) {
        case '"':
            out.push_back('"');
            return true;
        case '\\':
            out.push_back('\\');
            return true;
        case '/':
            out.push_back('/');
            return true;
        case 'b':
            out.push_back('\b');
            return true;
        case 'f':
            out.push_back('\f');
            return true;
        case 'n':
            out.push_back('\n');
            return true;
        case 'r':
            out.push_back('\r');
            return true;
        case 't':
            out.push_back('\t');
            return true;
        case 'u': {
            std::uint32_t unit{};
            if (!Hex4(unit)) return false;
            if (unit >= 0xD800u && unit <= 0xDBFFu) {
                if (!At('\\') || position_ + 1 >= text_.size() || text_[position_ + 1] != 'u')
                    return Fail("lone surrogate in a \\u escape");
                position_ += 2;
                std::uint32_t low{};
                if (!Hex4(low)) return false;
                if (low < 0xDC00u || low > 0xDFFFu) return Fail("lone surrogate in a \\u escape");
                unit = 0x10000u + ((unit - 0xD800u) << 10) + (low - 0xDC00u);
            } else if (unit >= 0xDC00u && unit <= 0xDFFFu) {
                return Fail("lone surrogate in a \\u escape");
            }
            AppendUtf8(out, unit);
            return true;
        }
        default:
            --position_;
            return Fail("invalid escape");
        }
    }

    // position_ is at the opening quote.
    bool Text(std::string& out) {
        ++position_;
        while (true) {
            // The plain run up to the next quote, backslash, control or
            // non-ASCII byte, copied at once.
            const std::size_t run = position_;
            while (position_ < text_.size()) {
                const auto byte = static_cast<unsigned char>(text_[position_]);
                if (byte == '"' || byte == '\\' || byte < 0x20u || byte >= 0x80u) break;
                ++position_;
            }
            out.append(text_.data() + run, position_ - run);
            if (position_ >= text_.size()) return Fail("unterminated string");
            const auto byte = static_cast<unsigned char>(text_[position_]);
            if (byte == '"') {
                ++position_;
                return true;
            }
            if (byte == '\\') {
                ++position_;
                if (!Escape(out)) return false;
                continue;
            }
            if (byte < 0x20u) return Fail("control character in a string");
            const std::size_t length = Utf8SequenceLength(text_, position_);
            if (length == 0) return Fail("invalid UTF-8 in a string");
            out.append(text_.data() + position_, length);
            position_ += length;
        }
    }

    bool Array(Json& value, const std::size_t depth) {
        if (depth > MaxJsonDepth) return Fail("nesting deeper than 64 levels");
        ++position_;
        Json array = Json::MakeArray();
        SkipSpace();
        if (At(']')) {
            ++position_;
            value = std::move(array);
            return true;
        }
        while (true) {
            SkipSpace();
            Json item;
            if (!Value(item, depth)) return false;
            array.Push(std::move(item));
            SkipSpace();
            if (At(',')) {
                ++position_;
                continue;
            }
            if (At(']')) {
                ++position_;
                value = std::move(array);
                return true;
            }
            return Fail(position_ >= text_.size() ? "unterminated array" : "expected , or ] in an array");
        }
    }

    bool Object(Json& value, const std::size_t depth) {
        if (depth > MaxJsonDepth) return Fail("nesting deeper than 64 levels");
        ++position_;
        Json object = Json::MakeObject();
        std::unordered_set<std::string> seen;
        SkipSpace();
        if (At('}')) {
            ++position_;
            value = std::move(object);
            return true;
        }
        while (true) {
            SkipSpace();
            if (!At('"')) return Fail("expected a member name");
            const std::size_t nameOffset = position_;
            std::string name;
            if (!Text(name)) return false;
            if (!seen.insert(name).second) {
                position_ = nameOffset;
                return Fail("duplicate member name");
            }
            SkipSpace();
            if (!At(':')) return Fail("expected : after a member name");
            ++position_;
            SkipSpace();
            Json member;
            if (!Value(member, depth)) return false;
            object.Add(std::move(name), std::move(member));
            SkipSpace();
            if (At(',')) {
                ++position_;
                continue;
            }
            if (At('}')) {
                ++position_;
                value = std::move(object);
                return true;
            }
            return Fail(position_ >= text_.size() ? "unterminated object" : "expected , or } in an object");
        }
    }

    std::string_view text_;
    std::size_t position_ = 0;
    std::string& error_;
};

void AppendText(const std::string_view text, std::string& out) {
    out.push_back('"');
    std::size_t index = 0;
    while (index < text.size()) {
        const auto byte = static_cast<unsigned char>(text[index]);
        if (byte >= 0x80u) {
            const std::size_t length = Utf8SequenceLength(text, index);
            if (length == 0) {
                out.append("\xEF\xBF\xBD");  // U+FFFD for one invalid byte
                ++index;
            } else {
                out.append(text.data() + index, length);
                index += length;
            }
            continue;
        }
        switch (byte) {
        case '"':
            out.append("\\\"");
            break;
        case '\\':
            out.append("\\\\");
            break;
        case '\b':
            out.append("\\b");
            break;
        case '\f':
            out.append("\\f");
            break;
        case '\n':
            out.append("\\n");
            break;
        case '\r':
            out.append("\\r");
            break;
        case '\t':
            out.append("\\t");
            break;
        default:
            if (byte < 0x20u) {
                char escape[8]{};
                (void)std::snprintf(escape, sizeof escape, "\\u%04x", static_cast<unsigned>(byte));
                out.append(escape);
            } else {
                out.push_back(static_cast<char>(byte));
            }
            break;
        }
        ++index;
    }
    out.push_back('"');
}

void AppendReal(const double value, std::string& out) {
    if (!std::isfinite(value)) {
        out.append("null");
        return;
    }
    char buffer[64]{};
    const std::to_chars_result written = std::to_chars(buffer, buffer + sizeof buffer, value);
    if (written.ec != std::errc()) {
        out.append("null");
        return;
    }
    const std::string_view text(buffer, static_cast<std::size_t>(written.ptr - buffer));
    out.append(text);
    // So it parses back as a Real: "3" becomes "3.0".
    if (text.find_first_of(".eE") == std::string_view::npos) out.append(".0");
}

bool IsScalar(const Json& value) noexcept {
    return value.type() != Json::Type::Array && value.type() != Json::Type::Object;
}

void Indent(std::string& out, const std::size_t depth) {
    out.push_back('\n');
    out.append(depth * 2, ' ');
}

void AppendJson(const Json& value, std::string& out, const bool pretty, const std::size_t depth) {
    switch (value.type()) {
    case Json::Type::Null:
        out.append("null");
        break;
    case Json::Type::Bool:
        out.append(value.AsBool() ? "true" : "false");
        break;
    case Json::Type::Integer: {
        char buffer[24]{};
        const std::to_chars_result written = std::to_chars(buffer, buffer + sizeof buffer, value.AsInteger());
        out.append(buffer, static_cast<std::size_t>(written.ptr - buffer));
        break;
    }
    case Json::Type::Real:
        AppendReal(value.AsReal(), out);
        break;
    case Json::Type::Text:
        AppendText(value.AsText(), out);
        break;
    case Json::Type::Array: {
        const std::vector<Json>& items = value.Items();
        bool inline_ = !pretty || items.empty();
        if (!inline_) {
            inline_ = true;
            for (const Json& item : items) inline_ = inline_ && IsScalar(item);
        }
        out.push_back('[');
        for (std::size_t index = 0; index < items.size(); ++index) {
            if (index != 0) out.append(inline_ && pretty ? ", " : ",");
            if (!inline_) Indent(out, depth + 1);
            AppendJson(items[index], out, pretty, depth + 1);
        }
        if (!inline_) Indent(out, depth);
        out.push_back(']');
        break;
    }
    case Json::Type::Object: {
        const std::vector<std::string>& names = value.Names();
        const std::vector<Json>& items = value.Items();
        out.push_back('{');
        for (std::size_t index = 0; index < names.size() && index < items.size(); ++index) {
            if (index != 0) out.push_back(',');
            if (pretty) Indent(out, depth + 1);
            AppendText(names[index], out);
            out.append(pretty ? ": " : ":");
            AppendJson(items[index], out, pretty, depth + 1);
        }
        if (pretty && !names.empty()) Indent(out, depth);
        out.push_back('}');
        break;
    }
    }
}

}  // namespace

Json Json::MakeBool(const bool value) noexcept {
    Json json;
    json.type_ = Type::Bool;
    json.bool_ = value;
    return json;
}

Json Json::MakeInteger(const std::int64_t value) noexcept {
    Json json;
    json.type_ = Type::Integer;
    json.integer_ = value;
    return json;
}

Json Json::MakeReal(const double value) noexcept {
    Json json;
    json.type_ = Type::Real;
    json.real_ = value;
    return json;
}

Json Json::MakeText(std::string value) noexcept {
    Json json;
    json.type_ = Type::Text;
    json.text_ = std::move(value);
    return json;
}

Json Json::MakeArray() noexcept {
    Json json;
    json.type_ = Type::Array;
    return json;
}

Json Json::MakeObject() noexcept {
    Json json;
    json.type_ = Type::Object;
    return json;
}

double Json::AsReal() const noexcept {
    if (type_ == Type::Real) return real_;
    if (type_ == Type::Integer) return static_cast<double>(integer_);
    return 0.0;
}

const Json* Json::Find(const std::string_view name) const noexcept {
    if (type_ != Type::Object) return nullptr;
    for (std::size_t index = 0; index < names_.size(); ++index)
        if (names_[index] == name) return &items_[index];
    return nullptr;
}

Json& Json::Add(std::string name, Json value) {
    if (type_ != Type::Object) return *this;
    items_.push_back(std::move(value));
    try {
        names_.push_back(std::move(name));
    } catch (...) {
        items_.pop_back();  // names and values stay paired
        throw;
    }
    return *this;
}

Json& Json::Push(Json value) {
    if (type_ == Type::Array) items_.push_back(std::move(value));
    return *this;
}

Json* Json::FindMutable(const std::string_view name) noexcept {
    if (type_ != Type::Object) return nullptr;
    for (std::size_t index = 0; index < names_.size(); ++index)
        if (names_[index] == name) return &items_[index];
    return nullptr;
}

Json& Json::Set(std::string name, Json value) {
    if (Json* const existing = FindMutable(name)) {
        *existing = std::move(value);
        return *this;
    }
    return Add(std::move(name), std::move(value));
}

bool ParseJson(const std::string_view text, Json& value, std::string& error) noexcept {
    value = Json();
    try {
        error.clear();
        Parser parser(text, error);
        Json parsed;
        if (!parser.Document(parsed)) return false;
        value = std::move(parsed);
        return true;
    } catch (...) {
        value = Json();
        try {
            error = "out of memory";
        } catch (...) {
        }
        return false;
    }
}

std::string WriteJson(const Json& value, const bool pretty) {
    std::string out;
    AppendJson(value, out, pretty, 0);
    if (pretty) out.push_back('\n');
    return out;
}

}  // namespace world_overhaul::core::json
