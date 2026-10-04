# Rune Vaults – feature spec (planned, not implemented)

Agreed with the user on 2026-09-30 in a design chat (outside Claude Code). This is the brief for implementing it.
Numbers marked *suggestion* are starting values for balancing; items marked **verify** must be checked in the game
code (`decompiled/`, the real `assembly_valheim.dll`) or in game before relying on them. Follow CLAUDE.md as usual:
present the plan per phase and wait for the user's OK before coding.

## 1. Goal
Valheim chests are small, so bases end up with dozens of them. Rune Vaults replace "many chests" with a few themed,
**upgradeable** storage blocks that belong to the Storage Core: same look as the obelisk, bigger capacity per block,
upgraded **in place** (no emptying, no rebuilding).

Rejected alternative (for the record): "Rune Cells" that store item types + counts instead of slots
(Refined-Storage-style). The user rejected it – custom storage format, invisible to other mods, lost items if the mod
is removed, special cases for gear. Vaults stay normal Valheim containers.

## 2. Decisions (user, 2026-09-30)
1. **Network-only**: E on a vault does not open Valheim's chest window. It opens a small **vault panel** (info +
   upgrade + **"Drop all items"** button) so a vault can be emptied without a core, e.g. while rebuilding a house.
2. **Tiers follow the biomes, including the Deep North (Valheim 1.0)** – 8 tiers, see §4.
3. **Upgrade both ways**: hover key on the vault **and** a button in the Storage Core window.
4. **Refund everything** on deconstruction: base build cost **and all upgrade materials paid** (no loss of limited
   world resources).
5. **Stackable** blocks (snap onto each other / side by side) and **vaults first** for Deposit and Tidy.

## 3. Core idea: one prefab, tier on the ZDO, grid grows by rows
- One build piece, prefab name **`piece_storagevault`** (fixed once released – saves depend on it). Not one prefab per tier.
- Underneath it is a normal `Container` (clone of `piece_chest_wood`, visuals replaced like `CorePiece.MakeObelisk`).
  Everything existing works unchanged: `Registry`, `StorageNetwork`, filters/tags (L), exclude (K), Tidy, Refill,
  crafting from chests, `Ownership`, `Safety`.
- Tier = ZDO int **`StorageCore_VaultTier`** (1–8, missing = 1). Width fixed at **8**, height = rows of the tier.
- Rows = ZDO int **`StorageCore_VaultRows`**, written at every upgrade (missing = use the table). The grid is
  `max(stored rows, table rows of the tier)`: the table can differ between clients (the server's table only arrives
  after spawning, a server without the mod syncs nothing, admins can edit it), and a grid loaded smaller than saved
  would lose its empty rows (capacity) – items are never lost that way (checked 2026-10-01, see section 11). Rows and items travel in the same ZDO, so every client
  sizes the vault correctly before any setting is read.
- **In-place upgrade = only the ZDO tier and the grid height change.** Items keep their slots; nothing moves.
- **Never shrink.** A tier's size may never go down (config validation: rows must not decrease from tier to tier;
  on load use `max(stored inventory extent, tier rows)`).

### Why this is safe (checked in `decompiled/`)
- `Container.Awake` creates `new Inventory(m_name, m_bkg, m_width, m_height)` and only loads the items later in
  `CheckForChanges` (`InvokeRepeating`, first call right after Awake) → a **`Container.Awake` postfix** can set the
  grid size from the tier before the first load. `Registry.Container_Awake_Postfix` already exists.
- **Correction (checked by Claude Code, 2026-09-30):** growing only the `Inventory` is not enough. Every
  `Container.Load` calls `Container.UpdateRows()`, which sets the inventory height back to
  `max(Container.m_height, lowest used row + 1)` – an upgrade would shrink back on the next load. Instead set the
  vault's own **`Container.m_height`** (public field) to the tier's rows **and** call the public
  `Inventory.SetHeight(rows)`. Then Valheim keeps the size by itself; no reflection needed. The width stays at the
  prefab's `Container.m_width = 8` and must never change.
- `Inventory.Load` adds items with `skipValidPositionCheck = true`, but that only skips the **height** check → items
  in rows below the grid are **kept**, items beyond the width are not. So a client that has not grown its grid yet
  still has every item (width fixed at 8).
