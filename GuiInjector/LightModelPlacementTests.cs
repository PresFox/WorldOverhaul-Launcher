using System.Numerics;
using System.Text.Json.Nodes;
using WorldOverhaul.BuildingEditor.Formats;

namespace WorldOverhaul.Injector;

internal static class LightModelPlacementTests
{
    // shared is a fixture whose four eras all reference the same Mid assets.
    internal static void Run(RoadContentLibrary library, RoadContentEntry shared)
    {
        static void Check(bool condition, string message)
        {
            if (!condition) throw new InvalidDataException("Light model placement: " + message);
        }

        var fixture = library.CopyDraft(shared);
        fixture.Data["name"] = "Shared placement fixture";
        shared = library.Save(fixture);
        var edit = library.Edit(shared);
        byte[] source = File.ReadAllBytes(edit.ModelPath);
        string originalPath = edit.ModelPath;
        var start = LightModelPlacement.Position(edit.Active);
        var move = new Vector3(1.25f, 2.5f, -.75f);
        var originalLamp = LightLamp.From(edit.ActiveData["lamps"]![0]!.AsObject());
        LightModelPlacement.SetPosition(edit.Active, start + move);
        var saved = library.Save(edit);
        var placed = library.Edit(saved);
        byte[] published = File.ReadAllBytes(placed.ModelPath);
        var horizontal = new Vector3(move.X, 0, move.Z);
        Check(JsonNode.DeepEquals(saved.Data["era"]!["default"], saved.Data["era"]!["mid"]), "default must follow placed Mid");
        Check(placed.ModelPath != originalPath && File.ReadAllBytes(originalPath).SequenceEqual(source), "moving shared Mid overwrote Old or Late");
        Check(published.SequenceEqual(NmfReader.TranslateStatic(source, horizontal, originalPath)), "the published mesh must carry X/Z only");
        var lamp = LightLamp.From(placed.ActiveData["lamps"]![0]!.AsObject());
        Check(Vector3.Distance(lamp.Position - originalLamp.Position, horizontal) < .001f, "the lamp and its model must move together");
        Check(LightModelPlacement.Position(placed.Active) == start + move && LightModelPlacement.MeshShift(placed.Active) == Vector3.Zero,
            "reopening must restore placement without double-applying it");
        saved = library.Save(placed);
        Check(File.ReadAllBytes(library.Edit(saved).ModelPath).SequenceEqual(published), "resaving changed the placed model");

        // A separate custom item must retain its own unplaced model when the
        // donor is unavailable. Resetting that copy must reproduce exact bytes.
        var copyDraft = library.CopyDraft(saved);
        copyDraft.Eras["old"].UseMid = copyDraft.Eras["late"].UseMid = true;
        var copy = library.Save(copyDraft);
        var reopened = library.Edit(copy);
        Check(copy.Folder != saved.Folder && File.ReadAllBytes(reopened.ModelPath).SequenceEqual(published), "copy must own the already placed model");
        foreach (string era in new[] { "old", "late", "default" })
            Check(JsonNode.DeepEquals(copy.Data["era"]![era], copy.Data["era"]!["mid"]), "inherited " + era + " lost placed Mid");
        LightModelPlacement.SetPosition(reopened.Active, start);
        var restored = library.Edit(library.Save(reopened));
        Check(File.ReadAllBytes(restored.ModelPath).SequenceEqual(source), "reset after reopening the copy must restore original NMF bytes");
        var restoredLamp = LightLamp.From(restored.ActiveData["lamps"]![0]!.AsObject());
        Check(Vector3.Distance(restoredLamp.Position, originalLamp.Position) < .001f && LightModelPlacement.Position(restored.Active) == start,
            "reset of the model and lamp offsets must survive another reopen");
        Check(File.ReadAllBytes(library.Edit(saved).ModelPath).SequenceEqual(published), "resetting the copy changed its donor");
    }
}
