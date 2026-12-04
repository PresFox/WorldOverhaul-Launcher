namespace WorldOverhaul.Injector;
internal static partial class DefinitionSaveTests
{
    private static void TestLightSaves(string root,string runtime)
    {
        var cat=new RoadCatalogue(runtime);
        foreach(var family in new[]{"roads","footpaths"}) {
            var definition=InfrastructureDefinitions.Read(root,family).First();
            string folder=Path.GetDirectoryName(definition.Path)!;
            foreach(var preset in cat.Lights.Where(p=>family!="footpaths"||p.Positions.Contains("LEFT"))) {
                var draft=new DefinitionDraft(root,family,InfrastructureDefinitions.Parse(definition.Path,File.ReadAllText(definition.Path),family)!);
                var layout=new RoadLayoutDraft(draft,cat);draft.Layout=layout;
                layout.Lights.Clear();layout.SelectLight(preset.Positions[0],preset);
                if(family=="roads"&&preset.Positions.Contains("LEFT"))layout.SelectLight("RIGHT",cat.Lights.First(p=>p.Id=="vo_yellow"));
                layout.Apply();draft.Save();
                foreach(var asset in draft.LayoutAssets)Check(File.ReadAllBytes(Path.Combine(folder,asset.Key)).SequenceEqual(asset.Value),"saved light asset mismatch: "+asset.Key);
                var reopened=new DefinitionDraft(root,family,InfrastructureDefinitions.Parse(definition.Path,File.ReadAllText(definition.Path),family)!);
                var result=new RoadLayoutDraft(reopened,cat);reopened.Layout=result;
                var light=result.Lights.First(l=>l.Position==preset.Positions[0]);
                Check(Path.GetFileName(light.Model)==Path.GetFileName(preset.Model)&&light.Offset==(light.Position=="CENTER"?0:.3),"saved model or offset differs");
                Check(light.Lamps.SequenceEqual(preset.Lamps.Select(l=>family=="footpaths"?l with{Radius=3}:l)),"saved lamp points differ");
                Check(!reopened.Dirty,"saved lights reopen dirty");
            }
            var removed=new DefinitionDraft(root,family,InfrastructureDefinitions.Parse(definition.Path,File.ReadAllText(definition.Path),family)!);
            removed.Layout=new RoadLayoutDraft(removed,cat);removed.Layout.Lights.Clear();removed.Layout.Apply();removed.Save();
            Check(!File.ReadAllText(definition.Path).Contains("$LIGHTS"),"removed lights still exported");
            foreach(var preset in cat.Lights)Check(!File.Exists(Path.Combine(folder,Path.GetFileName(preset.Model))),"obsolete light model remains");
            Console.WriteLine("PASS "+family+": all compatible light presets saved through native parser, exact asset bytes, lamp points, clean reopen and obsolete model cleanup (isolated fixture).");
        }
    }
}
