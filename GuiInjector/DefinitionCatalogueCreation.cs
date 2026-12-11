namespace WorldOverhaul.Injector;

public sealed partial class MainWindow
{
    private bool choosingCatalogueDefinition;
    private const string ElevatedGuidewayBlank = "elevated_guideway";

    private async Task CreateCatalogueDefinition(
        string root, IReadOnlyList<string> families, string route, Action refresh)
    {
        bool CanContinue() => UiAudience.CurrentMode == LauncherMode.ContentCreator &&
            !lifetime.IsCancellationRequested && currentPage == route && leaveDefinitionEditor == null;

        if (!CanContinue()) return;
        if (busy)
        {
            SetStatus("Wait for installation preparation to finish before creating a definition.");
            return;
        }
        if (choosingCatalogueDefinition || families.Count == 0) return;

        choosingCatalogueDefinition = true;
        try
        {
            var types = families.Distinct(StringComparer.Ordinal).ToArray();
            // Search and property filters affect the cards, not the set of templates
            // the user can copy within the selected definition families.
            var candidates = await Task.Run(() => DefinitionCatalogueEntry.ReadScope(root, types)
                .Where(item => item.Definition.Error == null).ToArray(),
                lifetime.Token);
            if (!CanContinue() || busy) return;

            var templates = candidates.Select(item => new ContentTemplate(
                item.Definition.Path, item.Definition.Name, item.Definition.Icon, item.Family,
                DefinitionDirectory: Path.GetDirectoryName(item.Definition.Path)!)).ToArray();
            string noun = types.Length == 1 ? InfrastructureCreation.Noun(types[0]) : "definition";
            var blankTypes = types.Select(family =>
            {
                string label = InfrastructureCreation.Noun(family);
                return (Id: family, Name: char.ToUpperInvariant(label[0]) + label[1..]);
            }).ToList();
            if (types.Contains("rails")) blankTypes.Add((ElevatedGuidewayBlank, "Elevated guideway"));
            var chooser = new NewContentDialog(noun, templates, blankTypes: blankTypes.Count > 1 ? blankTypes : null) { Icon = Icon };
            var choice = await chooser.ShowDialog<NewContentChoice?>(this);
            if (choice == null || !CanContinue() || busy) return;

            if (choice.TemplateId == null)
            {
                bool guideway = choice.PropType == ElevatedGuidewayBlank;
                string family = guideway ? "rail_bridges" : blankTypes.Count == 1 ? types[0] : choice.PropType;
                DefinitionDraft draft;
                if (family == "road_bridges")
                {
                    var catalogue = new RoadCatalogue(RuntimeRoot);
                    var bridge = await new NewBridgeDialog(catalogue)
                        .ShowDialog<NewBridgeDialog.Selection?>(this);
                    if (bridge == null || !CanContinue() || busy) return;
                    draft = BridgeCreation.New(root, catalogue, bridge.Type, bridge.Name);
                }
                else if (family == "rail_bridges")
                {
                    var pending = InfrastructureCreation.Empty(root, family);
                    var typeChoices = RailBridgeTypePicker.ReadChoices(RuntimeRoot, guideway);
                    RailBridgeTypeEntry? type = null;
                    if (typeChoices.Count > 0)
                    {
                        type = await RailBridgeTypePicker.ChooseAsync(this, typeChoices, guideway);
                        if (type == null || !CanContinue() || busy) return;
                    }
                    if (guideway || type != null)
                    {
                        InfrastructureDefinition[] donors = guideway && type == null
                            ? InfrastructureDefinitions.Read(root, family)
                                .Where(definition => definition.Error == null &&
                                    DefinitionCatalogueEntry.BrowserFamily(family, definition) == "rails")
                                .OrderBy(definition => definition.Disabled).ToArray()
                            : [];
                        string? DonorClass(InfrastructureDefinition definition) =>
                            InfrastructureDefinitions.Directives(definition.Original)
                                .FirstOrDefault(directive => directive.Key == "$RAIL_CLASS").Value;
                        var classes = new RailClassLibrary(RuntimeRoot).Load()
                            .Where(entry => RailDefinitionKind.IsGuidewayClass(entry.Id) == guideway &&
                                RailClassSupportsDefinition(entry, pending) &&
                                (type == null
                                    ? donors.Any(definition => string.Equals(DonorClass(definition), entry.Id, StringComparison.OrdinalIgnoreCase))
                                    : RailBridgeTypeApplication.SupportsRailClass(type, entry.Id))).ToArray();
                        if (classes.Length == 0) throw new IOException(guideway
                            ? "No guideway template with a compatible maglev or monorail class is installed."
                            : "No rail class fits this bridge type. Choose another bridge type.");
                        var railClass = await ChooseDefinitionRailClassAsync(this, pending, classes, type);
                        if (railClass == null || !CanContinue() || busy) return;
                        if (type != null)
                            pending = RailBridgeCreation.New(pending, type, railClass);
                        else
                            pending = RailBridgeCreation.NewGuideway(pending, donors.First(definition =>
                                string.Equals(DonorClass(definition), railClass.Id, StringComparison.OrdinalIgnoreCase)));
                    }
                    draft = pending;
                }
                else
                {
                    draft = InfrastructureCreation.Empty(root, family);
                }
                await EditInfrastructure(root, family, draft.Source, draft, returnRoute: route);
                return;
            }

            var template = candidates.Single(item => item.Definition.Path == choice.TemplateId);
            // Copies retain their exact local geometry, materials and launcher type
            // marker. The existing copier also supports installations without a type catalogue.
            string? created = null;
            await RunOperation(async () =>
            {
                var token = operationCancellation?.Token ?? lifetime.Token;
                created = await Task.Run(() =>
                    InfrastructureCopy.Create(root, template.Family, template.Definition, token), token);
                SetStatus("Created " + Path.GetFileName(Path.GetDirectoryName(created)) +
                    ". Available on the next game launch.");
            });
            if (created == null || lifetime.IsCancellationRequested || currentPage != route) return;

            refresh();
            var copy = InfrastructureDefinitions.Parse(created, File.ReadAllText(created), template.Family);
            if (copy != null)
                await EditInfrastructure(root, template.Family, copy, returnRoute: route);
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception ex)
        {
            log.WriteException("Could not create definition", ex);
            SetStatus(ex.Message);
        }
        finally
        {
            choosingCatalogueDefinition = false;
        }
    }
}
