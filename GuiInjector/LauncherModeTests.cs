using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using System.Text;
using System.Text.Json;

namespace WorldOverhaul.Injector;

internal static class LauncherModeTests
{
    internal static int Run(string[] args)
    {
        try {
            string output = Path.GetFullPath(Program.Argument(args,"--output") ?? throw new ArgumentException("--output required"));
            Directory.CreateDirectory(output);
            int checks = 0;
            void Check(bool valid,string message) { checks++; if(!valid)throw new Exception(message); }
            void Reject(Action action,string message) { bool rejected=false;try{action();}catch(InvalidDataException){rejected=true;}Check(rejected,message); }
            Check(InjectorConfiguration.Parse("release_branch=stable\n").UiMode==null,"Missing mode must remain unselected.");
            foreach(var (token,mode) in new[]{("player",LauncherMode.Player),("content_editor",LauncherMode.ContentEditor),("asset_creator",LauncherMode.ContentCreator),
                ("content_creator",LauncherMode.ContentEditor),("advanced_modder",LauncherMode.ContentCreator)})
                Check(InjectorConfiguration.Parse("ui_mode="+token+"\n").UiMode==mode,"Mode token did not round-trip.");
            Reject(()=>InjectorConfiguration.Parse("ui_mode=other\n"),"Unknown mode must fail.");
            Reject(()=>InjectorConfiguration.Parse("ui_mode=player\nui_mode=advanced_modder\n"),"Duplicate mode must fail.");
            string runtime=Path.Combine(output,"fixture-"+Guid.NewGuid().ToString("N"),"WorldOverhaul");Directory.CreateDirectory(runtime);
            string path=InjectorConfiguration.SettingsPath(runtime);Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            const string original="# Keep comment and Cyrillic: Привет\r\ninjector_guid=5930557c-322f-481d-b1d6-f9c612299c80\r\nrelease_branch=stable\r\nlanguage=en\r\n";
            File.WriteAllText(path,original,new UTF8Encoding(true));
            var config=InjectorConfiguration.LoadOrCreate(runtime);config.SaveUiMode(LauncherMode.ContentEditor);
            Check(File.ReadAllText(path)==original+"ui_mode=content_editor\r\n","Saving mode must retain unrelated text/newlines.");
            Check(File.ReadAllBytes(path).Take(3).SequenceEqual(new byte[]{239,187,191}),"Saving mode must retain UTF-8 BOM.");
            config.SaveUiMode(LauncherMode.ContentCreator);
            Check(File.ReadAllText(path)==original+"ui_mode=asset_creator\r\n","Changing mode must replace just its token.");
            File.AppendAllText(path,"# external edit\r\n");
            bool conflict=false;try{config.SaveUiMode(LauncherMode.Player);}catch(IOException){conflict=true;}
            Check(conflict&&File.ReadAllText(path).EndsWith("# external edit\r\n"),"External edits must block stale mode writes.");
            foreach(var (alias,mode,canonical) in new[]{("content_creator",LauncherMode.ContentEditor,"content_editor"),("advanced_modder",LauncherMode.ContentCreator,"asset_creator")}) {
                File.WriteAllText(path,original+"ui_mode="+alias+"\r\n",new UTF8Encoding(true));
                config=InjectorConfiguration.LoadOrCreate(runtime);config.SaveUiMode(mode);
                Check(File.ReadAllText(path)==original+"ui_mode="+canonical+"\r\n","Saving an unchanged legacy tier must canonicalize without promoting it.");
            }

            SelfTests.SuppressRemoteFeeds=true;
            Program.BuildApp().UseHeadless(new AvaloniaHeadlessPlatformOptions{UseHeadlessDrawing=false}).SetupWithoutStarting();
            var ordinary = new Button { BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1) };
            var player = new Button();
            var editor = new Button { BorderBrush = Brushes.Brown, BorderThickness = new Thickness(1) };
            var creator = new Border { BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1) };
            (LauncherMode Mode, string Colour, Control Control)[] tiers = [
                (Mode: LauncherMode.Player, Colour: "#397746", Control: player),
                (Mode: LauncherMode.ContentEditor, Colour: "#AA7900", Control: editor),
                (Mode: LauncherMode.ContentCreator, Colour: "#256CAC", Control: creator)
            ];
            static (IBrush? Brush, Thickness Thickness) ReadBorder(Control control) => control switch {
                Button button => (button.BorderBrush, button.BorderThickness),
                Border border => (border.BorderBrush, border.BorderThickness),
                _ => throw new ArgumentException("Expected a button or panel with a border.", nameof(control))
            };
            var originalBorders = tiers.Select(tier => tier.Control).Append(ordinary).ToDictionary(control => control, ReadBorder);
            foreach (var tier in tiers) UiAudience.SetMinimumMode(tier.Control, tier.Mode);

