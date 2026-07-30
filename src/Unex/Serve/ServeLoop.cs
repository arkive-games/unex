using System.Text.Json.Nodes;
using Unex.Config;
using Unex.Core;

namespace Unex.Serve;

/// <summary>stdin/stdout JSON-lines server over all configured profiles, with lazy mounts.</summary>
public sealed class ServeLoop(ProfilesConfig config)
{
    readonly ProviderManager _providers = new(config);
    bool _shutdown;

    public int Run(TextReader input, TextWriter output)
    {
        var handler = new RequestHandler(Execute);
        output.WriteLine("""{"ok":true,"result":"unex serve ready - one JSON request per line"}""");
        output.Flush();
        while (!_shutdown && input.ReadLine() is { } line)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            output.WriteLine(handler.Handle(line));
            output.Flush();
        }
        _providers.Dispose();
        return 0;
    }

    JsonNode? Execute(string cmd, string? profileName, JsonNode? args)
    {
        if (cmd == "shutdown") { _shutdown = true; return JsonValue.Create("bye"); }
        if (cmd == "profiles")
            return new JsonArray([.. config.Profiles.Keys.Order()
                .Select(k => (JsonNode)JsonValue.Create(k))]);

        if (profileName is null) throw new UnexException($"Command '{cmd}' requires 'profile'.");
        var provider = _providers.Get(profileName);

        return cmd switch
        {
            "list" => new JsonArray([.. VfsQuery
                .ListDir(UnityVfs.Index(provider), Str(args, "path") ?? "")
                .Order(StringComparer.Ordinal)
                .Select(c => (JsonNode)JsonValue.Create(c))]),

            "search" => new JsonArray([.. VfsQuery.Search(
                    UnityVfs.Index(provider),
                    Str(args, "pattern") ?? throw new UnexException("'pattern' required"),
                    args?["regex"]?.GetValue<bool>() ?? false,
                    Int(args, "limit") ?? 200)
                .Select(e => (JsonNode)new JsonObject
                {
                    ["vfsPath"] = e.VfsPath,
                    ["container"] = e.Container,
                    ["pathId"] = e.PathId,
                    ["classId"] = e.ClassId,
                    ["typeName"] = e.TypeName,
                    ["name"] = e.Name,
                })]),

            "preview" => JsonValue.Create(AssetOps.Preview(provider,
                AssetOps.Resolve(provider, Str(args, "asset") ?? throw new UnexException("'asset' required")),
                Int(args, "maxBytes") ?? 200_000)),

            "preview-texture" => TextureNode(provider, args),

            "export" => ExportNode(provider, args),

            _ => throw new UnexException(
                $"Unknown command '{cmd}'. Commands: profiles, list, search, preview, " +
                "preview-texture, export, shutdown."),
        };
    }

    static JsonNode TextureNode(UnityProvider provider, JsonNode? args)
    {
        var entry = AssetOps.Resolve(provider,
            Str(args, "asset") ?? throw new UnexException("'asset' required"));
        var outPath = Str(args, "out") ?? throw new UnexException("'out' required");
        var info = TextureExport.SavePng(provider, entry, outPath);
        return new JsonObject
        {
            ["name"] = info.Name,
            ["width"] = info.Width,
            ["height"] = info.Height,
            ["format"] = info.Format,
            ["rawBytes"] = info.RawBytes,
            ["pngBytes"] = info.PngBytes,
            ["outPath"] = info.OutPath,
        };
    }

    static JsonNode ExportNode(UnityProvider provider, JsonNode? args)
    {
        var only = args?["only"] is JsonArray arr
            ? arr.Select(n => n!.GetValue<string>()).ToList()
            : null;
        var summary = ExportRunner.Run(provider, only);
        return new JsonObject
        {
            ["packages"] = summary.Packages,
            ["textures"] = summary.Textures,
            ["rawFiles"] = summary.RawFiles,
            ["skipped"] = summary.Skipped,
            ["errorCount"] = summary.Errors.Count,
            ["errors"] = new JsonArray([.. summary.Errors.Take(50)
                .Select(e => (JsonNode)JsonValue.Create(e))]),
        };
    }

    static string? Str(JsonNode? args, string key) => args?[key]?.GetValue<string>();
    static int? Int(JsonNode? args, string key) => args?[key]?.GetValue<int>();
}
