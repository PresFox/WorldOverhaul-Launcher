// The skeleton check (rig_check.h): bone and track names from the files'
// own headers.

#include "rig_check.h"

#include <algorithm>
#include <array>
#include <fstream>
#include <unordered_set>

namespace world_overhaul::core::citizens::rig {
namespace {

constexpr std::uint32_t MaxNames = 4096;      // far above any citizen rig (276/277)
constexpr std::uint32_t MaxFrames = 1u << 20;
constexpr std::streamoff NameBytes = 0x40;
constexpr std::streamoff TransformRecordBytes = 0x124;
constexpr std::uint32_t TransformRecord = 1;

bool ReadAt(std::ifstream& stream, const std::streamoff offset, void* out, const std::size_t bytes) {
    stream.seekg(offset);
    stream.read(static_cast<char*>(out), static_cast<std::streamsize>(bytes));
    return stream.good();
}

bool ReadU32(std::ifstream& stream, const std::streamoff offset, std::uint32_t& value) {
    std::array<unsigned char, 4> bytes{};
    if (!ReadAt(stream, offset, bytes.data(), bytes.size())) return false;
    value = static_cast<std::uint32_t>(bytes[0]) | (static_cast<std::uint32_t>(bytes[1]) << 8) |
            (static_cast<std::uint32_t>(bytes[2]) << 16) | (static_cast<std::uint32_t>(bytes[3]) << 24);
    return true;
}

// The file's signature: "B3DMH\0" for a mesh, "B3DAM\0" for a clip.
bool HasSignature(std::ifstream& stream, const char (&signature)[7]) {
    std::array<char, 6> raw{};
    return ReadAt(stream, 0, raw.data(), raw.size()) && std::equal(raw.begin(), raw.end(), signature);
}

bool ReadName(std::ifstream& stream, const std::streamoff offset, std::string& name) {
    std::array<char, NameBytes> raw{};
    if (!ReadAt(stream, offset, raw.data(), raw.size())) return false;
    const auto end = std::find(raw.begin(), raw.end(), '\0');
    name.assign(raw.begin(), end);
    return true;
}

}  // namespace

bool ReadMeshBones(const std::filesystem::path& file, std::vector<std::string>& bones) noexcept {
    try {
        bones.clear();
        std::ifstream stream(file, std::ios::binary);
        std::uint32_t submaterials{};
        std::uint32_t records{};
        if (!stream || !HasSignature(stream, "B3DMH\0") || !ReadU32(stream, 0x08, submaterials) ||
            !ReadU32(stream, 0x0C, records))
            return false;
        if (submaterials > MaxNames || records > MaxNames) return false;
        std::streamoff offset = 0x14 + static_cast<std::streamoff>(submaterials) * 0x40;
        for (std::uint32_t index = 0; index < records; ++index) {
            std::uint32_t type{};
            std::uint32_t size{};
            if (!ReadU32(stream, offset, type) || !ReadU32(stream, offset + 4, size)) return false;
            if (type != TransformRecord) break;  // the transforms come first
            std::string name;
            if (!ReadName(stream, offset + 8, name)) return false;
            bones.push_back(std::move(name));
            offset += TransformRecordBytes;
        }
        return !bones.empty();
    } catch (...) {
        bones.clear();
        return false;
    }
}

bool ReadClipTracks(const std::filesystem::path& file, std::vector<std::string>& tracks,
    std::uint32_t& frames) noexcept {
    try {
        tracks.clear();
        frames = 0;
        std::ifstream stream(file, std::ios::binary);
        std::uint32_t count{};
        if (!stream || !HasSignature(stream, "B3DAM\0") || !ReadU32(stream, 0x0C, count) ||
            !ReadU32(stream, 0x18, frames))
            return false;
        if (count == 0 || count > MaxNames || frames > MaxFrames) return false;
        const std::streamoff stride = NameBytes + static_cast<std::streamoff>(frames) * 0x40;
        for (std::uint32_t index = 0; index < count; ++index) {
            std::string name;
            if (!ReadName(stream, 0x20 + static_cast<std::streamoff>(index) * stride, name)) return false;
            tracks.push_back(std::move(name));
        }
        // The last track's matrices end the file.
        stream.seekg(0, std::ios::end);
        return stream.good() && stream.tellg() >= 0x20 + static_cast<std::streamoff>(count) * stride;
    } catch (...) {
        tracks.clear();
        return false;
    }
}

bool Fits(const std::vector<std::string>& bones, const std::vector<std::string>& tracks) noexcept {
    try {
        if (bones.empty() || bones.size() > tracks.size()) return false;
        const std::unordered_set<std::string> names(tracks.begin(), tracks.end());
        for (const std::string& bone : bones)
            if (!names.contains(bone)) return false;
        return true;
    } catch (...) {
        return false;
    }
}

}  // namespace world_overhaul::core::citizens::rig
