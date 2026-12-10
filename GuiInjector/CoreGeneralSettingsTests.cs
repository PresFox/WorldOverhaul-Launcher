using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using System.Text;
using System.Text.Json;

namespace WorldOverhaul.Injector;

internal static class CoreGeneralSettingsTests
{
    internal static int Run(string[] args)
    {
        try {
            string output=Path.GetFullPath(Program.Argument(args,"--output")??throw new ArgumentException("--output required"));
            Directory.CreateDirectory(output);
            string? source=Program.Argument(args,"--runtime-root") is string runtimeSource?
                Path.Combine(Path.GetFullPath(runtimeSource),"config/core/settings.ini"):null;
            byte[]? sourceBytes=source==null?null:File.ReadAllBytes(source);
            string authored=source==null?"# Synthetic Core settings\r\n":File.ReadAllText(source,new UTF8Encoding(false,true));
            string game=Path.Combine(output,"fixture-"+Guid.NewGuid().ToString("N")),runtime=Path.Combine(game,"WorldOverhaul");
            string Write(string relative,string text,bool bom=false) {
                string path=Path.Combine(runtime,relative);Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path,text,new UTF8Encoding(bom));return path;
            }
            Write(InjectorConfiguration.SettingsRelativePath,"language=en\nui_mode=player\nis_dev=1\nrelease_branch=stable\n");
            ComponentConfigMenuUiTests.SeedCatalogue(runtime);
            Write("bin/wo_core.dll","inert test fixture, never loaded");
            const string corePackage = "[component.core]\nbinary=bin/wo_core.dll\nenabled=1\n";
            const string infrastructurePackage = "[component.infrastructure]\nbinary=bin/wo_infrastructure.dll\nenabled=";
            string configRoot = Path.Combine(runtime, "config");
            Write("configuration.ini", "[component.infrastructure]\npackage=world_overhaul\nenabled=1\n");
            Write("wo_packages.ini", corePackage + infrastructurePackage + "0\n");
            if (CoreCatalogueValidation.HasInfrastructureRegistration(configRoot))
                throw new Exception("Core used the stale Infrastructure registration from configuration.ini.");
            Write("wo_packages.ini", corePackage + infrastructurePackage + "1\n");
            if (!CoreCatalogueValidation.HasInfrastructureRegistration(configRoot))
                throw new Exception("Core missed the enabled Infrastructure package on Stable.");
            string newline=authored.Contains("\r\n")?"\r\n":"\n";
            string original=authored+(authored.EndsWith('\n')?"":newline)+"# Preserve future and Cyrillic text: Привет"+newline+"futureCoreOption=keep"+newline;
            original=CurrentSettingsText.Set(original,"enhancedVisuals","0");
            original=CurrentSettingsText.Set(original,"autoLod","0");
            original=CurrentSettingsText.Set(original,"autoLodMinTriangles","15000");
            original=CurrentSettingsText.Set(original,"UndergroundDigSteps","5");
            string[] removedSettings=["coreBuildMenu","showToollockerApproval",
                "wipNative","BuildingLoop","triggerTrace","enableGodMode"];
            foreach(string key in removedSettings)original=CurrentSettingsText.Set(original,key,"1");
            original=CurrentSettingsText.Set(original,"tutorials",null);
            original=CurrentSettingsText.Set(original,"hints",null);
            original+="# Preserve Core hint label"+newline+"HiNtS = \"FaLsE\""+newline;
            string path=Write("config/core/settings.ini",original,bom:true);
            byte[] originalBytes=File.ReadAllBytes(path);
            SelfTests.SuppressRemoteFeeds=true;SelfTests.SuppressSteamRefresh=true;
            Program.BuildApp().UseHeadless(new AvaloniaHeadlessPlatformOptions{UseHeadlessDrawing=false}).SetupWithoutStarting();
            var window=new MainWindow(game,launcherOnly:true);window.Show();Dispatcher.UIThread.RunJobs();
            void Open(){window.Navigate("core_general");Dispatcher.UIThread.RunJobs();}
            T Find<T>(string name) where T:Control=>window.GetVisualDescendants().OfType<T>().Single(x=>x.Name==name);
            TextBlock SectionHeading(StackPanel section,string title)=>section.GetVisualParent()!.GetVisualDescendants()
                .OfType<TextBlock>().Single(text=>text.Text==title);
            void Click(Button button)
            {
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
            }
            void Capture(string name)
            {
                using var shot=new RenderTargetBitmap(new PixelSize(1200,900),new Vector(96,96));
                shot.Render(window);
                shot.Save(Path.Combine(output,name+".png"));
            }
            int checks=0;
            void Check(bool condition,string message){checks++;if(!condition)throw new Exception(message);}
            void WaitForGuidanceSave(string expectedTutorials,string expectedHints)
            {
                bool Saved(){
                    string saved=File.ReadAllText(path);
                    return CurrentSettingsText.Read(saved,"tutorials")==expectedTutorials&&
                        CurrentSettingsText.Read(saved,"hints")==expectedHints;
                }
                // RunJobs does not process headless dispatcher timers.
                using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(3));
                using var poll=DispatcherTimer.Run(()=>{
                    if(!Saved())return true;
                    deadline.Cancel();
                    return false;
                },TimeSpan.FromMilliseconds(20));
                Dispatcher.UIThread.MainLoop(deadline.Token);
                Check(Saved(),$"Core autosave did not write tutorials={expectedTutorials} and hints={expectedHints}.");
            }
            void CheckDisclosures(bool playerExpanded,bool editorExpanded,bool creatorExpanded)
            {
                var states=new[]{("CorePlayerConfiguration",playerExpanded),("CoreEditorConfiguration",editorExpanded),
                    ("CoreCreatorConfiguration",creatorExpanded)};
                foreach(var (name,expanded) in states)
                    Check(Find<StackPanel>(name+"Body").IsEffectivelyVisible==expanded&&
                        Find<Button>("Toggle"+name).IsEffectivelyVisible&&
                        Find<TextBlock>(name+"ToggleLabel").Text==(expanded?"Hide settings":"Show settings"),
                        name+" has an incorrect disclosure state.");
            }
            Open();
            window.UpdateLayout();
            var back=Find<Button>("SettingsBack");
            Check(back.IsEnabled&&(back.Content is "Back"||back.GetVisualDescendants().OfType<TextBlock>().Any(text=>text.Text=="Back")),
                "Core settings Back is missing.");
            Check(!window.GetVisualDescendants().OfType<Button>().Any(b=>b.Content?.ToString() is "Save changes" or "Cancel"),
                "Core settings expose manual save or cancel.");
            Check(File.ReadAllBytes(path).SequenceEqual(originalBytes),"Opening Core settings changed the file.");
            var settings=Find<StackPanel>("CoreInlineSettings");
            var player=Find<Border>("CorePlayerConfiguration");
            var playerTitle=Find<TextBlock>("CorePlayerConfigurationTitle");
            var playerBody=Find<StackPanel>("CorePlayerConfigurationBody");
            var collapse=Find<Button>("ToggleCorePlayerConfiguration");
            var collapseLabel=Find<TextBlock>("CorePlayerConfigurationToggleLabel");
            var general=Find<StackPanel>("CoreGeneralSettings");
            var era=Find<StackPanel>("CoreEraSettings");
            var toolLocker=Find<StackPanel>("CoreToolLockerSettings");
            var editor=Find<Border>("CoreEditorConfiguration");
            var editorTitle=Find<TextBlock>("CoreEditorConfigurationTitle");
            var editorBody=Find<StackPanel>("CoreEditorConfigurationBody");
            var editorToggle=Find<Button>("ToggleCoreEditorConfiguration");
            var editorToggleLabel=Find<TextBlock>("CoreEditorConfigurationToggleLabel");
            var creator=Find<Border>("CoreCreatorConfiguration");
            var creatorTitle=Find<TextBlock>("CoreCreatorConfigurationTitle");
            var creatorBody=Find<StackPanel>("CoreCreatorConfigurationBody");
            var creatorToggle=Find<Button>("ToggleCoreCreatorConfiguration");
            var creatorToggleLabel=Find<TextBlock>("CoreCreatorConfigurationToggleLabel");
            Point? Center(Control control)=>control.TranslatePoint(new Point(control.Bounds.Width/2,control.Bounds.Height/2),player);
            var cards=new[]{player,editor,creator};
            Check(settings.Children.OfType<Border>().Where(cards.Contains).SequenceEqual(cards)&&
                cards.All(card=>card.Bounds.Width>0&&Math.Abs(card.Bounds.Width-settings.Bounds.Width)<1),
                "Player, editor, and creator configuration must be separate full-width cards in that order.");
            Check(!window.GetVisualDescendants().OfType<Border>().Any(border=>border.Name=="CoreAdvancedTools")&&
                !window.GetVisualDescendants().OfType<TextBlock>().Any(label=>label.Text=="Advanced tools"),
                "The Core Advanced tools sidebar is still present.");
            Check(playerTitle.Text=="Core player configuration"&&collapse.GetVisualAncestors().Contains(player)&&
                playerTitle.GetVisualParent() is Grid header&&ReferenceEquals(back.GetVisualParent(),header)&&
                ReferenceEquals(collapse.GetVisualParent(),header)&&
                Center(back) is { } backCenter&&Center(playerTitle) is { } titleCenter&&Center(collapse) is { } toggleCenter&&
                backCenter.X<titleCenter.X&&titleCenter.X<toggleCenter.X&&
                Math.Abs(backCenter.Y-titleCenter.Y)<2&&Math.Abs(toggleCenter.Y-titleCenter.Y)<2,
                "Back, the Core player configuration heading, and the show/hide button must appear in order on the same row.");
            Check(editorTitle.Text=="Core Editor configuration"&&editorTitle.GetVisualParent() is Grid editorHeader&&
                ReferenceEquals(editorToggle.GetVisualParent(),editorHeader)&&Grid.GetColumn(editorToggle)>Grid.GetColumn(editorTitle),
                "Core Editor configuration must have its own show/hide button to the right of its title.");
            Check(creatorTitle.Text=="Core creator configuration"&&creatorBody.GetVisualAncestors().Contains(creator)&&
                creatorTitle.GetVisualParent() is Grid creatorHeader&&
                creatorHeader.Children.Any(child=>Grid.GetColumn(child)>Grid.GetColumn(creatorTitle)&&
                    (ReferenceEquals(child,creatorToggle)||creatorToggle.GetVisualAncestors().Contains(child))),
                "Core creator configuration must have its own show/hide button to the right of its title.");
            Check(playerBody.GetVisualAncestors().Contains(player)&&
                new[]{general,era,toolLocker}.All(section=>section.GetVisualAncestors().Contains(playerBody)),
                "General settings, Era, and ToolLocker must be inside the collapsible player configuration.");
            var scenery=Find<CheckBox>("CurrentSetting_enhancedVisuals");
            var localBuildings=Find<CheckBox>("CurrentSetting_loadEditorBuildings");
            var tutorials=Find<CheckBox>("CurrentSetting_tutorials");
            var hints=Find<CheckBox>("CurrentSetting_hints");
            Check(new[]{scenery,localBuildings,tutorials,hints}.All(control=>control.GetVisualAncestors().Contains(general)),
                "Enhanced scenery, local editor buildings, tutorials and hints must be in General settings.");
            Check(!tutorials.IsThreeState&&!hints.IsThreeState&&tutorials.IsChecked==true&&hints.IsChecked==false,
                "Tutorials must default to on when absent, and a quoted, mixed-case false must turn hints off.");
            var headings=new[]{
                SectionHeading(general,"General settings"),SectionHeading(era,"Era"),SectionHeading(toolLocker,"ToolLocker")
            };
            var headingBrushes=headings.Select(heading=>heading.GetVisualAncestors().OfType<Border>().FirstOrDefault()?.Background).ToArray();
            Check(headingBrushes[0] is ISolidColorBrush referenceBrush&&
                headingBrushes.All(brush=>brush is ISolidColorBrush solid&&solid.Color==referenceBrush.Color),
                "Core settings subsection headers must share one background color.");
            Check(headings.All(heading=>playerTitle.FontSize>heading.FontSize),
                "The Core player configuration title must be more prominent than the subsection headers.");
            var threshold=Find<Slider>("CurrentSetting_autoLodMinTriangles");
            var lod=Find<CheckBox>("CurrentSetting_autoLod");
            var wages=Find<CheckBox>("CurrentSetting_workerWagesSettable");
            var excavationStages=Find<TextBox>("CurrentSetting_UndergroundDigSteps");
            Control[] underground=[
                Find<TextBox>("CurrentSetting_UndergroundProfileCell"),Find<TextBox>("CurrentSetting_UndergroundCap"),
                Find<TextBox>("CurrentSetting_UndergroundTolerance"),Find<TextBox>("CurrentSetting_UndergroundWaterMargin"),
                excavationStages,Find<ComboBox>("CurrentSetting_UndergroundEdge")
            ];
            Check(editorBody.GetVisualAncestors().Contains(editor)&&
                new Control[]{wages,lod,threshold}.All(control=>control.GetVisualAncestors().Contains(editorBody)),
                "The former Advanced settings must be in Core Editor configuration.");
            Check(underground.All(control=>control.GetVisualAncestors().Contains(creatorBody)),
                "All six Underground settings must remain in Core creator configuration.");
            bool IsComingSoon(Button button,string label)=>!button.IsEnabled&&button.Classes.Contains("comingSoon")&&
                button.GetVisualDescendants().OfType<TextBlock>().Select(text=>text.Text).SequenceEqual(new[]{label,"Coming soon"});
            var editConstruction=Find<Button>("EditConstruction");
            Check(ReferenceEquals(editorBody.Children.FirstOrDefault(),editConstruction)&&IsComingSoon(editConstruction,"Edit construction"),
                "Edit construction must appear as a disabled Coming soon button at the top of Core Editor configuration.");
            var creatorTools=Find<Grid>("CoreCreatorToolsGrid");
            (string Name,string Label)[] expectedTools=[
                ("EditCitizens","Edit Citizens"),("EditSounds","Edit Sounds"),("EditParticleEffects","Edit particle effects"),
                ("EditAnimations","Edit animations")
            ];
            var toolButtons=creatorTools.Children.OfType<Button>().ToArray();
            Check(creatorTools.GetVisualAncestors().Contains(creatorBody)&&
                creatorTools.TranslatePoint(default,creatorBody) is { } toolsOrigin&&
                underground[0].TranslatePoint(default,creatorBody) is { } undergroundOrigin&&toolsOrigin.Y<undergroundOrigin.Y,
                "Core creator tools must appear above the Underground settings inside the creator configuration.");
            Check(creatorTools.ColumnDefinitions.Count==2&&toolButtons.Length==expectedTools.Length&&
                toolButtons.Select(button=>button.Name).SequenceEqual(expectedTools.Select(tool=>tool.Name)),
                "The four Core creator tools must be in order in a two-column grid.");
            for(int i=0;i<toolButtons.Length;i++){
                var button=toolButtons[i];
                Check(Grid.GetRow(button)==i/2&&Grid.GetColumn(button)==i%2&&IsComingSoon(button,expectedTools[i].Label),
                    $"{button.Name} must retain its label and disabled Coming soon treatment in the expected grid cell.");
            }
            Check(!window.GetVisualDescendants().OfType<Control>()
                .Any(control=>removedSettings.Any(key=>control.Name=="CurrentSetting_"+key)),
                "The removed creator controls must be absent from the Core page.");
            var activation=Find<Border>("CoreEnabledOutline");
            Check(Find<ToggleSwitch>("CoreEnabled").GetVisualAncestors().Contains(activation),
                "The Core enable switch must have a Player outline.");
            var editToolLocker=Find<Button>("EditPermanentToolLocker");
            (Control Control,LauncherMode Mode)[] audienceControls=[
                (player,LauncherMode.Player),(activation,LauncherMode.Player),(editor,LauncherMode.ContentEditor),
                (collapse,LauncherMode.ContentEditor),(creator,LauncherMode.ContentCreator)
            ];
            Control[] settingControls=[scenery,localBuildings,tutorials,hints,Find<CoreEraExamples>("CoreEraExamples"),
                Find<CheckBox>("CurrentSetting_eraOn"),Find<CoreEraTimeline>("CoreEraTimeline"),
                Find<CheckBox>("CurrentSetting_toolLockerEnabled"),editToolLocker,wages,lod,threshold,..underground];
            foreach(var control in settingControls){
                var row=control.GetVisualAncestors().OfType<Border>().First();
                Check(row.Background is ISolidColorBrush solid&&solid.Color==Colors.White,
                    $"The backing for {control.Name} must be white.");
            }
            var dlcSelector=Find<Border>("CoreDlcSelector");
            var dlcNote=Find<Border>("CoreDlcVisibilityNote");
            Check(dlcSelector.Background is ISolidColorBrush dlcBrush&&dlcBrush.Color==Colors.White&&
                dlcSelector.Child is StackPanel dlcControls&&dlcControls.Children.OfType<WrapPanel>().Any(),
                "The DLC selector must use the same white backing as other settings.");
            Check(ReferenceEquals(dlcSelector.GetVisualParent(),dlcNote.GetVisualParent()),
                "The DLC information note must sit separately below the white selector.");
            Check(new[]{Find<Button>("Navigation_core"),Find<Button>("Navigation_create_content")}
                .All(button=>UiAudience.GetMinimumMode(button)==null&&!button.Classes.Contains("audienceOutline")),
                "Grouped launcher navigation buttons must use their group's outline.");
            var roleColors=new[]{Color.Parse("#397746"),Color.Parse("#AA7900"),Color.Parse("#256CAC")};
            foreach(var mode in Enum.GetValues<LauncherMode>())
            {
                UiAudience.SetCurrentMode(mode);
                Check(cards.All(card=>card.IsEffectivelyVisible)&&collapse.IsEffectivelyVisible&&collapse.IsEffectivelyEnabled,
                    $"{mode} mode must keep each Core card visible and the player Show/Hide button usable.");
                Check(cards.SelectMany(card=>card.GetVisualDescendants()).OfType<Control>()
                    .Where(control=>UiAudience.GetMinimumMode(control)!=null||control.Classes.Contains("audienceOutline"))
                    .SequenceEqual(new[]{collapse}),
                    $"{mode} mode must outline the Core cards and the differently assigned player Show/Hide button.");
                foreach(var (control,role) in audienceControls){
                    Check(UiAudience.GetMinimumMode(control)==role&&control.Classes.Contains("audienceOutline")&&
                        control.GetValue(Border.BorderBrushProperty) is ISolidColorBrush brush&&brush.Color==roleColors[(int)role]&&
                        control.GetValue(Border.BorderThicknessProperty)==new Thickness(2),
                        $"{control.Name ?? control.GetType().Name} must display its {role} outline in {mode} mode.");
                }
            }
            UiAudience.SetCurrentMode(LauncherMode.Player);
            Check(playerBody.IsEffectivelyVisible&&general.IsEffectivelyVisible&&era.IsEffectivelyVisible&&
                toolLocker.IsEffectivelyVisible&&collapseLabel.Text=="Hide settings"&&editorBody.IsEffectivelyVisible&&
                editorToggleLabel.Text=="Hide settings"&&editConstruction.IsEffectivelyVisible&&
                creatorBody.IsEffectivelyVisible&&creatorTools.IsEffectivelyVisible&&
                creatorToggleLabel.Text=="Hide settings",
                "Core player, editor, and creator configurations must start expanded.");
            Capture("core-general-settings");
            Click(collapse);
            Check(back.IsEffectivelyVisible&&playerTitle.IsEffectivelyVisible&&collapse.IsEffectivelyVisible&&collapseLabel.Text=="Show settings"&&
                !playerBody.IsEffectivelyVisible&&!general.IsEffectivelyVisible&&!era.IsEffectivelyVisible&&
                !toolLocker.IsEffectivelyVisible&&editorBody.IsEffectivelyVisible&&creatorBody.IsEffectivelyVisible,
                "Hiding player settings must preserve access to the player header, editor controls, and creator controls.");
            Capture("core-player-collapsed");
            Capture("core-all-audiences");
            var disclosureFace=collapse.GetVisualDescendants().OfType<ContentPresenter>()
                .Single(presenter=>presenter.Name=="PART_ContentPresenter");
            Check(collapse.Focus(NavigationMethod.Tab),"The player Show/Hide button must accept keyboard focus.");
            window.UpdateLayout();
            Check(disclosureFace.BorderBrush is ISolidColorBrush focusedBrush&&focusedBrush.Color==Color.Parse("#AA7900")&&
                !disclosureFace.BoxShadow.Equals(default(BoxShadows)),
                "Keyboard focus must remain visible alongside the player Show/Hide button's yellow outline.");
            back.Focus();
            UiAudience.SetCurrentMode(LauncherMode.Player);
            Click(editorToggle);
            Check(editorTitle.IsEffectivelyVisible&&editorToggle.IsEffectivelyVisible&&editorToggleLabel.Text=="Show settings"&&
                !editorBody.IsEffectivelyVisible&&!editConstruction.IsEffectivelyVisible&&
                !playerBody.IsEffectivelyVisible&&creatorBody.IsEffectivelyVisible&&creatorTools.IsEffectivelyVisible,
                "Hiding editor settings must only hide its body and retain the existing player and creator states.");
            Capture("core-editor-collapsed");
            Click(creatorToggle);
            Check(creatorTitle.IsEffectivelyVisible&&creatorToggle.IsEffectivelyVisible&&creatorToggleLabel.Text=="Show settings"&&
                !creatorBody.IsEffectivelyVisible&&!creatorTools.IsEffectivelyVisible&&
                !playerBody.IsEffectivelyVisible&&!editorBody.IsEffectivelyVisible,
                "Hiding creator settings must only hide its body and retain the existing player and editor states.");
            Capture("core-creator-collapsed");
            Click(collapse);
            Check(playerBody.IsEffectivelyVisible&&general.IsEffectivelyVisible&&era.IsEffectivelyVisible&&
                toolLocker.IsEffectivelyVisible&&collapseLabel.Text=="Hide settings"&&
                !editorBody.IsEffectivelyVisible&&!creatorBody.IsEffectivelyVisible,
                "Showing player settings must restore its body while leaving the editor and creator collapsed.");
            Click(editorToggle);
            Check(playerBody.IsEffectivelyVisible&&editorBody.IsEffectivelyVisible&&editorToggleLabel.Text=="Hide settings"&&
                editConstruction.IsEffectivelyVisible&&!creatorBody.IsEffectivelyVisible&&!creatorTools.IsEffectivelyVisible,
                "Showing editor settings must retain the existing player and creator states.");
            Click(creatorToggle);
            Check(playerBody.IsEffectivelyVisible&&editorBody.IsEffectivelyVisible&&creatorBody.IsEffectivelyVisible&&
                creatorTools.IsEffectivelyVisible&&creatorToggleLabel.Text=="Hide settings",
                "Showing creator settings must restore its body while leaving the player and editor expanded.");
            Check(scenery.IsChecked==false&&lod.IsChecked==false&&threshold.Value==15000&&excavationStages.Text=="5",
                "Core did not display the saved scenery, LOD, and excavation settings.");
            tutorials.IsChecked=false;
            hints.IsChecked=true;
            WaitForGuidanceSave("0","1");
            tutorials.IsChecked=true;
            hints.IsChecked=false;
            WaitForGuidanceSave("1","0");
            scenery.IsChecked=true;
            tutorials.IsChecked=false;
            hints.IsChecked=true;
            lod.IsChecked=true;
            threshold.Value=19000;
            excavationStages.Text="7";
            Click(creatorToggle);
            Click(creatorToggle);
            Click(collapse);
            Click(editorToggle);
            Click(editorToggle);
            Check(scenery.IsChecked==true&&ReferenceEquals(Find<Slider>(threshold.Name!),threshold)&&
                lod.IsChecked==true&&threshold.Value==19000&&ReferenceEquals(Find<TextBox>(excavationStages.Name!),excavationStages)&&
                excavationStages.Text=="7"&&!playerBody.IsEffectivelyVisible,
                "Collapsing Core cards discarded a player, editor, or creator edit.");
            Click(editorToggle);
            Click(creatorToggle);
            Click(back);
            string expected=CurrentSettingsText.Set(CurrentSettingsText.Set(original,"autoLod","1"),"autoLodMinTriangles","19000");
            expected=CurrentSettingsText.Set(expected,"enhancedVisuals","1");
            expected=CurrentSettingsText.Set(expected,"UndergroundDigSteps","7");
            expected=CurrentSettingsText.Set(expected,"tutorials","0");
            expected=expected.Replace("HiNtS = \"FaLsE\""+newline,"HiNtS = 1"+newline,StringComparison.Ordinal);
            byte[] expectedBytes=[..new UTF8Encoding(true).GetPreamble(),..Encoding.UTF8.GetBytes(expected)];
            Check(File.ReadAllBytes(path).SequenceEqual(expectedBytes),"Core Back failed to save or changed unrelated bytes.");
            Check(!window.OwnedWindows.Any()&&!window.GetVisualDescendants().OfType<Slider>().Any(s=>s.Name==threshold.Name),"Core Back did not navigate on a valid edit.");
            Open();
            Check(Find<CheckBox>("CurrentSetting_enhancedVisuals").IsChecked==true&&
                Find<CheckBox>("CurrentSetting_tutorials").IsChecked==false&&Find<CheckBox>("CurrentSetting_hints").IsChecked==true&&
                Find<CheckBox>("CurrentSetting_autoLod").IsChecked==true&&Find<Slider>("CurrentSetting_autoLodMinTriangles").Value==19000&&
                Find<TextBox>("CurrentSetting_UndergroundDigSteps").Text=="7",
                "Core player, editor, and creator changes did not reopen.");
            CheckDisclosures(false,false,false);
            Click(Find<Button>("ToggleCorePlayerConfiguration"));
            var previousPlayerBody=Find<StackPanel>("CorePlayerConfigurationBody");
            Open();
            Check(!ReferenceEquals(previousPlayerBody,Find<StackPanel>("CorePlayerConfigurationBody")),
                "Reopening the active Core page must recreate the configuration controls for this test.");
            CheckDisclosures(true,false,false);
            var pageScroll=Find<ScrollViewer>("PageScroll");
            var toolLockerHeading=SectionHeading(Find<StackPanel>("CoreToolLockerSettings"),"ToolLocker");
            var toolLockerOrigin=toolLockerHeading.TranslatePoint(default,pageScroll) ??
                throw new InvalidOperationException("The ToolLocker heading is detached from the Core page.");
            pageScroll.Offset=new Vector(0,Math.Max(0,pageScroll.Offset.Y+toolLockerOrigin.Y-20));
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            Capture("core-toollocker");
            window.Close();Dispatcher.UIThread.RunJobs();
            window=new MainWindow(game,launcherOnly:true);window.Show();Dispatcher.UIThread.RunJobs();
            Open();
            CheckDisclosures(true,true,true);
            Check(File.ReadAllBytes(path).SequenceEqual(expectedBytes),"Restoring disclosure states must preserve Core settings bytes.");
            window.Close();Dispatcher.UIThread.RunJobs();
            string unsupported=CurrentSettingsText.Set(expected,"hints","false ; Keep hint note");
            unsupported=CurrentSettingsText.Set(unsupported,"tutorials","0 # Keep tutorial note");
            Write("config/core/settings.ini",unsupported,bom:true);
            byte[] unsupportedBytes=File.ReadAllBytes(path);
            window=new MainWindow(game,launcherOnly:true);window.Show();Dispatcher.UIThread.RunJobs();
            Open();
            tutorials=Find<CheckBox>("CurrentSetting_tutorials");
            hints=Find<CheckBox>("CurrentSetting_hints");
            Check(tutorials.IsChecked==true&&hints.IsChecked==true&&File.ReadAllBytes(path).SequenceEqual(unsupportedBytes),
                "Inline notes are part of the native Core value. Show the on fallback and retain the rows on open.");
            tutorials.IsChecked=false;
            hints.IsChecked=false;
            Click(Find<Button>("SettingsBack"));
            string repaired=expected.Replace("HiNtS = 1"+newline,"# Keep hint note"+newline+"HiNtS = 0"+newline,StringComparison.Ordinal)
                .Replace("tutorials=0"+newline,"# Keep tutorial note"+newline+"tutorials=0"+newline,StringComparison.Ordinal);
            byte[] repairedBytes=[..new UTF8Encoding(true).GetPreamble(),..Encoding.UTF8.GetBytes(repaired)];
            Check(File.ReadAllBytes(path).SequenceEqual(repairedBytes),
                "Editing a row with an inline note must save a native boolean and preserve the note as a full-line comment.");
            Open();
            Check(Find<CheckBox>("CurrentSetting_tutorials").IsChecked==false&&Find<CheckBox>("CurrentSetting_hints").IsChecked==false,
                "The repaired tutorial and hint rows must reopen as off.");
            window.Close();Dispatcher.UIThread.RunJobs();
            if(source!=null&&sourceBytes!=null)
                Check(File.ReadAllBytes(source).SequenceEqual(sourceBytes),"The source installation was changed by the fixture test.");
            File.WriteAllText(Path.Combine(output,"result.json"),JsonSerializer.Serialize(new{passed=true,checks},new JsonSerializerOptions{WriteIndented=true}));
            Console.WriteLine($"Core layout, autosave and Back: {checks} checks passed.");return 0;
        }catch(Exception error){Console.Error.WriteLine(error);return 1;}
    }
}
