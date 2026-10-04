# Multiplayer test plan – Storage Core 1.2.0

Two ways:
- **Solo, with a local dedicated server** (no friend needed, ~3 minutes once set up) – see the section *Solo test* at the
  end. Tests the multiplayer behaviour between your game and a real server, and the dedicated server itself.
- **With a friend** in a world you host (below) – also covers what only a second *player* can do (L1–L5).

Two players: **You** (host – you start the world) and **Friend** (joins).
The mod tests itself: one command each, about **1 minute**, then 5 short things to look at. About 10 minutes in total.
Only **your** log is needed – your friend sends nothing.

---

## Setup

**You:**
1. Close Valheim, double-click `build-quick.bat`.
2. Send your friend `dist\StorageCore-1.2.0.zip`.
3. r2modman → Settings → *Import local mod* → `StorageCore-1.2.0.zip`.
4. Optional (more detail if something fails): in `BepInEx\config\StorageCore.cfg` set `LogEveryTransfer = true`.

**Friend:**
1. Same mods as you (at least BepInEx; Valheim Plus too if you use it).
2. r2modman → Settings → *Import local mod* → `StorageCore-1.2.0.zip`.

**You:** start a world whose **name contains "test"**, with **"Start server"** ticked. Friend joins.
Stand next to each other on **flat, open ground** (the test builds 5 things in a row, 4 m in front of you).

---

## T – Automatic test (1 minute)

| Who | Type |
|---|---|
| Friend | open the chat (Enter) and type `/storagecore_mptest join` – no console or devcommands needed |
| You | console (F5): `devcommands`, then `storagecore_mptest run` |

**Look for:** at the end, a message in the middle of your screen: **"Storage Core MP test: 13/13 passed"**.
Your friend sees *"version mismatch … 0.0.0-mptest"* during the test – that is part of the test (expected).

What it checks, for the record: the friend has all pieces and the same settings (MP0), same version (MP1), the version
warning (MP2), taking from the friend's chest (MP3–MP4),
a chest the friend has open is refused (MP5–MP6), a vault upgrade is seen by the friend (MP7), storing at the same
moment loses or doubles nothing (MP8), the core colour reaches the friend (MP9), the friend's *Drop all* (MP10),
removing a vault the friend owns + refund (MP11), everything cleaned up (MP12).

---

## Look at it yourselves (5 checks)

Build next to each other: **1 Storage Core**, **1 normal chest**, **1 Rune Vault**. Put some wood and stone into the chest.
No-cost mode must be **off** for L3 (type `nocost` in the console if you turned it on).

| # | Do | Look for |
|---|---|---|
| L1 | You change the core's **colour dots** | Friend sees the obelisk **and** the vault change colour |
| L2 | Both open the **same core** (E) and take / store a few items at the same time | the other window updates within ~1 s, nothing disappears or doubles |
| L3 | Both build ~10 wood floors next to each other in the core's range, at the same time (no wood in your inventories) | both can build, the wood comes out of the chest. Sometimes a click says *"Taking the materials from the Storage Core chests - place again"* (the other player just used the chest) - the next click builds |
| L4 | Friend: store something in the vault (core window), then **E** on the vault, then try to remove it with the hammer | E opens the vault panel; removing is refused: Valheim's *"can't remove this right now"* in the middle, *"Empty the Rune Vault first"* top left |
| L5 | Both stand at the workbench and craft a few wooden items (e.g. clubs) with wood only in the chest | both can craft; sometimes *"... - craft again"* |

**Tip:** turn on `LogEveryTransfer = true` in `StorageCore.cfg` on **both** PCs for this test. While your friend is
joined (30 minutes, or until `/storagecore_mptest stop`), their Storage Core log lines are copied into **your** log as
`[Friend]` lines - only this mod's lines, no names - so nobody has to send a file.
If something looks wrong in the world, type `storagecore_dump` (console, or `/storagecore_dump` in chat): it writes the
state of the cores and chests around you into the log.

---

## When you are done
Tell Claude **"mp test done"** plus the numbers (L1–L5) that looked wrong. Claude reads your log.

---

## Solo test – your game + a local dedicated server

The server plays the second side of MP0–MP12 (it holds chests, opens one, stores at the same moment, drops a vault's
items ...), with real network traffic between your game and the server, and MP0 checks the dedicated server itself
(Storage Core loaded, all pieces registered without graphics, the same settings). It cannot do what needs a second
*player* (L1–L5); the self-test's S16/S17 cover the building logic of L3.

**Once (about 10 minutes):**
1. Steam → Library → filter **Tools** → install **Valheim Dedicated Server** (free).
2. Close Valheim, double-click `build-quick.bat`.
3. Double-click `tools\setup-test-server.bat`. It copies BepInEx (from your r2modman profile) and the new Storage Core
   into the server folder – none of your other mods – turns on the test switch in the **server's** config, and makes
   `start-test-server.bat` in the project folder (a private test world with its own password, not listed publicly;
   your real worlds are not touched). It shows the password at the end.

**Each test (about 3 minutes):**
1. Double-click `start-test-server.bat`. Wait until the window shows *"Game server connected"* (about a minute).
   If Windows asks about network access for valheim_server, allow it (private networks).
2. Start Valheim with r2modman → Start game → **Join game** → **Join IP** → `127.0.0.1:2456` → the password.
3. Stand on flat, open ground. Console (F5): `storagecore_mptest run` (no devcommands needed).
4. **Look for:** *"Storage Core MP test: 13/13 passed (server as the second player)"*.
5. Close the server window when done. Tell Claude **"solo mp test done"** – the server's lines are in your log as
   `[Server]` lines (only this mod's lines).

After every new `build-quick.bat`, run `tools\setup-test-server.bat` again so the server gets the new version too.
On a real server leave `AllowMpTestOnServer` off (it is off by default) – the test only works in worlds named *test*.
