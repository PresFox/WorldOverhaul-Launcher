#pragma once
// RB (RB_CONTRACT.md §0, §8): the one reading helper of the rail files for builder constants. A rail module loads
// the keys it needs into a POD struct once per generation / proposal and passes the struct on; no value has a default
// in code. Every key is read (so every missing one is reported once by the constants reporter) and `Ok()` is false when
// any failed. Pure C++20 (builder_constants.h is pure); any thread.
#include "builder/core/builder_constants.h"

#include <cmath>
#include <cstdint>

namespace wo_infrastructure::builder::builder_core::family::rail::constant_reader {

class Reader final {
public:
    explicit Reader(const char* site) noexcept : site_(site) {}

    // Any finite value.
    void Float(constants::Key key, float& out) noexcept {
        if (const auto value = constants::RequireFloat(key, site_)) out = *value;
        else ok_ = false;
    }
    // Finite and > 0.
    void PositiveFloat(constants::Key key, float& out) noexcept {
        const auto value = constants::RequireFloat(key, site_);
        if (!value) {
            ok_ = false;
            return;
        }
        if (!(*value > 0.0f)) {
            constants::Report(key, "out_of_range", site_);
            ok_ = false;
            return;
        }
        out = *value;
    }
    // Finite and >= 0.
    void NonNegativeFloat(constants::Key key, float& out) noexcept {
        const auto value = constants::RequireFloat(key, site_);
        if (!value) {
            ok_ = false;
            return;
        }
        if (!(*value >= 0.0f)) {
            constants::Report(key, "out_of_range", site_);
            ok_ = false;
            return;
        }
        out = *value;
    }
    // An integer in [low, high].
    void Int(constants::Key key, std::int32_t& out, std::int32_t low, std::int32_t high) noexcept {
        const auto value = constants::RequireInt(key, site_);
        if (!value) {
            ok_ = false;
            return;
        }
        if (*value < low || *value > high) {
            constants::Report(key, "out_of_range", site_);
            ok_ = false;
            return;
        }
        out = *value;
    }
    void Switch(constants::Key key, bool& out) noexcept {
        if (const auto value = constants::RequireSwitch(key, site_)) out = *value;
        else ok_ = false;
    }
    [[nodiscard]] bool Ok() const noexcept { return ok_; }

private:
    const char* site_;
    bool ok_{true};
};

}  // namespace wo_infrastructure::builder::builder_core::family::rail::constant_reader
