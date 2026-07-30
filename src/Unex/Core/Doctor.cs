using AssetsTools.NET.Extra;

namespace Unex.Core;

public sealed record Expectations(
    int? BundleCount, int? SubFileFailures, string[] KnownSubFileFailures,
    int? ClassCount, string? UnityVersion,
    string? TextureVfsPath, int? TextureWidth, int? TextureHeight, string? TextureFormat)
{
    /// <summary>V Rising 1.1.13 (spec §3). Any other profile gets observation-only checks.</summary>
    public static readonly Expectations VRising = new(
        BundleCount: 4409,
        SubFileFailures: 2,
        KnownSubFileFailures:
        [
            "cd2465acddb8e6fbb7a6f02f03c1dc84[1]",
            "4f9f7c3b640c0c6591399854c598c670[1]",
        ],
        ClassCount: 321,
        UnityVersion: "2022.3.58f1",
        TextureVfsPath: "bundles/3f4a8cafb88ce4502e1f2cacf8444118/Texture2D/ZoneMap_Wilderness_VRisingWorld",
        TextureWidth: 6080,
        TextureHeight: 6080,
        TextureFormat: "DXT1");

    public static readonly Expectations Unknown = new(
        null, null, [], null, null, null, null, null, null);

    public static Expectations For(string profileName) =>
        profileName.Equals("vrising", StringComparison.OrdinalIgnoreCase) ? VRising : Unknown;
}

