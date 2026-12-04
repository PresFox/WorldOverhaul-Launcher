using System.Text.RegularExpressions;

namespace WorldOverhaul.Injector;

internal sealed partial class RoadLayoutDraft
{
    private readonly string footpathSupports = FootpathAccess;
    // The game permits trees and furniture on pedestrian-only lanes. Service
    // crossing is independent of travelling along the lane.
    private static bool IsDecoratedPedestrianPath(string text)
    {
        var lane = LaneBlock.Match(text);
        return lane.Success && string.Equals(RoadText.Get(RepeatedBlock.Replace(lane.Value, ""), "SUPPORTS"),
                "PEDESTRIANS", StringComparison.OrdinalIgnoreCase) &&
            RepeatedBlock.Matches(lane.Value).Any(block => block.Groups["kind"].Value is "MESH" or "TREE");
    }

    // Current footpaths have a bare lane. Older drafts wrapped it like a road,
    // and some installed paths placed the lamps immediately after the lane.
    // Keep the source untouched until Save, including the authored light block.
    private string FootpathLaneText(string text, double? width = null)
    {
        var lanes = LaneBlock.Matches(text);
        if (lanes.Count != 1) return text;
        var lane = lanes[0];
        string newline = text.Contains("\r\n") ? "\r\n" : "\n";
        string block = Regex.Replace(lane.Value, @"\A([ \t]*)\$LANE_SPECIAL_[A-Z_]+", @"$1$$LANE");
        void Set(string token, string value)
        {
            var pattern = new Regex(@"(?m)^(?<indent>[ \t]*)\$" + token + @"\b[^\r\n]*");
            var placements = RepeatedBlock.Matches(block);
            var row = pattern.Matches(block).FirstOrDefault(field => !placements.Any(placement =>
                field.Index >= placement.Index && field.Index < placement.Index + placement.Length));
            if (row != null)
            {
                if (RoadText.Get(row.Value, token) == value) return;
                string comment = RoadLight.PlacementComment(row.Value);
                string line = row.Groups["indent"].Value + "$" + token + " " + value;
                block = block.Remove(row.Index, row.Length).Insert(row.Index, line + (comment.Length > 0 ? " " + comment : ""));
            }
            else
            {
                block = Regex.Replace(block, @"(?m)^(?<indent>[ \t]*)\$LANE_ADD\b",
                    end => end.Groups["indent"].Value + "$" + token + " " + value + newline + end.Value);
            }
        }
        if (width.HasValue) Set("WIDTH", RoadText.Number(width.Value));
        Set("DIRECTION", "BOTH");
        Set("SUPPORTS", footpathSupports);
        Set("CROSSING", FootpathAccess);

        var legacyLights = LightBlock.Matches(text).Where(light => light.Index < lane.Index || light.Index >= lane.Index + lane.Length).ToArray();
        if (legacyLights.Length > 0)
        {
            string lights = string.Concat(legacyLights.Select(light => light.Value.EndsWith('\n') ? light.Value : light.Value + newline));
            block = Regex.Replace(block, @"(?m)^[ \t]*\$LANE_ADD\b", end => lights + end.Value);
        }
        // Remove the original blocks from the end, keeping offsets from the input.
        foreach (var part in legacyLights.Append(lane).OrderByDescending(part => part.Index))
        {
            text = text.Remove(part.Index, part.Length);
            if (part == lane) text = text.Insert(part.Index, block);
        }
        return Regex.Replace(text, @"(?m)^[ \t]*\$ROAD_LAYOUT_(?:START|END)\b[^\r\n]*(?:\r?\n|$)", row =>
        {
            string comment = RoadLight.PlacementComment(row.Value);
            return comment.Length == 0 ? "" : comment + newline;
        });
    }
}
