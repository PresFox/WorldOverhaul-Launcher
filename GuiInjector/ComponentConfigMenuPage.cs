using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace WorldOverhaul.Injector;

public sealed partial class MainWindow
{
    private const string ComponentConfigPrefix = "mod_config_";
    private const string OtherComponentsRoute = "other_components";
    private sealed record SidebarComponent(string Id, string Route, string Label, InstalledComponentEntry? Installed,
        ComponentCardInfo? Card)
    {
        internal bool Registered => Installed?.Enabled.HasValue == true;
        internal bool Enabled => Installed?.Enabled == true;
        internal bool IsOther => Route is not ("core" or "infrastructure");
        internal string Status => Enabled ? "Enabled" : "Disabled";
    }
    private readonly List<SidebarComponent> componentConfigRoutes = [];
    private IEnumerable<SidebarComponent> OtherComponents => componentConfigRoutes.Where(c => c.IsOther);
    private readonly Dictionary<string, InstalledComponentEntry> installedComponents = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> componentMenuIds = new(StringComparer.OrdinalIgnoreCase);

    private void RefreshComponentConfigMenus()
    {
        menu.RemoveAll(entry => entry.Id.StartsWith(ComponentConfigPrefix, StringComparison.Ordinal));
        componentConfigRoutes.Clear();
        installedComponents.Clear();
        componentMenuIds.Clear();
        var listedIds = SidebarComponentIds.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var inventory = InstalledComponents.Read(RuntimeRoot);
        foreach (var component in inventory.Entries) installedComponents.Add(component.Id, component);
        var cards = new Dictionary<string, ComponentCardInfo>(StringComparer.OrdinalIgnoreCase);
        foreach (string id in listedIds) {
            var card = ComponentCardInfo.TryRead(RuntimeRoot, id, installedComponents.GetValueOrDefault(id)?.RelativeBinary,
                ex => log.WriteException("Ignoring invalid worldOverhaul.ini for " + id, ex));
            if (card != null) cards.Add(id, card);
        }
        var snapshot = ComponentConfigMenus.Read(RuntimeRoot, cards);
        string warning = string.Join(Environment.NewLine, new[] { inventory.Warning, snapshot.Warning }.Where(w => w != null));
        if (warning.Length != 0) log.Write("Components: " + warning);
        foreach (string id in listedIds.Union(installedComponents.Keys, StringComparer.OrdinalIgnoreCase)) {
            installedComponents.TryGetValue(id, out var installed);
            cards.TryGetValue(id, out var card);
            var descriptor = installed?.Enabled.HasValue == true
                ? snapshot.Entries.FirstOrDefault(x => x.ComponentId.Equals(id, StringComparison.OrdinalIgnoreCase)) : null;
            if (descriptor != null) componentMenuIds.Add(id);
            string label = card?.Name ?? (InstalledComponents.KnownKind(id) != null ? InstalledComponents.Label(id) : descriptor?.Label ?? InstalledComponents.Label(id));
            string route = ComponentConfigPrefix + id;
            string key = id.ToLowerInvariant();
            if (key is "core" or "infrastructure") {
                if (descriptor != null) menu.Add(new(route, key, label));
                route = key;
            } else {
                menu.Add(new(route, listedIds.Contains(id) ? OtherComponentsRoute : "root", label));
            }
            if (listedIds.Contains(id)) componentConfigRoutes.Add(new(id,route,label,installed,card));
        }
    }

    private void OtherComponentsPage()
    {
        if (!OtherComponents.Any()) {
            page.Children.Add(Text(SidebarComponentIds.Count == 0
                ? "The component catalogue is unavailable. Try Resync from Home."
                : "This branch has no other components."));
            return;
        }
        page.Children.Add(Text("Changes apply the next time you start the game.", true));
        var cards = OtherComponents.OrderBy(c => InstalledComponents.Priority(c.Id))
            .ThenBy(c => c.Label, StringComparer.OrdinalIgnoreCase).ThenBy(c => c.Id, StringComparer.OrdinalIgnoreCase)
            .Select(OtherComponentCard);
        page.Children.Add(ComponentActionGrid(cards));
    }

