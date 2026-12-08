using Avalonia.Controls;
using WorldOverhaul.BuildingEditor.Viewport.NativeViewer;

namespace WorldOverhaul.Injector;

public sealed partial class MainWindow
{
    private Action? closeCatalogueWorkspace;

    private bool CloseActiveCatalogueWorkspace(WindowClosingEventArgs e)
    {
        if(closeCatalogueWorkspace==null || e.CloseReason is not (WindowCloseReason.WindowClosing or WindowCloseReason.Undefined))return false;
        // A user closing an inline editor should return to its catalogue, just
        // like closing a modal editor. A direct session exits when its task ends.
        e.Cancel=true;
        closeCatalogueWorkspace();
        return true;
    }

    // Like the first-run mode chooser, an inline editor temporarily occupies the
    // window's Content. Keep the actual launcher shell so its route and filters survive.
    private Task ShowCatalogueWorkspace<T>(Func<Action,Action,T> create, Func<T,bool> isDirty, Func<T,bool> isSaving, Action refreshCatalogue)
        where T : Control, IDisposable
    {
        var shell=Content;
        var previousLeave=leaveDefinitionEditor;
        var previousDirty=definitionDirty;
        var previousClose=closeCatalogueWorkspace;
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
                closeCatalogueWorkspace=previousClose;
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

        void RequestClose()
        {
            if(finished||editor==null||isSaving(editor))return;
            if(isDirty(editor))_=ConfirmDefinitionLeave(Leave);
            else Leave();
        }

        editor=create(Saved,RequestClose);
        try{
            if(editor is ContentControl { Content: CatalogueEditorLayout layout })
                restoreTitle=CatalogueEditorWindow.ShowEditorTitle(this,layout.EditorTitle);
            NativeViewerViewport.SetCloseEditorOnInitializationFailure(editor,Leave);
            definitionDirty=()=>isDirty(editor);
            closeCatalogueWorkspace=RequestClose;
            leaveDefinitionEditor=()=>{Leave();previousLeave?.Invoke();};
            Content=editor;
        }catch{Leave();throw;}
        return closed.Task;
    }
}
