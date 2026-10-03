# Multiplayer test plan – Storage Core 1.2.0

Two players: **You** (host – you start the world) and **Friend** (joins).
The mod tests itself: one command each, about **1 minute**, then 4 short things to look at. About 10 minutes in total.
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

**Look for:** at the end, a message in the middle of your screen: **"Storage Core MP test: 12/12 passed"**.
Your friend sees *"version mismatch … 0.0.0-mptest"* during the test – that is part of the test (expected).

What it checks, for the record: same version (MP1), the version warning (MP2), taking from the friend's chest (MP3–MP4),
a chest the friend has open is refused (MP5–MP6), a vault upgrade is seen by the friend (MP7), storing at the same
moment loses or doubles nothing (MP8), the core colour reaches the friend (MP9), the friend's *Drop all* (MP10),
removing a vault the friend owns + refund (MP11), everything cleaned up (MP12).

---

## Look at it yourselves (4 checks)

Build next to each other: **1 Storage Core**, **1 normal chest**, **1 Rune Vault**. Put some wood and stone into the chest.
No-cost mode must be **off** for L3 (type `nocost` in the console if you turned it on).

| # | Do | Look for |
|---|---|---|
| L1 | You change the core's **colour dots** | Friend sees the obelisk **and** the vault change colour |
| L2 | Both open the **same core** (E) and take / store a few items at the same time | the other window updates within ~1 s, nothing disappears or doubles |
| L3 | Both build a few wood floors next to each other in the core's range (materials not in your inventories) | both can build, materials come out of the chest |
| L4 | Friend: store something in the vault (core window), then **E** on the vault, then try to remove it with the hammer | E opens the vault panel; removing is refused: *"Empty the Rune Vault first"* |

---

## When you are done
Tell Claude **"mp test done"** plus the numbers (L1–L4) that looked wrong. Claude reads your log.
