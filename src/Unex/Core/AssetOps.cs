using System.Text.Json;
using System.Text.Json.Nodes;
using AssetsTools.NET;
using AssetsTools.NET.Extra;

namespace Unex.Core;

public static class AssetOps
{
    // Shared with the export path so preview and export agree, including on non-finite floats.
    static readonly JsonSerializerOptions Indented = FieldJson.IndentedSerializerOptions;

    /// <summary>
    /// VFS path -> VfsEntry. Walks only the container named in the path (segment 2), so this
    /// costs one bundle load, not a full sweep.
    /// </summary>
    public static VfsEntry Resolve(UnityProvider p, string vfsPath, Action<string>? onError = null)
    {
        var normalized = vfsPath.Replace('\\', '/').Trim('/');
        var segments = normalized.Split('/');
        if (segments.Length < 3)
            throw new UnexException(
                $"'{vfsPath}' is not an object path. Expected " +
                "bundles/<guid>/<TypeName>/<name> or serialized/<fileName>/<TypeName>/<name>.");

        var candidates = segments[0] switch
        {
            "bundles" => UnityVfs.EnumerateBundle(p, ContainerPath(p.BundlePaths, segments[1], "bundle"), onError),
            "serialized" => UnityVfs.EnumerateSerialized(p, ContainerPath(p.SerializedPaths, segments[1], "serialized file"), onError),
            _ => throw new UnexException($"unknown VFS root '{segments[0]}'. Roots: bundles, serialized."),
        };

        var exact = candidates
            .Where(e => string.Equals(e.VfsPath, normalized, StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (exact.Count == 1) return exact[0];

        // Tolerate a missing type segment: "bundles/<guid>/<name>" also resolves when unique.
        var tail = "/" + segments[^1];
        var loose = candidates
            .Where(e => e.VfsPath.EndsWith(tail, StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (loose.Count == 1) return loose[0];

        if (loose.Count > 1)
            throw new UnexException(
                $"'{vfsPath}' is ambiguous ({loose.Count} matches). Candidates:\n  " +
                string.Join("\n  ", loose.Take(10).Select(e => e.VfsPath)));

        throw new UnexException(
            $"'{vfsPath}' not found in {segments[1]} ({candidates.Count} objects). " +
            "Use 'unex search' to find the exact VFS path.");
    }

    static string ContainerPath(List<string> known, string container, string kind) =>
        known.FirstOrDefault(x => string.Equals(Path.GetFileName(x), container, StringComparison.OrdinalIgnoreCase))
        ?? throw new UnexException($"no {kind} named '{container}' is mounted for this profile.");

    /// <summary>
    /// Re-opens the container that owns <paramref name="entry"/> and runs the callback with the
    /// loaded file, the object's info, and the owning bundle (null for classic files, which
    /// stream their pixels from a sibling .resS instead).
    /// </summary>
    public static T WithLoadedBundle<T>(
        UnityProvider p, VfsEntry entry,
        Func<AssetsFileInstance, AssetFileInfo, BundleFileInstance?, T> body)
    {
        var am = p.Manager;
        var bundlePath = p.BundlePaths.FirstOrDefault(
            x => string.Equals(Path.GetFileName(x), entry.Container, StringComparison.OrdinalIgnoreCase));

        if (bundlePath is not null)
        {
            var bundle = am.LoadBundleFile(bundlePath, true);
            try
            {
                var names = bundle.file.GetAllFileNames();
                for (var i = 0; i < names.Count; i++)
                {
                    if (!bundle.file.IsAssetsFile(i)) continue;
                    var inst = am.LoadAssetsFileFromBundle(bundle, i, false);
                    var info = inst.file.Metadata.GetAssetInfo(entry.PathId);
                    if (info is null) continue;
                    return body(inst, info, bundle);
                }
                throw new UnexException(
                    $"pathId {entry.PathId} is not in bundle {entry.Container} (stale VFS path?)");
            }
            finally { am.UnloadBundleFile(bundle); am.UnloadAllAssetsFiles(true); }
        }

        var serializedPath = p.SerializedPaths.FirstOrDefault(
                x => string.Equals(Path.GetFileName(x), entry.Container, StringComparison.OrdinalIgnoreCase))
            ?? throw new UnexException($"container '{entry.Container}' is not mounted for this profile.");

        var serializedInst = am.LoadAssetsFile(serializedPath, false);
        try
        {
            var info = serializedInst.file.Metadata.GetAssetInfo(entry.PathId)
                ?? throw new UnexException($"pathId {entry.PathId} is not in {entry.Container}");
            return body(serializedInst, info, null);
        }
        finally { am.UnloadAssetsFile(serializedInst); }
    }

    public static string Preview(UnityProvider p, VfsEntry entry, int maxBytes)
    {
        var json = WithLoadedBundle(p, entry, (inst, info, _) =>
        {
            var baseField = p.Manager.GetBaseField(inst, info)
                ?? throw new UnexException(
                    $"{entry.VfsPath}: no type template for class {entry.ClassId} " +
                    $"({entry.TypeName}); the class database may not cover this Unity version.");
            return new JsonObject
            {
                ["vfsPath"] = entry.VfsPath,
                ["container"] = entry.Container,
                ["pathId"] = entry.PathId,
                ["classId"] = entry.ClassId,
                ["typeName"] = entry.TypeName,
                ["name"] = entry.Name,
                ["fields"] = FieldJson.ToJson(baseField),
            }.ToJsonString(Indented);
        });

        return json.Length <= maxBytes
            ? json
            : json[..maxBytes] + $"\n... truncated at {maxBytes} chars (raise --max-bytes)";
    }
}
