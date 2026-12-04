using System.Text;
using System.Text.Json;
using WorldOverhaul.BuildingEditor.Document;
using WorldOverhaul.BuildingEditor.Sources;

namespace WorldOverhaul.BuildingEditor.Tests;

internal static class SourceTests
{
    public static void Natural()
    {
        Check.Require(NaturalComparer.Instance.Compare("b2", "b10") < 0, "b2 must sort before b10");
        Check.Equal(0, NaturalComparer.Instance.Compare("A1", "a1"), "A1 and a1 must compare equal");
        var key = BuildingSources.NaturalKey("b2").ToList();
        Check.Equal(3, key.Count, "NaturalKey('b2') has three parts");
        Check.Equal("b", (string)key[0], "the first part is 'b'");
        Check.Equal(2L, (long)key[1], "the digit run is the number 2");
        Check.Equal("", (string)key[2], "the trailing part is empty");
        var names = new[] { "A1", "a1", "b2", "b10" };
        Check.Require(names.OrderBy(n => n, NaturalComparer.Instance).SequenceEqual(new[] { "A1", "a1", "b2", "b10" }),
            "the natural order keeps equal keys stable");

        // Editor buildings order by the final.nmf timestamp, newest first.
        string temp = Path.Combine(Path.GetTempPath(), "building-editor-sources", Guid.NewGuid().ToString("N"));
        string users = Path.Combine(temp, "media_soviet", "buildingeditor", "userbuildings");
        Directory.CreateDirectory(users);
        try
        {
            var baseTime = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            foreach (var (name, days) in new[] { ("oldest", 0), ("middle", 1), ("newest", 2) })
            {
                string dir = Path.Combine(users, name);
                Directory.CreateDirectory(dir);
                string nmf = Path.Combine(dir, "final.nmf");
                File.WriteAllText(nmf, "x");
                File.SetLastWriteTimeUtc(nmf, baseTime.AddDays(days));
            }
            var all = new BuildingSources(temp).All(BuildingSource.Editor);
            Check.Equal(3, all.Count, "the timestamp fixture has three folders");
            Check.Equal("newest", all[0].Name, "the newest final.nmf comes first");
            Check.Equal("middle", all[1].Name, "the middle final.nmf comes second");
            Check.Equal("oldest", all[2].Name, "the oldest final.nmf comes last");
        }
        finally { Directory.Delete(temp, true); }
    }

    public static void Listing()
    {
        string temp = Path.Combine(Path.GetTempPath(), "building-editor-sources", Guid.NewGuid().ToString("N"));
        string media = Path.Combine(temp, "media_soviet");
        string users = Path.Combine(media, "buildingeditor", "userbuildings");
        string wip = Path.Combine(media, "workshop_wip");
        Directory.CreateDirectory(users);
        Directory.CreateDirectory(wip);
        try
        {
            for (int i = 0; i < 130; i++) Directory.CreateDirectory(Path.Combine(users, $"building{i:000}"));

            string multi = Path.Combine(wip, "multi");
            Directory.CreateDirectory(multi);
            File.WriteAllText(Path.Combine(multi, "workshopconfig.ini"),
                "$ITEM_ID 1\n$ITEM_TYPE WORKSHOP_ITEMTYPE_BUILDING\n$OBJECT_BUILDING obj_a\n$OBJECT_BUILDING obj_b\n$ITEM_NAME \"My Building\"\n$END\n");
            Directory.CreateDirectory(Path.Combine(wip, "_marker_test"));

            var sources = new BuildingSources(temp);
            Check.Equal(130, sources.List(BuildingSource.Editor, "", 0).Total, "editor total");
            Check.Equal(60, sources.List(BuildingSource.Editor, "", 0).Entries.Count, "editor page 1 = 60");
            Check.Equal(60, sources.List(BuildingSource.Editor, "", 60).Entries.Count, "editor page 2 = 60");
            Check.Equal(10, sources.List(BuildingSource.Editor, "", 120).Entries.Count, "editor page 3 = 10");

            var found = sources.List(BuildingSource.Editor, "building010", 0);
            Check.Equal(1, found.Total, "editor search by name finds one folder");
            Check.Equal("building010", found.Entries[0].Name, "editor search result name");

            var wipAll = sources.All(BuildingSource.Wip);
            Check.Equal(3, wipAll.Count, "WIP count (two objects + one flat folder)");
            Check.Require(wipAll.Any(e => e.Name == "My Building / obj_a" && e.Detail == "multi / obj_a"), "first WIP object");
            Check.Require(wipAll.Any(e => e.Name == "My Building / obj_b" && e.Detail == "multi / obj_b"), "second WIP object");
            Check.Require(wipAll.Any(e => e.Name == "_marker_test" && e.Detail == ""), "flat WIP folder named by folder");

            var byDetail = sources.List(BuildingSource.Wip, "obj_a", 0);
            Check.Equal(1, byDetail.Total, "WIP search by detail");
            Check.Equal("My Building / obj_a", byDetail.Entries[0].Name, "WIP detail search result");

            NewBuildingRoundTrip(Path.Combine(temp, "blank-game"));
        }
        finally { Directory.Delete(temp, true); }
    }

