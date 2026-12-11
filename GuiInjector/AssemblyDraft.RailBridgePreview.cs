namespace WorldOverhaul.Injector;

internal sealed partial class AssemblyDraft
{
    NativeAssetScene RailBridgeScene(string era)
    {
        // The catalogue is structural only. Operational context belongs solely to
        // this detached native specimen, never to the saved template or metadata.
        string text = RailBridgePreviewContext();
        foreach (string key in RailBridgeTypeApplication.StructuralTokens
            .Concat(BridgeStructure.SideTokens).Concat(BridgeStructure.ModelTokens)
            .Concat(BridgeStructure.ModelTokens.Select(key => key.Replace("MODEL","MATERIAL",StringComparison.Ordinal)))
            .Distinct(StringComparer.Ordinal)) {
            string? value = AssemblySpecialParts.EffectiveToken(BridgeTokens,key,BridgeTemplate);
            text = value == null ? BridgeStructure.Remove(text,key) : InfrastructureEdit.Set(text,key,value);
        }
        var view = Appearance(era);
        var parts = Parts(era);
        var models = new List<NativeAssetModel>();
        foreach (string key in BridgeStructure.ModelTokens) {
            string? mesh = RoadText.Get(text,key);
            if (string.IsNullOrWhiteSpace(mesh)) continue;
            string materialKey = key.Replace("MODEL","MATERIAL",StringComparison.Ordinal);
            string material = RoadText.Get(text,materialKey) ?? throw new IOException("Missing rail bridge $" + materialKey);
            var part = parts.FirstOrDefault(item => item.ModelKey == AssemblySpecialParts.TokenKey(BridgeTokens,key));
            var tuning = part == null ? null : CatalogueMaterialTuning.Records(view,part.Role(view));
            string path = Resolve(material), materialText = RoadText.BoundedText(path);
            models.Add(new(key,Resolve(mesh),path,CatalogueMaterialBlocks.ApplyColours(materialText,tuning),
                NormalMaps:CatalogueMaterialTuning.NormalMaps(tuning,materialText,path,Folder,Media)));
        }
        var assets = new Dictionary<string,byte[]>(OriginalFiles,StringComparer.OrdinalIgnoreCase);
        foreach (var asset in pending) assets[asset.Key] = asset.Value;
        // Logical source supplies the native rail domain and installed registry root.
        // It is never written: the actual candidate and its resources are staged privately.
        string source = Configuration.Within(Catalogue.RuntimeRoot,"config/infrastructure/rail_bridges/" + OriginalId + "/catalogue-preview.ini");
        return new(models,RailBridge:new(text,source,era,assets));
    }

    string RailBridgePreviewContext()
    {
        string root = Configuration.Within(Catalogue.RuntimeRoot,"config/infrastructure");
        var definitions = InfrastructureDefinitions.Read(root,"rail_bridges");
        string[] compatible = Data["compatible_rail_classes"] is System.Text.Json.Nodes.JsonArray classes
            ? classes.Select(value => value!.GetValue<string>()).ToArray() : [];
        var profile = new RailClassLibrary(Catalogue.RuntimeRoot).Load()
            .Where(profile => (compatible.Length == 0 || compatible.Contains(profile.Id,StringComparer.OrdinalIgnoreCase)) &&
                (!profile.Settings.TryGetValue("FORM_SUPPORT",out var forms) ||
                    forms.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries).Contains("BRIDGE",StringComparer.OrdinalIgnoreCase)))
            .OrderBy(profile => profile.Id.Equals("CONVENTIONAL_CONCRETE",StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .ThenBy(profile => profile.Id,StringComparer.Ordinal).FirstOrDefault()
            ?? throw new IOException("An installed compatible bridge-capable rail class is needed to preview this type.");
        string? representative = definitions.Where(definition => definition.Error == null &&
                string.Equals(RoadText.Get(definition.Original,"RAIL_CLASS"),profile.Id,StringComparison.OrdinalIgnoreCase))
            .OrderBy(definition => definition.Path,StringComparer.Ordinal).FirstOrDefault()?.Original;
        string text = "$INTERNAL_NAME CATALOGUE_BRIDGE_PREVIEW\n$NAME_STR \"Rail bridge specimen\"\n" +
            "$CATEGORY RAIL_BRIDGE_CONVENTIONAL\n$SUBCATEGORY FUEL\n$FORM BRIDGE\n$ICON " +
            Data["source_icon"]!.GetValue<string>() + "\n";
        if (representative != null) {
            // Copy only class/power/speed and recipe context. In particular no
            // old geometry, blueprint, native identity or catalogue reference.
            foreach (var directive in InfrastructureDefinitions.Directives(representative))
                if (directive.Key is "$RAIL_CLASS" or "$POWER_MODE" or "$MAX_SPEED" or "$PHASE" or
                    "$AMOUNT_BASIS" or "$COST_RESOURCE" or "$SHOW" or "$ACTIVE_FROM_YEAR" or "$ACTIVE_BEFORE_YEAR")
                    text += directive.Key + " " + directive.Value + "\n";
        } else {
            string power = profile.Id.Equals("MAGLEV",StringComparison.OrdinalIgnoreCase) ||
                profile.Id.Equals("MONORAIL",StringComparison.OrdinalIgnoreCase) ? "INTEGRATED" : "NONE";
            text += "$RAIL_CLASS " + profile.Id + "\n$POWER_MODE " + power + "\n$MAX_SPEED 40\n";
            foreach (string phase in profile.RequiredPhases.Distinct(StringComparer.Ordinal))
                text += "$PHASE " + phase + "\n$AMOUNT_BASIS SEGMENT_LENGTH\n$COST_RESOURCE workers 1\n";
        }
        return text;
    }
}
