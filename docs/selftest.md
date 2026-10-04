# Self-test plan – `storagecore_selftest`

**Status (2026-10-01): implemented in `src/SelfTest.cs` (vault steps S1–S12 + S11b, version A) and run in game: 13/13 passed (world "testmod"). World name must contain "test", all steps run even after a FAIL, stops early only if S1 or S2 fail. Test items are full stacks: `Inventory.AddItem(item, slot)` tops up other non-full stacks of the same item first.**

## Goal
One console command that runs the Rune Vault checks by itself in a test world and writes `[SelfTest] ... PASS/FAIL`
lines to `LogOutput.log`. Rerun after every change instead of testing by hand. Multiplayer cannot be tested
alone; that stays manual (`docs/testplan.md`, two players / local dedicated server).

## Safety rules (the command must never harm a real world)
- Runs only in single player (`ZNet.instance.IsServer()` and no connected peers) **and** with `devcommands` on
  (registered as a cheat command). Refuses otherwise with a message.
- Asks for confirmation: first call prints what it will do, `storagecore_selftest run` starts it.
  Also refuses unless the world name contains "test", and if a Storage Core covers the spot (its chests would take part).
- Builds only its own objects at a free spot 4 m in front of the player (on the ground via
  `ZoneSystem.GetGroundHeight`, so `WearNTear` support does not destroy them). Refuses if any player-built container is
  within the core radius of that spot (other chests would take part in deposits and make counts unpredictable).
- Never writes `StorageCore.cfg`: a different tier table is simulated with an internal override (see Code changes).
- Uses its own items (spawned via `ObjectDB` prefabs), never takes from the player's own stuff: the player's
  inventory is snapshotted before and must be identical after (checked as the last step).
- Cleans up everything it created (vault, forge, crates, dropped items – tracked by reference), also when a step
  fails. Anything it could not remove is logged with its position.

