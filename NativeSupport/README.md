# Launcher-owned native support

This directory contains ordinary owned source copies for the launcher's offline
catalogue readers, save validators, road/junction geometry and tree/citizen
appearance selection. It is compiled from this checkout. It does not require a
Core SDK, Loader headers, another WorldOverhaul checkout or an installed game.

The copies were taken from the working source revision recorded in the provenance
manifests. Original SHA-256 values identify the exact imported bytes, including
uncommitted upstream edits. `LICENSE` preserves the accompanying copyright and
licence. Later launcher adaptations are reviewed in this repository; the import
hashes remain a record of origin, not a claim that modified files are unchanged.

`core/assets/enhanced_visuals_table.{h,cpp}` comes from Core revision
`7ca7edbfff70f5a1a679c892e50bc5ffd2509a51` (SHA-256
`fa5ac1aa2662b08968b310b0c726b874b5462ef93ecaa17b226cf1ee974dffaf`
and `9c0ad1b7621758eddc08a0d3382871f872bf654d346c4620c789cd6a649505fb`,
respectively). NativeViewer uses its media name and winter variant selection.

`infrastructure/builder/roads/bridge_piece_fit.h` and
`infrastructure/builder/roads/bridge_side_placement.h` come from Infrastructure
revision `f36a26c62726b7df29d1541ef77b89244a11dd2a` (SHA-256
`7554df01e97b3fbf649429cd397e87251b2b44993d132901e6c60894e4e43d94`
and `6a2fca2975f456101dd1f4564c698ddd06ad808c8df8eb2a8b612b267094df03`,
respectively). NativeViewer uses them to fit deck pieces and place side pieces
in the bridge catalogue preview.

`content.cmake` defines the shared `launcher_content` and `launcher_construction`
libraries. The viewer and definition validator use `registry/offline_content.h`;
private parser drafts remain in their separately compiled implementation. Native
geometry lives under `infrastructure`; appearance readers live under `core`.
Historical namespaces are retained to keep the import behavior easy to compare.
Their names do not imply a DLL or ABI connection to the game components.

The offline asset handle is a local descriptor identity. It is not a public Core
handle and must never be passed to a runtime Core API. Live host initialization,
Loader registration and rendering-upload declarations are excluded from the
geometry headers used here. The existing NativeViewer adapter owns calls into
the game's C3D DLL at runtime.

There is no build-time source synchronization. To adopt a future catalogue format
or geometry change, review the upstream delta, update the owned implementation
and provenance deliberately, then compare validator reports, costs, dependencies
and preview results before shipping. A launcher validation result describes this
version of its parser; it is not evidence that an independently changed installed
game component accepts the same data.

The 2026-11-08 launcher adaptation adds optional rail-profile `$NAME` display
labels without changing class identity or operational settings. The native
`rail_profile_names_test` covers shared labels, Unicode, legacy unnamed classes,
malformed names and preservation of other profile fields. Import hashes continue
to identify the original source bytes before this adaptation.

The 2026-11-16 road-bridge `$SURFACE_VERTICAL_OFFSET` is a finite signed value
in metres, defaulting to zero. NativeViewer lifts the published lane course by
that amount above the planned deck; lanes, markings and their attachments share
the lifted course. Structural records and `$DECK_VERTICAL_OFFSET` pillar support
depth are unchanged. The earlier fixed 0.10 m structure drop is removed.
This launcher adaptation does not establish game-side support for the token.

On 17 December 2026 the launcher adapted the offline junction reader to
the installed junction catalogue. The three existing marking roles accept a
relative `material` (.mtl) or legacy `texture` (.dds). The material takes
precedence and uses the existing surface and texture dependency checks.
The native road and crossing tests cover both formats. This change is local
to the launcher and does not update Infrastructure.

Game assets, the game DLL, `/vfx` and `/config` are runtime or explicitly supplied
test inputs. They are not native source dependencies. Third-party CMake packages
use pinned commits and NuGet packages retain their lockfiles.
