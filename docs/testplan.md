# Test plan – Rune Vault fixes (commit 2a73488 and later)

Covers: vault size stored on the vault (`StorageCore_VaultRows`), the unlock check, the new `[Vault]` log line.
Follow the steps, then upload `BepInEx\LogOutput.log` and note the test numbers where something looked wrong.

## Setup
1. Close Valheim, run `build-quick.bat`, import the zip into r2modman (or copy the DLL).
2. In `BepInEx\config\StorageCore.cfg`: `[7 - Debug] LogEveryTransfer = true`. Leave `VaultTiers` at the default.
3. Use a **test world** (single player). Console (F5): `devcommands`. `nocost` toggles free building.
4. Build a Storage Core, a workbench and a **forge** next to each other. Turn `nocost` **off** again before
   upgrading (a free upgrade is not recorded for the refund – that is intended).

## T1 – Unlock check
1. Load the character, wait ~15 s.
   - Expect: `Rune Vault: in hammer yes (...), known ..., requirements known ..., materials not discovered yet: ...`
   - If the vault was not known yet: also `Rune Vault: unlocked for this character` or `... not unlocked yet ...`.
2. Back to the main menu, load **another character** (without closing the game), wait ~15 s.
   - Expect: the `Rune Vault: in hammer ...` line again (before the fix it only came once per game launch).

## T2 – New vault, upgrade
1. Build a **new** Rune Vault within the forge's range. ~2 s later:
   - Expect: `[Vault] Rune Vault at (x, y, z): tier 1, grid 8x2 (16 slots), stored rows none, table rows 2 (local table), 0 stacks / 0 items, last used row 0, owner yes`
2. `spawn Bronze 4`, `spawn FineWood 10`, pick them up, look at the vault, press **U**.
   - Expect message: `Rune Vault upgraded to tier 2 (24 slots)`.
   - Expect log: `[Transfer] Vault upgrade: tier 1 -> 2, 24 slots, paid Bronze:4,FineWood:10`, then
     `[Vault] ...: tier 2, grid 8x3 (24 slots), stored rows 3, table rows 3 ...`
3. `spawn Iron 6`, `spawn Stone 10`, press **U** again → tier 3, `grid 8x4 (32 slots), stored rows 4`.

## T3 – Vault keeps its size when the table gets smaller (the main fix)
**Only with the vault built in T2.** Vaults upgraded with older builds have no stored size and *would* shrink.
1. Make the T2 vault the only chest in the core's range (or exclude the others with **K**).
2. Fill it through the core window until the **4th row** is used, i.e. the vault's hover text shows at least
   `25/32 slots`: e.g. `spawn Wood 700` → Deposit all, `spawn Stone 700` → Deposit all, repeat if needed
   (items in your hotbar are not deposited). Note the Wood and Stone counts the core window shows.
3. Quit to desktop. In `StorageCore.cfg` set `VaultTiers = 16=Bronze:1@forge; 16=Iron:1@forge`
   (both tiers only 16 slots – smaller than the vault).
4. Start the game, load the world, wait ~5 s.
   - Expect: `[Vault] ...: tier 3, grid 8x4 (32 slots), stored rows 4, table rows 2 (local table), ... last used row 4`
   - Expect: **no** `[Safety]` line. Core window shows the same item count as in step 2.
5. Take 1 Wood out and put it back (the vault gets saved). Quit, start again: still all items, still `grid 8x4`.
6. Quit and set `VaultTiers` back to the default (delete the line; it is recreated on the next start).

## T4 – Refund
1. E on the T2 vault → **Drop all items** (items go into crates). Remove the vault with the hammer.
   - Expect on the ground: the build cost (10 Wood, 10 Stone) **plus** 4 Bronze, 10 FineWood, 6 Iron, 10 Stone.
   - Expect log: `[Transfer] Vault refund: 30 upgrade materials dropped (Bronze:4,FineWood:10;Iron:6,Stone:10)`

## Any test – lines that always mean a problem
- `[Safety] Rune Vault at ...: grid has N rows but the vault was upgraded to M rows`
- `[Safety] Rune Vault at ...: N item stack(s) lie outside its 8xR grid`
- `[Safety] ... Correcting ...` or `Storage Core fixed an item count mismatch` on screen
- any `Exception` mentioning StorageCore
