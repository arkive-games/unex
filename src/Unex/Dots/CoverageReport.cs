using System.Text.Json.Nodes;

namespace Unex.Dots;

public sealed record EntitiesFileReport(
    string FileName, long Bytes, int FileVersion,
    int NodeCount, int TypeCount, int ArchetypeCount, int EntityCount,
    int ArchetypeBytesConsumed, int ArchetypeBytesAvailable,
    string? Skipped);

public sealed record CoverageSummary(
    int FilesSeen, int FilesParsed, int FilesSkipped,
    int DistinctTypeHashes, int TypeHashesBoundToNames,
    int TotalEntities, int TotalArchetypes,
    int TypeIndexFlagBits, int FlaggedTypeRefs,
    List<EntitiesFileReport> Files,
    Dictionary<string, int> SkipReasons,
    Dictionary<string, string> NodeKindHashes,
    List<string> Unresolved);

public static class CoverageReport
{
    /// <summary>The six children of WorldNodeType, in file order (spec §3.10).</summary>
    public static readonly string[] NodeKindsInOrder =
    [
        "ArchetypesNodeType",
        "BlobAssetsNodeType",
        "SharedAndManagedComponentsNodeType",
        "EnabledBitsNodeType",
        "ChunksNodeType",
        "BufferDataNodeType",
    ];

    /// <summary>
    /// Tier 1 is structural only. Everything named here is detected and reported, never
    /// guessed (spec §6).
    /// </summary>
    public static readonly string[] TierOneUnresolved =
    [
        "component type names (StableTypeHash -> ProjectM.* requires IL2CPP metadata; tier 2)",
        "blittable component values in 16 KiB chunks (tier 3)",
        "dynamic buffers (BufferDataNode heap)",
        "BlobAssetReference targets",
        "shared components",
        "managed components",
        "Entity reference remapping",
    ];

    public static CoverageSummary Run(string entityScenesDir, Action<string>? log = null)
    {
        if (!Directory.Exists(entityScenesDir))
            throw new UnexException($"entityScenesDir not found: {entityScenesDir}");

        var files = Directory.EnumerateFiles(entityScenesDir, "*.entities", SearchOption.AllDirectories)
            .Order(StringComparer.OrdinalIgnoreCase).ToList();

        var reports = new List<EntitiesFileReport>();
        var skipReasons = new Dictionary<string, int>(StringComparer.Ordinal);
        var nodeKindHashes = new Dictionary<string, string>(StringComparer.Ordinal);
        var allHashes = new HashSet<ulong>();
        int parsed = 0, totalEntities = 0, totalArchetypes = 0, done = 0;
        int typeIndexFlagBits = 0, flaggedTypeRefs = 0;

        foreach (var path in files)
        {
            var fileName = Path.GetFileName(path);
            var length = new FileInfo(path).Length;
            try
            {
                var bytes = File.ReadAllBytes(path);
                var contents = DotsFile.Parse(bytes, fileName);

                if (contents.Roots.Count != 1)
                    throw new UnexException($"expected 1 root node, found {contents.Roots.Count}");
                var root = contents.Roots[0];
                if (root.Children.Count != NodeKindsInOrder.Length)
                    throw new UnexException(
                        $"expected {NodeKindsInOrder.Length} children under the world node, " +
                        $"found {root.Children.Count}");

                for (var i = 0; i < NodeKindsInOrder.Length; i++)
                {
                    var kind = NodeKindsInOrder[i];
                    var hash = root.Children[i].NodeTypeHash.ToString("x16");
                    if (nodeKindHashes.TryGetValue(kind, out var known) && known != hash)
                        throw new UnexException(
                            $"{kind} hash {hash} disagrees with {known} seen in earlier files");
                    nodeKindHashes[kind] = hash;
                }

                var archetypeNode = root.Children[0];
                var table = ArchetypeTable.Read(
                    DotsFile.NodeData(bytes, contents.Header, archetypeNode), fileName);
                foreach (var hash in table.TypeHashes) allHashes.Add(hash);

                reports.Add(new EntitiesFileReport(
                    fileName, length, contents.Header.FileVersion,
                    DotsFile.Flatten(root).Count(),
                    table.TypeHashes.Length, table.Archetypes.Count, table.TotalEntities,
                    table.BytesConsumed, table.BytesAvailable, null));

                parsed++;
                totalEntities += table.TotalEntities;
                totalArchetypes += table.Archetypes.Count;
                typeIndexFlagBits |= table.TypeIndexFlagBits;
                flaggedTypeRefs += table.FlaggedTypeRefs;
            }
            catch (Exception ex)
            {
                var reason = ex is UnexException ? ex.Message : $"{ex.GetType().Name}: {ex.Message}";
                skipReasons[reason] = skipReasons.GetValueOrDefault(reason) + 1;
                reports.Add(new EntitiesFileReport(fileName, length, 0, 0, 0, 0, 0, 0, 0, reason));
            }

            if (++done % 200 == 0) log?.Invoke($"coverage: {done}/{files.Count} files");
        }

        return new CoverageSummary(
            FilesSeen: files.Count,
            FilesParsed: parsed,
            FilesSkipped: files.Count - parsed,
            DistinctTypeHashes: allHashes.Count,
            TypeHashesBoundToNames: 0, // tier 2 is not implemented; reported honestly as 0
            TotalEntities: totalEntities,
            TotalArchetypes: totalArchetypes,
            TypeIndexFlagBits: typeIndexFlagBits,
            FlaggedTypeRefs: flaggedTypeRefs,
            Files: reports,
            SkipReasons: skipReasons,
            NodeKindHashes: nodeKindHashes,
            Unresolved: [.. TierOneUnresolved]);
    }

