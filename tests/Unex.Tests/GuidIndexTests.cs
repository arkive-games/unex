using Unex.Core;
using Xunit;

namespace Unex.Tests;

public class GuidIndexTests
{
    [Fact]
    public void Dependency_lines_are_attributed_to_the_enclosing_archive()
    {
        var path = Path.Combine(Path.GetTempPath(), $"unex-{Guid.NewGuid():N}.txt");
        File.WriteAllText(path,
            "Archive: aaaa1111\n" +
            "\tFile: aaaa1111\n" +
            "\t\tObject: 11112222333344445555666677778888:5\n" +
            "\t\tDependency: bbbb2222\n" +
            "\t\tDependency: cccc3333\n" +
            "Archive: bbbb2222\n" +
            "\tFile: bbbb2222\n" +
            "\t\tDependency: cccc3333\n");

        var graph = GuidIndex.ParseDependencies(path);

        Assert.Equal(2, graph.ArchiveCount);
        Assert.Equal(2, graph.FileCount);
        Assert.Equal(1, graph.ObjectCount);
        Assert.Equal(3, graph.DependencyCount);
        Assert.Equal(["bbbb2222", "cccc3333"], graph.Dependencies["aaaa1111"]);
        Assert.Equal(["cccc3333"], graph.Dependencies["bbbb2222"]);
        File.Delete(path);
    }

    [Fact]
    public void A_dependency_before_any_archive_is_an_error()
    {
        var path = Path.Combine(Path.GetTempPath(), $"unex-{Guid.NewGuid():N}.txt");
        File.WriteAllText(path, "\t\tDependency: bbbb2222\n");
        var ex = Assert.Throws<UnexException>(() => GuidIndex.ParseDependencies(path));
        Assert.Contains("before any 'Archive:'", ex.Message);
        File.Delete(path);
    }

    [Fact]
    public void Missing_dependency_file_is_reported_as_absent_not_thrown()
    {
        Assert.Null(GuidIndex.TryFindDependencyFile(["Z:/absent"]));
    }
}
