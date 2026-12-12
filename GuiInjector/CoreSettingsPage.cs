using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using System.Globalization;
namespace WorldOverhaul.Injector;

public sealed partial class MainWindow
{
    private static Button EditorAsyncButton(string label, Func<Task> action, string? role = null)
    {
        var button = AsyncButton(label, action);
        button.Classes.Add("editorAction");
        if (role != null) button.Classes.Add(role);
        return button;
    }
    private static Button EditorActionButton(string label, Action action, string? role = null)
    {
        var button = ActionButton(label, action);
        button.Classes.Add("editorAction");
        if (role != null) button.Classes.Add(role);
        else if (label == "Remove") button.Classes.Add("dangerAction");
        else if (label == "Cancel") button.Classes.Add("secondaryAction");
        else if (label.StartsWith("Save", StringComparison.Ordinal) || label.StartsWith("Apply", StringComparison.Ordinal)) button.Classes.Add("saveAction");
        return button;
    }
    private void EnsureCoreMenu()
    {
        var existing=menu.FirstOrDefault(m=>m.Id=="core");menu.RemoveAll(m=>m.Id=="core");
        int index=menu.FindIndex(m=>m.Id=="infrastructure");menu.Insert(index<0?0:index,existing is null?new("core","root","Core"):existing with {Parent="root",Label="Core"});
        foreach(var route in new[]{new MenuEntry("core_phases","core","Construction phases"),new MenuEntry("core_skills","core","Vehicle skills")})if(!menu.Any(m=>m.Id==route.Id))menu.Add(route);
    }
    // Session-only selection until component activation is connected. Never write
    // this presentation state into Core settings or the Loader registrations.
    private bool coreEnabledSelection=true;
    private void CoreOverview()
    {
        var toggle=new ToggleSwitch {Name="CoreEnabled",IsChecked=coreEnabledSelection,OnContent="Enabled",OffContent="Disabled",
            FontSize=17,FontWeight=FontWeight.SemiBold,MinWidth=144,Foreground=Brush.Parse("#FFF0D6"),VerticalAlignment=VerticalAlignment.Center};
        Avalonia.Automation.AutomationProperties.SetName(toggle,"Enable Core");
        ToolTip.SetTip(toggle,"Changes the selection only for now. Enabling and disabling the component will be connected later.");
        toggle.IsCheckedChanged+=(_,_)=>{
            coreEnabledSelection=toggle.IsChecked==true;
            SetStatus("Core selection changed. Component activation is not connected yet.");
        };
        var activation=new Border {Name="CoreEnabledOutline",Child=toggle,Padding=new(8,4),CornerRadius=new(4),VerticalAlignment=VerticalAlignment.Center};
        UiAudience.SetMinimumMode(activation,LauncherMode.Player);
        AddComponentOverviewHeader("Core",
            "The foundation of WorldOverhaul: expanded game rules, improved visuals, eras and tools for custom content.",activation);
        var settings=new StackPanel {Name="CoreInlineSettings",Spacing=18,Margin=new(20,12,20,40)};
        page.Children.Add(settings);
        CoreSettings(settings);
    }

    private (StackPanel Body,StackPanel SaveFeedback) AddCorePlayerConfiguration(StackPanel target)
    {
        var saveFeedback=new StackPanel {Margin=new(16,0)};
        var body=AddComponentConfiguration(target,"CorePlayerConfiguration","Core player configuration",LauncherMode.Player,
            ComponentConfigurationBackButton(),saveFeedback);
        return (body,saveFeedback);
    }

    private Button ComponentConfigurationBackButton(string returnPage="home")
    {
        var back=SettingsBackButton(returnPage,markAudience:false);
        back.MinHeight=42;
        back.Padding=new(13,8);
        back.Content=new StackPanel {Orientation=Orientation.Horizontal,Spacing=8,Children={
            new PathIcon {Width=14,Height=14,Data=Geometry.Parse("M7 0 L8.5 1.5 L4 6 H14 V8 H4 L8.5 12.5 L7 14 L0 7 Z")},
            new TextBlock {Text="Back",VerticalAlignment=VerticalAlignment.Center}
        }};
        Avalonia.Automation.AutomationProperties.SetName(back,"Back");
        return back;
    }

