using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

namespace WorldOverhaul.Injector;

public sealed partial class MainWindow
{
    private readonly List<Bitmap> workshopPreviews = [];
    private string workshopCategory = "all", workshopSearch = "";
    private bool workshopRefreshed;
    private int workshopPage;
    internal const int WorkshopPageSize = 50;
    private SteamResult? indexedInventory, indexingInventory;
    private async Task IndexWorkshop(SteamResult snapshot)
    {
        try {
            var index = await Task.Run(() => WorkshopCatalogue.Read(snapshot,details: false));
            if (!ReferenceEquals(inventory,snapshot) || lifetime.IsCancellationRequested) return;
            indexedInventory = snapshot; workshopIndex = index;
            if (currentPage == "workshop") Navigate("workshop");
        } catch (Exception ex) { if (!lifetime.IsCancellationRequested) SetStatus("Workshop metadata could not be read: " + ex.Message); }
        finally { if (ReferenceEquals(indexingInventory,snapshot)) indexingInventory = null; }
    }
    private List<WorkshopMod>? workshopIndex;
    private CancellationTokenSource? previewCancellation;
    private static readonly SemaphoreSlim previewSlots = new(4);
    private async Task LoadPreview(Border target, WorkshopMod mod, CancellationToken token)
    {
        Bitmap? bitmap = null;
        try {
            await previewSlots.WaitAsync(token);
            try {
                bitmap = await Task.Run(() => {
                    token.ThrowIfCancellationRequested();
                    if (mod.PreviewPath == null) return null;
                    if (new FileInfo(mod.PreviewPath).Length > 16 * 1024 * 1024) return null;
                    using var input = File.OpenRead(mod.PreviewPath);
                    return Bitmap.DecodeToWidth(input,256);
                },token);
            } finally { previewSlots.Release(); }
            if (token.IsCancellationRequested) { bitmap?.Dispose(); return; }
            if (bitmap != null) { workshopPreviews.Add(bitmap); target.Child = new Image { Source = bitmap, Stretch = Stretch.Uniform }; }
        } catch (OperationCanceledException) { bitmap?.Dispose(); }
        catch (Exception ex) { bitmap?.Dispose(); if (!token.IsCancellationRequested) log.Write($"Preview unavailable for {mod.Item.Id}: {ex.Message}"); }
    }
    private void DisposeWorkshopPreviews() { previewCancellation?.Cancel(); previewCancellation?.Dispose(); previewCancellation = null; foreach (var bitmap in workshopPreviews) bitmap.Dispose(); workshopPreviews.Clear(); }

    private async Task RefreshWorkshop()
    {
        await RunOperation(async () =>
        {
            SetStatus("Reading Steam subscriptions and local Workshop metadata…");
            string selectedRoot = gameRoot, selectedRuntime = RuntimeRoot;
            var result = await SteamInventory.QueryIsolated(selectedRoot,lifetime.Token,injectorConfig.Settings.SteamTimeoutSeconds);
            await Task.Run(() => WorkshopCatalogue.Cache(selectedRuntime,result));
            if (gameRoot != selectedRoot) return;
            inventory = result; workshopRefreshed = true;
            SetStatus($"Steam connected · {result.Items.Count} subscribed items. Names and categories read from local files.");
            if (!SelfTests.SuppressRemoteFeeds) await PrepareInstallation();
            if (currentPage is "workshop" or "components") Navigate(currentPage);
        });
    }

