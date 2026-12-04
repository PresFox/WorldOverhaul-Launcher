using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using System.Text;

namespace WorldOverhaul.Injector;

public sealed partial class MainWindow
{
    private sealed record ToolLockerFile(string Path,string Original,bool Bom,CoreToolLockerState State);

    private ToolLockerFile? ReadPermanentToolLocker()
    {
        string path=Configuration.Within(ConfigRoot,"core/toollocker.state");
        if(!File.Exists(path))return null;
        if(new FileInfo(path).Length>1024*1024)throw new IOException("The permanent tool list is too large to edit.");
        byte[] bytes=File.ReadAllBytes(path);
        if(bytes.Length>1024*1024)throw new IOException("The permanent tool list is too large to edit.");
        bool bom=bytes.AsSpan().StartsWith(new byte[]{239,187,191});
        string text=new UTF8Encoding(false,true).GetString(bytes,bom?3:0,bytes.Length-(bom?3:0));
        if(text.Split('\n').All(line=>{
            string value=line.Trim();
            return value.Length==0||value.StartsWith('#')||value.StartsWith(';')||value.StartsWith("//",StringComparison.Ordinal);
        }))return null;
        return new(path,text,bom,new CoreToolLockerState(text));
    }

    private void AddCoreToolLockerControls(StackPanel group,string? initial,Action<string?> change)
    {
        group.Children.Add(CoreSettingsDescription(
            "ToolLocker lets you temporarily or permanently hide buildings and tools from the game's interface. Use the cabinet to hide them in the current save, or the safe to hide them across all your games. Edit the permanent list below to bring hidden items back."));
        var row=new Grid {ColumnDefinitions=new("*,Auto"),ColumnSpacing=16};
        var caption=new StackPanel {Spacing=6,VerticalAlignment=VerticalAlignment.Center};
        caption.Children.Add(new TextBlock {Text="Enable ToolLocker",FontSize=17,FontWeight=FontWeight.SemiBold,
            Foreground=Brush.Parse("#252B26"),TextWrapping=TextWrapping.Wrap});
        caption.Children.Add(new TextBlock {Text="Hide buildings and tools you do not need, either for the current save or across all your games.",
            FontSize=14,LineHeight=20,TextWrapping=TextWrapping.Wrap,Classes={"muted"}});
        row.Children.Add(caption);
        bool? initialEnabled=initial==null?true:CoreBoolean(initial)?initial.Trim('"').ToLowerInvariant() is "1" or "true":null;
        var enabled=new CheckBox {Name="CurrentSetting_toolLockerEnabled",IsChecked=initialEnabled,
            VerticalAlignment=VerticalAlignment.Center};
        Avalonia.Automation.AutomationProperties.SetName(enabled,"Enable ToolLocker");
        enabled.IsCheckedChanged+=(_,_)=>change(enabled.IsChecked==true?"1":"0");
        Grid.SetColumn(enabled,1);row.Children.Add(enabled);
        group.Children.Add(ComponentSettingsRow(row));
        if(initial!=null&&!CoreBoolean(initial))group.Children.Add(Text("The saved enable setting is not supported. It remains unchanged until edited.",true));

        var availability=Text("",true);
        var edit=new Button {Name="EditPermanentToolLocker",Content="Edit toollocker",Classes={"editorAction","constructionAction"},HorizontalAlignment=HorizontalAlignment.Right};
        void Refresh()
        {
            try {
                int count=ReadPermanentToolLocker()?.State.Names.Count??0;
                edit.IsEnabled=count>0;
                availability.Text=count==0?"No tools are permanently locked.":count==1?"1 tool is permanently locked.":$"{count} tools are permanently locked.";
                ToolTip.SetTip(edit,count==0?"The permanent ToolLocker list is empty.":"Choose permanently hidden tools to restore to the build menu.");
            } catch(Exception ex) when(ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException){
                edit.IsEnabled=false;availability.Text="The permanent tool list could not be read: "+ex.Message;
                log.WriteException("Permanent tool locker unavailable",ex);
            }
        }
        edit.Click+=async (_,_)=>{
            try {await EditPermanentToolLocker();Refresh();}
            catch(Exception ex){
                edit.IsEnabled=false;availability.Text="The permanent tool list could not be opened: "+ex.Message;
                log.WriteException("Permanent tool locker could not be opened",ex);
            }
        };
        var actions=new Grid {ColumnDefinitions=new("*,Auto"),ColumnSpacing=16};
        availability.VerticalAlignment=VerticalAlignment.Center;actions.Children.Add(availability);
        Grid.SetColumn(edit,1);actions.Children.Add(edit);group.Children.Add(ComponentSettingsRow(actions));Refresh();
    }

