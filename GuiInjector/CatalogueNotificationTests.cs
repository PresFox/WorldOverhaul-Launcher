using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace WorldOverhaul.Injector;

internal static class CatalogueNotificationTests
{
    internal static void Run()
    {
        var notices = new CatalogueNotificationArea();
        var layout = new CatalogueEditorLayout("Fixture catalogue",
            new Button { Name = "SaveFixture" }, new Button { Name = "CancelFixture" },
            new TextBlock(), new Border(), new TextBlock(), status: notices);
        var window = new Window { Width = 900, Height = 640, Content = layout };
        window.Show();
        try
        {
            double PageTop()
            {
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                var page = layout.GetVisualDescendants().OfType<Grid>()
                    .Single(g => (g.Name == "CatalogueAppearance" || g.Name == "CatalogueDetails") && g.IsEffectivelyVisible);
                return page.TranslatePoint(default, window)!.Value.Y;
            }
            void CheckGeometry() => CatalogueTabTests.CheckRoadHeaderGeometry(window, "SaveFixture", "CancelFixture");
            double TintHue() => notices.Background is ISolidColorBrush brush
                ? brush.Color.ToHsl().H
                : throw new IOException("The visible notice has no solid background.");

            var cleanTop = PageTop();
            Check(!notices.IsEffectivelyVisible, "A new editor displays an empty notice.");
            CheckGeometry();

            notices.SetValidationWarning("Choose a material.");
            CheckMessage(window, "Warning", "Choose a material.");
            Check(PageTop() > cleanTop, "A visible notice overlaps the selected page.");
            CheckGeometry();
            Check(TintHue() is >= 25 and <= 65, "A warning must use an amber or yellow background.");
            CatalogueTabTests.Details(window);
            CheckMessage(window, "Warning", "Choose a material.");
            CheckGeometry();

            notices.Success("Material selected.");
            notices.SetValidationWarning("Choose a material.");
            CheckMessage(window, "Success", "Material selected.");
            Check(TintHue() is >= 80 and <= 165, "A success must use a green background.");
            notices.SetValidationWarning("Enter a name.");
            CheckMessage(window, "Warning", "Enter a name.");
            notices.Warning("Preview quality reduced.");
            CheckMessage(window, "Warning", "Preview quality reduced.");
            notices.Clear();
            CheckMessage(window, "Warning", "Enter a name.");

            notices.SetPreviewError("Preview failed.");
            CheckMessage(window, "Error", "Preview failed.");
            Check(TintHue() is <= 20 or >= 340, "An error must use a red background.");
            notices.Error("Save failed.");
            CheckMessage(window, "Error", "Save failed.");
            notices.SetPreviewError(null);
            CheckMessage(window, "Error", "Save failed.");
            notices.SetValidationWarning("Select a model.");
            CheckMessage(window, "Error", "Save failed.");
            notices.SetPreviewError("Preview still unavailable.");
            notices.Clear();
            CheckMessage(window, "Error", "Preview still unavailable.");
            notices.SetPreviewError(null);
            CheckMessage(window, "Warning", "Select a model.");

            notices.SetValidationWarning(null);
            CatalogueTabTests.Appearance(window);
            Check(Math.Abs(PageTop() - cleanTop) < 0.1 && !notices.IsEffectivelyVisible,
                "Clearing all notices did not restore the clean page position.");
            Check(string.IsNullOrEmpty(AutomationProperties.GetName(notices)) &&
                AutomationProperties.GetLiveSetting(notices) == AutomationLiveSetting.Off,
                "The empty notification kept its previous accessible announcement.");
            CheckGeometry();
            Console.WriteLine("PASS catalogue notifications: tab placement, collapsed space, message priority, severity colors and accessible announcements.");
        }
        finally { window.Close(); }
    }

    internal static void CheckMessage(Control editor, string severity, string expectedText)
    {
        Dispatcher.UIThread.RunJobs();
        var area = editor.GetVisualDescendants().OfType<CatalogueNotificationArea>().Single();
        var labels = area.GetVisualDescendants().OfType<TextBlock>().ToArray();
        var prefix = labels.Single(label => label.Name == "CatalogueNotificationSeverity");
        var body = labels.Single(label => label.Name == "CatalogueNotificationMessage");
        Check(area.IsEffectivelyVisible && prefix.IsEffectivelyVisible && body.IsEffectivelyVisible &&
            prefix.Text == severity && body.Text?.Contains(expectedText, StringComparison.OrdinalIgnoreCase) == true &&
            body.TextWrapping != TextWrapping.NoWrap,
            $"Expected a visible {severity} notice containing '{expectedText}', got '{prefix.Text} {body.Text}'.");
        var peer = ControlAutomationPeer.CreatePeerForElement(area);
        string? announced = peer?.GetName();
        Check(peer?.GetAutomationControlType() == AutomationControlType.StatusBar &&
            announced?.Contains(severity, StringComparison.OrdinalIgnoreCase) == true &&
            announced.Contains(body.Text!, StringComparison.Ordinal) &&
            peer.GetLiveSetting() == (severity == "Error" ? AutomationLiveSetting.Assertive : AutomationLiveSetting.Polite),
            $"The {severity} notice did not announce its severity and message.");
    }

    static void Check(bool success, string message)
    {
        if (!success) throw new IOException("Catalogue notifications: " + message);
    }
}
