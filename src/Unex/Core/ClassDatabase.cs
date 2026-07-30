using System.Security.Cryptography;

namespace Unex.Core;

public static class ClassDatabase
{
    public const string DownloadUrl =
        "https://nightly.link/AssetRipper/Tpk/workflows/type_tree_tpk/master/lz4_file.zip";

    /// <summary>sha256 of the tpk verified during the Phase 0 spike (spec §3.5).</summary>
    public const string KnownSha256 =
        "ada041f006372ec29909e92d708bc4f72e545e04e1fc56fadf2e8f92fa056d3d";

    public static string CachePath() =>
        Path.Combine(AppContext.BaseDirectory, ".unex-cache", "lz4.tpk");

    public static string Sha256Hex(byte[] bytes) =>
        Convert.ToHexStringLower(SHA256.HashData(bytes));

    /// <summary>AssetsTools.NET cannot read the Brotli tpk variant (spec §3.5).</summary>
    public static void EnsureNotBrotli(string path)
    {
        if (Path.GetFileName(path).Contains("brotli", StringComparison.OrdinalIgnoreCase))
            throw new UnexException(
                $"'{path}' looks like the Brotli tpk variant, which AssetsTools.NET cannot read. " +
                "Use the lz4 or lzma variant instead.");
    }

    /// <summary>
    /// Returns a usable tpk path: the profile override if set, otherwise the cached
    /// download (fetching it on first use).
    /// </summary>
    public static string Ensure(string? profileOverride)
    {
        if (!string.IsNullOrEmpty(profileOverride))
        {
            EnsureNotBrotli(profileOverride);
            if (!File.Exists(profileOverride))
                throw new UnexException($"classDatabase not found: {profileOverride}");
            return profileOverride;
        }

        var cached = CachePath();
        if (File.Exists(cached)) return cached;

        Directory.CreateDirectory(Path.GetDirectoryName(cached)!);
        Console.Error.WriteLine($"unex: downloading class database -> {cached}");

        byte[] zipBytes;
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
            zipBytes = http.GetByteArrayAsync(DownloadUrl).GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            throw new UnexException(
                $"failed to download the class database from {DownloadUrl}: {ex.Message}. " +
                "Download it manually and point the profile's classDatabase field at the .tpk.");
        }

        using var zip = new System.IO.Compression.ZipArchive(new MemoryStream(zipBytes));
        var entry = zip.Entries.FirstOrDefault(e => e.Name.EndsWith(".tpk", StringComparison.OrdinalIgnoreCase))
            ?? throw new UnexException($"no .tpk found inside {DownloadUrl}");

        using (var src = entry.Open())
        using (var dst = File.Create(cached))
            src.CopyTo(dst);

        var actual = Sha256Hex(File.ReadAllBytes(cached));
        if (actual != KnownSha256)
            Console.Error.WriteLine(
                $"unex: warning - class database sha256 {actual} differs from the verified " +
                $"{KnownSha256}; upstream published a new build. Proceeding.");

        return cached;
    }
}
