using System.Text.Json;
using Unex.Config;
using Xunit;

namespace Unex.Tests;

public class ProfilesConfigTests
{
    static string WriteTemp(string json)
    {
        var path = Path.Combine(Path.GetTempPath(), $"unex-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, json);
        return path;
    }

    [Fact]
    public void Loads_profile_and_resolves_relative_paths_against_dataDir()
    {
        var path = WriteTemp("""
        {
          "profiles": {
            "vrising": {
              "dataDir": "D:/Game/VRising_Data",
              "bundleRoots": ["StreamingAssets/ContentArchives"],
              "serializedFiles": ["resources.assets"],
              "entityScenesDir": "StreamingAssets/EntityScenes",
              "outputDir": "D:/Game/Exports",
              "exportRoots": ["bundles"]
            }
          }
        }
        """);

        var cfg = ProfilesConfig.Load(path);
        var p = cfg.Get("vrising");

        Assert.Equal("D:/Game/VRising_Data", p.DataDir);
        Assert.Equal(Path.GetFullPath("D:/Game/VRising_Data/StreamingAssets/ContentArchives"),
                     p.ResolvedBundleRoots[0]);
        Assert.Equal(Path.GetFullPath("D:/Game/VRising_Data/resources.assets"),
                     p.ResolvedSerializedFiles[0]);
        Assert.Null(p.UnityVersion);
        File.Delete(path);
    }

    [Fact]
    public void Unknown_profile_throws_with_available_names_listed()
    {
        var path = WriteTemp("""
        { "profiles": { "vrising": { "dataDir": "D:/x", "outputDir": "D:/y" } } }
        """);

        var cfg = ProfilesConfig.Load(path);
        var ex = Assert.Throws<UnexException>(() => cfg.Get("nope"));

        Assert.Contains("nope", ex.Message);
        Assert.Contains("vrising", ex.Message);
        File.Delete(path);
    }

    [Fact]
    public void Missing_config_file_throws()
    {
        Assert.Throws<UnexException>(() => ProfilesConfig.Load("Z:/definitely/absent.json"));
    }
}
