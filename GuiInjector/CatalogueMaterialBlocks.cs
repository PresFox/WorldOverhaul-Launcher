using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace WorldOverhaul.Injector;

internal static class CatalogueMaterialBlocks
{
    static readonly Regex Block = new(@"(?im)^(?<heading>\uFEFF?[ \t]*\$SUBMATERIAL[ \t]+(?<name>[^\r\n;#]+)[^\r\n]*(?:\r*\n|\z))(?<body>[\s\S]*?)(?=^[ \t]*\$(?:END|SUBMATERIAL)\b|\z)");

    internal static string Map(string material, Func<string, string, string> change) =>
        Block.Replace(material, m => m.Groups["heading"].Value + change(Name(m), m.Groups["body"].Value));

    internal static Dictionary<string, string> Read(string material) =>
        Block.Matches(material).ToDictionary(Name, m => m.Groups["body"].Value, StringComparer.Ordinal);

    static string Name(Match m) => m.Groups["name"].Value.Trim().Trim('"');

    static Regex Colour(string channel) => new(@"(?im)^[ \t]*\$"+channel+@"COLOR[ \t]+(?<rgba>[^;#\r\n]+?)(?<tail>[ \t]*(?:[;#][^\r\n]*)?)(?=\r*$)");

    internal static double[] ReadColour(string body, string channel)
    {
        var matches = Colour(channel).Matches(body);
        if (matches.Count == 0) return [1,1,1,1];
        var m = matches[^1];
        var parts = m.Groups["rgba"].Value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length is < 3 or > 4) throw new InvalidDataException("Invalid "+channel.ToLowerInvariant()+" colour.");
        double[] rgba = [1,1,1,1];
        for(int i=0;i<parts.Length;i++)
            if (!double.TryParse(parts[i],NumberStyles.Float,CultureInfo.InvariantCulture,out rgba[i]) || !double.IsFinite(rgba[i]) || rgba[i]<0)
                throw new InvalidDataException("Invalid "+channel.ToLowerInvariant()+" colour.");
        return rgba;
    }

    internal static double[] Tint(double[] rgba)
    {
        double peak = rgba.Take(3).Max();
        return peak == 0 ? [1,1,1,rgba[3]] : [rgba[0]/peak, rgba[1]/peak, rgba[2]/peak, rgba[3]];
    }

    internal static string ApplyColours(string material, JsonObject? adjustments)
    {
        if (adjustments == null) return material;
        return Map(material, (name, body) => {
            if (adjustments[name] is not JsonObject record) return body;
            foreach (string channel in new[] { "diffuse", "specular" }) {
                if (record[channel] is not JsonObject saved) continue;
                if (saved["tint"] is not JsonArray tint || tint.Count != 4 || saved["strength"] is not JsonValue strength)
                    throw new InvalidDataException("Missing catalogue material colour adjustment.");
                var colour = tint.Select(v => v?.GetValue<double>() ?? double.NaN).ToArray();
                double gain = strength.GetValue<double>();
                if (gain is < 0 or > 2 || !double.IsFinite(gain) || colour.Any(v => !double.IsFinite(v) || v < 0))
                    throw new InvalidDataException("Invalid catalogue material colour adjustment.");
                string values = string.Join(" ",colour.Select((v,i)=>(i==3?v:v*gain).ToString("G",CultureInfo.InvariantCulture)));
                string token = channel.ToUpperInvariant();
                var regex = Colour(token);
                // Some shipped materials declare the same colour twice. Update each
                // occurrence so C3D reads the requested value with either token order.
                body = regex.IsMatch(body) ? regex.Replace(body,m=>{
                    var value=m.Groups["rgba"];
                    return m.Value[..(value.Index-m.Index)] + values + m.Groups["tail"].Value;
                })
                    : body.TrimEnd('\r','\n')+Environment.NewLine+"$"+token+"COLOR "+values+Environment.NewLine;
            }
            return body;
        });
    }
}
