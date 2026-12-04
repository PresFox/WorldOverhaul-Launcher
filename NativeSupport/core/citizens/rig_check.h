#pragma once

#include <cstdint>
#include <filesystem>
#include <string>
#include <vector>

// The skeleton check for citizen clips (docs/PROPOSAL_CORE_CITIZEN_LOOKS.md
// 2.1, "the school-bag rule"). The engine checks none of it: a clip loaded on a
// mesh, or borrowed by one with AnimationShare, builds a bone map that is sized
// by the clip's track count and indexed by the mesh's node index, so a mesh
// node past the tracks writes past the map (research "More clip slots per
// model"; C3D note 9.3). A child body (277 nodes, the school bag `Batoh`)
// therefore cannot take a 276-track adult clip; an adult body can take a child
// clip.
//
// Pure reads of the files' own headers, with every offset bounds-checked; no
// engine. Layouts (C3D 65fcb684...):
//   .nmf  "B3DMH\0" "10", u32 submaterials +0x08, u32 records +0x0C, records from
//         0x14 + submaterials * 0x40; a skinned citizen mesh's transform
//         records (type 1) come first, 0x124 bytes each, name at +8 (0x40).
//   .naf  "B3DAM\0" "10", u32 tracks +0x0C, u32 frames +0x18, tracks from +0x20, each a 0x40
//         name and frames * 0x40 matrices (C3D AnimationLoadFromMemory).
namespace world_overhaul::core::citizens::rig {

// A mesh's transform-node names in node order. False when the file cannot be
// read or does not have the layout above.
[[nodiscard]] bool ReadMeshBones(const std::filesystem::path& file, std::vector<std::string>& bones) noexcept;

// A clip's track names and frame count. False when the file cannot be read or
// does not have the layout above.
[[nodiscard]] bool ReadClipTracks(const std::filesystem::path& file, std::vector<std::string>& tracks,
    std::uint32_t& frames) noexcept;

// True when a mesh with these bones can play (or borrow) a clip with these
// tracks: no more bones than tracks, and every bone named among the tracks.
[[nodiscard]] bool Fits(const std::vector<std::string>& bones, const std::vector<std::string>& tracks) noexcept;

}  // namespace world_overhaul::core::citizens::rig
