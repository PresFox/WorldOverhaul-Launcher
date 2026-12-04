using Avalonia.Controls;
using Avalonia.Media;

namespace WorldOverhaul.Injector;

public sealed partial class MainWindow
{
    private const string ComponentConfigPrefix = "mod_config_";
    private readonly List<(string Id, string Label)> componentConfigRoutes = [];
    private readonly Dictionary<string, InstalledComponentEntry> installedComponents = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> componentMenuIds = new(StringComparer.OrdinalIgnoreCase);

    private void RefreshComponentConfigMenus()
    {
        menu.RemoveAll(entry => entry.Id.StartsWith(ComponentConfigPrefix, StringComparison.Ordinal));
        componentConfigRoutes.Clear();
        installedComponents.Clear();
        componentMenuIds.Clear();
        var inventory = InstalledComponents.Read(RuntimeRoot);
        var snapshot = ComponentConfigMenus.Read(RuntimeRoot, injectorConfig.Settings.ReleaseBranch);
        string warning = string.Join(Environment.NewLine, new[] { inventory.Warning, snapshot.Warning }.Where(w => w != null));
        if (warning.Length != 0) log.Write("Components: " + warning);
        foreach (var entry in inventory.Entries) {
            installedComponents.Add(entry.Id, entry);
            var descriptor = snapshot.Entries.FirstOrDefault(x => x.ComponentId.Equals(entry.Id, StringComparison.OrdinalIgnoreCase));
            if (descriptor != null) componentMenuIds.Add(entry.Id);
            string? kind = InstalledComponents.KnownKind(entry.Id);
            string label = kind != null ? entry.Label : descriptor?.Label ?? entry.Label;
            string route = ComponentConfigPrefix + entry.Id;
            if (kind is "core" or "infrastructure") {
                componentConfigRoutes.Add((kind, label));
                if (descriptor != null) menu.Add(new(route, kind, label));
            } else {
                menu.Add(new(route, "root", label));
                componentConfigRoutes.Add((route, label));
            }
        }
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

    private void ComponentConfigPage(string componentId)
    {
        string runtime = RuntimeRoot, branch = injectorConfig.Settings.ReleaseBranch;
        string route = ComponentConfigPrefix + componentId;
        string? parent = menu.FirstOrDefault(entry => entry.Id == route)?.Parent;
        string returnPage = parent is "core" or "infrastructure" ? parent : "home";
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
            if (InstalledComponents.KnownKind(componentId) == "dronecam" && branch.Equals("experimental", StringComparison.OrdinalIgnoreCase)) {
                OptionalComponentSwitch(componentId, installed.Label);
                return;
            }
            page.Children.Add(new TextBlock { Name = "ComponentConfigUnavailable", TextWrapping = TextWrapping.Wrap,
                Text = branch.Equals("experimental", StringComparison.OrdinalIgnoreCase)
                    ? "No settings are available for this component yet."
                    : "This component is installed in bin-exp. Its configuration page is available on the Experimental branch when supplied by the component." });
            if (installed.Enabled == false) page.Children.Add(Text("This component is disabled.", true));
            return;
        }
        try {
            var session = ComponentConfigMenus.Open(runtime, branch, componentId);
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
            var session=ComponentSwitches.OpenExperimental(runtime,branch,componentId);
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
