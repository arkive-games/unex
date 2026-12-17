using Unex.Config;
using Unex.Core;
using Xunit;

namespace Unex.Tests;

public class BundlePathTests
{
    static string MakeTree(params string[] fileNames)
    {
        var dir = Path.Combine(Path.GetTempPath(), $"unex-{Guid.NewGuid():N}", "ContentArchives");
        Directory.CreateDirectory(dir);
        foreach (var name in fileNames) File.WriteAllText(Path.Combine(dir, name), "x");
        return dir;
    }

    [Fact]
    public void Manifests_and_extensioned_files_are_skipped()
    {
        var dir = MakeTree(
            "cd2465acddb8e6fbb7a6f02f03c1dc84",
            "4f9f7c3b640c0c6591399854c598c670",
            "archive_dependencies.txt",
            "archive_dependencies.bin",
            "something.resS");

        var profile = new Profile { DataDir = Path.GetDirectoryName(dir)!, BundleRoots = ["ContentArchives"] };
        var got = ProviderManager.EnumerateBundlePaths(profile).Select(Path.GetFileName).Order().ToList();

        Assert.Equal(["4f9f7c3b640c0c6591399854c598c670", "cd2465acddb8e6fbb7a6f02f03c1dc84"], got);
        Directory.Delete(Path.GetDirectoryName(dir)!, true);
    }

    [Fact]
    public void Bundle_suffixes_select_extensioned_files_instead()
    {
        // Ragnarok Online 3 names every bundle <hash>.bundle, so the extensionless rule that
        // suits V Rising would select nothing at all.
        var dir = MakeTree(
            "10167438674d1d06.bundle",
            "104ad487b5db7b27.bundle",
            "9309a799437dc3d.bundle.korean",
            "ro3.manifest",
            "assetmeta.data",
            "extensionless");

        var profile = new Profile
        {
            DataDir = Path.GetDirectoryName(dir)!,
            BundleRoots = ["ContentArchives"],
            BundleSuffixes = [".bundle"],
        };
        var got = ProviderManager.EnumerateBundlePaths(profile).Select(Path.GetFileName).Order().ToList();

        Assert.Equal(["10167438674d1d06.bundle", "104ad487b5db7b27.bundle"], got);
        Directory.Delete(Path.GetDirectoryName(dir)!, true);
    }

    [Fact]
    public void Missing_bundle_root_throws()
    {
        var profile = new Profile { DataDir = "Z:/absent", BundleRoots = ["ContentArchives"] };
        Assert.Throws<UnexException>(() => ProviderManager.EnumerateBundlePaths(profile).ToList());
    }
}
