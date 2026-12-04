#pragma once
// Binary KeyValues support for Steam's shortcuts.vdf catalogue.
//
// Steam stores non-Steam shortcuts as a binary KeyValues object named
// "shortcuts". Only the four encodings observed in that file are implemented:
// object (0x00), NUL-terminated string (0x01), little-endian int32 (0x02) and
// the end-of-object marker (0x08). Any other type marker aborts parsing, so an
// unfamiliar file is never rewritten with a different encoding. Unrelated
// entries and fields keep their position, order and value.
#include <cstdint>
#include <stdexcept>
#include <string>
#include <vector>

namespace steam_vdf {

struct Error : std::runtime_error {
    using std::runtime_error::runtime_error;
};

enum class Type : uint8_t { Object = 0x00, String = 0x01, Int32 = 0x02, End = 0x08 };

struct Node {
    std::string key;
    Type type = Type::Object;
    std::string string;          // Type::String
    int32_t integer = 0;         // Type::Int32
    std::vector<Node> children;  // Type::Object

    Node() = default;
    static Node object(std::string key);
    static Node text(std::string key, std::string value);
    static Node number(std::string key, int32_t value);
};

const Node* find(const std::vector<Node>& nodes, const std::string& key);
Node* find(std::vector<Node>& nodes, const std::string& key);
const std::string* text_of(const std::vector<Node>& nodes, const std::string& key);
bool int_of(const std::vector<Node>& nodes, const std::string& key, int32_t& value);
// Replaces the value of the first matching field, or appends a new field.
void write_text(std::vector<Node>& nodes, const std::string& key, const std::string& value);
void write_int(std::vector<Node>& nodes, const std::string& key, int32_t value);
void write_object(std::vector<Node>& nodes, const std::string& key);

// Parses a complete "shortcuts" catalogue and returns its entry objects in
// stored order. Throws Error for malformed or unsupported input.
std::vector<Node> parse(const std::vector<uint8_t>& bytes);
std::vector<uint8_t> serialize(const std::vector<Node>& entries);

// Standard CRC-32 (IEEE), matching Steam's shortcut-ID seeding for new entries.
uint32_t crc32(const std::string& text);

}  // namespace steam_vdf
