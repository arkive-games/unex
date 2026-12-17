using System.Collections.Concurrent;
using AssetsTools.NET.Extra;
using Unex.Config;

namespace Unex.Core;

/// <summary>One mounted profile: the AssetsManager plus the resolved file lists.</summary>
public sealed class UnityProvider
{
    public required string ProfileName { get; init; }
    public required Profile Profile { get; init; }
    public required AssetsManager Manager { get; init; }
    public required string UnityVersion { get; init; }
    public required List<string> BundlePaths { get; init; }
    public required List<string> SerializedPaths { get; init; }

    /// <summary>
    /// Full VFS index, populated on demand by <c>UnityVfs.Index</c> (Task 7). Building it
    /// walks every bundle (~1 min, ~70 MB for V Rising), so it is cached per mount.
    /// </summary>
    public IReadOnlyList<VfsEntry>? CachedEntries { get; set; }
}

/// <summary>
/// Lazily mounts and caches one AssetsManager per profile. First use costs a class-database
/// load plus a directory scan; later uses hit the cache. A failed mount is evicted so a
/// long-lived serve/mcp process can retry after the user fixes the profile.
/// </summary>
public sealed class ProviderManager(ProfilesConfig config) : IDisposable
{
    readonly ConcurrentDictionary<string, Lazy<UnityProvider>> _providers =
        new(StringComparer.OrdinalIgnoreCase);

    public UnityProvider Get(string profileName)
    {
        var profile = config.Get(profileName); // throws UnexException for unknown names
        var lazy = _providers.GetOrAdd(profileName,
            _ => new Lazy<UnityProvider>(() => Mount(profileName, profile)));
        try
        {
            return lazy.Value;
        }
        catch
        {
            // Lazy caches its exception forever - evict so the next call retries.
            _providers.TryRemove(new KeyValuePair<string, Lazy<UnityProvider>>(profileName, lazy));
            throw;
        }
    }