    private StackPanel AddCoreConfiguration(StackPanel target,string name,string title,LauncherMode mode)
    {
        var body=AddComponentConfiguration(target,name,title,mode);
        if(mode==LauncherMode.ContentEditor){
            var construction=CoreEditorPlaceholder("EditConstruction","Edit construction");
            construction.MinWidth=216;
            construction.HorizontalAlignment=HorizontalAlignment.Left;
            body.Children.Add(construction);
        }else if(mode==LauncherMode.ContentCreator){
            body.Children.Add(CoreCreatorToolsGrid());
        }
        return body;
    }

    private StackPanel AddComponentConfiguration(StackPanel target,string name,string title,LauncherMode mode,
        Button? back=null,StackPanel? saveFeedback=null)
    {
        var body=new StackPanel {Name=name+"Body",Spacing=14,Margin=new(16)};
        var titleText=new TextBlock {Name=name+"Title",Text=title,FontSize=28,FontWeight=FontWeight.Bold,
            Foreground=Brush.Parse("#263027"),TextWrapping=TextWrapping.Wrap,VerticalAlignment=VerticalAlignment.Center};
        var disclosure=ComponentDisclosureButton(name,title,body);
        if(mode==LauncherMode.Player)UiAudience.SetMinimumMode(disclosure,LauncherMode.ContentEditor);
        int titleColumn=back==null?0:1;
        var heading=new Grid {ColumnDefinitions=new(back==null?"*,Auto":"Auto,*,Auto"),ColumnSpacing=16};
        if(back!=null)heading.Children.Add(back);
        Grid.SetColumn(titleText,titleColumn);
        Grid.SetColumn(disclosure,titleColumn+1);
        heading.Children.Add(titleText);
        heading.Children.Add(disclosure);
        var header=new Border {Background=Brush.Parse("#D7DED1"),MinHeight=66,Padding=new(16,12),Child=heading};
        var content=new StackPanel {Children={header}};
        if(saveFeedback!=null)content.Children.Add(saveFeedback);
        content.Children.Add(body);
        var card=Panel(content);
        card.Name=name;
        card.Padding=new(0);
        card.Margin=new(0);
        UiAudience.SetMinimumMode(card,mode);
        target.Children.Add(card);
        return body;
    }

    private static string SectionStateFile(string name) => "state/launcher/sections/" + name + ".state";

    private bool SettingsSectionOpen(string name, bool defaultOpen)
    {
        string relative = SectionStateFile(name);
        string key = Path.Combine(RuntimeRoot, relative);
        if (menuOpenStates.TryGetValue(key, out bool open)) return open;
        try {
            string path = Configuration.Within(RuntimeRoot, relative);
            var file = new FileInfo(path);
            if (file.Exists && file.Length <= 8)
                defaultOpen = File.ReadAllText(path).Trim() switch { "1" => true, "0" => false, _ => defaultOpen };
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            log.WriteException("Could not read settings section state: " + name, ex);
        }
        return menuOpenStates[key] = defaultOpen;
    }

    private void SaveSettingsSection(string name, bool open)
    {
        string relative = SectionStateFile(name);
        menuOpenStates[Path.Combine(RuntimeRoot, relative)] = open;
        Guard(() => Configuration.SaveAtomic(Configuration.Within(RuntimeRoot, relative), open ? "1\n" : "0\n"));
    }

    private Button ComponentDisclosureButton(string name,string title,StackPanel body)
    {
        bool open=SettingsSectionOpen(name, true);
        var label=new TextBlock {Name=name+"ToggleLabel",FontSize=15,VerticalAlignment=VerticalAlignment.Center};
        var chevron=new PathIcon {Width=14,Height=14,Foreground=Brushes.White,VerticalAlignment=VerticalAlignment.Center};
        var up=Geometry.Parse("M0 6 L7 0 L14 6 L12.5 8 L7 3.2 L1.5 8 Z");
        var down=Geometry.Parse("M0 2 L1.5 0 L7 4.8 L12.5 0 L14 2 L7 8 Z");
        var toggle=StyleLauncherAction(new Button {Name="Toggle"+name,
            Width=152,MinHeight=42,Padding=new(13,8),HorizontalContentAlignment=HorizontalAlignment.Center,
            Content=new StackPanel {Orientation=Orientation.Horizontal,Spacing=9,Children={label,chevron}}
        },"componentDisclosure");
        void UpdateToggle()
        {
            // A filtered-out disclosure cannot reopen a collapsed section.
            body.IsVisible=!toggle.IsVisible||open;
            string action=open?"Hide":"Show";
            label.Text=action+" settings";
            chevron.Data=open?up:down;
            Avalonia.Automation.AutomationProperties.SetName(toggle,action+" "+title);
        }
        toggle.PropertyChanged+=(_,e)=>{
            if(e.Property==IsVisibleProperty)UpdateToggle();
        };
        toggle.Click+=(_,_)=>{
            open=!open;
            SaveSettingsSection(name, open);
            UpdateToggle();
        };
        UpdateToggle();
        return toggle;
    }

