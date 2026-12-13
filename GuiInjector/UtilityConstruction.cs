using System.Globalization;
using System.Text.Json;

namespace WorldOverhaul.Injector;

internal static class UtilityConstruction
{
    internal static List<RoadPhase> Recipe(DefinitionDraft draft)
    {
        string[] keys = draft.Family switch {
            "heating" => ["HEATING_MODEL"],
            "fences" => ["FENCE_MODEL"],
            "industrial_pipes" => ["INDUSTRIAL_PIPE_MODEL"],
            "electricity" => ["ELECTRICITY_MODEL"],
            "pipes" => ["PRIMARY_MODEL","SECONDARY_MODEL","ALTERNATE_MODEL","PILLAR_MODEL","PORTAL_MODEL","CHANNEL_MODEL"],
            "foot_bridges" => ["PRIMARY_MODEL","SECONDARY_MODEL","PILLAR_MODEL"],
            _ => throw new IOException("Unknown utility family.")
        };
        string catalogue = DefinitionCatalogueReferences.Catalogue(draft.Family,keys[0])!;
        string runtime = Directory.GetParent(draft.Root)!.Parent!.FullName;
        var file = CatalogueFiles.Read(runtime,catalogue).Single();
        if (file.EraSupported) return [];
        var selected = new Dictionary<string,JsonElement>(StringComparer.Ordinal);
        foreach (string key in keys) {
            if (draft.Get(key) is not {Length: > 0} id) {
                if (key == keys[0]) throw new IOException("Select a " + DefinitionDraft.Label(key) + " to calculate construction costs.");
                continue;
            }
            var matches = file.Entries.EnumerateArray().Where(e => CatalogueIdentity.Reference(e)==id &&
                DefinitionCatalogueReferences.MatchesPlacement(e,catalogue,draft.Text)).ToArray();
            if (matches.Length != 1) throw new IOException("Missing or incompatible catalogue entry " + id + ".");
            selected[key] = matches[0];
        }

        // Pipe-end and alternate meshes describe the same line. Charge its pipe
        // recipe once, even when the other roles still point at an earlier model.
        var result = new List<RoadPhase>();
        foreach (var (key, entry) in selected) {
            if (draft.Family=="pipes" && key!="PRIMARY_MODEL" && entry.GetProperty("type").GetString()=="pipe") continue;
            var phases = RoadCatalogue.Phases(entry);
            if ((key == keys[0] || (draft.Family=="foot_bridges" && key=="PILLAR_MODEL")) && phases.Count==0)
                throw new IOException("Missing construction recipe for " + draft.Get(key) + ".");
            foreach (var phase in phases) {
                // Older catalogues store mesh quantities. The registry expects
                // per-metre rates for these families, including both deck and pillars.
                double factor = phase.Basis switch {
                    "FENCE_MESH_QUANTITY" => .15 / Distance("CENTERLINE_SAMPLE_SPACING",2),
                    "BRIDGE_SUPPORT_QUANTITY" => .5 / Span(),
                    "BRIDGE_PILLAR_QUANTITY" => .5 / Distance("PILLAR_DISTANCE",Span()),
                    "NATIVE_SEGMENT_QUANTITY" => 1d / 6,
                    _ => 0
                };
                result.Add(factor==0 ? phase : phase.Scale(factor) with {Basis="SEGMENT_LENGTH"});
            }
        }
        return result;

        double Span() {
            if (selected["PRIMARY_MODEL"].TryGetProperty("dimensions",out var dims) &&
                dims.TryGetProperty("length_m",out var length) && length.TryGetDouble(out double metres) &&
                metres > 0 && double.IsFinite(metres)) return metres;
            throw new IOException("The primary footbridge model needs a positive length in its catalogue.");
        }
        double Distance(string token,double fallback) {
            string? text = draft.Get(token);
            if (text == null) return fallback;
            if (double.TryParse(text,NumberStyles.Float,CultureInfo.InvariantCulture,out double metres)
                && metres > 0 && double.IsFinite(metres)) return metres;
            throw new IOException("Enter a positive " + DefinitionDraft.Label(token) + ".");
        }
    }
}
