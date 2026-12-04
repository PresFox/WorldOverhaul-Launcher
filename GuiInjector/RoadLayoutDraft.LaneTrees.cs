using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace WorldOverhaul.Injector;

internal sealed class LaneTreePlacement
{
    internal const string NewHoleId = "tree_hole_default_8";
    internal const string ImplicitHoleId = "tree_hole_native_5";
    internal string TreeType = "", HoleId = NewHoleId, Position = "CENTER";
    internal string TreeHoleModel { get => HoleId; set => HoleId = value; }
    internal double Offset, StartSpacingMeters, Spacing = 30;
    internal int Size = 1;
    internal bool Growth;
    internal string? OriginalBlock, OriginalState;

    // C3D's remaining-growth byte scales the mature mesh by 1 - .8*n/125.
    // Core permits 1..125: 1 is its largest legal planting size (99.36%). The
    // selector presents that endpoint as Mature, rather than emitting illegal 0.
    internal double InitialScale
    {
        get => Size == 1 ? 1 : 1 - .8 * Size / 125;
        set
        {
            if (!double.IsFinite(value) || value < .2 || value > 1)
                throw new IOException("Initial tree size must be between 20% and mature.");
            Size = Math.Clamp((int)Math.Round((1 - value) * 125 / .8, MidpointRounding.AwayFromZero), 1, 125);
        }
    }
    internal string State() => JsonSerializer.Serialize(new { TreeType, HoleId, Position, Offset, Spacing, StartSpacingMeters, Size, Growth });
    internal LaneTreePlacement Copy() => new()
    {
        TreeType = TreeType, HoleId = HoleId, Position = Position, Offset = Offset,
        Spacing = Spacing, StartSpacingMeters = StartSpacingMeters, Size = Size, Growth = Growth, OriginalBlock = OriginalBlock, OriginalState = OriginalState
    };
}

internal sealed partial class RoadLayoutDraft
{
    private static readonly Regex TreeBlock = new(@"(?ms)^[ \t]*\$TREE[ \t]*\r?\n.*?^[ \t]*\$TREE_ADD[^\r\n]*(?:\r?\n|$)");

    internal static string? TreeUnavailableReason(RoadLane lane, bool bridge = false)
    {
        if (bridge) return "Trees are unavailable on bridges.";
        if (lane.VehicleLane || lane.OtherSupports.Any(s => s is not ("NONE" or "PEDESTRIANS")))
            return "Trees are unavailable on vehicle, tram or trolley lanes.";
        return lane.Width < 2 ? $"Trees require a lane at least 2 m wide (this lane: {lane.Width:0.##} m)." : null;
    }

    private Match TreeLaneBlock(RoadLane lane)
    {
        int index = Lanes.IndexOf(lane);
        if (index < 0) throw new IOException("The selected lane is no longer in this road.");
        var lanes = LaneBlock.Matches(Draft.Text);
        if (lanes.Count != Lanes.Count) throw new IOException("The road layout changed while editing this tree. Reopen the selector.");
        return lanes[index];
    }

    internal LaneTreePlacement? ReadLaneTree(RoadLane lane)
    {
        var blocks = TreeBlock.Matches(TreeLaneBlock(lane).Value);
        if (blocks.Count > 1)
            throw new IOException("This lane contains more than one tree placement. They are preserved; this selector edits one placement per lane.");
        if (blocks.Count == 0) return null;
        string text = blocks[0].Value;
        string Value(string key, string fallback) => RoadText.Get(text, key) ?? fallback;
        int Integer(string key, int fallback) => int.TryParse(Value(key, fallback.ToString(CultureInfo.InvariantCulture)), NumberStyles.Integer,
            CultureInfo.InvariantCulture, out int value) ? value : throw new IOException("Invalid tree " + key.ToLowerInvariant() + ".");
        int growth = Integer("GROWTH", 1);
        if (growth is not (0 or 1)) throw new IOException("Tree growth must be 0 or 1.");
        var result = new LaneTreePlacement
        {
            TreeType = Value("TREE_TYPE", ""), HoleId = Value("TREE_HOLE_MODEL", LaneTreePlacement.ImplicitHoleId),
            Position = Value("POSITION", "CENTER"), Offset = RoadText.Numeric(Value("OFFSET", "0")),
            StartSpacingMeters = RoadLight.ValidateStartSpacing(RoadText.Numeric(Value("START_SPACING", "0"))),
            Spacing = RoadText.Numeric(Value("DISTANCE", "30")), Size = Integer("SIZE", 125), Growth = growth == 1,
            OriginalBlock = text
        };
        result.OriginalState = result.State();
        return result;
    }

    internal LaneTreePlacement CreateLaneTree(RoadLane lane, string treeType, LaneTreePlacement? previous = null)
    {
        var result = previous?.Copy() ?? new LaneTreePlacement();
        result.TreeType = treeType;
        ValidateLaneTree(lane, result);
        return result;
    }

