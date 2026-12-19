using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using WorldOverhaul.BuildingEditor.Viewport.NativeViewer;

namespace WorldOverhaul.BuildingEditor.Ui;

public sealed partial class EditorWindow
{
    Control _buildingPanel = null!;
    Control _meshesPanel = null!;
    Control _textPanel = null!;
    Control _roadsPanel = null!;
    Control _terrainPanel = null!;
    Border _buildingCard = null!;
    Border _meshesCard = null!;
    Border _textCard = null!;
    Border _roadsCard = null!;
    Border _terrainCard = null!;
    Border? _lightsCard;
    Panel _panelHost = null!;

    /// <summary>The side panel without the old tab strip (2026-09-23): one mode panel per workspace
    /// mode in a shared host, each in one of the launcher's cream cards (UI-R13a-C). The Problems
    /// dock that used to sit under it is gone (the user's request of 2026-09-24: "remove the problems
    /// tab completely"); the problem count lives in the tool bar's badge beside Save instead
    /// (<see cref="BuildProblemsBadge"/>).</summary>
    Grid BuildSidePanel(NativeViewerTerrainPreset island)
    {
        _buildingPanel = BuildBuildingPanel();
        _meshesPanel = BuildMeshesTab();
        _meshesPanel.Name = "MeshesPanel";
        _textPanel = BuildTextTab();
        _textPanel.Name = "TextPanel";
        _roadsPanel = BuildRoutingPanel();
        _terrainPanel = BuildTerrainPanel(island);

        _buildingCard = EditorControls.PanelCard(_buildingPanel);
        _meshesCard = EditorControls.PanelCard(_meshesPanel);
        _textCard = EditorControls.PanelCard(_textPanel);
        _roadsCard = EditorControls.PanelCard(_roadsPanel);
        _terrainCard = EditorControls.PanelCard(_terrainPanel);

        // A single star-cell Grid (not a bare Panel) so the visible mode panel is measured with the
        // host's finite size and stretched to fill it: a bare Panel measures children with an
        // infinite size, and a Grid with no definitions gives each child an Auto-sized cell, so in
        // both cases the BuildingPanel keeps its content height and overflows the host (UI-R9-D).
        _panelHost = new Grid
        {
            Name = "PanelHost",
            RowDefinitions = new RowDefinitions("*"),
            ColumnDefinitions = new ColumnDefinitions("*"),
        };
        _panelHost.Children.Add(_buildingCard);
        _panelHost.Children.Add(_meshesCard);
        _panelHost.Children.Add(_textCard);
        _panelHost.Children.Add(_roadsCard);
        _panelHost.Children.Add(_terrainCard);
        if (_lightCatalogue.Installed)
        {
            if (_lightIcons.Picture("marker") is { } marker) Host.Overlay.SetLampMarker(marker);
            _lights = new WorldLightPanel(_lightCatalogue, _lightIcons, UpdateChrome, mounts =>
            {
                Host.Overlay.SetLampMounts(mounts);
                Host.Overlay.Update(Host.Viewport);
            }, Host.Viewport, _gameRoot, hour => _previewTime.Value = hour);
            _lightsCard = EditorControls.PanelCard(_lights);
            _panelHost.Children.Add(_lightsCard);
        }

        var grid = new Grid
        {
            Name = "SidePanel",
            Background = EditorTheme.WindowBackground,
            Margin = new Thickness(EditorTheme.CardGap),
            RowDefinitions = new RowDefinitions("*"),
        };
        Grid.SetRow(_panelHost, 0);
        grid.Children.Add(_panelHost);
        return grid;
    }

    /// <summary>The panel shared by Building, Connections, Assembly, Construction, Storage and
    /// Effects: cleared out to one firm "Building properties" title band at the top over an empty
    /// body (the user's request of 2026-09-24: "clear out the buildings tab and add a firm 'Building
    /// properties' header at the top of it"). The Outline and the Inspector are still built, so
    /// their refresh, selection and caret logic keeps working, but they are no longer placed on any
    /// panel until the user says what goes under the header.</summary>
    Grid BuildBuildingPanel()
    {
        BuildOutlineTab();
        BuildInspectorTab();

        var header = new Border
        {
            Name = "BuildingPropertiesHeader",
            Background = EditorTheme.Dark,
            Padding = new Thickness(9, 6),
            CornerRadius = new CornerRadius(EditorTheme.CardRadius),
            Child = new TextBlock
            {
                Text = "Building properties",
                Foreground = EditorTheme.DarkText,
                FontSize = 13,
                FontWeight = FontWeight.SemiBold,
            },
        };

        var grid = new Grid
        {
            Name = "BuildingPanel",
            RowDefinitions = new RowDefinitions("Auto,*"),
        };
        Grid.SetRow(header, 0);
        grid.Children.Add(header);
        return grid;
    }

    /// <summary>Exactly one mode panel is visible at a time. The panel and the card it sits in are
    /// switched together, so a hidden mode never leaves an empty card behind and <c>IsVisible</c>
    /// still reads the mode off the named panel.</summary>
    void ShowModePanel(WorkspaceMode mode)
    {
        bool building = mode is WorkspaceMode.Building or WorkspaceMode.Connections
            or WorkspaceMode.Assembly or WorkspaceMode.Construction or WorkspaceMode.Storage or WorkspaceMode.Effects;
        Show(_buildingPanel, _buildingCard, building);
        Show(_meshesPanel, _meshesCard, mode == WorkspaceMode.Mesh);
        Show(_textPanel, _textCard, mode == WorkspaceMode.EditIni);
        Show(_roadsPanel, _roadsCard, mode == WorkspaceMode.Routing);
        Show(_terrainPanel, _terrainCard, mode == WorkspaceMode.Terrain);
        if (_lights != null && _lightsCard != null)
        {
            Show(_lights, _lightsCard, mode == WorkspaceMode.WorldLight);
            _lights.ShowMount();
        }

        static void Show(Control panel, Control card, bool visible)
        {
            panel.IsVisible = visible;
            card.IsVisible = visible;
        }
    }

    /// <summary>Scrolls the Outline to its first row (Building mode's landing position).</summary>
    void ScrollOutlineToTop()
    {
        if (_outlineItems is not { Count: > 0 } items) return;
        try { _outlineList.ScrollIntoView(items[0]); }
        catch (Exception) { /* the list is not realised yet */ }
    }

    static GridSplitter PanelSplitter() => new()
    {
        Height = 4,
        HorizontalAlignment = HorizontalAlignment.Stretch,
        VerticalAlignment = VerticalAlignment.Stretch,
        Background = EditorTheme.PanelBorder,
    };
}