- When another player upgrades, the tier change is a ZDO data change → `Container.Load` runs on the other clients →
  a **`Container.Load` prefix** (vaults only) sets `m_height` from the tier first. Also re-apply in the vault
  component every ~1 s (like `ObeliskColor`), cheap.
- `Container.DropAllItems(GameObject)` is **private** (use `AccessTools` or the same loop; phase 1 uses its own loop).

### Rejected upgrade approach
Destroy the old piece and spawn a new tier prefab with the items moved over: item-loss risk (especially multiplayer),
new ZDO (filters lost), more prefabs. Don't.

### Old vanilla chests
Cannot be converted in place (different prefab). Instead a **"Move into vaults"** action (§7) empties normal chests
into vaults; then the player removes the empty chests.

## 4. Tiers (*suggestion*, server-synced, configurable)
Width 8 everywhere; +8 slots per tier; stays under ~80 slots because Valheim sends the whole inventory on every change
(more capacity = more vaults, not bigger ones). For comparison, vanilla chests (from memory, **verify**): wood 10,
reinforced 24, black metal 32.

| Tier | Biome | Name (*suggestion*) | Slots | Cost to reach this tier (*suggestion*) | Station in range | Look |
|---|---|---|---|---|---|---|
| 1 | Meadows | Timber Vault | 16 (8×2) | build cost: Wood 10, Stone 10 | Workbench | stone block, wood frame, 1 rune |
| 2 | Black Forest | Bronze-bound Vault | 24 | Bronze 4, FineWood 10 | Forge | bronze bands, 2 runes |
| 3 | Swamp | Iron-bound Vault | 32 | Iron 6, Stone 10 | Forge | iron bands + rivets, 3 runes |
| 4 | Mountains | Silver Rune Vault | 40 | Silver 6, Obsidian 6 | Forge | silver trim, 4 runes |
| 5 | Plains | Black Metal Vault | 48 | BlackMetal 8, LinenThread 6 | Forge (or Artisan table) | dark metal, 5 runes |
| 6 | Mistlands | Eitr Vault | 56 | BlackMarble 10, Eitr 4 | Black forge / Galdr table | black marble, eitr glow |
| 7 | Ashlands | Flametal Vault | 64 | FlametalNew 6, … | Black forge | flametal edges |
| 8 | Deep North | Frost Vault (*name open*) | 72 | **verify**: Deep North materials (e.g. `Gold`, frozen fuel?) | **verify**: Deep North station | frost/gold trim, full glow |

