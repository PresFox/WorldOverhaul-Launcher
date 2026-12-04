# English catalogue preparation

`Strings.resx` is the neutral English catalogue. Its .NET resource base name is
`WorldOverhaul.Injector.Localization.Strings`. The SDK embeds it automatically.
No current UI text has been replaced with resource lookups, and no language
selector or culture switch is introduced by this preparation.

The 2026-11-16 source snapshot contains 5,064 resource keys. Keys are unique
case-insensitively; UTF-8 XML is parsed before each atomic catalogue write.
Each value has source references and, where applicable, numbered placeholder
expressions. `key-index.json` preserves previously assigned managed keys across
regeneration. Keep a key when editing its English wording; do not use English
sentences themselves as runtime keys.

## Coverage and boundaries

- Roslyn parsed all 175 non-test managed C# files in GuiInjector, including the
  new launcher-mode files. XAML and distribution INIs bring the scan to 180 files.
  The complete 12,345-expression audit lives in build output, not source.
- Literal controls, dialogs, notifications, tooltips, options and potentially
  displayed exceptions are included. Concatenations and interpolations become
  complete numbered-placeholder templates; conditional words inside an
  interpolation are retained too. Some grammar-sensitive messages will need
  complete conditional/plural variants when resource binding is implemented.
- The catalogue also includes 99 known captions currently produced by
  `DefinitionDraft.Label/Humanize`, 21 distribution navigation labels, and a
  reviewed supplemental snapshot of 1,004 native validation messages,
  413 NativeViewer messages and 58 shared preview-control strings.
- Internal tokens, IDs, asset paths, style names, grid sizes, protocol/control
  bytes and identified log-only text are classified out. The audit records the
  exclusion reason. 1,327 conservative prose occurrences are included with a
  review note: syntax extraction does not prove whether every diagnostic can
  actually reach a displayed control. Do not bind every candidate blindly.
- Installed component `.menu` labels, asset/catalogue names, Workshop titles,
  news, user-entered content names and OS/native errors remain external data.
  They are not replaced by translations of arbitrary content. A later language
  design must explicitly define how authored component/catalogue labels obtain
  translation keys. Standalone BuildingEditor remains outside launcher navigation;
  the supplement covers its shared launcher preview controls, not that whole app.

No definition tokens, serialization formats, internal IDs, filenames or saved
content are translated or changed. A future language choice must keep on-disk
numeric serialization invariant while formatting displayed numbers separately.

## Regeneration

From the SovietRepublic_Dev workspace root, with PowerShell and Python:

```powershell
$audit = 'WorldOverhaul_build/localization-preparation-20261116/catalogue-audit'
& WorldOverhaul/src_launcher/GuiInjector/tools/localization/extract.ps1 -Output "$audit/strings.raw.json"
python WorldOverhaul/src_launcher/GuiInjector/tools/localization/catalogue.py "$audit/strings.raw.json" --supplement WorldOverhaul/src_launcher/GuiInjector/tools/localization/native-strings.json --audit-output $audit
```

The extractor uses the installed .NET SDK's Roslyn parser without compiling or
launching the application. `native-strings.json` is a reviewed source-linked
snapshot, not an automatically updated translation feed; refresh/review it when
native UI or validation messages change. Optional `overrides.json` beside the
generator can pin classification/key/value by `source path + newline + source
expression`. English values and translator comments must remain valid Unicode.

Current UI fonts are Segoe UI, Georgia and Consolas with Avalonia fallback. The
parent task's resource/font/layout verifier records actual Cyrillic glyph and
UTF-8 round-trip evidence on this Windows host. This does not establish complete
RTL/CJK layout or arbitrary-host font coverage. Native asset filename/short-path
limits are separate from UI alphabet support and remain unchanged.
