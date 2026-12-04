using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace WorldOverhaul.Injector;

internal static partial class ConstructionPickers
{
    private sealed record ConstructionPhaseChoice(string Token,string Name)
    {
        public override string ToString()=>Name;
    }

    internal static async Task<string?> Phase(Window owner,string gameRoot,string? selectedToken=null)
    {
        var phases=await Task.Run(()=>{
            string configRoot=Configuration.Within(gameRoot,"WorldOverhaul/config");
            string skills=CoreCatalogueValidation.Read(configRoot,"core/vehicle_skills.ini");
            string custom=CoreCatalogueValidation.Read(configRoot,"core/construction_phases.ini");
            string native=CoreCatalogueValidation.Read(configRoot,"core/native_construction_phases.ini");
            var catalogue=CoreCatalogueValidation.Parse(skills,custom,configRoot,nativePhases:native);
            var nativeDraft=new CoreSettingsDraft(native,true);
            var customDraft=new CoreSettingsDraft(custom,true);
            return catalogue.Where(item=>item.Kind=="PHASE"&&!item.Token.TrimStart('$').StartsWith("INTERNAL_",StringComparison.OrdinalIgnoreCase)).Select(item=>{
                string token=item.Token.TrimStart('$');
                var entry=item.Native?nativeDraft.Entries.FirstOrDefault(e=>e.Value("PHASE").Equals(item.Name,StringComparison.OrdinalIgnoreCase)):
                    item.Owner=="core"?customDraft.Entries.FirstOrDefault(e=>e.Value("NAME").TrimStart('$').Equals(token,StringComparison.OrdinalIgnoreCase)):null;
                string name=entry?.Value("NAME_STR")??"";
                return new ConstructionPhaseChoice(token,name.Length>0?name:DefinitionDraft.Label(item.Name));
            }).OrderBy(item=>item.Name,StringComparer.CurrentCultureIgnoreCase).ThenBy(item=>item.Token,StringComparer.OrdinalIgnoreCase).ToArray();
        });
        var dialog=new Window{Title=selectedToken==null?"Add construction phase":"Change construction phase",Name="ConstructionPhasePicker",Width=620,SizeToContent=SizeToContent.Height,CanResize=false,WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=Brush.Parse("#F5EFE1")};
        int selected=Array.FindIndex(phases,item=>item.Token.Equals(selectedToken?.TrimStart('$'),StringComparison.OrdinalIgnoreCase));
        var choices=new ComboBox{Name="ConstructionPhaseChoice",ItemsSource=phases,SelectedIndex=selected>=0?selected:phases.Length>0?0:-1,HorizontalAlignment=HorizontalAlignment.Stretch};
        string? result=null;
        var cancel=ConstructionCostPresentation.Button("Cancel","CancelConstructionPhase","neutral");cancel.IsCancel=true;cancel.Click+=(_,_)=>dialog.Close();
        var confirm=ConstructionCostPresentation.Button(selectedToken==null?"Add phase":"Change phase","ConfirmConstructionPhase",selectedToken==null?"create":"primary");confirm.IsEnabled=phases.Length>0;
        confirm.Click+=(_,_)=>{if(choices.SelectedIndex<0)return;result=phases[choices.SelectedIndex].Token;dialog.Close();};
        dialog.Content=new StackPanel{Margin=new(20),Spacing=12,Children={new TextBlock{Text="Construction phase",FontWeight=FontWeight.SemiBold},choices,new TextBlock{Text=phases.Length==0?"No construction phases are available.":"Written only when you save the definition.",TextWrapping=TextWrapping.Wrap},new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Spacing=8,Children={cancel,confirm}}}};
        await dialog.ShowDialog(owner);return result;
    }
}