    private void Workshop()
    {
        page.Spacing = 9;
        var toolbar = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 12 };
        var search = new TextBox { Watermark = "Search mods by name or Workshop ID…", Text = workshopSearch };
        Avalonia.Automation.AutomationProperties.SetName(search,"Search Workshop mods");
        toolbar.Children.Add(search);
        var refresh = StyleLauncherAction(AsyncButton("Refresh", RefreshWorkshop), "launcherOperation"); Grid.SetColumn(refresh,1); toolbar.Children.Add(refresh); page.Children.Add(toolbar);
        var summary = Text(inventory == null ? (injectorConfig.Settings.SteamAutoRefresh ? "Loading subscribed mods…" : "Automatic refresh is off. Press Refresh to read Steam subscriptions.") : (workshopRefreshed ? "Steam subscriptions" : "Last subscription snapshot") + " · metadata read from installed folders",true);
        if (inventory == null) page.Children.Add(summary);
        if (!ReferenceEquals(indexedInventory,inventory) || workshopIndex == null) {
            if (inventory is { Items.Count: > WorkshopPageSize }) {
                summary.Text = "Indexing installed mod names and categories…";
                if (!page.Children.Contains(summary)) page.Children.Add(summary);
                if (!ReferenceEquals(indexingInventory,inventory)) { indexingInventory = inventory; _ = IndexWorkshop(inventory); }
                return;
            }
            indexedInventory = inventory;
            workshopIndex = inventory == null ? [] : WorkshopCatalogue.Read(inventory,details: false);
        }
        var mods = workshopIndex.Select(m => injectorConfig.Settings.IncompatibleWorkshopIds.Contains(m.Item.Id)
            ? m with { IncompatibilityReason = "Incompatible with World Overhaul." } : m).ToList();
        string configPath = Configuration.Within(ConfigRoot,"workshopmanager/workshop_manager.ini");
        string? original = File.Exists(configPath) ? File.ReadAllText(configPath) : null;
        HashSet<ulong> enabled = [], requiredPolicy = []; bool filterEnabled = false, loadWip = false; string? configError = null;
        try { var config = Configuration.ReadWorkshop(original ?? ""); enabled = config.Ids.ToHashSet(); filterEnabled = config.Enabled; loadWip = config.LoadWorkshopWip; requiredPolicy = config.RequiredContentIds; }
        catch (Exception ex) { configError = ex.Message; }
        bool IsRequired(WorkshopMod mod) => injectorConfig.Settings.RequiredWorkshopMods.ContainsKey(mod.Item.Id);
        // Preserve prior explicit selections. Newly discovered IDs are absent, hence disabled.
        var count = Text("",true); page.Children.Add(count);
        var categoryDefs = new List<(string Id,string Label)> { ("all","All") };
        categoryDefs.AddRange(WorkshopCatalogue.Categories.Select(c => (c.Id,c.Label)));
        if (mods.Any(m => m.Category == "uncategorized")) categoryDefs.Add(("uncategorized","Uncategorized"));
        categoryDefs.Add(("incompatible","Incompatible"));
        if (!categoryDefs.Any(c => c.Id == workshopCategory)) workshopCategory = "all";
        var tabs = new TabControl { ItemsPanel = new FuncTemplate<Panel?>(() => new WrapPanel { Orientation = Orientation.Horizontal }), Margin = new(0,0,0,4) };
        var tabItems = categoryDefs.Select(c => new TabItem { Header = c.Label, Tag = c.Id, Padding = new(9,7), FontSize = 12 }).ToArray();
        foreach (var tab in tabItems) tabs.Items.Add(tab);
        tabs.SelectedIndex = categoryDefs.FindIndex(c => c.Id == workshopCategory);
        page.Children.Add(new Border { Background = Brush.Parse("#DDD3BE"), BorderBrush = Brush.Parse("#B9A984"), BorderThickness = new(1), Padding = new(6), Child = tabs });
        bool updatingMaster = false;
        var master = new ToggleSwitch { Name = "WorkshopSelectionToggle", OnContent = "Enable all", OffContent = "Enable all", HorizontalAlignment = HorizontalAlignment.Right, Margin = new(12) };
        Avalonia.Automation.AutomationProperties.SetName(master,"Enable all matching mods");
        page.Children.Add(master);
        var rows = new StackPanel { Spacing = 10 }; page.Children.Add(rows);
        var pager = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Margin = new(0,12,0,24) };
        var range = Text("",true);
        var previous = new Button { Content = "Previous", Classes = { "launcherAction" } };
        var next = new Button { Content = "Next", Classes = { "launcherAction" } };
        previous.Click += (_,_) => { workshopPage--; Render(); };
        next.Click += (_,_) => { workshopPage++; Render(); };
        pager.Children.Add(previous); pager.Children.Add(range); pager.Children.Add(next); page.Children.Add(pager);
        WorkshopMod[] Selection() => mods.Where(m => m.Matches(workshopSearch.Trim()) && InCategory(m,workshopCategory) && !IsRequired(m) && m.CanEnable).ToArray();
        void UpdateMaster()
        {
            var selected = Selection();
            updatingMaster = true;
            master.IsEnabled = configError == null && selected.Length > 0;
            master.IsChecked = selected.Length > 0 && selected.All(m => enabled.Contains(m.Item.Id));
            updatingMaster = false;
        }
        master.IsCheckedChanged += (_,_) => {
            if (updatingMaster) return;
            try {
                if (busy || configError != null) throw new IOException("Wait for preparation and a valid whitelist before changing mods.");
                bool enable = master.IsChecked == true;
                var selected = Selection();
                var updated = new HashSet<ulong>(enabled);
                foreach (var mod in selected) { if (enable) updated.Add(mod.Item.Id); else updated.Remove(mod.Item.Id); }
                if (original == null && File.Exists(configPath)) throw new IOException("The whitelist changed outside the injector. Refresh before saving.");
                string text = WorkshopCatalogue.SerializeWhitelist(filterEnabled,updated,loadWip,requiredPolicy);
                Configuration.SaveAtomic(configPath,text,original); original = text; enabled = updated;
                Render(); SetStatus($"{selected.Length} matching optional mods {(enable ? "enabled" : "disabled")}. Saved for the next game launch.");
            } catch (Exception ex) { UpdateMaster(); log.WriteException("Whitelist save failed",ex); SetStatus(ex.Message); }
        };
        bool InCategory(WorkshopMod m, string category) => category switch { "all" => true, "incompatible" => m.IncompatibilityReason != null, _ => m.Category == category && m.IncompatibilityReason == null };
        void Render()
        {
            UpdateMaster();
            rows.Children.Clear(); DisposeWorkshopPreviews(); previewCancellation = new(); var previewToken = previewCancellation.Token;
            var searched = mods.Where(m => m.Matches(workshopSearch.Trim())).ToList();
            foreach (var tab in tabItems)
            {
                var definition = categoryDefs.First(c => c.Id == (string)tab.Tag!);
                tab.Background = Brush.Parse(definition.Id == workshopCategory ? "#43483C" : "#DDD3BE");
                tab.Foreground = Brush.Parse(definition.Id == workshopCategory ? "#FFF4D8" : "#302C23");
                tab.Header = $"{definition.Label} ({searched.Count(m => InCategory(m,definition.Id))})";
            }
            count.Text = $"Optional whitelist · {mods.Count(m => !IsRequired(m) && enabled.Contains(m.Item.Id))} / {mods.Count(m => !IsRequired(m))} enabled · {mods.Count(IsRequired)} required" + (workshopSearch.Length > 0 ? $" · {searched.Count} search results" : "") + (filterEnabled ? "" : " · filtering inactive");
            if (configError != null) rows.Children.Add(Panel(Text("Whitelist could not be read. Enable switches are unavailable: " + configError)));
            var visible = searched.Where(m => InCategory(m,workshopCategory)).ToArray();
            if (visible.Length == 0)
                rows.Children.Add(Panel(Text(workshopCategory == "incompatible" ? "No incompatible mods found." : inventory == null ? "Waiting for the Steam subscription list." : "No mods match this category and search.")));
            int pages = Math.Max(1,(visible.Length + WorkshopPageSize - 1) / WorkshopPageSize);
            workshopPage = Math.Clamp(workshopPage,0,pages-1);
            previous.IsEnabled = workshopPage > 0; next.IsEnabled = workshopPage + 1 < pages;
            range.Text = $"{(visible.Length == 0 ? 0 : workshopPage * WorkshopPageSize + 1)}–{Math.Min(visible.Length,(workshopPage+1)*WorkshopPageSize)} of {visible.Length} mods · Page {workshopPage+1} / {pages}";
            foreach (var indexedMod in visible.Skip(workshopPage * WorkshopPageSize).Take(WorkshopPageSize))
            {
                var mod = WorkshopCatalogue.ReadItem(indexedMod.Item) with { IncompatibilityReason = indexedMod.IncompatibilityReason };
                var row = new Grid { ColumnDefinitions = new("128,*,Auto"), ColumnSpacing = 15 };
                Control preview = new TextBlock { Text = "No preview", VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, Foreground = Brush.Parse("#706855"), FontSize = 12 };
                var previewHost = new Border { Width = 128, Height = 84, Background = Brush.Parse("#DED7C7"), ClipToBounds = true, Child = preview };
                row.Children.Add(previewHost);
                if (mod.PreviewPath != null) _ = LoadPreview(previewHost,mod,previewToken);
                var detail = new StackPanel { Spacing = 5, VerticalAlignment = VerticalAlignment.Center };
                detail.Children.Add(new TextBlock { Text = mod.Name, FontSize = 15, TextWrapping = TextWrapping.Wrap, MaxLines = 2, TextTrimming = TextTrimming.CharacterEllipsis });
                detail.Children.Add(Text($"{WorkshopCatalogue.Categories.FirstOrDefault(c => c.Id == mod.Category)?.Label ?? "Uncategorized"} · {mod.Item.Id}",true));
                detail.Children.Add(Text(mod.Item.Status,true));
                if (mod.MetadataIssue != null || mod.IncompatibilityReason != null) detail.Children.Add(new TextBlock { Text = mod.IncompatibilityReason ?? mod.MetadataIssue, FontSize = 11, Foreground = Brush.Parse("#9C352A"), TextWrapping = TextWrapping.Wrap });
                Grid.SetColumn(detail,1); row.Children.Add(detail);
                if (IsRequired(mod))
                {
                    detail.Children.Add(Text(injectorConfig.Settings.RequiredWorkshopMods[mod.Item.Id] == RequiredWorkshopType.Component ? "Required component · Managed by launcher" : "Required · Always loaded",true));
                    rows.Children.Add(new Border { Classes = { "panel" }, Padding = new(12), Margin = new(0), Child = row });
                    continue;
                }
                var toggle = new ToggleSwitch { IsChecked = enabled.Contains(mod.Item.Id), OnContent = "Enabled", OffContent = "Disabled", VerticalAlignment = VerticalAlignment.Center, IsEnabled = configError == null && (mod.CanEnable || enabled.Contains(mod.Item.Id)) };
                Avalonia.Automation.AutomationProperties.SetName(toggle,"Enable " + mod.Name);
                toggle.IsCheckedChanged += (_,_) =>
                {
                    bool selected = toggle.IsChecked == true; bool wasSelected = enabled.Contains(mod.Item.Id);
                    if (selected == wasSelected) return;
                    try
                    {
                        if (busy) throw new IOException("Wait for preparation to finish before changing the whitelist.");
                        if (selected && !mod.CanEnable) throw new IOException(mod.IncompatibilityReason ?? mod.MetadataIssue);
                        var updated = new HashSet<ulong>(enabled); if (selected) updated.Add(mod.Item.Id); else updated.Remove(mod.Item.Id);
                        Configuration.Within(ConfigRoot,"workshopmanager/workshop_manager.ini");
                        if (original == null && File.Exists(configPath)) throw new IOException("The whitelist was created outside the injector. Refresh before saving.");
                        string text = WorkshopCatalogue.SerializeWhitelist(filterEnabled,updated,loadWip,requiredPolicy);
                        Configuration.SaveAtomic(configPath,text,original); original = text; enabled = updated;
                        count.Text = $"Optional whitelist · {mods.Count(m => !IsRequired(m) && enabled.Contains(m.Item.Id))} / {mods.Count(m => !IsRequired(m))} enabled · {mods.Count(IsRequired)} required · saved" + (filterEnabled ? "" : " · filtering inactive");
                        UpdateMaster();
                        SetStatus($"{mod.Name}: {(selected ? "enabled" : "disabled")} in the whitelist. Saved for the next game launch.");
                    }
                    catch (Exception ex) { toggle.IsChecked = wasSelected; log.WriteException("Whitelist save failed",ex); DisplayStatus(ex.Message); }
                };
                Grid.SetColumn(toggle,2); row.Children.Add(toggle);
                rows.Children.Add(new Border { Classes = { "panel" }, Padding = new(12), Margin = new(0), Child = row });
            }
            rows.Children.Add(Text("Required subscribed content always passes the filter. Optional subscriptions use the whitelist; local WIP items use the separate switch. Native validation and duplicate handling still apply.",true));
            if (!filterEnabled) rows.Children.Add(Text("Native filtering remains inactive in this development build. These switches configure the whitelist; they do not change Steam subscriptions or activate hooks.",true));
        }
        search.TextChanged += (_,_) => { workshopSearch = search.Text ?? ""; workshopPage = 0; Render(); };
        tabs.SelectionChanged += (_,_) => { if (tabs.SelectedItem is TabItem tab) { workshopCategory = (string)tab.Tag!; workshopPage = 0; Render(); } };
        Render();
        if (injectorConfig.Settings.SteamAutoRefresh && !workshopRefreshed && !busy && !SelfTests.SuppressSteamRefresh)
        {
            workshopRefreshed = true; // One automatic attempt per session; failures require deliberate refresh.
            Dispatcher.UIThread.Post(async () => await RefreshWorkshop());
        }
    }
}
