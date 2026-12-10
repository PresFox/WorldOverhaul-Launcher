using Avalonia.Controls;
using Avalonia.Media;

namespace WorldOverhaul.Injector;

public sealed partial class MainWindow
{
    private const string ComponentConfigPrefix = "mod_config_";
    private const string DronecamMenuRoute = ComponentConfigPrefix + "dronecam.menu";
    private sealed record SidebarComponent(string Id, string Route, string Label, InstalledComponentEntry? Installed)
    {
        internal bool Registered => Installed?.Enabled.HasValue == true;
        internal bool Enabled => Installed?.Enabled == true;
    }
    private readonly List<SidebarComponent> componentConfigRoutes = [];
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
        var snapshot = ComponentConfigMenus.Read(RuntimeRoot);
        string warning = string.Join(Environment.NewLine, new[] { inventory.Warning, snapshot.Warning }.Where(w => w != null));
        if (warning.Length != 0) log.Write("Components: " + warning);
        foreach (var component in inventory.Entries) installedComponents.Add(component.Id, component);
        foreach (string id in listedIds.Union(installedComponents.Keys, StringComparer.OrdinalIgnoreCase)) {
            installedComponents.TryGetValue(id, out var installed);
            var descriptor = installed?.Enabled.HasValue == true
                ? snapshot.Entries.FirstOrDefault(x => x.ComponentId.Equals(id, StringComparison.OrdinalIgnoreCase)) : null;
            if (descriptor != null) componentMenuIds.Add(id);
            string label = InstalledComponents.KnownKind(id) != null ? InstalledComponents.Label(id) : descriptor?.Label ?? InstalledComponents.Label(id);
            string route = ComponentConfigPrefix + id;
            string key = id.ToLowerInvariant();
            if (key is "core" or "infrastructure") {
                if (descriptor != null) menu.Add(new(route, key, label));
                route = key;
            } else {
                menu.Add(new(route, "root", label));
                if (key == "dronecam" && descriptor != null)
                    menu.Add(new(DronecamMenuRoute, route, "Additional settings"));
            }
            if (listedIds.Contains(id)) componentConfigRoutes.Add(new(id,route,label,installed));
        }
    }

    private void MissingComponentPage(SidebarComponent component)
    {
        page.Children.Add(SettingsBackButton("home"));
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

    private void ComponentConfigPage(string componentId, bool descriptorOnly = false)
    {
        string runtime = RuntimeRoot, branch = injectorConfig.Settings.ReleaseBranch;
        string route = descriptorOnly ? DronecamMenuRoute : ComponentConfigPrefix + componentId;
        string? parent = menu.FirstOrDefault(entry => entry.Id == route)?.Parent;
        string returnPage = descriptorOnly ? ComponentConfigPrefix + componentId
            : parent is "core" or "infrastructure" ? parent : "home";
        bool hasMenu = componentMenuIds.Contains(componentId);
        installedComponents.TryGetValue(componentId, out var installed);
        if (!hasMenu && installed != null && InstalledComponents.KnownKind(componentId) == "diagnostics") {
            page.Children.Add(new TextBlock { Text = installed.Label, Classes = { "heading" } });
            DiagnosticsSettings(returnPage);
            return;
        }
        page.Children.Add(SettingsBackButton(returnPage));
        if (!descriptorOnly && installed != null && componentId.Equals("dronecam", StringComparison.OrdinalIgnoreCase)) {
            page.Children.Add(new TextBlock { Text = installed.Label, Classes = { "heading" } });
            OptionalComponentSwitch(componentId, installed.Label);
            var playerSettings = new StackPanel();
            var guidanceCard = Panel(playerSettings);
            UiAudience.SetMinimumMode(guidanceCard, LauncherMode.Player);
            page.Children.Add(guidanceCard);
            CurrentSettingsPage("dronecam/settings.ini", [
                new CurrentField("", "General settings", GroupName:"DronecamGeneralSettings"),
                new CurrentField("tutorials", "Enable tutorials", Choices:["1","0"], Accept:value => value is "1" or "0", DefaultValue:"1", InlineComments:false,
                    Help:"Show step-by-step lessons when you first build a camera route, edit waypoints or record a film."),
                new CurrentField("hints", "Enable hints", Choices:["1","0"], Accept:value => value is "1" or "0", DefaultValue:"1", InlineComments:false,
                    Help:"Show short tips while you place waypoints or preview a camera route.")
            ], target:playerSettings, showDefaults:false, allowMissing:true, firstOccurrenceWins:true);
            if (hasMenu) {
                var additional = EditorActionButton("Additional component settings", () => Navigate(DronecamMenuRoute), "configurationAction");
                additional.Name = "OpenDronecamMenu";
                page.Children.Add(additional);
            }
            return;
        }
        if (!hasMenu && installed != null) {
            page.Children.Add(new TextBlock { Text = installed.Label, Classes = { "heading" } });
            page.Children.Add(new TextBlock { Name = "ComponentConfigUnavailable", TextWrapping = TextWrapping.Wrap,
                Text = "No settings are available for this component yet." });
            if (installed.Enabled == false) page.Children.Add(Text("This component is disabled.", true));
            return;
        }
        try {
            var session = ComponentConfigMenus.Open(runtime, componentId);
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

    private void OptionalComponentSwitch(string componentId, string label)
    {
        string runtime=RuntimeRoot,branch=injectorConfig.Settings.ReleaseBranch;
        var message=new TextBlock {Name="ComponentSwitchStatus",Text="Changes apply on the next game launch.",TextWrapping=TextWrapping.Wrap};
        var toggle=new ToggleSwitch {Name="ComponentEnabled_"+componentId,OnContent="Enabled",OffContent="Disabled",IsEnabled=false};
        Avalonia.Automation.AutomationProperties.SetName(toggle,"Enable "+label);
        page.Children.Add(Panel(toggle));page.Children.Add(message);
        try {
            var session=ComponentSwitches.OpenOptional(runtime,componentId);
            toggle.IsChecked=session.Enabled;toggle.IsEnabled=!busy;
            bool reverting=false;
            toggle.IsCheckedChanged+=(_,_)=>{
                if(reverting)return;
                try {
                    if(busy)throw new IOException("Wait for installation preparation to finish before changing this component.");
                    if(!string.Equals(runtime,RuntimeRoot,StringComparison.OrdinalIgnoreCase)||!string.Equals(branch,injectorConfig.Settings.ReleaseBranch,StringComparison.OrdinalIgnoreCase))
                        throw new IOException("The selected installation or branch changed. Reopen this page.");
                    using var lease=RequiredPreparation.Acquire(runtime);
                    session.Save(toggle.IsChecked==true);
                    BuildNavigation();
                    message.Text=label+(session.Enabled?" enabled":" disabled")+" for the next game launch.";
                    message.Foreground=Brushes.DarkGreen;
                } catch(Exception ex) when(ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or NotSupportedException) {
                    reverting=true;toggle.IsChecked=session.Enabled;reverting=false;
                    message.Text=ex.Message;message.Foreground=Brushes.DarkRed;log.WriteException("Component switch not saved",ex);
                }
            };
        } catch(Exception ex) when(ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or NotSupportedException) {
            message.Text=ex.Message;message.Foreground=Brushes.DarkRed;log.WriteException("Component switch unavailable",ex);
        }
    }
}
