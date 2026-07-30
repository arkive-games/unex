using System.ComponentModel;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Server;
using Unex.Config;
using Unex.Core;

namespace Unex.Mcp;

[McpServerToolType]
public sealed class UnexMcpTools(ProfilesConfig config, ProviderManager providers)
{
    [McpServerTool(Name = "profiles"), Description("List configured game profiles (use these names as the 'profile' argument of every other tool).")]
    public string Profiles() =>
        new JsonArray([.. config.Profiles.OrderBy(p => p.Key, StringComparer.Ordinal)
            .Select(p => (JsonNode)new JsonObject
            {
                ["name"] = p.Key,
                ["dataDir"] = p.Value.DataDir,
                ["outputDir"] = p.Value.OutputDir,
            })]).ToJsonString();

    [McpServerTool(Name = "list_dir"), Description("List children of a virtual Unity asset directory. Roots: bundles/, serialized/. Directories end with '/'.")]
    public string ListDir(
        [Description("Game profile name")] string profile,
        [Description("Virtual directory path; empty string for the root")] string path = "")
    {
        var provider = providers.Get(profile);
        return string.Join("\n",
            VfsQuery.ListDir(UnityVfs.Index(provider), path).Order(StringComparer.Ordinal));
    }

    [McpServerTool(Name = "search_paths"), Description("Search all virtual asset paths of a game (case-insensitive substring, or regex).")]
    public string SearchPaths(
        [Description("Game profile name")] string profile,
        [Description("Substring or regex pattern")] string pattern,
        [Description("Interpret pattern as regex")] bool regex = false,
        [Description("Max matches returned")] int limit = 200)
    {
        var provider = providers.Get(profile);
        var hits = VfsQuery.Search(UnityVfs.Index(provider), pattern, regex, limit).ToList();
        return $"matches shown: {hits.Count}\n" +
               string.Join("\n", hits.Select(h => $"{h.VfsPath}\t{h.TypeName}\tpathId={h.PathId}"));
    }

    [McpServerTool(Name = "preview_asset"), Description("Serialize one Unity object's fields to JSON (truncated beyond maxBytes).")]
    public string PreviewAsset(
        [Description("Game profile name")] string profile,
        [Description("Virtual asset path, e.g. bundles/<guid>/MonoBehaviour/<name>")] string asset,
        [Description("Truncate JSON beyond this many characters")] int maxBytes = 100_000) // lower than the CLI's 200k: tool results land in an agent's context window
    {
        var provider = providers.Get(profile);
        return AssetOps.Preview(provider, AssetOps.Resolve(provider, asset), maxBytes);
    }

    [McpServerTool(Name = "preview_texture"), Description("Decode a Texture2D/Sprite/Cubemap to a PNG file on disk and return the file path (read the file to view it).")]
    public string PreviewTexture(
        [Description("Game profile name")] string profile,
        [Description("Virtual asset path of the texture")] string asset,
        [Description("PNG output file path; default: a temp file")] string? outPath = null)
    {
        var provider = providers.Get(profile);
        var entry = AssetOps.Resolve(provider, asset);
        // the default name encodes the full VFS path so same-named textures cannot clobber
        outPath ??= Path.Combine(Path.GetTempPath(), "unex", entry.VfsPath.Replace('/', '_') + ".png");
        var info = TextureExport.SavePng(provider, entry, outPath);
        return $"{info.Name} {info.Width}x{info.Height} {info.Format} " +
               $"png={info.PngBytes:N0} B -> {info.OutPath}";
    }

    [McpServerTool(Name = "export_assets"), Description("Batch export to the profile's outputDir (type-first JSON/PNG tree plus guid-index.json). With no 'only', exports the profile's configured exportRoots.")]
    public string ExportAssets(
        [Description("Game profile name")] string profile,
        [Description("Optional list of virtual path prefixes to restrict the export")] string[]? only = null)
    {
        var provider = providers.Get(profile);
        var summary = ExportRunner.Run(provider, only);
        var errors = summary.Errors.Count == 0
            ? ""
            : $"\nerrors ({summary.Errors.Count}):\n" + string.Join("\n", summary.Errors.Take(20));
        return $"exported {summary.Packages} packages, {summary.Textures} textures, " +
               $"{summary.RawFiles} raw files, {summary.Skipped} skipped -> " +
               $"{provider.Profile.OutputDir}{errors}";
    }
}

public static class McpHost
{
    public static async Task<int> RunAsync(ProfilesConfig config)
    {
        var builder = Host.CreateApplicationBuilder();
        // stdout carries the MCP protocol - all logging must go to stderr
        builder.Logging.AddConsole(o => o.LogToStandardErrorThreshold = LogLevel.Trace);
        builder.Services.AddSingleton(config);
        builder.Services.AddSingleton<ProviderManager>();
        builder.Services.AddMcpServer()
            .WithStdioServerTransport()
            .WithTools<UnexMcpTools>();
        await builder.Build().RunAsync();
        return 0;
    }
}
