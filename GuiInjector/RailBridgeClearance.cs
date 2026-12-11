using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using WorldOverhaul.BuildingEditor.Formats;
using WorldOverhaul.BuildingEditor.Viewport;

namespace WorldOverhaul.Injector;

internal sealed record RailBridgeClearanceResult(double MinimumWidth, double EnvelopeWidth,
    double Left, double Right, string Details)
{
    internal double MinimumEditableWidth => Math.Ceiling(MinimumWidth * 100 - 1e-8) / 100;

    internal string? WidthError(double actualWidth)
    {
        // Deck bounds come from single-precision NMF vertices. A deck set to
        // the displayed minimum must also pass when measured from those vertices.
        if ((float)actualWidth >= (float)MinimumEditableWidth) return null;
        return $"Bridge width is {actualWidth:0.00} m. The minimum for this rail class and electrification is {MinimumEditableWidth:0.00} m.";
    }
}

// Transverse clearance of one centred bridge track, in metres. This follows the
// launcher-owned rail_preview.cpp, rail_structure.cpp and metro GateOf rules.
// It is not MESH_WIDTH_FACTOR (which controls the structure footprint, not mesh scale).
internal static class RailBridgeClearance
{
    static readonly ConcurrentDictionary<(string Path,long Size,long Stamp),Bounds3> boundsCache=new();
    internal static RailBridgeClearanceResult Calculate(DefinitionDraft draft,string era="default")
    {
        if(draft.Family!="rail_bridges")throw new IOException("Rail bridge clearance requires a rail bridge definition.");
        // A saved bridge must fit every supported era, regardless of the currently
        // displayed era. Seasons change materials, not these model placements.
        return Calculate(Directory.GetParent(draft.Root)!.Parent!.FullName,
            draft.Get("RAIL_CLASS")??throw new IOException("Choose a rail class."),
            draft.Get("POWER_MODE")??"NONE");
    }

