# P2-T1: building.ini document layer, schema, values, history, problems, atomic save

## Assignment
Executor: deepseek worker (model deepseek-v4-pro, effort high, max turns 300)
Phase: 2 (editing that building), bundle 1 of 2 (pure code, no UI)
Working directory: C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\WorldOverhaul\src\BuildingEditor
Read-only inputs (never edit anything there):
  - C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\tools\nmf_viewer  (the web tool: ini_model.js is the oracle you port)
  - C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\WorldOverhaul\src\GuiInjector
  - C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\media_soviet\workshop_wip\9000000042
  - C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\media_soviet\buildings_types  (488 shipped definitions, the fidelity oracle)
  - C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\media_soviet\buildingeditor
Baseline: phase 1 is accepted (T1, T2, T3 reports in docs\agent-work\phase-1). The window renders
  the building; nothing edits it yet. Read docs\agent-work\CHECKPOINT.md, then the code you build
  on: Editor\Sources\BuildingStore.cs, Editor\Sources\PathGuard.cs, Editor\EditorLog.cs,
  Editor\Tests\BuildingEditorTests.cs and TestSupport.cs. No Git.
Dependencies: phase 1 (done).
Report path: docs\agent-work\phase-2\P2-T1-report.md (write it, and also return it as your reply).

## Goal and non-goals
Goal: a pure, fully tested document layer for building.ini: bytes to lines and back without
losing a byte of untouched text; directives with their continuation lines exactly as the web
tool's `ini_model.js` models them (that file, 246 lines, is the oracle: port it function by
function, same behaviour, and reuse its test cases from tools\nmf_viewer\tests\ini_model.test.js
when that file exists); the token schema loaded from the two JSON files the web tool generated;
typed argument values and defaults; undo history; a problem list; atomic save with conflict
detection; the store's save rules. Non-goals (P2-T2 does them): any UI, the Outline, Inspector,
Problems and Text tabs, dialogs. Not in phase 2: spatial objects, roads, other buildings.

## Done when
- D1 both projects build, `--self-test` stays green and gains the suites below (all PASS).
- D2 `document.shipped` proves fidelity: every `media_soviet\buildings_types\*.ini` (expect 488),
  every `media_soviet\buildingeditor\userbuildings\*\building.ini` that exists, and the fixture,
  decoded, parsed with the schema, rewritten directive by directive with unchanged values and
  encoded again, is byte-identical to the original. Zero failures; the count is printed.
- D3 `schema.defaults` proves every recognised token has a default directive that parses and
  validates without issues.
- D4 No file outside the workspace changed (Fable compares a snapshot).

## Contracts