    static void NewBuildingRoundTrip(string gameRoot)
    {
        string users = Path.Combine(gameRoot, "media_soviet", "buildingeditor", "userbuildings");
        Directory.CreateDirectory(users);
        var location = BuildingStore.NewLocation(gameRoot);
        var blank = BuildingStore.Load(location);
        Check.Require(location.IsNew && blank.Writable, "a new building is an editable draft");
        Check.Equal(0, blank.Model.Meshes.Count, "a new building has no placeholder mesh");
        Check.Require(!Directory.Exists(location.Folder), "a new document starts entirely in memory");
        Check.Require(!Directory.EnumerateFileSystemEntries(users).Any(), "opening the blank draft creates no building folder or file");

        var text = BuildingText.FromString("$NAME_STR \"Test workshop\"\n$TYPE_FACTORY\nend\n");
        var saved = BuildingStore.Save(blank, text, gameRoot);
        Check.Equal(users, Path.GetDirectoryName(saved.Folder), "the first save goes into the editor's userbuildings folder");
        Check.Require(!saved.Location.IsNew && File.Exists(saved.IniPath), "the saved definition has a persistent location");
        Check.Require(!Directory.EnumerateFiles(saved.Folder, "*.nmf").Any(), "a model-free building saves without a fabricated NMF");

        var sources = new BuildingSources(gameRoot);
        var listed = sources.All(BuildingSource.Editor).Single();
        Check.Require(listed.Openable && listed.Folder == saved.Folder, "the saved definition is selectable in the building catalogue");
        var reopened = BuildingStore.Load(listed);
        Check.Equal(0, reopened.Model.Meshes.Count, "the catalogue can reopen a model-free definition");
        Check.Require(text.Encode().SequenceEqual(reopened.IniBytes), "reopening preserves the saved definition");

        var duplicate = BuildingStore.Load(BuildingStore.NewLocation(gameRoot));
        var otherText = BuildingText.FromString("$NAME_STR \"Test workshop\"\n$TYPE_SHOP\nend\n");
        var other = BuildingStore.Save(duplicate, otherText, gameRoot);
        Check.Require(!StringComparer.OrdinalIgnoreCase.Equals(saved.Folder, other.Folder), "two buildings with the same name save independently");
        Check.Require(text.Encode().SequenceEqual(File.ReadAllBytes(saved.IniPath)), "saving the second building preserves the first");
        Check.Require(otherText.Encode().SequenceEqual(File.ReadAllBytes(other.IniPath)), "the second definition retains its own contents");

        var abandoned = BuildingStore.NewLocation(gameRoot);
        BuildingStore.StageDraft(abandoned, text);
        Check.Require(Directory.Exists(abandoned.Folder) && sources.All(BuildingSource.Editor).Count == 2,
            "staging assets for import keeps the draft out of the catalogue");
        BuildingStore.DiscardDraft(abandoned);
        Check.Require(!Directory.Exists(abandoned.Folder), "discard releases a staged workspace");

        string damaged = Path.Combine(users, "missing-model");
        Directory.CreateDirectory(damaged);
        File.WriteAllBytes(Path.Combine(damaged, "building.ini"), text.Encode());
        File.WriteAllText(Path.Combine(damaged, "renderconfig.ini"), "MODEL missing.nmf\nEND\n");
        var existing = sources.All(BuildingSource.Editor).Single(entry => entry.Folder == damaged);
        try
        {
            BuildingStore.Load(existing);
            throw new Exception("A declared missing model was accepted as a blank building.");
        }
        catch (FileNotFoundException error)
        {
            Check.Equal(Path.Combine(damaged, "missing.nmf"), error.FileName, "the load failure identifies the declared missing model");
        }
    }

