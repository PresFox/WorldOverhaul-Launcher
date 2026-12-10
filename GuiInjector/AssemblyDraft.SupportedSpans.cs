using WorldOverhaul.BuildingEditor.Formats;
using WorldOverhaul.BuildingEditor.Viewport;

namespace WorldOverhaul.Injector;

internal sealed partial class AssemblyDraft
{
    readonly Dictionary<string, Bounds3> supportedSpanBounds = new(StringComparer.OrdinalIgnoreCase);

    internal bool HasSupportedSpans => Catalogue.Family == "conveyors" ||
        (Catalogue.Family is "heating" or "industrial_pipes" && (string?)Data["category"] == "aboveground");

    internal NativeAssetScene? SupportedSpanScene(string era)
    {
        string? category = (string?)Data["category"];
        bool conveyor = Catalogue.Family == "conveyors";
        if (!HasSupportedSpans) return null;

        var parts = Parts(era);
        AssemblyPart? Find(string role) => parts.FirstOrDefault(part => part.ModelKey == role &&
            Exists(part.Model) && Exists(part.Material));
        if (Find("primary") is not {} primaryPart || Find("secondary") is not {} secondaryPart ||
            Find("pillar") is not {} pillarPart) return null;

        NativeAssetModel Mesh(AssemblyPart part, string id)
        {
            var selection = Selection(era, part)!;
            var tuning = CatalogueMaterialTuning.Records(selection.Appearance, selection.Role);
            return new(id, Resolve(part.Model!), selection.Path, CatalogueMaterialBlocks.ApplyColours(selection.Material, tuning),
                NormalMaps: CatalogueMaterialTuning.NormalMaps(tuning, selection.Material, selection.Path, Folder, Media));
        }

        var primary = Mesh(primaryPart, "span-primary");
        var a = SpanBounds(primary.Model);
        string secondaryPath = Resolve(secondaryPart.Model!);
        var b = SpanBounds(secondaryPath);
        var pillar = Mesh(pillarPart, "span-pillar");
        var p = SpanBounds(pillar.Model);
        // The shipped big heating pipe carries an empty secondary NMF. Its primary
        // still makes a complete supported specimen until a secondary is imported.
        bool hasSecondary = Catalogue.Family != "heating" || !b.IsEmpty;
        if (a.IsEmpty || a.Extent.Z <= 0 || p.IsEmpty || p.Extent.Y <= 0 ||
            (hasSecondary && (b.IsEmpty || b.Extent.Z <= 0)))
            throw new IOException("An elevated span needs length along Z and a pillar with positive height.");

        float shortLength = hasSecondary ? b.Extent.Z : 0f;
        float start = -(a.Extent.Z + shortLength) / 2f, seam = start + a.Extent.Z, end = -start;
        // Native supports for these meshes are authored down from the attachment
        // origin. Keep the cradle above that origin, including the bulk conveyor's.
        // A replacement with its origin at the base attaches at its upper bound.
        float attachmentY = p.Min.Y < 0f ? 0f : p.Max.Y;
        float supportHeight = attachmentY - p.Min.Y;
        bool stretchPillar = conveyor && category != "bulk";
        float scaleY = stretchPillar ? Math.Clamp(a.Extent.Z * .2f, 3f, 6f) / supportHeight : 1f;
        float pillarY = CatalogueModelInfo.PreviewGroundElevation - p.Min.Y * scaleY;
        float courseY = pillarY + attachmentY * scaleY + (conveyor ? .5f : 0f);

        var models = new List<NativeAssetModel> { primary with { Position = new(0, courseY, start - a.Min.Z) } };
        if (hasSecondary)
        {
            var secondary = Mesh(secondaryPart, "span-secondary");
            models.Add(secondary with { Position = new(0, courseY, seam - b.Min.Z) });
        }

        // The aggregate conveyor's girder clears the support at the open tips.
        // Seat terminal supports beneath the run, keeping short replacements
        // supported on the correct side of the joint.
        float startInset = stretchPillar ? Math.Min(p.Extent.Z, a.Extent.Z) * .25f : 0f;
        float endInset = stretchPillar ? Math.Min(p.Extent.Z, shortLength) * .25f : 0f;
        float[] stations = hasSecondary ? [start + startInset, seam, end - endInset] : [start, end];
        // Keep the native pivot when it lies within the model's length.
        float anchorZ = p.Min.Z > 0f || p.Max.Z < 0f ? p.Center.Z : 0f;
        for (int i = 0; i < stations.Length; i++)
            models.Add(pillar with { Id = pillar.Id + "-" + i, Position = new(0, pillarY, stations[i] - anchorZ),
                AxisScale = stretchPillar ? new(1, scaleY, 1) : null });
        return new(models);
    }

    Bounds3 SpanBounds(string path)
    {
        if (supportedSpanBounds.TryGetValue(path, out var cached)) return cached;
        var bounds = NmfReader.Read(path).Bounds;
        if (!bounds.IsEmpty && !float.IsFinite(bounds.Extent.Length()))
            throw new IOException("Span model needs finite bounds: " + Path.GetFileName(path));
        return supportedSpanBounds[path] = bounds;
    }
}