    internal Expander RememberExpander(string key,Expander expander)
    {
        expander.IsExpanded=menuOpenStates.GetValueOrDefault(key,expander.IsExpanded);
        expander.PropertyChanged+=(_,e)=>{
            if(e.Property==Expander.IsExpandedProperty)menuOpenStates[key]=expander.IsExpanded;
        };
        return expander;
    }

    private static StackPanel AddConfigurationSection(StackPanel target,string name,string title)
    {
        var heading=new TextBlock {Text=title,FontSize=20,FontWeight=FontWeight.SemiBold,
            VerticalAlignment=VerticalAlignment.Center,TextWrapping=TextWrapping.Wrap};
        var header=new Border {Background=Brush.Parse("#E9DDC5"),Padding=new(14,8),Child=heading};
        var body=new StackPanel {Name=name,Spacing=12,Margin=new(14)};
        var section=new Border {Background=Brush.Parse("#F5F0E5"),BorderBrush=Brush.Parse("#CEC4AD"),
            BorderThickness=new(1),Child=new StackPanel {Children={header,body}}};
        target.Children.Add(section);
        return body;
    }

    private static TextBlock CoreSettingsDescription(string text)=>new() {
        Text=text,FontSize=16,LineHeight=24,Foreground=Brush.Parse("#2D3029"),
        TextWrapping=TextWrapping.Wrap,MaxWidth=760,HorizontalAlignment=HorizontalAlignment.Left
    };

    private static Grid CoreCreatorToolsGrid()
    {
        (string Name,string Label)[] editors=[
            ("EditCitizens","Edit Citizens"),("EditSounds","Edit Sounds"),
            ("EditParticleEffects","Edit particle effects"),("EditAnimations","Edit animations")
        ];
        var grid=ComponentActionGrid(editors.Select(editor=>CoreEditorPlaceholder(editor.Name,editor.Label)));
        grid.Name="CoreCreatorToolsGrid";
        return grid;
    }

    private static Grid ComponentActionGrid(IEnumerable<Button> buttons,int columns=2)
    {
        var grid=new Grid {ColumnSpacing=12,RowSpacing=12};
        for(int column=0;column<columns;column++)
            grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
        int index=0;
        foreach(var button in buttons){
            if(index%columns==0)grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            button.HorizontalAlignment=HorizontalAlignment.Stretch;
            button.VerticalAlignment=VerticalAlignment.Stretch;
            Grid.SetColumn(button,index%columns);
            Grid.SetRow(button,index/columns);
            grid.Children.Add(button);
            index++;
        }
        return grid;
    }

    private static Button CoreEditorPlaceholder(string name,string label)
    {
        var button=new Button {Name=name,MinHeight=52,FontSize=14,Padding=new(14,10),
            HorizontalAlignment=HorizontalAlignment.Stretch,VerticalAlignment=VerticalAlignment.Stretch,
            Classes={"editorAction"}};
        button.Content=MarkEditorComingSoon(button,label);
        return button;
    }

