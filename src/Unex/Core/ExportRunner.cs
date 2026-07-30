using System.Text;
using AssetsTools.NET;
using AssetsTools.NET.Extra;

namespace Unex.Core;

public sealed record ExportSummary(
    int Packages, int Textures, int RawFiles, int Skipped, List<string> Errors);

public static class ExportRunner
{
    public static ExportSummary Run(
        UnityProvider p, IReadOnlyList<string>? only, Action<string>? log = null)
    {
        var profile = p.Profile;
        var roots = only is { Count: > 0 } ? only : profile.ExportRoots;
        if (string.IsNullOrEmpty(profile.OutputDir))
            throw new UnexException($"profile '{p.ProfileName}': outputDir is not set.");

        if (roots.Any(r => r.TrimEnd('/').Equals("entities", StringComparison.OrdinalIgnoreCase)))
            log?.Invoke("root 'entities' is produced by the DOTS pipeline; run 'unex coverage' for it");

        Directory.CreateDirectory(profile.OutputDir);
        var paths = new OutputPaths();
        var errors = new List<string>();
        int packages = 0, textures = 0, rawFiles = 0, skipped = 0;

        using var index = new GuidIndexWriter(Path.Combine(profile.OutputDir, "guid-index.json"));

        foreach (var bundlePath in p.BundlePaths)
        {
            var vfsRoot = $"bundles/{Path.GetFileName(bundlePath)}";
            if (!Selected(vfsRoot, roots)) continue;
            ExportBundle(p, bundlePath, roots, paths, index, errors, log,
                ref packages, ref textures, ref rawFiles, ref skipped);
        }

        foreach (var serializedPath in p.SerializedPaths)
        {
            var vfsRoot = $"serialized/{Path.GetFileName(serializedPath)}";
            if (!Selected(vfsRoot, roots)) continue;
            ExportSerialized(p, serializedPath, roots, paths, index, errors, log,
                ref packages, ref textures, ref rawFiles, ref skipped);
        }

        var graph = GuidIndex.TryFindDependencyFile(profile.ResolvedBundleRoots) is { } manifest
            ? GuidIndex.ParseDependencies(manifest)
            : null;
        index.Finish(graph);

        return new ExportSummary(packages, textures, rawFiles, skipped, errors);
    }