## Steps (each one PASS/FAIL line with the numbers)
| # | Step | Checks |
|---|---|---|
| S1 | Preconditions | single player, devcommands, free spot, prefabs `piece_storagevault`, `forge`, items of the default table exist |
| S2 | Build a vault (instantiate prefab, `Piece.SetCreator`) | `Vault.Is`, tier 1, grid 8x2, no stored rows, `CheckState` clean |
| S3 | Fill all 16 slots (`InvUtil.MoveInto`, known stacks) | 16 stacks, totals per item as put in |
| S4 | Forge next to it, upgrade materials into the inventory, `VaultTiers.TryUpgrade` | tier 2, grid 8x3, stored rows 3, exactly the cost removed from the inventory, `StorageCore_VaultPaid` = cost, all old items in the same slots |
| S5 | Upgrade again (tier 3) | tier 3, grid 8x4, stored rows 4, paid string has both entries |
| S6 | Fill the new rows (rows 3 and 4), save the container (`Util.ContainerSave`) | 32 stacks, ZDO items string written |
| S7 | Simulated login with a smaller table: table override `16=...; 16=...`, then build a fresh `Inventory` with `RowsFor(vault)` rows and `Load` the vault's ZDO items into it (exactly what `Container.Load` does on another client) | rows = 4 (stored rows win), every item back, same slots |
| S8 | Same as S7 but with the table rows only (ignoring the stored rows) | every item back in the same slots, grid grown to the lowest used row (decompiled: `Inventory.Load` keeps items below the grid, `UpdateRows` grows it) |
| S9 | `Vault.DropAll` | vault empty, crate contents = everything that was in it |
| S10 | Removal like the hammer does it: `WearNTear.Remove()` (single player = owner, so `RPC_Remove` → `Destroy(null, blockDrop: false)` → `Piece.DropResources` run at once) | ground drops near the vault = build cost + both upgrade costs, nothing more |
| S11 | No-cost upgrade (`NoCostCheat` on for one upgrade on a second vault) | tier goes up, nothing removed, paid string unchanged, removal refunds only the build cost |
| S13 | `InvUtil.MoveInto` a style-1 stack next to a half stack of style 0 (temporary inventory) | two stacks, styles kept apart (Valheim's public `AddItem(item, slot)` would merge them) |
| S14 | Test network with its own chest + vault (both 10 Stone), deposit 20 Stone with VaultsFirst forced on (no config write) | vault 30, chest 10 |
| S15 | Chest also gets 5 Wood, `MoveIntoVaults` | 2 stacks moved, chest empty and reported, vault 40 Stone / 5 Wood |
| S16 | Building from a chest another player holds (simulated): test core + chest with 10 of a test item no chest in range holds; the chest's ZDO owner is set to a fake client id (all within one frame - Valheim gives chests of absent players back after up to 2 s); a test piece costs 6 | `HaveRequirements` counts them, `TryPlacePiece_Prefix` refuses, the chest is asked for (pending), nothing taken |
| S17 | The test hands the chest back (owner = this client), placing again + `ConsumeResources` like Valheim after placing | allowed, claim finished, 4 left in the chest, inventory unchanged |
| S18 | The chest is "open at another player" (ZDO `inUse` = 1, fake owner, one frame); a piece needing 2 (4 are in the chest); `Take` and `Deposit` on a network of only that chest | seen as open, not counted for building, nothing taken or stored, nothing asked for |
| S19 | The chest is "held by another player" but not open: `Take` directly, then the core window's way (`Ownership.Use`), then the handover | direct take gets 0; `Use` asks and waits (action not run yet); after the handover the action runs and takes 2 |
| S12 | Cleanup + player inventory snapshot | all test objects gone, player inventory identical to the start |

End: `[SelfTest] 20/20 passed` (S11b = removal of the no-cost vault, S13 = item styles, S14 = vaults first, S15 = Move into vaults, S16–S19 = chests of other players, simulated), plus an on-screen message with the result.
S16–S19 report "skipped" (counted as passed) when building/stations do not use chests or Valheim Plus 'Craft From Chest' is on.

## Code changes needed
- `SelfTest.cs` (new): command registration, the steps as a coroutine on the plugin (`StartCoroutine`, waits a few
  frames where Valheim needs them: after instantiating, after drops), PASS/FAIL logging, cleanup in `finally`.
- `VaultTiers`: `internal static string TestTableOverride` – when set, `All` parses it instead of the config
  (cleared in `finally`).
- `VaultTiers.CheckState`: return whether everything was fine (today it only logs), so S2–S7 can assert it.
- No change to normal gameplay code paths; the command does nothing unless typed.

## Checked in `decompiled/` (2026-10-01)
- Console command: `new Terminal.ConsoleCommand(name, help, ConsoleEvent action, isCheat: true)`; the constructor
  registers itself (`commands[name.ToLower()] = this`). Create it in a postfix of the private static
  `Terminal.InitTerminal` (runs once, from `Terminal.Awake`). `isCheat: true` = only with `devcommands`.
- `Container.Load`: `zdo.GetByteArray(ZDOVars.s_items)` (a byte array, not base64) → `new ZPackage(bytes)` →
  `inventory.Load(pkg)` → `UpdateRows()` (grid height = max(`m_height`, lowest used row + 1)). S7/S8 copy this.
- `Player.RemovePiece`: `CanBeRemoved` → `IRemoved.OnRemoved` → `WearNTear.Remove()` → RPC to the owner →
  `Destroy(null, blockDrop: false)` → `Piece.DropResources`. S10 calls `WearNTear.Remove()`.

## Later (not in the first version)
- Core-network steps (deposit/take through `StorageNetwork`, Tidy into vaults) with a test core.
- The same command for the core features (take/store/craft counts), reusing the step framework.

## Multiplayer
`storagecore_mptest` (`src/MpTest.cs`, shared helpers in `src/TestKit.cs`) runs MP1–MP12 between two clients over
the RPC `StorageCore_MpTest` and logs both sides in the host's log. How to run it: `docs/mp-testplan.md`.
