using System.Text.Json.Nodes;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace WorldOverhaul.Injector;

public sealed partial class MainWindow
{
    private void AssemblyContentOverview(string family)
    {
        string title=AssemblyCatalogue.Families[family];
        ContentLibraryHeader(title,"Choose a catalogue item to edit its appearance and details.");
        page.Children.Insert(0,AssetEditorsBackButton("infrastructure"));
        var error=new TextBlock { Foreground=Brush.Parse("#9C352A"),TextWrapping=TextWrapping.Wrap };
        page.Children.Add(error);
        try
        {
            var library=new AssemblyCatalogue(RuntimeRoot,family);
            var entries=library.Entries.OrderBy(e=>e["name"]?.GetValue<string>(),StringComparer.CurrentCultureIgnoreCase).ToArray();
            async Task Open(AssemblyDraft draft)
            {
                using(draft)
                {
                    var editor=new AssemblyEditorDialog(draft) { Icon=Icon };
                    if(await editor.ShowDialog<bool>(this)) AssemblyContentOverview(family);
                }
            }
            async Task Edit(JsonObject entry)
            {
                try
                {
                    if(family=="road_bridges")
                    {
                        await Open(library.Edit(entry));
                        return;
                    }
                    var choice=await CatalogueItemDialogs.ChooseEditAsync(this,"catalogue item","definitions");
                    if(choice==CatalogueEditChoice.Cancel) return;
                    await Open(choice==CatalogueEditChoice.Copy?library.Copy(entry):library.Edit(entry));
                }
                catch(Exception ex){ error.Text=ex.Message; }
            }
            async Task Create()
            {
                try
                {
                    string Type(JsonObject item)=>string.Join(" · ",new[]{"category","type","medium"}
                        .Select(field=>item[field]?.GetValue<string>()).Where(value=>!string.IsNullOrEmpty(value)).Distinct(StringComparer.OrdinalIgnoreCase));
                    var types=entries.GroupBy(Type).ToArray();
                    var templates=entries.Select(e=>new ContentTemplate(library.Id(e),e["name"]!.GetValue<string>(),library.Preview(e),
                        DefinitionDirectory:library.Folder(e),TopPreviewPath:CatalogueItemDialogs.TopPreviewPath(library.Folder(e),e))).ToArray();
                    var chooser=new NewContentDialog("catalogue item",templates,blankTypes:types.Length<2?null:
                        types.Select(t=>(t.Key,DefinitionDraft.Label(t.Key))).ToArray()) { Icon=Icon };
                    if(await chooser.ShowDialog<NewContentChoice?>(this) is not {} choice) return;
                    if(choice.TemplateId is {} id)await Open(library.Copy(entries.Single(e=>library.Id(e)==id)));
                    else
                    {
                        var blueprint=types.Length switch {
                            0=>library.EmptyTemplate(),1=>types[0].First(),_=>types.Single(t=>t.Key==choice.PropType).First()
                        };
                        await Open(library.Blank(blueprint));
                    }
                }
                catch(Exception ex){ error.Text=ex.Message; }
            }
            if(family!="road_bridges")
            {
                var add=EditorActionButton("Create new",()=>_=Create(),"saveAction");
                add.Name="CreateAssemblyContent";
                add.HorizontalAlignment=HorizontalAlignment.Left; page.Children.Add(add);
            }
            var grid=ContentCardGrid("AssemblyContentCards");
            foreach(var entry in entries)
                grid.Children.Add(ContentCard(library.Id(entry),entry["name"]!.GetValue<string>(),library.Preview(entry),false,
                    ()=>_=Edit(entry),()=>{},source:entry["source"]?.GetValue<string>()));
            page.Children.Add(grid);
        }
        catch(Exception ex){ error.Text="Cannot open "+title+". "+ex.Message; }
    }
}
