#pragma once

#include <windows.h>

namespace native_viewer {

// High-contrast camera cursors, with alpha transparency over the scene.
class OrbitCursor final {
public:
    enum class Style { Orbit, Eye };
    explicit OrbitCursor(Style style = Style::Orbit) noexcept;
    ~OrbitCursor() noexcept;

    OrbitCursor(const OrbitCursor&) = delete;
    OrbitCursor& operator=(const OrbitCursor&) = delete;

    [[nodiscard]] HCURSOR get() const noexcept { return cursor_; }

private:
    HCURSOR cursor_{};
};

} // namespace native_viewer
