using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using System.Globalization;

namespace WorldOverhaul.Injector;

public sealed partial class MainWindow
{
    private void RailClassOverview()
    {
        leaveDefinitionEditor?.Invoke(); leaveDefinitionEditor=null; definitionDirty=null;
        EditorFooter(false); page.Children.Clear();
        page.Children.Add(SettingsBackButton("infrastructure"));
        page.Children.Add(new TextBlock { Text="Rail classes",Classes={"heading"},Margin=new(0) });
        page.Children.Add(Text("Track dimensions, curve and slope limits, and vehicle compatibility. Changes apply to every railway using the class on the next game launch."));
        var error=new TextBlock { Name="RailClassError",Foreground=Brush.Parse("#9C352A"),TextWrapping=TextWrapping.Wrap };
        var library=new RailClassLibrary(RuntimeRoot);
        IReadOnlyList<RailClassEntry> entries;
        try { entries=library.Load(); }
        catch(Exception ex) { page.Children.Add(Text("Rail classes could not be loaded: "+ex.Message)); return; }
        var add=EditorAsyncButton("+ Add rail class",async()=>{
            if(busy||savingDefinition){error.Text="Wait for the current operation to finish.";return;}
            try {
                string folder=Configuration.Within(RuntimeRoot,"config/infrastructure/rails/profiles");
                var choice=await new NewContentDialog("rail class",entries.Select(e=>new ContentTemplate(e.Id,e.Name,
                    string.IsNullOrWhiteSpace(e.Settings.GetValueOrDefault("BADGE"))?"":Configuration.Within(folder,e.Settings["BADGE"]),
                    DefinitionDirectory:folder)).ToArray()){Icon=Icon,ShowInTaskbar=false}.ShowDialog<NewContentChoice?>(this);
                if(choice==null)return;
                var draft=choice.TemplateId==null?library.NewDraft():library.CopyDraft(entries.Single(e=>e.Id==choice.TemplateId));
                await OpenRailClassEditor(library,draft);
            }catch(Exception ex){error.Text=ex.Message;}
        });
        add.Name="AddRailClass";add.Classes.Add("saveAction");add.FontSize=20;add.Padding=new(24,12);add.MinWidth=260;
        page.Children.Add(add);page.Children.Add(error);
        page.Children.Add(Text($"{entries.Count} rail classes",true));
        var cards=new Avalonia.Controls.Primitives.UniformGrid { Name="RailClassCards",Columns=3,HorizontalAlignment=HorizontalAlignment.Stretch };
        cards.SizeChanged+=(_,_)=>cards.Columns=Math.Max(1,(int)(cards.Bounds.Width/240));
        foreach(var entry in entries.OrderBy(e=>e.IsCustom).ThenBy(e=>e.Name,StringComparer.CurrentCultureIgnoreCase)) {
            var body=new Grid { RowDefinitions=new("46,Auto,Auto,Auto,Auto"),RowSpacing=8 };
            var heading=new StackPanel {Spacing=2};
            heading.Children.Add(new TextBlock {Text=entry.Name,FontSize=19,FontWeight=FontWeight.SemiBold,TextTrimming=TextTrimming.CharacterEllipsis});
            // Builder labels may intentionally group multiple distinct profiles.
            heading.Children.Add(new TextBlock {Text=CoreFriendly(entry.Id),FontSize=12,Foreground=Brush.Parse("#514633"),TextTrimming=TextTrimming.CharacterEllipsis});
            ToolTip.SetTip(heading,entry.Id);
            body.Children.Add(heading);
            void Row(Control control,int row){Grid.SetRow(control,row);body.Children.Add(control);}
            Row(Text($"Gauge: {entry.Gauge:0.###} m · Width: {entry.TrackWidth:0.###} m"),1);
            Row(Text($"Curve radius: {entry.MinimumRadius:0.###} m\nMaximum slope: {entry.MaximumGrade:0.###}%"),2);
            Row(new TextBlock {Text="Vehicles: "+CoreFriendly(entry.VehicleGroup),TextWrapping=TextWrapping.Wrap,Foreground=Brush.Parse("#514633"),FontSize=13},3);
            var edit=EditorAsyncButton("Edit",async()=>{
                if(busy||savingDefinition){error.Text="Wait for the current operation to finish.";return;}
                try{await OpenRailClassEditor(library,library.Edit(entry));}catch(Exception ex){error.Text=ex.Message;}
            });edit.Name="EditRailClass_"+entry.Id;edit.HorizontalAlignment=HorizontalAlignment.Stretch;
            Row(edit,4);
            cards.Children.Add(new Border {Child=body,Padding=new(12),Margin=new(0,0,10,10),Background=Brush.Parse("#F8F3E8"),BorderBrush=Brush.Parse("#CEC4AD"),BorderThickness=new(1),CornerRadius=new(3)});
        }
        page.Children.Add(cards);
    }

