using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using System.Text.Json.Nodes;

namespace WorldOverhaul.Injector;

internal enum CatalogueEditChoice { Cancel, Edit, Copy }

internal static class CatalogueItemDialogs
{
    internal static async Task<CatalogueEditChoice> ChooseEditAsync(Window owner,string noun,string consumers="roads")
    {
        var dialog=new Window{Name="CatalogueEditChoice",Title="Edit "+noun,Width=560,SizeToContent=SizeToContent.Height,
            CanResize=false,ShowInTaskbar=false,WindowStartupLocation=WindowStartupLocation.CenterOwner,
            Background=Brush.Parse("#F5EFE1"),Icon=owner.Icon};
        var body=new StackPanel{Margin=new(20),Spacing=18};
        body.Children.Add(new TextBlock{Text=$"Editing this {noun} will change all {consumers} currently using it. Do you want to make a copy instead?",
            FontSize=15,Foreground=Brush.Parse("#252B26"),TextWrapping=TextWrapping.Wrap});
        var actions=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Spacing=8};
        Button Action(string text,string name,string style,CatalogueEditChoice choice) {
            var button=new Button{Name=name,Content=text,MinHeight=32,Padding=new(12,6),Classes={"editorAction"}};
            if(style.Length>0)button.Classes.Add(style);
            button.Click+=(_,_)=>dialog.Close(choice);actions.Children.Add(button);return button;
        }
        Action("Edit "+noun,"EditSharedItem","",CatalogueEditChoice.Edit);
        Action("Create copy","CopyCatalogueItem","saveAction",CatalogueEditChoice.Copy).IsDefault=true;
        Action("Cancel","CancelCatalogueEdit","secondaryAction",CatalogueEditChoice.Cancel).IsCancel=true;
        body.Children.Add(actions);dialog.Content=body;
        return await dialog.ShowDialog<CatalogueEditChoice>(owner);
    }

    internal static async Task<RoadContentDraft?> CreateDraftAsync(Window owner,RoadContentLibrary library,RoadContentKind kind,string noun,string propType="barrier")
    {
        var entries=library.Load(kind);
        var dialog=new NewContentDialog(noun,entries.Select(entry=>new ContentTemplate(entry.Id,entry.Name,entry.PreviewPath,
            DefinitionDirectory:entry.Folder,TopPreviewPath:TopPreviewPath(entry.Folder,entry.Data))).ToArray()) {Icon=owner.Icon,ShowInTaskbar=false};
        var choice=await dialog.ShowDialog<NewContentChoice?>(owner);
        return choice==null?null:choice.TemplateId==null?library.NewDraft(kind,propType):library.CopyDraft(entries.Single(entry=>entry.Id==choice.TemplateId));
    }

    internal static string TopPreviewPath(string folder,JsonObject data)
    {
        var eras=data["era"] as JsonObject;
        foreach(var owner in new[]{eras?["mid"] as JsonObject,eras?["default"] as JsonObject,data}) {
            if(owner?["preview_top"] is not JsonValue value||!value.TryGetValue<string>(out var relative)||string.IsNullOrWhiteSpace(relative))continue;
            try {string path=Configuration.Within(folder,relative);if(File.Exists(path))return path;}
            catch(Exception ex) when(ex is IOException or InvalidDataException or ArgumentException or UnauthorizedAccessException or NotSupportedException) { }
        }
        return "";
    }

    internal static async Task<RoadContentDraft?> EditDraftAsync(Window owner,RoadContentLibrary library,RoadContentEntry entry,string noun)
    {
        var choice=await ChooseEditAsync(owner,noun);
        return choice switch {CatalogueEditChoice.Edit=>library.Edit(entry),CatalogueEditChoice.Copy=>library.CopyDraft(entry),_=>null};
    }
}
