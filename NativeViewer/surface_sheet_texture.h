#pragma once

#include <cstdint>
#include <vector>

struct ID3D11Resource;

namespace native_viewer {
// Unlit RGB from the first texture image, top-down BGRA with opaque alpha.
// The caller chooses aspect-fitted dimensions for the contact-sheet tile.
std::vector<std::uint32_t> read_sheet_texture(ID3D11Resource* texture, unsigned width, unsigned height);
}
