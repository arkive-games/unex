using Unex.Config;
using Unex.Core;
using Xunit;

namespace Unex.Tests;

public class AssetOpsTests
{
    static UnityProvider Empty() => new()
    {
        ProfileName = "t",
        Profile = new Profile(),
        Manager = null!,        // never touched: every case below throws during validation
        UnityVersion = "2022.3.58f1",
        BundlePaths = [],
        SerializedPaths = [],
    };

    [Theory]
    [InlineData("bundles")]
    [InlineData("bundles/abcd")]
    [InlineData("")]
    public void Paths_with_fewer_than_three_segments_are_rejected(string path)
    {
        var ex = Assert.Throws<UnexException>(() => AssetOps.Resolve(Empty(), path));
        Assert.Contains("not an object path", ex.Message);
    }

    [Fact]
    public void Unknown_root_is_rejected_by_name()
    {
        var ex = Assert.Throws<UnexException>(() => AssetOps.Resolve(Empty(), "entities/Foo/0"));
        Assert.Contains("unknown VFS root", ex.Message);
    }

    [Fact]
    public void Unmounted_container_is_reported()
    {
        var ex = Assert.Throws<UnexException>(
            () => AssetOps.Resolve(Empty(), "bundles/deadbeef/Texture2D/Foo"));
        Assert.Contains("deadbeef", ex.Message);
    }
}
