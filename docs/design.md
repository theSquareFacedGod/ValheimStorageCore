# Storage Core – design notes

Status of this document: written at the hand-over to Claude Code (end of September 2026), after the 1.1.1 fixes
were built and tested in single player. Updated 2026-09-30 for 1.1.2 (see §1.9 and §4–§7). Everything here comes from the
code in `src/` or from the conversations with the user. Points that could not be verified are marked **unclear**.

---

## 1. Goal and concept

Storage Core is a standalone Valheim storage mod, inspired by Magic Storage (Terraria) and Refined Storage
(Minecraft). It only needs BepInEx. The user publishes it on Thunderstore (1.0.0, 1.0.1, 1.1.0 released; 1.1.1
built and tested, upload **unclear** – see §6).

### 1.1 The core piece
- Three build pieces (Hammer → same category as the workbench, needs a workbench), all created at runtime in
  `CorePiece.ZNetScene_Awake_Prefix` by cloning `guard_stone` and stripping its components (`StripTypes`):
  - `piece_storagecore` – "Storage Core", the rune-carved obelisk (~2.6 m, 1.2 m footprint),
  - `piece_storagecore_4m` – "Storage Core (4 m)", same obelisk scaled by `TallScale = 1.5` (~4 m, 1.8 m footprint),
  - `piece_storagecore_classic` – "Storage Core (Classic)", the vanilla model of `CoreBasePrefab` (default `guard_stone`), tinted with `CoreTint`.
- All three prefabs are always registered so already built cores keep loading; the config (`BuildMenuObelisk`,
  `BuildMenuObelisk4m`, `BuildMenuClassic`) only decides what the hammer shows.
- Build cost `BuildCost` (default `FineWood:10,Bronze:5,SurtlingCore:2`), parsed by `CorePiece.ParseRecipe`,
  fallback 10 Wood. The server's value wins (`ConfigSync.BuildCost`, `CorePiece.ApplyBuildCost`).
- Component `CoreBlock` (Hoverable, Interactable): E opens the window (`StorageUI.Open`), Shift+E deposits everything
  (`CoreBlock.QuickDeposit`). Hover text shows the number of connected chests and the radius; the range circle
  (`CircleProjector` kept from the ward) shows while hovering and on the placement ghost.

### 1.2 Connections (the network)
- `StorageNetwork.ForCore(core)`: every chest in `Registry.Containers` within `ConfigSync.CoreRadius` (default 20 m,
  config `CoreRadius`, 2–100) that is
  - an eligible type (`IsEligibleType`): not a grave (`TombStone`), carts/ships only if `IncludeCartsAndShips`,
    only player-built chests if `OnlyPlayerBuiltChests` (default on),
  - not excluded (ZDO bool `StorageCore_Excluded`, toggled with **K** in `Hotkeys.Update`),
  - accessible (`HasAccess`): `PrivacyAllows` (Public chests; Private chests only for their creator; "Group" chests
    never, like vanilla) and the ward check `PrivateArea.CheckAccess` if the chest has `m_checkGuardStone`.
- Chests are sorted by distance to the core. A chest in range of several cores belongs to each of them; a window
  always works on the chests of its own core.
- `StorageNetwork.ForPosition(pos)`: union of the networks of all cores covering a position – used for normal
  crafting stations and building (`VanillaCrafting.CurrentNet`).

### 1.3 Access and multiplayer
- Valheim only lets the ZDO owner change a chest. `Ownership` asks the current owner for ownership with custom RPCs
  (`StorageCore_RequestOwnership` / `StorageCore_OwnershipResponse`), for many chests in parallel.
- `Ownership.Use(chests, action)`: claim the chests, run the action, hold them for `Grace` = 1 s, then release.
  The owner refuses when the chest is open, in a cart in use, held, or shown in its own `InventoryGui`.
  `OwnershipRequestTimeout` (default 1.5 s) decides when a chest counts as locked.
- While held, vanilla open/stack/take-all requests from others are refused (`Container_RPC_RequestOpen_Prefix` etc.).
- `StorageNetwork.ViewAll`/`Readable` (the window shows every chest live, also ones owned by others) vs `Usable`
  (owned by this client and not open) – items only ever change in `Usable` chests.
- `ContainerBatch` saves each touched chest once per action instead of once per stack change.

### 1.4 The core window (`StorageUI`)
Built entirely in code with uGUI (`UIFactory`, no asset bundles). Tabs **Storage / Crafting / Upgrade**.
- Storage: all items grouped by `InvUtil.GroupKey` (name|quality|variant|worldLevel); search, sort (Name/Count/Type),
  category row (All, Materials, Smelter, Food, Weapons, Armor, Tools, Trophies, Misc), pins (middle click / Alt+click,
  `PinList`), tooltips, Ctrl+click highlights the chests holding an item for 20 s, only locally (`Locator`).
