using System.Security.Cryptography;
using SkiaSharp;

namespace WorldOverhaul.Injector;

// Each field is an independent position. A missing sign leaves its slot empty.
internal readonly record struct RoadIconSigns(string? Left,string? Middle,string? Right)
{
    internal static RoadIconSigns Select(IReadOnlyList<RoadLane> lanes,string family,bool roadCrossings)
    {
        if(lanes.Count==0)return default;
        bool walks=lanes.Any(l=>l.Pedestrians);
        bool crosses=family switch {
            "roads"=>roadCrossings,
            "road_tunnels"=>lanes.All(l=>l.Pedestrians||l.BridgePedestrianCrossing),
            _=>false // Road bridges and ramps never allow crossings.
        };
        bool highway=!walks&&!crosses;
        bool wired=lanes.Any(l=>l.Special=="tram"),unwired=lanes.Any(l=>l.Special==RoadLane.UnwiredTram);
        bool trolley=lanes.Any(l=>l.Special=="trolley");
        bool hasTram=wired||unwired;
        bool dedicated=hasTram&&lanes.All(l=>l.TramsOnly||(!l.VehicleLane&&l.OtherSupports.Count==0));
        string? transit=null;
        if(trolley)transit=hasTram?"tram_trolley":"electric";
        else if(hasTram) {
            transit=wired&&unwired?"tram_both":wired?"tram":"tram_unwired";
            if(dedicated&&!walks)transit+="_only";
        }
        string? left=walks&&dedicated?"no_cars":highway&&OneWay(lanes)?"one_way":null;
        return new(left,walks?"pedestrians_allowed":highway?"no_civilians":null,transit);
    }

    // Match the Infrastructure panel: a divider or directionless lane does
    // not contribute a direction. A bidirectional lane supplies both.
    private static bool OneWay(IReadOnlyList<RoadLane> lanes)
    {
        bool forward=false,reverse=false;
        foreach(var lane in lanes) {
            if(lane.IsDivider||!(lane.VehicleLane||lane.OtherSupports.Any(s=>s is
                "VEHICLES" or "SERVICE_VEHICLES" or "EMERGENCY_VEHICLES" or "TROLLEYBUSES")))continue;
            forward|=lane.Direction is "A_TO_B" or "BOTH";
            reverse|=lane.Direction is "B_TO_A" or "BOTH";
        }
        return forward!=reverse;
    }
}

internal sealed partial class RoadLayoutRenderer
{
    internal static (byte[] Base,byte[] Icon) RenderStructure(DefinitionDraft draft,string text)
    {
        using var renderer=new RoadLayoutRenderer();
        return renderer.StructureIcon(draft,RoadLayoutDraft.StructureSigns(text,draft.Family));
    }

    // A ramp's authored image is the complete icon. Preserve it byte for byte,
    // including the original framing, when previewing or saving.
    private (byte[] Base,byte[] Icon) StructureIcon(DefinitionDraft draft,RoadIconSigns signs)
    {
        byte[] bare=draft.LoadBare();
        if(draft.IsRoadRamp)return (bare,bare);
        string runtime=Directory.GetParent(draft.Root)!.Parent!.FullName;
        if(draft.Family=="road_tunnels"&&draft.BareIcon==null&&
           !File.Exists(Configuration.Within(draft.AssetFolder,draft.BasicIconName))&&HasOldTunnelSign(bare)) {
            string clean=Path.Combine(Directory.GetParent(runtime)!.FullName,"media_soviet","editor","tool_road_tunel.png");
            if(!File.Exists(clean))throw new IOException("The original tunnel image is missing. Choose a clean PNG for the tunnel icon.");
            bare=File.ReadAllBytes(clean);
        }
        using var bitmap=SKBitmap.Decode(DefinitionIcon.Prepare(bare));
        using(var canvas=new SKCanvas(bitmap))DrawRoadSigns(canvas,runtime,signs);
        return (bare,Encode(bitmap));
    }

    // Only the three shipped tunnel PNGs with a baked-in tram, steam tram or
    // trolley sign need migration. Never replace a custom image by filename.
    private static bool HasOldTunnelSign(byte[] png)=>Convert.ToHexString(SHA256.HashData(png)) is
        "B58061B5C09C235702E5A13C98AB72218363546D0EC391F158531CC27DBB156E" or
        "901AC9CD902D6A6CAF46C2137D0FFF96411F04ABDDDE4B9910D61AC058BD5B83" or
        "900E5153D7843C3CC6BF78260B9D908CF37D8E7207200C918D119D0766B22421";
}