            void CheckOutline(Control control, string? expected, string message)
            {
                var outline = ReadBorder(control);
                Check(expected == null ? outline == originalBorders[control] :
                    outline.Brush is ISolidColorBrush brush && brush.Color == Color.Parse(expected)
                        && outline.Thickness == new Thickness(2), message);
            }

            foreach (var selected in tiers) {
                UiAudience.SetCurrentMode(selected.Mode);
                Check(UiAudience.CurrentMode == selected.Mode, "The selected mode must still be recorded.");
                Check(tiers.All(tier => tier.Control.IsVisible && tier.Control.IsEnabled),
                    $"{selected.Mode} must leave all tiers visible and enabled.");
                CheckOutline(ordinary, null, "An untagged control should not acquire a Player outline.");
                foreach (var tier in tiers)
                    CheckOutline(tier.Control, tier.Colour,
                        $"{tier.Mode} must show its assigned outline in {selected.Mode}.");
            }

            creator.IsVisible=false;
            creator.IsEnabled=false;
            UiAudience.SetCurrentMode(LauncherMode.Player);
            UiAudience.SetCurrentMode(LauncherMode.ContentCreator);
            Check(!creator.IsVisible && !creator.IsEnabled, "Mode switches must respect independently hidden and disabled controls.");
            creator.IsVisible=true;
            Check(creator.IsVisible && !creator.IsEnabled, "Controls must still respond to local visibility changes.");
            UiAudience.SetMinimumMode(creator, LauncherMode.Player);
            CheckOutline(creator, "#397746", "Retagging a control must immediately show the new outline in the current mode.");
            Check(creator.IsVisible && !creator.IsEnabled, "Changing the tag must preserve local visibility and disabled state.");
            CheckOutline(editor, "#AA7900", "Retagging one control must preserve other controls' assigned outlines.");

            // Exercise the first-use page inside an ordinary host, with no
            // launcher preparation, installed files or second modal window.
            File.WriteAllText(path,original,new UTF8Encoding(true));config=InjectorConfiguration.LoadOrCreate(runtime);
            SelfTests.SuppressRemoteFeeds=false;
            var shell=new Border{Name="OriginalLauncherShell",Child=new TextBlock{Text="Original launcher content"}};
            var host=new Window{Title="Original title",Width=1200,Height=900,Content=shell};host.Show();
            var choice=LauncherModePage.EnsureSelectionAsync(host,config);Dispatcher.UIThread.RunJobs();host.UpdateLayout();
            Check(host.Content is LauncherModePage&&host.OwnedWindows.Count==0&&!choice.IsCompleted,"Mode selection must replace host content without opening a dialog.");
            host.GetVisualDescendants().OfType<RadioButton>().Single(c=>c.Name=="ChooseModeContentEditor").IsChecked=true;
            Check(File.ReadAllText(path)==original,"Selecting a card must not persist a mode before Save.");
            host.GetVisualDescendants().OfType<Button>().Single(c=>c.Name=="ConfirmLauncherMode").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(choice.IsCompletedSuccessfully&&choice.Result&&ReferenceEquals(host.Content,shell)&&host.Title=="Original title","Saving must complete selection and restore the same host content/title.");
            Check(config.Settings.UiMode==LauncherMode.ContentEditor,"Saved page choice must persist the chosen tier.");
            host.Close();
            File.WriteAllText(path,original,new UTF8Encoding(true));config=InjectorConfiguration.LoadOrCreate(runtime);
            var closedShell=new Border();var closeHost=new Window{Content=closedShell,Title="Cancel title"};closeHost.Show();
            var cancelled=LauncherModePage.EnsureSelectionAsync(closeHost,config);closeHost.Close();
            Check(cancelled.IsCompletedSuccessfully&&!cancelled.Result&&File.ReadAllText(path)==original,"Closing during first use must finish false without saving a mode.");
            Check(ReferenceEquals(closeHost.Content,closedShell)&&closeHost.Title=="Cancel title","Closing must detach the page and restore owner state.");
            SelfTests.SuppressRemoteFeeds=true;
            File.WriteAllText(Path.Combine(output,"result.json"),JsonSerializer.Serialize(new{checks,passed=true},new JsonSerializerOptions{WriteIndented=true}));
            Console.WriteLine($"Launcher modes: {checks} checks passed.");return 0;
        }catch(Exception error){Console.Error.WriteLine(error);return 1;}
    }
}
