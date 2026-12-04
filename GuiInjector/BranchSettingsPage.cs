using Avalonia.Controls;

namespace WorldOverhaul.Injector;

public sealed partial class MainWindow
{
    private void BranchSetting()
    {
        page.Children.Add(Text("Release branch"));
        string[] branches=["stable","beta","experimental"];
        var choice=new ComboBox {Name="ReleaseBranch",ItemsSource=new[]{"Stable","Beta","Experimental"},SelectedIndex=Array.IndexOf(branches,injectorConfig.Settings.ReleaseBranch),MinWidth=200,IsEnabled=!busy&&!monitoringGame};
        releaseBranchChoice=choice;page.Children.Add(choice);
        if (!injectorConfig.Settings.IsDev)
            page.Children.Add(Text("Switching prepares the selected branch. Your edited definitions are preserved.",true));
        choice.SelectionChanged+=async (_,_)=> {
            if(choice.SelectedIndex<0)return;
            string branch=branches[choice.SelectedIndex];
            if(branch==injectorConfig.Settings.ReleaseBranch)return;
            if(busy||monitoringGame){choice.SelectedIndex=Array.IndexOf(branches,injectorConfig.Settings.ReleaseBranch);return;}
            await RunOperation(async ()=> {
                GameLaunch.EnsureNotRunning(gameRoot);
                injectorConfig.SelectBranch(branch);InvalidatePreparation();
                ApplyDllModsGate();BuildNavigation();
                await PrepareInstallation();
            });
            choice.SelectedIndex=Array.IndexOf(branches,injectorConfig.Settings.ReleaseBranch);
            if(currentPage=="settings") Navigate("settings");
        };
    }
}