    public static void Native()
    {
        var sources = new BuildingSources(Fixtures.GameRoot);
        var all = sources.All(BuildingSource.Native);
        Check.Equal(488, all.Count, "native count (buildings_types/*.ini)");
        Check.Require(all.All(e => e.Openable && e.Disabled == null), "every native entry is openable");
        var bus = all.Single(e => e.Name == "bus_endstation_big");
        Check.Equal("buildings/bus_endstation_big.nmf", bus.Detail, "bus_endstation_big detail");
        Check.Require(bus.RenderConfigLines is { Count: > 1 }, "native render config lines are synthesised");
        Check.Require(bus.RenderConfigLines![0].StartsWith("# Generated by the Building Editor", StringComparison.Ordinal),
            "native render config header");
        Check.Require(!bus.Writable, "native buildings are not writable");
        Check.Equal(GameRoot.MediaRoot(Fixtures.GameRoot), bus.Folder, "native Folder is the media root");
        Check.Equal(Path.Combine(GameRoot.MediaRoot(Fixtures.GameRoot), "buildings_types", "bus_endstation_big.ini"), bus.IniPath, "native ini path");
    }

    public static void NativeDisabled()
    {
        string temp = Path.Combine(Path.GetTempPath(), "building-editor-sources", Guid.NewGuid().ToString("N"));
        string media = Path.Combine(temp, "media_soviet");
        Directory.CreateDirectory(Path.Combine(media, "buildings"));
        Directory.CreateDirectory(Path.Combine(media, "buildings_types"));
        try
        {
            File.WriteAllText(Path.Combine(media, "buildings", "buildingtypes.ini"),
                "$TYPE has_model\nMODEL models/has_model.nmf\nEND\n$TYPE no_model\nLIFE 10\nEND\n");
            File.WriteAllText(Path.Combine(media, "buildings_types", "has_model.ini"), "$NAME_STR \"a\"\nend\n");
            File.WriteAllText(Path.Combine(media, "buildings_types", "no_model.ini"), "$NAME_STR \"b\"\nend\n");
            File.WriteAllText(Path.Combine(media, "buildings_types", "no_block.ini"), "$NAME_STR \"c\"\nend\n");

            var all = new BuildingSources(temp).All(BuildingSource.Native);
            Check.Equal(3, all.Count, "three synthetic native entries");
            var has = all.Single(e => e.Name == "has_model");
            Check.Require(has.Openable && has.Disabled == null, "a block with MODEL is openable");
            Check.Equal("models/has_model.nmf", has.Detail, "MODEL becomes the detail");
            var noModel = all.Single(e => e.Name == "no_model");
            Check.Require(!noModel.Openable && noModel.Disabled == "no MODEL line in buildingtypes.ini", "a block without MODEL is disabled");
            var noBlock = all.Single(e => e.Name == "no_block");
            Check.Equal("no $TYPE block in buildingtypes.ini", noBlock.Disabled, "a missing block reason");
            Check.Equal("no $TYPE block in buildingtypes.ini", noBlock.Detail, "a missing block detail");
        }
        finally { Directory.Delete(temp, true); }
    }