- Take: left-click stack, Shift+left all, right-click one; Amount box and -5/-1/+1/+5 buttons (×10 with Shift).
- Deposit: click an inventory item, **Deposit all**, keep list (right-click → KEEP, `KeepList`, per character in
  `BepInEx/config/StorageCore/`; hotbar/equipped/ammo kept by default).
- Buttons: Tidy chests, Refill (food/meads/ammo already carried, `StorageNetwork.IsRefillable`), Repair all
  (`CoreRepair`, vanilla repair rules, `RepairNeedsStation`), Theme, `?` help overlay, window size -/+, colour swatches.
- Themes in `UIFactory.ThemeNames`: Valheim, Dark stone, Frost, Ember, Mistlands (per player, config `Theme`).
- The player inventory panel adapts to any inventory size (Valheim Plus gives the user 6 rows).
- While open, game input is blocked (`InputBlock`, `GameCamera.UpdateMouseCapture` prefix); window closes beyond
  `UIAutoCloseDistance` (8 m).

### 1.5 Chest filters and tags (`ChestFilter`, `Hotkeys`)
- ZDO string `StorageCore_Filter`: `|`-separated item names and/or one `#Category` tag.
- **L** cycles: contents filter (item types currently inside; skipped for an empty chest) → Food → Armor → Weapons →
  Materials → Smelter → Tools → Trophies → Misc → off. **Shift+L** clears.
- `ChestFilter.Specificity`: 3 = exact item, 2 = Smelter tag, 1 = other tag, 0 = not accepted. Deposit (pass 0) and
  Tidy (pass 1) prefer the most specific chest; a filtered chest never takes items outside its filter.
- Smelter items (`IsSmelterItem`/`BuildSmelterList`): inputs and fuel of every `Smelter` whose fuel prefab is `Coal`
  (smelter, blast furnace, modded coal furnaces). Since 1.1.1 the eitr refinery (sap, soft tissue) is excluded.

### 1.6 Crafting from the network
Two paths, both using `VanillaCrafting`:
1. **Normal stations and building** (`VanillaStationsUseNetwork`, `BuildingUsesNetwork`, server-synced): while the
   player stands inside a core's radius, a scope counter is active inside `Player.HaveRequirements`,
   `HaveRequirementItems`, `ConsumeResources`, `GetFirstRequiredItem`, `InventoryGui.SetupRequirement(List)`,
   `DoCrafting` and `Hud.SetupPieceInfo`. Inside that scope
   - `Inventory.CountItems` postfix adds the network count (cached in `_counts` / `QualityCounts`),
   - `Inventory.RemoveItem(string, amount, itemQuality, worldLevelBased)` prefix takes the part the player lacks from
     the chests (`UseInventoryFirst`, default on),
   - `GetFirstRequiredItem_Postfix` hands Valheim a chest item for "one of these ingredients" recipes (raw fish).
   `AcquireNearby` claims nearby chests when a station/hammer is used.
