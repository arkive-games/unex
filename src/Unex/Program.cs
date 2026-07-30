using System.CommandLine;
using Unex.Config;
using Unex.Core;

namespace Unex;

public static class Program
{
    static readonly Option<string?> ConfigOption = new("--config")
    {
        Description = "Path to profiles.json (default: UNEX_PROFILES env, ./profiles.json, exe dir)",
        Recursive = true,
    };

    static readonly Option<string> ProfileOption = new("--profile")
    {
        Description = "Game profile name from profiles.json",
        Required = true,
    };

    public static int Main(string[] args)
    {
        var root = new RootCommand("unex - Unity asset export and exploration tool");
        root.Options.Add(ConfigOption);
        root.Subcommands.Add(BuildDoctorCommand());
        root.Subcommands.Add(BuildListCommand());
        root.Subcommands.Add(BuildSearchCommand());
        root.Subcommands.Add(BuildPreviewCommand());
        root.Subcommands.Add(BuildPreviewTextureCommand());
        root.Subcommands.Add(BuildExportCommand());
        root.Subcommands.Add(BuildCoverageCommand());
        root.Subcommands.Add(BuildServeCommand());
        root.Subcommands.Add(BuildMcpCommand());
        return root.Parse(args).Invoke();
    }

    static int Run(Func<int> action)
    {
        try { return action(); }
        catch (UnexException e) { Console.Error.WriteLine($"error: {e.Message}"); return 1; }
        catch (Exception e)
        {
            Console.Error.WriteLine($"unexpected error: {e.GetType().Name}: {e.Message}");
            return 1;
        }
    }

    static void Warn(string message) => Console.Error.WriteLine($"unex: {message}");

    static Command BuildDoctorCommand()
    {
        var quickOption = new Option<bool>("--quick")
        {
            Description = "Sample 200 bundles instead of all of them (skips the count assertions)",
        };
        var command = new Command("doctor", "Verify a profile against the measured Phase 0 facts");
        command.Options.Add(ProfileOption);
        command.Options.Add(quickOption);
        command.SetAction(parse => Run(() =>
        {
            var config = ProfilesConfig.Resolve(parse.GetValue(ConfigOption));
            using var providers = new ProviderManager(config);
            var provider = providers.Get(parse.GetValue(ProfileOption)!);
            return Doctor.Run(provider, parse.GetValue(quickOption), Console.Out);
        }));
        return command;
    }

    static Command BuildListCommand()
    {
        var pathArg = new Argument<string>("path")
        {
            Description = "VFS directory ('' = root)",
            DefaultValueFactory = _ => "",
        };
        var command = new Command("list", "List children of a VFS directory");
        command.Options.Add(ProfileOption);
        command.Arguments.Add(pathArg);
        command.SetAction(parse => Run(() =>
        {
            var config = ProfilesConfig.Resolve(parse.GetValue(ConfigOption));
            using var providers = new ProviderManager(config);
            var provider = providers.Get(parse.GetValue(ProfileOption)!);
            var index = UnityVfs.Index(provider, Warn);
            foreach (var child in VfsQuery.ListDir(index, parse.GetValue(pathArg)!).Order(StringComparer.Ordinal))
                Console.WriteLine(child);
            return 0;
        }));
        return command;
    }

    static Command BuildSearchCommand()
    {
        var patternArg = new Argument<string>("pattern")
        {
            Description = "Substring (default) or regex with --regex",
        };
        var regexOption = new Option<bool>("--regex") { Description = "Treat pattern as a regex" };
        var limitOption = new Option<int>("--limit")
        {
            Description = "Max results to print",
            DefaultValueFactory = _ => 200,
        };
        var command = new Command("search", "Search all VFS paths");
        command.Options.Add(ProfileOption);
        command.Options.Add(regexOption);
        command.Options.Add(limitOption);
        command.Arguments.Add(patternArg);
        command.SetAction(parse => Run(() =>
        {
            var config = ProfilesConfig.Resolve(parse.GetValue(ConfigOption));
            using var providers = new ProviderManager(config);
            var provider = providers.Get(parse.GetValue(ProfileOption)!);
            var index = UnityVfs.Index(provider, Warn);
            var hits = VfsQuery.Search(index, parse.GetValue(patternArg)!,
                parse.GetValue(regexOption), parse.GetValue(limitOption)).ToList();
            foreach (var hit in hits)
                Console.WriteLine($"{hit.VfsPath}\t{hit.TypeName}\tpathId={hit.PathId}");
            Console.Error.WriteLine($"({hits.Count} shown)");
            return 0;
        }));
        return command;
    }

