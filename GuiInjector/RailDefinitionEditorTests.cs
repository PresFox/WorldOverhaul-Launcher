using System.Security.Cryptography;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace WorldOverhaul.Injector;

internal static class RailDefinitionEditorTests
{
    static readonly (string Family,string Id)[] Samples=[("rails","rail_wood"),("rails","rail_eletric"),
        ("rails","rail_tunel"),("rail_bridges","rail_bridge"),("rail_bridges","rail_bridge_curved"),("rail_bridges","rail_bridge_monorail"),("rail_bridges","rail_bridge_maglev_basic"),
        ("rail_bridges","rail_bridge_narrow_gauge_basic"),("rail_bridges","rail_bridge_narrow_gauge_curved")];
    const string TrackPhase="SOVIET_CONSTRUCTION_RAILWAY_LAYING";
    const string NarrowTrackPhase="SOVIET_CONSTRUCTION_NGRAIL_LAYING";
    const string WirePhase="SOVIET_CONSTRUCTION_WIRE_LAYING";
    const string NarrowWirePhase="SOVIET_CONSTRUCTION_NGRAIL_WIRING";

    internal static int Run(string runtime,string output,string? catalogue=null,bool bridgePricingOnly=false)
    {
        runtime=Path.GetFullPath(runtime);output=Path.GetFullPath(output);
        Check(!Path.Exists(output)&&!output.StartsWith(runtime+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase),"Use a new isolated output directory.");
        string game=Path.Combine(output,"fixture"),copyRuntime=Path.Combine(game,"WorldOverhaul"),liveRoot=Path.Combine(runtime,"config/infrastructure"),root=Path.Combine(copyRuntime,"config/infrastructure");
        string catalogueSource=Path.GetFullPath(catalogue??Path.Combine(runtime,"vfx/infrastructure/content/rail_bridges"));
        Check(File.Exists(Path.Combine(catalogueSource,"bridges.json")),"Rail bridge regression requires an installed catalogue or --catalogue pointing to its staged rail_bridges folder.");
        var sources=Samples.Select(s=>(Sample:s,Source:InfrastructureDefinitions.Read(liveRoot,s.Family).Single(d=>RoadText.Get(d.Original,"INTERNAL_NAME")==s.Id))).ToArray();
        string[] donorIds=["rail_concrete","rail_eletric_wood","rail_narrow_gauge","rail_narrow_gauge_electric","rail_bridge_wood",
            "rail_bridge_wood_t","rail_bridge_t","rail_bridge_new1_t","rail_bridge_narrow_gauge_basic_electric"];
        var donors=new[]{"rails","rail_bridges"}.SelectMany(family=>InfrastructureDefinitions.Read(liveRoot,family))
            .Where(definition=>donorIds.Contains(RoadText.Get(definition.Original,"INTERNAL_NAME"),StringComparer.Ordinal)).ToArray();
        var protectedFiles=sources.SelectMany(s=>Directory.EnumerateFiles(Path.GetDirectoryName(s.Source.Path)!,"*",SearchOption.AllDirectories))
            .Concat(donors.Select(d=>d.Path))
            .Concat(Directory.EnumerateFiles(Path.Combine(liveRoot,"rails/profiles"),"*",SearchOption.AllDirectories))
            .Concat(Directory.EnumerateFiles(catalogueSource,"*",SearchOption.AllDirectories)).Distinct().ToDictionary(p=>p,Hash);
        Directory.CreateDirectory(output);
        CopyTree(Path.Combine(runtime,"vfx/infrastructure"),Path.Combine(copyRuntime,"vfx/infrastructure"));
        CopyTree(catalogueSource,Path.Combine(copyRuntime,"vfx/infrastructure/content/rail_bridges"));
        CopyTree(Path.Combine(runtime,"vfx/launcher"),Path.Combine(copyRuntime,"vfx/launcher"));
        CopyTree(Path.Combine(runtime,"config/resources"),Path.Combine(copyRuntime,"config/resources"));
        // Match the isolated surface-editor fixture when this development runtime
        // has no resource catalogue installed. These are picker identities only.
        string fixtureResources=Path.Combine(copyRuntime,"config/resources/native");
        if(!Directory.Exists(fixtureResources)) {
            Directory.CreateDirectory(fixtureResources);
            foreach(string id in new[]{"workers","gravel","bricks","steel","concrete","prefabpanels"})
                File.WriteAllText(Path.Combine(fixtureResources,id+".ini"),"$INTERNAL_NAME "+id+"\n$ICON "+id+".png\n");
        }
        foreach(string directory in Directory.EnumerateDirectories(liveRoot)) {
            string name=Path.GetFileName(directory),relative=name is "_profiles" or "connections"?name:Path.Combine(name,"profiles");
            CopyTree(Path.Combine(liveRoot,relative),Path.Combine(root,relative));
        }
        foreach(var entry in sources)CopyTree(Path.GetDirectoryName(entry.Source.Path)!,Path.GetDirectoryName(Path.Combine(root,Path.GetRelativePath(liveRoot,entry.Source.Path)))!);
        foreach(var donor in donors)CopyFile(donor.Path,Path.Combine(root,Path.GetRelativePath(liveRoot,donor.Path)));
        string media=Path.Combine(Directory.GetParent(runtime)!.FullName,"media_soviet"),copyMedia=Path.Combine(game,"media_soviet");Directory.CreateDirectory(copyMedia);
        CopyFile(Path.Combine(media,"editor/bottomtab_railways.png"),Path.Combine(copyMedia,"editor/bottomtab_railways.png"));
        foreach(string mtl in Directory.EnumerateFiles(game,"*.mtl",SearchOption.AllDirectories).ToArray())
            foreach(Match match in Regex.Matches(File.ReadAllText(mtl),@"(?mi)^[ \t]*\$TEXTURE(?:_NOMIP)?[ \t]+\d+[ \t]+(\S+)")) {
                string relative=match.Groups[1].Value,source=Configuration.Within(media,relative);if(File.Exists(source))CopyFile(source,Configuration.Within(copyMedia,relative));
            }
        SelfTests.SuppressSteamRefresh=true;SelfTests.SuppressRemoteFeeds=true;
        var initialUiMode=UiAudience.CurrentMode;
        InjectorConfiguration.LoadOrCreate(copyRuntime).SaveUiMode(LauncherMode.ContentCreator);
        UiAudience.SetCurrentMode(LauncherMode.ContentCreator);
        Program.BuildApp().UseHeadless(new AvaloniaHeadlessPlatformOptions {UseHeadlessDrawing=false}).SetupWithoutStarting();
        var passed=new List<object>();var failures=new List<string>();
        string profile=Path.Combine(root,"rails/profiles/rail_classes.ini"),profileHash=Hash(profile);
        try {
            try {
                var source=sources.Single(s=>s.Sample.Id=="rail_wood").Source;
                TestRailRecipe(root,Path.Combine(root,Path.GetRelativePath(liveRoot,source.Path)));
                passed.Add(new {Family="rails",Id="rail_recipe_regression",classAndPowerRecipe=true,readOnlyCatalogueCosts=true,productionSave=true});
            }catch(Exception error){failures.Add("rail class and power recipe: "+error.Message);Console.WriteLine("FAIL rail class and power recipe: "+error);}
            try {
                TestGuidewayCatalogue(root,copyRuntime);
                passed.Add(new {Family="rail_bridges",Id="guideway_catalogue_regression",browserScope=true,typeScope=true,productionSave=true});
            }catch(Exception error){failures.Add("guideway catalogue: "+error.Message);Console.WriteLine("FAIL guideway catalogue: "+error);}
            // The type picker test continues from the edited railway bridge.
            foreach(var entry in sources.Where(e=>!bridgePricingOnly||e.Sample.Id=="rail_bridge")) {
                var sample=entry.Sample;string path=Path.Combine(root,Path.GetRelativePath(liveRoot,entry.Source.Path));
                DefinitionDraft Open()=>new(root,sample.Family,InfrastructureDefinitions.Parse(path,File.ReadAllText(path),sample.Family)!);
                MainWindow? window=null;
                try {
                    var original=Open();string untouched=original.Text;
                    string openingRecipe=DefinitionPricing.BaseText(original);
                    bool elevated=sample.Id is "rail_bridge_monorail" or "rail_bridge_maglev_basic";
                    bool bridge=sample.Family=="rail_bridges"&&!elevated;
                    if(sample.Id.StartsWith("rail_bridge_narrow_gauge",StringComparison.Ordinal))
                        Check(RailBridgeTypeLibrary.Match(copyRuntime,original).Entry==null,"Excluded narrow-gauge structure was relabelled as a catalogue type.");
                    string selectedClass=original.Get("RAIL_CLASS")=="CONVENTIONAL_WOOD"?"CONVENTIONAL_CONCRETE":original.Get("RAIL_CLASS")=="CONVENTIONAL_CONCRETE"?"CONVENTIONAL_WOOD":original.Get("RAIL_CLASS")!;
                    var old=Project(original,"old");var late=Project(original,"late");
                    Check(old.GetProperty("base").GetRawText()==late.GetProperty("base").GetRawText()&&original.Text==untouched&&!original.Dirty,"Era preview changed authored rail recipe.");
                    Check(late.GetProperty("total").GetArrayLength()>0,"Rail cost projection is empty.");
                    window=Create(path);bool closed=false;window.Closed+=(_,_)=>closed=true;window.Show();Wait(()=>Controls<TabControl>(window).Any(t=>t.Name=="RailDefinitionTabs"),"Rail tabs did not open: "+sample.Id);
                    var tabs=Named<TabControl>(window,"RailDefinitionTabs");
                    bool integrated=original.Get("FORM")=="TUNNEL"||string.IsNullOrWhiteSpace(original.ReadRailClass()!.Settings.GetValueOrDefault("CATANARY_SET"));
                    Check(Named<ComboBox>(window,"Electrification").Items.Contains("Integrated")==integrated,
                        "Integrated power availability does not match the definition form and class catenary set.");
                    Check(tabs.ItemCount==2&&tabs.SelectedIndex==0&&Shown(Named<StackPanel>(window,"RailLineSettings")),"Rail did not open settings tab.");
                    Check(!Shown(Named<StackPanel>(window,"RailConstructionPage")),"Construction tab is initially visible.");
                    Check(!Controls<ComboBox>(window).Any(c=>c.Name=="Railclass"&&Shown(c)),"Rail class must use the dedicated picker, not an inline combo.");
                    var advanced=Controls<Button>(window).Single(b=>b.Content is TextBlock t&&t.Text?.EndsWith("Advanced settings",StringComparison.Ordinal)==true);
                    var advancedBody=((StackPanel)advanced.Parent!).Children.OfType<StackPanel>().Last();Check(!advancedBody.IsVisible,"Advanced settings starts expanded.");
                    Check(!Controls<Control>(window).Any(c=>c.Name is "RailDefinitionModelCards" or "RailDefinitionAssetCards" or "InheritedRailAssets"&&Shown(c)),"Definition-local model cards leaked onto the main page.");
                    if(elevated) Check(!Controls<Control>(window).Any(control=>control.Name=="RailBridgeSummary"),
                        "Elevated guideway exposed the railway bridge type settings.");
                    var classSummary=Named<Control>(window,"RailClassSummary");Check(Shown(classSummary),"Rail class summary is not visible.");
                    string originalSummary=Summary(classSummary),draftName=entry.Source.Name+" regression";
                    Named<TextBox>(window,"DefinitionName").Text=draftName;Pump();
                    {
                        Window PickClass() {
                            Click(Named<Button>(window,"ChangeRailClass"));
                            Wait(()=>window.OwnedWindows.Any(w=>w.Name=="RailClassPicker"),"Rail class picker did not open.");
                            return window.OwnedWindows.Single(w=>w.Name=="RailClassPicker");
                        }
                        var picker=PickClass();
                        var available=Controls<Button>(picker).Where(button=>button.Name?.StartsWith("ClassPick_")==true)
                            .Select(button=>button.Name!["ClassPick_".Length..]).ToArray();
                        var currentClass=original.ReadRailClass()!;
                        var expected=new RailClassLibrary(copyRuntime).Load().Where(profile=>profile.Id==currentClass.Id||
                            MainWindow.SharesUpgradeCategory(profile,currentClass)).Select(profile=>profile.Id);
                        Check(available.ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(expected),
                            "Rail picker choices do not match the selected class's upgrade category.");
                        if(elevated)Check(available.SequenceEqual(new[]{currentClass.Id}),"Guideway picker must show only its own class.");

                        // The class edit action belongs to the shared track/bridge class picker.
                        // Exercise it with an explicitly selected, compatible non-Metro profile,
                        // then cancel the nested edit and verify both layers of draft state.
                        var previousMode=UiAudience.CurrentMode;
                        string profileBefore=Hash(profile);
                        try {
                            var create=Named<Control>(picker,"RailClassCreateNew");
                            Check(UiAudience.GetMinimumMode(create)==LauncherMode.ContentCreator&&Shown(create)&&!create.IsEnabled&&
                                Controls<TextBlock>(create).Any(text=>text.Text=="(coming soon)"),
                                "Create-new rail class tile must be visible to ContentCreator and disabled as Coming soon.");
                            UiAudience.SetCurrentMode(LauncherMode.Player);Pump();
                            Check(!Shown(create),"Create-new rail class tile leaked into Player mode.");
                            UiAudience.SetCurrentMode(LauncherMode.ContentEditor);Pump();
                            Check(Shown(Named<Control>(picker,"RailClassCreateNew"))==false,
                                "Create-new rail class tile leaked into ContentEditor mode.");
                            var edit=Named<Button>(picker,"EditSelectedRailClass");
                            Check(UiAudience.GetMinimumMode(edit)==LauncherMode.ContentEditor,
                                "Rail class Edit action must be available to ContentEditor.");
                            string editableClass=available.First(id=>id!="METRO");
                            Click(Named<Button>(picker,"ClassPick_"+editableClass));
                            Check(edit.IsEnabled,"Edit remained disabled for a selected compatible non-Metro class.");
                            Click(edit);
                            Wait(()=>picker.OwnedWindows.Any(w=>w.Name=="RailClassPickerEditor"),
                                "The shared class picker did not open its nested class editor.");
                            var classEditor=picker.OwnedWindows.Single(w=>w.Name=="RailClassPickerEditor");
                            Check(Named<Control>(classEditor,"RailClassEditor") is BasicRailClassEditor&&
                                Named<TabControl>(classEditor,"RailClassSettingsTabs").ItemCount==2&&
                                Named<Button>(classEditor,"CancelRailClass")!=null&&Named<Button>(classEditor,"SaveRailClass")!=null,
                                "Nested picker editor did not contain the existing Basic/Advanced editor controls.");
                            var radius=Named<NumericUpDown>(classEditor,"RailClass_MinimumRadius");
                            radius.Value=(radius.Value??40)+1;Pump();
                            Click(Named<Button>(classEditor,"CancelRailClass"));
                            Wait(()=>classEditor.OwnedWindows.Any(w=>w.Title=="Unsaved changes"),"Missing nested discard guard.");
                            Click(Controls<Button>(classEditor.OwnedWindows.Single(w=>w.Title=="Unsaved changes"))
                                .Single(b=>b.Content as string=="Discard changes"));
                            Wait(()=>!classEditor.IsVisible,"Nested rail class editor did not cancel.");
                            Check(picker.IsVisible&&Named<TextBlock>(picker,"RailClassPickerSelection").Text?.Contains(editableClass,StringComparison.Ordinal)==true,
                                "Cancelling nested edit did not return to the picker with its selection intact.");
                            Check(Summary(Named<Control>(window,"RailClassSummary"))==originalSummary&&
                                Named<TextBox>(window,"DefinitionName").Text==draftName&&Hash(profile)==profileBefore,
                                "Cancelling nested edit changed the pending definition, selected class, or profile file.");
                        } finally { UiAudience.SetCurrentMode(previousMode);Pump(); }
                        Click(Named<Button>(picker,"ClassPick_"+selectedClass));
                        Check(Summary(Named<Control>(window,"RailClassSummary"))==originalSummary,"Picker selection changed the draft before confirmation. Before: "+originalSummary+"; after: "+Summary(Named<Control>(window,"RailClassSummary")));
                        Click(Named<Button>(picker,"CancelRailClass"));Wait(()=>!picker.IsVisible,"Rail class picker did not cancel.");
                        Check(Summary(Named<Control>(window,"RailClassSummary"))==originalSummary&&Named<TextBox>(window,"DefinitionName").Text==draftName,"Cancel changed class or lost the existing draft.");
                        picker=PickClass();Click(Named<Button>(picker,"ClassPick_"+selectedClass));Click(Named<Button>(picker,"SelectRailClass"));
                        Wait(()=>!picker.IsVisible,"Rail class picker did not accept.");
                    }
                    var selectedProfile=new RailClassLibrary(copyRuntime).Load().Single(p=>p.Id==selectedClass);
                    Wait(()=>Summary(Named<Control>(window,"RailClassSummary")).Contains(selectedProfile.Name,StringComparison.Ordinal),"Accepted class details did not refresh.");
                    string acceptedSummary=Summary(Named<Control>(window,"RailClassSummary"));
                    Check(acceptedSummary.Contains(selectedClass,StringComparison.Ordinal),"Class summary omits the selected class ID.");
                    Check(acceptedSummary.Contains(selectedProfile.Gauge.ToString("0.###",System.Globalization.CultureInfo.CurrentCulture),StringComparison.Ordinal),"Class summary omits the selected gauge.");
                    if(!bridge) {
                        var trackWidth=selectedProfile.TrackWidth.ToString("0.###",CultureInfo.CurrentCulture);
                        Check(Controls<TextBlock>(Named<Control>(window,"RailClassSummary")).Any(t=>Shown(t)&&
                            t.Text?.Contains("Track width",StringComparison.OrdinalIgnoreCase)==true&&
                            t.Text.Contains(trackWidth+" m",StringComparison.Ordinal)),
                            "The class summary does not display the inherited track width.");
                        Check(!Controls<Control>(window).Any(c=>c.Name is "RailBridgeWidth" or "RailBridgeMinimumWidth"
                            or "IncreaseRailBridgeWidth" or "DecreaseRailBridgeWidth"),
                            "Track settings include bridge width controls.");
                    }
                    if(MainWindow.RailClassMaximumTrackSpeed(selectedProfile) is double classSpeed)
                    {
                        Check(acceptedSummary.Contains(classSpeed.ToString("0.###",System.Globalization.CultureInfo.CurrentCulture),StringComparison.Ordinal),"Class summary omits maximum track speed.");
                        if(original.Get("RAIL_CLASS")!=selectedClass&&double.TryParse(original.Get("MAX_SPEED"),out double originalSpeed)&&originalSpeed>classSpeed)
                            Check(Named<TextBox>(window,"MAX_SPEED").Text==classSpeed.ToString("R",System.Globalization.CultureInfo.InvariantCulture),"Class change did not refresh the reduced maximum speed.");
                    }
                    Check(Named<TextBox>(window,"DefinitionName").Text==draftName,"Accepting class lost the existing draft.");
                    Check(File.ReadAllText(path)==untouched,"Class picker wrote the definition before Save.");
                    Click(advanced);
                    Check(advancedBody.IsVisible,"Rail Advanced did not expand.");
                    Check(!Controls<Expander>(advancedBody).Any(e=>e.Header?.ToString()=="Models & textures")
                        && !Controls<RailUpgradeEditor>(advancedBody).Any(),"Rail Advanced still contains asset or upgrade controls.");
                    foreach(var field in Controls<TextBox>(advancedBody).Where(c=>c.IsEffectivelyEnabled&&!c.IsReadOnly&&!string.IsNullOrEmpty(c.Name)))
                        Check(original.Get(field.Name!)!=null,"Rail Advanced invented an unauthored property: "+field.Name);
                    if(bridge) {
                        Check(!Summary(Named<Control>(window,"RailBridgeSummary")).Contains("Compatible rail classes",StringComparison.OrdinalIgnoreCase),"Main bridge summary still displays the catalogue compatibility list.");
                        foreach(string widthControl in new[]{"RailBridgeWidth","RailBridgeMinimumWidth","IncreaseRailBridgeWidth","DecreaseRailBridgeWidth"}) {
                            var control=Named<Control>(window,widthControl);
                            Check(Shown(control)&&!control.GetLogicalAncestors().Contains(advancedBody),"Bridge width control is not in the basic settings: "+widthControl);
                        }
                        if(original.Get("DECK_VERTICAL_OFFSET")!=null) {
                            var deckOffset=Named<TextBox>(window,"DECK_VERTICAL_OFFSET");
                            Check(deckOffset.GetLogicalAncestors().Contains(advancedBody),"Deck vertical offset must be under Advanced settings.");
                        }
                        var alignment=Named<TextBlock>(window,"RailBridgeAlignment");
                        Check(Shown(alignment)&&alignment.Text?.Contains(original.Get("CURVED_ALIGNMENT")!=null?"curved":"straight",StringComparison.OrdinalIgnoreCase)==true,"Read-only bridge alignment does not describe the definition.");
                        Check(!Controls<CheckBox>(window).Any(c=>c.Name=="CURVED_ALIGNMENT"&&c.IsEnabled),"Bridge alignment must not be editable.");
                        Check(!Controls<TextBox>(window).Any(c=>c.Name is "InheritedBridgeGrade" or "InheritedBridgeRadius"),
                            "Inherited rail class limits appeared in the definition editor.");
                    }
                    Check(string.IsNullOrEmpty(Named<TextBlock>(window,"DefinitionEditorError").Text),"Class selection failed: "+Named<TextBlock>(window,"DefinitionEditorError").Text);
                    Named<TextBox>(window,"MAX_SPEED").Text="81";
                    Named<TextBox>(window,"DefinitionName").Text=entry.Source.Name+" regression";
                    string extra=sample.Id=="rail_tunel"?"TUNNEL_TUBE_HEIGHT":sample.Family=="rail_bridges"?"TRACK_VERTICAL_OFFSET":"TEXTURE_V_SCALE";
                    string extraValue=extra=="TUNNEL_TUBE_HEIGHT"?"6.25":extra=="TRACK_VERTICAL_OFFSET"?"-0.1":"0.065";
                    Named<TextBox>(window,extra).Text=extraValue;
                    if(sample.Id=="rail_bridge_monorail")Named<TextBox>(window,"MAX_SPAN_LENGTH").Text="180";
                    Pump();Click(advanced);
                    var preview=Named<DefinitionAssetPreview>(window,"DefinitionAssetPreview");
                    var previewHost=(Grid)preview.Parent!;
                    var previewRow=previewHost.RowDefinitions[Grid.GetRow(preview)];
                    var editorScroll=Named<ScrollViewer>(window,"RoadDefinitionScroll");
                    window.UpdateLayout();
                    double settingsPreviewHeight=previewRow.ActualHeight;
                    Check(Shown(preview)&&settingsPreviewHeight>0,"Rail settings preview did not open.");
                    tabs.SelectedIndex=1;Pump();window.UpdateLayout();
                    Check(Shown(Named<StackPanel>(window,"RailConstructionPage"))&&!Shown(Named<StackPanel>(window,"RailLineSettings")),"Rail cost tab routing failed.");
                    Check(!Shown(preview)&&previewRow.ActualHeight<0.01,"The rail cost tab did not collapse its preview row.");
                    Check(Math.Abs(editorScroll.Bounds.Bottom-previewHost.Bounds.Height)<0.01,
                        "The rail cost tab left empty space below its scroll area.");
                    Check(ReferenceEquals(preview.Parent,previewHost),"Entering construction costs detached the preview.");
                    var costProjection=Named<StackPanel>(window,"EraConstructionCosts");
                    Grid[] TotalTables()=>Controls<Grid>(costProjection).Where(g=>g.Name=="ConstructionTotals").ToArray();
                    Grid[] WaitForTotals(Grid[] previous) {
                        Grid[] totals=[];
                        Wait(()=>{
                            Check(!Controls<TextBlock>(costProjection).Any(t=>t.Text?.StartsWith("Cost calculation unavailable:",StringComparison.Ordinal)==true),
                                "Rail construction cost UI reports a calculation failure.");
                            totals=TotalTables();
                            return totals.Length>0&&!totals.SequenceEqual(previous);
                        },"Rail construction totals did not refresh.");
                        return totals;
                    }
                    var beforeModifier=TotalTables();
                    Named<Slider>(window,"CostModifier").Value=140;Pump();
                    var totals=WaitForTotals(beforeModifier);
                    Check(!Controls<ComboBox>(window).Any(c=>c.Name=="ConstructionViewingEra"&&Shown(c)),
                        "Rail construction costs still display the Viewing era dropdown.");
                    var selector=Named<StackPanel>(costProjection,"ConstructionEraButtons");
                    var buttons=selector.Children.OfType<ToggleButton>().ToArray();
                    Check(Shown(selector)&&selector.Parent is StackPanel header&&header.Children.OfType<TextBlock>().Any(t=>t.Text=="Total"),
                        "Rail price eras are missing beside Total.");
                    Check(buttons.Select(b=>b.Content?.ToString()).SequenceEqual(new[]{"1920","1950","1980"})&&
                        buttons.Count(b=>b.IsChecked==true)==1&&buttons[1].IsChecked==true,"Rail price eras did not start on 1950.");
                    string?[] Prices(Grid[] tables)=>tables.SelectMany(table=>table.Children.OfType<Border>()
                        .Where(cell=>Grid.GetRow(cell)>0&&Grid.GetColumn(cell)>=table.ColumnDefinitions.Count-2)
                        .Select(cell=>(cell.Child as TextBlock)?.Text)).ToArray();
                    var midPrices=Prices(totals);
                    foreach(int index in new[]{0,2,1}) {
                        Click(buttons[index]);
                        totals=WaitForTotals(totals);
                        Check(buttons.Count(b=>b.IsChecked==true)==1&&buttons[index].IsChecked==true,
                            "Rail price eras lost the selected year during recalculation.");
                        if(sample.Id is "rail_bridge" or "rail_wood") {
                            var prices=Prices(totals);
                            Check(prices.Length>0&&prices.All(price=>!string.IsNullOrWhiteSpace(price)&&price!="Unavailable")&&
                                prices.SequenceEqual(midPrices)==(index==1),"Rail currency amounts did not reflect the selected era.");
                        }
                    }
                    tabs.SelectedIndex=0;Pump();window.UpdateLayout();
                    Wait(()=>{
                        window.UpdateLayout();
                        return Math.Abs(previewRow.ActualHeight-settingsPreviewHeight)<0.01;
                    },"Returning to settings did not restore the rail preview row height.");
                    Check(ReferenceEquals(Named<DefinitionAssetPreview>(window,"DefinitionAssetPreview"),preview)&&Shown(preview)&&
                        ReferenceEquals(preview.Parent,previewHost),
                        "Returning to rail settings did not restore the existing preview.");
                    Check(Named<TextBox>(window,"MAX_SPEED").Text=="81","Tab routing lost speed edit.");
                    Check(File.ReadAllText(path)==untouched,"UI edited definition before Save.");
                    bool adjustedWidth=bridge&&FitBridgeWidth(window);
                    var save=Controls<Button>(window).Single(b=>b.Content?.ToString()=="Save");
                    Check(save.IsEffectivelyEnabled,"Rail settings unexpectedly blocked Save.");
                    Click(save);Wait(()=>closed,"Rail review Save did not close: "+Named<TextBlock>(window,"DefinitionEditorError").Text);
                    string review=Path.Combine(Path.GetDirectoryName(path)!,Path.GetFileNameWithoutExtension(path)+"_injector.bak"),reviewed=File.ReadAllText(review);
                    Check(File.ReadAllText(path)==untouched,"UI review Save changed source.");
                    var draft=Open();draft.Text=reviewed;
                    double? importedWidth=null;string? importedMaterial=null;
                    if(sample.Id=="rail_bridge") {
                        // Exercise the same detached import/staging path as the model
                        // picker, without automating a native operating-system dialog.
                        string imports=Path.Combine(output,"model-import");CopyTree(draft.AssetFolder,imports);
                        string mesh=Path.Combine(imports,draft.Get("PRIMARY_MODEL")!),material=Path.Combine(imports,draft.Get("PRIMARY_MATERIAL")!);
                        byte[] scaled=NmfDimensions.ScaleWidth(File.ReadAllBytes(mesh),1.01);File.WriteAllBytes(mesh,scaled);importedWidth=NmfDimensions.Parse(scaled).Width;
                        var appearance=new SleeperMaterial(material,game);appearance.Appearance.SpecularPower=47;File.WriteAllBytes(material,appearance.Serialize());
                        string[] imported=DefinitionAssetImport.Stage(draft,[mesh,material]);draft.Set("PRIMARY_MODEL",imported[0]);draft.Set("PRIMARY_MATERIAL",imported[1]);importedMaterial=imported[1];
                        Check(File.ReadAllText(path)==untouched,"Detached model/material import wrote source.");
                    }
                    string saved=DefinitionSave.Prepare(draft).Commit();Check(Path.GetFullPath(saved).Equals(Path.GetFullPath(path),StringComparison.OrdinalIgnoreCase),"Rail committed another path.");
                    var reopened=Open();Check(!reopened.Dirty&&reopened.Get("RAIL_CLASS")==selectedClass&&reopened.Get("MAX_SPEED")=="81"&&reopened.Get(extra)==extraValue&&reopened.Get("COST_BUILD_MODIFY")=="1.4","Rail save/reopen lost edits.");
                    Check(reopened.Get("POWER_MODE")==original.Get("POWER_MODE")&&reopened.Get("FORM")==original.Get("FORM")&&reopened.Get("INTERNAL_NAME")==sample.Id,"Rail save changed power/form/identity.");
                    if(elevated) {
                        Check(RailDefinitionKind.IsElevatedGuideway(reopened.Family,reopened.Get("RAIL_CLASS")),
                            "Guideway lost its elevated classification after saving in the rail_bridges family.");
                        string previewText=reopened.PreviewText();
                        foreach(string key in new[]{"PRIMARY_MODEL","SECONDARY_MODEL","PILLAR_MODEL"})
                            Check(original.Get(key) is string model&&reopened.Get(key)==model&&InfrastructureEdit.Value(previewText,key)==model,
                                "Guideway save or preview lost its structural model: "+key);
                    }
                    Check((reopened.Get("CURVED_ALIGNMENT")!=null)==(original.Get("CURVED_ALIGNMENT")!=null),"Rail save changed curve flag.");
                    if(sample.Id=="rail_bridge_monorail")Check(reopened.Get("PILLARS_INSIDE_BUILDINGS_ONLY")!=null&&reopened.Get("MAX_SPAN_LENGTH")=="180","Special span rule did not roundtrip.");
                    Check(OtherPhaseRecipe(openingRecipe,includeCosts:!adjustedWidth)
                        .SequenceEqual(OtherPhaseRecipe(reopened.Text,includeCosts:!adjustedWidth)),
                        "Rail class change did not retain the catalogue phases outside track and wiring.");
                    if(bridge) {
                        string track=selectedClass=="NARROW_GAUGE"?NarrowTrackPhase:TrackPhase;
                        Check(PhaseCount(reopened.Text,track)==1&&PhaseHas(reopened.Text,track,"$COST_RESOURCE","workers 0.408333333")&&
                            !PhaseHasResource(reopened.Text,track,"gravel")&&PhaseHas(reopened.Text,track,"$SHOW","0"),
                            "The saved bridge did not contain exactly one bridge-specific track charge with display channel 0.");
                    }
                    foreach(var token in InfrastructureDefinitions.Directives(reopened.Text).Where(d=>d.Key.EndsWith("_MODEL",StringComparison.Ordinal)||d.Key.EndsWith("_MATERIAL",StringComparison.Ordinal)))
                        if(Path.GetExtension(token.Value) is ".nmf" or ".mtl")Check(File.Exists(Configuration.Within(reopened.AssetFolder,token.Value)),"Saved model/material dependency missing: "+token.Value);
                    if(importedWidth!=null) {
                        Check(Math.Abs(NmfDimensions.Parse(File.ReadAllBytes(Configuration.Within(reopened.AssetFolder,reopened.Get("PRIMARY_MODEL")!))).Width-importedWidth.Value)<0.00001,"Imported bridge geometry did not roundtrip.");
                        var material=new SleeperMaterial(Configuration.Within(reopened.AssetFolder,importedMaterial!),game);Check(material.Appearance.SpecularPower==47,"Imported material appearance did not roundtrip.");
                    }
                    _=Project(reopened,"late");Check(Hash(profile)==profileHash,"Definition editor modified shared rail profiles.");
                    window=Create(path);window.Show();Wait(()=>Controls<TabControl>(window).Any(t=>t.Name=="RailDefinitionTabs"),"Saved rail UI did not reopen.");
                    Check(Named<TextBox>(window,"MAX_SPEED").Text=="81"&&Named<TextBox>(window,"DefinitionName").Text==entry.Source.Name+" regression","Reopened UI did not show saved values.");
                    if(elevated) Check(Shown(Named<StackPanel>(window,"RailLineSettings"))&&
                        !Controls<Control>(window).Any(control=>control.Name is "RailBridgeSummary" or "RailBridgeMinimumWidth"),
                        "Saved guideway did not reopen with track settings.");
                    passed.Add(new {sample.Family,sample.Id,classBefore=original.Get("RAIL_CLASS"),classAfter=selectedClass,form=reopened.Get("FORM"),power=reopened.Get("POWER_MODE"),importedModelAndMaterial=importedWidth!=null,uiReview=true,productionSave=true});
                    Console.WriteLine("PASS rail UI and production save/reopen: "+sample.Id);
                }catch(Exception error){failures.Add(sample.Id+": "+error.Message);Console.WriteLine("FAIL "+sample.Id+": "+error);}
                finally {if(window!=null)Close(window);}
            }
            try {
                string path=Path.Combine(root,Path.GetRelativePath(liveRoot,sources.Single(s=>s.Sample.Id=="rail_bridge").Source.Path));
                passed.Add(TestBridgeCatalogue(root,copyRuntime,path));
            }catch(Exception error){failures.Add("rail_bridge catalogue: "+error.Message);Console.WriteLine("FAIL rail_bridge catalogue: "+error);}
            try {
                passed.Add(TestBridgeWidth(root,copyRuntime,sources.Single(s=>s.Sample.Id=="rail_bridge").Source));
            }catch(Exception error){failures.Add("rail_bridge width: "+error.Message);Console.WriteLine("FAIL rail_bridge width: "+error);}
        }finally {
            UiAudience.SetCurrentMode(initialUiMode);
            var changed=protectedFiles.Where(p=>!File.Exists(p.Key)||Hash(p.Key)!=p.Value).Select(p=>new {path=p.Key,before=p.Value,after=File.Exists(p.Key)?Hash(p.Key):null}).ToArray();
            if(changed.Length>0) {
                File.WriteAllText(Path.Combine(output,"changed-inputs.json"),JsonSerializer.Serialize(changed,new JsonSerializerOptions {WriteIndented=true}));
                failures.Add("Rail input files were modified; see changed-inputs.json.");
            }
        }
        File.WriteAllText(Path.Combine(output,"rail-editor-results.json"),JsonSerializer.Serialize(new {passed,failures},new JsonSerializerOptions {WriteIndented=true}));
        Check(failures.Count==0,string.Join(Environment.NewLine,failures));return 0;
    }
    static int PhaseCount(string text,string token)=>InfrastructureDefinitions.Directives(text).Count(d=>d.Key=="$PHASE"&&d.Value==token);
    static bool PhaseHas(string text,string token,string key,string value)=>ConstructionResourceEdits.Phases.Matches(text).Cast<Match>()
        .Select(block=>InfrastructureDefinitions.Directives(block.Value))
        .Any(block=>block[0].Value==token&&block.Any(row=>row.Key==key&&RecipeValue(key,row.Value)==RecipeValue(key,value)));
    static bool PhaseHasResource(string text,string token,string resource)=>ConstructionResourceEdits.Phases.Matches(text).Cast<Match>()
        .Select(block=>InfrastructureDefinitions.Directives(block.Value))
        .Any(block=>block[0].Value==token&&block.Any(row=>row.Key=="$COST_RESOURCE"&&row.Value.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries)[0]==resource));
    static void TestRailRecipe(string root,string source)
    {
        string folder=Path.Combine(root,"rails/custom/rail_recipe_regression");
        CopyTree(Path.GetDirectoryName(source)!,folder);
        string path=Path.Combine(folder,Path.GetFileName(source));
        string original=InfrastructureEdit.Set(File.ReadAllText(path),"INTERNAL_NAME","rail_recipe_regression");
        original=BridgeStructure.Remove(BridgeStructure.Remove(original,"MAINTYPE"),"SUBTYPE");
        original=Regex.Replace(original,@"(?m)(^\s*\$COST_RESOURCE workers\s+)\S+","${1}99");
        Check(PhaseHas(original,TrackPhase,"$COST_RESOURCE","workers 99"),"The rail recipe fixture did not contain a stale track amount.");
        File.WriteAllText(path,original);
        DefinitionDraft Open()=>new(root,"rails",InfrastructureDefinitions.Parse(path,File.ReadAllText(path),"rails")!);
        var window=Create(path);bool closed=false;window.Closed+=(_,_)=>closed=true;
        try {
            window.Show();
            Wait(()=>Controls<Button>(window).Any(b=>b.Name=="ChangeRailClass"),"Rail recipe editor did not open.");
            var tabs=Named<TabControl>(window,"RailDefinitionTabs");
            void Class(string id) {
                Click(Named<Button>(window,"ChangeRailClass"));
                Wait(()=>window.OwnedWindows.Any(w=>w.Name=="RailClassPicker"),"Rail recipe class picker did not open.");
                var picker=window.OwnedWindows.Single(w=>w.Name=="RailClassPicker");
                Click(Named<Button>(picker,"ClassPick_"+id));Click(Named<Button>(picker,"SelectRailClass"));
                Wait(()=>!picker.IsVisible&&Summary(Named<Control>(window,"RailClassSummary")).Contains(id,StringComparison.Ordinal),"Rail recipe class was not applied.");
            }
            var save=Controls<Button>(window).Single(b=>b.Content?.ToString()=="Save");
            void Power(string mode) {
                tabs.SelectedIndex=0;Pump();
                Named<ComboBox>(window,"Electrification").SelectedItem=DefinitionDraft.Label(mode);Pump();
                Check(string.IsNullOrEmpty(Named<TextBlock>(window,"DefinitionEditorError").Text),"Electrification failed: "+Named<TextBlock>(window,"DefinitionEditorError").Text);
                Check(save.IsEffectivelyEnabled,"Track electrification unexpectedly blocked Save.");
                tabs.SelectedIndex=1;Pump();
            }
            IEnumerable<TextBlock> CostLabels()=>Controls<TextBlock>(Named<StackPanel>(window,"RailConstructionPage"));
            int Headings(string phase)=>CostLabels().Count(label=>label.Text==DefinitionDraft.Label(phase["SOVIET_CONSTRUCTION_".Length..]));
            tabs.SelectedIndex=1;Pump();
            var openingWorkdays=Named<NumericUpDown>(window,"BaseCost0_0");
            Check(openingWorkdays.Value==.583333333m&&openingWorkdays.IsReadOnly&&!openingWorkdays.AllowSpin&&File.ReadAllText(path)==original,
                "Opening the editor did not show the read-only catalogue track price alongside the untouched source.");
            tabs.SelectedIndex=0;Pump();
            Class("NARROW_GAUGE");
            Power("OVERHEAD");
            Check(Headings(NarrowTrackPhase)==1&&Headings(TrackPhase)==0,"Changing class did not replace conventional track laying with one narrow-gauge track phase.");
            Check(Headings(NarrowWirePhase)==1&&Headings(WirePhase)==0,"Overhead power did not add one class-specific overhead wiring phase.");
            Power("NONE");
            Check(Headings(NarrowWirePhase)==0&&Headings(NarrowTrackPhase)==1,"Turning off electrification removed the wrong phases.");
            Power("OVERHEAD");
            Check(Headings(NarrowWirePhase)==1,"Turning overhead power on again duplicated the wiring phase.");
            var trackWorkers=Named<NumericUpDown>(window,"BaseCost0_0");
            Check(trackWorkers.Value==.30m,"The narrow-gauge track recipe did not supply the expected workers per metre.");
            var wires=Named<NumericUpDown>(window,"BaseCost1_0");
            Check(wires.Value==.166666667m,"The overhead wiring recipe did not supply the expected workers per metre.");
            Check(trackWorkers.IsReadOnly&&wires.IsReadOnly&&!trackWorkers.AllowSpin&&!wires.AllowSpin,"Catalogue costs were editable.");
            Named<Slider>(window,"CostModifier").Value=140;Pump();
            Click(Named<Button>(window,"ResetConstructionCosts"));
            trackWorkers=Named<NumericUpDown>(window,"BaseCost0_0");
            Check(Headings(NarrowTrackPhase)==1&&Headings(NarrowWirePhase)==1&&Headings(TrackPhase)==0&&
                trackWorkers.Value==.30m&&Named<Slider>(window,"CostModifier").Value==100,
                "Reset did not restore the default quantities and modifier for the current class and electrification.");
            Wait(()=>Controls<Grid>(Named<StackPanel>(window,"EraConstructionCosts")).Any(grid=>grid.Name=="ConstructionTotals"),"The updated recipe did not project construction totals.");
            Check(File.ReadAllText(path)==original,"A recipe selection or edit wrote the source before Save.");
            Click(save);
            Wait(()=>closed,"Rail recipe review Save did not close the editor.");
            var draft=Open();draft.Text=File.ReadAllText(Path.Combine(folder,Path.GetFileNameWithoutExtension(path)+"_injector.bak"));
            DefinitionSave.Prepare(draft).Commit();
            var reopened=Open();
            Check(reopened.Get("RAIL_CLASS")=="NARROW_GAUGE"&&reopened.Get("POWER_MODE")=="OVERHEAD"&&
                PhaseCount(reopened.Text,NarrowTrackPhase)==1&&PhaseCount(reopened.Text,NarrowWirePhase)==1&&PhaseCount(reopened.Text,TrackPhase)==0,
                "Production Save did not retain the selected track and wiring phases.");
            Check(PhaseHas(reopened.Text,NarrowTrackPhase,"$COST_RESOURCE","workers 0.3"),"The catalogue base quantity did not survive production Save and reopen.");
            var totals=Project(reopened,"mid").GetProperty("total").EnumerateArray().ToArray();
            decimal Workdays(string token)=>totals.Where(phase=>phase.GetProperty("phaseToken").GetString()==token)
                .SelectMany(phase=>phase.GetProperty("resources").EnumerateArray())
                .Where(resource=>resource.GetProperty("resource").GetString()=="workers")
                .Sum(resource=>resource.GetProperty("amount").GetDecimal());
            Check(Math.Abs(Workdays(NarrowTrackPhase)-.30m)<.000001m&&
                Math.Abs(Workdays(NarrowWirePhase)-.166666667m)<.000001m&&
                totals.Count(phase=>phase.GetProperty("phaseToken").GetString()==NarrowWirePhase)==1,
                "The reopened total did not include the catalogue track amount and exactly one overhead wiring recipe.");
            reopened.Electrify("NONE");
            DefinitionSave.Prepare(reopened).Commit();
            var unelectrified=Open();
            Check(PhaseCount(unelectrified.Text,NarrowWirePhase)==0&&PhaseCount(unelectrified.Text,NarrowTrackPhase)==1&&
                PhaseHas(unelectrified.Text,NarrowTrackPhase,"$COST_RESOURCE","workers 0.3"),
                "The catalogue track cost should survive saving without overhead wire.");
            Console.WriteLine("PASS rail open repricing, class change, overhead on/off cycling, read-only catalogue quantities, cost projection and production Save/reopen.");
        }finally {Close(window);}
    }

    static string RecipeValue(string key,string value)
    {
        if(key!="$COST_RESOURCE")return value;
        string[] fields=value.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries);
        return fields[0]+" "+decimal.Parse(fields[1],NumberStyles.Float,CultureInfo.InvariantCulture).ToString("G29",CultureInfo.InvariantCulture);
    }

    static IEnumerable<(string Key,string Value)> Recipe(string text,bool structureOnly=false,bool includeCosts=true)
    {
        foreach(Match match in ConstructionResourceEdits.Phases.Matches(text)) {
            var directives=InfrastructureDefinitions.Directives(match.Value);
            var phase=directives[0];
            if(structureOnly&&phase.Value is (TrackPhase or NarrowTrackPhase or WirePhase or NarrowWirePhase))continue;
            yield return phase;
            yield return ("$AMOUNT_BASIS",directives.FirstOrDefault(row=>row.Key=="$AMOUNT_BASIS").Value??"SEGMENT_LENGTH");
            foreach(var row in directives.Where(row=>row.Key is "$SHOW" or "$ACTIVE_FROM_YEAR" or "$ACTIVE_BEFORE_YEAR" ||
                (includeCosts&&row.Key=="$COST_RESOURCE")).OrderBy(row=>row.Key,StringComparer.Ordinal).ThenBy(row=>row.Value,StringComparer.Ordinal))
                yield return (row.Key,RecipeValue(row.Key,row.Value));
        }
    }

    static IEnumerable<(string Key,string Value)> OtherPhaseRecipe(string text,bool includeCosts=true)=>
        Recipe(text,structureOnly:true,includeCosts:includeCosts);

    static void TestGuidewayCatalogue(string root,string runtime)
    {
        var tracks=DefinitionCatalogueEntry.ReadScope(root,["rails"]).ToArray();
        var bridges=DefinitionCatalogueEntry.ReadScope(root,["rail_bridges"]).ToArray();
        var all=DefinitionCatalogueEntry.ReadScope(root,["rails","rail_bridges"]).ToArray();
        var paths=all.Select(entry=>entry.Definition.Path).ToArray();
        Check(paths.Distinct(StringComparer.OrdinalIgnoreCase).Count()==paths.Length&&
            paths.ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(tracks.Concat(bridges).Select(entry=>entry.Definition.Path)),
            "Combined rail catalogue duplicated or omitted a definition.");

        string[] guidewayIds=["rail_bridge_maglev_basic","rail_bridge_monorail"];
        var guidewayTypes=RailBridgeTypePicker.ReadChoices(runtime,guideway:true);
        var bridgeTypes=RailBridgeTypePicker.ReadChoices(runtime,guideway:false).Select(type=>type.Id).ToArray();
        Check(guidewayTypes.Select(type=>type.Id).ToHashSet(StringComparer.Ordinal).SetEquals(guidewayIds)&&bridgeTypes.Contains("rail_bridge")&&
            !bridgeTypes.Intersect(guidewayIds,StringComparer.Ordinal).Any(),
            "Track and bridge type choices do not match their rail kinds.");

        string? Id(InfrastructureDefinition definition)=>InfrastructureEdit.Value(definition.Original,"INTERNAL_NAME");
        var existingIds=all.Select(entry=>Id(entry.Definition)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach(string templateId in guidewayIds) {
            var template=tracks.Single(entry=>Id(entry.Definition)==templateId);
            Check(template.Family=="rail_bridges"&&!bridges.Any(entry=>Id(entry.Definition)==templateId),
                "Catalogue did not route the elevated definition to Tracks with its original storage family: "+templateId);
            var original=new DefinitionDraft(root,template.Family,template.Definition);
            var empty=InfrastructureCreation.Empty(root,"rail_bridges");
            var pending=RailBridgeCreation.NewGuideway(empty,template.Definition);
            string id=pending.Get("INTERNAL_NAME")!;
            Check(id==empty.Get("INTERNAL_NAME")&&existingIds.Add(id)&&pending.NewDefinition&&!Directory.Exists(pending.AssetFolder),
                "New guideway did not retain a detached, unique definition identity.");
            Check(pending.Get("NAME")==null&&pending.Get("NAME_STR")==null&&pending.Get("IS_NATIVE")==null&&
                pending.Get("MAINTYPE")==null&&pending.Get("SUBTYPE")==null&&pending.Source.Path==empty.Source.Path,
                "New guideway retained source definition identity or storage metadata.");
            string preview=pending.PreviewText();
            foreach(string key in new[]{"PRIMARY_MODEL","SECONDARY_MODEL","PILLAR_MODEL",
                "PRIMARY_MATERIAL","SECONDARY_MATERIAL","PILLAR_MATERIAL","BLUEPRINT_TEXTURE","ICON"})
                Check(InfrastructureEdit.Value(preview,key) is string name&&pending.LayoutAssets.ContainsKey(name),
                    "Detached guideway preview is missing its staged asset: "+key);
            pending.Text=InfrastructureEdit.Set(pending.Text,"NAME_STR","\"Guideway catalogue regression "+templateId+"\"");
            string saved=DefinitionSave.Prepare(pending).Commit();
            var savedDefinition=InfrastructureDefinitions.Parse(saved,File.ReadAllText(saved),"rail_bridges")!;
            var reopened=new DefinitionDraft(root,"rail_bridges",savedDefinition);
            Check(saved==pending.Source.Path&&reopened.Get("INTERNAL_NAME")==id&&
                DefinitionCatalogueEntry.BrowserFamily(reopened.Family,savedDefinition)=="rails",
                "New elevated definition did not reopen under its new identity in rail_bridges.");
            foreach(string key in new[]{"RAIL_CLASS","POWER_MODE","FORM","PILLAR_DISTANCE","TRACK_VERTICAL_OFFSET","DECK_VERTICAL_OFFSET"})
                Check(reopened.Get(key)==original.Get(key),"Guideway creation changed "+key+" for "+templateId);
            foreach(string key in new[]{"PRIMARY_MODEL","SECONDARY_MODEL","PILLAR_MODEL"})
                Check(Hash(Configuration.Within(reopened.AssetFolder,reopened.Get(key)!))==
                    Hash(Configuration.Within(original.AssetFolder,original.Get(key)!)),"Guideway creation changed model geometry: "+key);
            string catalogueRecipe=guidewayTypes.Single(type=>type.Id==templateId).ConstructionRecipe;
            Check(Recipe(reopened.Text).SequenceEqual(Recipe(catalogueRecipe)),
                "Guideway creation did not save its catalogue construction recipe.");
            string newClass=original.Get("RAIL_CLASS")=="MAGLEV"?"MONORAIL":"MAGLEV";
            string before=reopened.Text;
            try {
                RailBridgeTypeApplication.ChangeGuidewayClass(runtime,reopened,reopened.ReadRailClass(newClass)!);
                throw new InvalidOperationException("Accepted a guideway from a different upgrade category.");
            } catch(IOException ex) when(ex.Message.Contains("upgrade category",StringComparison.OrdinalIgnoreCase)) { }
            Check(reopened.Text==before&&!reopened.Dirty,"Rejected guideway class change modified the draft.");
        }
    }

    static object TestBridgeCatalogue(string root,string runtime,string path)
    {
        DefinitionDraft Open()=>new(root,"rail_bridges",InfrastructureDefinitions.Parse(path,File.ReadAllText(path),"rail_bridges")!);
        var draft=Open();string original=draft.Text;
        string catalogue=Path.Combine(runtime,"vfx/infrastructure/content/rail_bridges");
        var templates=Directory.EnumerateFiles(catalogue,"*",SearchOption.AllDirectories).ToDictionary(p=>p,Hash);
        var types=RailBridgeTypeLibrary.Read(runtime);
        string[] expectedTypes=["rail_bridge","rail_bridge_curved","rail_bridge_maglev_basic","rail_bridge_metro_new1","rail_bridge_metro_new2","rail_bridge_monorail","rail_bridge_stone","rail_bridge_wood"];
        Check(types.Select(t=>t.Id).ToHashSet(StringComparer.Ordinal).SetEquals(expectedTypes),"Rail bridge catalogue is not the approved eight-type set.");
        foreach(var conventional in types.Where(t=>t.Id is not ("rail_bridge_maglev_basic" or "rail_bridge_monorail")))
            foreach(string classId in new[]{"CONVENTIONAL_WOOD","CONVENTIONAL_CONCRETE","NARROW_GAUGE"})
                Check(conventional.CompatibleRailClasses.Contains(classId),"Catalogue lost compatible rail class "+classId+" on "+conventional.Id);
        Check(types.Single(t=>t.Id=="rail_bridge_stone").CompatibleRailClasses.Contains("METRO"),"Stone bridge lost metro compatibility.");
        var type=types.First(t=>t.BridgeType=="curved"&&RailBridgeTypeApplication.UnavailableReason(draft,t)==null);
        var stone=types.Single(t=>t.Id=="rail_bridge_stone");
        var wood=types.Single(t=>t.Id=="rail_bridge_wood");
        var narrowGauge=new RailClassLibrary(runtime).Load().Single(p=>p.Id=="NARROW_GAUGE");
        var settings=Open();settings.Set("MAX_SPEED","150");settings.ApplyRailClass(narrowGauge,type);
        Check(settings.Get("MAX_SPEED")=="60"&&settings.Flag("CATEGORY_")=="CATEGORY_RAIL_BRIDGE_NARROW_GAUGE","Rail class change did not apply its speed and category.");
        Check(PhaseCount(settings.Text,NarrowTrackPhase)==1&&PhaseCount(settings.Text,TrackPhase)==0&&
            PhaseHas(settings.Text,NarrowTrackPhase,"$COST_RESOURCE","workers 0.408333333")&&
            !PhaseHasResource(settings.Text,NarrowTrackPhase,"gravel")&&PhaseHas(settings.Text,NarrowTrackPhase,"$SHOW","0")&&
            OtherPhaseRecipe(settings.Text).SequenceEqual(OtherPhaseRecipe(DefinitionPricing.BaseText(draft))),
            "Bridge class change did not install the bridge-specific track price and display channel while retaining the catalogue structure phases.");
        settings.Set("MAX_SPEED","90");
        settings.Electrify("OVERHEAD",wood);
        Check(settings.Get("MAX_SPEED")=="30"&&settings.Flag("SUBCATEGORY_")=="SUBCATEGORY_ELECTRIC","Electrification did not reapply the smaller bridge/class speed limit or update the subcategory.");
        Check(PhaseCount(settings.Text,NarrowWirePhase)==1&&PhaseHas(settings.Text,NarrowWirePhase,"$COST_RESOURCE","ecomponents 0.005")&&
            PhaseHas(settings.Text,NarrowWirePhase,"$SHOW","1"),"Overhead electrification did not install the bridge-specific wiring recipe and display channel.");
        settings.Set("MAX_SPEED","20.50");settings.Electrify("NONE",wood);
        Check(settings.Get("MAX_SPEED")=="20.50"&&settings.Flag("SUBCATEGORY_")=="SUBCATEGORY_FUEL","Electrification changed an already stricter authored speed or failed to update the subcategory.");
        Check(PhaseCount(settings.Text,NarrowWirePhase)==0&&OtherPhaseRecipe(settings.Text).SequenceEqual(OtherPhaseRecipe(DefinitionPricing.BaseText(draft))),
            "Turning overhead off damaged the bridge structural recipe.");
        var transition=Open();transition.Set("MAX_SPEED","150");transition.Set("RAIL_CLASS","CONVENTIONAL_CONCRETE");
        RailBridgeTypeApplication.Apply(transition,type);transition.Set("RAIL_CLASS","MONORAIL");
        Check(transition.Get("RAIL_CLASS")=="MONORAIL","Temporary incompatible class draft was not retained.");
        RailBridgeTypeApplication.ValidateSelectedType(transition);
        Check(RailBridgeTypeApplication.UnavailableReason(transition,type)!=null,"The bridge type picker offered an incompatible new type.");
        var monorailType=types.Single(t=>t.Id=="rail_bridge_monorail");
        Check(RailBridgeTypeApplication.UnavailableReason(transition,monorailType)==null,"Temporary class transition cannot choose its compatible guideway type.");
        RailBridgeTypeApplication.Apply(transition,monorailType);RailBridgeTypeApplication.ValidateSelectedType(transition);
        Check(transition.Get("MAX_SPEED")=="120","An uncapped bridge type did not reapply the selected rail class's lower limit.");
        TestRepeatedTypeChoices(Open,type,types.First(t=>t.BridgeType=="straight"&&RailBridgeTypeApplication.UnavailableReason(draft,t)==null));
        var repeatedCr=Open();
        repeatedCr.Text=Regex.Replace(repeatedCr.Text,@"\r*\n","\r\r\n");
        repeatedCr.Text=InfrastructureEdit.Set(repeatedCr.Text,"NAME_STR","\"Repeated CR name regression\"");
        RailBridgeTypeApplication.Apply(repeatedCr,type);
        Check(InfrastructureDefinitions.Directives(repeatedCr.Text).Count(d=>d.Key=="$NAME_STR")==1&&repeatedCr.Get("NAME_STR")=="Repeated CR name regression","Repeated CR line endings retained the old definition name.");
        foreach(string token in type.Models.Keys)
            Check(InfrastructureDefinitions.Directives(repeatedCr.Text).Count(d=>d.Key=="$"+token)==1,"Repeated CR line endings retained a duplicate model token: "+token);
        Check(RailBridgeTypeLibrary.Match(runtime,repeatedCr).Entry?.Id==type.Id,"Repeated CR input did not match the selected detached type.");
        string modifiedModel=repeatedCr.Get("PRIMARY_MODEL")!;
        repeatedCr.LayoutAssets[modifiedModel]=NmfDimensions.ScaleWidth(repeatedCr.LayoutAssets[modifiedModel],1.01);
        Check(RailBridgeTypeLibrary.Match(runtime,repeatedCr).Status=="ModifiedLocal","Modified model was incorrectly recognised as an unchanged catalogue type.");
        string[] retained=["INTERNAL_NAME","NAME_STR","RAIL_CLASS","POWER_MODE","FORM","COST_BUILD_MODIFY","BLUEPRINT_TEXTURE"];
        byte[] TypeIcon(RailBridgeTypeEntry entry)=>DefinitionIcon.Prepare(File.ReadAllBytes(entry.IconPath??throw new IOException("Missing bridge type icon.")));
        byte[] preparedIcon=TypeIcon(type);
        var filesBeforePicker=Directory.EnumerateFiles(draft.AssetFolder,"*",SearchOption.AllDirectories).ToDictionary(p=>p,Hash);
        var window=Create(path);bool closed=false;window.Closed+=(_,_)=>closed=true;
        try {
            window.Show();Wait(()=>Controls<Button>(window).Any(b=>b.Name=="ChangeRailBridgeType"),"Bridge type action did not open.");
            string pendingName="Unsaved bridge picker regression";
            Named<TextBox>(window,"DefinitionName").Text=pendingName;Pump();
            string originalSpeed=Named<TextBox>(window,"MAX_SPEED").Text!;
            void PickClass(string id) {
                Click(Named<Button>(window,"ChangeRailClass"));
                Wait(()=>window.OwnedWindows.Any(w=>w.Name=="RailClassPicker"),"Rail bridge class picker did not open.");
                var classes=window.OwnedWindows.Single(w=>w.Name=="RailClassPicker");
                Click(Named<Button>(classes,"ClassPick_"+id));Click(Named<Button>(classes,"SelectRailClass"));
                Wait(()=>!classes.IsVisible&&Summary(Named<Control>(window,"RailClassSummary")).Contains(id,StringComparison.Ordinal),"Selected bridge class was not applied.");
            }
            PickClass("NARROW_GAUGE");
            Check(Named<TextBox>(window,"MAX_SPEED").Text=="60"&&Named<ComboBox>(window,"Category").SelectedItem?.ToString()==DefinitionDraft.Label("RAIL_BRIDGE_NARROW_GAUGE"),
                "The bridge class update did not refresh the speed and category controls.");
            var power=Named<ComboBox>(window,"Electrification");
            int previousPower=power.SelectedIndex;
            Named<TextBox>(window,"MAX_SPEED").Text="90";Pump();
            power.SelectedItem=DefinitionDraft.Label("OVERHEAD");Pump();
            Check(Named<TextBox>(window,"MAX_SPEED").Text=="60"&&Named<ComboBox>(window,"Subcategory").SelectedItem?.ToString()==DefinitionDraft.Label("ELECTRIC"),
                "Electrification did not refresh the speed and subcategory controls.");
            power.SelectedIndex=previousPower;Pump();
            PickClass(draft.Get("RAIL_CLASS")!);
            Named<TextBox>(window,"MAX_SPEED").Text=originalSpeed;Pump();
            string originalSummary=Summary(Named<Control>(window,"RailBridgeSummary"));
            Window Picker() {
                Click(Named<Button>(window,"ChangeRailBridgeType"));
                Wait(()=>window.OwnedWindows.Any(w=>w.Name=="RailBridgeTypePicker"),"Bridge type picker did not open.");
                return window.OwnedWindows.Single(w=>w.Name=="RailBridgeTypePicker");
            }
            var picker=Picker();var stoneButton=Named<Button>(picker,"RailBridgeType_"+stone.Id);
            Check(stoneButton.IsEnabled,"The picker disabled a compatible type solely for its lower speed limit.");
            Click(stoneButton);
            Check(Summary(Named<Control>(window,"RailBridgeSummary"))==originalSummary,"Unconfirmed bridge selection changed the draft. Before: "+originalSummary+"; after: "+Summary(Named<Control>(window,"RailBridgeSummary")));
            Click(Named<Button>(picker,"CancelRailBridgeType"));Wait(()=>!picker.IsVisible,"Bridge type picker did not cancel.");
            Check(Summary(Named<Control>(window,"RailBridgeSummary"))==originalSummary&&File.ReadAllText(path)==original,"Cancelling bridge type changed the definition.");
            Check(Named<TextBox>(window,"MAX_SPEED").Text==originalSpeed&&filesBeforePicker.All(file=>Hash(file.Key)==file.Value),"Cancelling bridge type changed the speed or wrote an asset.");
            Check(Named<TextBox>(window,"DefinitionName").Text==pendingName,"Cancelling bridge type lost the unsaved name.");
            picker=Picker();Click(Named<Button>(picker,"RailBridgeType_"+stone.Id));Click(Named<Button>(picker,"SelectRailBridgeType"));
            Wait(()=>!picker.IsVisible&&Controls<Control>(window).Any(c=>c.Name=="RailBridgeSummary"&&Summary(c).Contains(stone.Name,StringComparison.Ordinal)),"Stone bridge type did not rebuild the editor summary.");
            Check(Named<TextBox>(window,"MAX_SPEED").Text=="60","Stone bridge type did not lower the visible maximum speed.");
            Check(Named<Image>(window,"RailDefinitionIcon").Source is Bitmap,"Stone bridge icon did not appear in the draft.");
            picker=Picker();Click(Named<Button>(picker,"RailBridgeType_"+type.Id));Click(Named<Button>(picker,"SelectRailBridgeType"));
            try {Wait(()=>!picker.IsVisible&&Controls<Control>(window).Any(c=>c.Name=="RailBridgeSummary"&&Summary(c).Contains(type.Name,StringComparison.Ordinal)),"Accepted bridge type did not rebuild the editor summary.");}
            catch(IOException error){throw new IOException(error.Message+" Current: "+string.Join(" | ",Controls<Control>(window).Where(c=>c.Name=="RailBridgeSummary").Select(Summary))+" Error: "+string.Join(" | ",Controls<TextBlock>(window).Where(c=>c.Name=="DefinitionEditorError").Select(c=>c.Text)),error);}
            Check(Named<TextBox>(window,"DefinitionName").Text==pendingName,"Accepting bridge type lost the unsaved name.");
            Check(Named<TextBox>(window,"MAX_SPEED").Text=="60","A faster type raised the maximum speed already set on the draft.");
            Check(filesBeforePicker.All(file=>Hash(file.Key)==file.Value),"Bridge type selection wrote an icon or asset before Save.");
            Check(File.ReadAllText(path)==original,"Bridge type selection wrote the definition before Save.");
            FitBridgeWidth(window);
            Click(Controls<Button>(window).Single(b=>b.Content?.ToString()=="Save"));Wait(()=>closed,"Bridge type review Save did not close the editor.");
            string review=Path.Combine(draft.AssetFolder,Path.GetFileNameWithoutExtension(path)+"_injector.bak");
            var reviewed=Open();reviewed.Text=File.ReadAllText(review);
            Check(RailBridgeTypeLibrary.Match(runtime,reviewed).Entry?.Id==type.Id,"UI bridge selection did not roundtrip through review Save.");
            Check(reviewed.Get("MAX_SPEED")=="60"&&reviewed.Get("ICON")!=draft.Get("ICON"),"Selected bridge speed or icon did not roundtrip through review Save.");
            foreach(string key in retained)Check(reviewed.Get(key)==(key=="NAME_STR"?pendingName:InfrastructureEdit.Value(original,key)),"Bridge picker changed definition-owned "+key);
            string expectedStructure=RailBridgeWidthCosts.ScaleCatalogueRecipe(type.ConstructionRecipe,reviewed.Text);
            Check(OtherPhaseRecipe(reviewed.Text).SequenceEqual(OtherPhaseRecipe(expectedStructure))&&
                PhaseCount(reviewed.Text,TrackPhase)==1&&PhaseCount(reviewed.Text,NarrowTrackPhase)==0&&
                PhaseHas(reviewed.Text,TrackPhase,"$COST_RESOURCE","workers 0.408333333")&&
                !PhaseHasResource(reviewed.Text,TrackPhase,"gravel")&&PhaseHas(reviewed.Text,TrackPhase,"$SHOW","0"),
                "Bridge picker did not save the selected construction prices, or retained obsolete track phases.");
            Check(File.ReadAllText(path)==original,"Bridge type review Save replaced source definition.");
        }finally {Close(window);}
        var localBefore=Directory.EnumerateFiles(draft.AssetFolder,"*",SearchOption.AllDirectories).ToDictionary(p=>p,Hash);
        RailBridgeTypeApplication.Apply(draft,type);
        Check(draft.Dirty&&localBefore.All(p=>File.Exists(p.Key)&&Hash(p.Key)==p.Value),"Type selection wrote local files before Save.");
        Check(draft.Get("MAX_SPEED")==InfrastructureEdit.Value(original,"MAX_SPEED")&&draft.BareIcon!.SequenceEqual(preparedIcon),"An uncapped type raised the authored speed or failed to stage its icon.");
        foreach(string key in retained)Check(draft.Get(key)==InfrastructureEdit.Value(original,key),"Type selection changed definition-owned "+key);
        Check(OtherPhaseRecipe(DefinitionPricing.BaseText(draft)).SequenceEqual(OtherPhaseRecipe(type.ConstructionRecipe)),
            "Type selection did not use the selected structure's catalogue recipe.");
        foreach(string token in new[]{"PRIMARY_MODEL","SECONDARY_MODEL","PILLAR_MODEL","PRIMARY_MATERIAL","SECONDARY_MATERIAL","PILLAR_MATERIAL"}) {
            string value=draft.Get(token)??throw new IOException("Selected bridge type omitted "+token);
            Check(value==Path.GetFileName(value)&&draft.LayoutAssets.ContainsKey(value),"Type asset was not staged locally: "+token);
        }
        Check(RailBridgeTypeLibrary.Match(runtime,draft).Entry?.Id==type.Id,"Selected staged type was not recognized.");
        FitBridgeWidth(draft);
        var recipeBeforeSave=Recipe(DefinitionPricing.BaseText(draft)).ToArray();
        _=Project(draft,"mid");Check(localBefore.All(p=>File.Exists(p.Key)&&Hash(p.Key)==p.Value),"Cost projection wrote selected assets.");
        string committed=DefinitionSave.Prepare(draft).Commit();
        Check(Path.GetFullPath(committed).Equals(Path.GetFullPath(path),StringComparison.OrdinalIgnoreCase),"Type save changed definition destination.");
        var reopened=Open();Check(!reopened.Dirty&&RailBridgeTypeLibrary.Match(runtime,reopened).Entry?.Id==type.Id,"Saved rail bridge type did not reopen with the selected identity.");
        Check(reopened.Get("ICON")=="icon.png"&&reopened.LoadBare().SequenceEqual(DefinitionIcon.Prepare(preparedIcon)),"Production Save did not publish the bridge type icon.");
        foreach(string key in retained)Check(reopened.Get(key)==InfrastructureEdit.Value(original,key),"Type Save changed definition-owned "+key);
        Check(Recipe(reopened.Text).SequenceEqual(recipeBeforeSave),"Type Save changed recipe or display phases.");
        Check(reopened.Get("CURVED_ALIGNMENT")!=null,"Curved selected type lost its alignment.");
        foreach(var pair in type.Models) {
            byte[] expected=File.ReadAllBytes(pair.Value);
            if(RailBridgeWidth.RecordedScale(reopened.Text) is double factor)expected=RailBridgeWidth.ScaleModel(expected,factor,pair.Key);
            Check(File.ReadAllBytes(Configuration.Within(reopened.AssetFolder,reopened.Get(pair.Key)!)).SequenceEqual(expected),
                "Selected model contents did not publish locally: "+pair.Key);
        }
        foreach(var pair in type.Materials) {
            string name=reopened.Get(pair.Key)!;string file=Configuration.Within(reopened.AssetFolder,name);
            Check(Path.GetFileName(name)==name&&File.Exists(file),"Selected material did not publish locally: "+pair.Key);
            foreach(var directive in InfrastructureDefinitions.Directives(File.ReadAllText(file)).Where(d=>d.Key.Contains("TEXTURE",StringComparison.Ordinal)&&d.Key.Contains("MTL",StringComparison.Ordinal))) {
                string texture=directive.Value.Split((char[]?)null,2,StringSplitOptions.RemoveEmptyEntries)[1].Trim('"');
                Check(texture==Path.GetFileName(texture)&&File.Exists(Configuration.Within(reopened.AssetFolder,texture)),"Selected material has a missing/nonlocal texture: "+texture);
            }
        }
        _=Project(reopened,"late");
        Console.WriteLine("PASS rail bridge picker/name retention, compatibility transitions, repeated-CR input, repeated selection/conflicts, and type production save/reopen: "+type.Id);
        TestBlankBridge(root,runtime,type);
        Check(templates.All(p=>File.Exists(p.Key)&&Hash(p.Key)==p.Value),"Type selection/project/save modified its source catalogue/template/assets.");
        Console.WriteLine("PASS rail bridge catalogue apply/project/production save/reopen: "+type.Id);
        return new {Family="rail_bridges",Id=reopened.Get("INTERNAL_NAME"),catalogueType=type.Id,pickerCancelAndAccept=true,unsavedNameRetained=true,repeatedCrInput=true,modifiedModelStaysLocal=true,compatibilityTransitions=true,repeatedChoices=true,explicitRemovalAndFallback=true,aliasConflictRejected=true,blankCreation=true,localModelsAndMaterials=true,sourceCataloguePreserved=true,productionSave=true};
    }
    static void TestRepeatedTypeChoices(Func<DefinitionDraft> open,RailBridgeTypeEntry first,RailBridgeTypeEntry second)
    {
        var draft=open();string original=draft.Text;
        RailBridgeTypeApplication.Apply(draft,first);
        var expected=draft.LayoutAssets.ToDictionary(p=>p.Key,p=>Convert.ToHexString(SHA256.HashData(p.Value)));
        RailBridgeTypeApplication.Apply(draft,second);Check(draft.Get("CURVED_ALIGNMENT")==null,"Straight type restored a removed curved-alignment flag.");
        RailBridgeTypeApplication.Apply(draft,first);
        Check(expected.Count==draft.LayoutAssets.Count&&expected.All(p=>draft.LayoutAssets.TryGetValue(p.Key,out var bytes)&&Convert.ToHexString(SHA256.HashData(bytes))==p.Value),"Repeated type selection retained obsolete detached assets.");
        Check(expected.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(draft.ImportedAssets.Keys),"Repeated type selection retained obsolete imported assets.");
        string alias=expected.Keys.First(k=>k.EndsWith(".nmf",StringComparison.Ordinal));
        foreach(bool imported in new[]{false,true}) {
            var conflict=open();(imported?conflict.ImportedAssets:conflict.LayoutAssets)[alias]=[255];
            bool rejected=false;try{RailBridgeTypeApplication.Apply(conflict,first);}catch(IOException){rejected=true;}
            Check(rejected&&conflict.Text==original&&(imported?conflict.ImportedAssets:conflict.LayoutAssets)[alias].SequenceEqual(new byte[]{255}),"Conflicting detached alias was accepted or partially changed draft state.");
        }
        var required=new Dictionary<string,string?>(first.RequiredTokens,StringComparer.Ordinal) { ["TEXTURE_V_SCALE"]=null };
        required.Remove("DECK_VERTICAL_OFFSET");
        var defaults=new Dictionary<string,string?>(first.EditorDefaults,StringComparer.Ordinal) { ["TEXTURE_V_SCALE"]="0.5",["DECK_VERTICAL_OFFSET"]="7.25" };
        var removal=first with {RequiredTokens=required,EditorDefaults=defaults,DefinitionText=BridgeStructure.Remove(first.DefinitionText,"DECK_VERTICAL_OFFSET")};
        var optional=open();RailBridgeTypeApplication.Apply(optional,removal);
        Check(optional.Get("TEXTURE_V_SCALE")==null&&optional.Get("DECK_VERTICAL_OFFSET")=="7.25","Explicit token removal/default fallback precedence is incorrect.");
    }
    static void TestBlankBridge(string root,string runtime,RailBridgeTypeEntry type)
    {
        var draft=InfrastructureCreation.Empty(root,"rail_bridges");
        var profile=new RailClassLibrary(runtime).Load().Single(p=>p.Id=="CONVENTIONAL_WOOD");
        RailBridgeCreation.New(draft,type,profile);
        Check(!Directory.Exists(draft.AssetFolder)&&draft.Get("RAIL_CLASS")==profile.Id&&draft.Get("FORM")=="BRIDGE","Blank creation wrote a directory or lost its selected class/form.");
        Check(draft.Get("MAX_SPEED")=="100"&&draft.Flag("CATEGORY_")=="CATEGORY_RAIL_BRIDGE_CONVENTIONAL","Blank creation did not initialize speed and category for its class.");
        const string brickPhase="SOVIET_CONSTRUCTION_BRICKS_LAYING",steelPhase="SOVIET_CONSTRUCTION_STEEL_LAYING";
        Check(PhaseCount(draft.Text,brickPhase)==1&&PhaseHas(draft.Text,brickPhase,"$COST_RESOURCE","bricks 0.065625")&&
            PhaseHas(draft.Text,brickPhase,"$SHOW","3")&&PhaseCount(draft.Text,steelPhase)==1&&
            PhaseHas(draft.Text,steelPhase,"$COST_RESOURCE","steel 0.0225"),
            "Blank bridge did not seed the selected curved structure's brick and steel quantities and display channels.");
        Check(PhaseCount(draft.Text,TrackPhase)==1&&PhaseHas(draft.Text,TrackPhase,"$COST_RESOURCE","boards 0.083333333")&&
            PhaseHas(draft.Text,TrackPhase,"$COST_RESOURCE","workers 0.408333333")&&PhaseHas(draft.Text,TrackPhase,"$SHOW","0")&&
            !PhaseHasResource(draft.Text,TrackPhase,"gravel")&&!PhaseHasResource(draft.Text,TrackPhase,"prefabpanels"),
            "Blank bridge did not combine its structural recipe with the selected wooden track recipe.");
        bool rejected=false;try{draft.ValidateSave();}catch(IOException){rejected=true;}Check(rejected,"Incomplete blank bridge was accepted for Save.");
        draft.Text=InfrastructureEdit.Set(draft.Text,"NAME_STR","\"Regression blank railway bridge\"");
        FitBridgeWidth(draft);
        Check(profile.RequiredPhases.All(phase=>InfrastructureDefinitions.Directives(draft.Text).Any(d=>d.Key=="$PHASE"&&d.Value==phase)),"Blank bridge omits a required class phase.");
        _=Project(draft,"mid");Check(!Directory.Exists(draft.AssetFolder),"Blank cost projection published a definition folder.");
        byte[] initialIcon=draft.BareIcon??throw new IOException("Blank bridge has no detached icon.");
        draft.GeneratedLayoutIcon=DefinitionIcon.Prepare(initialIcon);
        _=Project(draft,"mid");Check(!Directory.Exists(draft.AssetFolder),"Generated-icon cost projection published a definition folder.");
        draft.GeneratedLayoutIcon=null;draft.BareIcon=DefinitionIcon.Prepare(initialIcon);
        _=Project(draft,"mid");Check(!Directory.Exists(draft.AssetFolder),"Replacement-icon cost projection published a definition folder.");
        string path=DefinitionSave.Prepare(draft).Commit();
        var reopened=new DefinitionDraft(root,"rail_bridges",InfrastructureDefinitions.Parse(path,File.ReadAllText(path),"rail_bridges")!);
        Check(!reopened.Dirty&&reopened.Get("RAIL_CLASS")==profile.Id&&RailBridgeTypeLibrary.Match(runtime,reopened).Entry?.Id==type.Id,"Blank bridge did not save/reopen with selected class/type.");
        Check(PhaseCount(reopened.Text,brickPhase)==1&&PhaseCount(reopened.Text,TrackPhase)==1&&
            PhaseHas(reopened.Text,TrackPhase,"$COST_RESOURCE","boards 0.083333333"),"Blank bridge recipe did not survive Save and reopening.");
        Check(File.Exists(Configuration.Within(reopened.AssetFolder,reopened.Get("ICON")!)),"Blank bridge icon was not published.");
        var monorail=new RailClassLibrary(runtime).Load().Single(entry=>entry.Id=="MONORAIL");
        var guideway=RailBridgeCreation.New(InfrastructureCreation.Empty(root,"rail_bridges"),
            RailBridgeTypeLibrary.Read(runtime).Single(entry=>entry.Id=="rail_bridge_monorail"),monorail);
        const string guidewayPhase="SOVIET_CONSTRUCTION_MONORAIL_BEAM_LAYING";
        Check(guideway.Get("POWER_MODE")=="INTEGRATED"&&PhaseCount(guideway.Text,guidewayPhase)==1&&PhaseCount(guideway.Text,WirePhase)==0&&
            PhaseHas(guideway.Text,guidewayPhase,"$COST_RESOURCE","ecomponents 0.015"),
            "Blank integrated guideway duplicated its shared structure/track phase or added overhead wiring.");
        TestGuidewayCostReset(guideway);
        Console.WriteLine("PASS detached blank rail bridge creation/project/production save/reopen.");
    }
    static void TestGuidewayCostReset(DefinitionDraft guideway)
    {
        const string phase="SOVIET_CONSTRUCTION_MONORAIL_BEAM_LAYING";
        const string natural="$PHASE "+phase+"\n$SHOW 2\n$COST_RESOURCE workers 1.8\n$COST_RESOURCE ecomponents 0.015\n";
        string savedDonor=RailBridgeWidthCosts.Resize(natural,4,8);
        string receiver=RailBridgeWidthCosts.Resize(natural,4,6);
        string donorPhase=ConstructionResourceEdits.Phases.Matches(savedDonor)[0].Value;
        string replacement=RailBridgeWidthCosts.ScaleCatalogueRecipe(natural,receiver);
        Check(PhaseHas(donorPhase,phase,"$COST_RESOURCE","workers 3.6")&&PhaseHas(replacement,phase,"$COST_RESOURCE","workers 2.7")&&
            PhaseHas(replacement,phase,"$COST_RESOURCE","ecomponents 0.015"),
            "A previously widened guideway donor carried its width adjustment into the receiving bridge.");

        guideway.Text=InfrastructureEdit.Set(guideway.Text,"NAME_STR","\"Guideway cost reset regression\"");
        string path=DefinitionSave.Prepare(guideway).Commit();
        var window=Create(path);
        try {
            window.Show();
            Wait(()=>Controls<TabControl>(window).Any(control=>control.Name=="RailDefinitionTabs"),"Guideway editor did not open.");
            var tabs=Named<TabControl>(window,"RailDefinitionTabs");
            void ShowCosts() {tabs.SelectedIndex=1;Pump();}
            void SetPower(string mode) {
                tabs.SelectedIndex=0;Pump();
                Named<ComboBox>(window,"Electrification").SelectedItem=DefinitionDraft.Label(mode);Pump();
                ShowCosts();
            }
            decimal Workdays()=>Named<NumericUpDown>(window,"BaseCost0_0").Value??throw new IOException("Guideway workdays are unavailable.");
            ShowCosts();
            decimal structureRate=Workdays();
            Check(structureRate==1.8m&&Named<NumericUpDown>(window,"BaseCost0_3").Value==.015m,
                "The monorail guideway did not show its catalogue structural and integrated electrical costs.");
            SetPower("NONE");
            Check(Math.Abs(Workdays()-structureRate)<.000001m&&!Controls<NumericUpDown>(window).Any(control=>control.Name=="BaseCost0_3"),
                "Removing integrated power changed the guideway structure rate or retained its electrical cost.");
            var edit=Named<NumericUpDown>(window,"BaseCost0_0");
            Check(edit.IsReadOnly&&!edit.AllowSpin,"Guideway structure costs must come from the catalogue.");
            Click(Named<Button>(window,"ResetConstructionCosts"));
            Check(Math.Abs(Workdays()-structureRate)<.000001m&&!Controls<NumericUpDown>(window).Any(control=>control.Name=="BaseCost0_3"),
                "Reset changed the guideway structural rate or restored obsolete electrical costs.");
            // Reopen the authored integrated guideway. Its assigned catenary set
            // excludes Integrated from the list of new choices.
            Close(window);window=Create(path);window.Show();
            Wait(()=>Controls<TabControl>(window).Any(control=>control.Name=="RailDefinitionTabs"),"Guideway editor did not reopen.");
            tabs=Named<TabControl>(window,"RailDefinitionTabs");ShowCosts();
            Click(Named<Button>(window,"ResetConstructionCosts"));
            Check(Math.Abs(Workdays()-structureRate)<.000001m&&Named<NumericUpDown>(window,"BaseCost0_3").Value==.015m,
                "Reset after restoring integrated power changed the structural rate or the per-length electrical cost.");
        }finally {Close(window);}
    }

    static object TestBridgeWidth(string root,string runtime,InfrastructureDefinition source)
    {
        string folder=Path.Combine(root,"rail_bridges/custom/width_regression"),path=Path.Combine(folder,"definition.ini");
        string sourceFolder=Path.GetDirectoryName(source.Path)!;
        foreach(string asset in Directory.EnumerateFiles(sourceFolder,"*",SearchOption.AllDirectories)
            .Where(file=>Path.GetExtension(file).ToLowerInvariant() is ".nmf" or ".mtl" or ".dds" or ".png" or ".nmfdebug"))
            CopyFile(asset,Configuration.Within(folder,Path.GetRelativePath(sourceFolder,asset)));
        Directory.CreateDirectory(folder);
        File.WriteAllText(path,InfrastructureEdit.Set(source.Original,"INTERNAL_NAME","width_regression"));
        DefinitionDraft Open()=>new(root,"rail_bridges",InfrastructureDefinitions.Parse(path,File.ReadAllText(path),"rail_bridges")!);
        const string brickPhase="SOVIET_CONSTRUCTION_BRICKS_LAYING";
        const string fixedPhase="SOVIET_CONSTRUCTION_PANELS_LAYING";
        const string customPhase="\n$PHASE "+fixedPhase+"\n$AMOUNT_BASIS FIXED\n$SHOW 2\n$COST_RESOURCE workers 2\n$COST_RESOURCE prefabpanels 1\n";
        var initial=Open();var initialWidth=RailBridgeWidth.Read(initial);
        initial.Electrify("OVERHEAD");
        var originalType=RailBridgeTypeLibrary.Match(runtime,initial).Entry??throw new IOException("Width specimen has no catalogue type.");
        double minimum=RailBridgeClearance.Calculate(initial).MinimumWidth;
        Check(double.IsFinite(initialWidth.WidthMetres)&&initialWidth.WidthMetres>0&&double.IsFinite(minimum)&&minimum>0,"Bridge width or minimum is not a positive finite distance.");
        double baseline=Math.Ceiling(Math.Max(initialWidth.WidthMetres+.5,minimum+1)*2)/2;
        RailBridgeWidth.Set(initial,baseline);
        // Simulate a bridge widened before cost-width metadata was recorded.
        initial.Text=Regex.Replace(initial.Text,@"(?m)^[ \t]*#[ \t]*LAUNCHER_RAIL_BRIDGE_COST_WIDTH_SCALE\b[^\r\n]*(?:\r?\n|$)","");
        initial.Text=initial.Text.TrimEnd()+customPhase;
        DefinitionSave.Prepare(initial).Commit();
        var protectedAssets=Directory.EnumerateFiles(folder,"*",SearchOption.AllDirectories).ToDictionary(file=>file,Hash);
        string original=File.ReadAllText(path);
        Check(RailBridgeWidth.RecordedScale(original)!=null&&RailBridgeWidthCosts.RecordedScale(original)==1,
            "The width specimen did not retain geometry-only legacy provenance.");
        Check(PhaseCount(original,fixedPhase)==0,"Production Save retained a construction phase outside the bridge catalogue.");
        static double Display(TextBlock control) {
            string value=Regex.Match(control.Text??"",@"[0-9]+(?:[.,][0-9]+)?").Value;
            return double.Parse(value,System.Globalization.CultureInfo.CurrentCulture);
        }
        static void Near(double actual,double expected,string message)=>Check(Math.Abs(actual-expected)<0.011,message+" Expected "+expected+", actual "+actual+".");
        decimal Amount(string text,string token,string resource)=>ConstructionResourceEdits.Phases.Matches(text).Cast<Match>()
            .Select(block=>InfrastructureDefinitions.Directives(block.Value))
            .Where(block=>block[0].Value==token).SelectMany(block=>block)
            .Where(row=>row.Key=="$COST_RESOURCE"&&row.Value.StartsWith(resource+" ",StringComparison.Ordinal))
            .Sum(row=>decimal.Parse(row.Value[(resource.Length+1)..],NumberStyles.Float,CultureInfo.InvariantCulture));
        void CheckRecipe(string text,double width) {
            foreach(string resource in new[]{"workers","bricks"})
                Check(Math.Abs(Amount(text,brickPhase,resource)-Amount(original,brickPhase,resource)*(decimal)(width/baseline))<.000001m,
                    "Bridge width did not scale structural "+resource+" relative to the adopted width.");
            foreach(var (token,resources) in new[]{(TrackPhase,new[]{"workers","prefabpanels","steel"}),(WirePhase,new[]{"workers","prefabpanels","steel","ecomponents"})})
                foreach(string resource in resources)
                    Check(Amount(text,token,resource)==Amount(original,token,resource),"Bridge width changed "+resource+" in "+token+".");
        }
        Check(Amount(original,brickPhase,"workers")>0&&Amount(original,brickPhase,"bricks")>0&&
            Amount(original,TrackPhase,"workers")>0&&Amount(original,WirePhase,"workers")>0,
            "The width specimen is missing structural, track or wiring coefficients.");
        foreach(string basis in new[]{"FIXED","BRIDGE_PILLAR_QUANTITY"}) {
            string priced=RailBridgeWidthCosts.Resize(customPhase.Replace("$AMOUNT_BASIS FIXED","$AMOUNT_BASIS "+basis,StringComparison.Ordinal),baseline,baseline+.5);
            Check(Amount(priced,fixedPhase,"workers")==2m&&Amount(priced,fixedPhase,"prefabpanels")==1m,
                "Width changed amounts priced with basis "+basis+".");
        }
        const string combinedRecipe="$PHASE SOVIET_CONSTRUCTION_NGRAIL_LAYING\n$SHOW 2\n$SHOW 3\n$SHOW 0\n$COST_RESOURCE workers 2\n$COST_RESOURCE steel 1\n";
        string combinedWide=RailBridgeWidthCosts.Resize(combinedRecipe,5,7.5);
        Check(Amount(combinedWide,NarrowTrackPhase,"workers")==3m&&Amount(combinedWide,NarrowTrackPhase,"steel")==1.5m,
            "Width left the only structural quantities unchanged in a combined narrow-gauge track phase.");
        string separatedRecipe=combinedRecipe+"$PHASE SOVIET_CONSTRUCTION_BRICKS_LAYING\n$SHOW 3\n$COST_RESOURCE bricks 1\n";
        string separatedWide=RailBridgeWidthCosts.Resize(separatedRecipe,5,7.5);
        Check(Amount(separatedWide,NarrowTrackPhase,"workers")==2m&&Amount(separatedWide,brickPhase,"bricks")==1.5m,
            "Width scaled track costs as well as a separately priced structural phase.");
        MainWindow? window=null;
        try {
            window=Create(path);window.Show();Wait(()=>Controls<TextBlock>(window).Any(c=>c.Name=="RailBridgeWidth"),"Bridge width controls did not open.");
            Near(Display(Named<TextBlock>(window,"RailBridgeWidth")),baseline,"Current bridge width readout is wrong.");
            Near(Display(Named<TextBlock>(window,"RailBridgeMinimumWidth")),minimum,"Minimum bridge width readout is wrong.");
            var tabs=Named<TabControl>(window,"RailDefinitionTabs");
            Grid? lastTable=null;
            decimal[] Prices() {
                tabs.SelectedIndex=1;Pump();
                Grid? table=null;
                Wait(()=>{
                    var costs=Named<StackPanel>(window,"EraConstructionCosts");
                    table=Controls<Grid>(costs).FirstOrDefault(g=>g.Name=="ConstructionTotals"&&g.RowDefinitions.Count==4);
                    return table!=null&&!ReferenceEquals(table,lastTable);
                },"Bridge width change did not refresh the distance price table.");
                lastTable=table;
                return table!.Children.OfType<Border>().Where(cell=>Grid.GetRow(cell)==3&&Grid.GetColumn(cell)>=table.ColumnDefinitions.Count-2)
                    .OrderBy(Grid.GetColumn).Select(cell=>decimal.Parse(((TextBlock)cell.Child!).Text!,NumberStyles.Number,CultureInfo.CurrentCulture)).ToArray();
            }
            decimal[] beforePrices=Prices();
            Check(beforePrices.Length==2&&beforePrices.All(price=>price>0),"Bridge construction prices must include both currencies.");
            tabs.SelectedIndex=0;Pump();
            Click(Named<Button>(window,"IncreaseRailBridgeWidth"));
            Near(Display(Named<TextBlock>(window,"RailBridgeWidth")),baseline+0.5,"Width plus did not add half a metre.");
            decimal[] widePrices=Prices();
            Check(widePrices.Length==2&&widePrices.Zip(beforePrices).All(pair=>pair.First>pair.Second),"Widening did not increase both projected currency totals.");
            tabs.SelectedIndex=0;Pump();
            Click(Named<Button>(window,"DecreaseRailBridgeWidth"));
            Near(Display(Named<TextBlock>(window,"RailBridgeWidth")),baseline,"Width minus did not remove half a metre.");
            Check(Prices().SequenceEqual(beforePrices),"Narrowing back did not restore the original currency totals.");
            tabs.SelectedIndex=0;Pump();
            int decreases=0;
            while(Named<Button>(window,"DecreaseRailBridgeWidth").IsEnabled&&decreases++<128)
                Click(Named<Button>(window,"DecreaseRailBridgeWidth"));
            Check(!Named<Button>(window,"DecreaseRailBridgeWidth").IsEnabled,"Width decrease did not stop at the minimum.");
            Near(Display(Named<TextBlock>(window,"RailBridgeWidth")),minimum,"Final width decrement did not clamp to minimum.");
            Close(window);window=null;
            Check(protectedAssets.All(p=>File.Exists(p.Key)&&Hash(p.Key)==p.Value),"Discarding width edits changed definition assets.");
            window=Create(path);bool closed=false;window.Closed+=(_,_)=>closed=true;window.Show();
            Wait(()=>Controls<TextBlock>(window).Any(c=>c.Name=="RailBridgeWidth"),"Bridge width controls did not reopen after discard.");
            Near(Display(Named<TextBlock>(window,"RailBridgeWidth")),baseline,"Discarded width edit survived reopening.");
            Click(Named<Button>(window,"IncreaseRailBridgeWidth"));
            tabs=Named<TabControl>(window,"RailDefinitionTabs");
            tabs.SelectedIndex=1;Pump();
            Named<Slider>(window,"CostModifier").Value=140;Pump();
            Click(Named<Button>(window,"ResetConstructionCosts"));
            Check(Named<Slider>(window,"CostModifier").Value==100&&Prices().SequenceEqual(widePrices),
                "Reset did not restore the modifier and default recipe for the bridge's current width.");
            Check(protectedAssets.All(p=>File.Exists(p.Key)&&Hash(p.Key)==p.Value),"Width edit published assets before Save.");
            Click(Controls<Button>(window).Single(b=>b.Content?.ToString()=="Save"));Wait(()=>closed,"Width review Save did not close the editor.");
            Check(File.ReadAllText(path)==original,"Width review Save replaced the source definition.");
            var candidate=Open();candidate.Text=File.ReadAllText(Path.Combine(folder,"definition_injector.bak"));
            Near(RailBridgeWidth.Read(candidate).WidthMetres,baseline+0.5,"Width review did not retain the changed model geometry.");
            string preview=candidate.PreviewText();string widthModel=candidate.Get(RailBridgeWidth.Read(candidate).WidthModelKey)!;
            Check(InfrastructureEdit.Value(preview,RailBridgeWidth.Read(candidate).WidthModelKey)==widthModel,"Preview references a different width model from the draft.");
            CheckRecipe(candidate.Text,baseline+.5);
            _=Project(candidate,"mid");Check(File.ReadAllText(path)==original,"Width cost preview changed the source definition.");
            DefinitionSave.Prepare(candidate).Commit();
            var reopened=Open();Near(RailBridgeWidth.Read(reopened).WidthMetres,baseline+0.5,"Production Save/reopen lost bridge width.");
            CheckRecipe(reopened.Text,baseline+.5);
            Check(RailBridgeTypeLibrary.Match(runtime,reopened).Entry?.Id==originalType.Id,"Width Save/reopen lost its confirmed catalogue type.");
            var reselected=Open();RailBridgeTypeApplication.Apply(reselected,originalType);
            Near(RailBridgeWidth.Read(reselected).WidthMetres,initialWidth.WidthMetres,"Reselecting the same type did not restore natural model width.");
            Check(RailBridgeWidthCosts.RecordedScale(reselected.Text)==1,"Reselecting the bridge type retained the old cost-width scale.");
            CheckRecipe(DefinitionPricing.BaseText(reselected),baseline);
            window=Create(path);window.Show();Wait(()=>Controls<TextBlock>(window).Any(c=>c.Name=="RailBridgeWidth"),"Saved width UI did not reopen.");
            Near(Display(Named<TextBlock>(window,"RailBridgeWidth")),baseline+0.5,"Reopened width UI lost the saved value.");
            Close(window);window=null;
            TestMinimumBridgeWidthSave(path,Open);
            Console.WriteLine("PASS rail bridge width readout/steps/discard/preview/production save/reopen.");
            return new {Family="rail_bridges",Id="width_regression",baselineWidth=baseline,minimumWidth=minimum,savedWidth=baseline+0.5,widthSteps=true,
                discardPreservedSource=true,geometryOnlyLegacyWidth=true,structuralPrices=true,minimumSaveEnforced=true,preview=true,productionSave=true};
        }finally {if(window!=null)Close(window);}
    }
    static double DisplayWidth(TextBlock control)
    {
        string value=Regex.Match(control.Text??"",@"[0-9]+(?:[.,][0-9]+)?").Value;
        return double.Parse(value,CultureInfo.CurrentCulture);
    }

    static bool FitBridgeWidth(MainWindow window)
    {
        double width=DisplayWidth(Named<TextBlock>(window,"RailBridgeWidth"));
        double minimum=DisplayWidth(Named<TextBlock>(window,"RailBridgeMinimumWidth"));
        if(width>=minimum)return false;
        Click(Named<Button>(window,"IncreaseRailBridgeWidth"));
        return true;
    }

    static void FitBridgeWidth(DefinitionDraft draft)
    {
        double minimum=Math.Ceiling(RailBridgeClearance.Calculate(draft).MinimumWidth*100)/100;
        if(RailBridgeWidth.Read(draft).WidthMetres+0.00001<minimum)RailBridgeWidth.Set(draft,minimum);
    }

    static void TestMinimumBridgeWidthSave(string path,Func<DefinitionDraft> open)
    {
        var standard=open();standard.Electrify("NONE");
        double plainMinimum=Math.Ceiling(RailBridgeClearance.Calculate(standard).MinimumWidth*100)/100;
        RailBridgeWidth.Set(standard,plainMinimum);
        DefinitionSave.Prepare(standard).Commit();
        string original=File.ReadAllText(path);
        var hashes=Directory.EnumerateFiles(standard.AssetFolder).ToDictionary(file=>file,Hash);
        var invalid=open();invalid.Electrify("OVERHEAD");
        double wiredMinimum=RailBridgeClearance.Calculate(invalid).MinimumWidth;
        Check(wiredMinimum>plainMinimum+.5,"The width rejection specimen lacks a larger overhead minimum.");
        bool rejected=false;
        try { _=DefinitionSave.Prepare(invalid); }
        catch(IOException error) when(error.Message.Contains("width",StringComparison.OrdinalIgnoreCase)) { rejected=true; }
        Check(rejected&&hashes.All(pair=>File.Exists(pair.Key)&&Hash(pair.Key)==pair.Value),"Production Save accepted a bridge narrower than its overhead minimum or wrote a file on rejection.");

        var window=Create(path);bool closed=false;window.Closed+=(_,_)=>closed=true;
        try {
            window.Show();
            Wait(()=>Controls<ComboBox>(window).Any(control=>control.Name=="Electrification"),"Minimum width editor did not open.");
            var save=Controls<Button>(window).Single(button=>button.Content?.ToString()=="Save");
            Named<ComboBox>(window,"Electrification").SelectedItem=DefinitionDraft.Label("OVERHEAD");Pump();
            Wait(()=>!save.IsEnabled,"Save remained available below the overhead minimum.");
            Check(hashes.All(pair=>File.Exists(pair.Key)&&Hash(pair.Key)==pair.Value),"Changing to overhead while below minimum wrote source files.");
            Check(FitBridgeWidth(window),"Minimum width fixture was unexpectedly already wide enough.");
            Wait(()=>save.IsEnabled,"Save remained disabled after the width reached the overhead minimum.");
            Click(save);Wait(()=>closed,"Review Save at the overhead minimum did not close the editor.");
            Check(File.ReadAllText(path)==original,"Review Save at minimum width replaced the source definition.");
            var candidate=open();
            candidate.Text=File.ReadAllText(Path.Combine(candidate.AssetFolder,Path.GetFileNameWithoutExtension(path)+"_injector.bak"));
            DefinitionSave.Prepare(candidate).Commit();
            var reopened=open();
            Check(reopened.Get("POWER_MODE")=="OVERHEAD"&&RailBridgeWidth.Read(reopened).WidthMetres+.00001>=wiredMinimum,
                "Production Save did not retain the corrected width and electrification.");
        }finally {Close(window);}
    }
    static MainWindow Create(string path)=>new(DefinitionEditorLaunch.Parse(["--edit-definition",path])??throw new IOException("Direct launch not recognized.")) {ReviewDefinitionExports=true,Width=1360,Height=900};
    static JsonElement Project(DefinitionDraft draft,string era){using var json=JsonDocument.Parse(DefinitionSave.ProjectCostsAsync(draft,era).GetAwaiter().GetResult());return json.RootElement.Clone();}
    static void Check(bool value,string message){if(!value)throw new IOException(message);}
    static string Hash(string path)=>Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
    static void CopyFile(string from,string to){Directory.CreateDirectory(Path.GetDirectoryName(to)!);File.Copy(from,to,true);}
    static void CopyTree(string from,string to){if(Directory.Exists(from))foreach(string file in Directory.EnumerateFiles(from,"*",SearchOption.AllDirectories))CopyFile(file,Configuration.Within(to,Path.GetRelativePath(from,file)));}
    static IEnumerable<T> Controls<T>(Control owner) where T:Control=>owner.GetVisualDescendants().OfType<T>().Concat(owner.GetLogicalDescendants().OfType<T>()).Distinct();
    static T Named<T>(Control owner,string name) where T:Control=>Controls<T>(owner).SingleOrDefault(c=>c.Name==name)??throw new IOException("Missing "+typeof(T).Name+" named "+name);
    static bool Shown(Control control)=>control.IsVisible&&control.GetLogicalAncestors().OfType<Control>().All(c=>c.IsVisible);
    // Compare authored summary fields, not template-generated button labels that
    // appear in the visual tree only after layout or opening a modal picker.
    static string Summary(Control control)=>control is TextBlock text?text.Text??"":control is Border {Child:Grid grid}
        ?string.Join("\n",grid.Children.OfType<TextBlock>().Select(t=>t.Text))
        :throw new IOException("Unexpected rail summary control: "+control.GetType().Name);
    static void Click(Button button){button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump();}
    static void Pump()=>Dispatcher.UIThread.RunJobs();
    static void Wait(Func<bool> done,string error){var end=DateTime.UtcNow.AddSeconds(30);while(!done()&&DateTime.UtcNow<end){Pump();Thread.Sleep(10);}Check(done(),error);}
    static void Close(Window window){if(!window.IsVisible)return;window.Close();Pump();foreach(var child in window.OwnedWindows.ToArray()){var discard=Controls<Button>(child).FirstOrDefault(b=>b.Content?.ToString()=="Discard changes");if(discard!=null)Click(discard);else child.Close();}}
}
