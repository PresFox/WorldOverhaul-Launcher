using System.Text.RegularExpressions;
namespace WorldOverhaul.Injector;
internal static class InfrastructureSettingsConfiguration
{
    internal const string TutorialsKey = "TUTORIALS";
    internal const string HintsKey = "HINTS";
    internal static readonly string[] Keys=["DISABLE_ONE_WAY_ARROWS","DISABLE_RAIL_ROAD_CROSSING_CLEARANCE","DISABLE_RAIL_ROAD_CROSSING_ANGLE_CHECK","BLOCK_OVERHEAD_UNDERGROUND_ELECTRICITY_CONNECTIONS","PERFORMANCE_MONITOR_LOG","PLACEMENT_TIMING_LOG","ROUTING_ADOPTION_LOG","REFUEL_TIMING_LOG","DISABLE_ROUTED_PLACEMENT","TRACKBUILDERS_IGNORE_SIGNALS","CLICK_TO_BUILD","RAIL_DYNAMICS","TRAFFIC_OVERLAY",TutorialsKey,HintsKey];

    internal static bool DefaultEnabled(string key) =>
        key.Equals(TutorialsKey, StringComparison.OrdinalIgnoreCase) ||
        key.Equals(HintsKey, StringComparison.OrdinalIgnoreCase) ||
        key.Equals("TRAFFIC_OVERLAY", StringComparison.OrdinalIgnoreCase);

    private static MatchCollection Entries(string text, string key) =>
        Regex.Matches(text, @"^(?:\A\uFEFF)?[\t \r]*" + Regex.Escape(key) +
            @"[\t \r]*=[\t \r]*(.*?)[\t \r]*$",
            RegexOptions.Multiline | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    internal static decimal Read(string text,string key)
    {
        if(!Keys.Contains(key,StringComparer.OrdinalIgnoreCase))throw new IOException("Unknown infrastructure setting.");
        var entries=Entries(text,key);
        if(text.Contains('\0')||entries.Count>1)throw new IOException("Invalid or duplicate "+key);
        if(entries.Count==0)return DefaultEnabled(key)?1:0;
        return entries[0].Groups[1].Value.ToUpperInvariant() switch
        {
            "1" or "ON" => 1,
            "0" or "OFF" => 0,
            _ => throw new IOException("Infrastructure setting requires 1 or 0: " + key)
        };
    }
    internal static string Rewrite(string text,string key,decimal value)
    {
        Read(text,key);
        if(value!=0&&value!=1)throw new IOException("Invalid infrastructure setting value.");
        string formatted=value==1?"1":"0";var entries=Entries(text,key);
        if(entries.Count==1){var group=entries[0].Groups[1];return text.Remove(group.Index,group.Length).Insert(group.Index,formatted);}
        string nl=text.Contains("\r\n")?"\r\n":"\n";return text+(text.Length==0||text.EndsWith('\n')?"":nl)+key.ToLowerInvariant()+"="+formatted+nl;
    }
}
