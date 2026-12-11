using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
namespace WorldOverhaul.Injector;

public sealed partial class MainWindow
{
    private readonly List<Bitmap> infrastructureIcons=[];
    private Action? releaseCatalogueCards;
    private void DisposeInfrastructureIcons()
    {
        releaseCatalogueCards?.Invoke();
        releaseCatalogueCards = null;
        foreach (var icon in infrastructureIcons) icon.Dispose();
        infrastructureIcons.Clear();
    }
    private void UpdateInfrastructureCount(string family,IReadOnlyCollection<InfrastructureDefinition> definitions)
    {
        if(!navButtons.TryGetValue("infra_"+family,out var button))return;
        int enabled=definitions.Count(d=>!d.Disabled&&d.Error==null);
        string label=menu.Single(m=>m.Id=="infra_"+family).Label;
        button.Content=$"{label} ({enabled}/{definitions.Count})";
        ToolTip.SetTip(button,$"{enabled} enabled / {definitions.Count} total definitions");
    }
    private void RefreshInfrastructureCounts()
    {
        foreach(var family in InfrastructureDefinitions.Families) {
            if(!navButtons.TryGetValue("infra_"+family.Id,out var button))continue;
            try {UpdateInfrastructureCount(family.Id,DefinitionCatalogueEntry.ReadScope(Path.Combine(ConfigRoot,"infrastructure"),[family.Id])
                .Select(item=>item.Definition).ToArray());}
            catch(Exception ex) when(ex is IOException or UnauthorizedAccessException) {
                button.Content=menu.Single(m=>m.Id=="infra_"+family.Id).Label;
                ToolTip.SetTip(button,"Definition counts unavailable");log.WriteException("Could not count "+family.Label+" definitions",ex);
            }
        }
    }
    private void EnsureInfrastructureMenu()
    {
        if(!menu.Any(m=>m.Id=="infrastructure")) {
            int index=menu.FindIndex(m=>m.Id=="workshop");
            menu.Insert(index<0?menu.Count:index,new("infrastructure","root","Infrastructure"));
        }
        foreach(var route in new[]{new MenuEntry("infra_definitions","infrastructure","Edit definitions"),new MenuEntry("infra_traffic","infrastructure","Traffic settings"),new MenuEntry("infra_rail_classes","infrastructure","Rail classes"),new MenuEntry("infra_tools","infrastructure","Tool settings")}) if(!menu.Any(m=>m.Id==route.Id))menu.Add(route);
        foreach(var group in InfrastructureDefinitions.EditorGroups)
            if(!menu.Any(m=>m.Id=="infra_edit_"+group.Id))menu.Add(new("infra_edit_"+group.Id,"infrastructure",group.Label));
        var existingFamilies=menu.Where(m=>InfrastructureDefinitions.Families.Any(f=>m.Id=="infra_"+f.Id)).ToDictionary(m=>m.Id);
        menu.RemoveAll(m=>existingFamilies.ContainsKey(m.Id));
        foreach(var family in InfrastructureDefinitions.Families)
            menu.Add(existingFamilies.TryGetValue("infra_"+family.Id,out var existing)?existing:new("infra_"+family.Id,"infrastructure",family.Label));
        RefreshInfrastructureAssetEditors();
    }
    private void InfrastructurePage(string family)
    {
        string route = "infra_" + family;
        InfrastructureCataloguePage(route, menu.Single(entry => entry.Id == route).Label,
            [family], () => Navigate("infrastructure"));
    }
}
