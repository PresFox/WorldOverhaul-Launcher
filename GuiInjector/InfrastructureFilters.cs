namespace WorldOverhaul.Injector;

internal static class InfrastructureFilters
{
    internal static Dictionary<string,string> Values(InfrastructureDefinition definition,string family)
    {
        var values=new Dictionary<string,string> { ["Status"]=definition.Disabled?"Disabled":"Enabled" };
        var parts=definition.Path.Replace('\\','/').Split('/');
        if(parts.Contains("native",StringComparer.OrdinalIgnoreCase))values["Source"]="Native";
        else if(parts.Contains("custom",StringComparer.OrdinalIgnoreCase))values["Source"]="Custom";
        var directives=InfrastructureDefinitions.Directives(definition.Original);
        string Get(string key)=>directives.FirstOrDefault(d=>d.Key=="$"+key).Value??"";
        bool Has(string key)=>directives.Any(d=>d.Key=="$"+key);
        bool Supports(string value)=>directives.Any(d=>d.Key=="$SUPPORTS" && d.Value.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries).Contains(value));
        if(family is "roads" or "road_bridges") {
            int lanes=0;bool lane=false,vehicle=false;string direction="";var directions=new HashSet<string>();
            foreach(var d in directives) {
                if(d.Key=="$LANE"||d.Key.StartsWith("$LANE_SPECIAL_",StringComparison.Ordinal)){lane=true;vehicle=false;direction="";}
                else if(lane && d.Key=="$SUPPORTS")vehicle=d.Value.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries).Any(s=>s is "ROAD_VEHICLES" or "ALL" or "TRAMS" or "TROLLEYBUSES");
                else if(lane && d.Key=="$DIRECTION")direction=d.Value;
                else if(lane && d.Key=="$LANE_ADD"){if(vehicle){lanes++;directions.Add(direction);}lane=false;}
            }
            values["Vehicle lanes"]=lanes.ToString();
            if(directions.Contains("BOTH") || directions.Contains("A_TO_B") && directions.Contains("B_TO_A"))values["Direction"]="Two-way";
            else if(directions.Count==1 && (directions.Contains("A_TO_B") || directions.Contains("B_TO_A")))values["Direction"]="One-way";
            values["Pedestrians"]=Supports("PEDESTRIANS")?"Allowed":"No pedestrians";
            values["Tram"]=Has("LANE_SPECIAL_TRAM") || Has(RoadLane.UnwiredToken) || Supports("TRAMS") || Get("POWER_MODE")=="TRAM"?"Supported":"Not supported";
            values["Trolley"]=Has("LANE_SPECIAL_TROLLEY") || Supports("TROLLEYBUSES") || Get("POWER_MODE")=="TROLLEY"?"Supported":"Not supported";
        }
        if(family is "rails" or "rail_bridges") {
            if(Get("RAIL_CLASS") is {Length:>0} rail)values["Rail class"]=rail.Replace('_',' ');
            string power=Get("POWER_MODE");
            if(power is "NONE" or "OVERHEAD" or "INTEGRATED")values["Electrified"]=power=="NONE"?"No":"Yes";
        }
        if(family is "electricity" or "heating") {
            if(Has("SUBCATEGORY_UNDERGROUND"))values["Placement"]="Underground";
            else if(Has("SUBCATEGORY_ABOVE_GROUND") || Has("SUBCATEGORY_OVERHEAD"))values["Placement"]="Above ground";
        }
        if(family=="electricity") {
            if(Has("CATEGORY_ELECTRICITY_HIGH_VOLTAGE"))values["Voltage"]="High voltage";
            else if(Has("CATEGORY_ELECTRICITY_LOW_VOLTAGE"))values["Voltage"]="Low voltage";
        }
        if(family=="pipes" && Get("NETWORK_KIND") is {Length:>0} network)values["Network"]=network=="WATER"?"Water":network=="SEWAGE"?"Sewage":network;
        if(family is "roads" or "road_bridges" or "footpaths" or "foot_bridges") {
            foreach(string surface in new[]{"ASPHALT","GRAVEL","MUD","BRICK"})if(Has("SUBCATEGORY_"+surface))values["Surface"]=surface.ToLowerInvariant();
        }
        return values;
    }
    internal static bool Matches(InfrastructureDefinition d,string family,IReadOnlyDictionary<string,string> filters)
    {
        var values=Values(d,family);return filters.All(f=>values.TryGetValue(f.Key,out var value) && value==f.Value);
    }
}