    internal static RailBridgeClearanceResult Calculate(string runtimeRoot,string railClassId,string powerMode)
    {
        var profile=new RailClassLibrary(runtimeRoot).Load().FirstOrDefault(p=>p.Id.Equals(railClassId,StringComparison.OrdinalIgnoreCase))
            ??throw new IOException("Rail class unavailable: "+railClassId);
        powerMode=powerMode.ToUpperInvariant();
        if(powerMode is not ("NONE" or "OVERHEAD" or "INTEGRATED"))throw new IOException("Unknown rail power mode: "+powerMode);
        double Number(string key,double fallback=0) => ReadNumber(profile.Settings.GetValueOrDefault(key),fallback,key);
        double Constant(string key,double fallback) {
            string path=Path.Combine(runtimeRoot,"config","infrastructure","builder_constants.ini");
            return ReadNumber(File.Exists(path)?RoadText.Get(File.ReadAllText(path),key):null,fallback,key);
        }
        Asset? Resolve(string key,string catalogue) {
            if(!profile.Settings.TryGetValue(key,out string? reference)||string.IsNullOrWhiteSpace(reference))return null;
            foreach(var file in CatalogueFiles.Read(runtimeRoot,catalogue))foreach(var entry in file.Entries.EnumerateArray())
                if(CatalogueIdentity.Reference(entry).Equals(reference,StringComparison.OrdinalIgnoreCase))
                    return new(Configuration.Within(file.Folder,String(entry,"asset_directory")??reference),entry,file.EraSupported);
            throw new IOException("Missing "+catalogue+" asset: "+reference);
        }
        var ballast=Resolve("BALLAST_MATERIAL","ballast");
        var rails=Resolve("RAIL_MATERIAL","rail_materials");
        var sleepers=Resolve("SLEEPER_MODEL","sleeper_models");
        var catenary=Resolve("CATANARY_SET","rail_catenary");
        var wires=Resolve("WIRE_MATERIAL","rail_wires");
        bool ballastOn=ballast is { Disabled:false },railsOn=rails is { Disabled:false },sleepersOn=sleepers is { Disabled:false };
        bool metro=profile.PlacementMode.Equals("METRO",StringComparison.OrdinalIgnoreCase);
        double toe=Constant("RAIL_BALLAST_TOE_FACTOR",1.65),rightYaw=Constant("RAIL_MAST_RIGHT_YAW_ADD",3.14);
        if(profile.TrackWidth<=0||!double.IsFinite(profile.TrackWidth)||toe<=0)throw new IOException("Invalid rail track width or ballast shape.");
        double left=0,right=0;
        var components=new HashSet<string>(StringComparer.Ordinal);
        void Include(double min,double max,string label) {
            if(!double.IsFinite(min)||!double.IsFinite(max)||min>max)throw new IOException("Invalid "+label+" clearance.");
            left=Math.Min(left,min);right=Math.Max(right,max);components.Add(label);
        }
        if(ballastOn) {
            // Ballast ribbons are emitted on BRIDGE too; only their height differs.
            double half=profile.TrackWidth*.5*Math.Max(1,toe);Include(-half,half,"ballast");
        }
        if(railsOn) {
            double half=profile.Gauge*.5+Number("RAIL_PROFILE_HALF_WIDTH");Include(-half,half,"rails");
        }
        if(!ballastOn&&!railsOn&&!sleepersOn)
            Include(-profile.TrackWidth*.5,profile.TrackWidth*.5,"guideway track corridor");
        if(metro&&railsOn) {
            // Metro walls are ground-only. The raised strips also exist on bridges.
            double half=Math.Max(Math.Abs(Number("METRO_STRIP_INNER_OFFSET")),Math.Abs(Number("METRO_STRIP_OUTER_OFFSET")));
            Include(-half,half,"metro strips");
        }
        double offset=Number("CATENARY_OFFSET");
        bool cadence=Number("CATANARY_DISTANCE")>0&&Number("SAMPLE_DISTANCE")>0&&offset>0;
        foreach(string selectedEra in new[]{"default","old","mid","late"}) {
            if(sleepersOn)foreach(var model in Models(sleepers!.Row(selectedEra)))
                IncludeModel(sleepers,model,0,0,"sleepers");
            if(catenary is null)continue;
            var row=catenary.Row(selectedEra);
            if(cadence&&powerMode is "OVERHEAD" or "INTEGRATED") {
                // Native tries left first, then right if blocked. Cover either side;
                // do not add overlapping track, arm, pole and wire widths together.
                foreach(int side in new[]{-1,1}) {
                    double yaw=side>0?rightYaw:0,translation=side*offset;
                    if(powerMode=="OVERHEAD"&&!catenary.Disabled)
                        foreach(var model in Models(row))IncludeModel(catenary,model,translation,yaw,"catenary "+selectedEra);
                    if(wires is {Disabled:false}&&row.TryGetProperty("wires",out var attachments)&&attachments.ValueKind==JsonValueKind.Array) {
                        var points=attachments.EnumerateArray().Where(a=>String(a,"wire") is "lower" or "upper").ToArray();
                        if(points.Any(a=>String(a,"wire")=="lower")&&points.Any(a=>String(a,"wire")=="upper"))
                            foreach(var point in points) {
                                var v=point.GetProperty("offset");
                                double x=translation+Math.Cos(yaw)*v[0].GetDouble()+Math.Sin(yaw)*v[2].GetDouble();
                                Include(x,x,"contact wires");
                            }
                    }
                }
            }
            if(metro&&railsOn&&powerMode=="NONE")
                foreach(var model in Models(row))IncludeModel(catenary,model,0,0,"metro holders");
        }
        // Decks are centred on the track. Fit the farthest edge, rather than only
        // max-min of a potentially asymmetric model, then apply the margin once.
        double centered=2*Math.Max(-left,right),minimum=centered*1.10;
        return new(minimum,right-left,left,right,
            string.Create(CultureInfo.InvariantCulture,$"{profile.Name}: {centered:0.###} m centred clearance + 10% = {minimum:0.###} m; all eras; {string.Join(", ",components)}."));

        void IncludeModel(Asset owner,Model model,double translation,double yaw,string label) {
            string path=Configuration.Within(owner.Folder,model.Path);var info=new FileInfo(path);
            if(!info.Exists||info.Length>64L*1024*1024)throw new IOException("Missing or oversized rail clearance model: "+path);
            var bounds=boundsCache.GetOrAdd((info.FullName,info.Length,info.LastWriteTimeUtc.Ticks),key=>NmfReader.Read(key.Path).Bounds);
            if(bounds.IsEmpty)return;
            double min=double.PositiveInfinity,max=double.NegativeInfinity;
            foreach(double x in new[]{(double)bounds.Min.X,bounds.Max.X})foreach(double z in new[]{(double)bounds.Min.Z,bounds.Max.Z}) {
                double placed=translation+Math.Cos(yaw)*(model.Mirror?-x:x)+Math.Sin(yaw)*z;
                min=Math.Min(min,placed);max=Math.Max(max,placed);
            }
            Include(min,max,label);
        }
    }

    static double ReadNumber(string? value,double fallback,string key) {
        if(value==null)return fallback;
        if(!double.TryParse(value,NumberStyles.Float,CultureInfo.InvariantCulture,out double result)||!double.IsFinite(result))
            throw new IOException("Invalid rail clearance setting: "+key);
        return result;
    }
    static string? String(JsonElement node,string key)=>node.TryGetProperty(key,out var value)&&value.ValueKind==JsonValueKind.String?value.GetString():null;
    sealed record Asset(string Folder,JsonElement Entry,bool EraSupported) {
        internal bool Disabled=>String(Entry,"internal_name")?.Equals("disabled",StringComparison.OrdinalIgnoreCase)==true;
        internal JsonElement Row(string era) {
            if(!EraSupported)return Entry;
            if(Entry.TryGetProperty("era",out var rows)&&(rows.TryGetProperty(era,out var row)||rows.TryGetProperty("default",out row)))return row;
            throw new IOException("Rail catalogue asset has no "+era+" or default era: "+Folder);
        }
    }
    sealed record Model(string Path,bool Mirror);
    static IEnumerable<Model> Models(JsonElement row) {
        bool mirror=row.TryGetProperty("mesh_load",out var options)&&options.TryGetProperty("mirror_x",out var loaded)
            ?loaded.GetBoolean():row.TryGetProperty("mirror_x",out var direct)&&direct.GetBoolean();
        if(String(row,"model") is {} single)yield return new(single,mirror);
        if(row.TryGetProperty("models",out var models)&&models.ValueKind==JsonValueKind.Object)
            foreach(var part in models.EnumerateObject()) {
                if(part.Value.ValueKind==JsonValueKind.String)yield return new(part.Value.GetString()!,mirror);
                else if(part.Value.ValueKind==JsonValueKind.Object)foreach(var nested in Models(part.Value))yield return nested;
            }
    }
}
