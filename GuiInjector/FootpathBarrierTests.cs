using Avalonia.Controls;
using System.Text.RegularExpressions;

namespace WorldOverhaul.Injector;

internal static partial class FootpathEditorTests
{
    private static RoadBarrier CheckBarrierPicker(Window editor, RoadLayoutDraft layout)
    {
        var lane = layout.Lanes.Single();
        var hedge = layout.Catalogue.Barriers.Single(b => b.Name == "Hedge");
        string[] phases = PhaseText(layout.Draft.Text);
        string[] placements = OtherPlacementText(layout.Draft.PreviewText());
        Check(!lane.Divider && Named<Button>(editor, "LaneBarriers0").IsEffectivelyVisible,
            "General footpath lane has no visible Barriers action.");
        foreach (RoadBarrier? selected in new RoadBarrier?[] { hedge, null, hedge })
        {
            ChooseBarrier(editor, selected?.Id ?? "none");
            CheckBarrierPlacement(layout, selected);
            string text = layout.Draft.PreviewText();
            Check(OtherPlacementText(text).SequenceEqual(placements), "Choosing a barrier changed other placements.");
            if (selected == null)
                Check(PhaseText(text).SequenceEqual(phases), "Removing the hedge did not restore the construction recipe.");
        }
        return hedge;
    }

    private static void ChooseBarrier(Window editor, string id, bool rightEdge = false)
    {
        Click(Named<Button>(editor, "LaneBarriers0"));
        var picker = Child<LanePropDialog>(editor);
        var choice = Named<Button>(picker, "LaneBarrierChoice_" + id);
        Click(choice);
        if (rightEdge) Click(Named<Button>(picker, "LaneBarrierPositionRight"));
        var error = Named<TextBlock>(picker, "LaneBarrierError");
        Check(!error.IsVisible, "Barrier preview failed: " + error.Text);
        Click(Named<Button>(picker, "ApplyLaneBarrier"));
        Wait(() => !picker.IsVisible, () => "Barrier picker stayed open: " + error.Text);
    }

    private static void CheckBarrierPlacement(RoadLayoutDraft layout, RoadBarrier? selected, bool rightEdge = false)
    {
        var placement = layout.ReadLaneProp(layout.Lanes.Single(), LanePropKind.Barrier);
        string text = layout.Draft.PreviewText();
        Check(RoadText.Get(text, "SUPPORTS") == RoadLayoutDraft.FootpathAccess
            && RoadText.Get(text, "CROSSING") == RoadLayoutDraft.FootpathAccess, "Barrier edit changed service access.");
        Check(placement?.CatalogueId == selected?.Id && RoadText.Get(text, "BARRIER_MODEL") == selected?.Id,
            "The barrier placement differs from the selected catalogue entry.");
        if (selected != null)
            Check(placement!.Position == (rightEdge ? "RIGHT" : "LEFT") && Math.Abs(placement.Offset - selected.Width / 2) < .00001,
                "The hedge base no longer sits inside the selected edge.");
    }

    private static void CheckDecoratedBarrier(RoadLayoutDraft layout)
    {
        var lane = layout.Lanes.Single();
        string opening = layout.Draft.PreviewText();
        var hedge = layout.Catalogue.Barriers.Single(b => b.Name == "Hedge");
        var placement = layout.CreateLaneProp(lane, LanePropKind.Barrier, hedge.Id);
        layout.ReplaceLaneProp(lane, LanePropKind.Barrier, placement);
        string selected = layout.Draft.PreviewText();
        Check(RoadText.Get(selected, "SUPPORTS") == "PEDESTRIANS"
            && OtherPlacementText(selected).SequenceEqual(OtherPlacementText(opening)),
            "Adding a hedge changed a decorated path's access or authored placements.");
        DefinitionSave.ProjectCostsAsync(layout.Draft, "mid").GetAwaiter().GetResult();
        layout.ReplaceLaneProp(lane, LanePropKind.Barrier, null);
        Check(PhaseText(layout.Draft.PreviewText()).SequenceEqual(PhaseText(opening)),
            "Removing the hedge changed the decorated path's authored recipe.");
    }

    private static string[] PhaseText(string text) =>
        ConstructionResourceEdits.Phases.Matches(text).Select(match => match.Value).ToArray();

    private static string[] OtherPlacementText(string text) =>
        Regex.Matches(text, @"(?ms)^[ \t]*\$(?<kind>LIGHTS|TREE|MESH)[ \t]*\r?\n.*?^[ \t]*\$\k<kind>_ADD\b[^\r\n]*")
            .Where(block => RoadText.Get(block.Value, "BARRIER_MODEL") == null).Select(block => block.Value).ToArray();
}
