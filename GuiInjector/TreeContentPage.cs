using Avalonia.Controls;
using Avalonia.Layout;

namespace WorldOverhaul.Injector;

public sealed partial class MainWindow
{
    private void TreeContentOverview()
    {
        ContentLibraryHeader("Trees","Browse tree species and their seasons. Edit a shared tree or create an independent copy.");
        var error=new TextBlock();page.Children.Add(error);
        try{
            var library=new TreeContentLibrary(RuntimeRoot);
            async Task Edit(TreeContentEntry? entry){
                try{
                    TreeContentDraft draft;
                    if(entry==null) {
                        var templates=library.Load();
                        var chooser=new NewContentDialog("tree",templates.Select(item=>new ContentTemplate(item.Reference,item.Name,item.PreviewPath,
                            DefinitionDirectory:item.Folder,TopPreviewPath:item.TopPreviewPath)).ToArray()){Icon=Icon,ShowInTaskbar=false};
                        if(await chooser.ShowDialog<NewContentChoice?>(this) is not {} choice)return;
                        draft=choice.TemplateId is {} id?library.CopyDraft(templates.Single(item=>item.Reference==id)):library.NewDraft();
                    }else {
                        var choice=await CatalogueItemDialogs.ChooseEditAsync(this,"tree");
                        if(choice==CatalogueEditChoice.Cancel)return;
                        draft=choice==CatalogueEditChoice.Copy?library.CopyDraft(entry):library.EditShared(entry);
                    }
                    DisposeSurfacePreviews();page.Children.Clear();
                    TreeContentEditor? editor=null;
                    void Close(){editor?.Dispose();TreeContentOverview();}
                    editor=new TreeContentEditor(library,draft,_=>Close(),Close,
                        ()=>ConfirmCoreAction(this,"Save shared tree","Saving updates this catalogue tree for all definitions using it. Continue?","Save everywhere","saveAction"),owner:this);
                    leaveDefinitionEditor=()=>{leaveDefinitionEditor=null;editor.Dispose();DisposeSurfacePreviews();};
                    definitionDirty=()=>editor.IsDirty;
                    CatalogueEditorLayout.FitLauncherPage(editor,pageScroll);
                    page.Children.Add(editor);
                }catch(Exception ex){page.Children.Add(Text("Cannot open the tree editor: "+ex.Message));}
            }
            var add=EditorActionButton("+ Add tree",()=>_=Edit(null));add.Name="AddTree";add.Classes.Add("saveAction");add.HorizontalAlignment=HorizontalAlignment.Left;page.Children.Add(add);
            var entries=library.Load();page.Children.Add(Text(entries.Count+" trees"));
            var grid=ContentCardGrid("TreeContentCards");
            foreach(var entry in entries){
                // The tree library does not implement deletion; never offer a destructive placeholder.
                grid.Children.Add(ContentCard(entry.Reference,entry.Name,entry.PreviewPath,false,()=>_=Edit(entry),()=>{},source:entry.Location));
            }
            page.Children.Add(grid);
        }catch(Exception ex){error.Text="Cannot open the tree library: "+ex.Message;}
    }
}