    static Command BuildPreviewCommand()
    {
        var assetArg = new Argument<string>("asset") { Description = "VFS path of the object" };
        var maxBytesOption = new Option<int>("--max-bytes")
        {
            Description = "Truncate JSON beyond this size",
            DefaultValueFactory = _ => 200_000,
        };
        var command = new Command("preview", "Serialize one object's fields to JSON on stdout");
        command.Options.Add(ProfileOption);
        command.Options.Add(maxBytesOption);
        command.Arguments.Add(assetArg);
        command.SetAction(parse => Run(() =>
        {
            var config = ProfilesConfig.Resolve(parse.GetValue(ConfigOption));
            using var providers = new ProviderManager(config);
            var provider = providers.Get(parse.GetValue(ProfileOption)!);
            var entry = AssetOps.Resolve(provider, parse.GetValue(assetArg)!, Warn);
            Console.WriteLine(AssetOps.Preview(provider, entry, parse.GetValue(maxBytesOption)));
            return 0;
        }));
        return command;
    }

    static Command BuildPreviewTextureCommand()
    {
        var assetArg = new Argument<string>("asset") { Description = "VFS path of a Texture2D/Sprite/Cubemap" };
        var outOption = new Option<string>("--out") { Description = "PNG output file path", Required = true };
        var command = new Command("preview-texture", "Decode one texture to a PNG file");
        command.Options.Add(ProfileOption);
        command.Options.Add(outOption);
        command.Arguments.Add(assetArg);
        command.SetAction(parse => Run(() =>
        {
            var config = ProfilesConfig.Resolve(parse.GetValue(ConfigOption));
            using var providers = new ProviderManager(config);
            var provider = providers.Get(parse.GetValue(ProfileOption)!);
            var entry = AssetOps.Resolve(provider, parse.GetValue(assetArg)!, Warn);
            var info = TextureExport.SavePng(provider, entry, parse.GetValue(outOption)!);
            Console.WriteLine(
                $"{info.Name}  {info.Width}x{info.Height}  {info.Format}  " +
                $"raw={info.RawBytes:N0}  png={info.PngBytes:N0}  -> {info.OutPath}");
            return 0;
        }));
        return command;
    }

    static Command BuildExportCommand()
    {
        var onlyOption = new Option<string[]>("--only")
        {
            Description = "Export only these VFS prefixes (default: the profile's exportRoots)",
            AllowMultipleArgumentsPerToken = true,
        };
        var command = new Command("export", "Batch export to the profile's outputDir");
        command.Options.Add(ProfileOption);
        command.Options.Add(onlyOption);
        command.SetAction(parse => Run(() =>
        {
            var config = ProfilesConfig.Resolve(parse.GetValue(ConfigOption));
            using var providers = new ProviderManager(config);
            var provider = providers.Get(parse.GetValue(ProfileOption)!);
            var summary = ExportRunner.Run(provider, parse.GetValue(onlyOption), Warn);
            Console.WriteLine(
                $"exported: {summary.Packages} packages, {summary.Textures} textures, " +
                $"{summary.RawFiles} raw files ({summary.Skipped} unnamed/filtered skipped) " +
                $"-> {provider.Profile.OutputDir}");
            if (summary.Errors.Count > 0)
            {
                Console.Error.WriteLine($"{summary.Errors.Count} objects failed:");
                foreach (var error in summary.Errors.Take(20)) Console.Error.WriteLine($"  {error}");
                if (summary.Errors.Count > 20)
                    Console.Error.WriteLine($"  ... and {summary.Errors.Count - 20} more");
            }
            return 0; // partial failures are normal for a full tree; doctor is the health gate
        }));
        return command;
    }

