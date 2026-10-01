# Multiplayer test plan – Storage Core 1.2.0

Two players: **You** (host – you start the world) and **Friend** (joins).
Just follow the steps. Write down the **number** of any step that looked wrong. About 30–45 minutes.

---

## Setup (before you start)

**You:**
1. Close Valheim, double-click `build-quick.bat`.
2. Send your friend **two files** from the `dist` folder:
   - `StorageCore-1.1.2.zip` (only for step M1)
   - `StorageCore-1.2.0.zip`
3. r2modman → Settings → *Import local mod* → `StorageCore-1.2.0.zip`.
4. In `BepInEx\config\StorageCore.cfg`: `LogEveryTransfer = true`.

**Friend:**
1. Needs the same mods as you (at least BepInEx; Valheim Plus too if you use it).
2. r2modman → Settings → *Import local mod* → **`StorageCore-1.1.2.zip`** first (yes, the old one – for step M1).
3. Start Valheim once, quit, then in `BepInEx\config\StorageCore.cfg` set `LogEveryTransfer = true`.

**You:** start your test world with **"Start server"** ticked (so your friend can join).
Build next to each other: **1 Storage Core**, **2 normal chests**, **3 Rune Vaults**, a **workbench** and a **forge**.
Put some wood, stone, bronze, fine wood and iron into the chests.

---

## M1 – Version warning (friend on the old version)
| Do | Look for |
|---|---|
| Friend joins your world with **1.1.2** | **both** of you see a message in the middle of the screen: *"Storage Core version mismatch: … has 1.1.2, you have 1.2.0"* |

Then **Friend:** quit, r2modman → import **`StorageCore-1.2.0.zip`** (replaces 1.1.2), join again.
| Friend joins with **1.2.0** | **no** version message this time |

---

## M2 – Both at one core
| # | Do | Look for |
|---|---|---|
| M2a | Both open the **same core** (E) at the same time | both windows show the same items |
| M2b | Both take items (click) and store items (click in your inventory) – take turns, then both fast at once | the other window updates within ~1 s, nothing disappears or doubles |
| M2c | Both press **Deposit all** at almost the same moment | items land in the chests, no message *"fixed an item count mismatch"* |

## M3 – Chest open by the other player
| # | Do | Look for |
|---|---|---|
| M3a | Friend opens a **normal chest** (E, the normal Valheim chest window) and keeps it open | – |
| M3b | You take an item in the core window that is **only** in that chest | message *"in use by someone else"* (nothing taken) |
| M3c | Friend closes the chest, you try again | now it works |

## M4 – Vault upgrade, seen by the other player
| # | Do | Look for |
|---|---|---|
| M4a | You put items into a vault (Deposit all), then upgrade it: look at it, press **U** | message *"upgraded to tier 2 (24 slots)"* |
| M4b | Friend looks at the same vault | hover text shows **tier 2, …/24 slots** within ~2 s |
| M4c | Friend opens the core → **Vaults** tab | the vault shows tier 2; friend can take items from it |
| M4d | Friend upgrades the **same** vault to tier 3 (U) | works; you see tier 3 |

## M5 – Building next to each other
| # | Do | Look for |
|---|---|---|
| M5a | Empty your inventories of wood/stone (store everything) | – |
| M5b | Both stand in the core's range with the hammer. **You** build wood floors, **Friend** builds stone floors, ~5 each, at the same time | both can build, materials come out of the chests, no stutter |

## M6 – Vault panel and removing
| # | Do | Look for |
|---|---|---|
| M6a | Friend: E on a vault with items → **Drop all items** (click twice) | crates appear; **you** see them too |
| M6b | You: remove that (now empty) vault with the hammer | build cost + upgrade materials drop; friend sees the vault gone |
| M6c | Friend: try to remove a **full** vault | refused, *"Empty the Rune Vault first"* |

## M7 – Colour and glow
| # | Do | Look for |
|---|---|---|
| M7 | You change the core's **colour dots** | Friend sees the obelisk **and** the vaults change colour within ~1 s |

## M8 – Move into vaults
| # | Do | Look for |
|---|---|---|
| M8 | Friend: core → **Vaults** tab → **Move into vaults** | normal chests get emptied into vaults; empty chests glow; you see the same contents |

---

## When you are done
1. Both quit the game.
2. **Friend:** send your log file to the host:
   `%APPDATA%\r2modmanPlus-local\Valheim\profiles\<your profile>\BepInEx\LogOutput.log`
   (paste the path into the Windows Explorer address bar).
3. **You:** save the friend's file as `logs\friend.log` in the project folder (that folder is never uploaded).
4. Tell Claude **"mp test done"** plus the numbers that looked wrong. Claude reads both logs.
