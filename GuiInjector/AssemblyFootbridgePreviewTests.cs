using WorldOverhaul.BuildingEditor.Formats;

namespace WorldOverhaul.Injector;

internal static class AssemblyFootbridgePreviewTests
{
    internal static void Run(string runtimeRoot)
    {
        var catalogue = new AssemblyCatalogue(runtimeRoot, "foot_bridges");
        var rows = catalogue.Entries.ToDictionary(catalogue.Id);
        string[][] groups =
        [
            ["primary_concrete_1", "secondary_concrete_3", "pillar_concrete_5"],
            ["primary_steel_2", "secondary_steel_4", "pillar_steel_6"]
        ];
        string Model(string id) => Path.Combine(catalogue.Folder(rows[id]), (string)rows[id]["model"]!);
        foreach (var group in groups)
        {
            foreach (string id in group)
            {
                using var draft = catalogue.Edit(rows[id]);
                var scene = draft.Scene("mid", draft.Parts("mid").Single())!;
                Check(scene.Models.Count == 5 && scene.Models[0].Model == Model(group[0]) &&
                    scene.Models[1].Model == Model(group[1]) && scene.Models.Skip(2).All(pier => pier.Model == Model(group[2])),
                    id + " did not use all three references from its installed definition.");
                var primary = scene.Models[0];
                var secondary = scene.Models[1];
                var a = NmfReader.Read(primary.Model).Bounds;
                var b = NmfReader.Read(secondary.Model).Bounds;
                float seam = primary.Position.Z + a.Max.Z;
                Check(Math.Abs(seam - secondary.Position.Z - b.Min.Z) < .001f && primary.Position.Y == secondary.Position.Y,
                    id + " did not join the deck sections.");
                var pier = scene.Models[3];
                var p = NmfReader.Read(pier.Model).Bounds;
                float scaleY = pier.AxisScale?.Y ?? 1f;
                Check(Math.Abs(pier.Position.Z + (p.Min.Z + p.Max.Z) / 2f - seam) < .001f &&
                    Math.Abs(pier.Position.Y + p.Min.Y * scaleY - CatalogueModelInfo.PreviewGroundElevation) < .001f &&
                    Math.Abs(pier.Position.Y + p.Max.Y * scaleY - primary.Position.Y - Math.Min(a.Min.Y, b.Min.Y)) < .001f,
                    id + " did not place the seam support from the ground to the deck.");
            }
        }

        using var edit = catalogue.Edit(rows[groups[0][1]]);
        edit.ImportModel("mid", edit.Parts("mid").Single(), Model(groups[1][1]));
        var editedPart = edit.Parts("mid").Single();
        var edited = edit.Scene("mid", editedPart)!;
        Check(edited.Models[1].Model == edit.Resolve(editedPart.Model!) && edited.Models[0].Model == Model(groups[0][0]),
            "The footbridge preview ignored the staged replacement or changed a companion.");

        using var copy = catalogue.Copy(rows[groups[0][0]]);
        Check(copy.Scene("mid", copy.Parts("mid").Single())?.Models.Count == 1,
            "An unregistered footbridge draft inherited companions from its source.");
        Console.WriteLine("PASS: all six installed footbridge assets join their authored decks and supports, with staged model and copy coverage.");
    }

    static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
