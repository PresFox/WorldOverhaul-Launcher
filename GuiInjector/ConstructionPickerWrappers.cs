using Avalonia.Controls;

namespace WorldOverhaul.Injector;

public sealed partial class MainWindow
{
    private Task<string?> ChooseConstructionPhase(string? selectedToken,string gameRoot,Window? owner=null)
        =>ConstructionPickers.Phase(owner??this,gameRoot,selectedToken);
    private Task<(string Id,decimal Amount)?> ChooseConstructionResource(string text,int phase,string gameRoot,Window? owner=null)
        =>ConstructionPickers.Resource(owner??this,gameRoot,ConstructionResourceEdits.Used(text,phase));
}
