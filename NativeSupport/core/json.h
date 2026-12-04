#pragma once
// A small strict JSON value, parser and writer for the JSON files Core reads
// and writes (the tree types of vfx/core/trees/trees.json, spec 9.11.7; the
// citizen looks of vfx/core/citizens/citizens.json): objects (members kept in
// order, duplicate names refused), arrays, UTF-8 strings, int64 and double
// numbers, true, false and null. Taken from diagnostics' agent/json.h;
// components are separate DLLs and do not share sources. Pure logic: no
// Windows, no engine.

#include <cstddef>
#include <cstdint>
#include <string>
#include <string_view>
#include <vector>

namespace world_overhaul::core::json {

class Json {
public:
    enum class Type : std::uint8_t { Null, Bool, Integer, Real, Text, Array, Object };

    Json() noexcept {}  // null

    static Json MakeNull() noexcept { return Json(); }
    static Json MakeBool(bool value) noexcept;
    static Json MakeInteger(std::int64_t value) noexcept;
    static Json MakeReal(double value) noexcept;
    static Json MakeText(std::string value) noexcept;
    static Json MakeArray() noexcept;
    static Json MakeObject() noexcept;

    Type type() const noexcept { return type_; }
    bool IsNull() const noexcept { return type_ == Type::Null; }
    bool IsBool() const noexcept { return type_ == Type::Bool; }
    bool IsInteger() const noexcept { return type_ == Type::Integer; }
    bool IsReal() const noexcept { return type_ == Type::Real; }
    bool IsNumber() const noexcept { return type_ == Type::Integer || type_ == Type::Real; }
    bool IsText() const noexcept { return type_ == Type::Text; }
    bool IsArray() const noexcept { return type_ == Type::Array; }
    bool IsObject() const noexcept { return type_ == Type::Object; }

    // Each answers the stored value of its own type (false, 0 or "" for
    // another type); AsReal also converts an Integer.
    bool AsBool() const noexcept { return type_ == Type::Bool && bool_; }
    std::int64_t AsInteger() const noexcept { return type_ == Type::Integer ? integer_ : 0; }
    double AsReal() const noexcept;
    const std::string& AsText() const noexcept { return text_; }

    // Array: its items. Object: its member values, in order, with Names()
    // holding the member names at the same positions. Empty otherwise.
    const std::vector<Json>& Items() const noexcept { return items_; }
    const std::vector<std::string>& Names() const noexcept { return names_; }

    // Object: the value of that member, or null when absent (or not an
    // object).
    const Json* Find(std::string_view name) const noexcept;
    // Object: appends a member (the caller keeps names unique). Array: appends
    // an item. Ignored on other types. May throw std::bad_alloc.
    Json& Add(std::string name, Json value);
    Json& Push(Json value);

    // For editing a parsed document in place (citizens.json merges component
    // entries into it). FindMutable: Find's member, writable. Set: replaces the
    // member's value or appends it (Object only; may throw std::bad_alloc).
    // MutableItems: an Array's items, writable (on an Object the names stay as
    // they are, so a caller must not add or remove items there).
    Json* FindMutable(std::string_view name) noexcept;
    Json& Set(std::string name, Json value);
    std::vector<Json>& MutableItems() noexcept { return items_; }

private:
    Type type_ = Type::Null;
    bool bool_ = false;
    std::int64_t integer_ = 0;
    double real_ = 0.0;
    std::string text_;
    std::vector<Json> items_;
    std::vector<std::string> names_;
};

inline constexpr std::size_t MaxJsonDepth = 64;

// Parses one complete JSON text (RFC 8259, strict): only white space after
// the value; strings in valid UTF-8 without raw control characters, every
// escape including \uXXXX and surrogate pairs (a lone surrogate is refused);
// at most MaxJsonDepth nested arrays and objects; no duplicate member names.
// An integer literal (no fraction or exponent) that fits int64 is an Integer,
// every other number a Real (finite only). On failure value is null and error
// holds a short English reason with the byte offset. Never throws.
bool ParseJson(std::string_view text, Json& value, std::string& error) noexcept;

// Writes value as JSON text that ParseJson reads back to the same value: a
// Real always keeps a fraction or exponent ("3.0"), a non-finite Real is
// written as null, invalid UTF-8 in a string becomes U+FFFD. Pretty: objects
// and arrays one member or item per line, indented by two spaces, an array of
// scalars only on one line; a final newline. May throw std::bad_alloc.
[[nodiscard]] std::string WriteJson(const Json& value, bool pretty = false);

}  // namespace world_overhaul::core::json
