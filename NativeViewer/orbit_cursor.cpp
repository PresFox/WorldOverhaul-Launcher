#include "orbit_cursor.h"

#include <algorithm>
#include <array>
#include <cstddef>
#include <cmath>
#include <cstdint>

namespace native_viewer {
namespace {
constexpr int kSize = 32;

using Canvas = std::array<std::uint32_t, kSize * kSize>;

void pixel(Canvas& canvas, int x, int y, std::uint32_t color) noexcept {
    if (x >= 0 && x < kSize && y >= 0 && y < kSize)
        canvas[static_cast<std::size_t>(y * kSize + x)] = color;
}

void line(Canvas& canvas, int x0, int y0, int x1, int y1, std::uint32_t color) noexcept {
    const int dx = std::abs(x1 - x0), sx = x0 < x1 ? 1 : -1;
    const int dy = -std::abs(y1 - y0), sy = y0 < y1 ? 1 : -1;
    int error = dx + dy;
    for (;;) {
        pixel(canvas, x0, y0, color);
        if (x0 == x1 && y0 == y1) break;
        const int twice = 2 * error;
        if (twice >= dy) { error += dy; x0 += sx; }
        if (twice <= dx) { error += dx; y0 += sy; }
    }
}

void circle(Canvas& canvas, int cx, int cy, int radius, std::uint32_t color) noexcept {
    int x = radius, y = 0, error = 1 - radius;
    while (x >= y) {
        pixel(canvas, cx + x, cy + y, color); pixel(canvas, cx + y, cy + x, color);
        pixel(canvas, cx - y, cy + x, color); pixel(canvas, cx - x, cy + y, color);
        pixel(canvas, cx - x, cy - y, color); pixel(canvas, cx - y, cy - x, color);
        pixel(canvas, cx + y, cy - x, color); pixel(canvas, cx + x, cy - y, color);
        ++y;
        if (error < 0) error += 2 * y + 1;
        else { --x; error += 2 * (y - x) + 1; }
    }
}

Canvas make_glyph() noexcept {
    constexpr std::uint32_t transparent = 0x00000000;
    constexpr std::uint32_t black = 0xff111111;
    constexpr std::uint32_t white = 0xfff5f5f5;
    Canvas canvas{};
    canvas.fill(transparent);

    // A broken orbit ring leaves room for a directional arrowhead at one end.
    constexpr float pi = 3.14159265358979323846f;
    for (int degree = 28; degree <= 324; ++degree) {
        if (degree >= 309 && degree <= 350) continue;
        const float angle = static_cast<float>(degree) * pi / 180.0f;
        const int x = static_cast<int>(std::lround(16.0f + 11.0f * std::cos(angle)));
        const int y = static_cast<int>(std::lround(16.0f + 10.0f * std::sin(angle)));
        for (int oy = -1; oy <= 1; ++oy)
            for (int ox = -1; ox <= 1; ++ox)
                if (ox * ox + oy * oy <= 2) pixel(canvas, x + ox, y + oy, black);
    }
    // Apply the light centerline last so later outline pixels cannot cover it.
    for (int degree = 28; degree <= 324; ++degree) {
        if (degree >= 309 && degree <= 350) continue;
        const float angle = static_cast<float>(degree) * pi / 180.0f;
        const int x = static_cast<int>(std::lround(16.0f + 11.0f * std::cos(angle)));
        const int y = static_cast<int>(std::lround(16.0f + 10.0f * std::sin(angle)));
        pixel(canvas, x, y, white);
    }

    // Arrowhead at the upper-right arc, pointing clockwise.
    line(canvas, 23, 4, 28, 9, black);
    line(canvas, 28, 9, 22, 9, black);
    line(canvas, 22, 9, 23, 4, black);
    pixel(canvas, 24, 6, white); pixel(canvas, 25, 7, white);
    pixel(canvas, 24, 8, white); pixel(canvas, 26, 8, white);

    // The center target makes the cursor read as an orbit control, not a move cursor.
    circle(canvas, 15, 17, 4, black);
    circle(canvas, 15, 17, 2, white);
    pixel(canvas, 15, 17, black);
    return canvas;
}

Canvas make_eye_glyph() noexcept {
    constexpr std::uint32_t black = 0xff111111, white = 0xfff5f5f5;
    Canvas canvas{};
    // An almond outline with a contrasting iris stays legible by day and night.
    constexpr float pi = 3.14159265358979323846f;
    for (int outline = 1; outline >= 0; --outline) {
        for (int x = 3; x <= 28; ++x) {
            const int height = static_cast<int>(std::lround(8.f * std::sin((x - 3) * pi / 25.f)));
            for (int y : {16 - height, 16 + height})
                for (int oy = -outline; oy <= outline; ++oy)
                    for (int ox = -outline; ox <= outline; ++ox)
                        pixel(canvas, x + ox, y + oy, outline ? black : white);
        }
    }
    for (int y = -5; y <= 5; ++y)
        for (int x = -5; x <= 5; ++x)
            if (x*x + y*y <= 25) pixel(canvas, 15 + x, 16 + y, black);
    circle(canvas, 15, 16, 3, white);
    pixel(canvas, 14, 15, white);
    return canvas;
}

} // namespace

OrbitCursor::OrbitCursor(Style style) noexcept {
    BITMAPINFO info{};
    info.bmiHeader.biSize = sizeof(BITMAPINFOHEADER);
    info.bmiHeader.biWidth = kSize;
    info.bmiHeader.biHeight = -kSize;
    info.bmiHeader.biPlanes = 1;
    info.bmiHeader.biBitCount = 32;
    info.bmiHeader.biCompression = BI_RGB;

    void* bits{};
    HBITMAP color = CreateDIBSection(nullptr, &info, DIB_RGB_COLORS, &bits, nullptr, 0);
    if (!color || !bits) {
        if (color) DeleteObject(color);
        return;
    }
    const auto glyph = style == Style::Eye ? make_eye_glyph() : make_glyph();
    std::copy(glyph.begin(), glyph.end(), static_cast<std::uint32_t*>(bits));

    // The 32-bit DIB alpha channel defines transparent pixels. The all-transparent
    // monochrome mask is only the legacy mask required by ICONINFO.
    std::array<std::uint8_t, kSize * kSize / 8> mask_bits{};
    mask_bits.fill(0xff);
    HBITMAP mask = CreateBitmap(kSize, kSize, 1, 1, mask_bits.data());
    if (!mask) {
        DeleteObject(color);
        return;
    }

    ICONINFO icon{};
    icon.fIcon = FALSE;
    icon.xHotspot = 15;
    icon.yHotspot = 17;
    icon.hbmMask = mask;
    icon.hbmColor = color;
    cursor_ = CreateIconIndirect(&icon);
    DeleteObject(mask);
    DeleteObject(color);
}

OrbitCursor::~OrbitCursor() noexcept {
    if (cursor_) DestroyCursor(cursor_);
}

} // namespace native_viewer
