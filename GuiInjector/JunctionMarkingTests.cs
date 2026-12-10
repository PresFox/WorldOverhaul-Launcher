using System.Diagnostics;
using System.Text.Json.Nodes;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkiaSharp;
using WorldOverhaul.BuildingEditor.Formats;

namespace WorldOverhaul.Injector;

internal static class JunctionMarkingTests
{
    const string Crossing = "pedestrian_crossing";

    internal static void Run(string runtimeRoot, string fixture)
    {
        const string family = "junctions";
        var source = new AssemblyCatalogue(runtimeRoot, family);
        var entry = source.Entries.First().DeepClone().AsObject();
        entry["era"]!["mid"]!.AsObject().Remove("markings");
        string game = Path.Combine(Path.GetDirectoryName(fixture)!, "junction-markings");
        string runtime = Path.Combine(game, "WorldOverhaul");
        string root = Path.Combine(runtime, "vfx", "infrastructure", "content", family);
        string donor = source.Folder(entry);
        string assetFolder = Path.Combine(root, Path.GetFileName(donor));
        foreach (string path in Directory.EnumerateFiles(donor, "*", SearchOption.AllDirectories))
        {
            string target = Path.Combine(assetFolder, Path.GetRelativePath(donor, path));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(path, target);
        }
        string manifest = Path.Combine(root, "junctions.json");
        File.WriteAllText(manifest, new JsonObject { ["eraSupported"] = 1, [family] = new JsonArray(entry) }.ToJsonString());

        string png = Path.Combine(game, "landscape-crossing.png");
        WriteLandscapePng(png);
        string invalid = Path.Combine(game, "invalid-crossing.png");
        File.WriteAllText(invalid, "This file is not a PNG.");
        var library = new AssemblyCatalogue(runtime, family);
        using var draft = library.Edit(library.Entries.Single());
        var before = draft.Data.DeepClone();
        byte[] manifestBefore = File.ReadAllBytes(manifest);
        using var previews = new NativeAssetPreviewFiles(Path.Combine(game, "media_soviet"));
        string legacyStage = Stage(draft, previews, "mid");
        Check(ReadStaged(legacyStage, "mid")["markings"] == null &&
            draft.JunctionMarkingTexture("mid", Crossing) == null, "A legacy appearance must preview without inventing markings.");

        string editedTexture;
        var owner = new Window { Width = 1100, Height = 750 };
        owner.Show();
        try
        {
            var editor = new AssemblyEditorDialog(draft);
            _ = editor.ShowDialog<bool>(owner);
            Pump();
            var elements = Find<ComboBox>(editor, "AssemblyJunctionElement");
            elements.SelectedItem = elements.Items.OfType<ComboBoxItem>().Single(item => Equals(item.Content, "Road markings"));
            Pump();
            var panel = Find<JunctionMarkingsEditor>(editor, "JunctionMarkingsEditor");
            Check(panel.IsEffectivelyVisible && Find<Button>(panel, "ChooseJunctionMarkingCrossing").IsEffectivelyEnabled &&
                Find<Button>(panel, "ChooseJunctionMarkingStopLine").IsEffectivelyEnabled &&
                Find<Button>(panel, "ChooseJunctionMarkingSharkTeeth").IsEffectivelyEnabled,
                "The road marking element must expose all three marking roles.");
            Check(!Visible(editor, "AssemblyModels") && !Visible(editor, "ChooseAssemblyModel") &&
                !Visible(editor, "EditCatalogueTexture") && !Visible(editor, "AssemblyMaterialFile"),
                "Road markings must hide the model and material workflow.");
            panel.PickFile = _ => Task.FromResult<string?>(invalid);
            Click(panel, "ChooseJunctionMarkingCrossing");
            PumpUntil(() => Find<Button>(panel, "ChooseJunctionMarkingCrossing").IsEffectivelyEnabled &&
                Find<TextBlock>(panel, "JunctionMarkingsStatus").Text?.Contains("could not be imported", StringComparison.Ordinal) == true,
                "An invalid PNG must show feedback.");
            Check(JsonNode.DeepEquals(draft.Data, before), "An invalid PNG changed the catalogue draft.");

            panel.PickFile = _ => Task.FromResult<string?>(png);
            Click(panel, "ChooseJunctionMarkingCrossing");
            PumpUntil(() => draft.JunctionMarkingTexture("mid", Crossing) != null, "Choosing the Crossing PNG did not stage a texture.");
            editedTexture = draft.JunctionMarkingTexture("mid", Crossing)!;
            Check(Find<Image>(panel, "JunctionMarkingCrossingThumbnail").Source != null &&
                Find<TextBlock>(panel, "JunctionMarkingCrossingFilename").Text == Path.GetFileName(editedTexture) &&
                Find<Image>(panel, "JunctionMarkingStopLineThumbnail").Source == null,
                "The installed DDS must appear immediately in only the changed marking row.");
            Check(draft.Appearance("mid")["markings"] is JsonArray { Count: 1 } &&
                JsonNode.DeepEquals(draft.Data["era"]!["old"], before["era"]!["old"]) &&
                JsonNode.DeepEquals(draft.Data["era"]!["late"], before["era"]!["late"]),
                "Importing a single Mid texture edited another marking or era.");
            Check(manifestBefore.SequenceEqual(File.ReadAllBytes(manifest)) &&
                !File.Exists(Path.Combine(assetFolder, editedTexture)),
                "A marking import must remain private until Save.");

            byte[] dds = File.ReadAllBytes(draft.Resolve(editedTexture));
            var image = DdsImage.Decode(dds, editedTexture);
            Check(image.Width < image.Height && image.Pixel(image.Width * 3 / 4, image.Height / 4)[3] > 230 &&
                image.Pixel(image.Width / 4, image.Height / 4)[3] < 16 &&
                image.Pixel(image.Width * 3 / 4, image.Height * 3 / 4)[3] < 16,
                "The landscape marking must rotate clockwise into portrait and preserve transparent pixels.");
            string staged = Stage(draft, previews, "mid");
            var view = ReadStaged(staged, "mid");
            var stagedCrossing = view["markings"]!.AsArray().Single()!;
            var stagedTexture = (string)stagedCrossing["texture"]!;
            Check((string?)stagedCrossing["name"] == Crossing && !Path.IsPathRooted(stagedTexture) &&
                File.ReadAllBytes(Configuration.Within(Path.Combine(Path.GetDirectoryName(staged)!, "native_1"), stagedTexture)).SequenceEqual(dds) &&
                ReadStaged(legacyStage, "mid")["markings"] == null, "Private preview staging lost the unsaved marking or changed an earlier revision.");
            elements.SelectedIndex = 0;
            Pump();
            Check(!Visible(editor, "JunctionMarkingsEditor") && Visible(editor, "AssemblyModels") &&
                Visible(editor, "ChooseAssemblyModel") && Visible(editor, "EditCatalogueTexture"),
                "Selecting a signal must restore its model and texture actions.");

            draft.Save();
            editor.Close(false);
            Pump();
            editor.OwnedWindows.SingleOrDefault()?.GetVisualDescendants().OfType<Button>()
                .Single(button => Equals(button.Content, "Discard changes")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Pump();
        }
        finally { owner.Close(); Pump(); }

        var reopened = new AssemblyCatalogue(runtime, family);
        using var read = reopened.Edit(reopened.Entries.Single());
        Check(read.JunctionMarkingTexture("mid", Crossing) == editedTexture &&
            read.JunctionMarkingTexture("default", Crossing) == editedTexture &&
            File.Exists(Configuration.Within(reopened.Folder(reopened.Entries.Single()), editedTexture)) &&
            JsonNode.DeepEquals(read.Data["era"]!["old"], before["era"]!["old"]) &&
            JsonNode.DeepEquals(read.Data["era"]!["late"], before["era"]!["late"]),
            "The edited marking or an untouched era changed after save and reopen.");

        read.Appearance("mid")["markings"]![0]!["texture"] = "missing-marking.dds";
        string missingStage = Stage(read, previews, "mid");
        var missingRow = ReadStaged(missingStage, "mid")["markings"]!.AsArray().Single()!;
        string missingRef = (string)missingRow["texture"]!;
        Check((string?)missingRow["name"] == Crossing &&
            !File.Exists(Configuration.Within(Path.Combine(Path.GetDirectoryName(missingStage)!, "native_1"), missingRef)) &&
            read.JunctionMarkingTexture("mid", Crossing) == "missing-marking.dds",
            "An absent optional DDS must leave a viable preview and preserve the original draft binding.");
        Console.WriteLine("PASS junction marking import, rotated alpha, isolated preview staging and save/reopen.");
    }

    static string Stage(AssemblyDraft draft, NativeAssetPreviewFiles previews, string era) =>
        previews.Stage(draft.JunctionScene(era) ?? throw new InvalidOperationException("The junction marking fixture cannot preview."))
            .JunctionCatalogue ?? throw new InvalidOperationException("The junction preview did not stage a catalogue.");

    static JsonNode ReadStaged(string path, string era) =>
        JsonNode.Parse(File.ReadAllText(path))!["junctions"]![0]!["era"]![era]!;

    static void WriteLandscapePng(string path)
    {
        using var image = new SKBitmap(64, 32, SKColorType.Rgba8888, SKAlphaType.Premul);
        image.Erase(SKColors.Transparent);
        using var canvas = new SKCanvas(image);
        using var paint = new SKPaint { Color = SKColors.White };
        canvas.DrawRect(8, 3, 17, 10, paint);
        canvas.Flush();
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(path, data.ToArray());
    }

    static T Find<T>(Control owner, string id) where T : Control =>
        owner.GetVisualDescendants().OfType<T>().Single(control => control.Name == id);
    static bool Visible(Control owner, string id) =>
        owner.GetVisualDescendants().OfType<Control>().Any(control => control.Name == id && control.IsEffectivelyVisible);
    static void Click(Control owner, string id) => Find<Button>(owner, id).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    static void Pump() => Dispatcher.UIThread.RunJobs();
    static void PumpUntil(Func<bool> ready, string message)
    {
        var elapsed = Stopwatch.StartNew();
        while (elapsed.Elapsed < TimeSpan.FromSeconds(10))
        {
            Pump();
            if (ready()) return;
            Thread.Sleep(10);
        }
        throw new InvalidOperationException(message);
    }
    static void Check(bool success, string message)
    {
        if (!success) throw new InvalidOperationException(message);
    }
}
