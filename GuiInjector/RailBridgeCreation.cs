namespace WorldOverhaul.Injector;

// Detached blank creation: only the normal validated Save publishes its assets.
internal static class RailBridgeCreation
{
    internal static DefinitionDraft NewGuideway(DefinitionDraft draft, InfrastructureDefinition template)
    {
        const string family = "rail_bridges";
        if (!draft.NewDefinition || draft.Family != family || template.Error != null ||
            DefinitionCatalogueEntry.BrowserFamily(family, template) != "rails")
            throw new IOException("Choose an elevated guideway template.");
        string templatePath = Configuration.Within(draft.Root, Path.GetRelativePath(draft.Root, template.Path));
        if (RoadText.BoundedText(templatePath) != template.Original)
            throw new IOException("The guideway template changed. Reopen Create new.");

        string text = DefinitionListing.ForNewDefinition(template.Original);
        foreach (string key in new[] { "NAME", "NAME_STR", "IS_NATIVE", "MAINTYPE", "SUBTYPE" })
            text = BridgeStructure.Remove(text, key);
        text = InfrastructureDefinitions.SetEnabled(text, true);
        text = InfrastructureEdit.Set(text, "INTERNAL_NAME", draft.Get("INTERNAL_NAME")!);
        var source = draft.Source with { Name = "New elevated guideway", Original = text, Icon = template.Icon };
        var pending = new DefinitionDraft(draft.Root, family, source) { NewDefinition = true };

        string folder = Path.GetDirectoryName(templatePath)!;
        var keys = BridgeStructure.ModelTokens.Concat(BridgeStructure.ModelTokens
            .Select(key => key.Replace("MODEL", "MATERIAL", StringComparison.Ordinal)))
            .Append("BLUEPRINT_TEXTURE")
            .Where(key => !string.IsNullOrWhiteSpace(pending.Get(key))).ToArray();
        var paths = keys.Select(key => Configuration.Within(folder, pending.Get(key)!)).ToArray();
        var names = DefinitionAssetImport.Stage(pending, paths, folder);
        for (int i = 0; i < keys.Length; i++) pending.Set(keys[i], names[i]);

        var original = new DefinitionDraft(draft.Root, family, template);
        if (File.Exists(Configuration.Within(folder, original.BasicIconName)))
            pending.BareIcon = original.LoadBare();
        else
            pending.LayoutAssets["icon.png"] = original.LoadBare();
        pending.Set("ICON", "icon.png");
        return pending;
    }

    internal static DefinitionDraft New(DefinitionDraft draft, RailBridgeTypeEntry type, RailClassEntry railClass)
    {
        if (!draft.NewDefinition || draft.Family != "rail_bridges")
            throw new IOException("Choose a new rail bridge draft.");
        // Use the installation's authored classification and power defaults.
        var example = InfrastructureDefinitions.Read(draft.Root, "rail_bridges")
            .FirstOrDefault(definition => !definition.Disabled &&
                InfrastructureEdit.Value(definition.Original, "RAIL_CLASS") == railClass.Id);
        if (example != null) {
            var source = new DefinitionDraft(draft.Root, "rail_bridges", example);
            if (source.Flag("CATEGORY_") is { Length: > 0 } category) draft.SetFlag("CATEGORY_", category);
            if (source.Get("POWER_MODE") is {} power) draft.Set("POWER_MODE", power);
        }
        string? catalogueClass = InfrastructureEdit.Value(type.DefinitionText, "RAIL_CLASS");
        var sourceClass = catalogueClass == null ? railClass : draft.ReadRailClass(catalogueClass) ?? railClass;
        bool integratedGuideway = railClass.Id is "MAGLEV" or "MONORAIL" &&
            sourceClass.Id == railClass.Id && type.ConstructionRecipe.Length > 0 &&
            InfrastructureDefinitions.Directives(type.ConstructionRecipe)
                .Any(row => row.Key == "$PHASE" && railClass.RequiredPhases.Contains(row.Value, StringComparer.OrdinalIgnoreCase));
        if (integratedGuideway) draft.Set("POWER_MODE", "INTEGRATED");
        string recipe = integratedGuideway ? type.ConstructionRecipe :
            RailConstructionRecipe.WithoutSelection(type.ConstructionRecipe, sourceClass);
        if (recipe.Length > 0) {
            string newline = draft.Newline;
            draft.Text += (draft.Text.EndsWith('\n') ? "" : newline) + recipe.ReplaceLineEndings(newline);
        }
        draft.ApplyRailClass(railClass, type, initializeSpeed: true, updateRecipe: !integratedGuideway);
        RailBridgeTypeApplication.Apply(draft, type);
        return draft;
    }
}
