# unex — Unity asset export & exploration

Standalone .NET 10 console tool on AssetsTools.NET. The Unity counterpart to `uex`
(E:\arkive-games\uex, UE/CUE4Parse) and `gdex` (E:\arkive-games\gdex, Godot) — same shape —
feeding the arkive pipeline (E:\arkive-games\arkive) and giving agents asset access via CLI,
`serve` (JSON-lines), and `mcp` (stdio MCP server). Reference game: **V Rising**
(Unity 2022.3.58f1, IL2CPP), installed at D:\SteamLibrary\steamapps\common\VRising.

## Commands
- Build: `dotnet build` — Test: `dotnet test` (no game files needed)
- Run: `dotnet run --project src/Unex -- <cmd>`
- Publish: `dotnet publish src/Unex -c Release -o publish`
- Real-game health check: `dotnet run --project src/Unex -- doctor --profile vrising`

## Architecture
- `Config/ProfilesConfig` — named per-game profiles (profiles.json, gitignored: machine paths).
  Resolution: --config > UNEX_PROFILES env > ./profiles.json > exe dir. All relative paths in
  a profile resolve against `dataDir`.
- `Core/ClassDatabase` — AssetsTools.NET ships **no** tpk; the lz4 tpk is downloaded into
  `.unex-cache/` on first use and sha256-verified (a mismatch warns, it does not fail —
  AssetRipper/Tpk publishes nightly). Same pattern as uex's Oodle/zlib fetch.
- `Core/ProviderManager` — lazily mounts one `AssetsManager` per profile, cached, failed
  mounts evicted (retryable); every operation takes a `profile` → one process serves many games.
- `Core/VfsQuery`, `Core/OutputPaths`, `Dots/TypeHash` — **pure**, unit-tested, no I/O.
- `Core/UnityVfs` — synthesizes the virtual path tree; `Core/ExportRunner` — streaming batch
  export; `Core/GuidIndex` — guid-index.json + the archive dependency graph.
- `Dots/` — `DOTSBIN!` container, archetype table, `.entityheader`, coverage report. Stays
  **engine-generic**: anything V Rising-specific belongs in profile config, never in code
  (the lesson uex learned from `Core/Aion2Dat.cs`).
- `Serve/` — JSON-lines stdin/stdout server. `Mcp/` — MCP stdio server, same ops.

## Five load-bearing facts (verified Phase 0; save yourself days)
1. V Rising's bundles contain **zero** `AssetBundle` (class 142) objects, so there are **no
   asset paths**. Identity is `(bundleGuid, PathID, m_Name)`. Do not go looking for
   `m_Container` — the spike's `container_examples.txt` is 0 bytes for a reason.
2. Bundles have **embedded TypeTrees** (`Metadata.TypeTreeEnabled == true` on 4,409/4,409),
   so MonoBehaviours in bundles deserialize with real field names and **no IL2CPP**. The 5
   classic serialized files have them stripped — IL2CPP is only ever needed for those.
3. Bundle files are **extensionless**. Call `LoadBundleFile` directly; never rely on
   extension sniffing. Skip `archive_dependencies.txt`/`.bin` by name, not by failed load.
4. **Never bump `AssetRipper.TextureDecoder` past 1.3.0.** 2.6.2 removed `ColorRGBA64` and
   breaks 100% of texture decodes (`TypeLoadException`, 515/515 observed).
5. `D:/SteamLibrary/steamapps/common/VRising/v3/` is a **second, older game install**
   (v1.0.10.4, 8.86 GiB, its own ContentArchives and EntityScenes). Never walk it; `doctor`
   warns when it exists.

Two more worth knowing: streamed textures need
`TextureFile.SetPictureDataFromBundle(bundleInstance)` **before** `FillPictureData(inst)` or
the PNG writes as 0 bytes (pixels live in the sibling `<guid>.resS`); and `PrefabGUID` is
**not** a reproducible hash (FNV-1a32/djb2/CRC32 all falsified), so DOTS names come from an
opt-in harvested table or not at all — never invented.

## Conventions
- Unit tests must **never** require game files; real-game verification is `doctor`, which
  asserts measured numbers (4,409 bundles, exactly 2 known sub-file failures, 321 tpk
  classes, 87 types / 49 archetypes / 6,198 entities in the reference `.entities`).
- No game data is ever committed to this repo.
- Dependency pins are load-bearing — read the spec's §7 before touching any version.
  `AssetRipper.Primitives` (3.2.0) and `StbImageWriteSharp` are **undeclared transitive**
  requirements that must be referenced directly. `Samboy063.LibCpp2IL` only works in
  `.15`–`.19`.
- Coverage reporting is a shipped artifact, not a log line: "what we cannot read yet" must
  always be visible. A dumper that silently omits a third of its input is worse than one that
  says so.
- Test files need explicit `using Xunit;` (ImplicitUsings doesn't cover it).
- English only in repo content (arkive convention), including comments and commit messages.

## Plan / history
The design spec and implementation plan were written before this repo existed, so they still
live in the arkive workspace and move into `docs/` here once implementation is under way:
`E:/arkive-games/arkive/docs/superpowers/specs/2026-07-30-unex-unity-exporter-design.md` and
`E:/arkive-games/arkive/docs/superpowers/plans/2026-07-30-unex-unity-exporter.md`. Phase 0
(feasibility spikes) is complete; its throwaway project is `E:/arkive-games/unex-spike/` and §3 of the spec cites it —
`Sweep.cs` and `MapIcons.cs` hold the verified AssetsTools.NET call sequences.