    internal async Task OpenRailClassEditor(RailClassLibrary library, RailClassDraft draft, bool headless = false)
    {
        using var editDraft = draft;
        var openingPage = page.Children.FirstOrDefault();
        var openingContent = Content;
        var catalogue = await Task.Run(() => CoreCatalogueValidation.Parse(
            CoreCatalogueValidation.Read(ConfigRoot, "core/vehicle_skills.ini"),
            CoreCatalogueValidation.Read(ConfigRoot, "core/construction_phases.ini"), ConfigRoot));
        if (lifetime.IsCancellationRequested || page.Children.FirstOrDefault() != openingPage ||
            !ReferenceEquals(Content, openingContent)) return;

        bool dirty = false;
        await ShowCatalogueWorkspace(CreateEditor, editor => dirty || editor.HasPendingChanges,
            _ => savingDefinition, RailClassOverview);

        RailClassEditorLayout CreateEditor(Action saved, Action cancel)
        {
            var preview = new RailClassAssetPreview(draft, gameRoot, headless, log: message => log.Write(message));
            var notifications = new CatalogueNotificationArea { Name = "RailClassEditorError" };
            void Report(string message)
            {
                if (string.IsNullOrEmpty(message)) notifications.Clear();
                else notifications.Error(message);
            }
            void Changed()
            {
                dirty = true;
                preview.Refresh();
            }

            var details = BuildRailClassDetails(library, draft, catalogue, Changed, out var numbers);
            var sectionControls = new RailClassSectionControls(this, library, draft, gameRoot, Changed, Report, preview.SetTramPole);
            var save = EditorAsyncButton("Save", async () =>
            {
                if (busy || savingDefinition)
                {
                    Report("Wait for the current operation to finish.");
                    return;
                }
                RailClassEditorLayout editor = (RailClassEditorLayout)Content!;
                try
                {
                    if (!sectionControls.FlushPending()) return;
                    if (numbers.Any(input => input.Value == null))
                        throw new IOException("Fill in all dimensions and limits under Details before saving.");
                    RailClassLibrary.Validate(draft);
                    if (draft.Existing != null && !await ConfirmCoreAction(this, "Save rail class",
                        "Saving this rail class will update every railway and rail bridge using it on the next game launch. Continue?",
                        "Save", "saveAction")) return;

                    savingDefinition = true;
                    editor.IsEnabled = false;
                    Report("");
                    await library.SaveAsync(draft);
                    saved();
                    SetStatus("Rail class saved. Changes apply on the next game launch.");
                }
                catch (Exception ex)
                {
                    Report(ex.Message);
                    log.WriteException("Rail class save failed", ex);
                }
                finally
                {
                    savingDefinition = false;
                    editor.IsEnabled = true;
                }
            });
            save.Name = "SaveRailClass";
            var cancelButton = EditorActionButton("Cancel", cancel);
            cancelButton.Name = "CancelRailClass";
            return new RailClassEditorLayout(draft, save, cancelButton, details.General, details.Requirements,
                preview, sectionControls, notifications);
        }
    }

