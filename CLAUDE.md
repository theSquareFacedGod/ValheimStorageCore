# Storage Core – Valheim mod

Storage Core is a standalone Valheim storage network (Magic Storage / Refined Storage style): a buildable core
connects all accessible chests in range, and the core window searches, takes, deposits and crafts from them.

## Tech stack
- Valheim 1.0.16 (network version 40), Unity 6000.0.75 (Mono)
- BepInEx 5.4.23.5 (Thunderstore dependency `denikson-BepInExPack_Valheim-5.4.2351`), HarmonyX (`0Harmony.dll` from BepInEx)
- **No Jotunn** (Jotunn is only in the user's mod list, not a dependency)
- C#, `netstandard2.1`, `LangVersion latest`, `NoStdLib` – compiled against the game's own DLLs in `libs\`
- .NET 8 SDK on the user's PC (build log shows 8.0.425)

## Project structure
- `src/` all code, namespace `StorageCore` (one flat folder). Key files:
  - `Plugin.cs` entry point, GUID/version, `ModConfig` (all config entries)
  - `Patches.cs` applies every Harmony patch one by one (`Patches.Patch`, `optional:` flag)
  - `StorageNetwork.cs` chests of a core (`ForCore`, `ForPosition`), counting, take/deposit/tidy/refill
  - `Ownership.cs` multiplayer chest claiming (custom RPCs), `StorageUI.cs` the core window (uGUI in code)
  - `VanillaCrafting.cs` hooks for normal stations/building + per-craft material check; `VanillaBridge.cs` runs
    Valheim's `InventoryGui.DoCrafting` for core crafts; `CoreCrafting.cs` recipe/upgrade lists
  - `Tr.cs` every player-visible text by key (English table), language setting/button, translation files; German,
    Chinese, Russian, Spanish in `assets/lang/<Valheim language>.yaml` (embedded). Log lines stay English.
  - `ChestFilter.cs` filters/tags, `Safety.cs` count checks, `ModCompat.cs` Valheim Plus detection
  - `VersionCheck.cs` version mismatch warning (RPC `StorageCore_Version`), `Diagnostics.cs` settings summary and
    debug log lines (only with `LogEveryTransfer`, except the summary)
  - `CorePiece.cs` the three build pieces, `ObeliskBuilder.cs`/`StoneBake.cs`/`Textures.cs`/`ObeliskColor.cs` obelisk visuals
- `assets/piece_icon.png` build-menu icon (embedded resource `StorageCore.piece_icon.png`)
- `package/` Thunderstore files: `manifest.json`, `README.md`, `CHANGELOG.md`, `icon.png`; `LICENSE.md` at root
- `libs/` reference DLLs (copied by build, not source), `decompiled/` partial decompile of `assembly_valheim` (reference only)
- `bin/` build output, `dist/` release zips (`dist/old builds pre release/` = internal builds 1.2.0–1.5.1)

## Build and deploy
- Build: user double-clicks `build-quick.bat` (= `build.bat -SkipCopy` → `build.ps1`). Output `bin\StorageCore.dll`
  and `dist\StorageCore-<manifest version>.zip`; result in `build.log`. `build.bat` (no flag) re-copies game DLLs;
  `build-dev.bat` also decompiles into `decompiled\`.
- The build does **not** install the mod. The zip is imported into r2modman (Settings → Import local mod) or the DLL is
  copied to `BepInEx/plugins/StorageCore/`. User's profile: `%APPDATA%\r2modmanPlus-local\Valheim\profiles\Mod2\`.
- Test logs: `...\profiles\Mod2\BepInEx\LogOutput.log` (the user uploads it after each test).
- Release: bump `Plugin.ModVersion` **and** `package/manifest.json`, add a `CHANGELOG.md` entry, user uploads to Thunderstore.
- Compile check (Claude, allowed any time, touches neither the game nor `bin\`/`dist\`):
  `& "C:\Program Files\dotnet\dotnet.exe" build StorageCore.csproj -c Release -nologo -v:q "-p:OutputPath=<scratchpad>\build\"`
- Git: private GitHub repo, branch `main`, commits only as `theSquareFacedGod` (repo-local git config). Git is at
  `C:\Program Files\Git\cmd\git.exe`. The public identity is only "theSquareFacedGod" – no real names or old handles
  in any file, commit or text.

## Working rules (from the user)
- Talk first: present a plan / list of issues and wait for approval before implementing.
- The user often plays Valheim while we work: don't build, launch or touch the game install/profile unless asked.
  Ask the user to close Valheim and run `build-quick.bat`; ask for `build.log` if it fails.
- README must only describe features that really exist ("no hallucinations"). Keep user-facing texts short.
- Game code beats wikis; `decompiled/` and the real DLL are the source of truth.

## Code conventions
- `internal static class` per feature, XML `/// <summary>` doc comments in plain English explaining *why*.
- Every patch goes through `Patches.Patch(...)` with a static method `<Method>_Prefix/_Postfix`; wrap patch
  bodies in try/catch and log via `Plugin.Log` – a failing patch must never break the game.
- Private game members via `HarmonyLib.AccessTools` (cached `FieldInfo`/`MethodInfo`), with a fallback if null.
- Server-authoritative settings are read through `ConfigSync.*`, local ones through `ModConfig.*`.
- Persistent world state lives in ZDO keys prefixed `StorageCore_` (see docs/design.md).
- **Never take `object[] __args` in a patch of a method with `ref`/`out` parameters** (HarmonyX writes the stale
  array back – this caused the 1.1.0 raw fish dupe).
- Every item move is wrapped in a `Safety` before/after count check.

## Fixed decisions – ask before changing
- GUID `valheim.storagecore`, config file `BepInEx/config/StorageCore.cfg`, prefab names `piece_storagecore`,
  `piece_storagecore_4m`, `piece_storagecore_classic`, the piece name tokens `$storagecore_piece_*` (Valheim saves known pieces by
  name), all `StorageCore_*` ZDO keys and RPC names (saves/servers depend on them).
- Only BepInEx as dependency; no asset bundles (models, textures and UI are generated in code).
- Multiplayer: chests are claimed only for the moment of an action (`Ownership.Use`, 1 s grace), never while the window is open.
- Crafting in the core runs Valheim's own `DoCrafting` via `VanillaBridge` (own code only as fallback).
- Filter precedence: item filter > Smelter tag > other tags. Smelter = coal-burning furnaces only.
- License (`LICENSE.md`): custom, no reuploads, immediate fixed forks allowed if the mod breaks.

Details, history, open bugs and next steps: see `docs/design.md`.
Testing: manual steps with expected log lines in `docs/testplan.md`; in-game self-test in `docs/selftest.md`;
automated two-player test `storagecore_mptest` (friend `join`, host `run`, results in the host's log; on a local dedicated
server set up by `tools\setup-test-server.bat` it is a server check only - a dedicated server never creates objects near
players, so it cannot act as a second player; server switch `AllowMpTestOnServer`) in `docs/mp-testplan.md`.
Self-test S16–S19 simulate chests held/opened by another player (fake ZDO owner within one frame).
State snapshot for bug reports: `storagecore_dump`. Logging beyond one settings line and rate-limited errors only with
`LogEveryTransfer` on (user rule: normal play must not do logging work).
Next planned feature – **Rune Vaults** (upgradeable storage blocks): spec in `docs/vaults.md`, concept art prompts in
`docs/vault-concept-art.md`.