    private async Task EditPermanentToolLocker()
    {
        var snapshot=ReadPermanentToolLocker();
        if(snapshot==null||snapshot.State.Names.Count==0)return;
        var dialog=new Window {Title="Edit toollocker",Name="PermanentToolLockerEditor",Width=640,Height=560,
            MinWidth=480,MinHeight=360,CanResize=true,ShowInTaskbar=false,WindowStartupLocation=WindowStartupLocation.CenterOwner,
            Background=Brush.Parse("#F5EFE1"),Icon=Icon};
        var layout=new Grid {RowDefinitions=new("Auto,*,Auto,Auto"),RowSpacing=16,Margin=new(20)};
        layout.Children.Add(Text("Select the tools you want to restore to the build menu. Restoring removes their permanent locks; tools locked only in an individual save are managed in the game."));
        var list=new StackPanel {Spacing=8};
        var scroll=new ScrollViewer {Content=list,HorizontalScrollBarVisibility=Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled};
        Grid.SetRow(scroll,1);layout.Children.Add(scroll);
        var error=new TextBlock {IsVisible=false,Foreground=Brushes.DarkRed,TextWrapping=TextWrapping.Wrap};
        Grid.SetRow(error,2);layout.Children.Add(error);
        var selected=new HashSet<string>(StringComparer.Ordinal);
        var actions=new StackPanel {Orientation=Orientation.Horizontal,Spacing=12,HorizontalAlignment=HorizontalAlignment.Right};
        var cancel=EditorActionButton("Cancel",()=>dialog.Close());
        actions.Children.Add(cancel);
        var restore=EditorActionButton("Restore selected",()=>{
            try {
                if(busy)throw new IOException("Wait for installation preparation to finish.");
                using var lease=RequiredPreparation.Acquire(RuntimeRoot);
                if(Configuration.Within(ConfigRoot,"core/toollocker.state")!=snapshot.Path)throw new IOException("The permanent tool list moved. Reopen this editor.");
                string updated=snapshot.State.Remove(selected);
                if(updated!=snapshot.Original)Configuration.SaveAtomic(snapshot.Path,(snapshot.Bom?"\uFEFF":"")+updated,snapshot.Original);
                dialog.Close();
                SetStatus("Selected tools restored from the permanent ToolLocker list.");
            } catch(Exception ex){
                error.Text=ex.Message;error.IsVisible=true;log.WriteException("Permanent tool locker not saved",ex);
            }
        });
        restore.Classes.Add("saveAction");restore.IsEnabled=false;actions.Children.Add(restore);
        foreach(string name in snapshot.State.Names){
            var choice=new CheckBox {Content=new TextBlock {Text=name,TextWrapping=TextWrapping.Wrap},HorizontalAlignment=HorizontalAlignment.Stretch};
            Avalonia.Automation.AutomationProperties.SetName(choice,name);
            choice.IsCheckedChanged+=(_,_)=>{
                if(choice.IsChecked==true)selected.Add(name);else selected.Remove(name);
                restore.IsEnabled=selected.Count>0;
            };
            list.Children.Add(ComponentSettingsRow(choice));
        }
        Grid.SetRow(actions,3);layout.Children.Add(actions);
        var panel=new Border {Child=layout};
        UiAudience.SetMinimumMode(panel,LauncherMode.Player);
        dialog.Content=panel;
        await dialog.ShowDialog(this);
    }
}
