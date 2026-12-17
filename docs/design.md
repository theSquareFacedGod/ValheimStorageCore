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
- **GUID `valheim.storagecore` and config name `StorageCore.cfg`** – no author name in them (user's wish).
- **Custom license (`LICENSE.md`)** – user: nobody should copy-paste the mod, but if it is not updated, others may.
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

- 2026-10-01 to 10-04, 1.2.0 (Rune Vaults; 1.1.2 was not uploaded, its changes are in 1.2.0): vault phases 1–4 tested
  by hand (testplan B1–B12); self-test `storagecore_selftest` **20/20** (vaults, upgrades, refunds, styles, vaults
  first, Move into vaults, S16–S19 = chests of other players simulated); multiplayer test `storagecore_mptest` with a
  friend in a hosted world **12/12** (handovers, chest open at the other player, storing at the same moment, vault
  upgrade/colour/Drop all/removal seen by the other client) plus hand checks L1, L2, L4; local dedicated server check
  **5/5** (pieces registered without graphics, same settings, version warning, server knows the test objects).

### Partially done / not verified
- IME input in the core window's search box (GitHub issue #1, 2026-12-16, released in 1.3.0): `SearchBox` switches the
  input method on while focused (Input System `Keyboard.SetIMEEnabled`, legacy `Input.imeCompositionMode` as a
  fallback), shows the composition in gold and ignores Enter/Backspace/Esc while composing (the window's own Esc check
  too, via `SearchBox.ImeBusy`). With `LogEveryTransfer` on it logs `[UI] IME on/off` and every non-ASCII character
  typed. **Tested 2026-12-17 in game (Valheim 1.0.32, single player) with Microsoft Pinyin and the Microsoft Korean
  IME:** gold composition (`mu'tou`), the Pinyin candidate bar opens right below the box's bottom-left corner,
  committed text (`木头`, `한글`) arrives through IMGUI and filters the list, Chinese and Hangul glyphs render (font
  fallback works), Backspace edits only the composition, Enter/Esc while composing keep the box focused (Pinyin's
  Enter commits the raw letters, Korean's Esc commits the syllable), Esc afterwards unfocuses (`IME off`), game keys
  work again after closing. The amount box never turns the IME on (`mu5` gives `5`). Windows needs the language's
  "Basic typing" feature for Pinyin; without it Pinyin passes the letters through unchanged.
- Esc in the **amount** box closed the whole core window instead of only leaving the box (older bug, found in the IME
  test). Cause, confirmed by the debug log: the box's IMGUI `OnGUI` handled Esc first and left the box, then
  `StorageUI.Tick` saw the same Esc via `ZInput.GetKeyDown` with no box focused and closed the window. Fixed
  2026-12-17 (1.3.0): a box records the frame it handled Enter/Esc/Tab (`SearchBox.KeyHandledFrame`), and the
  window ignores Esc/Tab for two frames after that. Tested in game: Esc in the amount box 3/3 times only left the box,
  Esc in the search box too, a plain Esc afterwards closes the window. Debug log (`LogEveryTransfer`):
  `[UI] Escape in Amount (frame N): box left` and `[UI] Esc in window (frame N): ... box used it=True`.
- 1.1.2 Deposit all with `AlwaysKeepEquipped = false` (equipped item taken off first): not tested in game.
- Building/crafting together from the same chests (fix after MP hand check L3, 2026-10-03): logic covered by S16–S19,
  not re-tested with two real players (L3/L5).
- A dedicated server never creates the objects near players (only clients do; the server stores and relays ZDOs), so
  it cannot act as a second player in tests; chests near players are always owned by clients.

### Missing (known limitations, from README / conversation)
- Translations (GitHub issue #2, 1.3.0): every player-visible text goes through `Tr` (`src/Tr.cs`, English table, 257`n  texts); German, Simplified Chinese, Russian and Spanish are embedded files `assets/lang/<Valheim language>.yaml`; a`n  player file `BepInEx/config/StorageCore.translation.<Language>.yaml` overrides single texts (`WriteTranslationFile``n  writes / completes it). Setting `Language` (Auto = game language) and a language button in the core window. Piece`n  names/descriptions are language-independent tokens (`$storagecore_piece_*`) added to Valheim's localization, because`n  Valheim saves known pieces by `m_name`; old English names are carried over on `Player.Load`. Log lines stay English.`n  **Tested 2026-12-17 in game**: all five languages in the core window and controls overlay (after shortening texts that`n  did not fit), hover texts of core/vault/chests, build menu names and descriptions (Spanish), language button, the`n  template file and a user override. Translations were written by Claude: German still needs a review by the user,`n  Chinese/Russian/Spanish have not been checked by native speakers. Vault panel texts not looked at in game.`n- Controller support was proposed for 1.2.0; whether the window works with a controller today is **unclear**.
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
- **Dedicated servers delete ZDOs whose prefab they do not know** in the area they load (`ZNetScene.CreateObjectsSorted`
  → "Destroyed invalid prefab ZDO"). The pieces must therefore always register on a server: since 1.2.0 they are built
  without models when there is no graphics device (`Util.Headless`), which avoids shader/texture work on servers.
- Multiplayer building together (1.2.0): the build menu counts `StorageNetwork.Claimable` chests; right before materials
  are used only held chests count (`VanillaCrafting` "strict": `TryPlacePiece_Prefix`, `DoCrafting_StrictPrefix`), the
  missing chests are claimed and that click is skipped ("place again" / "craft again"). Never built for free.
- Claude Code compiles on the user's PC: `dotnet build StorageCore.csproj -c Release "-p:OutputPath=<scratchpad>\build\"`
  (does not touch `bin\`, `dist\` or the game). Git repo on GitHub (public from the 1.2.0 release on, issues there),
  commits as `theSquareFacedGod`.

## 6. Open questions (user to decide)
- Ideas, not decided: shield/armor style (variant) picker, recipe list via vanilla checks, Repair via vanilla code,
  "Max" for "one of" recipes per quality, translations, controller support, Storage Terminal, core range upgrades,
  upgrader stations, Deep North vault tier.

## 7. Next steps (suggested order)
1. Done 2026-10-04: 1.2.0 released on Thunderstore (tag `v1.2.0`), GitHub repo public with issue forms
   (`.github/ISSUE_TEMPLATE/`), Thunderstore `website_url` points to GitHub. Only branch: `main`.
2. When a friend is available: `storagecore_mptest` + hand checks L3/L5 (building/crafting together).
3. Answer issues; pick the next feature from §6 with the user.
4. 1.3.0 prepared 2026-12-17 on `main` (IME search box for #1, translations for #2, amount-box Esc fix; all tested in
   game): user reviews the German texts, then upload to Thunderstore, tag `v1.3.0`, post the replies in
   `docs/issue-replies-draft.md`, then delete that file.
5. Open issues (2026-12-16): #1 Chinese IME in search (fixed in 1.3.0); #2 translations (done in 1.3.0) and SeneaL UI
   support (closed-source UI mod that replaces the crafting window/build menu; its material counter probably does not
   see core chests - waiting for the reporter to say what breaks).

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
| Screenshots | `Screenshot/` folder; README uses imgur links e4jzTPG, l57PsUs, aHOoxyl, 4Et1CzK, utqQ4MR, Q1LRE0L, and for the vaults mM6VOJW, X38RbiV (glow/fill, green), HuDqGxs (vault panel), 3KTtXCv (Vaults tab) |
| Dev leftovers (project root) | `baked_stone.png`, `baked_stone_n.png`, `material_dump.txt`, `obelisk_debug.txt` – not used by the build |
| Missing | nothing requested as missing |