    public static void Workshop()
    {
        string temp = Path.Combine(Path.GetTempPath(), "building-editor-sources", Guid.NewGuid().ToString("N"));
        string content = Path.Combine(temp, "content");
        Directory.CreateDirectory(content);
        try
        {
            WriteWorkshopConfig(Path.Combine(content, "100"), "WORKSHOP_ITEMTYPE_BUILDING", new[] { "Asphalt" });
            WriteWorkshopConfig(Path.Combine(content, "106"), "WORKSHOP_ITEMTYPE_VEHICLE", new[] { "truck" });
            WriteWorkshopConfig(Path.Combine(content, "107"), "WORKSHOP_ITEMTYPE_BUILDING", new[] { "a", "b", "c" });

            string cache = Path.Combine(temp, "workshop_inventory.json");
            File.WriteAllText(cache, BuildInventoryJson(
                (100, 5u, Path.Combine(content, "100")),
                (101, 1u, Path.Combine(content, "missing")),
                (102, 13u, Path.Combine(content, "100")),
                (103, 21u, Path.Combine(content, "100")),
                (104, 37u, Path.Combine(content, "100")),
                (105, 5u, Path.Combine(content, "nope")),
                (106, 5u, Path.Combine(content, "106")),
                (107, 5u, Path.Combine(content, "107"))));

            var sources = new BuildingSources(temp, workshopCachePath: cache, workshopContentRoot: content);
            var all = sources.All(BuildingSource.Workshop);
            Check.Equal(4, all.Count, "workshop lists 4 entries (1 + 3 objects)");
            Check.Require(all.Any(e => e.Name.EndsWith("/ Asphalt", StringComparison.Ordinal)), "the single-object building entry");
            Check.Equal(3, all.Count(e => e.Name.StartsWith("107 / ", StringComparison.Ordinal)), "the three-object building gives 3 entries");
            Check.Require(sources.SourceHint(BuildingSource.Workshop).Contains("from the launcher's Steam list", StringComparison.Ordinal), "cache hint");

            var scan = new BuildingSources(temp, workshopCachePath: Path.Combine(temp, "absent.json"), workshopContentRoot: content);
            Check.Equal(4, scan.All(BuildingSource.Workshop).Count, "the scan fallback lists the same 4 entries");
            Check.Require(scan.SourceHint(BuildingSource.Workshop).Contains("folder scan", StringComparison.Ordinal), "scan fallback hint");
        }
        finally { Directory.Delete(temp, true); }
    }

    public static void WorkshopConfig()
    {
        string text = "$ITEM_ID 2238002203\n$ITEM_TYPE WORKSHOP_ITEMTYPE_BUILDING\n$OBJECT_BUILDING Asphalt\n"
            + "$ITEM_NAME \"Asphalt factory\"\n$ITEM_DESC \"line one\nline two\"\n$END\n";
        var config = WorkshopConfigParser.Parse(text);
        Check.Equal("2238002203", config.ItemId, "ItemId");
        Check.Equal("WORKSHOP_ITEMTYPE_BUILDING", config.ItemType, "ItemType");
        Check.Equal("Asphalt factory", config.ItemName, "ItemName");
        Check.Require(config.Objects.SequenceEqual(new[] { "Asphalt" }), "Objects");
        Check.Require(config.IsBuilding, "ITEM_TYPE building makes IsBuilding true");

        var flag = WorkshopConfigParser.Parse("$TYPE_BUILDING\n$OBJECT_BUILDING B\n$END\n");
        Check.Require(flag.IsBuilding, "$TYPE_BUILDING makes IsBuilding true");
        Check.Require(flag.Objects.SequenceEqual(new[] { "B" }), "$TYPE_BUILDING objects");

        Check.Reject(() => WorkshopConfigParser.Parse("$ITEM_NAME \"unterminated"), "an unterminated quote");
        Check.Reject(() => WorkshopConfigParser.Parse("a\0b"), "NUL bytes");
    }

    static void WriteWorkshopConfig(string folder, string itemType, string[] objects)
    {
        Directory.CreateDirectory(folder);
        var sb = new StringBuilder();
        sb.Append("$ITEM_ID 1\n$ITEM_TYPE ").Append(itemType).Append('\n');
        foreach (string obj in objects) sb.Append("$OBJECT_BUILDING ").Append(obj).Append('\n');
        sb.Append("$END\n");
        File.WriteAllText(Path.Combine(folder, "workshopconfig.ini"), sb.ToString());
    }

    static string BuildInventoryJson(params (ulong Id, uint State, string Folder)[] items)
    {
        var sb = new StringBuilder("{\"AppId\":784150,\"Interface\":\"UGC012\",\"Items\":[");
        for (int i = 0; i < items.Length; i++)
        {
            if (i > 0) sb.Append(',');
            sb.Append("{\"Id\":").Append(items[i].Id).Append(",\"State\":").Append(items[i].State)
              .Append(",\"Folder\":").Append(JsonSerializer.Serialize(items[i].Folder)).Append('}');
        }
        return sb.Append("]}").ToString();
    }
}
