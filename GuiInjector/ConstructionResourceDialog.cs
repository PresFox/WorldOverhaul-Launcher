using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace WorldOverhaul.Injector;

internal static partial class ConstructionPickers
{
    internal static async Task<(string Id,decimal Amount)?> Resource(Window owner,string gameRoot,IEnumerable<string> usedResources)
    {
        var used=usedResources.Select(ConstructionStartPrices.NormalizeResource).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var resources=(await Task.Run(()=>ConstructionResources.LoadAllowed(gameRoot))).Where(resource=>!used.Any(id=>ConstructionStartPrices.NormalizeResource(id).Equals(ConstructionStartPrices.NormalizeResource(resource.Id),StringComparison.OrdinalIgnoreCase))).ToArray();
        var ids=resources.Select(resource=>resource.Id).ToArray();
        var dialog=new Window{Title="Add construction resource",Name="ConstructionResourcePicker",Width=470,SizeToContent=SizeToContent.Height,CanResize=false,WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=Brush.Parse("#F5EFE1")};
        var images=new List<Bitmap>();
        var options=new List<ComboBoxItem>();
        foreach(var resource in resources) {
            var row=new StackPanel{Orientation=Orientation.Horizontal,Spacing=10};
            if(resource.IconPath.Length>0)try {
                using var stream=File.OpenRead(resource.IconPath);var bitmap=Bitmap.DecodeToWidth(stream,28);images.Add(bitmap);
                row.Children.Add(new Image{Source=bitmap,Width=28,Height=28});
            }catch(Exception){/* An unavailable preview does not remove the resource. */}
            row.Children.Add(new TextBlock{Text=resource.Name,VerticalAlignment=VerticalAlignment.Center});
            var option=new ComboBoxItem{Content=row};ToolTip.SetTip(option,resource.Id);Avalonia.Automation.AutomationProperties.SetName(option,resource.Name);options.Add(option);
        }
        var choices=new ComboBox{Name="ConstructionResourceChoice",ItemsSource=options,SelectedIndex=ids.Length>0?0:-1,HorizontalAlignment=HorizontalAlignment.Stretch};
        var amount=new NumericUpDown{Name="ConstructionResourceAmount",Minimum=.000001m,Maximum=1000000,Increment=.1m,Value=1,FormatString="0.######"};
        var cancel=ConstructionCostPresentation.Button("Cancel","CancelConstructionResource","neutral");cancel.IsCancel=true;cancel.Click+=(_,_)=>dialog.Close();
        var add=ConstructionCostPresentation.Button("Add resource","ConfirmConstructionResource","create");add.IsEnabled=ids.Length>0;
        (string Id,decimal Amount)? result=null;
        var error=new TextBlock{TextWrapping=TextWrapping.Wrap,Foreground=Brush.Parse("#9C352A")};
        add.Click+=(_,_)=>{
            if(choices.SelectedIndex<0||amount.Value is not {} value||DataValidationErrors.GetHasErrors(amount))return;
            try {
                string id=ids[choices.SelectedIndex];
                if(!ConstructionResources.LoadAllowed(gameRoot).Any(resource=>resource.Id.Equals(id,StringComparison.OrdinalIgnoreCase)))throw new InvalidDataException("This resource is no longer available in the installed definitions and start prices.");
                result=(id,value);dialog.Close();
            }catch(Exception ex){error.Text=ex.Message;}
        };
        dialog.Content=new StackPanel{Margin=new(20),Spacing=12,Children={new TextBlock{Text="Resource",FontWeight=FontWeight.SemiBold},choices,new TextBlock{Text="Base amount (before the cost modifier)",TextWrapping=TextWrapping.Wrap},amount,new TextBlock{Text="Uses this phase’s existing quantity basis. Written only when you save the definition.",TextWrapping=TextWrapping.Wrap},error,new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Spacing=8,Children={cancel,add}}}};
        try{await dialog.ShowDialog(owner);return result;}
        finally{foreach(var bitmap in images)bitmap.Dispose();}
    }
}
