using System.Collections.Immutable;

namespace WorldOverhaul.Injector;

internal static class StableBetaBranchTests
{
    internal static void Run()
    {
        string root = Path.Combine(Path.GetTempPath(), "wo-stable-beta-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            void Check(bool success, string detail)
            {
                if (!success) throw new IOException("Stable/Beta sync: " + detail);
            }
            var content = new WorkshopRules(
                ImmutableDictionary<ulong, RequiredWorkshopType>.Empty.Add(500, RequiredWorkshopType.Content),
                ImmutableHashSet<ulong>.Empty);
            var published = StableBetaFeedTests.Release() with { WorkshopRules = content };
            var drafts = StableBetaFeedTests.Release(withDrafts: true) with { WorkshopRules = content };
            string registry = Path.Combine(root, "wo_packages.ini");
            File.WriteAllText(registry, "[component.core]\nbinary=bin/wo_core.dll\nenabled=1\n" +
                "[component.local]\nbinary=bin/local.dll\nenabled=1\n");
            byte[] originalRegistry = File.ReadAllBytes(registry);
            var config = InjectorConfiguration.LoadOrCreate(root);
            foreach (string branch in new[] { "stable", "beta" })
            {
                config.SelectBranch(branch);
                config.SaveBranchRules(published);
                config = InjectorConfiguration.LoadOrCreate(root);
                var settings = config.Settings;
                Check(settings.ReleaseBranch == branch && settings.RequiredWorkshopIds.SetEquals(new ulong[] { 101, 102, 103, 104, 500 }),
                    "published component and content requirements on " + branch);
                Check(settings.RetiredWorkshopIds.Count == 0 && settings.RetiredInjectorWorkshopIds.Count == 0 &&
                    settings.InjectorWorkshopId == 201, "shared component and launcher subscriptions on " + branch);
                Check(settings.BranchDlls.Length == 5 && settings.ComponentVersions.Count == 4,
                    "published DLL metadata after restart on " + branch);

                byte[] before = File.ReadAllBytes(config.FilePath);
                try
                {
                    config.SaveBranchRules(drafts);
                    throw new Exception("Player preparation accepted an unpublished package on " + branch);
                }
                catch (InvalidDataException) { }
                Check(File.ReadAllBytes(config.FilePath).SequenceEqual(before),
                    "unavailable branch changed the saved Workshop requirements on " + branch);
            }

            // The assigned but unpublished infrastructure item was previously a requirement.
            // Development refresh must avoid scheduling its removal as well as a fresh subscription.
            File.WriteAllText(config.FilePath, File.ReadAllText(config.FilePath).Replace("is_dev=0", "is_dev=1"));
            config = InjectorConfiguration.LoadOrCreate(root);
            config.SaveBranchRules(drafts);
            config = InjectorConfiguration.LoadOrCreate(root);
            var dev = config.Settings;
            Check(dev.IsDev && dev.RequiredWorkshopMods.TryGetValue(500, out var itemType) && itemType == RequiredWorkshopType.Content,
                "development refresh lost the content requirement");
            Check(!dev.RequiredWorkshopIds.Contains(0) && !dev.RequiredWorkshopIds.Contains(102) &&
                !dev.RetiredWorkshopIds.Contains(102) && !dev.ComponentVersions.ContainsKey(102) &&
                !dev.BranchDlls.Any(d => d.WorkshopId == 0 || d.WorkshopId == 102),
                "development refresh retained an unpublished component as a Workshop operation");
            Check(File.ReadAllBytes(registry).SequenceEqual(originalRegistry),
                "feed sync changed the local component registry");

            var otherBranch = StableBetaFeedTests.Document();
            var other = otherBranch["branches"]!["stable"]!["components"]!["diagnostics"]!;
            other["workshopId"] = "999";
            other["published"] = false;
            otherBranch["requiredWorkshopIds"] = System.Text.Json.JsonSerializer.SerializeToNode(new[]{new { id="999",type="content" }});
            byte[] saved = File.ReadAllBytes(config.FilePath);
            try
            {
                var conflict = InjectorVersionFeed.Parse(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(otherBranch));
                config.SaveBranchRules(conflict);
                throw new Exception("Development sync accepted another channel's unpublished package as required content.");
            }
            catch (InvalidDataException) { }
            Check(File.ReadAllBytes(config.FilePath).SequenceEqual(saved),"A conflicting content feed changed Workshop requirements.");
        }
        finally { Directory.Delete(root, true); }
    }
}