    private (Control General, Control Requirements) BuildRailClassDetails(RailClassLibrary library, RailClassDraft draft,
        IReadOnlyList<CoreCatalogueItem> catalogue, Action changed, out List<NumericUpDown> requiredNumbers)
    {
        StackPanel Field(string label,Control input)=>new(){Spacing=4,Children={new TextBlock{Text=label,FontSize=14},input}};
        Grid Pair(Control a,Control b){var row=new Grid{ColumnDefinitions=new("*,*"),ColumnSpacing=12};row.Children.Add(a);Grid.SetColumn(b,1);row.Children.Add(b);return row;}
        var phases=catalogue.Where(p=>p.Kind=="PHASE").ToArray();
        var details = new StackPanel { Name = "RailClassDetailsFields", Spacing = 10 };
        var requirements = new StackPanel { Name = "RailClassDetailsRequirements", Spacing = 10 };
        var name = new TextBox { Name = "RailClassName", Text = draft.Name, HorizontalAlignment = HorizontalAlignment.Stretch };
        name.TextChanged += (_, _) => { draft.Name = name.Text ?? ""; changed(); };
        details.Children.Add(Field("Name", name));
        var numbers = new List<NumericUpDown>();
        requiredNumbers = numbers;
        StackPanel Section(StackPanel parent,string title,string? help=null){
            var content=new StackPanel {Spacing=10};content.Children.Add(new TextBlock {Text=title,FontSize=19,FontWeight=FontWeight.SemiBold});
            if(help!=null)content.Children.Add(new TextBlock {Text=help,FontSize=13,TextWrapping=TextWrapping.Wrap,Foreground=Brush.Parse("#514633")});
            parent.Children.Add(Panel(content));return content;
        }
        void NumberPair(StackPanel target,(string Key,string Label,double Value,Action<double> Set) a,(string Key,string Label,double Value,Action<double> Set) b){
            Control Make((string Key,string Label,double Value,Action<double> Set) f){
                var input=new NumericUpDown {Name="RailClass_"+f.Key,Value=(decimal)f.Value,Increment=0.1m,FormatString="0.###",HorizontalAlignment=HorizontalAlignment.Stretch};numbers.Add(input);
                input.ValueChanged+=(_,_)=>{if(input.Value is {} v)f.Set((double)v);changed();};return Field(f.Label,input);
            }
            target.Children.Add(Pair(Make(a),Make(b)));
        }
        var dimensions=Section(details,"Track dimensions");
        NumberPair(dimensions,("Gauge","Gauge (m)",draft.Gauge,v=>draft.Gauge=v),("TrackWidth","Track width (m)",draft.TrackWidth,v=>draft.TrackWidth=v));
        var track=Section(details,"Track limits");
        NumberPair(track,("MinimumRadius","Minimum curve radius (m)",draft.MinimumRadius,v=>draft.MinimumRadius=v),("MaximumGrade","Maximum slope (%)",draft.MaximumGrade,v=>draft.MaximumGrade=v));
        var bridge=Section(details,"Bridge limits","Separate limits for rail bridges using this class.");
        NumberPair(bridge,("BridgeMinimumRadius","Minimum curve radius (m)",draft.BridgeMinimumRadius,v=>draft.BridgeMinimumRadius=v),("BridgeMaximumGrade","Maximum slope (%)",draft.BridgeMaximumGrade,v=>draft.BridgeMaximumGrade=v));
        var geometry=Section(details,"Geometry and placement","Heights are relative to the builder-provided base. Existing optional settings are preserved until edited.");
        foreach(string key in RailClassLibrary.NumericSettings.Except(new[]
        {
            "SLEEPER_DISTANCE", "SLEEPER_HEIGHT", "BALLAST_HEIGHT", "BALLAST_EDGE_HEIGHT",
            "RAIL_BASE_HEIGHT", "RAIL_PROFILE_HEIGHT", "RAIL_PROFILE_HALF_WIDTH",
            "CATANARY_DISTANCE", "CATENARY_OFFSET"
        })) {
            string value=draft.Settings.GetValueOrDefault(key,"");
            var input=new NumericUpDown {Name="RailClass_"+key,Value=decimal.TryParse(value,NumberStyles.Float,CultureInfo.InvariantCulture,out var number)?number:null,Increment=0.01m,FormatString="0.###",HorizontalAlignment=HorizontalAlignment.Stretch};
            ToolTip.SetTip(input,"An empty value uses the native default. Heights and distances are in metres.");
            input.ValueChanged+=(_,_)=>{if(input.Value is decimal entered)draft.Settings[key]=entered.ToString(CultureInfo.InvariantCulture);else draft.Settings.Remove(key);changed();};
            geometry.Children.Add(Field(CoreFriendly(key),input));
        }
        var assets=Section(details,"Class options");
        foreach(string key in new[] { "BADGE", "UPGRADE_CATEGORY", "FORM_SUPPORT" }) {
            string current=draft.Settings.GetValueOrDefault(key,"");
            var options=library.Choices(key).Prepend(current).Distinct().ToArray();
            var input=new ComboBox {Name="RailClass_"+key,ItemsSource=options,SelectedItem=current,HorizontalAlignment=HorizontalAlignment.Stretch};
            input.SelectionChanged+=(_,_)=>{if(input.SelectedItem is string value){draft.Settings[key]=value;changed();}};
            assets.Children.Add(Field(CoreFriendly(key),input));
        }
        foreach(string key in RailClassLibrary.BooleanSettings) {
            var input=new CheckBox {Name="RailClass_"+key,Content=CoreFriendly(key),IsThreeState=true,IsChecked=draft.Settings.TryGetValue(key,out var value)?value=="1":null};
            input.IsCheckedChanged+=(_,_)=>{if(input.IsChecked is bool enabled)draft.Settings[key]=enabled?"1":"0";else draft.Settings.Remove(key);changed();};assets.Children.Add(input);
        }
        var compatibility=Section(requirements,"Compatibility","Classes with the same vehicle group can share ordinary trains. The service group controls construction and maintenance vehicle compatibility.");
        TextBox Group(string key,string value,Action<string> set){
            var field=new TextBox {Name="RailClass_"+key,Text=value,HorizontalAlignment=HorizontalAlignment.Stretch};
            field.TextChanged+=(_,_)=>{set(field.Text??"");changed();};return field;
        }
        compatibility.Children.Add(Field("Vehicle groups (space separated)",Group("VehicleGroup",draft.VehicleGroup,v=>draft.VehicleGroup=v)));
        compatibility.Children.Add(Field("Service groups (space separated)",Group("ServiceGroup",draft.ServiceGroup,v=>draft.ServiceGroup=v)));
        compatibility.Children.Add(Field("Compatible connections (space separated)",Group("COMPATIBLE_CONNECTION",draft.Settings.GetValueOrDefault("COMPATIBLE_CONNECTION",""),v=>{if(string.IsNullOrWhiteSpace(v))draft.Settings.Remove("COMPATIBLE_CONNECTION");else draft.Settings["COMPATIBLE_CONNECTION"]=v;})));
        var mode=new ComboBox {Name="RailClass_PlacementMode",ItemsSource=new[]{"Standard","Metro"},SelectedIndex=draft.PlacementMode=="METRO"?1:0,HorizontalAlignment=HorizontalAlignment.Stretch};
        mode.SelectionChanged+=(_,_)=>{draft.PlacementMode=mode.SelectedIndex==1?"METRO":"STANDARD";changed();};compatibility.Children.Add(Field("Placement mode",mode));
        var construction=Section(requirements,"Required construction phases","Every railway recipe using this class must include these phases. Materials and amounts are set in the railway editor.");
        var rows=new StackPanel {Spacing=6};construction.Children.Add(rows);
        string PhaseName(string token){var item=phases.FirstOrDefault(p=>p.Token.TrimStart('$')==token.TrimStart('$'));return item==null?CoreFriendly(token):CoreFriendly(item.Name);}
        void RefreshPhases(){
            rows.Children.Clear();
            foreach(string token in draft.RequiredPhases.ToArray()) {
                var row=new Grid {ColumnDefinitions=new("*,Auto"),ColumnSpacing=8};row.Children.Add(new TextBlock {Text=PhaseName(token),TextWrapping=TextWrapping.Wrap,VerticalAlignment=VerticalAlignment.Center});
                var remove=EditorActionButton("×",()=>{draft.RequiredPhases.Remove(token);changed();RefreshPhases();});remove.Classes.Add("dangerAction");Avalonia.Automation.AutomationProperties.SetName(remove,"Remove "+PhaseName(token));Grid.SetColumn(remove,1);row.Children.Add(remove);rows.Children.Add(row);
            }
        }
        RefreshPhases();
        var addPhase=EditorAsyncButton("+ Add construction phase",async()=>{
            var available=phases.Where(p=>!draft.RequiredPhases.Contains(p.Token.TrimStart('$'),StringComparer.OrdinalIgnoreCase)).ToArray();
            var picker=new Window {Name="RailClassPhasePicker",Title="Add construction phase",Width=430,SizeToContent=SizeToContent.Height,WindowStartupLocation=WindowStartupLocation.CenterOwner,CanResize=false};
            var body=new StackPanel {Margin=new(20),Spacing=12};picker.Content=body;
            if(available.Length==0){
                body.Children.Add(Text("All available phases have already been added."));
                var close=EditorActionButton("Close",picker.Close);close.Classes.Add("secondaryAction");body.Children.Add(close);
            }
            else {
                var choices=new ComboBox {ItemsSource=available.Select(p=>CoreFriendly(p.Name)).ToArray(),SelectedIndex=0,HorizontalAlignment=HorizontalAlignment.Stretch};body.Children.Add(choices);
                var confirm=EditorActionButton("Add",()=>{draft.RequiredPhases.Add(available[choices.SelectedIndex].Token.TrimStart('$'));changed();RefreshPhases();picker.Close();});
                confirm.Classes.Add("saveAction");body.Children.Add(confirm);
                body.Children.Add(EditorActionButton("Cancel",picker.Close));
            }
            await picker.ShowDialog(this);
        });addPhase.Classes.Add("saveAction");construction.Children.Add(addPhase);
        return (details, requirements);
    }
}
