# Test plan – Rune Vaults

Just follow the boxes. When done, tell Claude **"test done"** – Claude reads the log itself.

---

## Every time: install the new build
1. Close Valheim.
2. Double-click `build-quick.bat`.
3. r2modman → Settings → *Import local mod* → `dist\StorageCore-1.2.0.zip`.

---

## Test A – automatic self-test (2 minutes, do this every time)

1. Start Valheim, load your **test world** (its name must contain "test").
2. Stand on open, flat ground **without a Storage Core nearby**. Have **4 free inventory slots**.
3. Press **F5**, type:
   ```
   devcommands
   ```
   then:
   ```
   storagecore_selftest run
   ```
   then press **F5** again to close the console.
4. Watch: a vault, a forge, a core and a chest appear in front of you, change, and disappear again (a few seconds).
   A message "Taking the materials from the Storage Core chests - place again" may flash: that is part of the test.
5. A message in the middle of the screen says **"Storage Core self-test: 20/20 passed"**
   (or how many failed).
6. Quit the game. Say **"test done"**.

Nothing else to do – the result and all details are in the log.

---

## Test B – by hand (only when Claude asks for it)

Things the self-test cannot see (looks, menus, multiplayer).

| # | Do this | Look for |
|---|---|---|
| B1 | Hammer → **Crafting** tab | "Rune Vault" is there (grey block icon) |
| B2 | Build 3 vaults: 2 side by side, 1 on top | all three snap and stay |
| B3 | Look at a vault | text shows tier, slots, `[E]` and `[U]` |
| B4 | Press **E** on a vault | small window with Upgrade / Drop all / Close; **Esc** closes it |
| B5 | Core window → **Deposit all** | items land in the vaults |
| B6 | Hammer: remove a **full** vault | refused, message "Empty the Rune Vault first" |
| B7 | **E** → **Drop all items** (click twice) | floating crates next to the vault |
| B8 | Upgrade a vault a few times (**U**, `nocost` is fine) | the metal parts change look per tier |
| B9 | Core window → **Vaults** tab | every vault listed with tier, slots, next upgrade; click a row = it glows; Upgrade works |
| B10 | Put a few items in a normal chest near the core → Vaults tab → **Move into vaults** | the chest is emptied into vaults and glows |
| B11 | (Valheim Plus) smelter with auto-fuel next to a vault holding coal and ore | the smelter takes from the vault; bars land in the vault |
| B12 | Fill one vault, leave one empty; change the core's colour dots | full vault glows brighter; both vaults take the core's colour within ~1 s |

Write down the numbers that looked wrong, then say **"test done"**.
