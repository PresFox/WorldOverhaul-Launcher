#pragma once

#include <array>
#include <cstddef>
#include <cstdint>
#include <cwctype>
#include <filesystem>
#include <fstream>
#include <span>

namespace wo_infrastructure::registry {
struct DdsDimensions {
    std::uint32_t width{}, height{};
    static constexpr std::size_t headerSize = 128;
};

inline DdsDimensions ReadDdsDimensions(std::span<const std::byte> header)
{
    if (header.size() < DdsDimensions::headerSize)
        return {};
    const auto word = [&](std::size_t at) {
        std::uint32_t value{};
        for (std::size_t i = 0; i < 4; ++i)
            value |= std::to_integer<std::uint32_t>(header[at + i]) << (8 * i);
        return value;
    };
    if (word(0) != 0x20534444 || word(4) != 124)
        return {};
    return {word(16), word(12)};
}

inline DdsDimensions ReadDdsDimensions(const std::filesystem::path& path)
{
    auto extension = path.extension().wstring();
    for (auto& c : extension)
        c = static_cast<wchar_t>(std::towlower(c));
    if (extension != L".dds")
        return {};
    std::array<std::byte, DdsDimensions::headerSize> header;
    std::ifstream input(path, std::ios::binary);
    if (!input.read(reinterpret_cast<char*>(header.data()), header.size()))
        return {};
    return ReadDdsDimensions(header);
}

inline float SurfaceLongitudinalRepeatMeters(float widthMeters, DdsDimensions diffuse)
{
    if (!diffuse.width || !diffuse.height)
        return 1.0f;
    return widthMeters * static_cast<float>(diffuse.height) / static_cast<float>(diffuse.width);
}
}
