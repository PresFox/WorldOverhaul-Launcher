using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using WorldOverhaul.BuildingEditor.Viewport.NativeViewer;

namespace WorldOverhaul.Injector;

internal static class CatalogueEditorWorkspaceTests
{
    // Called after the disposable tree-editor fixture has been exercised.
    internal static void Run(MainWindow window,TreeContentLibrary trees)
    {
        window.Show();window.Navigate("home");Pump();
        var shell=window.Content;
        var sidebar=window.GetVisualDescendants().OfType<Control>().Single(c=>c.Name=="SidebarLogo");
        var footer=window.GetVisualDescendants().OfType<Control>().Single(c=>c.Name=="PreparationFooter");
        bool resizePolicy=window.CanResize,footerVisible=footer.IsEffectivelyVisible;
        var originalState=window.WindowState;
        void CheckShell()
        {
            Pump();
            Check(ReferenceEquals(shell,window.Content)&&sidebar.IsEffectivelyVisible&&
                window.GetVisualDescendants().Contains(footer),"original launcher shell and chrome restored");
            Check(window.CanResize==resizePolicy&&window.WindowState==originalState,"launcher window policy preserved");
        }
        void CheckEditor(Control editor)
        {
            Pump();
            Check(!window.GetVisualDescendants().Contains(sidebar)&&!window.GetVisualDescendants().Contains(footer),
                "sidebar and footer give their space to the editor");
            Check(Math.Abs(editor.Bounds.Width-window.ClientSize.Width)<1&&Math.Abs(editor.Bounds.Height-window.ClientSize.Height)<1,
                "inline editor fills both dimensions of the actual launcher client");
        }
        window.OpenTreeContentEditor(trees,trees.NewDraft());
        var tree=(TreeContentEditor)window.Content!;CheckEditor(tree);
        window.Width=1000;window.Height=690;CheckEditor(tree);
        Check(window.CanResize==resizePolicy,"an inline editor follows the host sizing policy");
        var oldFailure=NativeViewerViewport.GetCloseEditorOnInitializationFailure(tree)!;
        Click(tree,"CancelTreeContent");CheckShell();
        Check(footer.IsEffectivelyVisible==footerVisible,"cancel restores original footer visibility");

        var folder=Path.Combine(trees.RuntimeRoot,"vfx/infrastructure/content/electricity");
        Directory.CreateDirectory(folder);File.WriteAllText(Path.Combine(folder,"electricity.json"),"{\"electricity\":[]}");
        var electricity=new ElectricityContentLibrary(trees.RuntimeRoot);
        window.OpenElectricityContentEditor(electricity,electricity.NewDraft("overhead"));
        var pylon=(ElectricityContentEditor)window.Content!;CheckEditor(pylon);
        oldFailure();Check(ReferenceEquals(window.Content,pylon),"obsolete tree callback cannot close a later workspace");
        NativeViewerViewport.GetCloseEditorOnInitializationFailure(pylon)!();CheckShell();
        Check(footer.IsEffectivelyVisible==footerVisible,"viewer failure restores the original route");

        window.OpenElectricityContentEditor(electricity,electricity.NewDraft("underground"));
        var cable=(ElectricityContentEditor)window.Content!;CheckEditor(cable);CatalogueTabTests.Details(cable);
        cable.GetVisualDescendants().OfType<TextBox>().Single(c=>c.Name=="ElectricityContentName").Text="Unsaved cable";
        window.Navigate("infra_asset_core_trees");Pump();
        var prompt=window.OwnedWindows.Single(w=>w.Title=="Unsaved changes");
        prompt.GetVisualDescendants().OfType<Button>().Single(b=>Equals(b.Content,"Discard changes"))
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        CheckShell();
        Check(window.GetVisualDescendants().OfType<Control>().Any(c=>c.Name=="TreeContentCards"),
            "confirmed navigation restores the shell and opens the destination");
        var copy=trees.NewDraft(trees.Load().First(t=>t.IsNative));copy.Name="Workspace saved tree";
        window.OpenTreeContentEditor(trees,copy);
        tree=(TreeContentEditor)window.Content!;CheckEditor(tree);
        Click(tree,"CatalogueNext");CatalogueTabTests.CheckHeader(tree,1,"SaveTreeContent","CancelTreeContent");Click(tree,"SaveTreeContent");
        CheckShell();
        Check(window.GetVisualDescendants().OfType<Control>().Any(c=>c.Name=="TreeContentCards")&&
            trees.Load().Any(t=>t.Name=="Workspace saved tree"),"save returns to the refreshed tree catalogue");
        window.Navigate("home");Pump();
        var original=trees.Load().First(t=>!t.IsNative);
        var catalogue=Path.Combine(trees.RuntimeRoot,"vfx/core/trees/trees.json");
        byte[] beforeClose=File.ReadAllBytes(catalogue);
        window.OpenTreeContentEditor(trees,trees.Edit(original));Pump();
        CatalogueTitleBarTests.PressClose(window);
        CheckShell();
        Check(window.IsVisible,"the clean tree editor's title-bar close must return to the launcher");
        window.OpenTreeContentEditor(trees,trees.Edit(original));Pump();
        CatalogueTitleBarTests.DirtyTreeAndClose(window);
        CatalogueTitleBarTests.WaitFor(()=>ReferenceEquals(window.Content,shell),"the launcher shell after discarding a tree");
        CheckShell();
        Check(window.IsVisible,"discarding a dirty inline tree must keep the launcher open");
        CatalogueTitleBarTests.DirectTree(Directory.GetParent(trees.RuntimeRoot)!.FullName,original.Reference);
        Check(File.ReadAllBytes(catalogue).SequenceEqual(beforeClose),"title-bar close wrote the unsaved tree");
        Console.WriteLine("PASS inline catalogue workspaces: tree and electricity fill the launcher, follow its size, and restore its shell after save, cancel, navigation and viewer failure.");
    }

    static void Check(bool success,string message){if(!success)throw new IOException("Catalogue workspace test: "+message);}
    static void Pump()=>Dispatcher.UIThread.RunJobs();
    static void Click(Control editor,string name)
    {
        editor.GetVisualDescendants().OfType<Button>().Single(b=>b.Name==name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Pump();
    }
}
