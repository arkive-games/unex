using Unex.Core;
using Xunit;

namespace Unex.Tests;

public class VfsQueryTests
{
    static readonly VfsEntry[] Sample =
    [
        new("bundles/aaaa1111/Texture2D/MapIcon_Player", "aaaa1111", 5L, 28, "Texture2D", "MapIcon_Player"),
        new("bundles/aaaa1111/Sprite/MapIcon_Player",    "aaaa1111", 6L, 213, "Sprite", "MapIcon_Player"),
        new("bundles/bbbb2222/Texture2D/MiniMapMask",    "bbbb2222", 7L, 28, "Texture2D", "MiniMapMask"),
        new("bundles/bbbb2222/Transform/12345",          "bbbb2222", 12345L, 4, "Transform", ""),
        new("serialized/resources.assets/Texture2D/MapIcon_PlayerCastle",
            "resources.assets", 9L, 28, "Texture2D", "MapIcon_PlayerCastle"),
    ];

    [Fact]
    public void List_returns_immediate_children_of_a_directory()
    {
        var children = VfsQuery.ListDir(Sample, "bundles/aaaa1111").ToList();
        Assert.Equal(["Sprite/", "Texture2D/"], children.Order().ToList());
    }

    [Fact]
    public void List_at_root_returns_top_level_roots()
    {
        var children = VfsQuery.ListDir(Sample, "").ToList();
        Assert.Equal(["bundles/", "serialized/"], children.Order().ToList());
    }

    [Fact]
    public void Search_substring_is_case_insensitive()
    {
        var hits = VfsQuery.Search(Sample, "mapicon", regex: false, limit: 100).ToList();
        Assert.Equal(3, hits.Count);
    }

    [Fact]
    public void Search_regex_matches_the_full_vfs_path()
    {
        var hits = VfsQuery.Search(Sample, @"^bundles/.*/Texture2D/", regex: true, limit: 100).ToList();
        Assert.Equal(2, hits.Count);
    }

    [Fact]
    public void Search_respects_the_limit()
    {
        var hits = VfsQuery.Search(Sample, "", regex: false, limit: 2).ToList();
        Assert.Equal(2, hits.Count);
    }

    [Fact]
    public void Invalid_regex_throws_a_clean_error()
    {
        Assert.Throws<UnexException>(() => VfsQuery.Search(Sample, "([", regex: true, limit: 10).ToList());
    }
}
