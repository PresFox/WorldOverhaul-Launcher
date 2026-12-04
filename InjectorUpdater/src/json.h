#pragma once

// Strict, self-contained JSON reader/writer for the updater manifest, the
// launcher baseline marker, the transaction journal and the ready handshake.
//
// The updater deliberately carries no third-party JSON dependency: it must stay
// a tiny static executable that runs before the launcher closes. Documented
// input is a manifest whose bytes are authenticated by a digest supplied on the
// command line, but the parser is still strict and non-recursive-safe so that a
// truncated or hostile file can never crash the updater:
//   * one JSON value per document, trailing bytes rejected;
//   * duplicate object keys rejected;
//   * integer/float grammar follows JSON, leading zeroes rejected;
//   * string escapes validated, lone surrogates rejected;
//   * nesting depth capped.

#include <cstdint>
#include <map>
#include <memory>
#include <stdexcept>
#include <string>
#include <string_view>
#include <utility>
#include <vector>

namespace updater {

class JsonError : public std::runtime_error {
public:
    explicit JsonError(const std::string& message) : std::runtime_error(message) {}
};

class Json final {
public:
    enum class Type { Null, Bool, Number, String, Array, Object };

    Json() = default;
    static Json Null();
    static Json Bool(bool value);
    static Json Number(double value);
    static Json Integer(std::int64_t value);
    static Json String(std::string value);
    static Json Array();
    static Json Object();

    // Throws JsonError with a byte-offset diagnostic on any malformed input.
    static Json Parse(std::string_view utf8);

    Type type() const { return type_; }
    bool is_null() const { return type_ == Type::Null; }
    bool is_bool() const { return type_ == Type::Bool; }
    bool is_number() const { return type_ == Type::Number; }
    bool is_integer() const { return is_integer_; }
    bool is_string() const { return type_ == Type::String; }
    bool is_array() const { return type_ == Type::Array; }
    bool is_object() const { return type_ == Type::Object; }

    bool as_bool() const;                       // throws when not a bool
    double as_number() const;                   // throws when not a number
    std::int64_t as_int64() const;              // throws when not an integral number
    const std::string& as_string() const;       // throws when not a string
    const std::vector<Json>& items() const;     // throws when not an array
    const std::vector<std::pair<std::string, Json>>& members() const;  // throws when not an object

    const Json* find(std::string_view key) const;
    bool has(std::string_view key) const { return find(key) != nullptr; }
    const Json& at(std::string_view key) const;                 // throws JsonError when missing
    std::string string_at(std::string_view key) const;          // throws when missing or not a string
    const std::string* optional_string(std::string_view key) const;

    // Builder support (used for the journal and ready handshake).
    void set(std::string key, Json value);
    void push(Json value);

    std::string dump(int indent = -1) const;

private:
    Type type_ = Type::Null;
    bool bool_ = false;
    double number_ = 0.0;
    std::int64_t integer_ = 0;
    bool is_integer_ = false;
    std::string string_;
    std::vector<Json> array_;
    std::vector<std::pair<std::string, Json>> object_;
};

std::string JsonEscape(std::string_view utf8);

}  // namespace updater
