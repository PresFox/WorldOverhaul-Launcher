using System.Reflection;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Primitives.PopupPositioning;
using Avalonia.VisualTree;
using WorldOverhaul.BuildingEditor.Viewport.NativeViewer;

namespace NativeViewerDemo;

internal static class NativeLayoutSmoke {
    internal static nint InitialForeground;
    static readonly (string Group, string Flag)[] Groups = [
        ("LightOverlay", "LightControl"), ("SeasonOverlay", "SeasonControl"),
        ("EraOverlay", "EraControl"), ("ResetOverlay", "ResetViewControl")
    ];
    internal static async Task RunAsync(Window window, NativeViewerViewport viewport, string output) {
        var report = new List<string>();
        Exception? failure = null;
        Window? occluder = null;
        try {
            // Window's initial positioning can be clamped to an available screen.
            // Move after it is open, before opening the diagnostic popup.
            window.Position = new PixelPoint(-14000, -14000);
            await Task.Delay(100);
            GetWindowRect(window.TryGetPlatformHandle()!.Handle, out var initialWindow);
            if (initialWindow.Right >= 0) throw new Exception("Diagnostic owner could not be moved offscreen.");
            var originalPopups = ReadPopups(viewport);
            if (originalPopups.Count != Groups.Length) throw new Exception($"Expected four independent popups, found {originalPopups.Count}.");
            var originalChildren = originalPopups.ToDictionary(x => x.Key, x => x.Value.Child);
            if (!originalChildren["LightOverlay"]!.GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text == "Time"))
                throw new Exception("Time control is missing its visible Time label.");
            var lastPopupHandles = new Dictionary<string, nint>();
            var ownerHandle = window.TryGetPlatformHandle()!.Handle;
            var client = viewport.Client ?? throw new Exception("Native viewer has no client.");
            var initialState = await client.GetStateAsync();
            var preservedFields = new[] { "camera", "environment", "cameraMode", "interactive", "daylight", "timeOfDay", "sunDirection", "underground", "model", "primitiveCount", "billboardCount", "road", "inputEnabled", "embedded", "roadEra", "roadLength", "season", "treeCount", "treeTypeCount" }
                .ToDictionary(name => name, name => initialState.GetProperty(name).GetRawText());
            var clicks = 0;
            var lastForeground = InitialForeground;
            var occluderTopmost = false;
            viewport.Clicked += _ => clicks++;
            // The diagnostic style disables screen clamping before popups open.
            // Everything else follows the actual inactive-owner production path.
            foreach (var popup in originalPopups.Values)
                if (popup.PlacementConstraintAdjustment != PopupPositionerConstraintAdjustment.None)
                    throw new Exception("Offscreen diagnostic popup style was not applied before opening.");
            await CheckAsync("initial");

            // An unrelated, ordinary window above the preview reproduces switching
            // apps without activating anything or touching the user's desktop.
            occluder = new Window { Width = window.Width, Height = window.Height,
                ShowActivated = false, ShowInTaskbar = false, Topmost = false,
                SystemDecorations = SystemDecorations.None, WindowStartupLocation = WindowStartupLocation.Manual,
                Position = window.Position, Title = "Offscreen viewer Z-order diagnostic" };
            occluder.Opened += (_, _) => {
                GetWindowRect(ownerHandle, out var ownerBounds);
                SetWindowPos(occluder.TryGetPlatformHandle()!.Handle, 0, ownerBounds.Left, ownerBounds.Top,
                    ownerBounds.Right - ownerBounds.Left, ownerBounds.Bottom - ownerBounds.Top, 0x0010 | 0x0200);
            };
            occluder.Show();
            RaiseOccluder();
            await CheckAsync("foreign-window-above-preview");

            foreach (var group in Groups) {
                SetFlag(group.Flag, false);
                await CheckAsync("hide-" + group.Group);
                SetFlag(group.Flag, true);
                await CheckAsync("restore-" + group.Group);
            }
            foreach (var group in Groups) SetFlag(group.Flag, false);
            await CheckAsync("all-off");
            foreach (var group in Groups) {
                SetFlag(group.Flag, true);
                await CheckAsync("only-" + group.Group);
                SetFlag(group.Flag, false);
            }
            foreach (var group in Groups) SetFlag(group.Flag, true);
            await CheckAsync("all-restored");
            viewport.IsVisible = false;
            await CheckAsync("viewport-hidden");
            viewport.IsVisible = true;
            await CheckAsync("viewport-restored");
            if (window.ShowActivated) throw new Exception("Owner must not activate when restored.");
            var savedPosition = window.Position;
            window.Hide();
            await CheckAsync("owner-hidden");
            window.Position = savedPosition;
            window.Show();
            // Restoring an owner naturally raises its owned windows as a group.
            // Put the unrelated diagnostic window back above that entire group.
            RaiseOccluder();
            await CheckAsync("owner-restored");
            ResizeOffscreen(-14000, -14000, 650, 350);
            await CheckAsync("resize-small");
            window.Position = new PixelPoint(-13000, -13000);
            await CheckAsync("move");
            ResizeOffscreen(-13000, -13000, 1200, 450);
            await CheckAsync("resize-large");
            // Exercise the normal/topmost boundary with only our offscreen windows.
            // Hide panels before raising the owner, then reopen through real flags.
            foreach (var group in Groups) SetFlag(group.Flag, false);
            occluder.Topmost = true;
            occluderTopmost = true;
            SetWindowPos(ownerHandle, 0, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010 | 0x0200);
            foreach (var group in Groups) SetFlag(group.Flag, true);
            await CheckAsync("topmost-occluder-normal-panels");
            viewport.EraControl = false;
            viewport.EraControl = true;
            await CheckAsync("topmost-occluder-panel-reopened");
            occluder.Topmost = false;
            occluderTopmost = false;
            RaiseOccluder();
            await CheckAsync("ordinary-occluder-restored");
            report.Add("PASS: inactive owner displays four visible, owned, non-topmost popup HWNDs; unrelated occluder remains above panels and panels above owner; individual flags and all-off/on; viewport and owner hide/show; reflow/move/resize; controls retained; scene/camera/time preserved; renderer fills visible host; no clicks; diagnostic never foreground.");

            void SetFlag(string flag, bool value) => typeof(NativeViewerViewport).GetProperty(flag)!.SetValue(viewport, value);
            bool FlagEnabled(string flag) => (bool)typeof(NativeViewerViewport).GetProperty(flag)!.GetValue(viewport)!;
            void RaiseOccluder() => SetWindowPos(occluder!.TryGetPlatformHandle()!.Handle, 0, 0, 0, 0, 0,
                0x0001 | 0x0002 | 0x0010 | 0x0200);

            void ResizeOffscreen(int x, int y, double width, double height) =>
                SetWindowPos(window.TryGetPlatformHandle()!.Handle, 0, x, y,
                    (int)Math.Round(width * window.RenderScaling), (int)Math.Round(height * window.RenderScaling), 0x0004 | 0x0010);

            async Task CheckAsync(string name) {
                await Task.Delay(450);
                var host = (nint)typeof(NativeViewerViewport).GetField("hostWindow", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(viewport)!;
                var child = viewport.Client?.WindowHandle ?? throw new Exception("Native viewer has no HWND.");
                GetWindowRect(host, out var h); GetWindowRect(child, out var c);
                var dpi = GetDpiForWindow(host);
                var hostVisible = window.IsVisible && viewport.IsEffectivelyVisible;
                report.Add($"{name}: ownerActive={window.IsActive} ownerVisible={window.IsVisible} viewportVisible={viewport.IsEffectivelyVisible} dpi={dpi} scale={window.RenderScaling:0.####} host={h} renderer={c}");
                if (window.IsActive) throw new Exception("Offscreen diagnostic owner unexpectedly became active.");
                if (h.Right >= 0) throw new Exception("Diagnostic window escaped offscreen test area.");
                if (hostVisible && (h.Left != c.Left || h.Top != c.Top || h.Right != c.Right || h.Bottom != c.Bottom))
                    throw new Exception("Native renderer does not fill host HWND.");
                var popups = ReadPopups(viewport);
                var visible = new List<Rect>();
                var visibleGroups = new Dictionary<string, Rect>();
                var handles = new HashSet<nint>();
                foreach (var group in Groups) {
                    var popup = popups[group.Group];
                    if (!ReferenceEquals(popup, originalPopups[group.Group]) || !ReferenceEquals(popup.Child, originalChildren[group.Group]))
                        throw new Exception($"{group.Group} was rebuilt during a visibility change.");
                    var expectedOpen = FlagEnabled(group.Flag) && hostVisible;
                    if (popup.IsOpen != expectedOpen) throw new Exception($"{group.Group} IsOpen={popup.IsOpen}; expected {expectedOpen} from flag and visible host.");
                    if (!expectedOpen) {
                        if (lastPopupHandles.TryGetValue(group.Group, out var oldHandle) && IsWindowVisible(oldHandle))
                            throw new Exception($"{group.Group} HWND remains visible after closing.");
                        report.Add($"  {group.Group}: closed, native HWND not visible");
                        continue;
                    }
                    var popupRoot = TopLevel.GetTopLevel(popup.Child!) ?? throw new Exception($"{group.Group} has no native root.");
                    var popupHandle = popupRoot.TryGetPlatformHandle()?.Handle ?? throw new Exception($"{group.Group} has no HWND.");
                    if (!handles.Add(popupHandle)) throw new Exception("Control groups share a popup HWND.");
                    lastPopupHandles[group.Group] = popupHandle;
                    var nativeVisible = IsWindowVisible(popupHandle);
                    var nativeOwner = GetWindow(popupHandle, 4); // GW_OWNER
                    var topmost = (GetWindowLongPtrW(popupHandle, -20).ToInt64() & 0x00000008) != 0; // WS_EX_TOPMOST
                    GetWindowRect(popupHandle, out var p);
                    report.Add($"  {group.Group}: hwnd=0x{popupHandle:X} visible={nativeVisible} topmost={topmost} owner=0x{nativeOwner:X} (expected0x{ownerHandle:X}) {p}");
                    if (!nativeVisible) throw new Exception($"{group.Group} is open but its native HWND is invisible.");
                    if (topmost || popup.Topmost) throw new Exception($"{group.Group} is globally topmost.");
                    if (nativeOwner != ownerHandle) throw new Exception($"{group.Group} does not belong to the managed owner HWND.");
                    if (popup.TakesFocusFromNativeControl) throw new Exception($"{group.Group} may steal focus from the renderer.");
                    if (p.Right >= 0) throw new Exception("Diagnostic popup escaped offscreen test area.");
                    if (p.Left < h.Left || p.Top < h.Top || p.Right > h.Right || p.Bottom > h.Bottom)
                        throw new Exception($"{group.Group} extends outside viewport HWND.");
                    if (visible.Any(other => p.Left < other.Right && p.Right > other.Left && p.Top < other.Bottom && p.Bottom > other.Top))
                        throw new Exception($"{group.Group} overlaps another popup.");
                    visible.Add(p);
                    visibleGroups[group.Group] = p;
                }
                if (visible.Count > 0 && Math.Abs(h.Bottom - visible.Max(p => p.Bottom) - 8 * dpi / 96.0) > 3)
                    throw new Exception("Bottom control row does not follow viewport inset.");
                CheckPanelArrangement(h, visibleGroups, dpi);
                if (occluder is not null) {
                    var occluderHandle = occluder.TryGetPlatformHandle()!.Handle;
                    GetWindowRect(occluderHandle, out var occluderBounds);
                    if (occluderBounds.Right >= 0 || occluderBounds.Bottom >= 0)
                        throw new Exception("Diagnostic occluder escaped offscreen.");
                    var actualOccluderTopmost = (GetWindowLongPtrW(occluderHandle, -20).ToInt64() & 8) != 0;
                    var occluderOwner = GetWindow(occluderHandle, 4);
                    report.Add($"  Occluder: hwnd=0x{occluderHandle:X} owner=0x{occluderOwner:X}, topmost={actualOccluderTopmost}");
                    // Avalonia may assign its hidden taskbar-suppression owner.
                    // It must remain unrelated to the actual preview owner.
                    var ownedByPreview = false;
                    for (var ancestor = occluderOwner; ancestor != 0; ancestor = GetWindow(ancestor, 4))
                        if (ancestor == ownerHandle) { ownedByPreview = true; break; }
                    if (ownedByPreview || actualOccluderTopmost != occluderTopmost)
                        throw new Exception("Diagnostic occluder owner/topmost state is wrong.");
                    var order = ReadWindowOrder();
                    var occluderIndex = order[occluderHandle];
                    var ownerIndex = order[ownerHandle];
                    report.Add($"  Z-order (lower index is higher): occluder={occluderIndex} (topmost={actualOccluderTopmost}), owner={ownerIndex}");
                    foreach (var group in Groups.Where(group => FlagEnabled(group.Flag) && hostVisible)) {
                        var panelIndex = order[lastPopupHandles[group.Group]];
                        report.Add($"    {group.Group}={panelIndex}");
                        if (panelIndex <= occluderIndex || panelIndex >= ownerIndex)
                            throw new Exception($"{group.Group} Z-order is wrong: expected occluder > panel > owner.");
                    }
                }
                var foreground = GetForegroundWindow();
                GetWindowThreadProcessId(foreground, out var foregroundProcess);
                if (foregroundProcess == Environment.ProcessId || foregroundProcess == client.ProcessId)
                    throw new Exception("Diagnostic took the foreground window.");
                if (foreground != lastForeground) {
                    report.Add($"  External foreground changed: 0x{lastForeground:X} -> 0x{foreground:X} (pid {foregroundProcess}); diagnostic remains inactive.");
                    lastForeground = foreground;
                }
                if (!ReferenceEquals(viewport.Client, client)) throw new Exception("Visibility change recreated the scene client.");
                if (clicks != 0) throw new Exception("Control visibility generated scene-click callbacks.");
                var current = await client.GetStateAsync();
                foreach (var field in preservedFields)
                    if (current.GetProperty(field.Key).GetRawText() != field.Value) throw new Exception($"Control visibility/layout changed scene field {field.Key}.");
            }
        } catch (Exception ex) { failure = ex; report.Add("FAIL: " + ex); }
        finally { occluder?.Close(); }
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output))!);
        await File.WriteAllLinesAsync(output, report);
        window.Close();
        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.Shutdown(failure is null ? 0 : 1);
    }

    static Dictionary<string, Popup> ReadPopups(NativeViewerViewport viewport) =>
        ((IEnumerable<Popup>)(typeof(NativeViewerViewport).GetField("overlays", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(viewport)
            ?? throw new Exception("Viewer overlays were not created."))).ToDictionary(popup => popup.Child?.Name ?? throw new Exception("Overlay group has no name."));
    static Dictionary<nint, int> ReadWindowOrder() {
        var order = new Dictionary<nint, int>();
        for (var handle = GetTopWindow(0); handle != 0 && order.Count < 8192; handle = GetWindow(handle, 2)) {
            if (!order.TryAdd(handle, order.Count)) throw new Exception("Window Z-order enumeration looped.");
        }
        return order;
    }
    static void CheckPanelArrangement(Rect host, Dictionary<string, Rect> groups, uint dpi) {
        if (groups.Count == 0) return;
        var inset = 8 * dpi / 96.0;
        var heights = groups.Values.Select(rect => rect.Bottom - rect.Top).ToArray();
        if (heights.Max() - heights.Min() > 2) throw new Exception("Control panels do not share the same height.");
        var rows = new List<List<KeyValuePair<string, Rect>>>();
        foreach (var group in groups.OrderBy(pair => pair.Value.Bottom)) {
            var row = rows.FirstOrDefault(items => Math.Abs(items[0].Value.Bottom - group.Value.Bottom) <= 2);
            if (row is null) { row = []; rows.Add(row); }
            row.Add(group);
        }
        foreach (var row in rows) {
            var ordered = row.OrderBy(pair => pair.Value.Left).ToArray();
            if (ordered.Length == 1) {
                var panel = ordered[0];
                var error = panel.Key switch {
                    "LightOverlay" => panel.Value.Left - host.Left - inset,
                    "ResetOverlay" => host.Right - panel.Value.Right - inset,
                    _ => (panel.Value.Left + panel.Value.Right - host.Left - host.Right) / 2.0
                };
                if (Math.Abs(error) > 3) throw new Exception($"Single {panel.Key} is not anchored to its intended edge/centre.");
                continue;
            }
            if (Math.Abs(ordered[0].Value.Left - host.Left - inset) > 3 ||
                Math.Abs(host.Right - ordered[^1].Value.Right - inset) > 3)
                throw new Exception("Control row does not span the available width with the expected edge inset.");
            var gaps = ordered.Zip(ordered.Skip(1), (left, right) => right.Value.Left - left.Value.Right).ToArray();
            if (gaps.Max() - gaps.Min() > 3) throw new Exception("Control row gaps are not evenly spaced.");
        }
    }
    [StructLayout(LayoutKind.Sequential)]
    struct Rect { public int Left, Top, Right, Bottom; public override string ToString() => $"({Left},{Top})-({Right},{Bottom})"; }
    [DllImport("user32.dll")] static extern bool GetWindowRect(nint window, out Rect rect);
    [DllImport("user32.dll")] static extern uint GetDpiForWindow(nint window);
    [DllImport("user32.dll")] static extern bool SetWindowPos(nint window, nint insertAfter, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] internal static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(nint window, out uint processId);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] static extern nint GetWindow(nint window, uint command);
    [DllImport("user32.dll")] static extern nint GetTopWindow(nint parent);
    [DllImport("user32.dll")] static extern nint GetWindowLongPtrW(nint window, int index);
}
