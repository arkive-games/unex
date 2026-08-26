using System.Text.Json;
using System.Text.Json.Serialization;

namespace Unex.Config;

public sealed class Profile
{
    public string DataDir { get; set; } = "";
    public List<string> BundleRoots { get; set; } = [];

    /// <summary>
    /// File-name suffixes that mark a bundle under <see cref="BundleRoots"/>. Empty (the default)
    /// keeps the V Rising rule of "extensionless files only". Ragnarok Online 3 names every
    /// bundle <c>&lt;hash&gt;.bundle</c>, so it sets <c>[".bundle"]</c>; matching on the suffix
    /// rather than the extension also lets a game's localized variants
    /// (<c>&lt;hash&gt;.bundle.korean</c>) be opted into explicitly.
    /// </summary>
    public List<string> BundleSuffixes { get; set; } = [];
    public List<string> SerializedFiles { get; set; } = [];
    public string? EntityScenesDir { get; set; }
    public string? UnityVersion { get; set; }
    public string? ClassDatabase { get; set; }
    public string? PrefabNames { get; set; }
    public string OutputDir { get; set; } = "";
    public List<string> ExportRoots { get; set; } = [];

    string Resolve(string relative) =>
        Path.GetFullPath(Path.IsPathRooted(relative) ? relative : Path.Combine(DataDir, relative));

    [JsonIgnore]
    public List<string> ResolvedBundleRoots => BundleRoots.Select(Resolve).ToList();

    [JsonIgnore]
    public List<string> ResolvedSerializedFiles => SerializedFiles.Select(Resolve).ToList();

    [JsonIgnore]
    public string? ResolvedEntityScenesDir =>
        EntityScenesDir is null ? null : Resolve(EntityScenesDir);
}

public sealed class ProfilesConfig
{
    public Dictionary<string, Profile> Profiles { get; set; } = [];

    static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public static ProfilesConfig Load(string path)
    {
        if (!File.Exists(path))
            throw new UnexException($"profiles file not found: {path}");

        ProfilesConfig? cfg;
        try
        {
            cfg = JsonSerializer.Deserialize<ProfilesConfig>(File.ReadAllText(path), Options);
        }
        catch (JsonException ex)
        {
            throw new UnexException($"invalid JSON in {path}: {ex.Message}");
        }

        if (cfg is null || cfg.Profiles.Count == 0)
            throw new UnexException($"no profiles defined in {path}");

        return cfg;
    }

    /// <summary>--config &gt; UNEX_PROFILES &gt; ./profiles.json &gt; exe directory.</summary>
    public static ProfilesConfig Resolve(string? explicitPath)
    {
        foreach (var candidate in Candidates(explicitPath))
            if (candidate is not null && File.Exists(candidate))
                return Load(candidate);

        throw new UnexException(
            "no profiles.json found. Tried --config, UNEX_PROFILES, ./profiles.json, " +
            "and the executable directory. Copy profiles.example.json to profiles.json.");
    }

    static IEnumerable<string?> Candidates(string? explicitPath)
    {
        yield return explicitPath;
        yield return Environment.GetEnvironmentVariable("UNEX_PROFILES");
        yield return Path.Combine(Directory.GetCurrentDirectory(), "profiles.json");
        yield return Path.Combine(AppContext.BaseDirectory, "profiles.json");
    }

    public Profile Get(string name)
    {
        if (Profiles.TryGetValue(name, out var p)) return p;
        throw new UnexException(
            $"unknown profile '{name}'. Available: {string.Join(", ", Profiles.Keys.Order())}");
    }
}
