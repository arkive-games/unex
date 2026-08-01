# unex

A headless Unity asset exporter and explorer built on
[AssetsTools.NET](https://github.com/nesrak1/AssetsTools.NET). One binary serves
multiple games through named profiles. It is the Unity counterpart of
[`uex`](https://github.com/arkive-games/uex) (Unreal / CUE4Parse) and
[`gdex`](https://github.com/arkive-games/gdex) (Godot),
feeding the arkive game-wiki pipeline and giving tools (and agents) programmatic
access to Unity game data via a CLI, a JSON-lines `serve` mode, and an `mcp`
stdio server.

unex covers two distinct payloads:

1. **Classic Unity assets** — `UnityFS` bundles and serialized files → JSON,
   textures → PNG.
2. **Unity DOTS entity scenes** — `DOTSBIN!` `.entities` files → JSON, as far as
   they can be generically decoded, with honest coverage reporting.

Interpretation of the extracted data is deliberately *not* unex's job; that
belongs to a downstream pipeline, exactly as uex's output feeds arkive's
`tools/`.

The reference game is **V Rising** (Unity 2022.3.58f1, IL2CPP).

> **Status:** under construction. The design is fixed and the commands below land
> phase by phase — Phase 1 is the skeleton, profiles, class-database acquisition,
> mounting, `list`/`search`/`preview` and `doctor`.

## Requirements

- .NET 10 SDK.
- A Unity game install (for V Rising: the `VRising_Data` directory).
- Network access **once**, so the Unity class database (`lz4.tpk`) can be
  downloaded into `.unex-cache/` next to the executable. Subsequent runs are
  offline. A local `.tpk` can be pointed at instead via the profile.

## Setup

```bash
cp profiles.example.json profiles.json
# edit profiles.json — fill in dataDir and outputDir per game
```

`profiles.json` is **gitignored** because it holds machine-specific paths.
`profiles.example.json` is the committed template.

Config resolution order (first match wins):
1. `--config <path>` global option
2. `UNEX_PROFILES` environment variable
3. `./profiles.json` (current directory)
4. `profiles.json` next to the executable

### Profile fields

| field              | meaning                                                                     |
|--------------------|-----------------------------------------------------------------------------|
| `dataDir`          | the game's Unity data directory; every relative path below resolves against it |
| `bundleRoots`      | directories to walk for `UnityFS` bundles (extensionless files included)     |
| `serializedFiles`  | classic serialized files to mount (`resources.assets`, `globalgamemanagers`, …) |
| `entityScenesDir`  | directory holding DOTS `.entities` / `.entityheader` files, or `null`        |
| `unityVersion`     | override for the engine version; `null` = auto-detect from the bundle header |
| `classDatabase`    | path to a local `.tpk`; `null` = use the cached download in `.unex-cache/`   |
| `prefabNames`      | optional harvested `name → PrefabGUID` table used to annotate DOTS output    |
| `outputDir`        | root the `export` command writes its tree into                               |
| `exportRoots`      | virtual-path roots to walk for `export`/`doctor` (`bundles`, `serialized`, `entities`) |

Only the **lz4** or **lzma** `.tpk` variants work — the Brotli variant cannot be
read by AssetsTools.NET and is rejected with a clear message.

## Commands

Every command except `serve`/`mcp` takes `--profile <name>`.

```bash
# Mount + sanity-check a profile against the real game (asserts measured numbers)
unex doctor --profile vrising

# Batch export exportRoots to outputDir
unex export --profile vrising
unex export --profile vrising --only bundles/1291f83dad76aebee1e45eb99ba68359

# Browse the virtual filesystem
unex list --profile vrising bundles
unex search --profile vrising "MapIcon" --limit 200
unex search --profile vrising "^bundles/.*/Texture2D/" --regex

# Dump one object as JSON to stdout
unex preview --profile vrising bundles/<guid>/MonoBehaviour/<name>

# Export a single texture to PNG
unex preview-texture --profile vrising bundles/<guid>/Texture2D/MapIcon_Player --out out.png

# DOTS survey: what was resolved, what was not, and why
unex coverage --profile vrising
```

`.entities` files are handled **transparently** by `preview` and `export`; there
is no separate DOTS command besides `coverage`, which exists because honest
resolved/unresolved reporting deserves a first-class artifact.

### Virtual filesystem

Unreal gives uex real pak paths and Godot gives gdex real `res://` paths. Unity
gives **nothing** — V Rising's bundles contain zero `AssetBundle` objects, so
there are no asset paths at all. unex therefore synthesizes three roots:

```
bundles/<bundleGuid>/<TypeName>/<m_Name | PathID>
serialized/<fileName>/<TypeName>/<m_Name | PathID>
entities/<SceneName>/<sectionIndex>
```

That VFS is the *addressing* scheme: stable, collision-free, one entry per
object. The export tree is a separate, friendlier *presentation*:

```
<outputDir>/<TypeName>/<Name>.<ext>
<outputDir>/EntityScenes/<SceneName>/<sceneGuid>.<section>.json
```

`Texture2D`/`Sprite` → `.png`, `TextAsset` → `.bytes`, `AudioClip` → `.wav`,
everything else → `.json`. On a name collision the bundle GUID's first 8 hex
chars are appended, and on a further collision the PathID as well.
`guid-index.json` accompanies every export and maps between the two schemes.

### serve — JSON-lines over stdin/stdout

Serves **all** profiles from one process; each profile is mounted lazily on
first use. One request/response per line:

```
> {"id":1,"cmd":"list","profile":"vrising","args":{"path":"bundles"}}
< {"id":1,"ok":true,"result":[ ... ]}
```

### mcp — MCP stdio server

Official C# MCP SDK. Tools: `profiles`, `list_dir`, `search_paths`,
`preview_asset`, `preview_texture`, `export_assets`, `dots_coverage`. Every tool
except `profiles` takes a `profile` param, so one server covers every game.

```bash
dotnet publish src/Unex -c Release -o publish
claude mcp add unex --scope user \
  -e UNEX_PROFILES=E:/arkive-games/unex/profiles.json \
  -- E:/arkive-games/unex/publish/unex.exe mcp
```

## Multiple games

Profiles *are* games. Because a `profile` argument threads through every
operation and mounts are cached per profile, a single `serve` or `mcp` process
serves all configured games with lazy mounting and a per-profile `outputDir`.
Add a game by adding a profile entry — no code changes.

## Development

```bash
dotnet build
dotnet test                                                  # no game files needed
dotnet run --project src/Unex -- doctor --profile vrising     # real-game smoke test
dotnet publish src/Unex -c Release -o publish
```

Unit tests cover the pure logic only (`Core/VfsQuery`, `Core/OutputPaths`,
`Dots/TypeHash`, config loading, synthetic DOTS fixtures) and require no game
files. Real-game verification is `doctor`, which asserts measured numbers rather
than merely exiting 0.

## License

Copyright (c) 2026 Yihao Liu (tc-imba)

Licensed under the [Apache License 2.0](LICENSE). All dependencies are MIT;
notably **not** AssetRipper core, which is GPL-3.0 and is not linked — only its
separately MIT-licensed satellites (`AssetRipper.TextureDecoder`,
`AssetRipper.Primitives`) are used.
