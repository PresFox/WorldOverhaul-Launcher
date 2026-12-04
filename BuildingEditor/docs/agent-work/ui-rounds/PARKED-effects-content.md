# PARKED: Effects mode content (palette, Sounds card, picker ranking)

Cut from UI-R9 on 2026-09-23 when the user said "don't go too fast and populate the menus
already, just make them". Not dispatched. Re-cut into a brief when the user asks for Effects
mode content. Facts gathered for it:

- Schema tokens in the `visualization` category with a spatial spec (candidates for an Effects
  palette): `$PARTICLE` (point; `effect` arg over the `particle` enum, 15 names such as
  factory_medium_black, residential_heating, fountain1), `$PARTICLE_REACTOR`,
  `$PARTICLE_SNOWREMOVE`, `$MOVEABLE_DOOR[_PASS][_WORKSHOP]`, `$TURNPIKE[_WORKSHOP]`,
  `$RESOURCE_FILLING_POINT`, `$RESOURCE_INCREASE_POINT`, `$RESOURCE_*_CONVEYOR_POINT`,
  `$RESOURCE_VISUALIZATION[_WASTE_AUTO_STORAGE]`, `$WORKER_RENDERING_AREA`,
  `$WORKER_RENDERING_LINE[_NEW]`, `$TEXT_CAPTION`. Non-spatial ones: `$AMBIENT_SFX <sfx>`
  (repeatable; 169 native files), `$WORKING_SFX <sfx>` (76 files), `$WORKING_SFX_DISTANCE
  <float>` (unused natively), `$ANIMATION_MESH`, `$ANIMATION_SPEED_FPS`, `$WORKER_RENDERING_*_ANIM_TYPE`.
  The `sfx` enum has 137 names (amb_airport, amb_beach, buildingworking_gravelengine, …).
- `BuildingSchema.Enums["sfx"]` / `["particle"]`, `Suggestions(field)` picks a field's enum by
  type then by name; `PopulateMarkerPalette` in `EditorWindow.Palettes.cs` is the pattern for a
  palette filled from the schema; `AddableTokens()` in `EditorWindow.Outline.cs` ranks the Add
  picker (Required-absent, Typical-absent, rest, alphabetical).

The items as they were specified (for reuse). NOTE 2026-09-24: UI-R17 removed the palette
strip (`PaletteRow`, `PopulateMarkerPalette`, `ShowPaletteRow`) at the user's request, so the
first item has no host any more; when Effects content is asked for, the placement entry point
has to be designed with the user first (the tokens still arm through `ToolState.ArmMarker`):

- Effects palette: `PaletteRow` gains a fourth WrapPanel `PaletteEffects` filled like
  `PopulateMarkerPalette` with the spatial `visualization` tokens, ordered by style particle,
  door, pile, conveyor, workers, caption and then by label; each button arms
  `_toolState.ArmMarker(token)` and joins the armed highlight. `ShowPaletteRow`: Effects ->
  `PaletteEffects`. `PaletteMarkers` no longer lists the visualization tokens. A placed
  `$PARTICLE` keeps the schema default and its `effect` field is edited in the Inspector.
- Sounds card: `SoundsCard` (`EditorControls.Card` "Sounds") in `ModeCardHost`, visible only in
  Effects mode: ComboBoxes `AmbientSfx` and `WorkingSfx` ("(none)" + the sorted `sfx` enum; item
  content as TextBlocks because underscores in a string Content become access keys), TextBox
  `WorkingSfxDistance` enabled only while a `$WORKING_SFX` exists. Choosing a name rewrites the
  first directive's argument or inserts a default directive at the visualization insertion
  index; "(none)" removes every directive of that token; the distance box writes / removes
  `$WORKING_SFX_DISTANCE`; all through `session.Apply` with labels; refresh on `session.Changed`;
  "+n more in the Outline" for extra `$AMBIENT_SFX` lines; read-only sessions disable the controls.
- Add picker ranking: inside each tier of `AddableTokens()`, the current mode's category first
  (Connections -> connections, Assembly -> stations, Construction -> construction, Effects ->
  visualization).
- Tests: `ui.effects` (palette contents and order, arming, the Sounds card round trips with undo,
  the picker order), names added to `NamedControls`, `TotalChecks + 1`.