    private static StackPanel MarkEditorComingSoon(Button button,string label,IBrush? statusForeground=null)
    {
        button.IsEnabled=false;
        button.Classes.Add("comingSoon");
        var caption=new StackPanel {Spacing=3,Children={
            new TextBlock {Text=label,TextWrapping=TextWrapping.Wrap},
            new TextBlock {Text="Coming soon",FontSize=11,Foreground=statusForeground??Brush.Parse("#FFE2A2")}
        }};
        Avalonia.Automation.AutomationProperties.SetName(button,label+", coming soon");
        return caption;
    }
    private void AddComponentOverviewHeader(string title,string description,Control activation)
    {
        var header=new Grid {ColumnDefinitions=new("*,Auto"),ColumnSpacing=24};
        var caption=new StackPanel {Spacing=8};
        caption.Children.Add(new TextBlock {Text=title,FontSize=28,FontWeight=FontWeight.SemiBold,Foreground=Brush.Parse("#FFF0D6")});
        caption.Children.Add(new TextBlock {Text=description,FontSize=15,Foreground=Brush.Parse("#E2DCCB"),TextWrapping=TextWrapping.Wrap});
        header.Children.Add(caption);Grid.SetColumn(activation,1);header.Children.Add(activation);
        page.Children.Add(new Border {Name=title+"Header",Child=header,Padding=new(28,18),Background=Brush.Parse("#364333"),
            BorderBrush=Brush.Parse("#73846A"),BorderThickness=new(0,0,0,1),
            HorizontalAlignment=HorizontalAlignment.Stretch,VerticalAlignment=VerticalAlignment.Top});
    }
    internal static Border ComponentSettingsRow(Control content)=>new() {
        Child=content,Padding=new(14,12),Background=Brushes.White,
        BorderBrush=Brush.Parse("#D8CFBE"),BorderThickness=new(1),CornerRadius=new(3)
    };
    private static TextBlock CoreDescription(string text)=>new() {Text=text,FontSize=15,Foreground=Brush.Parse("#40392F"),TextWrapping=TextWrapping.Wrap};
    internal static async Task<bool> ConfirmCoreAction(Window owner,string title,string message,string accept,string confirmRole="confirmDangerAction")
    {
        var dialog=new Window {Title=title,Width=460,SizeToContent=SizeToContent.Height,CanResize=false,WindowStartupLocation=WindowStartupLocation.CenterOwner};
        var body=new StackPanel {Margin=new(24),Spacing=20};body.Children.Add(CoreDescription(message));
        var actions=new StackPanel {Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Spacing=12};
        actions.Children.Add(EditorActionButton(title=="Unsaved changes"?"Keep editing":"Cancel",()=>dialog.Close(false),"secondaryAction"));
        actions.Children.Add(EditorActionButton(accept,()=>dialog.Close(true),confirmRole));body.Children.Add(actions);dialog.Content=body;
        return await dialog.ShowDialog<bool>(owner);
    }
    private static string CoreFriendly(string value)=>CultureInfo.InvariantCulture.TextInfo.ToTitleCase(value.Replace('_',' ').ToLowerInvariant());
    private sealed record SkillOption(string Key){public override string ToString()=>CoreFriendly(Key);}
    private void CoreDefinitions(bool phases)
    {
        page.Children.Add(SettingsBackButton("core"));
        string skills=CoreCatalogueValidation.Read(ConfigRoot,"core/vehicle_skills.ini"),phaseText=CoreCatalogueValidation.Read(ConfigRoot,"core/construction_phases.ini");
        var catalogue=CoreCatalogueValidation.Parse(skills,phaseText,ConfigRoot);
        var protectedItems=CoreCatalogueValidation.Protected(catalogue,CoreCatalogueValidation.RequiredPhases(ConfigRoot));
        string relative=phases?"core/construction_phases.ini":"core/vehicle_skills.ini";
        string path=Configuration.Within(ConfigRoot,relative);
        string original=File.ReadAllText(path,new System.Text.UTF8Encoding(false,true));
        bool bom=File.ReadAllBytes(path).AsSpan().StartsWith(new byte[]{239,187,191});
        // Both reads must describe the same original, including when an outside editor is active.
        if(original!=(phases?phaseText:skills))throw new IOException("Core settings changed while opening. Reopen this page.");
        var draft=new CoreSettingsDraft(original,phases);
        bool excludeCustom=DefinitionListing.IsExcluded(original);
        IReadOnlyList<CoreCatalogueItem> Validate(string candidate,bool fresh)
        {
            string s=fresh?CoreCatalogueValidation.Read(ConfigRoot,"core/vehicle_skills.ini"):skills;
            string p=fresh?CoreCatalogueValidation.Read(ConfigRoot,"core/construction_phases.ini"):phaseText;
            var before=fresh?CoreCatalogueValidation.Parse(s,p,ConfigRoot):catalogue;
            var after=CoreCatalogueValidation.Parse(phases?s:candidate,phases?candidate:p,ConfigRoot);
            var requirements=CoreCatalogueValidation.RequiredPhases(ConfigRoot);
            CoreCatalogueValidation.CheckProtection(catalogue,after,requirements);
            CoreCatalogueValidation.CheckProtection(before,after,requirements);
            return after;
        }
        void Commit(string candidate)
        {
            if(busy)throw new IOException("Wait for installation preparation to finish.");
            using var lease=RequiredPreparation.Acquire(RuntimeRoot);
            if(Configuration.Within(ConfigRoot,relative)!=path||(File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)
                throw new IOException("The settings path changed. Reopen this page.");
            Validate(candidate,true);
            if(candidate!=original)Configuration.SaveAtomic(path,(bom?"\uFEFF":"")+candidate,original);
        }
        page.Children.Add(CoreDescription("Add or edit a definition, then save it in its editor. Changes take effect on the next game launch."));
        page.Children.Add(CoreDescription("Definitions used by installed content cannot be removed."));
        var error=new TextBlock {Foreground=Brushes.DarkRed,TextWrapping=TextWrapping.Wrap};page.Children.Add(error);
        var entries=new StackPanel {Spacing=12};
        var add=EditorAsyncButton(phases?"+ Add construction phase":"+ Add vehicle skill",async()=>{
            try {string? result=await EditCoreEntry(draft,null,catalogue,false,text=>Commit(draft.Export()+"\n"+text));if(result==null)return;Navigate(phases?"core_phases":"core_skills");}
            catch(Exception ex){error.Text=ex.Message;}
        },"saveAction");add.Name="AddCoreDefinition";page.Children.Add(add);page.Children.Add(entries);
        void Render()
        {
            entries.Children.Clear();
            foreach(var entry in draft.Entries.Where(e=>!excludeCustom&&!e.Removed)){
                string id=entry.Value(phases?"PHASE":"SKILL"),token=entry.Value("NAME");
                var item=catalogue.FirstOrDefault(c=>c.Kind==(phases?"PHASE":"SKILL")&&c.Token.TrimStart('$').Equals(token.TrimStart('$'),StringComparison.OrdinalIgnoreCase));
                string? reason=item!=null?protectedItems.GetValueOrDefault(item.Kind+":"+item.Name):null;
                var row=new Grid {ColumnDefinitions=new("*,Auto,Auto"),ColumnSpacing=12};var label=new StackPanel {Spacing=6};
                label.Children.Add(new TextBlock {Text=phases&&entry.Value("NAME_STR").Length>0?entry.Value("NAME_STR"):CoreFriendly(id),FontSize=18,FontWeight=FontWeight.SemiBold});
                label.Children.Add(CoreDescription(token));if(reason!=null)label.Children.Add(CoreDescription(reason));row.Children.Add(label);
                var edit=EditorAsyncButton("Edit",async()=>{try{string? result=await EditCoreEntry(draft,entry,catalogue,reason!=null,text=>{string old=entry.Text;entry.Text=text;try{Commit(draft.Export());}finally{entry.Text=old;}});if(result==null)return;Navigate(phases?"core_phases":"core_skills");}catch(Exception ex){error.Text=ex.Message;}});if(item is {Native:false} && item.Owner!="core"){edit.IsEnabled=false;ToolTip.SetTip(edit,"This entry is supplied by "+item.Owner+"; this old local block is ignored by Core.");}Grid.SetColumn(edit,1);row.Children.Add(edit);
                var remove=EditorAsyncButton("Remove",async()=>{try{if(!await ConfirmCoreAction(this,"Remove definition",$"Remove {CoreFriendly(id)}? This will save the removal to the configuration file.","Remove"))return;entry.Removed=true;try{Commit(draft.Export());}finally{entry.Removed=false;}Navigate(phases?"core_phases":"core_skills");}catch(Exception ex){error.Text=ex.Message;}});remove.Classes.Add("dangerAction");remove.IsEnabled=reason==null;ToolTip.SetTip(remove,reason??"Confirm removal from the configuration file.");Grid.SetColumn(remove,2);row.Children.Add(remove);entries.Children.Add(Panel(row));
            }
            if(entries.Children.Count==0)entries.Children.Add(CoreDescription(excludeCustom?"No custom definitions are shown.":"No custom definitions. Use Add to create one."));
        }
        Render();
        var native=new StackPanel {Spacing=12};
        string nativeRelative=phases?"core/native_construction_phases.ini":"core/native_vehicle_skills.ini";
        string nativePath=Configuration.Within(ConfigRoot,nativeRelative);
        string? nativeText=File.Exists(nativePath)?CoreCatalogueValidation.Read(ConfigRoot,nativeRelative):null;
        var nativeDraft=nativeText==null?null:new CoreSettingsDraft(nativeText,phases);
        bool excludeNative=nativeText!=null&&DefinitionListing.IsExcluded(nativeText);
        bool nativeBom=nativeText!=null&&File.ReadAllBytes(nativePath).AsSpan().StartsWith(new byte[]{239,187,191});
        foreach(var item in catalogue.Where(i=>i.Native&&i.Kind==(phases?"PHASE":"SKILL"))){
            var entry=nativeDraft?.Entries.FirstOrDefault(e=>e.Value(phases?"PHASE":"SKILL").Equals(item.Name,StringComparison.OrdinalIgnoreCase));
            if(excludeNative&&entry!=null)continue;
            var label=new StackPanel {Spacing=3};label.Children.Add(Text(CoreFriendly(item.Name)));
            bool editable=entry!=null&&(phases||item.Name=="GRAVEL_MINING"||item.Name.StartsWith("CONSTRUCTION_",StringComparison.Ordinal));
            label.Children.Add(CoreDescription(protectedItems.GetValueOrDefault(item.Kind+":"+item.Name)??(editable?"Native definition · identity fixed":"Built into Core · read-only")));
            if(editable)label.Children.Add(EditorAsyncButton("Edit native rules",async()=>{
                try{
                    await EditCoreEntry(nativeDraft!,entry,catalogue,protectedItems.ContainsKey(item.Kind+":"+item.Name),text=>{
                        if(busy)throw new IOException("Wait for installation preparation to finish.");
                        using var lease=RequiredPreparation.Acquire(RuntimeRoot);
                        string before=entry!.Text;entry.Text=text;string candidate;try{candidate=nativeDraft!.Export();}finally{entry.Text=before;}
                        var s=CoreCatalogueValidation.Read(ConfigRoot,"core/vehicle_skills.ini");var p=CoreCatalogueValidation.Read(ConfigRoot,"core/construction_phases.ini");
                        var current=CoreCatalogueValidation.Parse(s,p,ConfigRoot);
                        var after=CoreCatalogueValidation.Parse(s,p,ConfigRoot,phases?null:candidate,phases?candidate:null);
                        var requirements=CoreCatalogueValidation.RequiredPhases(ConfigRoot);
                        CoreCatalogueValidation.CheckProtection(catalogue,after,requirements);CoreCatalogueValidation.CheckProtection(current,after,requirements);
                        if(Configuration.Within(ConfigRoot,nativeRelative)!=nativePath||(File.GetAttributes(nativePath)&FileAttributes.ReparsePoint)!=0)throw new IOException("Settings path changed. Reopen this page.");
                        if(candidate!=nativeText)Configuration.SaveAtomic(nativePath,(nativeBom?"\uFEFF":"")+candidate,nativeText!);
                    },nativeEntry:true);
                    Navigate(phases?"core_phases":"core_skills");
                }catch(Exception ex){error.Text=ex.Message;}
            }));
            native.Children.Add(label);
        }
        string definitionsMenu=phases?"core_phases":"core_skills";
        page.Children.Add(RememberExpander(definitionsMenu+"/native",new Expander {
            Header="Native definitions",Content=native,HorizontalAlignment=HorizontalAlignment.Stretch}));
        var supplied=new StackPanel {Spacing=12};
        foreach(var item in catalogue.Where(i=>!i.Native&&i.Owner!="core"&&i.Kind==(phases?"PHASE":"SKILL"))){
            var label=new StackPanel {Spacing=3};label.Children.Add(Text(CoreFriendly(item.Name)));
            label.Children.Add(CoreDescription("Component-supplied by "+item.Owner+" · read-only"));supplied.Children.Add(label);
        }
        if(supplied.Children.Count>0)page.Children.Add(RememberExpander(definitionsMenu+"/supplied",new Expander {
            Header="Component-supplied definitions · read-only",Content=supplied,HorizontalAlignment=HorizontalAlignment.Stretch}));
    }
    private async Task<string?> EditCoreEntry(CoreSettingsDraft draft,CoreSettingsDraft.Entry? entry,IReadOnlyList<CoreCatalogueItem> catalogue,bool required,Action<string>? validate=null,bool nativeEntry=false)
    {
        bool phases=draft.Phases;
        var dialog=new Window {Title=entry==null?(phases?"Add construction phase":"Add vehicle skill"):(phases?"Edit construction phase":"Edit vehicle skill"),Width=700,Height=760,WindowStartupLocation=WindowStartupLocation.CenterOwner};
        var body=new StackPanel {Spacing=12,Margin=new(24)};
        TextBox Field(string title,string value,string name,bool readOnly=false){body.Children.Add(Text(title));var box=new TextBox {Name=name,Text=value,IsReadOnly=readOnly};body.Children.Add(box);return box;}
        var id=Field("Identifier",entry?.Value(phases?"PHASE":"SKILL")??"","CoreIdentifier",entry!=null);
        var token=Field("Script token",entry?.Value("NAME")??"","CoreToken",entry!=null);
        if(entry==null)id.TextChanged+=(_,_)=>token.Text=(phases?"SOVIET_CONSTRUCTION_":"SKILL_")+(id.Text??"").Trim().Replace(' ','_').ToUpperInvariant();
        else body.Children.Add(CoreDescription("Identifiers stay fixed so existing definitions keep referring to this entry."));
        TextBox? name=phases?Field("Display name (optional)",entry?.Value("NAME_STR")??"","CoreDisplayName"):null;
        body.Children.Add(Text(phases?"Phase family":"Copy native skill (optional)"));
        string existingBehavior=draft.Behavior(entry);
        var disallowedFamilies=new[]{"GROUNDWORKS","INTERNAL_PHASE_7","UNMAPPED_PHASE_17","INTERNAL_PHASE_18","INTERNAL_PHASE_19"};
        var behaviorOptions=new[]{""}.Concat(catalogue.Where(c=>c.Native&&c.Kind==(phases?"PHASE":"SKILL")&&(!phases||nativeEntry||!disallowedFamilies.Contains(c.Name))).Select(c=>c.Name)).Append(existingBehavior).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var behavior=new ComboBox {Name="CoreBehavior",ItemsSource=behaviorOptions,SelectedItem=existingBehavior,HorizontalAlignment=HorizontalAlignment.Stretch};body.Children.Add(behavior);
        behavior.IsEnabled=!nativeEntry;
        body.Children.Add(CoreDescription(phases?"An empty family uses Core's generic construction behavior.":"Empty fields use Core's defaults or the copied skill's values. Repeated fields use one row per line."));
        var fieldEdits=new Dictionary<string,TextBox>();
        var fieldOriginals=new Dictionary<string,string>();
        void Option(string key,string title,bool repeated=false){
            string value=entry==null?"":string.Join("\n",InfrastructureDefinitions.Directives(entry.Text).Where(d=>d.Key=="$"+key).Select(d=>d.Value));
            var box=Field(title,value,"Core"+key);box.AcceptsReturn=repeated;if(repeated)box.MinHeight=65;
            fieldEdits.Add(key,box);fieldOriginals.Add(key,value);
        }
        if(phases){Option("MACHINE_SLOTS","Infrastructure machine slots (0–8; empty = 0)");Option("BUILDING_MACHINE_SLOTS","Building machine slots (AUTHORED or 0–8)");}
        else{
            Option("PARAMETERS","Parameter count (1–3)");Option("DEFAULT_C","Default parameter C");
            Option("MACHINE","Machine identity (NONE, EXCAVATOR, BULLDOZER, CRANE, PAVER, ROLLER, RAIL_CRANE, RAIL_CRANE2, TRACK_LAYER, BORER)");
            Option("OFFICE","Offices (ROAD, RAIL, DEMOLITION or NONE; one per line)",true);
            Option("DISPATCH","Dispatch: class [skill or SELF [rate [minimum]]] (one per line)",true);
            Option("POSE","Work pose or routine (empty = inherited/default)");
            Option("CATEGORY","Purchase category");Option("CATEGORY_STR","Purchase category label (quoted)");
            Option("HELPS_PHASE","Additional phase links: phase multiplier (one per line)",true);
            if(nativeEntry)foreach(string key in new[]{"PARAMETERS","DEFAULT_C","CATEGORY","CATEGORY_STR"})fieldEdits[key].IsReadOnly=true;
        }
        var rules=new List<(ComboBox Skill,NumericUpDown Multiplier,CheckBox Conditional)>();var ruleRows=new StackPanel {Spacing=10};
        if(phases){
            body.Children.Add(Text("Machinery skills and work multipliers"));body.Children.Add(CoreDescription("1.0 uses normal work output. Skills required by installed content cannot be removed."));body.Children.Add(ruleRows);
            void AddRule(string skill,decimal multiplier,bool conditional,bool locked){
                var row=new Grid {ColumnDefinitions=new("*,100,Auto"),ColumnSpacing=10};
                var options=catalogue.Where(c=>c.Kind=="SKILL").Select(c=>new SkillOption(c.Name)).ToArray();
                var resolved=catalogue.FirstOrDefault(c=>c.Kind=="SKILL"&&(c.Name.Equals(CoreCatalogueValidation.SkillName(skill),StringComparison.OrdinalIgnoreCase)||c.Token.TrimStart('$').Equals(skill.TrimStart('$'),StringComparison.OrdinalIgnoreCase)))?.Name??skill;
                var choice=new ComboBox {Name="CoreRuleSkill",ItemsSource=options,SelectedItem=options.FirstOrDefault(o=>o.Key==resolved)??options.First(),IsEnabled=!locked,HorizontalAlignment=HorizontalAlignment.Stretch};
                var value=new NumericUpDown {Name="CoreRuleMultiplier",Value=multiplier,Minimum=Math.Min(.001m,multiplier),Maximum=Math.Max(1000000m,multiplier),Increment=.1m,FormatString="0.###"};ToolTip.SetTip(value,"Work multiplier");
                var condition=new CheckBox {Content="Only when rail-crane tunneling is allowed",IsChecked=conditional};
                var rule=(choice,value,condition);rules.Add(rule);row.Children.Add(choice);Grid.SetColumn(value,1);row.Children.Add(value);
                var container=new StackPanel {Spacing=4};container.Children.Add(row);container.Children.Add(condition);
                var remove=EditorActionButton("Remove",()=>{rules.Remove(rule);ruleRows.Children.Remove(container);});remove.IsEnabled=!locked;Grid.SetColumn(remove,2);row.Children.Add(remove);ruleRows.Children.Add(container);
            }
            if(entry!=null)foreach(var line in InfrastructureDefinitions.Directives(entry.Text).Where(d=>d.Key=="$SKILL")){
                string[] values=line.Value.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries);
                bool conditional=InfrastructureDefinitions.Directives(entry.Text).Any(d=>d.Key=="$SKILL_CONDITION"&&CoreCatalogueValidation.SkillName(d.Value.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries)[0])==CoreCatalogueValidation.SkillName(values[0]));
                AddRule(values[0],decimal.Parse(values[1],NumberStyles.Float,CultureInfo.InvariantCulture),conditional,required);
            }
            body.Children.Add(EditorActionButton("+ Add machinery skill",()=>AddRule("CONSTRUCTION_CRANE",1,false,false),"saveAction"));
        }
        var error=new TextBlock {Foreground=Brushes.DarkRed,TextWrapping=TextWrapping.Wrap};body.Children.Add(error);
        string Snapshot()=>System.Text.Json.JsonSerializer.Serialize(new { Id=id.Text,Token=token.Text,Name=name?.Text,Behavior=behavior.SelectedItem,Fields=fieldEdits.ToDictionary(p=>p.Key,p=>p.Value.Text),Rules=rules.Select(r=>new {Skill=(r.Skill.SelectedItem as SkillOption)?.Key,Value=r.Multiplier.Value,Conditional=r.Conditional.IsChecked}).ToArray() });
        string initial=Snapshot();bool closeAllowed=false,confirming=false;
        dialog.Closing+=async(_,e)=>{
            if(closeAllowed||Snapshot()==initial)return;
            e.Cancel=true;if(confirming)return;confirming=true;
            try{if(await ConfirmCoreAction(dialog,"Unsaved changes","Discard your unsaved changes?","Discard changes")){closeAllowed=true;dialog.Close();}}finally{confirming=false;}
        };
        var buttons=new StackPanel {Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Spacing=12};buttons.Children.Add(EditorActionButton("Cancel",()=>dialog.Close()));
        buttons.Children.Add(EditorActionButton("Save changes",()=>{try{
            string candidate=draft.Make(id.Text??"",token.Text??"",name?.Text??"",behavior.SelectedItem as string??"",rules.Select(r=>((r.Skill.SelectedItem as SkillOption)?.Key??"",r.Multiplier.Value??0,r.Conditional.IsChecked==true)),entry);
            candidate=draft.SetFields(candidate,fieldEdits.Where(p=>(p.Value.Text??"")!=fieldOriginals[p.Key]).ToDictionary(p=>p.Key,p=>(p.Value.Text??"").Split('\n')));
            validate?.Invoke(candidate);closeAllowed=true;dialog.Close(candidate);
        }catch(Exception ex){error.Text=ex.Message;}}));
        var layout=new Grid {RowDefinitions=new("*,Auto")};
        layout.Children.Add(new ScrollViewer {Content=body,HorizontalScrollBarVisibility=Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled});
        buttons.Margin=new Thickness(24,12);Grid.SetRow(buttons,1);layout.Children.Add(buttons);
        dialog.Content=layout;return await dialog.ShowDialog<string?>(this);
    }
}