    public static void Write(CoverageSummary summary, string path, IEnumerable<EntityHeader> headers)
    {
        var json = new JsonObject
        {
            ["tier"] = 1,
            ["filesSeen"] = summary.FilesSeen,
            ["filesParsed"] = summary.FilesParsed,
            ["filesSkipped"] = summary.FilesSkipped,
            ["distinctTypeHashes"] = summary.DistinctTypeHashes,
            ["typeHashesBoundToNames"] = summary.TypeHashesBoundToNames,
            ["totalArchetypes"] = summary.TotalArchetypes,
            ["totalEntities"] = summary.TotalEntities,
            // Undecoded at tier 1: the low bits of a stored TypeIndex address this file's hash
            // table, the high bits are Unity property flags whose meaning is version-specific.
            ["typeIndexFlagBits"] = $"0x{summary.TypeIndexFlagBits:x8}",
            ["flaggedTypeRefs"] = summary.FlaggedTypeRefs,
            ["nodeKindHashes"] = new JsonObject(
                summary.NodeKindHashes.Select(kv => KeyValuePair.Create(kv.Key, (JsonNode?)JsonValue.Create(kv.Value)))),
            ["unresolved"] = new JsonArray([.. summary.Unresolved.Select(u => (JsonNode)JsonValue.Create(u))]),
            ["skipReasons"] = new JsonObject(
                summary.SkipReasons.Select(kv => KeyValuePair.Create(kv.Key, (JsonNode?)JsonValue.Create(kv.Value)))),
            ["subScenes"] = new JsonArray([.. headers.Select(h => (JsonNode)new JsonObject
            {
                ["file"] = h.FileName,
                ["sceneName"] = h.SceneName,
                ["sceneNameSource"] = h.SceneNameSource,
                ["embeddedFileVersion"] = h.Embedded?.FileVersion,
            })]),
            ["files"] = new JsonArray([.. summary.Files.Select(f => (JsonNode)new JsonObject
            {
                ["file"] = f.FileName,
                ["bytes"] = f.Bytes,
                ["fileVersion"] = f.FileVersion,
                ["nodes"] = f.NodeCount,
                ["types"] = f.TypeCount,
                ["archetypes"] = f.ArchetypeCount,
                ["entities"] = f.EntityCount,
                ["archetypeBytesConsumed"] = f.ArchetypeBytesConsumed,
                ["archetypeBytesAvailable"] = f.ArchetypeBytesAvailable,
                ["skipped"] = f.Skipped,
            })]),
        };

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        File.WriteAllText(path, json.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
    }
}
