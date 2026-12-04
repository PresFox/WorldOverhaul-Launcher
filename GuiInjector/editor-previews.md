# Editor previews and local inspection

Content editors use the native C3D viewport for models, material samples, lamp
effects and mature seasonal trees. Changes are staged into private owned files;
catalogues and source assets are not rewritten for a preview. A newer draft
supersedes queued older drafts. Failed native replacements retain the last valid
scene and show an error. Editing an asset retains camera and environment;
choosing another asset frames it again.

Definition and rail-class pages inspect selected meshes and material samples
individually. They do not assemble a complete railway, bridge or utility line.
Individual samples align their mesh base with the ground, so bridge pillars and
underground parts remain fully visible. This never changes authored placement.
The road editor retains its complete road preview. Authored preview exports are
separate from the live viewport and retain their calibrated top-view contract.

NMF material group indices address the NMF material-name table. Native material
selection uses an exact name match in the MTL, falling back to its first record.
A single MTL record therefore legitimately serves several NMF material groups.

Run `worldOverhaul.exe --launcher-only` to open the normal launcher and editors
without startup Workshop preparation, updater refresh or automatic game launch.
This does not change saved preferences. Resync still performs normal preparation
when explicitly selected. `--game-root <installation>` remains available; without
it the installation is discovered relative to the executable.

Third-party descriptor renderers are available for isolated use, but pages remain
disconnected from component registrations. The Loader's registration grammar is
unchanged; do not add unsupported `config=` keys.
