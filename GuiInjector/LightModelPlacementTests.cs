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
        // Use an authored nonzero pivot and an independent existing catalogue
        // verticalOffset. Model-space Y must never be taken from this setting.
        byte[] mesh = File.ReadAllBytes(edit.ModelPath);
        int node = 20 + 64 * BitConverter.ToInt32(mesh, 8);
        BitConverter.TryWriteBytes(mesh.AsSpan(node + 0x7C), 13f);
        BitConverter.TryWriteBytes(mesh.AsSpan(node + 0x80), 4f);
        File.WriteAllBytes(edit.ModelPath, mesh);
        edit = library.Edit(shared);
        edit.ActiveData["verticalOffset"] = .375;
        shared = library.Save(edit);
        edit = library.Edit(shared);
        byte[] source = File.ReadAllBytes(edit.ModelPath);
        string originalPath = edit.ModelPath;
        var start = LightModelPlacement.Position(edit.Active);
        var move = new Vector3(1.25f, 2.5f, -.75f);
        var originalLamp = LightLamp.From(edit.ActiveData["lamps"]![0]!.AsObject());
        LightModelPlacement.SetPosition(edit.Active, start + move);
        var saved = library.Save(edit);
        var placed = library.Edit(saved);
        byte[] published = File.ReadAllBytes(placed.ModelPath);
        Check(start == new Vector3(13, 4, 0), "position must come from the stored world transform");
        Check(JsonNode.DeepEquals(saved.Data["era"]!["default"], saved.Data["era"]!["mid"]), "default must follow placed Mid");
        Check(placed.ModelPath != originalPath && File.ReadAllBytes(originalPath).SequenceEqual(source), "moving shared Mid overwrote Old or Late");
        Check(published.SequenceEqual(NmfReader.TranslateStatic(source, move, originalPath)) && NmfReader.Read(published, originalPath).Origin == start + move,
            "the NMF must carry the new origin and three-dimensional translation");
        var lamp = LightLamp.From(placed.ActiveData["lamps"]![0]!.AsObject());
        Check(Vector3.Distance(lamp.Position - originalLamp.Position, move) < .001f, "the lamp and its model must move together");
        Check(LightModelPlacement.RuntimeHeight(placed.Active) == .375f, "moving the model changed its catalogue vertical offset");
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

        // The earlier editor moved X/Z vertices without touching node matrices.
        // Its Y lives exclusively in verticalOffset. Reproduce this on a copy
        // and ensure a subsequent real origin edit starts from that visible mesh.
        var oldDraft = library.CopyDraft(saved);
        oldDraft.Data["name"] = "Legacy placement fixture";
        var oldAppearance = oldDraft.ActiveData;
        var oldLamps = oldAppearance["lamps"]!.AsArray();
        foreach (var item in oldLamps.OfType<JsonObject>())
            item["offset_x"] = LightLamp.From(item).Position.X + 2;
        oldAppearance[LightModelPlacement.Key] = new JsonObject { ["x"] = 2, ["z"] = 0 };
        var legacy = library.Save(oldDraft);
        var legacyEdit = library.Edit(legacy);
        byte[] baked = NmfReader.TranslateStatic(source, new(2, 0, 0), originalPath);
        source.AsSpan(node + 0x4C, 128).CopyTo(baked.AsSpan(node + 0x4C));
        File.WriteAllBytes(legacyEdit.ModelPath, baked);
        legacyEdit = library.Edit(legacy);
        Check(LightModelPlacement.Position(legacyEdit.Active) == start && LightModelPlacement.RuntimeHeight(legacyEdit.Active) == .375f,
            "a legacy item's X/Z metadata or catalogue Y replaced the actual NMF origin");
        legacy = library.Save(legacyEdit);
        legacyEdit = library.Edit(legacy);
        Check(File.ReadAllBytes(legacyEdit.ModelPath).SequenceEqual(baked), "an unchanged legacy save rewrote the mesh");
        LightModelPlacement.SetPosition(legacyEdit.Active, start + Vector3.UnitZ);
        legacyEdit = library.Edit(library.Save(legacyEdit));
        Check(File.ReadAllBytes(legacyEdit.ModelPath).SequenceEqual(NmfReader.TranslateStatic(baked, Vector3.UnitZ, originalPath)),
            "moving a legacy item discarded its previously baked placement");
    }
}
