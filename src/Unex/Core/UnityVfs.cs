using AssetsTools.NET;
using AssetsTools.NET.Extra;

namespace Unex.Core;

/// <summary>
/// Walks bundles and classic serialized files into <see cref="VfsEntry"/> values.
/// V Rising's bundles carry no container paths (spec §3.2), so paths are synthesized:
/// <c>bundles/&lt;guid&gt;/&lt;TypeName&gt;/&lt;m_Name|PathID&gt;</c> and
/// <c>serialized/&lt;fileName&gt;/&lt;TypeName&gt;/&lt;m_Name|PathID&gt;</c>.
/// Not thread-safe: it mounts and unmounts on the provider's shared AssetsManager.
/// </summary>
public static class UnityVfs
{
    /// <summary>
    /// Class-ID to name. Four script-hash class IDs used by V Rising are absent from the
    /// enum (VFXRenderer 73398921, VisualEffect 2083052967, VisualEffectAsset 2058629509,
    /// the ParentConstraint family near 18183606xx), so the numeric fallback is required,
    /// not defensive padding. Harvested from Spike/Scan.cs:286.
    /// </summary>
    public static string TypeName(int classId) =>
        Enum.GetName(typeof(AssetClassID), classId) ?? $"Unknown({classId})";

    /// <summary>Full index, built once per mount and cached on the provider.</summary>
    public static IReadOnlyList<VfsEntry> Index(UnityProvider p, Action<string>? onError = null) =>
        p.CachedEntries ??= Enumerate(p, onError).ToList();

    public static IEnumerable<VfsEntry> Enumerate(UnityProvider p, Action<string>? onError = null)
    {
        foreach (var path in p.BundlePaths)
            foreach (var entry in EnumerateBundle(p, path, onError))
                yield return entry;

        foreach (var path in p.SerializedPaths)
            foreach (var entry in EnumerateSerialized(p, path, onError))
                yield return entry;
    }

    /// <summary>
    /// All objects reachable from one file under a bundle root. The file may be a bare bundle or
    /// an <c>RO3V</c> container holding many, so it expands to zero or more
    /// <see cref="BundleUnit"/>s first; a container contributes one VFS level for the sub-file id
    /// (<c>bundles/&lt;file&gt;/&lt;subId&gt;/…</c>) because its sub-files repeat asset names.
    /// </summary>
    public static List<VfsEntry> EnumerateBundle(
        UnityProvider p, string bundlePath, Action<string>? onError = null)
    {
        var container = Path.GetFileName(bundlePath);
        var entries = new List<VfsEntry>();

        foreach (var unit in BundleSource.Units(bundlePath, onError))
        {
            var vfsRoot = unit.VfsSegment.Length == 0
                ? $"bundles/{container}"
                : $"bundles/{container}/{unit.VfsSegment}";
            ReadUnit(p, unit, vfsRoot, container, entries, onError);
        }

        return entries;
    }

    static void ReadUnit(
        UnityProvider p, BundleUnit unit, string vfsRoot, string container,
        List<VfsEntry> entries, Action<string>? onError)
    {
        var am = p.Manager;

        BundleFileInstance bundle;
        try { bundle = am.LoadBundleFile(unit.Open(), unit.Label, true); }
        catch (Exception ex)
        {
            onError?.Invoke($"{unit.Label}: LOAD {ex.GetType().Name}: {ex.Message}");
            return;
        }

        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var names = bundle.file.GetAllFileNames();
            for (var i = 0; i < names.Count; i++)
            {
                if (!bundle.file.IsAssetsFile(i)) continue;
                AssetsFileInstance inst;
                try { inst = am.LoadAssetsFileFromBundle(bundle, i, false); }
                catch (Exception ex)
                {
                    onError?.Invoke($"{unit.Label}[{i}]: SUB {ex.GetType().Name}: {ex.Message}");
                    continue;
                }
                ReadObjects(am, inst, vfsRoot, container, used, entries, onError);
            }
        }
        catch (Exception ex)
        {
            onError?.Invoke($"{unit.Label}: WALK {ex.GetType().Name}: {ex.Message}");
        }
        finally { am.UnloadBundleFile(bundle); am.UnloadAllAssetsFiles(true); }
    }

    public static List<VfsEntry> EnumerateSerialized(
        UnityProvider p, string filePath, Action<string>? onError = null)
    {
        var container = Path.GetFileName(filePath);
        var am = p.Manager;
        var entries = new List<VfsEntry>();

        AssetsFileInstance inst;
        try { inst = am.LoadAssetsFile(filePath, false); }
        catch (Exception ex)
        {
            onError?.Invoke($"{container}: LOAD {ex.GetType().Name}: {ex.Message}");
            return entries;
        }

        try
        {
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            ReadObjects(am, inst, $"serialized/{container}", container, used, entries, onError);
        }
        catch (Exception ex)
        {
            onError?.Invoke($"{container}: WALK {ex.GetType().Name}: {ex.Message}");
        }
        finally { am.UnloadAssetsFile(inst); }

        return entries;
    }

    static void ReadObjects(
        AssetsManager am, AssetsFileInstance inst, string vfsRoot, string container,
        HashSet<string> used, List<VfsEntry> sink, Action<string>? onError)
    {
        foreach (var info in inst.file.Metadata.AssetInfos)
        {
            var typeName = TypeName(info.TypeId);
            var name = "";
            try
            {
                // AssetReadFlags.None keeps this cheap: no PPtr following, no full deserialize.
                var field = am.GetBaseField(inst, info, AssetReadFlags.None)?["m_Name"];
                if (field != null && !field.IsDummy) name = field.AsString ?? "";
            }
            catch (Exception ex)
            {
                onError?.Invoke(
                    $"{container} pathId={info.PathId} {typeName}: NAME {ex.GetType().Name}: {ex.Message}");
            }

            // '/' inside m_Name would fake a directory level (e.g. the "Core/MapMarker" MonoBehaviours).
            var stem = name.Length > 0 ? name.Replace('/', '_') : info.PathId.ToString();
            var vfsPath = $"{vfsRoot}/{typeName}/{stem}";
            if (!used.Add(vfsPath))
            {
                vfsPath = $"{vfsRoot}/{typeName}/{stem}#{info.PathId}";
                used.Add(vfsPath);
            }
            sink.Add(new VfsEntry(vfsPath, container, info.PathId, info.TypeId, typeName, name));
        }
    }
}