    /// <summary>
    /// Every candidate bundle file under the profile's bundleRoots. V Rising's bundles are
    /// <b>extensionless</b>, and <c>archive_dependencies.txt</c> / <c>.bin</c> are manifests,
    /// not bundles - they must be skipped by name, never by a failed load attempt (spec §3.9).
    /// A profile that sets <c>bundleSuffixes</c> (Ragnarok Online 3: <c>.bundle</c>) selects by
    /// suffix instead. Either way the result is only a candidate list: what a file actually holds
    /// is settled by <see cref="BundleSource.Units"/> sniffing its magic.
    /// </summary>
    public static IEnumerable<string> EnumerateBundlePaths(Profile profile)
    {
        var suffixes = profile.BundleSuffixes;
        foreach (var root in profile.ResolvedBundleRoots)
        {
            if (!Directory.Exists(root))
                throw new UnexException($"bundle root not found: {root}");

            var paths = Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
                .Order(StringComparer.OrdinalIgnoreCase);
            foreach (var path in paths)
            {
                var name = Path.GetFileName(path);
                if (name.StartsWith("archive_dependencies", StringComparison.OrdinalIgnoreCase)) continue;
                if (suffixes.Count == 0)
                {
                    if (Path.GetExtension(name).Length != 0) continue;
                }
                else if (!suffixes.Any(s => name.EndsWith(s, StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }
                yield return path;
            }
        }
    }

    /// <summary>
    /// Profile field first, otherwise read <c>Metadata.UnityVersion</c> off a real file.
    /// Uses a throwaway manager with no class database loaded - reading the metadata header
    /// needs no type templates (verified in <c>Spike/Sweep.cs</c> Classic, which prints
    /// <c>md.UnityVersion</c>).
    /// </summary>
    public static string DetectUnityVersion(Profile profile, string tpkPath)
    {
        if (!string.IsNullOrEmpty(profile.UnityVersion)) return profile.UnityVersion;

        var probe = new AssetsManager { UseQuickLookup = true };
        probe.LoadClassPackage(tpkPath);
        // Why each candidate was rejected. Silently trying and failing leaves the caller with
        // "could not auto-detect" and nothing to act on, which is the least useful thing this
        // can say when a game turns out to wrap or encrypt its bundles.
        var reasons = new List<string>();
        try
        {
            // Take units, not paths: in RO3's tree most files are HPY assets rather than
            // bundles, so limiting the *paths* scanned could sample nothing loadable at all.
            var units = EnumerateBundlePaths(profile)
                .SelectMany(p => BundleSource.Units(p, m => reasons.Add(m)))
                .Take(8);
            foreach (var unit in units)
            {
                BundleFileInstance bundle;
                try { bundle = probe.LoadBundleFile(unit.Open(), unit.Label, true); }
                catch (Exception ex)
                {
                    reasons.Add($"{unit.Label}: LOAD {ex.GetType().Name}: {ex.Message}");
                    continue;
                }
                try
                {
                    var names = bundle.file.GetAllFileNames();
                    if (names.Count == 0) reasons.Add($"{unit.Label}: bundle holds no files");
                    for (var i = 0; i < names.Count; i++)
                    {
                        if (!bundle.file.IsAssetsFile(i)) continue;
                        var inst = probe.LoadAssetsFileFromBundle(bundle, i, false);
                        var version = inst.file.Metadata.UnityVersion;
                        if (!string.IsNullOrEmpty(version)) return version;
                    }
                }
                catch (Exception ex)
                {
                    // a broken bundle is not a reason to fail detection, but it is worth saying
                    reasons.Add($"{unit.Label}: WALK {ex.GetType().Name}: {ex.Message}");
                }
                finally { probe.UnloadBundleFile(bundle); probe.UnloadAllAssetsFiles(true); }
            }

            foreach (var path in profile.ResolvedSerializedFiles.Where(File.Exists))
            {
                try
                {
                    var inst = probe.LoadAssetsFile(path, false);
                    var version = inst.file.Metadata.UnityVersion;
                    probe.UnloadAssetsFile(inst);
                    if (!string.IsNullOrEmpty(version)) return version;
                }
                catch (Exception ex)
                {
                    reasons.Add($"{Path.GetFileName(path)}: {ex.GetType().Name}: {ex.Message}");
                }
            }
        }
        finally { probe.UnloadAllAssetsFiles(true); }

        if (reasons.Count > 0)
            throw new UnexException(
                "could not auto-detect the Unity version. Set the profile's unityVersion field " +
                "(e.g. \"2022.3.58f1\"). Candidates were rejected because:\n  " +
                string.Join("\n  ", reasons.Take(10)));

        throw new UnexException(
            "could not auto-detect the Unity version from any bundle or serialized file. " +
            "Set the profile's unityVersion field (e.g. \"2022.3.58f1\").");
    }

    static UnityProvider Mount(string name, Profile profile)
    {
        if (!Directory.Exists(profile.DataDir))
            throw new UnexException($"profile '{name}': dataDir not found: {profile.DataDir}");

        var tpk = ClassDatabase.Ensure(profile.ClassDatabase);
        var unityVersion = DetectUnityVersion(profile, tpk);

        var manager = new AssetsManager { UseQuickLookup = true };
        manager.LoadClassPackage(tpk);
        manager.LoadClassDatabaseFromPackage(unityVersion);

        var bundlePaths = EnumerateBundlePaths(profile).ToList();
        var serializedPaths = profile.ResolvedSerializedFiles.Where(File.Exists).ToList();
        if (bundlePaths.Count == 0 && serializedPaths.Count == 0)
            throw new UnexException(
                $"profile '{name}': no bundles under [{string.Join(", ", profile.ResolvedBundleRoots)}] " +
                $"and none of the configured serializedFiles exist under {profile.DataDir}.");

        Console.Error.WriteLine(
            $"unex: mounted '{name}' - unity {unityVersion}, {bundlePaths.Count} bundles, " +
            $"{serializedPaths.Count} serialized files");

        return new UnityProvider
        {
            ProfileName = name,
            Profile = profile,
            Manager = manager,
            UnityVersion = unityVersion,
            BundlePaths = bundlePaths,
            SerializedPaths = serializedPaths,
        };
    }

    public void Dispose()
    {
        foreach (var lazy in _providers.Values)
        {
            if (!lazy.IsValueCreated) continue;
            try { lazy.Value.Manager.UnloadAllAssetsFiles(true); } catch { /* best effort */ }
        }
        _providers.Clear();
    }
}
