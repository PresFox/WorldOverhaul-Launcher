using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
namespace WorldOverhaul.Injector;
public sealed partial class MainWindow
{
    private void ElectricityContentOverview()
    {
        EditorFooter(false);
        ContentLibraryHeader("Pylons & wires","Browse overhead pylons and underground cable sets. Edit their models and wire attachment points.");
        try {
            var library=new ElectricityContentLibrary(RuntimeRoot);
            var entries=library.Load();
            var create=EditorActionButton("+ Create new",()=>_ = CreateElectricityContent(library));create.Name="CreateElectricityContent";create.Classes.Add("saveAction");
            page.Children.Add(create);
            var filters=new WrapPanel { Orientation=Orientation.Horizontal };
            var grid=ContentCardGrid("ElectricityContentCards");
            var buttons=new List<Button>();
            foreach(var (id,label) in new[]{("all","All"),("overhead","Overhead"),("underground","Underground")}) {
                var button=EditorActionButton(label,()=>{});button.Name="ElectricityFilter_"+id;button.Classes.Add("secondaryAction");button.Margin=new(0,0,8,0);buttons.Add(button);filters.Children.Add(button);button.Classes.Set("selected",id=="all");
                button.Click+=(_,_)=>{foreach(var b in buttons)b.Classes.Set("selected",b==button);foreach(var card in grid.Children)card.IsVisible=id=="all"||Equals(card.Tag,id);};
            }
            page.Children.Add(filters);page.Children.Add(Text($"{entries.Count} models · {entries.Count(e=>e.Category=="overhead")} overhead · {entries.Count(e=>e.Category=="underground")} underground"));
            foreach(var entry in entries.OrderBy(e=>e.Category).ThenBy(e=>e.Name,StringComparer.CurrentCultureIgnoreCase)) {
                string badge=entry.Category=="overhead"?$"{entry.Data["wire_attachments"]?.AsArray().Count??0} wire attachments":"Cable + portal";
                var card=ContentCard(entry.Id,entry.Name,entry.PreviewPath,false,()=>EditElectricityContent(library,entry),()=>{},imageLabel:badge,source:entry.Source);
                card.Tag=entry.Category;grid.Children.Add(card);
            }
            page.Children.Add(grid);
        }catch(Exception e){page.Children.Add(Text("Cannot open electricity catalogue: "+e.Message));}
    }
    private async Task CreateElectricityContent(ElectricityContentLibrary library)
    {
        try {
            var entries=library.Load();
            var chooser=new NewContentDialog("electricity model",entries.Select(entry=>new ContentTemplate(entry.Id,entry.Name,entry.PreviewPath,
                Type:entry.Category,DefinitionDirectory:entry.Folder,TopPreviewPath:CatalogueItemDialogs.TopPreviewPath(entry.Folder,entry.Data))).ToArray(),
                blankTypes:[("overhead","Overhead"),("underground","Underground")]){Icon=Icon,ShowInTaskbar=false};
            if(await chooser.ShowDialog<NewContentChoice?>(this) is not {} choice)return;
            var draft=choice.TemplateId is {} id?library.CopyDraft(entries.Single(entry=>entry.Id==id)):library.NewDraft(choice.PropType);
            OpenElectricityContentEditor(library,draft);
        } catch(Exception e){page.Children.Add(Text("Cannot create electricity model: "+e.Message));}
    }
    private void EditElectricityContent(ElectricityContentLibrary library,ElectricityContentEntry entry,bool copy=false)
    {
        try {OpenElectricityContentEditor(library,copy||entry.IsNative?library.CopyDraft(entry):library.Edit(entry));}
        catch(Exception e){page.Children.Add(Text("Cannot edit electricity model: "+e.Message));}
    }
    private void OpenElectricityContentEditor(ElectricityContentLibrary library,ElectricityContentDraft draft)
    {
        try {
            DisposeSurfacePreviews();page.Children.Clear();EditorFooter(true);
            ElectricityContentEditor? editor=null;
            void Complete(){editor?.Dispose();leaveDefinitionEditor=null;definitionDirty=null;ElectricityContentOverview();}
            void Cancel(){if(editor?.IsDirty==true)_=ConfirmDefinitionLeave(Complete);else Complete();}
            editor=new ElectricityContentEditor(library,draft,RuntimeRoot,Complete,Cancel,
                ()=>ConfirmCoreAction(this,"Save electricity model","Saving this catalogue model affects definitions that reference it. Continue?","Save","saveAction"));
            WorldOverhaul.BuildingEditor.Viewport.NativeViewer.NativeViewerViewport.SetCloseEditorOnInitializationFailure(editor,Complete);
            definitionDirty=()=>editor.IsDirty;
            leaveDefinitionEditor=()=>{editor.Dispose();EditorFooter(false);definitionDirty=null;leaveDefinitionEditor=null;};
            CatalogueEditorLayout.FitLauncherPage(editor,pageScroll);
            page.Children.Add(editor);
        }catch(Exception e){page.Children.Add(Text("Cannot edit electricity model: "+e.Message));}
    }
}
