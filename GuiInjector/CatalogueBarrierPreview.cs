using Avalonia.Controls;
using System.Text.Json;

namespace WorldOverhaul.Injector;

/// <summary>Shows how authored barrier sections meet at the spacing used by the road editor.</summary>
internal sealed class CatalogueBarrierPreview : StackPanel
{
    readonly RoadAssetModelViewer viewer;
    readonly ComboBox sections = new() { Name = "BarrierPreviewSections", ItemsSource = new[] { 1, 3, 5 }, SelectedIndex = 0 };
    readonly TextBlock length = new() { Name = "BarrierPreviewLength" };
    float spacing;

    internal CatalogueBarrierPreview(RoadAssetModelViewer viewer)
    {
        this.viewer = viewer;
        Spacing = 5;
        Children.Add(CatalogueEditorFields.Field("Barrier sections in preview",sections));
        Children.Add(length);
        sections.SelectionChanged += (_, _) => RenderRun();
    }

    internal void UpdateModel(RoadContentDraft draft)
    {
        var source = draft.AssetSource;
        bool originalModel = source?.Data["model"] is {} model &&
            string.Equals(draft.ModelPath, Configuration.Within(source.Folder, model.GetValue<string>()), StringComparison.OrdinalIgnoreCase);
        spacing = originalModel && source!.Data["dimensions"]?["length_m"] is {} authoredLength
            ? authoredLength.Deserialize<float>() : viewer.ModelLength;
        sections.IsEnabled = spacing > 0;
        CatalogueModelHelp.DisabledReason(sections,sections.IsEnabled ? null : "Choose a model with a repeat distance to preview several sections.");
        length.Text = spacing > 0 ? $"Road placement repeats every {spacing:0.###} m." : "Choose a model to see its repeat distance.";
        RenderRun();
    }

    void RenderRun() => viewer.SetPreviewRun(sections.SelectedItem is int count ? count : 1, spacing);
}