2. **Core window** (`CoreCrafting`): the recipe list is built by the mod (`Options`, `Upgrades`) from known recipes,
   stations in range (`StationsNear`, best level per station), station level, roof/fire (`CheckUsable`), DLC and
   materials. The actual craft runs Valheim's own `InventoryGui.DoCrafting` through `VanillaBridge.Craft`
   (sets `Player.m_currentStation`, `m_craftRecipe`, `m_craftUpgradeItem`, `m_craftVariant = 0`,
   `m_multiCrafting = false` by reflection, restores them afterwards; `VanillaCrafting.Override` = the core's network).
   If reflection fails, `CoreCrafting` uses its own `ConsumeOnce`/`GiveResult` fallback.
   Shift = 10 crafts, Ctrl = max. Upgrades re-equip an item that was equipped. Upgrader stations are excluded.
- **Material check** (1.1.1, `VanillaCrafting.DoCrafting_CheckPrefix/Postfix`, class `CraftCheck`): for every craft that
  uses chest materials, the inventory + usable chests are counted before and after; exactly the recipe cost (same
  rule as `Player.ConsumeResources`) or, for "one of" recipes, exactly `need` of the picked item **type and quality**
  must be gone. Differences are corrected by `Safety.Enforce`. Skipped for no-cost cheat, `NoCraftCost` and
  `m_upgrader` stations. The core additionally runs `CoreCrafting.VerifyMaterials` (not for "one of" recipes).
- World level (1.1.1): counting/taking for crafting only uses items with `m_worldLevel >= Game.m_worldLevel`
  (`InvUtil.WorldLevelOk`), like vanilla.

### 1.7 Safety and logging
`Safety.Count/Enforce` wraps take, deposit, tidy, refill, craft and upgrade. Surplus is removed (player first, never
equipped items); missing items go back to the inventory, then into an owned chest with room, and are only dropped
when everything is full (logged). `LogEveryTransfer` (config section `7 - Debug`) logs every transfer as `[Transfer]`.

### 1.8 Persistent data
| Where | What |
|---|---|
| Chest ZDO `StorageCore_Filter` | filter / tag |
| Chest ZDO `StorageCore_Excluded` | K-excluded |
| Core ZDO `StorageCore_GlowColor` | per-obelisk colour (0xRRGGBB, -1 = default) |
| `BepInEx/config/StorageCore.cfg` | config (old `*.StorageCore.cfg` is renamed once, `Plugin.OpenConfig`) |
| `BepInEx/config/StorageCore/<prefix>_<character>.txt` | keep list and pin list per character (`ItemList`) |
| RPCs | `StorageCore_RequestOwnership`, `StorageCore_OwnershipResponse`, `StorageCore_ConfigRequest`, `StorageCore_Config`, `StorageCore_Version` (1.1.2) |

`ConfigSync` (packet version 4 since 1.1.2): the server sends radius, only-player-built, building/stations use network,
`RepairNeedsStation`, build cost and (v4) its mod version after the client spawns; only the server peer is accepted as
sender. Older clients read the fields they know and ignore the rest.

### 1.9 Version check and diagnostics (1.1.2)
- `VersionCheck`: on spawn every client sends `StorageCore_Version` (version, reply=false) to everybody; each receiver
  answers once (reply=true) and warns once per peer (screen + log) if the version differs. A server on 1.1.1 or older is
  noticed through config packet v3 (no version field). Players on 1.1.1 or older cannot be detected.
- `Diagnostics`: one settings summary line on every spawn (always). With `LogEveryTransfer`: window status messages
  (`[Core]`), hotkey messages (`[Message]`), core open summary (chests, stations), build/craft material split
  (`Build: Wood x2 -> 2 from chests, 0 from inventory`), ownership claims and refusals (`[Ownership]`). No player data.

---

## 2. Decisions made (with reasons)
- **Standalone, BepInEx only, no asset bundles** – models (`ObeliskBuilder`), textures (`StoneBake`, `Textures`) and UI
  (`UIFactory`) are generated in code; no Jotunn.
- **Each look is its own prefab** – already placed cores never change when a new look is added (4 m obelisk in 1.1.0).
- **Per-action chest claims ("1A")** – the first multiplayer test showed chests locked for everyone while a window was
  open; now only the moment of an item move locks a chest.
- **Chest highlight stays local, 20 s** – user: it "can stay for the player that clicks only", timer extended to 20 s.
- **Per-obelisk colour stored on the core ZDO** – everyone sees the same colour; recoloured with
  MaterialPropertyBlocks (`ObeliskColor`), no new materials. Classic core keeps its look.
- **Preset UI themes** instead of free colours (user choice).
- **Category tags do not replace item filters** – user: tags "shouldnt replace the item specific filter" → specificity order.
- **Smelter = coal furnaces only (1.1.1)** – sap landed in Smelter chests; the tag's own text says
  "ores, scrap and coal for smelters and furnaces".
- **Core crafting through Valheim's `DoCrafting` (1.1.0)** – user asked why we build our own system; with vanilla code
  lucky bonus crafts, "one of" output, skill XP, stats, cheat marks and other mods' crafting changes all work.
- **Material check around every craft (1.1.1)** – Valheim adds the result *before* it removes materials, so any failed
  removal means free items; the check catches it regardless of cause.
- **Returned items go into a chest before dropping (1.1.1)** – a fish dropped into water comes back to life and swims away.
- **Valheim Plus "Craft From Chest" → Storage Core steps back at stations and building (1.1.1)** – both mods counted
  the same chests (double counts, crafting/building with half the materials). Detection in `ModCompat` reads
  `ValheimPlus.Configurations.Configuration.Current.CraftFromChest.IsEnabled` by reflection, at start
  (`ModCompat.Init`, soft `BepInDependency` so V+ loads first) and every 2 s. The core window keeps working.
- **World-level rule (1.1.1)** – match vanilla crafting.
- **Server-authoritative gameplay settings incl. build cost** – nobody can build the core cheaper than the server allows.
- **GUID `valheim.storagecore` and config name `StorageCore.cfg`** – the user did not want his name in them.
- **Custom license (`LICENSE.md`)** – user: nobody should copy-paste the mod, but if he doesn't update, others may.
  Section 4: anyone may publish a fixed version **immediately** (different name, credit + link, step aside when the
  original is updated).
- **README only lists real features** (user rule) and has a "Known limitations" section; screenshots hosted on imgur.
- **Version reset to 1.0.0 for the first public release** after internal builds 1.2.0–1.5.1.
- **Help as a `?` overlay** (1.0.1) – any inventory size must work; a fixed help text overflowed with 6 rows.

## 3. Rejected options
- Locking chests while the core window is open → replaced by per-action claims (blocked other players).
- Making the chest highlight visible to all players → kept local.
- The first crystal/glow material (hidden by water) → opaque Standard emissive materials. Exact old material **unclear**.
- The mod's own crafting logic as main path → kept only as fallback behind `VanillaBridge.Available`.
- Replacing item filters with category tags → tags were added below item filters instead.
- Smelter tag built from every fuel-burning smelter (included the eitr refinery) → replaced in 1.1.1.
- Only warning about Valheim Plus Craft From Chest (instead of stepping back) → offered, user approved stepping back.
- Detecting Valheim Plus by "its Harmony patches are registered" → false positive (V+ always registers them) → replaced
  by reading the real setting.
- A 60-day waiting period before forks in the license → user: "immediately i dont want anyone waiting on me with a broken mod".
- Author name in GUID / config file name → removed.

---

## 4. Current state

### Works (tested by the user)
- 1.0.x/1.1.0 feature set as in `package/README.md`; 1.1.0 was tested in multiplayer by the user with a friend
  (exact setup unclear; the README says "a player-hosted game with two players").
- 1.1.1, single player: raw fish at the Food preparation table and in the core, from inventory and from chests, with
  and without a core nearby (correct fish used, full amount); normal station recipe with materials only in chests
  (counts include chests, exact cost removed); sap is sorted into a Materials chest; no false Valheim Plus warning
  with Craft From Chest off (log: `Harmony: 39 patches applied, 0 failed`).

- 2026-09-30, 1.1.1 single player (logs checked by Claude Code): building from chests works (`RemoveByName Wood x2:
  removed 2` per floor, exact amounts); Valheim Plus Craft From Chest **on** → one warning, Storage Core steps back,
  V+ builds from the chests; **off** → no false warning.
- 2026-09-30, 1.1.2 single player: `Harmony: 42 patches applied, 0 failed`, settings line, build/craft split, Take,
  Deposit all, Tidy, Refill, Repair all, colours, theme, core craft – all OK, no errors, no safety corrections.
- 1.1.1 is on Thunderstore (uploaded 2026-09-29).

### Partially done / not verified
- 1.1.2 in multiplayer (version warning, `[Ownership]` claims between two players): not tested.
- 1.1.2 Deposit all with `AlwaysKeepEquipped = false` (equipped item taken off first): not tested in game.
- Dedicated server: README says "Not tested on a dedicated server yet". A log from the user's server shows
  `Using server settings: radius 40 m ...`, which only appears if the server runs the mod – whether that counts as a
  test is **unclear**.

### Missing (known limitations, from README / conversation)
- English only. Controller support was proposed for 1.2.0; whether the window works with a controller today is **unclear**.
- Core crafts always use the default style (`m_craftVariant = 0`); no variant picker.
- The core recipe list is the mod's own; extra conditions other mods add to recipes may not show.
- Special upgrade stations (e.g. OdinBet Forge of Potential upgraders) stay vanilla-only.
- Only Valheim Plus is detected; other craft-from-container mods may still conflict.

## 5. Known bugs and risks
- **Harmony `__args` write-back** (fixed 1.1.1): `GetFirstRequiredItem_Postfix` took `object[] __args`; HarmonyX writes
  the array (filled before the original ran) back into `out` parameters, so `amount` and `extraAmount` became 0 →
  "one of" recipes were free and gave the base amount. Rule: never use `__args` with ref/out parameters.
- **Reflection on private game members** can break with a Valheim update: `VanillaBridge` fields
  (`m_currentStation`, `m_craftRecipe`, `m_craftUpgradeItem`, `m_craftVariant`, `m_multiCrafting`,
  `m_multiCraftAmount`, `DoCrafting`), `Util` (`Container.Load/Save/m_loading/m_nview`, `Inventory.Changed`),
  `Ownership.IsCurrentContainer` (`m_currentContainer`), `Registry` station list. Only `VanillaBridge` has a real
  fallback; patches are optional/individual (`Patches.Patch`), so one break disables one feature.
- **Multiplayer**: every client needs the mod, same version; since 1.1.2 a mismatch is warned about (see §1.9). The ownership hand-over depends on RPC timing (`OwnershipRequestTimeout`); chests not handed over are
  skipped ("busy"). At normal stations only owned chests (`Usable`) are counted.
- **Save/load**: all state is in ZDOs and config files; prefab names and ZDO keys must never change. What happens to
  placed cores when the mod is removed: **unclear** (not discussed).
- **Mod compatibility**: Valheim Plus Craft From Chest handled (detection only via reflection names; a V+ rename would
  silently break it → counts would double again). Other mods that patch `Inventory.CountItems`/`RemoveItem` or
  crafting may conflict. Modded upgrader stations are skipped by the material check.
- **"Max" for "one of" recipes** in the core adds all qualities together, while vanilla needs enough of one quality
  (no difference when a craft needs 1 item). Not fixed.
- Fixed in 1.1.2 (found in the code review of 2026-09-30): piece description and range circle used the local radius
  on servers; `FilterChestKey` description; Deposit all removed equipped items without unequipping
  (`AlwaysKeepEquipped = false` → worn and stored at once); `InvUtil.Mergeable` ignored `m_variant` while the safety check
  counts by variant (could "give back" items of modded stackables with styles).
- Claude Code compiles on the user's PC: `dotnet build StorageCore.csproj -c Release "-p:OutputPath=<scratchpad>\build\"`
  (does not touch `bin\`, `dist\` or the game). Git repo on GitHub (private), commits as `theSquareFacedGod`.

## 6. Open questions (user to decide)
- Upload 1.1.2 right away, or first a short multiplayer test (version warning, two players on one core)?
- Ideas proposed for a small update, not decided: contact line in README (Thunderstore has no comments), shield/armor
  style (variant) picker, recipe list via vanilla checks, Repair via vanilla code, refresh-on-change of the window,
  "Max" for "one of" recipes per quality.
- Ideas proposed for 1.2.0, not decided: dedicated server support/testing, translations, controller support,
  Storage Terminal, core range upgrades, upgrader stations.
- Decided 2026-09-30: world-level changelog wording (reworded), `MaterialDump.cs` deleted, dev leftovers in the project
  root kept on disk but gitignored.

## 7. Next steps (suggested order)
1. Rebuild 1.1.2 (`build-quick.bat`), quick start check, upload `dist\StorageCore-1.1.2.zip` to Thunderstore.
2. When possible: multiplayer test with 1.1.2 on both clients (and one client on 1.1.1 to see the warning), with
   `LogEveryTransfer = true` – the `[Ownership]` lines show claims between the players.
3. Next feature release: **Rune Vaults** – upgradeable, network-only storage blocks in the obelisk style, decided with
   the user on 2026-09-30. Full spec: `docs/vaults.md` (plan each phase with the user first).

## 8. Asset status
| Asset | Status |
|---|---|
| Obelisk model (2.6 m and 4 m) | exists – generated at runtime by `ObeliskBuilder` (stone, iron bands, runes, roots, gems, crystal, crown); static parts merged by `CombineStatic`. The code mentions a "concept art" / "front-view board" as source; that image is **not** in the project (**unclear** where it is). |
| Classic model | vanilla `guard_stone` model (or `CoreBasePrefab`), tinted |
| Stone texture | baked at runtime from Valheim's `stone_pillar` by `StoneBake` (albedo + normal map, texture `StorageObelisk_Stone`); fallback `Textures.Stone()` |
| Iron / root textures | `Textures.Iron()` procedural; roots use the texture of a vanilla wood prefab (`wood_pole` …) |
| Glow materials | Unity Standard shader, opaque emissive (`ObeliskBuilder.Emissive`, `GlowSpecs`) |
| Aura / sparks | copied at runtime from `guard_stone` `PrivateArea.m_enabledEffect` (`AddAura`, config `ObeliskAura`) |
| Build-menu icon | `assets/piece_icon.png` (embedded) – exists |
| Mod icon | `package/icon.png` – exists (made from `Screenshot/Main for Icon.png`) |
| Screenshots | `Screenshot/` folder on the PC; README uses imgur links e4jzTPG, l57PsUs, aHOoxyl, 4Et1CzK, utqQ4MR, Q1LRE0L |
| Dev leftovers (project root) | `baked_stone.png`, `baked_stone_n.png`, `material_dump.txt`, `obelisk_debug.txt` – not used by the build |
| Missing | nothing requested as missing |
