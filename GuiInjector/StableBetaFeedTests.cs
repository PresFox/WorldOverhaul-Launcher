using System.Text.Json;
using System.Text.Json.Nodes;

namespace WorldOverhaul.Injector;

internal static class StableBetaFeedTests
{
    private static readonly string Hash = new('A', 64);

    internal static JsonObject Document()
    {
        object Package(string id, params string[] paths) => new
        {
            workshopId = id,
            version = "1.0.0",
            dlls = paths.Select(path => new { path, version = "1.0.1.0", sha256 = Hash }).ToArray()
        };
        var components = new
        {
            core = Package("101", "WorldOverhaulLoader.dll", "bin/wo_core.dll"),
            infrastructure = Package("102", "bin/wo_infrastructure.dll"),
            diagnostics = Package("103", "bin-exp/wo_diagnostics.dll"),
            dronecam = Package("104", "bin/wo_dronecam.dll")
        };
        return JsonSerializer.SerializeToNode(new
        {
            schemaVersion = 5,
            launcherPackage = new { workshopId = "201", version = "1.2.3", manifestSha256 = Hash },
            backupBackendUrl = "",
            requiredWorkshopIds = Array.Empty<object>(),
            incompatibleWorkshopIds = Array.Empty<string>(),
            branches = new
            {
                stable = new { components },
                beta = new { components }
            }
        })!.AsObject();
    }

    private static JsonObject Components(JsonObject doc, string branch) =>
        doc["branches"]![branch]!["components"]!.AsObject();

    private static InjectorVersionInfo Parse(JsonObject doc) =>
        InjectorVersionFeed.Parse(JsonSerializer.SerializeToUtf8Bytes(doc));

    internal static InjectorVersionInfo Release(bool withDrafts = false)
    {
        var doc = Document();
        if (withDrafts)
        {
            foreach (string branch in new[] { "stable", "beta" })
            {
                var components = Components(doc, branch);
                var assigned = components["infrastructure"]!;
                assigned["published"] = false;
                assigned["version"] = "";
                assigned["dlls"]![0]!["version"] = "";
                var unassigned = components["diagnostics"]!;
                unassigned["published"] = false;
                unassigned["workshopId"] = "";
                unassigned["version"] = "";
                unassigned["dlls"]![0]!["sha256"] = "";
            }
        }
        return Parse(doc);
    }