    static Command BuildServeCommand()
    {
        var command = new Command("serve",
            "JSON-lines request/response server on stdin/stdout (all profiles, lazy mounts)");
        command.SetAction(parse => Run(() =>
            new Serve.ServeLoop(ProfilesConfig.Resolve(parse.GetValue(ConfigOption)))
                .Run(Console.In, Console.Out)));
        return command;
    }

    static Command BuildCoverageCommand()
    {
        var fileOption = new Option<string?>("--file")
        {
            Description = "Report on a single .entities file name instead of the whole directory",
        };
        var command = new Command("coverage",
            "Survey DOTS .entities files and write _coverage.json (tier 1: structure only)");
        command.Options.Add(ProfileOption);
        command.Options.Add(fileOption);
        command.SetAction(parse => Run(() =>
        {
            var config = ProfilesConfig.Resolve(parse.GetValue(ConfigOption));
            var profile = config.Get(parse.GetValue(ProfileOption)!);
            var scenesDir = profile.ResolvedEntityScenesDir
                ?? throw new UnexException("profile has no entityScenesDir set.");

            var single = parse.GetValue(fileOption);
            if (single is not null)
            {
                var path = Path.Combine(scenesDir, single);
                if (!File.Exists(path)) throw new UnexException($"not found: {path}");
                var bytes = File.ReadAllBytes(path);
                var contents = Dots.DotsFile.Parse(bytes, single);
                var table = Dots.ArchetypeTable.Read(
                    Dots.DotsFile.NodeData(bytes, contents.Header, contents.Roots[0].Children[0]), single);
                Console.WriteLine(
                    $"{single}: fileVersion={contents.Header.FileVersion} " +
                    $"types={table.TypeHashes.Length} archetypes={table.Archetypes.Count} " +
                    $"entities={table.TotalEntities} " +
                    $"archetypeBytes={table.BytesConsumed}/{table.BytesAvailable}");
                return 0;
            }

            var summary = Dots.CoverageReport.Run(scenesDir, Warn);
            var headers = Directory
                .EnumerateFiles(scenesDir, "*.entityheader", SearchOption.AllDirectories)
                .Order(StringComparer.OrdinalIgnoreCase)
                .Select(Dots.EntityHeaderFile.ParseFile)
                .ToList();

            var outPath = Path.Combine(profile.OutputDir, "EntityScenes", "_coverage.json");
            Dots.CoverageReport.Write(summary, outPath, headers);

            Console.WriteLine(
                $"coverage: {summary.FilesParsed}/{summary.FilesSeen} .entities parsed, " +
                $"{summary.DistinctTypeHashes} distinct type hashes " +
                $"({summary.TypeHashesBoundToNames} bound to names), " +
                $"{summary.TotalArchetypes} archetypes, {summary.TotalEntities} entities, " +
                $"{headers.Count} subscene headers -> {outPath}");
            if (summary.FilesSkipped > 0)
            {
                Console.Error.WriteLine($"{summary.FilesSkipped} file(s) skipped:");
                foreach (var (reason, count) in summary.SkipReasons.OrderByDescending(k => k.Value).Take(10))
                    Console.Error.WriteLine($"  {count,5}x {reason}");
            }
            return 0;
        }));
        return command;
    }

    static Command BuildMcpCommand()
    {
        var command = new Command("mcp",
            "MCP stdio server exposing list/search/preview/export tools for all profiles");
        command.SetAction((parse, cancellationToken) =>
        {
            try
            {
                return Mcp.McpHost.RunAsync(ProfilesConfig.Resolve(parse.GetValue(ConfigOption)));
            }
            catch (UnexException e)
            {
                Console.Error.WriteLine($"error: {e.Message}");
                return Task.FromResult(1);
            }
        });
        return command;
    }
}
