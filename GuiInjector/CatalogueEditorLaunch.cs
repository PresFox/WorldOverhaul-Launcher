namespace WorldOverhaul.Injector;

internal sealed record CatalogueEditorLaunch(string GameRoot, string Catalogue, string Asset)
{
    internal static CatalogueEditorLaunch? Parse(string[] args, string? workingDirectory = null)
    {
        if (!args.Contains("--edit-asset")) return null;
        const string usage = "Use --edit-asset <catalogue> <reference or display name> [--game-root <installation>].";
        string? catalogue = null, asset = null, root = null;
        int index = 0;
        string ReadValue()
        {
            if (index >= args.Length || string.IsNullOrWhiteSpace(args[index]) ||
                args[index].StartsWith("--", StringComparison.Ordinal))
                throw new InvalidDataException(usage);
            return args[index++];
        }

        while (index < args.Length)
        {
            switch (args[index++])
            {
                case "--edit-asset" when catalogue == null:
                    catalogue = ReadValue();
                    asset = ReadValue();
                    break;
                case "--game-root" when root == null:
                    root = ReadValue();
                    break;
                default:
                    throw new InvalidDataException(usage);
            }
        }
        return new(DefinitionEditorLaunch.EditorGameRoot(root, workingDirectory), catalogue!, asset!);
    }
}
