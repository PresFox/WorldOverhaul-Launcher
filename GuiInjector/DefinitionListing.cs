namespace WorldOverhaul.Injector;

internal static class DefinitionListing
{
    private const string Marker = "##EDIT_EXCLUDE##";

    // Text readers consume the encoding preamble. Only a whole first line is a marker.
    internal static bool IsExcluded(ReadOnlySpan<char> text) =>
        text.StartsWith(Marker, StringComparison.Ordinal) &&
        (text.Length == Marker.Length || text[Marker.Length] is '\r' or '\n');

    internal static bool IsExcluded(TextReader reader)
    {
        Span<char> prefix = stackalloc char[Marker.Length + 1];
        int length = reader.ReadBlock(prefix);
        return IsExcluded(prefix[..length]);
    }

    // A blank guideway may inherit geometry from a hidden installed definition.
    // Its new file gets its own listing choice.
    internal static string ForNewDefinition(string source)
    {
        if (!IsExcluded(source)) return source;
        int start = Marker.Length;
        if (start < source.Length && source[start] == '\r') start++;
        if (start < source.Length && source[start] == '\n') start++;
        return source[start..];
    }
}
