using Unex.Core;
using Xunit;

namespace Unex.Tests;

public class OutputPathsTests
{
    [Fact]
    public void Extension_is_chosen_by_type()
    {
        Assert.Equal(".png", OutputPaths.ExtensionFor("Texture2D"));
        Assert.Equal(".png", OutputPaths.ExtensionFor("Sprite"));
        Assert.Equal(".json", OutputPaths.ExtensionFor("MonoBehaviour"));
        Assert.Equal(".json", OutputPaths.ExtensionFor("GameObject"));
    }

    [Fact]
    public void First_use_of_a_name_is_unqualified()
    {
        var alloc = new OutputPaths();
        var e = new VfsEntry("x", "aaaa1111bbbb", 5L, 28, "Texture2D", "MapIcon_Player");
        Assert.Equal("Texture2D/MapIcon_Player.png", alloc.Allocate(e));
    }

    [Fact]
    public void Second_use_is_qualified_with_the_container_prefix()
    {
        var alloc = new OutputPaths();
        var a = new VfsEntry("x", "aaaa1111bbbb", 5L, 28, "Texture2D", "MapIcon_Player");
        var b = new VfsEntry("y", "cccc2222dddd", 6L, 28, "Texture2D", "MapIcon_Player");

        Assert.Equal("Texture2D/MapIcon_Player.png", alloc.Allocate(a));
        Assert.Equal("Texture2D/MapIcon_Player_cccc2222.png", alloc.Allocate(b));
    }

    [Fact]
    public void Third_collision_within_one_container_adds_the_path_id()
    {
        var alloc = new OutputPaths();
        var a = new VfsEntry("x", "aaaa1111bbbb", 5L, 28, "Texture2D", "Dup");
        var b = new VfsEntry("y", "cccc2222dddd", 6L, 28, "Texture2D", "Dup");
        var c = new VfsEntry("z", "cccc2222dddd", 7L, 28, "Texture2D", "Dup");

        Assert.Equal("Texture2D/Dup.png", alloc.Allocate(a));
        Assert.Equal("Texture2D/Dup_cccc2222.png", alloc.Allocate(b));
        Assert.Equal("Texture2D/Dup_cccc2222_7.png", alloc.Allocate(c));
    }

    [Fact]
    public void Same_name_in_different_types_does_not_collide()
    {
        var alloc = new OutputPaths();
        var tex = new VfsEntry("x", "aaaa1111bbbb", 5L, 28, "Texture2D", "MapIcon_Player");
        var spr = new VfsEntry("y", "aaaa1111bbbb", 6L, 213, "Sprite", "MapIcon_Player");

        Assert.Equal("Texture2D/MapIcon_Player.png", alloc.Allocate(tex));
        Assert.Equal("Sprite/MapIcon_Player.png", alloc.Allocate(spr));
    }

    [Fact]
    public void Invalid_filename_characters_are_replaced()
    {
        var alloc = new OutputPaths();
        var e = new VfsEntry("x", "aaaa1111bbbb", 5L, 28, "Texture2D", "a/b:c*d?");
        var got = alloc.Allocate(e);

        Assert.StartsWith("Texture2D/", got);
        Assert.EndsWith(".png", got);
        Assert.DoesNotContain(':', got);
        Assert.DoesNotContain('*', got);
        Assert.DoesNotContain('?', got);
        Assert.Equal(1, got.Count(c => c == '/'));
    }

    [Fact]
    public void Unnamed_objects_fall_back_to_the_path_id()
    {
        var alloc = new OutputPaths();
        var e = new VfsEntry("x", "aaaa1111bbbb", 4242L, 4, "Transform", "");
        Assert.Equal("Transform/4242.json", alloc.Allocate(e));
    }
}
