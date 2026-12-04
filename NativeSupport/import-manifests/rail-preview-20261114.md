# Rail preview source provenance — 2026-11-14

The rail preview reuses production Infrastructure CPU geometry through launcher-owned copies. It does not compile or link files from `src_experimental`, and does not require a live native rail manager, piece store, game network or Core/Loader runtime API. Installed catalogues, configuration, game assets and the C3D DLL remain runtime inputs.

Each relative path below maps from `WorldOverhaul/src_experimental/main/infrastructure/<path>` to `WorldOverhaul/src_launcher/NativeSupport/infrastructure/<path>`:

| Relative path | Purpose |
| --- | --- |
| `builder/families/rail/rail_geometry.h` | Rail profiles, ballast, sleepers, tube and wire geometry contracts |
| `builder/families/rail/rail_geometry.cpp` | Production pure geometry implementation |
| `builder/families/rail/rail_constants.h` | Builder-constant reader used by the rail algorithms |
| `builder/families/rail/rail_metro_walls.h` | Metro wall and raised-strip contracts |
| `builder/families/rail/rail_metro_walls_core.cpp` | Pure metro wall and strip generation |
| `builder/core/registry_authority.h` | Shared form and value contracts; no live registry implementation imported |
| `builder/roads/structure_plan.h` | Bridge span and support planning contracts |
| `builder/roads/structure_plan.cpp` | Pure production bridge planner |
| `builder/roads/structure_records.h` | Structure model-instance record contracts |
| `builder/roads/structure_records.cpp` | Production deck/end-piece/pillar transforms |
| `builder/families/rail/rail_structure.h` | Rail structure, mast and portal rules |
| `builder/families/rail/rail_structure.cpp` | Pure rail mast planning and portal decisions |
| `builder/families/rail/rail_rules.h` | Rail power and placement value contracts |

The seven structure files (`structure_plan`, `structure_records`, `rail_structure`, and `rail_rules.h`) were copied unchanged. The root implementation owns the remaining imports and any launcher-specific boundary adaptations.

The NativeViewer adapters (`rail_preview`, `rail_preview_assets`, and `rail_structure_preview`) supply catalogue descriptors, a straight preview course and scene-owned materials/models to these algorithms. Bridge records are produced by `PlanStructure` and `structure_records::Build` with rail manager semantics; portal admission uses `DecidePortals`. The preview has level terrain and no live obstacle graph or building attachments. Structure records remain at the original course height; `$TRACK_VERTICAL_OFFSET` belongs to the track layers.

This note records source provenance and integration intent only. No hashes, tests, validation checks, game execution or runtime parity verification were performed under the quick-fix workflow. Build and delivery outcomes are recorded by the integrating task.