Known facts for the Deep North tier: the user's logs show prefab/item names `Gold`, `Coins`, `FrozenKingDrop`
(used by another mod's recipes), and Valheim Plus mentions stations `$piece_frostfoundry` (Frost Foundry) and
`$piece_frostkiln` (Frigid Kiln, makes Frozen Fuel from ice). Which crafting station is the Deep North's "forge" and
which materials fit is **unclear** – check `ObjectDB`/`ZNetScene` prefab lists (a temporary debug dump is fine) and ask
the user before fixing the numbers. Station prefab names to **verify**: `piece_workbench`, `forge`,
`piece_artisanstation`, `blackforge`, `piece_magetable`.

Config idea: one string entry `VaultTiers` in `4 - Piece`, e.g.
`16:Wood*10+Stone*10@piece_workbench;24:Bronze*4+FineWood*10@forge;...` (format free, must be validated).
**Server-authoritative**: add to `ConfigSync` (packet version 5; older clients ignore extra fields) – every client must
use the same slots per tier. Tier 1 cost = the piece's `m_resources` (like `CorePiece.ParseRecipe`).

## 5. Upgrading
Two entry points, one implementation (e.g. `VaultUpgrade.TryUpgrade(vault, useNetwork)`):
- **Hover key** (new config key, *suggestion* `U`): hover text `Rune Vault – Tier 2 · 18/24 slots · [U] Upgrade: 6 Iron, 10 Stone`.
  Materials from the inventory, plus the network if a core covers the vault (same rule as building).
- **Storage Core window**: Upgrade button per vault in the vault list (§7); materials from inventory + network.

Steps:
1. Next tier exists; required station in range of the vault (`CraftingStation.HaveBuildStationInRange(name, pos)` /
   `FindClosestStationInRange` exist – **verify** semantics, e.g. station level).
2. `Ownership.Use([vault] + chests holding the materials, ...)` – the vault must be owned by this client.
3. Check and take materials (inventory first, then chests), wrapped in `Safety` like crafting.
4. Set `StorageCore_VaultTier` = tier+1 and `StorageCore_VaultRows` = the new row count, append the paid materials to ZDO string **`StorageCore_VaultPaid`**
   (e.g. `Bronze:4,FineWood:10;Iron:6,Stone:10`), grow the grid, save the container (`Util.ContainerSave`), update visuals,
   play a vanilla craft effect, message "Vault upgraded to tier 3 (32 slots)".
5. No downgrades. No partial upgrades (all materials or nothing).

## 6. Vault panel (network-only interaction)
- Patch `Container.Interact` (prefix, vaults only): open the **vault panel** instead of `RPC_RequestOpen`.
  Also refuse vanilla `RPC_RequestOpen`/stack/take-all for vaults (the `Ownership` prefixes already exist – extend them),
  so no client ever opens a vault in Valheim's chest window.
- Panel (small uGUI via `UIFactory`, theme-aware): name + tier, `used/total` slots, filter/tag (`ChestFilter.Describe`),
  next tier cost + station + **Upgrade** button, **Drop all items** button (two-step confirm: "Click again to drop N items").
  Info works without a core; Upgrade/Drop claim the vault via `Ownership.Use`.
- **Drop all items**: move the contents into loot crates at the vault – Valheim's own pattern is
  `Container.DropAllItems(m_destroyedLootPrefab)` (spawns as many crates as needed, `Inventory.MoveAll`). Which crate
  prefab (ship `CargoCrate`?) and whether crates or ground drops despawn is **verify**; fallback: vanilla ground drops.
  Wrap in a `Safety` count (items in vault + crates before/after).
- Hover text replaces the vanilla chest hover for vaults (keep the existing K/L hints from `Registry.Container_GetHoverText_Postfix`).

## 7. Storage Core integration
- **Vault list** in the core window (new tab or section, UI decision in the plan): every vault in range with tier,
  fill, filter, Upgrade button, Locate (`Locator.Highlight`).
- **Vaults first**: `StorageNetwork.Deposit` – within each existing pass (filter specificity, holders, any chest) prefer
  vaults over normal chests. `Tidy` – after pass 1, move items from **normal** chests into vaults with room that accept
  them (respect filters; never move out of a chest whose filter accepts the item more specifically). The existing
  filter precedence (item > Smelter > tag) still decides first.
- **"Move into vaults"** button (migration): run the vault part of Tidy for everything in normal chests, report
  "Moved N stacks, X chests are now empty".
- Crafting/building from chests needs no change (vaults are containers).

## 8. Safety rules
- **Not removable while not empty**: patch `Container.CanBeRemoved` (postfix, vaults only) → false when
  `NrOfItems() > 0`, message "Empty the vault first (Drop all items in its panel)". Vanilla only blocks this for
  private chests (checked: `Container.CanBeRemoved`).
- **Destroyed by damage**: set `Container.m_destroyedLootPrefab` so `Container.OnDestroyed` puts the contents into
  crates instead of scattering them (checked: `Container.DropAllItems(GameObject)` loops until empty).
- **Refund**: vanilla `Piece.DropResources` refunds `m_resources` (tier 1 cost; skipped with the free-build global key;
  `/3` if not player-built). Postfix for vaults: also drop everything in `StorageCore_VaultPaid` the same way
  (use `Piece.m_destroyedLootPrefab` path if set). **verify** that `DropResources` also runs when a piece is destroyed
  by damage (the user wants a full refund in both cases – confirmed: damage refunds too).
- Durability: `WearNTear.m_health` per tier (*suggestion* stronger per tier). Material type (`m_materialType`) affects
  structural support when stacking – choose and test stacking height (the user runs Valheim Plus with changed
  structural integrity).

## 9. Look (built in code, like the obelisk)
- New `VaultBuilder` reusing the obelisk parts: `StoneBake` stone, `Textures.Iron()`, emissive rune materials
  (`ObeliskBuilder.Emissive`, `GlowSpecs`), `CombineStatic`. Refactor shared helpers (`MeshBuilder`, `FindShader`,
  `Lit`, `Emissive`) into internal shared code only as far as needed.
- Shape (*suggestion*): about 1 m cube (fits Valheim's 1/2 m building grid), chamfered stone block, band frame, rune strip
  on the front, small crystal or rune cap on top. **Snap points**: child transforms tagged `snappoint` (checked:
  `Piece.GetSnapPoints` uses `CompareTag("snappoint")`) on corners/edges so vaults stack and sit side by side.
- Per tier: band material/colour changes, number of lit runes = tier, tier 6+ extra glow. Rebuild or toggle child parts
  when the tier changes (keep it cheap; no rebuild every frame).
- **Fill glow**: rune strip brightness by fill ratio (MaterialPropertyBlock, update on inventory change or every ~1 s).
- Glow colour: default `ObeliskGlowColor`; following the colour of the nearest core is an option (**open**, ask user).
- Build-menu icon: new embedded PNG like `assets/piece_icon.png` (concept art prompts: `docs/vault-concept-art.md`).

## 10. Compatibility and risks
- **Valheim Plus `[Inventory]` settings** resize vanilla chests (the user has `woodChestColumns = 8`). The vault clones
  `piece_chest_wood` → **verify** V+ does not resize it (V+ probably matches by name; give the vault its own `m_name`).
  Our tier size must win.
- Other mods that read container sizes or patch `Container.Interact` may show the vault oddly – acceptable.
- Multiplayer: every client must have the same version (1.1.2 warns) and the same tier table (server-synced).
- Mod removed: vault ZDOs stay in the world, contents unreachable until the mod is back (**unclear** exact behaviour;
  mention in README known limitations).
- ZDO keys / prefab name fixed forever once released: `piece_storagevault`, `StorageCore_VaultTier`, `StorageCore_VaultPaid`,
  `StorageCore_VaultRows`.

## 11. Suggested phases (plan each with the user first)
Status (2026-10-01, branch `vaults`): **phases 1 and 2 implemented and tested in single player** – build, panel,
Drop all (crates), not removable while full, upgrades 1→7 (station checks), refund of upgrade materials. Stacking
fixed twice (collision on the `piece` layer; `WearNTear.m_supports = true` – the chest clone had `false`, Valheim then
refuses pieces on top) – the second fix is **tested (stacking works, 2026-10-01)**. Tier looks by material (timber, bronze, iron, silver,
black metal, marble + eitr glow, flametal + glow), carved runes; user: all 7 tiers "good enough for now". Decisions taken for phase 1:
1 m cube with cut corners like the obelisk, same build-menu tab as the Storage Core (Crafting – vanilla has no
"Storage" tab), cost Wood 10 + Stone 10 at the workbench (`VaultBuildCost`, server-synced, config packet v5), chest
support material kept (wood), build-menu icon drawn in code, version 1.2.0 (dev). A vault is unlocked right after
spawning (Valheim otherwise only checks for new pieces when the inventory changes).

Later on 2026-10-01 (branch `ccr-6407e357-75g2a1` = `vaults` + 2 commits, **not compiled or tested yet**; a syntax check
without the game DLLs passed): row count stored on the vault (`StorageCore_VaultRows`, see section 3), unlock check once
per loaded character with an honest log line, `[Vault]` state line per vault (LogEveryTransfer) and `[Safety]` warnings
for a grid smaller than the stored rows / items outside the grid. Test steps: `docs/testplan.md`.
Compiled against the game DLLs without errors and tested 2026-10-01: T3 (smaller table → the vault kept 8x4 and all
703 items, no `[Safety]` line) passed; T4 refunded only tier 2 because tier 3 had been upgraded with `nocost` (intended).
Checked in `decompiled/` (2026-10-01):
(1) `Inventory.Load` adds with `skipValidPositionCheck = true`, which only skips the **height** check: items below the
grid are kept, items with `x >= width` or a negative position are dropped. `Container.Load` then calls `UpdateRows()`,
which grows the grid to the lowest used row – a too-small table costs empty rows, never items (the width must stay 8).
(2) `Inventory.SetHeight` only sets `m_height` (no `Changed()`), and `Container.OnContainerChanged` saves only
`if (!m_loading && IsOwner())` – growing the grid in the `Container.Load` prefix cannot save stale contents.
(3) `Container.Load` returns early when `DataRevision == m_lastRevision` (and while the chest is open).
(4) `Player.UpdateKnownRecipesList` only reads the piece tables of items in the player's **inventory**
(`Inventory.GetAllPieceTables`): without a hammer in the inventory the vault is not unlocked.

1. **Vault piece, tier 1**: prefab, model v1, network-only interact + vault panel (info, Drop all), hover text,
   not-removable-while-full, loot crates on destruction, snap points. Test: build, fill via core, drop all, remove.
2. **Tiers + in-place upgrade**: tier table (config + `ConfigSync` v5), Awake/Load resize patches, hover-key upgrade,
   `StorageCore_VaultPaid` + full refund, tier visuals. Test: upgrade a full vault, other player sees new size, remove → refund.
3. **Core integration**: vault list + Upgrade in the window, vaults-first Deposit/Tidy, "Move into vaults". **Implemented 2026-10-01 (not tested in game yet):** Vaults tab (list nearest first, next-upgrade materials, Upgrade button, click = Locate), VaultsFirst deposit order (filtered chests > vaults holding the item > vaults with room > chests holding it > any chest), `StorageNetwork.MoveIntoVaults` (filters respected, emptied chests glow), Ctrl+Craft max for one-of recipes per ingredient and quality, self-test S14/S15. Tidy unchanged (decided). Valheim Plus machines (auto-fuel/deposit) find vaults: they search the `piece` layer for public, player-built containers (checked in the V+ DLL) – tested in game 2026-10-01: a V+ smelter pulled coal and copper ore from a vault and put the copper back into it. Self-test 16/16, Move into vaults and Locate tested OK; upgrades through U, the vault panel and the Vaults tab tested OK (default table, exact costs, "Missing: ..." when short).
4. **Polish + release**: fill glow, colour, icon, README/CHANGELOG (only real features), multiplayer test with two players. **2026-10-01:** fill glow + colour of the nearest core done (Vault.UpdateGlow, MaterialPropertyBlocks on the vault glow materials only, update only when colour or 10 % fill step changes); build-menu icon drawn in code. Tested in game 2026-10-01: self-test 16/16, glow follows the core colour (B12). **2026-10-03/04:** multiplayer test with a friend 12/12 (hosted; L1, L2, L4 fine; L3 led to the building-together fix), self-test 20/20 (S16–S19 simulate other players' chests), dedicated server check 5/5, screenshots in the README. Released as 1.2.0 (L3/L5 with two real players not re-tested after the building-together fix; covered by S16–S19).

## 12. Test checklist (per phase, single player first, then two players)
- Upgrade a vault that is full: all items still there, same slots, new rows empty.
- Other player's client: sees the new tier size within ~1 s, can take items from the new rows via the core.
- Try to remove a non-empty vault → refused; Drop all → crates; remove empty vault → base + all upgrade materials back.
- Destroy a full vault (e.g. debug damage) → contents in crates.
- Vault filters (L) and exclude (K) work; Deposit prefers vaults; Tidy/"Move into vaults" empties normal chests.
- Valheim Plus `[Inventory]` settings on: vault size still follows the tier.
- `Harmony: N patches applied, 0 failed`; no `[Safety]` corrections in the log.

## 13. Open questions for the user (ask when planning)
Answered 2026-10-01 for phase 2: use the tier table of §4 as a start; **leave the Deep North tier out for now**
(7 tiers until its materials are known); **full refund also when destroyed by damage**.

- Final tier costs/stations, and the Deep North tier's materials, station and name.
- Vault list: new tab in the core window, or a section in the Storage tab?
- Glow colour: fixed default, own colour swatches per vault, or follow the nearest core?
- Refund also when destroyed by damage (not only when deconstructed)?
- Vault footprint (1 m cube vs 2 m wide) and max stack height.
