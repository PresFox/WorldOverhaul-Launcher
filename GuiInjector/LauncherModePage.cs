using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace WorldOverhaul.Injector;

internal sealed partial class LauncherModePage : UserControl
{
    private static readonly Lazy<Bitmap> WelcomeArtwork = new(() => LoadArtwork("assets/welcome/soviet-republic-panorama-v1.png"));
    private static readonly Lazy<Bitmap> WelcomeLogo = new(() => LoadArtwork("assets/worldoverhaullogo.png"));
    private static Bitmap LoadArtwork(string path)
    {
        using var stream = AssetLoader.Open(new Uri("avares://WorldOverhaul.Injector/" + path));
        return new Bitmap(stream);
    }
    internal static readonly string[] Labels = ["Player", "Content editor", "Content creator"];
    internal const string AudienceLegend = "Green marks Player controls, yellow marks Content editor controls, and blue marks Content creator controls. All levels are visible in every mode.";
    private static readonly string[] Descriptions = [
        "Green borders mark Player settings.",
        "Yellow borders mark Content editor tools and settings.",
        "Blue borders mark Content creator tools and settings."
    ];
    private static readonly string[][] Features = [
        ["Core gameplay settings", "Infrastructure gameplay settings"],
        ["Infrastructure definition editors", "Traffic and rail class configuration"],
        ["Asset editing and creation tools", "Advanced component and infrastructure settings"]
    ];
    internal LauncherModePage(InjectorConfiguration configuration, Action onSaved)
    {
        Name = "LauncherModePage";
        Background = Brush.Parse("#F0E9D8"); Foreground = Brush.Parse("#252B26");
        var scene = new Grid { RowDefinitions = new("Auto,*"), ClipToBounds = true }; Content = scene;
        var panorama = new Image { Source = WelcomeArtwork.Value, Stretch = Stretch.UniformToFill, IsHitTestVisible = false };
        Grid.SetRowSpan(panorama,2); scene.Children.Add(panorama);
        var tint = new Border { Background = Brush.Parse("#B8F0E9D8"), IsHitTestVisible = false };
        Grid.SetRowSpan(tint,2); scene.Children.Add(tint);
        var masthead = new Grid { ColumnDefinitions = new("Auto,*"), ColumnSpacing = 24 };
        masthead.Children.Add(new Image { Source = WelcomeLogo.Value, Width = 108, Height = 108, Stretch = Stretch.Uniform });
        var welcome = new StackPanel { Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        welcome.Children.Add(new TextBlock { Text = "Welcome to WorldOverhaul", FontSize = 32, FontWeight = FontWeight.Bold, Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap });
        welcome.Children.Add(new TextBlock { Text = "Your republic. Your way to play and create.", FontSize = 17, Foreground = Brush.Parse("#E3DECF"), TextWrapping = TextWrapping.Wrap });
        Grid.SetColumn(welcome,1); masthead.Children.Add(welcome);
        scene.Children.Add(new Border { Padding = new(32,20), Background = Brush.Parse("#EA263238"), BorderBrush = Brush.Parse("#B94B3D"), BorderThickness = new(0,0,0,4), Child = masthead });
        var body = new Grid { Margin = new(32,22,32,24), RowDefinitions = new("Auto,*,Auto,Auto"), RowSpacing = 18 };
        Grid.SetRow(body,1); scene.Children.Add(body);
        var introduction = new StackPanel { Spacing = 8 };
        introduction.Children.Add(new TextBlock { Text = "Choose your launcher mode", FontSize = 25, FontWeight = FontWeight.Bold, TextWrapping = TextWrapping.Wrap });
        introduction.Children.Add(new TextBlock { FontSize = 15, LineHeight = 23, TextWrapping = TextWrapping.Wrap,
            Text = "All levels are visible in every mode. The border colour identifies the level each control belongs to." });
        body.Children.Add(introduction);
        LauncherMode? selected = null;
        var error = new TextBlock { Foreground = Brush.Parse("#A52F2F"), TextWrapping = TextWrapping.Wrap, IsVisible = false };
        var saveChoice = new Button { Name = "ConfirmLauncherMode", Content = "Save choice", IsDefault = true, MinWidth = 160, Height = 44,
            FontSize = 16, FontWeight = FontWeight.SemiBold, Padding = new(20,8), HorizontalContentAlignment = HorizontalAlignment.Center,
            IsEnabled = false, HorizontalAlignment = HorizontalAlignment.Stretch, Classes = { "launcherAction", "launcherSave" } };
        UiAudience.SetMinimumMode(saveChoice,LauncherMode.Player);
        var cards = new Grid { Name = "LauncherModeCards", ColumnDefinitions = new("*,*,*"), ColumnSpacing = 16, RowSpacing = 16 };
        var cardRows = new Dictionary<RadioButton,(Grid Content,Grid Heading,TextBlock Story)>();
        var scroll = new ScrollViewer { Content = cards, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        Grid.SetRow(scroll,1); body.Children.Add(scroll);
        for (int i = 0; i < Labels.Length; i++) {
            var mode = (LauncherMode)i;
            string title = Labels[i], descriptionText = Descriptions[i]; string[] features = Features[i];
            var option = new RadioButton { Name = "ChooseMode" + mode, GroupName = "LauncherMode", HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch, Cursor = new(Avalonia.Input.StandardCursorType.Hand) };
            AutomationProperties.SetName(option,title); AutomationProperties.SetHelpText(option,descriptionText);
            option.Template = new FuncControlTemplate<RadioButton>((control,_) => {
                var words = new Grid { RowDefinitions = new("Auto,Auto,Auto"), RowSpacing = 18 };
                var heading = new Grid { ColumnDefinitions = new("*,28"), ColumnSpacing = 8 };
                heading.Children.Add(new TextBlock { Text = title, FontSize = 22, FontWeight = FontWeight.Bold, TextWrapping = TextWrapping.Wrap });
                var check = new PathIcon { Width = 16, Height = 16, Foreground = Brushes.White, Data = Geometry.Parse("M2 8 L6 12 L14 3 L16 5 L6 16 L0 10 Z") };
                var marker = new Border { Width = 26, Height = 26, CornerRadius = new(13), BorderThickness = new(2), Child = check, VerticalAlignment = VerticalAlignment.Top };
                Grid.SetColumn(marker,1); heading.Children.Add(marker); words.Children.Add(heading);
                var description = new TextBlock { Text = descriptionText, FontSize = 15, LineHeight = 22, TextWrapping = TextWrapping.Wrap };
                Grid.SetRow(description,1); words.Children.Add(description);
                cardRows[control] = (words,heading,description);
                var list = new StackPanel { Spacing = 12 };
                list.Children.Add(new TextBlock { Text = "Examples",
                    FontSize = 14, FontWeight = FontWeight.Bold, TextWrapping = TextWrapping.Wrap });
                foreach(string feature in features) {
                    var item = new Grid { ColumnDefinitions = new("12,*"), ColumnSpacing = 6 };
                    item.Children.Add(new TextBlock { Text = "•", FontSize = 16, Foreground = Brush.Parse("#0078D4") });
                    var label = new TextBlock { Text = feature, FontSize = 14, LineHeight = 21, TextWrapping = TextWrapping.Wrap };
                    Grid.SetColumn(label,1); item.Children.Add(label); list.Children.Add(item);
                }
                Grid.SetRow(list,2); words.Children.Add(list);
                var border = new Border { Padding = new(20), CornerRadius = new(6), BorderThickness = new(3), Child = words };
                void Refresh() {
                    bool active = control.IsChecked == true;
                    border.Background = Brush.Parse(active ? "#F5E1EFF9" : control.IsPointerOver ? "#FFFFFF" : "#F2FFFCF3");
                    border.BorderBrush = Brush.Parse(active || control.IsKeyboardFocusWithin ? "#0078D4" : control.IsPointerOver ? "#8CABC0" : "#C8BFA6");
                    marker.Background = active ? Brush.Parse("#0078D4") : Brushes.Transparent;
                    marker.BorderBrush = Brush.Parse(active ? "#0078D4" : "#A59D88"); check.IsVisible = active;
                }
                control.PropertyChanged += (_,e) => { if(e.Property == ToggleButton.IsCheckedProperty || e.Property == IsPointerOverProperty || e.Property == IsKeyboardFocusWithinProperty) Refresh(); };
                Refresh(); return border;
            });
            option.IsCheckedChanged += (_, _) => { if (option.IsChecked == true) { selected = mode; saveChoice.IsEnabled = true; } };
            Grid.SetColumn(option,i); cards.Children.Add(option);
        }
        bool stacked = false;
        // Each radio template has its own grid scope. Share the measured title
        // and story heights explicitly so option blocks align across templates.
        cards.LayoutUpdated += (_,_) => {
            if(cardRows.Count != Labels.Length || cardRows.Values.Any(row => row.Story.DesiredSize.Width <= 0))return;
            double titleHeight = stacked ? 0 : cardRows.Values.Max(row => row.Heading.DesiredSize.Height);
            double storyHeight = stacked ? 0 : cardRows.Values.Max(row => row.Story.DesiredSize.Height);
            foreach(var row in cardRows.Values) {
                if(Math.Abs(row.Content.RowDefinitions[0].MinHeight-titleHeight)>.1)row.Content.RowDefinitions[0].MinHeight=titleHeight;
                if(Math.Abs(row.Content.RowDefinitions[1].MinHeight-storyHeight)>.1)row.Content.RowDefinitions[1].MinHeight=storyHeight;
            }
        };
        scroll.SizeChanged += (_,_) => {
            bool next = scroll.Bounds.Width < 850;
            if(next == stacked)return; stacked = next;
            cards.ColumnDefinitions = new(stacked ? "*" : "*,*,*"); cards.RowDefinitions = new(stacked ? "Auto,Auto,Auto" : "Auto");
            for(int i = 0; i < cards.Children.Count; i++) { Grid.SetColumn(cards.Children[i],stacked ? 0 : i); Grid.SetRow(cards.Children[i],stacked ? i : 0); }
        };
        Grid.SetRow(error,2); body.Children.Add(error);
        var footer = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 20 };
        footer.Children.Add(new TextBlock { Text = "You can change your launcher mode at any time in Settings.", FontSize = 14, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center });
        Grid.SetColumn(saveChoice,1); footer.Children.Add(saveChoice);
        var footerPanel = new Border { Padding = new(16,12), Background = Brush.Parse("#F2FFFCF3"), CornerRadius = new(6), Child = footer };
        Grid.SetRow(footerPanel,3); body.Children.Add(footerPanel);
        saveChoice.Click += (_, _) => {
            if (selected is not {} mode) return;
            try { configuration.SaveUiMode(mode); UiAudience.SetCurrentMode(mode); onSaved(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException) { error.Text = ex.Message; error.IsVisible = true; }
        };
    }
}
