#pragma once
#include <string_view>
// Offline metadata snapshot from owner handoff 2026-11-12, commit 4e501397.
namespace launcher_construction_snapshot {
inline constexpr std::string_view Skills =
    "$SKILL CONSTRUCTION_RAIL_NG\n"
    "$LEGACY_NAME\n"
    "$NAME SKILL_CONSTRUCTION_RAIL_NG\n"
    "$COPY_SKILL CONSTRUCTION_RAIL_TRACK_LAYER\n"
    "$SKILL_ADD\n";

inline constexpr std::string_view Phases =
    "$PHASE NARROW_TRACK_LAYING\n"
    "$LEGACY_NAME\n"
    "$NAME_STR \"Narrow gauge track laying\"\n"
    "$NAME SOVIET_CONSTRUCTION_NGRAIL_LAYING\n"
    "$PHASE_LIKE RAILWAY_LAYING\n"
    "$SKILL CONSTRUCTION_RAIL_NG 1.0\n"
    "$ADD_PHASE\n"
    "\n"
    "$PHASE MAGLEV_PILLAR_PLACING\n"
    "$LEGACY_NAME\n"
    "$NAME_STR \"Maglev pillar placing\"\n"
    "$NAME SOVIET_CONSTRUCTION_MAGLEV_PILLAR\n"
    "$SKILL CONSTRUCTION_RAIL_CRANE 1.0\n"
    "$ADD_PHASE\n";

}
