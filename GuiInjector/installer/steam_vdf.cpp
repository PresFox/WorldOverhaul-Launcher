#include "steam_vdf.hpp"
#include <array>

namespace steam_vdf {
namespace {
uint32_t crc_table(int index) {
    uint32_t value = static_cast<uint32_t>(index);
    for (int bit = 0; bit < 8; ++bit) value = (value & 1) ? 0xEDB88320u ^ (value >> 1) : value >> 1;
    return value;
}

std::string hex(uint8_t byte) {
    static const char digits[] = "0123456789abcdef";
    return std::string(1, digits[byte >> 4]) + std::string(1, digits[byte & 0x0F]);
}

// A real shortcuts catalogue is a few kilobytes; anything far larger is
// corrupt input rather than a shortcut list.
constexpr size_t max_catalogue_bytes = 16u * 1024u * 1024u;
// The root object, its entries and their children stay shallow in real files.
constexpr int max_vdf_depth = 32;

struct Reader {
    const std::vector<uint8_t>& bytes;
    size_t position = 0;

    [[noreturn]] void fail(const std::string& what) const {
        throw Error(what + " at byte " + std::to_string(position));
    }
    uint8_t take() {
        if (position >= bytes.size()) fail("truncated binary VDF");
        return bytes[position++];
    }
    std::string cstring() {
        std::string value;
        while (true) {
            uint8_t byte = take();
            if (byte == 0) return value;
            value.push_back(static_cast<char>(byte));
        }
    }
    int32_t int32() {
        uint32_t raw = 0;
        for (int shift = 0; shift < 32; shift += 8) raw |= static_cast<uint32_t>(take()) << shift;
        return static_cast<int32_t>(raw);
    }
    bool ended() const { return position >= bytes.size(); }
    uint8_t peek() {
        if (position >= bytes.size()) fail("truncated binary VDF");
        return bytes[position];
    }

    Node object(int depth) {
        if (depth > max_vdf_depth) fail("binary VDF nests deeper than the supported catalogue");
        uint8_t type = take();
        if (type != static_cast<uint8_t>(Type::Object))
            fail("expected an object, found type 0x" + hex(type));
        Node node;
        node.key = cstring();
        node.type = Type::Object;
        node.children = body(depth + 1);
        return node;
    }

