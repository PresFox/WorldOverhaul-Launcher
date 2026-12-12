using System.Diagnostics;
using System.Globalization;
using System.Text.Json.Nodes;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkiaSharp;

namespace WorldOverhaul.Injector;

internal static class RailCrossingControlsTests
{
    internal static void Run()
    {
        var view = JsonNode.Parse("""
            {
                "barrier": {"pivot":[0,-2.53,-0.05],"axis":[0,0,1],"open_angle":0,"closed_angle":1.57},
                "mesh_load":{"mirror_x":true},
                "glow":3,
                "lights":[{"light":"warning_1","offset":[0,0.5,-0.3],"yaw":3.14,"flash_phase":0,"emissive":"warning.dds"}]
            }
            """)!.AsObject();
        var parts = AssemblySpecialParts.Read("rail_crossings", view).ToArray();
        var original = view.DeepClone();
        var previews = new List<bool>();
        int changes = 0, imports = 0;
        var owner = new Window { Width = 620, Height = 720 };
        string source = Path.Combine(Path.GetTempPath(), $"RailCrossingControlsTest-{Guid.NewGuid():N}.png");
        try
        {
            using (var image = new SKBitmap(8, 8))
            {
                image.Erase(SKColors.Red);
                using var data = image.Encode(SKEncodedImageFormat.Png, 100);
                File.WriteAllBytes(source, data.ToArray());
            }
            static void Pump() => Dispatcher.UIThread.RunJobs();
            T Find<T>(string name) where T : Control => owner.GetVisualDescendants().OfType<T>()
                .Single(control => control.Name == name && control.IsEffectivelyVisible);
            void Edit(string key, double value)
            {
                Find<TextBox>("RailCrossing_" + key).Text = value.ToString("G", CultureInfo.CurrentCulture);
                Pump();
            }
            void Click(string name)
            {
                Find<Button>(name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Pump();
            }
            bool AssetExists(string path) => path is "warning.dds" or "converted.dds";
            string Import(string path)
            {
                Check(path.EndsWith(".dds", StringComparison.OrdinalIgnoreCase), "emissive import requires converted DDS.");
                var bytes = File.ReadAllBytes(path);
                Check(ModelTextureImport.ValidateDds(bytes, path) == (8, 8), "emissive conversion must preserve the fixture dimensions.");
                imports++;
                return "converted.dds";
            }
            RailCrossingControls Controls(AssemblyPart part) => new(owner, view, part, Import, () => changes++, AssetExists)
            {
                PickEmissiveFile = _ => Task.FromResult<string?>(source)
            };
            var shell = new StackPanel();
            var state = RailCrossingControls.PreviewState(false, previews.Add);
            var barrier = parts.Single(part => part.ModelKey == "barrier_model");
            var pole = parts.Single(part => part.ModelKey == "pole_model");
            shell.Children.Add(state);
            shell.Children.Add(Controls(barrier));
            owner.Content = shell;
            owner.Show();
            Pump();
            var selector = Find<ComboBox>("RailCrossingPreviewState");
            Check(selector.SelectedIndex == 0, "the preview should start open.");
            selector.SelectedIndex = 1; Pump();
            selector.SelectedIndex = 0; Pump();
            Check(previews.SequenceEqual([true, false]) && changes == 0 && JsonNode.DeepEquals(original, view),
                "changing the crossing preview must leave its authored fields untouched.");

            Edit("pivotY", -2.25);
            Edit("axisZ", 0);
            Check(RailCrossingControls.PartIssue(view, barrier, AssetExists)?.Contains("nonzero", StringComparison.Ordinal) == true,
                "an all-zero hinge axis must block completion.");
            Edit("axisY", 1);
            Edit("open_angle", -Math.PI / 4);
            Edit("closed_angle", Math.PI / 2);
            var motion = view["barrier"]!;
            Check((double?)motion["pivot"]?[1] == -2.25 && (double?)motion["axis"]?[1] == 1 &&
                (double?)motion["closed_angle"] == Math.PI / 2 && (double?)motion["open_angle"] == -Math.PI / 4 &&
                RailCrossingControls.PartIssue(view, barrier, AssetExists) == null,
                "hinge fields should write the authored translations and radian angles.");

            shell.Children[1] = Controls(pole);
            Pump();
            Find<CheckBox>("RailCrossingMirror").IsChecked = false;
            Edit("glow", 1.5);
            Edit("offsetX0", -0.5);
            Edit("yaw0", Math.PI);
            Edit("flash_phase0", 2);
            var lights = view["lights"]!.AsArray();
            var lamp = lights[0]!;
            Check((bool?)view["mesh_load"]?["mirror_x"] == false && !view.ContainsKey("mirror_x") &&
                (double?)view["glow"] == 1.5 && (double?)lamp["offset"]?[0] == -0.5 &&
                (double?)lamp["yaw"] == Math.PI && (double?)lamp["flash_phase"] == 2,
                "pole controls must target the effective mirror key and edit the selected warning light.");
            Click("ChooseRailCrossingEmissive0");
            var timeout = Stopwatch.StartNew();
            while (imports == 0 && timeout.Elapsed < TimeSpan.FromSeconds(5))
            {
                Thread.Sleep(10);
                Pump();
            }
            Check(imports == 1 && (string?)lamp["emissive"] == "converted.dds",
                "the emissive picker should convert and stage the texture for the selected lamp.");
            Click("AddRailCrossingLamp");
            Check(lights.Count == 2 && (string?)lights[1]?["light"] == "warning_2" &&
                RailCrossingControls.PartIssue(view, pole, AssetExists)?.Contains("DDS", StringComparison.Ordinal) == true,
                "a new warning light needs its own texture selection.");
            Click("RemoveRailCrossingLamp1");
            Check(lights.Count == 1 && ReferenceEquals(lights[0], lamp) && changes >= 13,
                "removing a warning light must preserve the other row and refresh the preview.");
            RailCrossingControls.Validate(view, AssetExists);
        }
        finally
        {
            owner.Close();
            Dispatcher.UIThread.RunJobs();
            File.Delete(source);
        }
    }

    static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("Rail crossing controls: " + message);
    }
}