public static class Doctor
{
    public static int Run(UnityProvider p, bool quick, TextWriter output)
    {
        var expected = Expectations.For(p.ProfileName);
        var failures = new List<string>();

        void Check(string name, bool ok, string detail)
        {
            output.WriteLine($"[{(ok ? "PASS" : "FAIL")}] {name,-26} {detail}");
            if (!ok) failures.Add(name);
        }
        void Info(string name, string detail) => output.WriteLine($"[info] {name,-26} {detail}");

        output.WriteLine($"profile:  {p.ProfileName}");
        output.WriteLine($"dataDir:  {p.Profile.DataDir}");
        output.WriteLine($"unity:    {p.UnityVersion}");
        output.WriteLine();

        // --- 1. the v3/ trap (spec §3.1) -------------------------------------------------
        var sibling = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(p.Profile.DataDir))!, "v3");
        if (Directory.Exists(sibling))
            output.WriteLine(
                $"[WARN] v3 trap                   '{sibling}' exists. That is a SECOND, OLDER " +
                "complete game install with its own ContentArchives and EntityScenes. " +
                "It must never be walked as part of this version.");
        else
            Info("v3 trap", "no sibling v3/ directory");

        // --- 2. unity version ------------------------------------------------------------
        if (expected.UnityVersion is { } wantedVersion)
            Check("unity version", p.UnityVersion == wantedVersion,
                $"{p.UnityVersion} (expected {wantedVersion})");

        // --- 3. class database -----------------------------------------------------------
        var classCount = p.Manager.ClassDatabase?.Classes.Count ?? 0;
        if (expected.ClassCount is { } wantedClasses)
            Check("class database", classCount == wantedClasses,
                $"{classCount} classes resolved for {p.UnityVersion} (expected {wantedClasses})");
        else
            Info("class database", $"{classCount} classes resolved for {p.UnityVersion}");

        // --- 4. bundle mount + TypeTree --------------------------------------------------
        var bundlePaths = quick ? p.BundlePaths.Take(200).ToList() : p.BundlePaths;
        int loaded = 0, subFiles = 0, typeTreeOn = 0, assetBundleObjects = 0;
        var subFailures = new List<string>();

        foreach (var bundlePath in bundlePaths)
        {
            var container = Path.GetFileName(bundlePath);
            BundleFileInstance bundle;
            try { bundle = p.Manager.LoadBundleFile(bundlePath, true); loaded++; }
            catch (Exception ex) { subFailures.Add($"{container} LOAD {ex.GetType().Name}"); continue; }
            try
            {
                var names = bundle.file.GetAllFileNames();
                for (var i = 0; i < names.Count; i++)
                {
                    if (!bundle.file.IsAssetsFile(i)) continue;
                    AssetsFileInstance inst;
                    try { inst = p.Manager.LoadAssetsFileFromBundle(bundle, i, false); }
                    catch { subFailures.Add($"{container}[{i}]"); continue; }
                    subFiles++;
                    if (inst.file.Metadata.TypeTreeEnabled) typeTreeOn++;
                    assetBundleObjects +=
                        inst.file.Metadata.GetAssetsOfType(AssetClassID.AssetBundle).Count;
                }
            }
            finally { p.Manager.UnloadBundleFile(bundle); p.Manager.UnloadAllAssetsFiles(true); }
        }

        if (!quick && expected.BundleCount is { } wantedBundles)
            Check("bundle count", bundlePaths.Count == wantedBundles,
                $"{bundlePaths.Count} bundles (expected {wantedBundles})");
        else
            Info("bundle count", $"{bundlePaths.Count} bundles{(quick ? " (--quick sample)" : "")}");

        Check("bundles load", loaded == bundlePaths.Count,
            $"{loaded}/{bundlePaths.Count} loaded");

        if (!quick && expected.SubFileFailures is { } wantedFailures)
        {
            var unexpected = subFailures
                .Where(f => !expected.KnownSubFileFailures.Any(
                    known => f.StartsWith(known, StringComparison.OrdinalIgnoreCase)))
                .ToList();
            Check("sub-file failures",
                subFailures.Count == wantedFailures && unexpected.Count == 0,
                $"{subFailures.Count} (expected exactly {wantedFailures} known: " +
                $"{string.Join(", ", expected.KnownSubFileFailures)})" +
                (unexpected.Count > 0 ? $" - UNEXPECTED: {string.Join(", ", unexpected.Take(5))}" : ""));
        }
        else
        {
            Info("sub-file failures", $"{subFailures.Count}{(quick ? " (--quick sample)" : "")}");
        }

        Check("TypeTree in bundles", subFiles > 0 && typeTreeOn == subFiles,
            $"TypeTreeEnabled on {typeTreeOn}/{subFiles} bundle sub-files (expected all)");
        Check("no AssetBundle objects", assetBundleObjects == 0,
            $"{assetBundleObjects} class-142 objects found (expected 0; identity is " +
            "(bundleGuid, PathID, m_Name))");

        // --- 5. TypeTree is stripped in the classic files ---------------------------------
        var classicStripped = 0;
        foreach (var serializedPath in p.SerializedPaths)
        {
            var inst = p.Manager.LoadAssetsFile(serializedPath, false);
            try { if (!inst.file.Metadata.TypeTreeEnabled) classicStripped++; }
            finally { p.Manager.UnloadAssetsFile(inst); }
        }
        Check("TypeTree in classic files", classicStripped == p.SerializedPaths.Count,
            $"TypeTreeEnabled false on {classicStripped}/{p.SerializedPaths.Count} " +
            "classic files (expected all - they are stripped)");

        // --- 6. texture decode -----------------------------------------------------------
        if (expected.TextureVfsPath is { } texturePath)
        {
            try
            {
                var entry = AssetOps.Resolve(p, texturePath);
                var temp = Path.Combine(Path.GetTempPath(), $"unex-doctor-{Guid.NewGuid():N}.png");
                var info = TextureExport.SavePng(p, entry, temp);
                var ok = info.PngBytes > 0
                         && info.Width == expected.TextureWidth
                         && info.Height == expected.TextureHeight
                         && info.Format == expected.TextureFormat;
                Check("texture decode", ok,
                    $"{info.Name} {info.Width}x{info.Height} {info.Format} png={info.PngBytes:N0} B " +
                    $"(expected {expected.TextureWidth}x{expected.TextureHeight} " +
                    $"{expected.TextureFormat}, non-zero)");
                File.Delete(temp);
            }
            catch (Exception ex)
            {
                Check("texture decode", false, $"{ex.GetType().Name}: {ex.Message}");
            }
        }

        output.WriteLine();
        output.WriteLine(failures.Count == 0
            ? "doctor: OK"
            : $"doctor: {failures.Count} check(s) failed: {string.Join(", ", failures)}");
        return failures.Count == 0 ? 0 : 1;
    }
}