    internal static void Run()
    {
        void Check(bool success, string detail)
        {
            if (!success) throw new Exception("Stable/Beta feed: " + detail);
        }
        void Reject(string detail, Action<JsonObject> edit)
        {
            var doc = Document();
            edit(doc);
            try { Parse(doc); }
            catch (InvalidDataException) { return; }
            throw new Exception("Stable/Beta feed accepted " + detail);
        }
        void RejectBoth(string detail, Action<JsonObject> edit) => Reject(detail, doc =>
        {
            edit(Components(doc, "stable"));
            edit(Components(doc, "beta"));
        });

        var reordered = Document();
        var betaCore = Components(reordered, "beta")["core"]!;
        var betaDlls = betaCore["dlls"]!.AsArray();
        var loader = betaDlls[0]!;
        betaDlls.RemoveAt(0);
        betaDlls.Add(loader);
        betaCore["published"] = true;
        var feed = Parse(reordered);
        Check(feed.WorkshopRules.Required.Count == 0 && feed.WorkshopRules.Incompatible.Count == 0, "empty Workshop rules");
        foreach (var packages in feed.Branches!.Values)
        {
            Check(packages.Count == 4 && packages["core"].WorkshopId == 101, "shared component identity");
            Check(packages["core"].Dlls.Any(d => d.Path == "bin/wo_core.dll") &&
                packages["diagnostics"].Dlls.Single().Path == "bin-exp/wo_diagnostics.dll", "mixed DLL directories");
        }
        var drafts = Release(withDrafts: true);
        Check(drafts.Branches!["stable"]["infrastructure"].Dlls.Single().Sha256 == Hash &&
            drafts.Branches["beta"]["diagnostics"].Dlls.Single().Version == "1.0.1.0",
            "drafts preserve the available DLL metadata");

        Reject("a third branch", doc => doc["branches"]!["experimental"] = new JsonObject());
        Reject("an obsolete schema", doc => doc["schemaVersion"] = 4);
        foreach (string field in new[]{ "requiredWorkshopIds","incompatibleWorkshopIds" })
            Reject("missing " + field, doc => doc.Remove(field));
        Reject("a component also required as content", doc => doc["requiredWorkshopIds"] = JsonNode.Parse("""[{"id":"101","type":"content"}]"""));
        Reject("an incompatible launcher package", doc => doc["incompatibleWorkshopIds"] = JsonNode.Parse("""["201"]"""));
        Reject("a separate releases list", doc => doc["releases"] = new JsonArray());
        Reject("a bug report tag map", doc => doc["bugReportTags"] = new JsonObject());
        Reject("a branch launcher package", doc => doc["branches"]!["beta"]!["injector"] = doc["launcherPackage"]!.DeepClone());
        Reject("a shared ID assigned to another component", doc =>
        {
            var beta = Components(doc, "beta");
            var diagnostics = beta["diagnostics"]!;
            beta.Remove("diagnostics");
            beta["additional"] = diagnostics;
        });
        Reject("a component using the shared launcher ID",
            doc => Components(doc, "beta")["dronecam"]!["workshopId"] = "201");
        Reject("conflicting package versions for a shared ID",
            doc => Components(doc, "beta")["dronecam"]!["version"] = "1.0.2");
        Reject("conflicting DLL digests for a shared ID",
            doc => Components(doc, "beta")["dronecam"]!["dlls"]![0]!["sha256"] = new string('B', 64));
        Reject("conflicting destination directories for a shared ID",
            doc => Components(doc, "beta")["dronecam"]!["dlls"]![0]!["path"] = "bin-exp/wo_dronecam.dll");
        Reject("conflicting publication status for a shared ID",
            doc => Components(doc, "beta")["dronecam"]!["published"] = false);

        RejectBoth("a missing Loader", p => p["core"]!["dlls"]!.AsArray().RemoveAt(0));
        RejectBoth("a Loader owned by another component", p =>
        {
            var coreDlls = p["core"]!["dlls"]!.AsArray();
            var rootLoader = coreDlls[0]!;
            coreDlls.RemoveAt(0);
            p["infrastructure"]!["dlls"]!.AsArray().Add(rootLoader);
        });
        RejectBoth("Core without a component DLL", p => p["core"]!["dlls"]!.AsArray().RemoveAt(1));
        RejectBoth("a nested component DLL",
            p => p["diagnostics"]!["dlls"]![0]!["path"] = "bin/tools/wo_diagnostics.dll");
        RejectBoth("two spellings of a component key", p =>
        {
            var alias = p["diagnostics"]!.DeepClone();
            alias["workshopId"] = "105";
            alias["dlls"]![0]!["path"] = "bin/extra.dll";
            p["CORE"] = alias;
        });
        RejectBoth("the same binary in both component directories",
            p => p["diagnostics"]!["dlls"]![0]!["path"] = "bin-exp/WO_CORE.dll");
        RejectBoth("a duplicate Workshop ID", p => p["diagnostics"]!["workshopId"] = "101");
        RejectBoth("a path escaping the runtime", p => p["dronecam"]!["dlls"]![0]!["path"] = "bin/../wo_core.dll");
        RejectBoth("a published component without a Workshop ID", p => p["dronecam"]!["workshopId"] = "");
        RejectBoth("a published DLL without a digest", p => p["dronecam"]!["dlls"]![0]!["sha256"] = "");
        RejectBoth("a published DLL without a version", p => p["dronecam"]!["dlls"]![0]!["version"] = "");
        RejectBoth("a non-boolean publication flag", p => p["dronecam"]!["published"] = "false");
        RejectBoth("a malformed draft digest", p =>
        {
            p["dronecam"]!["published"] = false;
            p["dronecam"]!["dlls"]![0]!["sha256"] = "partial";
        });
        RejectBoth("an invalid assigned draft ID", p =>
        {
            p["dronecam"]!["published"] = false;
            p["dronecam"]!["workshopId"] = "0";
        });
    }
}
