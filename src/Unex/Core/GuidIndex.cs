using System.Text.Json;

namespace Unex.Core;

public sealed record ArchiveGraph(
    Dictionary<string, List<string>> Dependencies,
    int ArchiveCount, int FileCount, int ObjectCount, int DependencyCount);

public static class GuidIndex
{
    public const string DependencyFileName = "archive_dependencies.txt";

    public static string? TryFindDependencyFile(IEnumerable<string> bundleRoots) =>
        bundleRoots.Select(root => Path.Combine(root, DependencyFileName)).FirstOrDefault(File.Exists);

    /// <summary>
    /// Parses the inter-bundle dependency manifest. Line shapes (indentation is informational
    /// only, so the parser trims and matches on the prefix):
    /// <c>Archive: &lt;guid&gt;</c>, tab <c>File: &lt;guid&gt;</c>,
    /// two tabs <c>Object: &lt;guid&gt;:&lt;localId&gt;</c>, two tabs <c>Dependency: &lt;guid&gt;</c>.
    /// </summary>
    public static ArchiveGraph ParseDependencies(string path)
    {
        if (!File.Exists(path)) throw new UnexException($"dependency manifest not found: {path}");

        var dependencies = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        string? current = null;
        int archives = 0, files = 0, objects = 0, deps = 0;

        foreach (var raw in File.ReadLines(path))
        {
            var line = raw.Trim();
            if (line.Length == 0) continue;

            if (Take(line, "Archive:", out var archive))
            {
                current = archive;
                archives++;
                if (!dependencies.ContainsKey(archive)) dependencies[archive] = [];
            }
            else if (Take(line, "File:", out _)) files++;
            else if (Take(line, "Object:", out _)) objects++;
            else if (Take(line, "Dependency:", out var dependency))
            {
                if (current is null)
                    throw new UnexException(
                        $"{path}: 'Dependency: {dependency}' appears before any 'Archive:' line.");
                dependencies[current].Add(dependency);
                deps++;
            }
            // unknown line kinds are ignored: the manifest is allowed to grow new records
        }

        return new ArchiveGraph(dependencies, archives, files, objects, deps);
    }

    static bool Take(string line, string prefix, out string value)
    {
        if (line.StartsWith(prefix, StringComparison.Ordinal))
        {
            value = line[prefix.Length..].Trim();
            return true;
        }
        value = "";
        return false;
    }
}

/// <summary>
/// Streams guid-index.json. One object is written per export as it is produced, so peak
/// memory stays flat across a full 489,455-object sweep.
/// </summary>
public sealed class GuidIndexWriter : IDisposable
{
    readonly FileStream _stream;
    readonly Utf8JsonWriter _writer;
    int _count;

    public GuidIndexWriter(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        _stream = File.Create(path);
        _writer = new Utf8JsonWriter(_stream, new JsonWriterOptions { Indented = false });
        _writer.WriteStartObject();
        _writer.WriteStartArray("objects");
    }

    public void Add(VfsEntry entry, string outputPath)
    {
        var isBundle = entry.VfsPath.StartsWith("bundles/", StringComparison.Ordinal);
        _writer.WriteStartObject();
        _writer.WriteString("vfsPath", entry.VfsPath);
        if (isBundle) _writer.WriteString("bundleGuid", entry.Container);
        else _writer.WriteNull("bundleGuid");
        _writer.WriteString("container", entry.Container);
        _writer.WriteNumber("pathId", entry.PathId);
        _writer.WriteString("name", entry.Name);
        _writer.WriteNumber("classId", entry.ClassId);
        _writer.WriteString("typeName", entry.TypeName);
        _writer.WriteString("outputPath", outputPath.Replace('\\', '/'));
        _writer.WriteEndObject();
        if (++_count % 4096 == 0) _writer.Flush();
    }

    public void Finish(ArchiveGraph? graph)
    {
        _writer.WriteEndArray();
        _writer.WriteNumber("objectCount", _count);

        if (graph is not null)
        {
            _writer.WriteStartObject("archiveDependencies");
            _writer.WriteNumber("archiveCount", graph.ArchiveCount);
            _writer.WriteNumber("fileCount", graph.FileCount);
            _writer.WriteNumber("objectCount", graph.ObjectCount);
            _writer.WriteNumber("dependencyCount", graph.DependencyCount);
            _writer.WriteStartObject("edges");
            foreach (var (archive, deps) in graph.Dependencies.OrderBy(k => k.Key, StringComparer.Ordinal))
            {
                _writer.WriteStartArray(archive);
                foreach (var dep in deps) _writer.WriteStringValue(dep);
                _writer.WriteEndArray();
            }
            _writer.WriteEndObject();
            _writer.WriteEndObject();
        }

        _writer.WriteEndObject();
        _writer.Flush();
    }

    public void Dispose() { _writer.Dispose(); _stream.Dispose(); }
}
