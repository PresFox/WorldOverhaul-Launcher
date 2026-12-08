using Avalonia.Controls;
using WorldOverhaul.BuildingEditor.Viewport.NativeViewer;

namespace WorldOverhaul.Injector;

public sealed partial class MainWindow
{
    // Like the first-run mode chooser, an inline editor temporarily occupies the
    // window's Content. Keep the actual launcher shell so its route and filters survive.
    private Task ShowCatalogueWorkspace<T>(Func<Action,Action,T> create, Func<T,bool> isDirty, Action refreshCatalogue)
        where T : Control, IDisposable
    {
        var shell=Content;
        var previousLeave=leaveDefinitionEditor;
        var previousDirty=definitionDirty;
        bool finished=false;
        var closed=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        T? editor=null;
        Action? restoreTitle=null;

        void Leave()
        {
            if(finished)return;
            finished=true;
            try{
                leaveDefinitionEditor=previousLeave;
                definitionDirty=previousDirty;
                if(ReferenceEquals(Content,editor))Content=shell;
                restoreTitle?.Invoke();
            }finally{editor?.Dispose();closed.TrySetResult();}
        }
        void Saved()
        {
            if(finished)return;
            Leave();
            if(!editorOnly)refreshCatalogue();
        }

        editor=create(Saved,Leave);
        try{
            if(editor is ContentControl { Content: CatalogueEditorLayout layout })
                restoreTitle=CatalogueEditorWindow.ShowEditorTitle(this,layout.EditorTitle);
            NativeViewerViewport.SetCloseEditorOnInitializationFailure(editor,Leave);
            definitionDirty=()=>isDirty(editor);
            leaveDefinitionEditor=()=>{Leave();previousLeave?.Invoke();};
            Content=editor;
        }catch{Leave();throw;}
        return closed.Task;
    }
}