    private Border OtherComponentCard(SidebarComponent component)
    {
        var content = new Grid { RowDefinitions = new("*,Auto"), RowSpacing = 16 };
        var header = new Grid { ColumnDefinitions = new("Auto,*"), ColumnSpacing = 16 };
        header.Children.Add(ComponentLogo(component.Id, component.Card?.Icon));
        var details = new StackPanel { Spacing = 4, VerticalAlignment = VerticalAlignment.Top };
        var title = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 8 };
        title.Children.Add(new TextBlock { Text = component.Label, FontSize = 20, FontWeight = FontWeight.SemiBold,
            TextWrapping = TextWrapping.Wrap, Foreground = Brush.Parse("#252B26"), VerticalAlignment = VerticalAlignment.Center });
        details.Children.Add(title);
        details.Children.Add(new TextBlock { Name = "OtherComponentStatus_" + component.Id, Text = component.Status,
            FontSize = 14, FontWeight = FontWeight.SemiBold, Foreground = Brush.Parse(component.Enabled ? "#376331" : "#726351") });
        if (component.Card is { Description.Length: > 0 } info) details.Children.Add(Text(info.Description));
        if (!component.Registered)
            details.Children.Add(Text(component.Installed == null ? "Component DLL missing." : "Component is not registered.", true));
        var toggle = ComponentActivationToggle(component, details);
        Grid.SetColumn(toggle, 1);
        title.Children.Add(toggle);
        Grid.SetColumn(details, 1);
        header.Children.Add(details);
        content.Children.Add(header);

