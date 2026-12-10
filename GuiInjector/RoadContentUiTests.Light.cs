using System.Globalization;
using System.Numerics;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Avalonia.Controls;
using Avalonia.VisualTree;
using SkiaSharp;
using WorldOverhaul.BuildingEditor.Formats;

namespace WorldOverhaul.Injector;

internal static partial class RoadContentUiTests
{
    // The headless backend has no C3D child. Distinct real PNGs identify which
    // appearance and camera supplied each file to the normal Save transaction.
    sealed class LightCaptures
    {
        internal List<string> Calls { get; } = [];
        internal Dictionary<string, LightPreviewImages> Frames { get; } = [];
        internal bool FailSecond;

        internal Task<LightPreviewImages> Capture(RoadContentDraft appearance)
        {
            string era = appearance.AssetSuffix.TrimEnd('/');
            Calls.Add(era);
            if (FailSecond && Calls.Count == 2) throw new IOException("Fixture camera unavailable.");
            byte tint = era switch { "old" => 40, "mid" => 110, "late" => 180, _ => 240 };
            byte[] Frame(SKColor colour)
            {
                using var bitmap = new SKBitmap(32, 32);
                bitmap.Erase(colour);
                using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100);
                return png.ToArray();
            }
            var pair = new LightPreviewImages(Frame(new SKColor(tint, 20, 90)), Frame(new SKColor(20, tint, 40)));
            Frames[era] = pair;
            return Task.FromResult(pair);
        }
    }

    static void CheckLightModelPane(Window editor, RoadContentDraft draft)
    {
        var model = NmfReader.Read(draft.ModelPath);
        var extent = model.Bounds.Extent;
        var name = Find<TextBlock>(editor, "LightModelName");
        var triangles = Find<TextBlock>(editor, "LightModelTriangles");
        var dimensions = Find<TextBlock>(editor, "LightModelSize");
        Check(name.IsEffectivelyVisible && name.Text == Path.GetFileName(draft.ModelPath), "model filename matches the selected era");
        Check(int.Parse(triangles.Text!, NumberStyles.AllowThousands, CultureInfo.CurrentCulture)
              == model.Meshes.Sum(mesh => mesh.TriangleCount), "triangle count is measured from the selected NMF");
        string[] sizes = Regex.Matches(dimensions.Text!, @"\d+(?:[.,]\d+)?").Select(m => m.Value).ToArray();
        Check(sizes.Length == 3 && sizes.Select(text => double.Parse(text.Replace(',', '.'), CultureInfo.InvariantCulture))
            .Zip(new[] { extent.X, extent.Y, extent.Z }).All(pair => Math.Abs(pair.First - pair.Second) < .01),
            "model dimensions give the NMF width, height and length in metres");
        var change = Find<Button>(editor, "ChooseContentmodel");
        Check(change.IsEffectivelyVisible && change.Bounds.Width >= 200, "a large Change model action is visible");
        string[] retired = ["ChooseContentmaterial", "ChooseContentpreview", "ChooseContentpreviewTop", "GenerateContentPreview",
            "SelectedContentPreview", "ContentMaterial", "ContentPreviewTop"];
        Check(!editor.GetVisualDescendants().OfType<Control>().Any(c => c.IsEffectivelyVisible && c.Name != null && retired.Contains(c.Name)),
            "the light model pane excludes material and preview pickers, thumbnails and manual preview capture");
        Check(!editor.GetVisualDescendants().OfType<CatalogueModelMaterialControls>().Any(c => c.IsEffectivelyVisible),
            "the light model pane excludes material adjustments");
        Check(!editor.GetVisualDescendants().OfType<TextBlock>().Any(t => t.IsEffectivelyVisible &&
            (t.Text?.Contains("Diffuse (slot 0)") == true || t.Text?.Contains("Authored top previews") == true)),
            "the Light editor excludes the DDS and authored-top-preview help lines");
    }

    static void SetLightPlacement(Window editor, Vector3 position)
    {
        var x = Find<NumericUpDown>(editor, "LightModelX");
        decimal prior = x.Value!.Value;
        SpinUp(x);
        Check(x.Value == prior + x.Increment, "the world X arrow steps model placement");
        x.Value = (decimal)position.X;
        Find<NumericUpDown>(editor, "LightModelY").Value = (decimal)position.Y;
        Find<NumericUpDown>(editor, "LightModelZ").Value = (decimal)position.Z;
        Pump();
    }

    static void CheckReopenedLightPlacement(Window reopened, RoadContentDraft saved, SceneModel original, Vector3 before)
    {
        saved.SelectedEra = "old";
        var placement = new Vector3((float)Find<NumericUpDown>(reopened, "LightModelX").Value!.Value,
            (float)Find<NumericUpDown>(reopened, "LightModelY").Value!.Value,
            (float)Find<NumericUpDown>(reopened, "LightModelZ").Value!.Value);
        Check(Vector3.Distance(placement, before + new Vector3(1.25f, 2.5f, -.75f)) < .001f, "the world XYZ inputs reopen at the saved origin");
        var packaged = NmfReader.Read(saved.ModelPath);
        Check(Vector3.Distance(packaged.Bounds.Min - original.Bounds.Min, new Vector3(1.25f, 0, -.75f)) < .001f,
            "the saved NMF applies horizontal translation exactly once");
    }

    static void VerifyLampSelection(Window editor, RoadAssetModelViewer viewer, JsonArray lamps, int newIndex)
    {
        string added = "Lamp" + (newIndex + 1);
        var firstCard = Find<Border>(editor, "Lamp1Card");
        var newCard = Find<Border>(editor, added + "Card");
        var firstColour = Find<NumericUpDown>(editor, "Lamp1Colour0");
        firstColour.BringIntoView();
        Pump();
        firstColour.GetVisualDescendants().OfType<TextBox>().Single().Focus();
        Pump();
        Check(viewer.SelectedLampIndex == 0 && firstCard.Classes.Contains("selected") && !newCard.Classes.Contains("selected"),
            "focusing a colour input selects its lamp in the viewer and the card list");
        var position = Find<NumericUpDown>(editor, added + "X");
        decimal original = position.Value!.Value;
        var unchanged = lamps[0]!.DeepClone();
        SpinUp(position);
        Check(position.Value == original + position.Increment && viewer.SelectedLampIndex == newIndex &&
            Math.Abs(lamps[newIndex]!["offset_x"]!.GetValue<double>() - (double)position.Value!.Value) < .001 &&
            newCard.Classes.Contains("selected") && !firstCard.Classes.Contains("selected") && JsonNode.DeepEquals(lamps[0], unchanged),
            "the second lamp's X arrow moves and highlights only that lamp");
        viewer.SelectLamp(0);
        Pump();
        Check(firstCard.Classes.Contains("selected") && !newCard.Classes.Contains("selected"), "selecting a marker selects its card");
        viewer.DeselectLamp();
        Pump();
        Check(!firstCard.Classes.Contains("selected") && !newCard.Classes.Contains("selected"), "clearing the preview selection clears its card");
    }

    static void SpinUp(NumericUpDown field)
    {
        var increment = field.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "PART_IncreaseButton");
        Check(increment.IsEffectivelyVisible && increment.IsEffectivelyEnabled, field.Name + " has an enabled up arrow");
        Click(increment);
    }

    static void CheckCaptureFailure(RoadContentEditorDialog editor, RoadContentDraft draft, LightCaptures captures, RoadContentEntry entry)
    {
        var originals = entry.Folder;
        string catalogue = Path.Combine(Path.GetDirectoryName(originals)!, "lights.json");
        byte[] before = File.ReadAllBytes(catalogue);
        captures.FailSecond = true;
        Click(Find<Button>(editor, "SaveRoadContent"));
        Click(Find<Button>(editor.OwnedWindows.Single(), "ConfirmContentSave"));
        Wait(() => editor.IsVisible && Find<Button>(editor, "SaveRoadContent").IsEffectivelyEnabled);
        Check(captures.Calls.Count == 2 && Find<TextBlock>(editor, "CatalogueNotificationMessage").Text!.Contains("Fixture camera unavailable") &&
            File.ReadAllBytes(catalogue).SequenceEqual(before) && draft.OriginalFiles.All(pair =>
                File.ReadAllBytes(Path.Combine(originals, pair.Key)).SequenceEqual(pair.Value)),
            "a failed second appearance leaves the draft open and the catalogue and asset files intact");
        captures.FailSecond = false;
        captures.Calls.Clear();
        captures.Frames.Clear();
    }

    static void CheckCapturedEras(RoadContentEntry saved, LightCaptures captures, string[] distinct)
    {
        Check(captures.Calls.Count == distinct.Length && distinct.All(captures.Calls.Contains),
            $"expected captures for {string.Join(", ", distinct)}, got {string.Join(", ", captures.Calls)}");
        var eras = saved.Data["era"]!.AsObject();
        foreach (var (era, material) in eras)
        {
            var images = captures.Frames[distinct.Contains(era) ? era : "mid"];
            Check(File.ReadAllBytes(Path.Combine(saved.Folder, material!["preview"]!.GetValue<string>())).SequenceEqual(images.Side) &&
                File.ReadAllBytes(Path.Combine(saved.Folder, material["preview_top"]!.GetValue<string>())).SequenceEqual(images.Top),
                era + " registered and published both generated previews for its effective appearance");
        }
    }
}
