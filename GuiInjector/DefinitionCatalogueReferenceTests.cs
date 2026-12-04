namespace WorldOverhaul.Injector;
internal static class DefinitionCatalogueReferenceTests
{
    internal static void Run(string runtimeRoot)
    {
        int count=0;
        foreach(string family in new[]{"heating","electricity","pipes","foot_bridges","fences","conveyors","industrial_pipes","factory_connections","airports"}) {
            string root=Path.Combine(runtimeRoot,"config/infrastructure");
            var definitions=InfrastructureDefinitions.Families.Any(v=>v.Id==family)
                ?InfrastructureDefinitions.Read(root,family)
                :Directory.EnumerateFiles(Path.Combine(root,family),"*.ini",SearchOption.AllDirectories)
                    .Select(path=>InfrastructureDefinitions.Parse(path,File.ReadAllText(path),family)).Where(v=>v!=null).Cast<InfrastructureDefinition>().ToList();
            foreach(var definition in definitions) {
                var draft=new DefinitionDraft(root,family,definition);
                foreach(var directive in InfrastructureDefinitions.Directives(definition.Original)) {
                    string key=directive.Key.TrimStart('$');
                    if(!DefinitionCatalogueReferences.IsReference(family,key))continue;
                    var options=DefinitionCatalogueReferences.Read(runtimeRoot,family,key,draft.Get("NETWORK_KIND"));
                    if(!options.Any(v=>v.Id==directive.Value))throw new IOException($"Missing catalogue selection {family}/{definition.Path}: {key}={directive.Value}");
                    count++;
                }
                if(draft.Text!=definition.Original||draft.Dirty)throw new IOException("Reading catalogue options changed the definition.");
            }
        }
        if(count==0)throw new IOException("No current catalogue definitions were checked.");
        if(DefinitionCatalogueReferences.IsReference("rail_bridges","PRIMARY_MODEL")||DefinitionCatalogueReferences.IsReference("rails","ENTRANCE_MODEL"))throw new IOException("Local bridge/tunnel assets must remain file references.");
        Console.WriteLine($"PASS: {count} installed catalogue references resolve without changing definitions or construction recipes.");
    }
}
