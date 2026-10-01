# Self-test plan – `storagecore_selftest` (not implemented yet)

**Status: plan only, agreed in principle 2026-10-01, implement after the manual test (`docs/testplan.md`) passed.**

## Goal
One console command that runs the Rune Vault checks by itself in a test world and writes `[SelfTest] ... PASS/FAIL`
lines to `LogOutput.log`. Rerun after every change instead of testing by hand. Multiplayer cannot be tested
alone; that stays manual (`docs/testplan.md`, two players / local dedicated server).

## Safety rules (the command must never harm a real world)
- Runs only in single player (`ZNet.instance.IsServer()` and no connected peers) **and** with `devcommands` on
  (registered as a cheat command). Refuses otherwise with a message.
- Asks for confirmation: first call prints what it will do, `storagecore_selftest run` starts it.
  *(Open question: also refuse unless the world name contains "test"?)*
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
| S8 | Same as S7 but with the table rows only (ignoring the stored rows) – **informational, not PASS/FAIL** | tells whether Valheim's `Inventory.Load` drops items outside the grid (answers open question 1 for good) |
| S9 | `Vault.DropAll` | vault empty, crate contents = everything that was in it |
| S10 | Removal like the hammer does it: `Piece.DropResources()` then `ZNetScene.Destroy` | ground drops near the vault = build cost + both upgrade costs, nothing more |
| S11 | No-cost upgrade (`NoCostCheat` on for one upgrade on a second vault) | tier goes up, nothing removed, paid string unchanged, removal refunds only the build cost |
| S12 | Cleanup + player inventory snapshot | all test objects gone, player inventory identical to the start |

End: `[SelfTest] 11/11 passed` (S8 not counted), plus an on-screen message with the result.

## Code changes needed
- `SelfTest.cs` (new): command registration, the steps as a coroutine on the plugin (`StartCoroutine`, waits a few
  frames where Valheim needs them: after instantiating, after drops), PASS/FAIL logging, cleanup in `finally`.
- `VaultTiers`: `internal static string TestTableOverride` – when set, `All` parses it instead of the config
  (cleared in `finally`).
- `VaultTiers.CheckState`: return whether everything was fine (today it only logs), so S2–S7 can assert it.
- No change to normal gameplay code paths; the command does nothing unless typed.

## To verify in `decompiled/` before writing it
- How a mod registers a console command in Valheim 1.0.16: `Terminal.ConsoleCommand` constructor (name, help,
  delegate, isCheat …) and when it is safe to create it (e.g. a postfix of `Terminal.InitTerminal`).
- `Container.Load`: how it reads the items (`ZDOVars.s_items`, base64 → `ZPackage` → `Inventory.Load`), to copy it in S7/S8.
- `Player.RemovePiece`: the exact order (`DropResources`, then destroy), so S10 mimics the hammer.

## Later (not in the first version)
- Core-network steps (deposit/take through `StorageNetwork`, Tidy into vaults) with a test core.
- The same command for the core features (take/store/craft counts), reusing the step framework.
