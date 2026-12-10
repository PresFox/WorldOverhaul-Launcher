using System.Numerics;
using System.Text.Json.Nodes;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using WorldOverhaul.BuildingEditor.Formats;

namespace WorldOverhaul.Injector;

internal static class JunctionModelPlacementTests
{
    // The donor is the published blank fixture. Its four eras share the same model files.
    internal static void Run(AssemblyCatalogue library, JsonObject donor)
    {
        using var draft = library.Copy(donor);
        const string name = "Junction placement test";
        draft.Data["name"] = name;
        draft.SetUseMid("old", true);
        var mid = draft.Appearance("mid");
        mid["light_model_center"] = new JsonArray(.375, 4.123456789012345, -.625);
        mid["priority_main"]!["offset"] = new JsonArray(.123456789012345, 1.75, -.25);
        var before = mid.DeepClone().AsObject();
        var parts = draft.Parts("mid");
        var pole = parts.Single(p => p.Label == "Traffic light pole");
        var head = parts.Single(p => p.Label == "Traffic light head");
        var sign = parts.Single(p => p.Label == "Priority road sign");
        var crossing = parts.Single(p => p.Label == "Pedestrian crossing signal");
        var originalHead = NmfReader.Read(draft.Resolve(head.Model!));
        var originalPole = NmfReader.Read(draft.Resolve(pole.Model!));
        var originalCrossing = NmfReader.Read(draft.Resolve(crossing.Model!));
        string sourceHead = draft.Resolve(head.Model!), sourceSign = draft.Resolve(sign.Model!);
        byte[] headBytes = File.ReadAllBytes(sourceHead), signBytes = File.ReadAllBytes(sourceSign);
        var headTarget = new Vector3(1.25f, -2.5f, .75f);
        Vector3 headMove = headTarget - originalHead.Origin;
        var poleMove = new Vector3(0, .5f, 0);
        var crossingMove = new Vector3(0, 0, -.75f);
        var signTarget = Vector(before["priority_main"]!["offset"]);
        signTarget.Y = 2.25f;

        var owner = new Window { Width = 1100, Height = 750 };
        owner.Show();
        try
        {
            var editor = new AssemblyEditorDialog(draft);
            _ = editor.ShowDialog<bool>(owner);
            void Pump() => Dispatcher.UIThread.RunJobs();
            Pump();
            T Find<T>(string id) where T : Control => editor.GetVisualDescendants().OfType<T>().Single(c => c.Name == id);
            void Set(int part, char axis, float value)
            {
                var input = Find<NumericUpDown>($"AssemblyPart{part}{axis}");
                Check(input.IsEffectivelyEnabled && input.IsEffectivelyVisible, input.Name + " is unavailable");
                input.Value = (decimal)value;
                Pump();
            }

            Set(2, 'X', headTarget.X);
            Check(mid["light_model_center"]![1]!.ToJsonString() == before["light_model_center"]![1]!.ToJsonString(),
                "changing X rewrote the authored precision of the lens centre Y");
            Set(2, 'Z', headTarget.Z);
            Set(2, 'Y', headTarget.Y);
            CheckMoved(originalHead, NmfReader.Read(draft.Resolve(head.Model!)), headMove);
            Check(Near(Vector(mid["light_model_center"]) - Vector(before["light_model_center"]), headMove) &&
                JsonNode.DeepEquals(mid["lights"], before["lights"]), "the traffic lenses moved by a different distance than the head");
            Set(2, 'X', originalHead.Origin.X);
            Set(2, 'Y', originalHead.Origin.Y);
            Set(2, 'Z', originalHead.Origin.Z);
            Check(JsonNode.DeepEquals(before, mid) && sourceHead == draft.Resolve(head.Model!) &&
                headBytes.SequenceEqual(File.ReadAllBytes(sourceHead)), "resetting the head failed to restore its original NMF and catalogue fields");

            Find<Button>("CatalogueEraOld").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Pump();
            foreach (int row in new[] { 1, 2 })
                foreach (char axis in "XYZ")
                    Check(!Find<NumericUpDown>($"AssemblyPart{row}{axis}").IsEffectivelyEnabled, "inherited coordinates are editable");
            Find<Button>("CatalogueEraMid").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Pump();
            Set(2, 'X', headTarget.X);
            Set(2, 'Y', headTarget.Y);
            Set(2, 'Z', headTarget.Z);
            Set(1, 'Y', originalPole.Origin.Y + poleMove.Y);
            CheckMoved(originalPole, NmfReader.Read(draft.Resolve(pole.Model!)), poleMove);

            var elements = Find<ComboBox>("AssemblyJunctionElement");
            elements.SelectedIndex = 1;
            Pump();
            Set(2, 'Y', signTarget.Y);
            Check(Near(Vector(sign.ModelOwner!["offset"]), signTarget) &&
                sign.ModelOwner["offset"]![0]!.ToJsonString() == before["priority_main"]!["offset"]![0]!.ToJsonString() &&
                sourceSign == draft.Resolve(sign.Model!) && signBytes.SequenceEqual(File.ReadAllBytes(sourceSign)),
                "moving the sign face must edit its native Y offset and preserve its other coordinates and NMF");
            elements.SelectedIndex = 3;
            Pump();
            Set(2, 'Z', originalCrossing.Origin.Z + crossingMove.Z);
            var pedestrian = crossing.ModelOwner!;
            Check(!pedestrian.ContainsKey("light_model_center") &&
                JsonNode.DeepEquals(pedestrian["lights"], before["pedestrian_crossing"]!["lights"]),
                "moving the crossing with an implicit lens centre rewrote its lighting data");
            CheckMoved(originalCrossing, NmfReader.Read(draft.Resolve(crossing.Model!)), crossingMove);
            draft.Save();
        }
        finally { owner.Close(); Dispatcher.UIThread.RunJobs(); }

        var reopened = new AssemblyCatalogue(library.RuntimeRoot, "junctions");
        using var saved = reopened.Edit(reopened.Entries.Single(entry => (string?)entry["name"] == name));
        var view = saved.Appearance("mid");
        var savedHead = saved.Parts("mid").Single(p => p.Label == head.Label);
        CheckMoved(originalHead, NmfReader.Read(saved.Resolve(savedHead.Model!)), headMove);
        Check(Near(saved.JunctionPlacement(savedHead).Position, headTarget) &&
            Near(Vector(view["light_model_center"]) - Vector(before["light_model_center"]), headMove),
            "reopening the placed head lost its model origin or applied the lens adjustment twice");
        Check(JsonNode.DeepEquals(view, saved.Appearance("old")) && JsonNode.DeepEquals(view, saved.Data["era"]!["default"]) &&
            JsonNode.DeepEquals(donor["era"]!["late"], saved.Appearance("late")), "publication mixed inherited and independent era placements");
        string lateHead = saved.Resolve((string)saved.Appearance("late")["light_model"]!);
        Check(headBytes.SequenceEqual(File.ReadAllBytes(lateHead)) && headBytes.SequenceEqual(File.ReadAllBytes(sourceHead)),
            "moving Mid overwrote the source model shared by the independent era or the donor");
        Check(Near(Vector(view["priority_main"]!["offset"]), signTarget) &&
            signBytes.SequenceEqual(File.ReadAllBytes(saved.Resolve((string)view["priority_main"]!["model"]!))),
            "the saved sign face lost its offset or changed its NMF");
        Console.WriteLine("PASS junction model XYZ controls, lens placement, independent eras and published geometry.");
    }

    static Vector3 Vector(JsonNode? node) =>
        new((float)(double)node![0]!, (float)(double)node[1]!, (float)(double)node[2]!);

    static bool Near(Vector3 value, Vector3 expected) => Vector3.Distance(value, expected) < .0001f;

    static void CheckMoved(SceneModel original, SceneModel moved, Vector3 delta)
    {
        var source = original.Meshes.SelectMany(m => m.Positions);
        var result = moved.Meshes.SelectMany(m => m.Positions).ToArray();
        Check(Near(moved.Origin - original.Origin, delta) && result.Length > 0 && result.Length == source.Count() &&
            source.Zip(result).All(pair => Near(pair.Second - pair.First, delta)), "the NMF origin and vertices did not move together by " + delta);
    }

    static void Check(bool success, string message)
    {
        if (!success) throw new InvalidOperationException("Junction placement: " + message);
    }
}