    /// <summary>
    /// Prefix match in both directions, so <c>--only bundles</c> selects every bundle and
    /// <c>--only bundles/&lt;guid&gt;/Texture2D</c> selects just that bundle (then filters its
    /// objects by the full VFS path).
    /// </summary>
    static bool Selected(string vfsRoot, IReadOnlyList<string> roots)
    {
        if (roots.Count == 0) return true;
        foreach (var raw in roots)
        {
            var root = raw.Replace('\\', '/').Trim('/');
            if (root.Length == 0) return true;
            if (root.StartsWith(vfsRoot, StringComparison.OrdinalIgnoreCase)) return true;
            if (vfsRoot.StartsWith(root, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    static bool SelectedEntry(string vfsPath, IReadOnlyList<string> roots)
    {
        if (roots.Count == 0) return true;
        foreach (var raw in roots)
        {
            var root = raw.Replace('\\', '/').Trim('/');
            if (root.Length == 0) return true;
            if (vfsPath.StartsWith(root, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    static void ExportBundle(
        UnityProvider p, string bundlePath, IReadOnlyList<string> roots, OutputPaths paths,
        GuidIndexWriter index, List<string> errors, Action<string>? log,
        ref int packages, ref int textures, ref int rawFiles, ref int skipped)
    {
        var am = p.Manager;
        var container = Path.GetFileName(bundlePath);
        BundleFileInstance bundle;
        try { bundle = am.LoadBundleFile(bundlePath, true); }
        catch (Exception ex) { errors.Add($"{container}: LOAD {ex.GetType().Name}: {ex.Message}"); return; }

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
                    errors.Add($"{container}[{i}]: SUB {ex.GetType().Name}: {ex.Message}");
                    continue;
                }
                ExportObjects(p, inst, bundle, $"bundles/{container}", container, roots, paths,
                    index, errors, ref packages, ref textures, ref rawFiles, ref skipped);
            }
        }
        catch (Exception ex) { errors.Add($"{container}: WALK {ex.GetType().Name}: {ex.Message}"); }
        finally { am.UnloadBundleFile(bundle); am.UnloadAllAssetsFiles(true); }
    }

    static void ExportSerialized(
        UnityProvider p, string filePath, IReadOnlyList<string> roots, OutputPaths paths,
        GuidIndexWriter index, List<string> errors, Action<string>? log,
        ref int packages, ref int textures, ref int rawFiles, ref int skipped)
    {
        var am = p.Manager;
        var container = Path.GetFileName(filePath);
        AssetsFileInstance inst;
        try { inst = am.LoadAssetsFile(filePath, false); }
        catch (Exception ex) { errors.Add($"{container}: LOAD {ex.GetType().Name}: {ex.Message}"); return; }

        try
        {
            ExportObjects(p, inst, null, $"serialized/{container}", container, roots, paths,
                index, errors, ref packages, ref textures, ref rawFiles, ref skipped);
        }
        catch (Exception ex) { errors.Add($"{container}: WALK {ex.GetType().Name}: {ex.Message}"); }
        finally { am.UnloadAssetsFile(inst); }
    }

    static void ExportObjects(
        UnityProvider p, AssetsFileInstance inst, BundleFileInstance? bundle,
        string vfsRoot, string container, IReadOnlyList<string> roots, OutputPaths paths,
        GuidIndexWriter index, List<string> errors,
        ref int packages, ref int textures, ref int rawFiles, ref int skipped)
    {
        var am = p.Manager;
        var outputDir = p.Profile.OutputDir;

        foreach (var info in inst.file.Metadata.AssetInfos)
        {
            var typeName = UnityVfs.TypeName(info.TypeId);
            var name = "";
            try
            {
                var field = am.GetBaseField(inst, info, AssetReadFlags.None)?["m_Name"];
                if (field != null && !field.IsDummy) name = field.AsString ?? "";
            }
            catch { /* naming failures are non-fatal; the object exports under its PathID */ }

            // Spec §5.1: a tree of ~313,000 numerically-named files serves nobody.
            if (name.Length == 0) { skipped++; continue; }

            var vfsPath = $"{vfsRoot}/{typeName}/{name.Replace('/', '_')}";
            if (!SelectedEntry(vfsPath, roots)) { skipped++; continue; }

            var entry = new VfsEntry(vfsPath, container, info.PathId, info.TypeId, typeName, name);
            string relative;
            try { relative = paths.Allocate(entry); }
            catch (Exception ex) { errors.Add($"{vfsPath}: {ex.Message}"); continue; }
            var absolute = Path.Combine(outputDir, relative);

            try
            {
                if (TextureExport.IsTextureType(typeName))
                {
                    TextureExport.WritePng(am, inst, info, bundle, absolute, vfsPath);
                    textures++;
                }
                else if (typeName == "TextAsset")
                {
                    var baseField = am.GetBaseField(inst, info)
                        ?? throw new UnexException("no type template");
                    var script = baseField["m_Script"];
                    var bytes = script != null && !script.IsDummy
                        ? Encoding.UTF8.GetBytes(script.AsString ?? "")
                        : [];
                    Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(absolute))!);
                    File.WriteAllBytes(absolute, bytes);
                    rawFiles++;
                }
                else
                {
                    var baseField = am.GetBaseField(inst, info)
                        ?? throw new UnexException("no type template");
                    var json = FieldJson.ToJson(baseField)
                        ?.ToJsonString(FieldJson.SerializerOptions) ?? "null";
                    Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(absolute))!);
                    File.WriteAllText(absolute, json);
                    packages++;
                }
                index.Add(entry, relative);
            }
            catch (Exception ex)
            {
                errors.Add($"{vfsPath}: {ex.GetType().Name}: {ex.Message}");
            }
        }
    }
}
