using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
namespace WorldOverhaul.Injector;
internal static class CoreSettingsTests
{
    private const string Skills="# custom skills\r\n$SKILL CONSTRUCTION_RAIL_NG\r\n$NAME SKILL_CONSTRUCTION_RAIL_NG\r\n$NATIVE_BEHAVIOR CONSTRUCTION_RAIL_TRACK_LAYER\r\n$SKILL_ADD\r\n";
    private const string Phases="# custom phases\r\n$PHASE narrow_track_laying\r\n$NAME_STR \"Narrow gauge track laying\"\r\n$NAME SOVIET_CONSTRUCTION_NGRAIL_LAYING\r\n$NATIVE_BEHAVIOR RAILWAY_LAYING\r\n$SKILL CONSTRUCTION_RAIL_NG 1.0\r\n$ADD_PHASE\r\n\r\n$PHASE optional\r\n$NAME OPTIONAL_PHASE\r\n$SKILL CONSTRUCTION_CRANE 1\r\n$ADD_PHASE\r\n";
    private static void Check(bool ok,string message){if(!ok)throw new Exception("Core settings: "+message);}
    private static void Reject(Action action,string message){try{action();}catch(InvalidDataException){return;}throw new Exception("Accepted invalid Core setting: "+message);}
    internal static void Run()
    {
        CurrentFieldRoundTrips();
        var catalogue=CoreCatalogueValidation.Parse(Skills,Phases);
        Check(catalogue.Any(i=>i.Name=="CONSTRUCTION_RAIL_NG"&&!i.Native),"custom skill missing");
        Check(catalogue.Any(i=>i.Kind=="PHASE"&&i.Name=="RAILWAY_LAYING"&&i.Native),"native catalogue missing");
        var required=new Dictionary<string,string>{{"SOVIET_CONSTRUCTION_NGRAIL_LAYING","NARROW_GAUGE"},{"SOVIET_CONSTRUCTION_RAILWAY_LAYING","CONVENTIONAL"}};
        var protection=CoreCatalogueValidation.Protected(catalogue,required);
        Check(protection.ContainsKey("PHASE:NARROW_TRACK_LAYING")&&protection.ContainsKey("SKILL:CONSTRUCTION_RAIL_NG")&&protection.ContainsKey("SKILL:CONSTRUCTION_RAIL_TRACK_LAYER"),"rail dependency closure incomplete");
        var draft=new CoreSettingsDraft(Phases,true);Check(draft.Export()==Phases,"opening changed bytes");
        Check(draft.Make("NARROW_TRACK_LAYING","SOVIET_CONSTRUCTION_NGRAIL_LAYING","Narrow gauge track laying","RAILWAY_LAYING",[("CONSTRUCTION_RAIL_NG",1m,false)],draft.Entries[0])==draft.Entries[0].Text,"unchanged edit rewrote phase");
        draft.Entries[1].Removed=true;var reduced=CoreCatalogueValidation.Parse(Skills,draft.Export());CoreCatalogueValidation.CheckProtection(catalogue,reduced,required);
        draft.Entries[0].Removed=true;Reject(()=>CoreCatalogueValidation.CheckProtection(catalogue,CoreCatalogueValidation.Parse(Skills,draft.Export()),required),"required phase removal");
        draft.Entries[0].Removed=false;draft.Entries[1].Removed=false;Check(draft.Export()==Phases,"reverting deletion changed comments or newlines");
        string stripped=SettingsTokens.Remove(Phases,"SKILL");Reject(()=>CoreCatalogueValidation.CheckProtection(catalogue,CoreCatalogueValidation.Parse(Skills,stripped),required),"required phase lost machinery skills");
        Reject(()=>CoreCatalogueValidation.Parse("",Phases),"referenced skill removal");
        Reject(()=>CoreCatalogueValidation.Parse(Skills,Phases.Replace("1.0","-1")),"negative multiplier");
        Reject(()=>CoreCatalogueValidation.Parse(Skills+Skills,Phases),"duplicate skill identity");
        Reject(()=>CoreCatalogueValidation.Parse(Skills.Replace("CONSTRUCTION_RAIL_TRACK_LAYER","MISSING_NATIVE_SKILL"),Phases),"unsupported behavior");
        var skillDraft=new CoreSettingsDraft(Skills,false);skillDraft.Add(skillDraft.Make("SECOND_LAYER","SKILL_SECOND_LAYER","","CONSTRUCTION_RAIL_TRACK_LAYER",[]));
        var withSkill=CoreCatalogueValidation.Parse(skillDraft.Export(),Phases);Check(withSkill.Any(i=>i.Name=="SECOND_LAYER"),"new skill rejected");
        draft.Add(draft.Make("NEW_PHASE","NEW_PHASE_TOKEN","New phase","",[("SECOND_LAYER",.5m,false)]));CoreCatalogueValidation.Parse(skillDraft.Export(),draft.Export());
        Console.WriteLine("PASS: Core launcher parser, native catalogue, add/remove roundtrips, rail dependency closure, duplicate identities, unsupported behavior and multiplier rejection.");
    }
    private static void CurrentFieldRoundTrips()
    {
        const string modern="$SKILL BORING\r\n$NAME SKILL_BORING\r\n# retained machine note\r\n$MACHINE NONE\r\n$OFFICE ROAD\r\n$OFFICE DEMOLITION\r\n$POSE TUNNEL_FACE\r\n$CATEGORY_STR \"Roadheaders\"\r\n$SKILL_ADD\r\n";
        var skill=new CoreSettingsDraft(modern,false);
        Check(skill.Make("BORING","SKILL_BORING","","",[],skill.Entries[0])==modern,"modern skill no-op changed fields");
        string edited=skill.SetFields(modern,new Dictionary<string,string[]>{{"OFFICE",["RAIL"]}});
        Check(edited.Contains("# retained machine note\r\n$MACHINE NONE\r\n")&&edited.Contains("$POSE TUNNEL_FACE\r\n")&&edited.Contains("$CATEGORY_STR \"Roadheaders\""),"field edit lost unrelated content");
        Check(InfrastructureDefinitions.Directives(edited).Where(d=>d.Key=="$OFFICE").Select(d=>d.Value).SequenceEqual(["RAIL"]),"repeatable field replacement duplicated offices");
        Check(skill.SetFields(edited,new Dictionary<string,string[]>{{"OFFICE",["RAIL"]}})==edited,"repeated save rewrote field");
        const string phase="$PHASE BORE\n$NAME BORE\n$PHASE_LIKE TUNNELING\n$MACHINE_SLOTS 1\n$BUILDING_MACHINE_SLOTS AUTHORED\n$SKILL GRAVEL_MINING 1\n$ADD_PHASE\n";
        var draft=new CoreSettingsDraft(phase,true);
        Check(draft.Make("BORE","BORE","","TUNNELING",[("GRAVEL_MINING",1m,false)],draft.Entries[0])==phase,"PHASE_LIKE no-op changed syntax");
        string labelled=draft.Make("BORE","BORE","Bore tunnel","TUNNELING",[("GRAVEL_MINING",1m,false)],draft.Entries[0]);
        Check(labelled.Contains("$PHASE_LIKE TUNNELING\n")&&!labelled.Contains("$NATIVE_BEHAVIOR")&&labelled.Contains("$MACHINE_SLOTS 1\n"),"label edit changed family or slots");
        Reject(()=>skill.SetFields(modern,new Dictionary<string,string[]>{{"NAME",["SKILL_OTHER"]}}),"identity edit");
        Console.WriteLine("PASS: current construction fields, repeatable rows, aliases and no-op preservation.");
    }
    internal static int RunUi(string[] args)
    {
        try {
            Run();SelfTests.SuppressSteamRefresh=true;SelfTests.SuppressRemoteFeeds=true;
            string output=Path.GetFullPath(Program.Argument(args,"--output")??Path.Combine(AppContext.BaseDirectory,"core-ui"));Directory.CreateDirectory(output);
            if(Program.Argument(args,"--current-game-root") is string currentGame)return RunCurrent(currentGame,output);
            string game=Path.Combine(output,"fixture-game"),root=Path.Combine(game,"WorldOverhaul/config");
            string core=Path.Combine(root,"core"),rails=Path.Combine(root,"infrastructure/rails/profiles");Directory.CreateDirectory(core);Directory.CreateDirectory(rails);
            string skillsPath=Path.Combine(core,"vehicle_skills.ini"),phasesPath=Path.Combine(core,"construction_phases.ini"),classesPath=Path.Combine(rails,"rail_classes.ini");
            File.WriteAllText(skillsPath,Skills,new System.Text.UTF8Encoding(true));File.WriteAllText(phasesPath,Phases,new System.Text.UTF8Encoding(true));
            File.WriteAllText(classesPath,"$RAIL_CLASS_PROFILE NARROW_GAUGE\n$REQUIRED_PHASE SOVIET_CONSTRUCTION_NGRAIL_LAYING\n$RAIL_CLASS_PROFILE_ADD\n");
            Program.BuildApp().UseHeadless(new AvaloniaHeadlessPlatformOptions {UseHeadlessDrawing=false}).SetupWithoutStarting();
            InjectorConfiguration.LoadOrCreate(Path.Combine(game,"WorldOverhaul")).SaveUiMode(LauncherMode.ContentCreator);
            var window=new MainWindow(game);window.Show();Dispatcher.UIThread.RunJobs();
            void Render(string name){Dispatcher.UIThread.RunJobs();using var bmp=new RenderTargetBitmap(new PixelSize(1200,900),new Vector(96,96));bmp.Render(window);bmp.Save(Path.Combine(output,name+".png"));}
            void Click(Button button){button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Dispatcher.UIThread.RunJobs();}
            Button Named(string name)=>window.GetVisualDescendants().OfType<Button>().Single(b=>b.Name==name);
            window.Navigate("create_content");Render("create-content");
            window.Navigate("core");Render("core");var toggle=window.GetVisualDescendants().OfType<ToggleSwitch>().Single(t=>t.Name=="CoreEnabled");Check(toggle.IsChecked==true&&!toggle.IsEnabled,"Core toggle not fixed on");
            var nav=window.GetVisualDescendants().OfType<Button>().Where(b=>b.Classes.Contains("nav")).ToArray();Check(Array.FindIndex(nav,b=>b.Content?.ToString()=="Core")+1==Array.FindIndex(nav,b=>b.Content?.ToString()=="Infrastructure"),"Core sidebar order");
            window.Navigate("core_phases");Render("phases");
            Check(!window.GetVisualDescendants().OfType<Button>().Any(b=>b.Content?.ToString() is "Save changes" or "Cancel"),"list has draft commands");
            var removes=window.GetVisualDescendants().OfType<Button>().Where(b=>b.Content?.ToString()=="Remove").ToArray();Check(removes.Length==2&&!removes[0].IsEnabled&&removes[1].IsEnabled,"required phase not protected");
            Click(window.GetVisualDescendants().OfType<Button>().First(b=>b.Content?.ToString()=="Edit"));
            var phaseModal=window.OwnedWindows.Single();
            Check(phaseModal.GetVisualDescendants().OfType<TextBox>().Single(t=>t.Name=="CoreIdentifier").IsReadOnly,"existing phase identity editable");
            Check(!phaseModal.GetVisualDescendants().OfType<ComboBox>().Single(c=>c.Name=="CoreRuleSkill").IsEnabled,"required skill can be changed");
            using(var shot=new RenderTargetBitmap(new PixelSize(700,690),new Vector(96,96))){shot.Render(phaseModal);shot.Save(Path.Combine(output,"phase-editor.png"));}
            Click(phaseModal.GetVisualDescendants().OfType<Button>().Single(b=>b.Content?.ToString()=="Save changes"));
            Check(File.ReadAllText(phasesPath)==Phases,"no-op dialog save changed file");
            Check(!window.OwnedWindows.Any(),"saved modal still open");
            window.Navigate("core_skills");Render("skills");
            Check(!window.GetVisualDescendants().OfType<Button>().Single(b=>b.Content?.ToString()=="Remove").IsEnabled,"required skill removable");
            Click(Named("AddCoreDefinition"));var modal=window.OwnedWindows.Single();modal.GetVisualDescendants().OfType<TextBox>().Single(t=>t.Name=="CoreIdentifier").Text="TEST_LAYER";Dispatcher.UIThread.RunJobs();
            Check(File.ReadAllText(skillsPath)==Skills,"typing wrote before dialog Save");
            Click(modal.GetVisualDescendants().OfType<Button>().Single(b=>b.Content?.ToString()=="Save changes"));
            Check(CoreCatalogueValidation.Parse(File.ReadAllText(skillsPath),Phases).Any(i=>i.Name=="TEST_LAYER"),"dialog save did not persist skill");Check(File.ReadAllBytes(skillsPath)[0]==239,"BOM lost");
            Click(window.GetVisualDescendants().OfType<Button>().Single(b=>b.Content?.ToString()=="Remove"&&b.IsEnabled));modal=window.OwnedWindows.Single();
            Check(File.ReadAllText(skillsPath).Contains("TEST_LAYER"),"remove wrote before confirmation");
            Click(modal.GetVisualDescendants().OfType<Button>().Single(b=>b.Content?.ToString()=="Cancel"));
            Check(File.ReadAllText(skillsPath).Contains("TEST_LAYER"),"cancelled remove changed file");
            Click(window.GetVisualDescendants().OfType<Button>().Single(b=>b.Content?.ToString()=="Remove"&&b.IsEnabled));modal=window.OwnedWindows.Single();Click(modal.GetVisualDescendants().OfType<Button>().Single(b=>b.Content?.ToString()=="Remove"));
            Check(!File.ReadAllText(skillsPath).Contains("TEST_LAYER"),"confirmed delete failed");
            Click(Named("AddCoreDefinition"));modal=window.OwnedWindows.Single();modal.GetVisualDescendants().OfType<TextBox>().Single(t=>t.Name=="CoreIdentifier").Text="DISCARD_ME";
            Click(modal.GetVisualDescendants().OfType<Button>().Single(b=>b.Content?.ToString()=="Cancel"));var warning=modal.OwnedWindows.Single();
            Click(warning.GetVisualDescendants().OfType<Button>().Single(b=>b.Content?.ToString()=="Keep editing"));Check(window.OwnedWindows.Any(),"keep editing closed editor");
            modal.Close();Dispatcher.UIThread.RunJobs();warning=modal.OwnedWindows.Single();Click(warning.GetVisualDescendants().OfType<Button>().Single(b=>b.Content?.ToString()=="Discard changes"));
            Check(!File.ReadAllText(skillsPath).Contains("DISCARD_ME"),"discard wrote entry");
            window.Navigate("core_phases");Dispatcher.UIThread.RunJobs();Click(window.GetVisualDescendants().OfType<Button>().Single(b=>b.Content?.ToString()=="Remove"&&b.IsEnabled));modal=window.OwnedWindows.Single();
            File.AppendAllText(classesPath,"$RAIL_CLASS_PROFILE NEW_CLASS\n$REQUIRED_PHASE OPTIONAL_PHASE\n$RAIL_CLASS_PROFILE_ADD\n");Click(modal.GetVisualDescendants().OfType<Button>().Single(b=>b.Content?.ToString()=="Remove"));Check(File.ReadAllText(phasesPath)==Phases,"remove ignored newly added rail dependency");
            // An external edit after opening must keep the editor open and preserve the file.
            window.Navigate("core_skills");Click(Named("AddCoreDefinition"));modal=window.OwnedWindows.Single();modal.GetVisualDescendants().OfType<TextBox>().Single(t=>t.Name=="CoreIdentifier").Text="CONFLICT_LAYER";File.AppendAllText(skillsPath,"# external edit\r\n");
            Click(modal.GetVisualDescendants().OfType<Button>().Single(b=>b.Content?.ToString()=="Save changes"));Check(window.OwnedWindows.Any()&&!File.ReadAllText(skillsPath).Contains("CONFLICT_LAYER"),"conflicting save lost external changes");
            modal.Close();Dispatcher.UIThread.RunJobs();warning=modal.OwnedWindows.Single();Click(warning.GetVisualDescendants().OfType<Button>().Single(b=>b.Content?.ToString()=="Discard changes"));
            window.Navigate("core");Check(!window.OwnedWindows.Any(),"list navigation prompts for unsaved changes");window.Close();
            Console.WriteLine("PASS: Core list without Save/Cancel, dialog save, no pre-save writes, no-op/BOM preservation, confirmed/cancelled removal, discard/keep editing, live dependency recheck and external conflict. Fixture files only.");return 0;
        }catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
    }
    private static int RunCurrent(string game,string output)
    {
        string root=Path.Combine(game,"WorldOverhaul/config");
        string skills=CoreCatalogueValidation.Read(root,"core/vehicle_skills.ini"),phases=CoreCatalogueValidation.Read(root,"core/construction_phases.ini");
        var catalogue=CoreCatalogueValidation.Parse(skills,phases,root);
        var required=CoreCatalogueValidation.RequiredPhases(root);var protection=CoreCatalogueValidation.Protected(catalogue,required);
        Check(protection.ContainsKey("PHASE:ROAD_BORING")&&protection.ContainsKey("PHASE:CABLE_LAYING"),"current road and utility dependencies missing");
        Check(catalogue.Count(i=>i.Native&&i.Kind=="PHASE")==20,"current native phase 19 missing");
        Check(catalogue.Any(i=>i.Name=="CONSTRUCTION_RAIL_NG"&&i.Owner=="infrastructure"),"component metadata missing");
        Reject(()=>CoreCatalogueValidation.Parse(skills.Replace("$MACHINE NONE","$MACHINE UNKNOWN"),phases,root),"invalid machine");
        Reject(()=>CoreCatalogueValidation.Parse(skills,phases.Replace("$MACHINE_SLOTS 1","$MACHINE_SLOTS 9"),root),"machine slots above limit");
        Reject(()=>CoreCatalogueValidation.Parse(skills.Replace("$POSE TUNNEL_FACE","$POSE UNKNOWN_ROUTINE"),phases,root),"unknown routine");
        Program.BuildApp().UseHeadless(new AvaloniaHeadlessPlatformOptions {UseHeadlessDrawing=false}).SetupWithoutStarting();
        var window=new MainWindow(game);window.Show();Dispatcher.UIThread.RunJobs();
        void Click(Button button){button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Dispatcher.UIThread.RunJobs();}
        void Capture(Control control,string name){using var shot=new RenderTargetBitmap(new PixelSize(1200,900),new Vector(96,96));shot.Render(control);shot.Save(Path.Combine(output,name+".png"));}
        if(UiAudience.CurrentMode<LauncherMode.ContentEditor)UiAudience.SetCurrentMode(LauncherMode.ContentEditor);
        window.Navigate("core_skills");Dispatcher.UIThread.RunJobs();Capture(window,"current-skills");
        Click(window.GetVisualDescendants().OfType<Button>().First(b=>b.Content?.ToString()=="Edit"));
        var modal=window.OwnedWindows.Single();
        Check(modal.GetVisualDescendants().OfType<TextBox>().Any(t=>t.Name=="CorePOSE"&&t.Text=="TUNNEL_FACE"),"current skill routine not populated");
        Capture(modal,"current-skill-editor");Click(modal.GetVisualDescendants().OfType<Button>().Single(b=>b.Content?.ToString()=="Save changes"));
        Check(!window.OwnedWindows.Any(),"current skill no-op save rejected");Check(CoreCatalogueValidation.Read(root,"core/vehicle_skills.ini")==skills,"current skill no-op changed file");
        Click(window.GetVisualDescendants().OfType<Button>().First(b=>b.Content?.ToString()=="Edit"));modal=window.OwnedWindows.Single();
        modal.GetVisualDescendants().OfType<TextBox>().Single(t=>t.Name=="CoreDEFAULT_C").Text="0.5";
        Click(modal.GetVisualDescendants().OfType<Button>().Single(b=>b.Content?.ToString()=="Save changes"));
        Check(!window.OwnedWindows.Any(),"current skill scalar edit rejected");
        string changed=CoreCatalogueValidation.Read(root,"core/vehicle_skills.ini");
        Check(SettingsTokens.Read(new CoreSettingsDraft(changed,false).Entries[0].Text,"DEFAULT_C")=="0.5","scalar edit did not save");
        Check(changed.Replace("$DEFAULT_C 0.5\r\n","").Replace("$DEFAULT_C 0.5\n","")==skills,"scalar edit changed unrelated skill bytes");
        Click(window.GetVisualDescendants().OfType<Button>().First(b=>b.Content?.ToString()=="Edit"));modal=window.OwnedWindows.Single();
        var defaultC=modal.GetVisualDescendants().OfType<TextBox>().Single(t=>t.Name=="CoreDEFAULT_C");Check(defaultC.Text=="0.5","saved skill did not reopen");defaultC.Text="";
        Click(modal.GetVisualDescendants().OfType<Button>().Single(b=>b.Content?.ToString()=="Save changes"));
        Check(CoreCatalogueValidation.Read(root,"core/vehicle_skills.ini")==skills,"reverting scalar did not restore original");
        window.Navigate("core_phases");Dispatcher.UIThread.RunJobs();Capture(window,"current-phases");
        Click(window.GetVisualDescendants().OfType<Button>().First(b=>b.Content?.ToString()=="Edit"));modal=window.OwnedWindows.Single();Capture(modal,"current-phase-editor");
        Click(modal.GetVisualDescendants().OfType<Button>().Single(b=>b.Content?.ToString()=="Save changes"));
        Check(!window.OwnedWindows.Any(),"current phase no-op save rejected");Check(CoreCatalogueValidation.Read(root,"core/construction_phases.ini")==phases,"current phase no-op changed file");
        string nativeOriginal=CoreCatalogueValidation.Read(root,"core/native_construction_phases.ini");
        window.GetVisualDescendants().OfType<Expander>().Single(e=>e.Header?.ToString()=="Native definitions").IsExpanded=true;Dispatcher.UIThread.RunJobs();
        Click(window.GetVisualDescendants().OfType<Button>().First(b=>b.Content?.ToString()=="Edit native rules"));modal=window.OwnedWindows.Single();
        Check(!modal.GetVisualDescendants().OfType<ComboBox>().Single(c=>c.Name=="CoreBehavior").IsEnabled,"native family was editable");
        var slots=modal.GetVisualDescendants().OfType<TextBox>().Single(t=>t.Name=="CoreBUILDING_MACHINE_SLOTS");string prior=slots.Text??"";slots.Text="3";
        Capture(modal,"current-native-phase-editor");Click(modal.GetVisualDescendants().OfType<Button>().Single(b=>b.Content?.ToString()=="Save changes"));
        Check(!window.OwnedWindows.Any(),"native phase edit rejected");
        window.GetVisualDescendants().OfType<Expander>().Single(e=>e.Header?.ToString()=="Native definitions").IsExpanded=true;Dispatcher.UIThread.RunJobs();
        Click(window.GetVisualDescendants().OfType<Button>().First(b=>b.Content?.ToString()=="Edit native rules"));modal=window.OwnedWindows.Single();
        slots=modal.GetVisualDescendants().OfType<TextBox>().Single(t=>t.Name=="CoreBUILDING_MACHINE_SLOTS");Check(slots.Text=="3","native slots did not reopen");slots.Text=prior;
        Click(modal.GetVisualDescendants().OfType<Button>().Single(b=>b.Content?.ToString()=="Save changes"));
        // The changed directive may move within its block; all other blocks must stay exact.
        var beforeNative=new CoreSettingsDraft(nativeOriginal,true);var afterNative=new CoreSettingsDraft(CoreCatalogueValidation.Read(root,"core/native_construction_phases.ini"),true);
        Check(beforeNative.Entries.Skip(1).Select(e=>e.Text).SequenceEqual(afterNative.Entries.Skip(1).Select(e=>e.Text)),"native edit changed unrelated blocks");
        window.Close();Console.WriteLine("PASS: current tester construction source ordering, owner metadata, 20 native phases, routines and schema rejection, road/utility/catalogue protection, populated headless editors and no-op saves.");return 0;
    }
}
