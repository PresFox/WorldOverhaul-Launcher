using System.Globalization;
using System.Text.RegularExpressions;
namespace WorldOverhaul.Injector;

internal static class ConstructionBaseEdit
{
    // Address a resource by phase occurrence and row occurrence, not its name:
    // repeated phases and resources remain independent authored rows.
    internal static string Set(string text,int phaseIndex,int resourceIndex,decimal amount)
    {
        if(amount<0)throw new IOException("Construction amount cannot be negative.");
        var row=ConstructionResourceEdits.Resource(text,phaseIndex,resourceIndex);
        var value=Regex.Match(row.Row.Value,@"^[ \t]*\$COST_RESOURCE[ \t]+\S+[ \t]+(?<amount>[^\s#]+)");
        if(!value.Success)throw new IOException("Invalid construction resource row.");
        var number=value.Groups["amount"];
        return text.Remove(row.Index+number.Index,number.Length).Insert(row.Index+number.Index,amount.ToString(CultureInfo.InvariantCulture));
    }
}
