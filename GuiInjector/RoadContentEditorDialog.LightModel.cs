using System.Globalization;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace WorldOverhaul.Injector;

internal sealed partial class RoadContentEditorDialog
{
    TextBlock lightModelName=null!,lightModelSize=null!,lightModelTriangles=null!;
    NumericUpDown[] lightAxes=[];
    Button? changeLightModel;
    bool showingLightModel;

    Control CreateLightModelPane()
    {
        var table = new CatalogueModelTable { Name = "LightModelsTable" };
        lightModelName = new TextBlock { Name = "LightModelName", FontSize = 14, FontWeight = FontWeight.SemiBold,
            VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
        lightModelSize = new TextBlock { Name = "LightModelSize", VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
        lightModelTriangles = new TextBlock { Name = "LightModelTriangles", VerticalAlignment = VerticalAlignment.Center };
        var model = Mark("Model", lightModelName, () => RoadContentRequirements.Model(draft.Active) ?? RoadContentRequirements.Material(draft.Active));
        var placement = new Grid { ColumnDefinitions = new("Auto,*"), RowDefinitions = new("Auto,Auto"), ColumnSpacing = 8 };
        var label = new TextBlock { Text = "Model origin (m)", FontSize = 12, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        const string help = "World coordinates of the first mesh in the model file. Moving it shifts the whole model and its lamps.";
        ToolTip.SetTip(label, help);
        AutomationProperties.SetHelpText(placement, help);
        placement.Children.Add(label);
        var axes = new Grid { ColumnDefinitions = new("*,*,*"), RowDefinitions = new("Auto,Auto,Auto"), ColumnSpacing = 6 };
        string[] names = ["X","Y","Z"];
        lightAxes = new NumericUpDown[names.Length];
        for (int i = 0; i < names.Length; i++)
        {
            int axis = i;
            var input = lightAxes[i] = new NumericUpDown
            {
                Name = "LightModel"+names[i], Minimum = decimal.MinValue, Maximum = decimal.MaxValue,
                Increment = .1m, FormatString = "0.###", ShowButtonSpinner = true, MinWidth = 0,
                HorizontalAlignment = HorizontalAlignment.Stretch, FontSize = 13, Padding = new(4,2)
            };
            input.ValueChanged += (_,_) => MoveLightModel(axis, input.Value);
            string caption = "Model position " + names[i] + (i == 1 ? " (height) in metres" : " in metres");
            AutomationProperties.SetName(input,caption);
            ToolTip.SetTip(input,caption);
            var field = new Grid { ColumnDefinitions = new("Auto,*"), ColumnSpacing = 4 };
            field.Children.Add(new TextBlock { Text = names[i], FontSize = 12, VerticalAlignment = VerticalAlignment.Center });
            Grid.SetColumn(input,1); field.Children.Add(input);
            Grid.SetColumn(field,i); axes.Children.Add(field);
        }
        Grid.SetColumn(axes,1);
        placement.Children.Add(axes);
        placement.SizeChanged += (_,e) =>
        {
            bool wrap = e.NewSize.Width < 440;
            Grid.SetRow(axes,wrap ? 1 : 0);
            Grid.SetColumn(axes,wrap ? 0 : 1);
            Grid.SetColumnSpan(axes,wrap ? 2 : 1);
            placement.RowSpacing = wrap ? 3 : 0;
            bool stack = e.NewSize.Width < 280;
            for (int i = 0; i < axes.Children.Count; i++)
            {
                var field = axes.Children[i];
                Grid.SetRow(field,stack ? i : 0);
                Grid.SetColumn(field,stack ? 0 : i);
                Grid.SetColumnSpan(field,stack ? 3 : 1);
            }
        };
        changeLightModel = CatalogueAppearanceTable.ActionButton("ChooseContentmodel","Change model",() => _ = ChooseModelAsync());
        changeLightModel.HorizontalAlignment = HorizontalAlignment.Stretch;
        table.SelectionChanged += OnLightModelSelected;
        table.AddModel("model",model,lightModelSize,lightModelTriangles,placement,changeLightModel,"LightModelRow");
        return table;
    }

    void MoveLightModel(int axis, decimal? value)
    {
        if (showingLightModel || draft.UsingMid || value == null) return;
        var target = LightModelPlacement.Position(draft.Active);
        target[axis] = (float)value.Value;
        try
        {
            LightModelPlacement.SetPosition(draft.Active,target);
            ApplyLightPosition();
            RefreshLamps(viewer.SelectedLampIndex);
            RefreshLampAppearance();
        }
        catch (InvalidDataException ex)
        {
            notifications.Error(ex.Message);
            RefreshLightModelPane();
        }
    }

    void RefreshLightModelPane()
    {
        if(changeLightModel==null)return;
        bool file=File.Exists(draft.ModelPath);
        lightModelName.Text=file?Path.GetFileName(draft.ModelPath):"No model selected";
        ToolTip.SetTip(lightModelName,file?draft.ModelPath:null);
        var size=viewer.ModelSize;
        lightModelSize.Text=file&&size.HasValue?CatalogueModelInfo.Dimensions(size.Value):"—";
        lightModelTriangles.Text=file&&size.HasValue?viewer.TriangleCount.ToString("N0",CultureInfo.CurrentCulture):"—";
        changeLightModel.Content=file?"Change model":"Add model";
        AutomationProperties.SetName(changeLightModel,(string)changeLightModel.Content);
        bool hasModel=file&&size.HasValue;
        bool canEdit=hasModel&&LightModelPlacement.CanEdit(draft.Active);
        var position=LightModelPlacement.Position(draft.Active);
        showingLightModel=true;
        try
        {
            for(int i=0;i<lightAxes.Length;i++)
            {
                var input=lightAxes[i];
                input.IsEnabled=canEdit;
                if(!hasModel)input.Value=null;
                else if(Math.Abs(position[i])<(float)decimal.MaxValue)input.Value=(decimal)position[i];
                else
                {
                    input.Value=null;
                    input.Text=position[i].ToString("G9",CultureInfo.CurrentCulture);
                }
            }
        }
        finally{showingLightModel=false;}
    }

    void ApplyLightPosition()
    {
        var shift=LightModelPlacement.MeshShift(draft.Active);
        viewer.SetLightModelPosition(shift,LightModelPlacement.RuntimeHeight(draft.Active));
    }
}