### Assets
Copy `tools\nmf_viewer\building_ini_tokens.json` and `building_ini_requirements.json` into
`Editor\assets\building_editor\` unchanged, and embed them:
    <ItemGroup><EmbeddedResource Include="assets\building_editor\*.json" LogicalName="building_editor.%(Filename)%(Extension)" /></ItemGroup>
Load with `Assembly.GetManifestResourceStream("building_editor.building_ini_tokens.json")`
(no Avalonia asset loader: the self-test runs without an Avalonia application). The generators
stay in the web tool for now; a comment in the csproj says where the files come from.

### Document\BuildingText.cs (bytes <-> lines, byte-preserving)
    public sealed record IniLine(string Text, string Ending);           // Ending is "\r\n", "\n", "\r" or "" (last line without newline)
    public sealed record BuildingText(IReadOnlyList<IniLine> Lines, Encoding Encoding, bool HasBom)
    {
        public static BuildingText Decode(byte[] bytes);               // strict UTF-8 (UTF8Encoding(false, true)) else Latin-1 (Encoding.Latin1); a leading UTF-8 BOM sets HasBom and is not a line
        public byte[] Encode();                                        // BOM if HasBom, then every line's Text + Ending in Encoding
        public string DominantEnding { get; }                          // the most frequent non-empty ending, "\r\n" when none
        public IReadOnlyList<string> Texts { get; }                    // Lines.Select(l => l.Text)
        public BuildingText WithLines(IReadOnlyList<IniLine> lines);
        public static BuildingText FromString(string text);            // for tests and the Text tab: splits on \r\n, \n, \r; UTF-8, no BOM
        public string ToPlainText();                                   // Texts joined by "\n" (what the Text tab shows)
    }
Invariant: `Decode(bytes).Encode()` equals `bytes` for every input (mixed endings included).

### Document\BuildingDocument.cs (the port of ini_model.js; immutable)
    public sealed record DirectiveBlockLine(int Line, string Text, IReadOnlyList<string> Tokens);
    public sealed record Directive(int Index, string Name, string UpperName, IReadOnlyList<string> Args, string Comment,
        int Line, int EndLine, IReadOnlyList<DirectiveBlockLine> Block, string Raw);
    public sealed class BuildingDocument
    {
        public BuildingText Text { get; }                              // the lines as they are on disk
        public IReadOnlyList<Directive> Directives { get; }            // parse(Text.Texts, schema)
        public BuildingSchema Schema { get; }
        public static BuildingDocument Parse(BuildingText text, BuildingSchema schema);
        public IReadOnlyList<Directive> Find(string name);
        public Directive? At(int line);                                // the directive whose [Line, EndLine] covers the line
        public int FileEndLine { get; }                                // fileEndLine, -1 when none
        // Edits return a new document; only the lines of the touched directive change.
        public BuildingDocument Replace(Directive directive, DirectiveEdit changes);   // replace(): head line and changed rows only; sameTokens keeps original spacing
        public BuildingDocument Remove(Directive directive);                            // remove(): keeps the file "end", collapses the blank pair
        public BuildingDocument Insert(int at, DirectiveEdit directive, bool spaced = true);  // insert()
        public BuildingDocument RewriteLine(int line, string text);                     // one raw line (the Text tab's per-line edits are not this; see P2-T2)
        // Raw line operations for phase 3 (markers, connections and assemblies rewrite exactly the
        // lines that hold their coordinates, never the whole directive). Each returns a new document
        // with one re-parse; untouched lines keep their text and ending; new lines take DominantEnding.
        public BuildingDocument RewriteLines(IReadOnlyList<(int Line, string Text)> edits);  // every Line distinct and within range, else ArgumentOutOfRangeException
        public BuildingDocument RemoveLines(IReadOnlyCollection<int> lines);                // raw removal, no blank-line collapsing
        public BuildingDocument InsertLines(int at, IReadOnlyList<string> texts);          // raw insertion at index `at` (0..Lines.Count), no blank padding
        public int InsertionIndex(string category, EditorMode mode);                    // insertionIndex() with categoryOf/categoryOrder from the schema
        public static IReadOnlyList<string> Tokenize(string text);                      // tokenize(): quoted strings whole, else \S+
        public static bool IsDirectiveLine(string line); public static bool IsCommentLine(string line);   // /^\s*\$/ and /^\s*(#|\/\/|-{3,})/
        public static (string Name, IReadOnlyList<string> Args, string Comment) SplitDirectiveLine(string line);
        public static IReadOnlyList<string> Render(DirectiveEdit directive);            // render(): head = name + args joined by " " + ("  " + comment when present), then the block texts
    }
    public sealed record DirectiveEdit(string Name, IReadOnlyList<string>? Args = null, string? Comment = null, IReadOnlyList<string>? Block = null);
        // null = keep the directive's current value (replace); for Insert every null means empty
New lines an edit creates take `Text.DominantEnding`; kept lines keep their own ending. The
parse follows ini_model.js lines 53-69 exactly, including the file-`end` rule of line 62 with
the schema's terminator lookup (`schema.TerminatorOf(name)`), blank and comment lines inside a
directive's range skipped but kept, and `raw` = the head line as on disk.

### Document\BuildingSchema.cs (System.Text.Json, case-sensitive property names as in the files)
    public sealed record FieldSpec(string Name, string Type, string? Label, int? Fixed, bool Optional, double? Min, double? Max, string? Ext, string? FixedValue, IReadOnlyList<string>? Options);
    public sealed record BlockLineSpec(IReadOnlyList<FieldSpec> Fields);
    public sealed record BlockSpec(IReadOnlyList<BlockLineSpec> Lines, bool Repeat, string? Terminator, int? Min);
    public sealed record TokenSpec(string Token, string Label, string Category, string? Description, bool Recognized, bool Repeatable,
        IReadOnlyList<FieldSpec> Args, BlockSpec? Block, JsonElement? Spatial, IReadOnlyList<string> Tags, JsonElement? Usage, JsonElement? Code,
        IReadOnlyDictionary<string, double> TypePresence /* tokens.X.types.types */, IReadOnlyList<string> OnlyIn);
    public sealed record CategorySpec(string Id, string Label);          // add the other properties the JSON has
    public sealed record TypeSpec(string Token, string Label, /* whatever building_ini_tokens.json types[] carry */ ...);
    public sealed record SubtypeSpec(string Token, string Label, IReadOnlyList<string> ValidFor, ...);
    public sealed record TypeRequirements(string Type, string Label, IReadOnlyList<string> Required, IReadOnlyList<string> Typical, IReadOnlyList<string> Occasional,
        IReadOnlyDictionary<string, string> RequiredNotes, IReadOnlyDictionary<string, IReadOnlyList<string>> RequiredAlternatives, IReadOnlyDictionary<string, double> Presence);
    public enum EditorMode { Native, WorldOverhaul }
    public sealed class BuildingSchema
    {
        public static BuildingSchema Load();                            // lazy singleton from the embedded resources; throws InvalidDataException naming the resource on any problem
        public IReadOnlyList<CategorySpec> Categories; public IReadOnlyList<string> CategoryOrder;   // ids in file order
        public IReadOnlyList<TypeSpec> Types; public IReadOnlyList<SubtypeSpec> Subtypes; public IReadOnlyDictionary<string, IReadOnlyList<string>> TypeSubtypes;
        public IReadOnlyDictionary<string, IReadOnlyList<string>> Enums;  // 7 keys: phase, costkind, sfx, style, transport, resource, particle
        public IReadOnlyDictionary<string, TokenSpec> Tokens;           // keys upper-case with the $
        public IReadOnlyDictionary<string, TypeRequirements> Requirements; public IReadOnlyDictionary<string, TypeRequirements> TypeSubtypeRequirements;  // keyed "$TYPE_X|$SUBTYPE_Y"
        public TokenSpec? Token(string name);                           // case-insensitive
        public string? TerminatorOf(string name);                       // Tokens[name]?.Block?.Terminator
        public string CategoryOf(string name, EditorMode mode);         // properties_tab.js lines 78-82: $TYPE_/$SUBTYPE_ always "type", $CATEGORY_ "type" only in WorldOverhaul mode, else the recognised token's category, else "other"
        public IReadOnlyList<string>? FieldOptions(FieldSpec field);   // properties_tab.js 86-91: field.Options, else Enums[field.Type], else Enums[field.Name]
        public static bool IsTypeToken(string name); IsSubtypeToken; IsCategoryToken;   // prefixes $TYPE_, $SUBTYPE_, $CATEGORY_
    }
Read the JSON files first (they are large; inspect one token, one type, the `categories` and
`enums` shapes, `requirements.types.$TYPE_DISTRIBUTION_OFFICE`) and fill the records with what
is actually there; unknown properties are ignored, missing ones get null or empty.

### Document\DirectiveValues.cs (port of ini_model.js lines 154-240 plus properties_tab.js defaultToken)
    public sealed record ParsedValue(FieldSpec? Field, string? Raw, object? Value, bool Valid);
    public sealed record BlockRow(DirectiveBlockLine Line, IReadOnlyList<FieldSpec>? Fields, IReadOnlyList<ParsedValue> Values, IReadOnlyList<string> Extra);
    public static class DirectiveValues
    {
        public static ParsedValue ParseValue(FieldSpec field, string? raw);                        // int, float, bool01, string (unquote), enum (Options), default = word
        public static string? FormatValue(FieldSpec field, object? value);                         // null for null/empty; int rounds; float: Fixed -> F{fixed} invariant then "-0.0000" becomes "0.0000"; else FormatNumber; bool01; string quotes with " -> '
        public static string FormatNumber(double value, int decimals = 4);                          // ini_model.js 75-80: non-finite -> "0"; integer below 1e15 -> bare; else F{decimals} with trailing zeros trimmed like String(Number(fixed))
        public static string QuoteString(string value);
        public static (IReadOnlyList<ParsedValue> Values, IReadOnlyList<string> Extra) ArgValues(TokenSpec? spec, IReadOnlyList<string> args);
        public static IReadOnlyList<string> SerializeArgs(TokenSpec? spec, IReadOnlyList<object?> values, IReadOnlyList<string>? extra = null);
        public static (IReadOnlyList<BlockRow> Rows, bool Terminated) BlockValues(TokenSpec? spec, IReadOnlyList<DirectiveBlockLine> block);
        public static IReadOnlyList<string> SerializeBlock(TokenSpec? spec, IReadOnlyList<IReadOnlyList<object?>> rows);   // appends the terminator when the spec has one
        public static IReadOnlyList<string> Validate(TokenSpec? spec, Directive directive);           // the exact messages of ini_model.js validate()
        public static string DefaultToken(FieldSpec field, BuildingSchema schema, IReadOnlyList<string> nodeNames);   // properties_tab.js defaultToken: FixedValue, first option, int -> min or 0, float -> "0.0000" when Fixed else "0", string -> "\"\"" , node -> first node name or "node", file -> "", word -> the field name
        public static DirectiveEdit Default(TokenSpec spec, BuildingSchema schema, IReadOnlyList<string> nodeNames);   // args from DefaultToken; block: Block.Min or Lines.Count rows (repeat -> Min ?? 1) with default tokens; terminator appended
    }
Number formatting is invariant-culture. Coordinates are `float` fields with `Fixed = 4`.

### Document\EditHistory.cs
    public sealed class EditHistory
    {
        public EditHistory(BuildingDocument initial, int capacity = 200);
        public BuildingDocument Current { get; } public bool CanUndo; public bool CanRedo; public bool IsDirty;   // Current != the last saved snapshot
        public void Push(BuildingDocument next, string label, string? coalesceKey = null);   // same non-null key as the previous entry replaces that entry (a drag is one undo step)
        public BuildingDocument Undo(); public BuildingDocument Redo();   // throw InvalidOperationException when impossible
        public void MarkSaved();                                          // the current snapshot becomes the clean one
        public IReadOnlyList<string> Labels { get; }
    }

### Document\Problems.cs
    public enum ProblemLevel { Error, Warning, Info }
    public sealed record Problem(ProblemLevel Level, string Kind, int Line, string Message, string? Token);
    public static class Problems
    {
        public static IReadOnlyList<Problem> Analyse(BuildingDocument document, EditorMode mode);
    }
Rules (Kind in parentheses): each directive validated by `DirectiveValues.Validate` -> one Error
per issue ("schema"); an unrecognised token -> Info ("unknown"), except `$VEHICLE_ROAD`,
`$VEHICLE_GRAPH_NODE`, `$VEHICLE_GRAPH_EDGE` and `$CATEGORY_*` in WorldOverhaul mode, which are
silent; a non-repeatable recognised token appearing twice -> Error on the second ("duplicate");
not exactly one `$TYPE_*` -> Error at line 0 ("type"); no bare `end` as the last non-blank line
-> Warning ("end"); for the file's type, every `Requirements[type].Required` token absent (and
no `RequiredAlternatives` entry present) -> Warning ("required") naming the token; `Typical`
tokens absent -> Info ("typical"). Errors block Save (P2-T2 enforces).

### Sources\AtomicFile.cs
    public static class AtomicFile { public static void Save(string path, byte[] bytes, byte[]? expectedCurrentBytes); }
Mirror GuiInjector\Configuration.cs `SaveAtomic` (read it): when `expectedCurrentBytes` is not
null and the file's current bytes differ, throw IOException("... changed on disk since it was
loaded") without writing; write `<path>.tmp` in the same folder, then `File.Move(tmp, path, overwrite: true)`;
on any failure delete the tmp file; a missing file with expected null is created.

### Sources\BuildingStore.cs additions
    public enum SaveTarget { NativeReadOnly, Writable }
    public static SaveTarget TargetOf(string folder, string gameRoot);   // Writable when the folder is under <media root>\workshop_wip, <media root>\buildingeditor, or <steamapps>\workshop\content\784150 (PathGuard-style containment, case-insensitive); everything else NativeReadOnly
    public static LoadedBuilding Save(LoadedBuilding building, BuildingText text, string gameRoot);   // TargetOf must be Writable else IOException naming the folder; AtomicFile.Save(IniPath, text.Encode(), building.IniBytes); returns the building with IniBytes/IniText replaced

### Tests (add to the T1 suite; same output format; `document.*`, `schema.*`, `values`, `history`, `problems`, `atomic`)
1. text.roundtrip: byte-identical Decode/Encode for: UTF-8 + BOM + CRLF; LF, no BOM; Latin-1
   bytes (0xE9 inside a quoted name) decoded as Latin-1; mixed endings (CRLF, LF, CR in one
   file); no trailing newline; an empty file. Replacing line 1's text keeps every other line's
   ending and the BOM.
2. document.parse: the fixture parses to 20 directives in this order: $NAME_STR,
   $TYPE_DISTRIBUTION_OFFICE, $STYLE_FLAG, $WORKING_VEHICLES_NEEDED, $STORAGE_FUEL,
   $CONNECTION_ROAD (2 block rows), $CONNECTIONS_DEAD_MAKE_FROM_ROADS, $CONNECTIONS_ROAD_DEAD_SQUARE
   (2 rows), $COST_WORK, $COST_WORK_BUILDING_NODE, $COST_WORK_VEHICLE_STATION_ACCORDING_NODE,
   $COST_RESOURCE_AUTO, $COST_WORK, $COST_WORK_BUILDING_NODE x2, $COST_RESOURCE_AUTO, $COST_WORK,
   $COST_WORK_BUILDING_NODE, $COST_RESOURCE_AUTO, $TEXT_CAPTION (2 rows + the file's `end` as its
   third row, because its terminator is "end"; FileEndLine is that line). Comment lines are in
   no directive; `$NAME_STR`'s arg is the quoted string as one token. Without a schema the file
   `end` attaches to the last directive as any row. Plus the cases of tests\ini_model.test.js
   (port every `parse`, `replace`, `remove`, `insert`, `insertionIndex` and `validate` case you
   find there; say in the report how many you ported).
3. document.edit: Replace with unchanged values on a directive whose head line has double
   spaces keeps the line verbatim; changing one arg rewrites only the head line; changing block
   row 2 of 3 rewrites only that row; extra rows are appended after the last old row; fewer rows
   drop the surplus; Remove in the middle collapses the blank pair; Remove of the last directive
   keeps the file `end`; Insert between non-blank lines adds one blank line on each side;
   InsertionIndex: same category -> after its last directive; later category -> before the
   first later one; unknown category -> after the last directive, clamped before the file `end`.
   RewriteLines with two lines changes exactly those two texts and no ending; RemoveLines of a
   block's three lines leaves the neighbouring blank lines in place; InsertLines at Lines.Count
   appends; a duplicate line index in RewriteLines throws.
4. document.shipped: as D2. For each file also assert that every directive's `Render` tokens
   equal the tokens of its original lines. Print `NOTE document.shipped: <n> files, <d> directives`.
5. schema.load: 426 tokens (403 recognised), 13 categories in the documented order (identity
   first, other last), 82 types, 24 subtypes, 7 enums; `$TEXT_CAPTION` has terminator "end",
   block repeat, min 2, spatial kind "polyline"; `$CONNECTION_ROAD` block of 2 lines, no
   terminator, repeatable; `$NAME_STR` one string arg; requirements for `$TYPE_DISTRIBUTION_OFFICE`
   exist with a non-empty Required list (read the JSON to pick the expected first entry).
6. schema.defaults: as D3, node names from the fixture model (ground_slab, upper_slab, ramp_deck,
   structure); print how many tokens were checked.
7. values: ParseValue/FormatValue for int ("3", "3.7" invalid), float fixed 4 (1 -> "1.0000",
   -0.00001 -> "0.0000", -2.5 -> "-2.5000"), FormatNumber (1.5 -> "1.5", 2 -> "2", 1.23456 ->
   "1.2346", 1e20 -> "100000000000000000000"), string ("a\"b" -> "\"a'b\""), bool01, enum
   validity against Options and against Enums (a `transport` field accepts a value from
   Enums["transport"]); SerializeBlock appends the terminator; Validate on a `$CONNECTION_ROAD`
   with one row says `expects 2 value lines below it`.
8. history: push, undo, redo, coalesce by key, IsDirty/MarkSaved, capacity.
9. problems: the fixture in WorldOverhaul mode has no Error; two `$TYPE_` lines -> Error "type";
   a `$CONNECTION_ROAD` with one row -> Error; `$FOO_BAR` -> Info; `$VEHICLE_ROAD` silent in
   WorldOverhaul mode, Info in Native mode; a distribution office missing a Required token ->
   Warning naming it.
10. atomic: Save creates a file; Save with matching expected bytes replaces it and leaves no
    *.tmp; Save with stale expected bytes throws IOException and leaves the file and folder
    untouched; TargetOf: the fixture folder -> Writable, `<media root>\buildings_types` ->
    NativeReadOnly, a temp folder -> NativeReadOnly.

## Context to read
tools\nmf_viewer\ini_model.js (all), tools\nmf_viewer\tests\ini_model.test.js (if present),
tools\nmf_viewer\properties_tab.js lines 60-130 (categoryOf, categoryOrder, enumKeyOf,
fieldOptions, defaultToken), the two JSON files (inspect, do not read whole), GuiInjector\Configuration.cs
lines 18-60 (Within, SaveAtomic), media_soviet\workshop_wip\9000000042\two_floor_test\building.ini,
a few media_soviet\buildings_types\*.ini (to see real files), the phase 1 code named above.

## Files and ownership
May create: Editor\Document\*.cs, Editor\Sources\AtomicFile.cs, Editor\assets\building_editor\*.json,
Editor\Tests\DocumentTests.cs, SchemaTests.cs, ProblemsTests.cs (or similar). May change:
Editor\WorldOverhaul.BuildingEditor.csproj (the EmbeddedResource group only), Editor\Sources\BuildingStore.cs
(additions only), Editor\Tests\BuildingEditorTests.cs (register the suites), README.md (Document
section). Must not change: Formats, Viewport, Ui, App, the read-only inputs. No new packages.

## Implementation freedom
Internal helpers, file split under about 600 lines each, how JSON is mapped (typed records or a
thin wrapper over JsonElement for the parts phase 3 will define), test data layout.

## Verification
- `dotnet build Editor\...csproj`, `dotnet build App\...csproj` -> 0 errors
- `dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -- --self-test` -> all PASS, 0 failed, 0 skipped
No windowed runs. Allow rules as before.

## Budget and stop rules
Up to 300 turns. Milestones: text + document port with the ported JS cases; schema load;
values and defaults; shipped-files fidelity; history, problems, atomic. If a shipped file breaks
byte identity, find out why (usually endings, tabs or a quoting rule) and fix the port; report
any file whose original text is genuinely ambiguous rather than special-casing it silently.

## Required return
STATUS; changed paths and behaviour; each command with exit status and salient output (the
self-test tally, the shipped-file counts, the number of ported JS cases); decisions for Fable;
resume checkpoint if unfinished.