        var actions = new List<Button>();
        if (ComponentPageButton(component) is { } viewPage) actions.Add(viewPage);
        if (component.Registered && componentMenuIds.Contains(component.Id)) {
            var settings = EditorActionButton("Settings", () => Navigate(component.Route), "configurationAction");
            settings.Name = "OpenOtherComponent_" + component.Id;
            Avalonia.Automation.AutomationProperties.SetName(settings, component.Label + " settings");
            actions.Add(settings);
        }
        foreach (var button in actions) {
            button.MinHeight = 40;
            button.HorizontalContentAlignment = HorizontalAlignment.Center;
        }
        if (actions.Count > 0) {
            var buttons = ComponentActionGrid(actions, actions.Count);
            Grid.SetRow(buttons, 1);
            content.Children.Add(buttons);
        }
        var card = ComponentSettingsRow(content);
        card.Name = "OtherComponentCard_" + component.Id;
        card.Padding = new(18);
        return card;
    }

    private Button? ComponentPageButton(SidebarComponent component)
    {
        if (component.Card?.Page is not { } uri) return null;
        var button = new Button { Name = "ComponentPage_" + component.Id, Content = "View page",
            Classes = { "editorAction", "secondaryAction" } };
        ToolTip.SetTip(button, uri.OriginalString);
        Avalonia.Automation.AutomationProperties.SetName(button, "View page for " + component.Label);
        button.Click += async (_, _) => {
            if (busy || !button.IsEnabled) return;
            button.IsEnabled = false;
            try {
                if (!await Launcher.LaunchUriAsync(uri))
                    throw new IOException("The browser could not open " + uri.OriginalString);
            } catch (Exception ex) {
                if (lifetime.IsCancellationRequested) return;
                log.WriteException("Cannot open component page for " + component.Id, ex);
                if (currentPage == OtherComponentsRoute) DisplayStatus($"Cannot open the page for {component.Label}. {ex.Message}");
            } finally {
                button.IsEnabled = true;
            }
        };
        return button;
    }

    private Image ComponentLogo(string componentId, string? icon)
    {
        var image = new Image { Name = "ComponentLogo_" + componentId, Width = 96, Height = 96,
            Stretch = Stretch.Uniform, Source = sidebarLogo, VerticalAlignment = VerticalAlignment.Center };
        string id = componentId.ToLowerInvariant();
        string[] candidates = [icon ?? "", $"vfx/{id}/{id}.png", $"vfx/{id}/{id}_icon.png",
            $"vfx/{id}/logo.png", $"vfx/{id}/worldoverhaulicon.png"];
        foreach (string file in candidates.Distinct(StringComparer.OrdinalIgnoreCase)) {
            if (file.Length == 0) continue;
            try {
                string path = PackagePaths.Resolve(RuntimeRoot, file);
                if (!File.Exists(path)) continue;
                var bitmap = LoadToolPreview(path);
                infrastructureIcons.Add(bitmap);
                image.Source = bitmap;
                break;
            } catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or NotSupportedException) {
                log.WriteException("Cannot read component logo for " + id, ex);
            }
        }
        return image;
    }

    private void MissingComponentPage(SidebarComponent component)
    {
        page.Children.Add(SettingsBackButton(component.IsOther ? OtherComponentsRoute : "home"));
        page.Children.Add(new TextBlock { Text=component.Label, Classes={ "heading" } });
        page.Children.Add(new TextBlock { Name="ComponentConfigUnavailable", TextWrapping=TextWrapping.Wrap,
            Text=component.Installed == null ? "The component’s registered DLL is missing or the component is not installed."
                : "This DLL is present without an active component registration." });
    }

    private Button? ComponentSettingsAction(string kind)
    {
        var component = installedComponents.Values.FirstOrDefault(x => InstalledComponents.KnownKind(x.Id) == kind);
        if (component != null && componentMenuIds.Contains(component.Id)) {
            var button=EditorActionButton("Component settings", () => Navigate(ComponentConfigPrefix + component.Id));
            button.Classes.Add("configurationAction");
            button.MinHeight=46;button.FontSize=13;button.Padding=new(10,8);
            button.HorizontalAlignment=Avalonia.Layout.HorizontalAlignment.Stretch;
            button.Content=new TextBlock {Text="Component settings",TextWrapping=TextWrapping.Wrap};
            return button;
        }
        return null;
    }

    private void ComponentConfigPage(MenuEntry entry)
    {
        string runtime = RuntimeRoot, branch = injectorConfig.Settings.ReleaseBranch;
        string route = entry.Id;
        string componentId = route[ComponentConfigPrefix.Length..];
        string returnPage = entry.Parent == "root" ? "home" : entry.Parent;
        bool hasMenu = componentMenuIds.Contains(componentId);
        installedComponents.TryGetValue(componentId, out var installed);
        if (!hasMenu && installed != null && InstalledComponents.KnownKind(componentId) == "diagnostics") {
            page.Children.Add(new TextBlock { Text = installed.Label, Classes = { "heading" } });
            DiagnosticsSettings(returnPage);
            return;
        }
        page.Children.Add(SettingsBackButton(returnPage));
        if (!hasMenu && installed != null) {
            page.Children.Add(new TextBlock { Text = installed.Label, Classes = { "heading" } });
            page.Children.Add(new TextBlock { Name = "ComponentConfigUnavailable", TextWrapping = TextWrapping.Wrap,
                Text = "No settings are available for this component yet." });
            if (installed.Enabled == false) page.Children.Add(Text("This component is disabled.", true));
            return;
        }
        try {
            var session = ComponentConfigMenus.Open(runtime, componentId,
                useCard: OtherComponents.Any(c => c.Id.Equals(componentId, StringComparison.OrdinalIgnoreCase)));
            if (!session.Document.Descriptor.Items.Any(item => item.Kind == "HEADER"))
                page.Children.Add(new TextBlock { Text = session.Entry.Label, Classes = { "heading" } });
            page.Children.Add(Text("Changes save automatically and apply on the next game launch.", true));
            if (!session.Entry.Enabled)
                page.Children.Add(Text("This component is disabled. Saving its settings does not enable it.", true));
            var view = new ModConfigPageView(session.Document, saveDocument: () => {
                if (busy) throw new IOException("Wait for installation preparation to finish before saving settings.");
                if (!string.Equals(RuntimeRoot, runtime, StringComparison.OrdinalIgnoreCase) ||
                    !string.Equals(injectorConfig.Settings.ReleaseBranch, branch, StringComparison.OrdinalIgnoreCase))
                    throw new IOException("The selected installation or branch changed. Reopen this page before saving.");
                using var lease = RequiredPreparation.Acquire(runtime);
                session.Save();
                SetStatus("Settings saved. Changes apply on the next game launch.");
            }, scrollContent: false);
            TrackSettingsAutosave(view.Autosave);
            EditorFooter(true);
            page.Children.Add(view);
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or NotSupportedException) {
            log.WriteException("Component configuration page unavailable: " + componentId, error);
            page.Children.Add(new TextBlock { Text = "Configuration page unavailable", Classes = { "heading" } });
            page.Children.Add(new TextBlock { Name = "ComponentConfigMenuError", Text = error.Message,
                TextWrapping = TextWrapping.Wrap, Foreground = Brushes.DarkRed });
            page.Children.Add(StyleLauncherAction(ActionButton("Reload page", () => Navigate(route)), "launcherOperation"));
        }
    }

    private ToggleSwitch ComponentActivationToggle(SidebarComponent component, StackPanel details)
    {
        string runtime = RuntimeRoot, branch = injectorConfig.Settings.ReleaseBranch;
        var toggle = new ToggleSwitch { Name = "ComponentEnabled_" + component.Id, IsChecked = component.Enabled,
            IsEnabled = false, OnContent = null, OffContent = null, MinWidth = 0, MinHeight = 28, Padding = new(0),
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top };
        toggle.Resources["ToggleSwitchFillOn"] = Brush.Parse("#306849");
        Avalonia.Automation.AutomationProperties.SetName(toggle, "Enable " + component.Label);
        if (!component.Registered) return toggle;
        var message = new TextBlock { Name = "ComponentSwitchStatus_" + component.Id, TextWrapping = TextWrapping.Wrap,
            IsVisible = false, Foreground = Brushes.DarkRed };
        details.Children.Add(message);
        void ShowError(Exception error) {
            message.Text = error.Message;
            message.IsVisible = true;
            log.WriteException("Cannot change component activation for " + component.Id, error);
        }
        try {
            var session = ComponentSwitches.OpenOptional(runtime, component.Id, SidebarComponentIds);
            if (session.Enabled != component.Enabled)
                throw new IOException("The component registration changed. Reopen Other.");
            toggle.IsEnabled = !busy;
            toggle.IsCheckedChanged += (_, _) => {
                bool enabled = toggle.IsChecked == true;
                if (enabled == component.Enabled) return;
                try {
                    if (busy) throw new IOException("Wait for installation preparation to finish before changing this component.");
                    if (!string.Equals(runtime, RuntimeRoot, StringComparison.OrdinalIgnoreCase) ||
                        !string.Equals(branch, injectorConfig.Settings.ReleaseBranch, StringComparison.OrdinalIgnoreCase) ||
                        !SidebarComponentIds.Contains(component.Id, StringComparer.OrdinalIgnoreCase))
                        throw new IOException("The selected installation or branch changed. Reopen this page.");
                    if (definitionDirty?.Invoke() == true) {
                        toggle.IsChecked = component.Enabled;
                        return;
                    }
                    using (RequiredPreparation.Acquire(runtime))
                        session.Save(enabled);
                } catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or NotSupportedException) {
                    toggle.IsChecked = component.Enabled;
                    ShowError(ex);
                    return;
                }
                // Every card holds a snapshot of the same registry. Refresh all of them after a write.
                BuildNavigation();
                SetStatus(component.Label + (session.Enabled ? " enabled" : " disabled") + " for the next game launch.");
            };
        } catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or NotSupportedException) {
            ShowError(ex);
        }
        return toggle;
    }
}
