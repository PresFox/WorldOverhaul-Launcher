# Pylons & wires editor

Create content > Pylons & wires reads `vfx/infrastructure/content/electricity/electricity.json`.
All, Overhead and Underground filter the catalogue. Each card opens its inline editor.

The viewer uses catalogue material definitions. Overhead attachments are selectable numbered points; Add attachment starts a point at the model centre, then X, Height/Y and Z set its position. Remove deletes the selected point. The list also supports reordering; explicit endpoint permutations are remapped to retain their connection identity. Wire reference is separately editable when present. Underground models offer cable/portal selection and existing appearance variants for preview.

Model and base material replacement copies validated assets into unique entry-local directories only when saved. Material texture references are local DDS files. Name, attachment points and generated card previews remain drafts until Save. Save confirms catalogue-wide effects, preserves construction and unrelated JSON properties and rejects external catalogue changes. Definitions referring to this catalogue ID see the changes; legacy independently copied assets are not rewritten.

The current catalogue supplies no card previews; Generate preview captures the viewer and saves one with the entry. The viewer requires a functioning GPU context for capture.

Offline checks:

```powershell
dotnet WorldOverhaul.Injector.dll --electricity-content-test --runtime-root <WorldOverhaul-directory>
dotnet WorldOverhaul.Injector.dll --electricity-content-ui-test --runtime-root <WorldOverhaul-directory>
```

Library tests save only a temporary catalogue fixture. UI tests load real assets read-only and exercise attachment controls under Avalonia Headless; they do not prove GPU rendering or native game behaviour.
