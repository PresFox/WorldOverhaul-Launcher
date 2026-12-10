using System.Globalization;
using System.Numerics;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using static WorldOverhaul.Injector.CatalogueEditorFields;

namespace WorldOverhaul.Injector;

internal sealed partial class RoadContentEditorDialog
{
    TextBlock lightModelName=null!,lightModelSize=null!,lightModelTriangles=null!;
    NumericUpDown[] lightAxes=[];
    Button? changeLightModel;
    bool showingLightModel;

    Control CreateLightModelPane()
    {
        var body=new StackPanel{Spacing=12};
        body.Children.Add(TitleText("Model"));
        lightModelName=new TextBlock{Name="LightModelName",FontSize=16,FontWeight=FontWeight.SemiBold,TextWrapping=TextWrapping.Wrap};
        body.Children.Add(Mark("Model",lightModelName,()=>RoadContentRequirements.Model(draft.Active)??RoadContentRequirements.Material(draft.Active)));
        lightModelSize=new TextBlock{Name="LightModelSize",TextWrapping=TextWrapping.Wrap};
        lightModelTriangles=new TextBlock{Name="LightModelTriangles"};
        body.Children.Add(Field("Dimensions (width × height × length)",lightModelSize));
        body.Children.Add(Field("Triangles",lightModelTriangles));
        body.Children.Add(TitleText("Default position"));
        body.Children.Add(Label("Offset in metres from the road placement point. Moving the model also moves its lamps."));
        var axes=new Grid{ColumnDefinitions=new("*,*,*"),ColumnSpacing=8};
        lightAxes=new[]{"X","Y","Z"}.Select(axis=>Number("LightModel"+axis,0,-1000,1000)).ToArray();
        foreach(var (input,index) in lightAxes.Select((control,i)=>(control,i)))
        {
            string axis=new[]{"X","Y (height)","Z"}[index];
            input.ShowButtonSpinner=true;
            input.ValueChanged+=(_,_)=>{
                if(showingLightModel||input.Value is not decimal value||draft.UsingMid)return;
                var target=LightModelPlacement.Position(draft.Active);
                target[index]=(float)value;
                try
                {
                    LightModelPlacement.SetPosition(draft.Active,target);
                    ApplyLightPosition();
                    RefreshLamps(viewer.SelectedLampIndex);
                    RefreshLampAppearance();
                }
                catch(InvalidDataException ex){notifications.Error(ex.Message);RefreshLightModelPane();}
            };
            var field=Field(axis,input);
            Grid.SetColumn(field,index);axes.Children.Add(field);
        }
        body.Children.Add(axes);
        changeLightModel=CatalogueAppearanceTable.ActionButton("ChooseContentmodel","Change model",()=>_ = ChooseModelAsync());
        changeLightModel.MinHeight=44;
        changeLightModel.HorizontalAlignment=HorizontalAlignment.Stretch;
        body.Children.Add(changeLightModel);
        return new Border{Classes={"panel"},Padding=new Thickness(12),Child=body};
    }

    void RefreshLightModelPane()
    {
        if(changeLightModel==null)return;
        bool file=File.Exists(draft.ModelPath);
        lightModelName.Text=file?Path.GetFileName(draft.ModelPath):"No model selected";
        ToolTip.SetTip(lightModelName,file?draft.ModelPath:null);
        var size=viewer.ModelSize;
        bool loaded=file&&size.HasValue;
        lightModelSize.Text=loaded?string.Format(CultureInfo.CurrentCulture,"{0:0.###} × {1:0.###} × {2:0.###} m",
            size!.Value.X,size.Value.Y,size.Value.Z):"—";
        lightModelTriangles.Text=loaded?viewer.TriangleCount.ToString(CultureInfo.CurrentCulture):"—";
        changeLightModel.Content=file?"Change model":"Add model";
        AutomationProperties.SetName(changeLightModel,(string)changeLightModel.Content);
        var position=LightModelPlacement.Position(draft.Active);
        showingLightModel=true;
        try{for(int i=0;i<lightAxes.Length;i++)lightAxes[i].Value=(decimal)position[i];}
        finally{showingLightModel=false;}
    }

    void ApplyLightPosition()
    {
        var shift=LightModelPlacement.MeshShift(draft.Active);
        viewer.SetLightModelPosition(shift,LightModelPlacement.Position(draft.Active).Y);
    }
}