    std::vector<Node> body(int depth) {
        if (depth > max_vdf_depth) fail("binary VDF nests deeper than the supported catalogue");
        std::vector<Node> children;
        while (true) {
            uint8_t type = peek();
            if (type == static_cast<uint8_t>(Type::End)) {
                ++position;
                return children;
            }
            if (type == static_cast<uint8_t>(Type::Object)) {
                children.push_back(object(depth));
                continue;
            }
            if (type == static_cast<uint8_t>(Type::String)) {
                ++position;
                Node node;
                node.key = cstring();
                node.type = Type::String;
                node.string = cstring();
                children.push_back(std::move(node));
                continue;
            }
            if (type == static_cast<uint8_t>(Type::Int32)) {
                ++position;
                Node node;
                node.key = cstring();
                node.type = Type::Int32;
                node.integer = int32();
                children.push_back(std::move(node));
                continue;
            }
            fail("unsupported binary VDF type 0x" + hex(type));
        }
    }
};

void write_object(std::vector<uint8_t>& out, const std::vector<Node>& nodes, const std::string& key) {
    out.push_back(static_cast<uint8_t>(Type::Object));
    out.insert(out.end(), key.begin(), key.end());
    out.push_back(0);
    for (const auto& node : nodes) {
        switch (node.type) {
            case Type::Object:
                write_object(out, node.children, node.key);
                break;
            case Type::String:
                out.push_back(static_cast<uint8_t>(Type::String));
                out.insert(out.end(), node.key.begin(), node.key.end());
                out.push_back(0);
                out.insert(out.end(), node.string.begin(), node.string.end());
                out.push_back(0);
                break;
            case Type::Int32:
                out.push_back(static_cast<uint8_t>(Type::Int32));
                out.insert(out.end(), node.key.begin(), node.key.end());
                out.push_back(0);
                out.push_back(static_cast<uint8_t>(node.integer & 0xFF));
                out.push_back(static_cast<uint8_t>((node.integer >> 8) & 0xFF));
                out.push_back(static_cast<uint8_t>((node.integer >> 16) & 0xFF));
                out.push_back(static_cast<uint8_t>((node.integer >> 24) & 0xFF));
                break;
            case Type::End:
                throw Error("an end marker cannot be stored as a value");
        }
    }
    out.push_back(static_cast<uint8_t>(Type::End));
}
}  // namespace

Node Node::object(std::string key) {
    Node node;
    node.key = std::move(key);
    node.type = Type::Object;
    return node;
}

Node Node::text(std::string key, std::string value) {
    Node node;
    node.key = std::move(key);
    node.type = Type::String;
    node.string = std::move(value);
    return node;
}

Node Node::number(std::string key, int32_t value) {
    Node node;
    node.key = std::move(key);
    node.type = Type::Int32;
    node.integer = value;
    return node;
}

const Node* find(const std::vector<Node>& nodes, const std::string& key) {
    for (const auto& node : nodes)
        if (node.key == key) return &node;
    return nullptr;
}

Node* find(std::vector<Node>& nodes, const std::string& key) {
    for (auto& node : nodes)
        if (node.key == key) return &node;
    return nullptr;
}

const std::string* text_of(const std::vector<Node>& nodes, const std::string& key) {
    const Node* node = find(nodes, key);
    return node && node->type == Type::String ? &node->string : nullptr;
}

bool int_of(const std::vector<Node>& nodes, const std::string& key, int32_t& value) {
    const Node* node = find(nodes, key);
    if (!node || node->type != Type::Int32) return false;
    value = node->integer;
    return true;
}

void write_text(std::vector<Node>& nodes, const std::string& key, const std::string& value) {
    if (Node* node = find(nodes, key)) {
        node->type = Type::String;
        node->string = value;
        return;
    }
    nodes.push_back(Node::text(key, value));
}

void write_int(std::vector<Node>& nodes, const std::string& key, int32_t value) {
    if (Node* node = find(nodes, key)) {
        node->type = Type::Int32;
        node->integer = value;
        return;
    }
    nodes.push_back(Node::number(key, value));
}

void write_object(std::vector<Node>& nodes, const std::string& key) {
    if (Node* node = find(nodes, key)) {
        node->type = Type::Object;
        node->children.clear();
        return;
    }
    nodes.push_back(Node::object(key));
}

std::vector<Node> parse(const std::vector<uint8_t>& bytes) {
    if (bytes.empty()) throw Error("empty binary VDF file");
    if (bytes.size() > max_catalogue_bytes)
        throw Error("binary VDF file is larger than the supported shortcuts catalogue size");
    Reader reader{bytes};
    Node root = reader.object(0);
    if (root.key != "shortcuts") throw Error("not a Steam shortcuts catalogue: root key is \"" + root.key + "\"");
    // The "shortcuts" object ends with its own 0x08 end marker and Valve writes
    // one more 0x08 that ends the whole document, so a real shortcuts.vdf is
    // "... entries 0x08 0x08". Accept that canonical terminator, and the
    // redundant terminators other shortcut managers leave behind, but never any
    // other trailing byte.
    while (!reader.ended()) {
        if (reader.take() != static_cast<uint8_t>(Type::End))
            throw Error("trailing bytes after the shortcuts catalogue");
    }
    return root.children;
}

std::vector<uint8_t> serialize(const std::vector<Node>& entries) {
    std::vector<uint8_t> out;
    out.reserve(64 + entries.size() * 64);
    write_object(out, entries, "shortcuts");
    // Valve ends the document with one more end marker after the "shortcuts"
    // object. Steam-written catalogues contain it, so every file WorldOverhaul
    // writes carries it too.
    out.push_back(static_cast<uint8_t>(Type::End));
    return out;
}

uint32_t crc32(const std::string& text) {
    uint32_t value = 0xFFFFFFFFu;
    for (unsigned char byte : text) value = crc_table(static_cast<int>((value ^ byte) & 0xFF)) ^ (value >> 8);
    return value ^ 0xFFFFFFFFu;
}

}  // namespace steam_vdf