    private void ValidateLaneTree(RoadLane lane, LaneTreePlacement? tree)
    {
        if (!Lanes.Contains(lane)) throw new IOException("The selected lane is no longer in this road.");
        // Removing a legacy placement is allowed even if the lane is no longer eligible.
        if (tree == null) return;
        RoadLight.ValidateStartSpacing(tree.StartSpacingMeters);
        if (LaneTreeUnavailableReason(lane) is string reason) throw new IOException(reason);
        if (tree.Position is not ("LEFT" or "CENTER" or "RIGHT")) throw new IOException("Unsupported tree position.");
        if (!double.IsFinite(tree.Offset)) throw new IOException("Enter a valid tree offset.");
        if (!double.IsFinite(tree.Spacing) || tree.Spacing <= 0) throw new IOException("Tree spacing must be a positive number.");
        if (tree.Size is < 1 or > 125) throw new IOException("Tree size must be between 1 and 125.");
        static bool Identifier(string value) => value.Length > 0 && !value.Any(c => char.IsWhiteSpace(c) || char.IsControl(c) || c is '/' or '\\' or '"' or '#');
        if (!Identifier(tree.TreeType)) throw new IOException("Choose a valid tree type.");
        if (!Identifier(tree.HoleId)) throw new IOException("Choose a valid tree hole.");
    }

    internal string PreviewLaneTree(RoadLane lane, LaneTreePlacement? replacement)
    {
        ValidateLaneTree(lane, replacement);
        var previous = ReadLaneTree(lane); // rejects ambiguous multi-placement lanes
        if (previous == null && replacement == null) return Draft.Text;
        var original = TreeLaneBlock(lane);
        var existing = TreeBlock.Match(original.Value);
        string text = original.Value;
        if (existing.Success)
            text = text.Remove(existing.Index, existing.Length).Insert(existing.Index,
                replacement == null ? "" : WriteLaneTree(replacement, Draft.Newline));
        else if (replacement != null)
        {
            int insert = Regex.Match(text, @"(?m)^[ \t]*\$LANE_ADD\b").Index;
            text = text.Insert(insert, WriteLaneTree(replacement, Draft.Newline));
        }
        string result = Draft.Text.Remove(original.Index, original.Length).Insert(original.Index, text);
        // Era holes add their recipe in the registry. Flat holes use the same
        // subtract-old/add-new base adjustment as other catalogue selectors.
        return DefinitionCatalogueReferences.AdjustBase(result, Catalogue.Runtime, Draft.Family, "TREE_HOLE_MODEL",
            previous?.HoleId, replacement?.HoleId ?? "", Draft.Newline);
    }

    internal void ReplaceLaneTree(RoadLane lane, LaneTreePlacement? replacement)
    {
        string text = PreviewLaneTree(lane, replacement);
        var extras = new List<string>(); bool inserted = false;
        foreach (string extra in lane.Extra)
        {
            if (!TreeBlock.IsMatch(extra)) { extras.Add(extra); continue; }
            string changed = TreeBlock.Replace(extra, _ =>
            {
                if (inserted) return "";
                inserted = true;
                return replacement == null ? "" : WriteLaneTree(replacement, Draft.Newline).TrimEnd('\r', '\n');
            });
            if (!string.IsNullOrWhiteSpace(changed)) extras.Add(changed);
        }
        if (!inserted && replacement != null) extras.Add(WriteLaneTree(replacement, Draft.Newline).TrimEnd('\r', '\n'));
        // Keep Extra synchronized too: a later width/reorder/surface edit writes
        // those preserved blocks and must not resurrect the old tree placement.
        lane.Extra = extras;
        Draft.Text = text; sourceText = text; lastWritten = text; scalarEdits.Clear();
        laneLightBaselineState = Snapshot(); ValidationError = null;
    }

    private static string WriteLaneTree(LaneTreePlacement tree, string newline)
    {
        if (tree.OriginalBlock != null && tree.State() == tree.OriginalState) return tree.OriginalBlock;
        string text = tree.OriginalBlock ?? "$TREE" + newline + "$TREE_ADD" + newline;
        bool isNew = tree.OriginalBlock == null;
        void Set(string key, string? value, string? implicitValue = null)
        {
            var pattern = new Regex(@"(?m)^(?<indent>[ \t]*)\$" + Regex.Escape(key) + @"\b[^\r\n]*(?:\r?\n|$)");
            if (pattern.Matches(text).Count <= 1 && RoadText.Get(text, key) == value) return;
            if (!isNew && !pattern.IsMatch(text) && value == implicitValue) return;
            bool written = false;
            text = pattern.Replace(text, match =>
            {
                string comment = RoadLight.PlacementComment(match.Value);
                if (written || value == null) return comment.Length > 0 ? match.Groups["indent"].Value + comment + newline : "";
                written = true;
                return match.Groups["indent"].Value + "$" + key + " " + value + (comment.Length > 0 ? " " + comment : "") + newline;
            });
            if (!written && value != null) text = Regex.Replace(text, @"(?m)^[ \t]*\$TREE_ADD\b", match => "$" + key + " " + value + newline + match.Value);
        }
        Set("POSITION", tree.Position); Set("OFFSET", RoadText.Number(tree.Offset), "0");
        Set("TREE_TYPE", tree.TreeType); Set("TREE_HOLE_MODEL", tree.HoleId, LaneTreePlacement.ImplicitHoleId);
        Set("START_SPACING", tree.StartSpacingMeters == 0 ? null : RoadText.Number(tree.StartSpacingMeters));
        Set("DISTANCE", RoadText.Number(tree.Spacing), "30");
        Set("SIZE", tree.Size.ToString(CultureInfo.InvariantCulture), "125"); Set("GROWTH", tree.Growth ? "1" : "0", "1");
        return text;
    }
}
