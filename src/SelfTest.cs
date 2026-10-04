using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;

namespace StorageCore
{
    /// <summary>
    /// Console command "storagecore_selftest": runs the Rune Vault checks by itself in a test world and writes one
    /// "[SelfTest] Sxx PASS/FAIL" line per step to the log, so a change can be re-checked without testing by hand.
    /// Safety: single player only, devcommands on (cheat command), the world name must contain "test", it builds only
    /// its own objects at a free spot in front of the player, uses its own items, and removes everything again.
    /// The player's inventory is compared before and after. Plan and step list: docs/selftest.md.
    /// </summary>
    internal static class SelfTest
    {
        private const string Command = "storagecore_selftest";
        private const string SmallTable = "16=Bronze:1@forge; 16=Iron:1@forge";

        private static bool _registered;
        private static bool _running;
        private static int _pass, _fail;
        private static readonly List<GameObject> Created = new List<GameObject>();

        // ------------------------------------------------------------------ command
        /// <summary>Harmony postfix for Terminal.InitTerminal (runs once when the console is created).</summary>
        public static void Terminal_InitTerminal_Postfix()
        {
            if (_registered) return;
            _registered = true;
            try
            {
                new Terminal.ConsoleCommand(Command,
                    "Storage Core: test the Rune Vaults in a test world (type it for details)",
                    (Terminal.ConsoleEvent)OnCommand, isCheat: true);
            }
            catch (Exception e) { Plugin.Log.LogWarning($"Self-test command not available: {e.Message}"); }
            MpTest.RegisterCommands(); // the multiplayer test and the state dump use the same console hook
            Dump.RegisterCommand();
        }

        private static void OnCommand(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            void Say(string s) { t?.AddString(s); Plugin.Log.LogInfo("[SelfTest] " + s); }
            if (_running) { Say("The self-test is already running."); return; }
            string why = WhyNot();
            if (why != null) { Say("Self-test refused: " + why); return; }
            if (args.Args == null || args.Args.Length < 2 || !string.Equals(args.Args[1], "run", StringComparison.OrdinalIgnoreCase))
            {
                Say("Builds a Rune Vault and a forge 4 m in front of you, tests filling, upgrades, a smaller tier table,");
                Say("Drop all, refunds, a no-cost upgrade and building from another player's chest (simulated) with its");
                Say("own items, then removes everything again.");
                Say("Your inventory needs 4 free slots and is checked to be unchanged at the end.");
                Say($"Type '{Command} run' to start. Results: [SelfTest] lines in BepInEx\\LogOutput.log.");
                return;
            }
            Plugin.Instance.StartCoroutine(Run(Player.m_localPlayer));
        }

        /// <summary>Why the test may not run here, or null if it may.</summary>
        private static string WhyNot()
        {
            var p = Player.m_localPlayer;
            if (p == null || ZNet.instance == null || ZNetScene.instance == null) return "load a world first.";
            if (!ZNet.instance.IsServer() || ZNet.instance.GetPeers().Count > 0) return "only in single player.";
            string world = ZNet.instance.GetWorldName() ?? "";
            if (world.IndexOf("test", StringComparison.OrdinalIgnoreCase) < 0)
                return $"the world name '{world}' does not contain 'test' (protects your real worlds).";
            if (ZoneSystem.instance != null && ZoneSystem.instance.GetGlobalKey(GlobalKeys.NoBuildCost))
                return "the world has 'No build cost' on (upgrades are free there, the test checks real costs).";
            if (InvUtil.EmptySlots(p.GetInventory()) < 4) return "make 4 free slots in your inventory.";
            if (Registry.CoresCovering(Spot(p)).Count > 0) return "stand somewhere without a Storage Core in range (its chests would take part).";
            return null;
        }

        private static Vector3 Spot(Player p)
        {
            var pos = p.transform.position + p.transform.forward * 4f;
            if (ZoneSystem.instance != null) pos.y = ZoneSystem.instance.GetGroundHeight(pos);
            return pos;
        }

        // ------------------------------------------------------------------ result lines
        private static void Result(string step, bool ok, string detail)
        {
            if (ok) _pass++; else _fail++;
            string line = $"[SelfTest] {step} {(ok ? "PASS" : "FAIL")} - {detail}";
            if (ok) Plugin.Log.LogInfo(line); else Plugin.Log.LogWarning(line);
        }

        private static void Info(string s) => Plugin.Log.LogInfo("[SelfTest] " + s);

        // ------------------------------------------------------------------ the test
        private static IEnumerator Run(Player p)
        {
            _running = true;
            _pass = _fail = 0;
            Created.Clear();
            bool noCost = p.NoCostCheat();
            var start = Counts(p.GetInventory());
            var spot = Spot(p);
            var rot = Quaternion.LookRotation(-p.transform.forward.normalized, Vector3.up);
            Info($"Started at {spot:F1} in world '{ZNet.instance.GetWorldName()}'.");
            Util.Message("Storage Core self-test running ...", true);

            // Driven by hand (with a stack for the sub-steps) so an error anywhere is caught and cleanup always runs.
            var stack = new Stack<IEnumerator>();
            stack.Push(Steps(p, spot, rot));
            while (stack.Count > 0)
            {
                object current;
                try
                {
                    if (!stack.Peek().MoveNext()) { stack.Pop(); continue; }
                    current = stack.Peek().Current;
                }
                catch (Exception e)
                {
                    Result("--", false, "the test stopped with an error: " + e);
                    break;
                }
                if (current is IEnumerator sub) { stack.Push(sub); continue; }
                yield return current;
            }

            // S12: cleanup and the player's inventory
            VaultTiers.TestTableOverride = null;
            StorageNetwork.TestVaultsFirstOverride = null;
            if (p != null) p.SetNoPlacementCost(noCost);
            if (_testPiece != null) { Object.Destroy(_testPiece); _testPiece = null; }
            int left = 0;
            foreach (var go in Created)
            {
                if (go == null) continue;
                try
                {
                    // ZNetScene.Destroy removes the saved object only for its owner (S16 marks a chest as someone else's)
                    var nv = go.GetComponent<ZNetView>();
                    if (nv != null && nv.IsValid() && !nv.IsOwner()) nv.ClaimOwnership();
                    ZNetScene.instance.Destroy(go);
                }
                catch { left++; Info($"Could not remove {go.name} at {go.transform.position:F1}"); }
            }
            Created.Clear();
            yield return null;
            yield return null;
            if (p != null)
            {
                var end = Counts(p.GetInventory());
                string diff = Diff(start, end);
                Result("S12", left == 0 && diff == "", left == 0 && diff == ""
                    ? "all test objects removed, your inventory is unchanged"
                    : $"{left} object(s) not removed; inventory differences: {(diff == "" ? "none" : diff)}");
            }
            int total = _pass + _fail;
            string summary = $"{_pass}/{total} passed" + (_fail > 0 ? $", {_fail} FAILED - see [SelfTest] lines in the log" : "")
                             + (noCost ? " (note: no-cost mode is still ON, as before the test - type 'nocost' to turn it off)" : "");
            Info("Result: " + summary);
            Util.Message("Storage Core self-test: " + summary, true);
            _running = false;
        }

        private static IEnumerator Steps(Player p, Vector3 spot, Quaternion rot)
        {
            VaultTiers.TestTableOverride = VaultTiers.DefaultTable; // the same costs no matter what the config says
            p.SetNoPlacementCost(false);
            var inv = p.GetInventory();

            // S1 preconditions
            var vaultPrefab = ZNetScene.instance.GetPrefab(VaultPiece.PrefabName);
            var forgePrefab = ZNetScene.instance.GetPrefab("forge");
            var t2 = VaultTiers.Get(2);
            var t3 = VaultTiers.Get(3);
            var cost2 = VaultTiers.Costs(t2);
            var cost3 = VaultTiers.Costs(t3);
            var build = BuildCost(vaultPrefab);
            bool s1 = vaultPrefab != null && forgePrefab != null && cost2.Count > 0 && cost3.Count > 0 && build.Count > 0
                      && ObjectDB.instance.GetItemPrefab("Stone") != null && ObjectDB.instance.GetItemPrefab("Wood") != null;
            Result("S1", s1, $"prefabs vault {vaultPrefab != null}, forge {forgePrefab != null}, tier 2 cost '{t2?.Cost}', tier 3 cost '{t3?.Cost}', build cost {Text(build)}");
            if (!s1) yield break;

            // S2 build a vault and a forge next to it
            var vaultGo = Spawn(vaultPrefab, spot, rot, p);
            Spawn(forgePrefab, spot + rot * new Vector3(2.5f, 0, 0), rot, p);
            yield return null; yield return null; yield return null; // Awake/Start, station registration
            var vault = vaultGo.GetComponent<Container>();
            var vinv = vault != null ? vault.GetInventory() : null;
            var zdo = Util.GetZDO(vault);
            bool s2 = vault != null && Vault.Is(vault) && vinv != null && zdo != null && Vault.Tier(vault) == 1
                      && vinv.GetWidth() == 8 && vinv.GetHeight() == 2 && zdo.GetInt(VaultTiers.RowsKey, 0) == 0 && VaultTiers.CheckState(vault);
            Result("S2", s2, vinv != null ? $"tier {Vault.Tier(vault)}, grid {vinv.GetWidth()}x{vinv.GetHeight()}, stored rows {zdo?.GetInt(VaultTiers.RowsKey, 0)}" : "vault has no inventory");
            if (!s2) yield break;

            // S3 fill all 16 slots. Full stacks only: Inventory.AddItem(item, slot) first tops up any non-full stack of
            // the same item anywhere in the chest, so half stacks would merge instead of filling the slots.
            for (int y = 0; y < 2; y++)
                for (int x = 0; x < 8; x++)
                    vinv.AddItem(Make(x % 2 == 0 ? "Stone" : "Wood", int.MaxValue), new Vector2i(x, y));
            var slots = Slots(vinv);
            Result("S3", slots.Count == 16 && vinv.GetEmptySlots() == 0, $"{slots.Count} stacks, {vinv.GetEmptySlots()} empty slots");

            // S4 upgrade to tier 2 with materials put into the inventory
            yield return Upgrade("S4", p, vault, cost2, 2, 3, slots, t2.Cost);

            // S5 upgrade to tier 3
            yield return Upgrade("S5", p, vault, cost3, 3, 4, slots, t2.Cost + ";" + t3.Cost);

            // S6 fill the new rows and save
            for (int y = 2; y < 4; y++)
                for (int x = 0; x < 8; x++)
                    vinv.AddItem(Make(x % 2 == 0 ? "Wood" : "Stone", int.MaxValue), new Vector2i(x, y)); // full stacks, see S3
            Util.ContainerSave?.Invoke(vault, null);
            slots = Slots(vinv);
            var bytes = zdo.GetByteArray(ZDOVars.s_items);
            Result("S6", slots.Count == 32 && bytes != null && bytes.Length > 0, $"{slots.Count} stacks, saved {bytes?.Length ?? 0} bytes");

            // S7 another client loads it with a smaller tier table: the stored rows win
            VaultTiers.TestTableOverride = SmallTable;
            int rows = VaultTiers.RowsFor(vault);
            var loaded = LoadLikeContainer(bytes, rows);
            Result("S7", rows == 4 && SameSlots(slots, Slots(loaded)) && loaded.GetHeight() == 4,
                $"smaller table: rows {rows} (expected 4), grid {loaded.GetWidth()}x{loaded.GetHeight()}, {Slots(loaded).Count}/{slots.Count} stacks in the same slots");

            // S8 same with the table's rows only (as if the size had not been stored): no item may be lost
            var tableOnly = LoadLikeContainer(bytes, VaultTiers.Get(Mathf.Min(3, VaultTiers.MaxTier))?.Rows ?? 2);
            Result("S8", SameSlots(slots, Slots(tableOnly)) && tableOnly.GetHeight() >= 4,
                $"table rows only: grid {tableOnly.GetWidth()}x{tableOnly.GetHeight()}, {Slots(tableOnly).Count}/{slots.Count} stacks in the same slots");
            VaultTiers.TestTableOverride = VaultTiers.DefaultTable;

            // S9 drop all into crates
            int before = Total(vinv);
            var known = new HashSet<Container>(Registry.Containers);
            string dropMsg = null;
            Vault.DropAll(vault, m => dropMsg = m);
            yield return null; yield return null;
            var crates = Registry.Containers.Where(c => c != null && !known.Contains(c) && c != vault).ToList();
            foreach (var c in crates) Created.Add(c.gameObject);
            int inCrates = crates.Sum(c => Total(c.GetInventory()));
            Result("S9", vinv.NrOfItems() == 0 && inCrates == before,
                $"vault had {before} items, now {Total(vinv)}; {crates.Count} crate(s) hold {inCrates} ({dropMsg})");

            // S10 remove it like the hammer: build cost + both upgrade costs come back
            var expected = Add(Add(new Dictionary<string, int>(build), cost2), cost3);
            yield return RemoveAndCount("S10", vaultGo, expected);

            // S11 no-cost upgrade on a second vault: nothing taken, nothing recorded, only the build cost comes back
            var second = Spawn(vaultPrefab, spot + rot * new Vector3(-1.5f, 0, 0), rot, p);
            yield return null; yield return null;
            var v2 = second.GetComponent<Container>();
            var invBefore = Counts(inv);
            p.SetNoPlacementCost(true);
            string msg2 = null;
            VaultTiers.TryUpgrade(v2, m => msg2 = m);
            p.SetNoPlacementCost(false);
            yield return null;
            string paid2 = Util.GetZDO(v2)?.GetString(VaultTiers.PaidKey, "") ?? "?";
            string d2 = Diff(invBefore, Counts(inv));
            Result("S11", Vault.Tier(v2) == 2 && paid2 == "" && d2 == "",
                $"tier {Vault.Tier(v2)} (expected 2), paid '{paid2}' (expected none), inventory changes: {(d2 == "" ? "none" : d2)} ({msg2})");
            yield return RemoveAndCount("S11b", second, new Dictionary<string, int>(build));

            // S13 item styles stay apart: storing an item of style 1 next to a half stack of style 0 must use a new slot
            // (the safety check counts by style; a merge would look like missing items)
            var styles = new Inventory("SelfTest", null, 8, 2);
            var a = Make("Stone", 10); a.m_variant = 0;
            var b = Make("Stone", 10); b.m_variant = 1;
            int movedA = InvUtil.MoveInto(styles, a, 10), movedB = InvUtil.MoveInto(styles, b, 10);
            var st = styles.GetAllItems();
            bool s13 = movedA == 10 && movedB == 10 && st.Count == 2 && st.Any(i => i.m_variant == 0 && i.m_stack == 10) && st.Any(i => i.m_variant == 1 && i.m_stack == 10);
            Result("S13", s13, $"{st.Count} stack(s): {string.Join(", ", st.Select(i => $"style {i.m_variant} x{i.m_stack}").ToArray())} (expected style 0 x10, style 1 x10)");

            // S14 storing prefers vaults: a normal chest and a vault both hold 10 Stone, 20 more Stone go into the vault.
            // The test network holds only its own two containers (no core needed, the player's chests take no part).
            var chestGo = Spawn(ZNetScene.instance.GetPrefab("piece_chest_wood"), spot + rot * new Vector3(-3.2f, 0, 0), rot, p);
            var vault3Go = Spawn(vaultPrefab, spot + rot * new Vector3(-1.5f, 0, 0), rot, p);
            yield return null; yield return null; yield return null;
            var chest = chestGo.GetComponent<Container>();
            var v3 = vault3Go.GetComponent<Container>();
            var net = new StorageNetwork { Center = spot };
            net.All.Add(chest);
            net.All.Add(v3);
            string stoneName = Make("Stone", 1).m_shared.m_name, woodName = Make("Wood", 1).m_shared.m_name;
            chest.GetInventory().AddItem(Make("Stone", 10), new Vector2i(0, 0));
            v3.GetInventory().AddItem(Make("Stone", 10), new Vector2i(0, 0));
            var src = new Inventory("SelfTest", null, 8, 1);
            src.AddItem(Make("Stone", 20));
            StorageNetwork.TestVaultsFirstOverride = true;
            int deposited = net.Deposit(src, src.GetAllItems()[0], 20);
            int inVault = InvUtil.CountByName(v3.GetInventory(), stoneName, -1, false);
            int inChest = InvUtil.CountByName(chest.GetInventory(), stoneName, -1, false);
            Result("S14", deposited == 20 && inVault == 30 && inChest == 10 && src.NrOfItems() == 0,
                $"stored {deposited}: vault {inVault} Stone (expected 30), chest {inChest} (expected 10)");

            // S15 "Move into vaults": the chest (10 Stone + 5 Wood) is emptied into the vault, counts exact
            chest.GetInventory().AddItem(Make("Wood", 5), new Vector2i(1, 0));
            int moves = net.MoveIntoVaults(out var emptied);
            StorageNetwork.TestVaultsFirstOverride = null;
            int vStone = InvUtil.CountByName(v3.GetInventory(), stoneName, -1, false), vWood = InvUtil.CountByName(v3.GetInventory(), woodName, -1, false);
            Result("S15", moves == 2 && chest.GetInventory().NrOfItems() == 0 && emptied.Contains(chest) && vStone == 40 && vWood == 5,
                $"{moves} stacks moved (expected 2), chest now {chest.GetInventory().NrOfItems()} stacks, reported empty: {emptied.Contains(chest)}, vault {vStone} Stone / {vWood} Wood (expected 40 / 5)");

            yield return BuildFromOthersChest(p, spot, rot);
        }

        /// <summary>
        /// S16/S17 - building from a chest another player holds (the multiplayer building fix, simulated alone): a test core
        /// and a chest with 10 of a test item; the chest is marked as held by another client, a "piece" needs 6.
        /// S16: the 6 are counted, but placing is refused, the chest is asked for and nothing is taken.
        /// S17: the test hands the chest over like the other client would, and placing then takes exactly 6 from it.
        /// The test item is one that no chest in range and not the inventory holds, so nothing else is ever touched.
        /// The "not held" part runs within one frame: Valheim gives a chest of an absent player back after up to 2 s.
        /// </summary>
        private static IEnumerator BuildFromOthersChest(Player p, Vector3 spot, Quaternion rot)
        {
            if (!ConfigSync.BuildingUsesNetwork || !ConfigSync.VanillaStationsUseNetwork || ModCompat.OtherCraftFromChest)
            {
                string why = ModCompat.OtherCraftFromChest ? "Valheim Plus 'Craft From Chest' is on" : "BuildingUsesNetwork or VanillaStationsUseNetwork is off";
                foreach (var s in new[] { "S16", "S17", "S18", "S19" }) Result(s, true, "skipped: " + why);
                yield break;
            }
            var corePrefab = ZNetScene.instance.GetPrefab(CorePiece.PrefabName);
            var chestPrefab = ZNetScene.instance.GetPrefab("piece_chest_wood");
            if (corePrefab == null || chestPrefab == null) { Result("S16", false, "core or chest prefab missing"); yield break; }
            Spawn(corePrefab, spot + rot * new Vector3(0, 0, -1.5f), rot, p);
            var chestGo = Spawn(chestPrefab, spot + rot * new Vector3(0, 0, -3f), rot, p);
            yield return null; yield return null; yield return null;
            var chest = chestGo.GetComponent<Container>();
            var zdo = Util.GetZDO(chest);
            VanillaCrafting.Invalidate();

            // A test item nothing in range holds (so the real chests and the inventory never take part).
            var net = StorageNetwork.ForPosition(p.transform.position);
            if (net == null || !net.All.Contains(chest) || zdo == null) { Result("S16", false, "the test chest is not connected to the test core"); yield break; }
            net.ViewAll = true;
            string item = null;
            foreach (var name in new[] { "TrophyFrostTroll", "TrophyCultist", "TrophyGoblinBrute", "TrophyDraugrFem", "TrophyDeer", "Thunderstone" })
            {
                var prefab = ObjectDB.instance.GetItemPrefab(name);
                if (prefab == null || Make(name, 10).m_stack < 10) continue;
                string shared = prefab.GetComponent<ItemDrop>().m_itemData.m_shared.m_name;
                if (InvUtil.CountByName(p.GetInventory(), shared, -1, false) > 0 || net.CountByName(shared) > 0) continue;
                item = name;
                break;
            }
            if (item == null) { Result("S16", false, "no free test item (all candidates are in your inventory or a chest in range)"); yield break; }
            chest.GetInventory().AddItem(Make(item, 10));

            _testPiece = new GameObject("StorageCore_SelfTestPiece");
            _testPiece.SetActive(false); // never placed: only its cost is used
            var piece = _testPiece.AddComponent<Piece>();
            piece.m_name = "Self-test piece";
            piece.m_craftingStation = null;
            piece.m_dlc = "";
            piece.m_resources = new[] { new Piece.Requirement { m_resItem = ObjectDB.instance.GetItemPrefab(item).GetComponent<ItemDrop>(), m_amount = 6, m_recover = true } };
            var invBefore = Counts(p.GetInventory());
            int InChest() { Counts(chest.GetInventory()).TryGetValue(item, out int n); return n; }

            // S16: another client holds the chest (all in this frame, see above)
            long me = ZDOMan.GetSessionID();
            long other = me == long.MaxValue ? 1 : me + 1;
            zdo.SetOwner(other);
            VanillaCrafting.Invalidate();
            bool counted = p.HaveRequirements(piece, Player.RequirementMode.CanBuild);
            bool result = true;
            bool allowed = VanillaCrafting.TryPlacePiece_Prefix(p, piece, ref result);
            bool asked = Ownership.IsPending(chest);
            int afterRefuse = InChest();
            string d16 = Diff(invBefore, Counts(p.GetInventory()));
            Result("S16", counted && !allowed && !result && asked && afterRefuse == 10 && d16 == "",
                $"{item}: 6 needed, 10 in a chest another player holds - counted: {counted}, placing refused: {!allowed}, chest asked for: {asked}, " +
                $"still in the chest: {afterRefuse} (expected 10), inventory changes: {(d16 == "" ? "none" : d16)}");

            // S17: the other client hands the chest over; placing again takes exactly the cost from it
            zdo.SetOwner(me);
            yield return null; yield return null; // Ownership.Update resolves the claim
            result = false;
            bool allowed2 = VanillaCrafting.TryPlacePiece_Prefix(p, piece, ref result);
            if (allowed2) p.ConsumeResources(piece.m_resources, 0); // what Valheim does right after placing
            int left = InChest();
            string d17 = Diff(invBefore, Counts(p.GetInventory()));
            Result("S17", allowed2 && !Ownership.IsPending(chest) && left == 4 && d17 == "",
                $"after the handover: placing allowed: {allowed2}, claim finished: {!Ownership.IsPending(chest)}, left in the chest: {left} (expected 4), " +
                $"inventory changes: {(d17 == "" ? "none" : d17)}");

            // S18: another player has the chest OPEN in a chest window (all in this frame). It must not count for building
            // (it would be refused), and taking/storing must leave it alone: nothing is asked for, nothing moves.
            piece.m_resources[0].m_amount = 2; // 4 are left in the chest: enough, if it were counted
            var single = new StorageNetwork { Center = chest.transform.position };
            single.All.Add(chest);
            string key = InvUtil.GroupKey(Make(item, 1));
            var hand = new Inventory("SelfTest", null, 8, 2); // stands for the window's inventory side
            hand.AddItem(Make(item, 3));
            zdo.Set(ZDOVars.s_inUse, 1); // while this client still holds it, then the "other player" takes it
            zdo.SetOwner(other);
            VanillaCrafting.Invalidate();
            bool openSeen = StorageNetwork.OpenByOthers(chest);
            bool countedOpen = p.HaveRequirements(piece, Player.RequirementMode.CanBuild);
            int tookOpen = single.Take(key, 2, hand);
            int storedOpen = single.Deposit(hand, hand.GetAllItems()[0], 1);
            bool askedOpen = Ownership.IsPending(chest);
            zdo.SetOwner(me);
            zdo.Set(ZDOVars.s_inUse, 0);
            int afterOpen = InChest();
            Result("S18", openSeen && !countedOpen && tookOpen == 0 && storedOpen == 0 && !askedOpen && afterOpen == 4 && TestKit.Total(hand) == 3,
                $"chest open at another player: seen as open: {openSeen}, counted for building: {countedOpen} (expected no), taken: {tookOpen}, " +
                $"stored: {storedOpen} (expected 0, 0), asked for: {askedOpen} (expected no), still in the chest: {afterOpen} (expected 4)");

            // S19: another player holds the chest but does not use it. Taking without asking gets nothing; the core window's
            // way (Ownership.Use) asks for it, waits for the handover and then takes.
            VanillaCrafting.Invalidate();
            zdo.SetOwner(other);
            int direct = single.Take(key, 2, hand);
            bool ran = false;
            int took = -1;
            Ownership.Use(new[] { chest }, () => { ran = true; took = single.Take(key, 2, hand); });
            bool waiting = !ran && Ownership.IsPending(chest);
            zdo.SetOwner(me); // the other client hands it over
            yield return null; yield return null; // Ownership.Update resolves the claim and runs the action
            int left19 = InChest();
            Result("S19", direct == 0 && waiting && ran && took == 2 && left19 == 2 && !Ownership.IsPending(chest),
                $"chest held by another player: taken without asking: {direct} (expected 0), asked and waited: {waiting}, " +
                $"after the handover the action ran: {ran} and took {took} (expected 2), left in the chest: {left19} (expected 2)");
        }

        private static GameObject _testPiece;

        private static IEnumerator Upgrade(string step, Player p, Container vault, List<KeyValuePair<ItemDrop, int>> cost,
            int tier, int rows, Dictionary<Vector2i, string> slots, string paidExpected)
        {
            var inv = p.GetInventory();
            var beforeAdd = Counts(inv);
            foreach (var kv in cost) inv.AddItem(Make(kv.Key.gameObject.name, kv.Value));
            string msg = null;
            VaultTiers.TryUpgrade(vault, m => msg = m);
            yield return null;
            var zdo = Util.GetZDO(vault);
            var vinv = vault.GetInventory();
            string diff = Diff(beforeAdd, Counts(inv)); // the cost was added and must be gone again
            string paid = zdo.GetString(VaultTiers.PaidKey, "");
            bool ok = Vault.Tier(vault) == tier && vinv.GetHeight() == rows && zdo.GetInt(VaultTiers.RowsKey, 0) == rows
                      && diff == "" && paid == paidExpected && SameSlots(slots, Slots(vinv)) && VaultTiers.CheckState(vault);
            Result(step, ok, $"tier {Vault.Tier(vault)}/{tier}, grid 8x{vinv.GetHeight()}, stored rows {zdo.GetInt(VaultTiers.RowsKey, 0)}/{rows}, " +
                             $"cost taken exactly: {(diff == "" ? "yes" : "no, " + diff)}, paid '{paid}', old items in place: {SameSlots(slots, Slots(vinv))} ({msg})");
        }

        private static IEnumerator RemoveAndCount(string step, GameObject piece, Dictionary<string, int> expected)
        {
            var pos = piece.transform.position;
            var knownDrops = new HashSet<ItemDrop>(Object.FindObjectsOfType<ItemDrop>());
            var wnt = piece.GetComponent<WearNTear>();
            if (wnt != null) wnt.Remove(); else ZNetScene.instance.Destroy(piece);
            yield return null; yield return null; yield return null;
            var got = new Dictionary<string, int>();
            foreach (var d in Object.FindObjectsOfType<ItemDrop>())
            {
                if (d == null || knownDrops.Contains(d) || (d.transform.position - pos).sqrMagnitude > 36f) continue;
                Created.Add(d.gameObject);
                string n = d.m_itemData.m_dropPrefab != null ? d.m_itemData.m_dropPrefab.name : Utils.GetPrefabName(d.gameObject);
                got.TryGetValue(n, out int c);
                got[n] = c + d.m_itemData.m_stack;
            }
            bool free = ZoneSystem.instance != null && ZoneSystem.instance.GetGlobalKey(GlobalKeys.NoBuildCost);
            if (free) expected = new Dictionary<string, int>();
            string diff = Diff(expected, got);
            Result(step, diff == "" && piece == null, $"removed: {(piece == null ? "yes" : "no")}, dropped {Text(got)}, expected {Text(expected)}" +
                                                   (free ? " (world without build costs: nothing is refunded)" : ""));
        }

        // ------------------------------------------------------------------ helpers
        private static GameObject Spawn(GameObject prefab, Vector3 pos, Quaternion rot, Player p)
        {
            var go = TestKit.Spawn(prefab, pos, rot, p);
            Created.Add(go);
            return go;
        }

        private static ItemDrop.ItemData Make(string prefab, int stack) => TestKit.Make(prefab, stack);

        /// <summary>Exactly what Container.Load does on another client: items from the ZDO bytes, then UpdateRows.</summary>
        private static Inventory LoadLikeContainer(byte[] bytes, int rows)
        {
            var inv = new Inventory("SelfTest", null, VaultPiece.Width, rows);
            inv.Load(new ZPackage(bytes));
            int h = rows;
            foreach (var it in inv.GetAllItems()) h = Mathf.Max(h, it.m_gridPos.y + 1);
            inv.SetHeight(h);
            return inv;
        }

        private static Dictionary<string, int> BuildCost(GameObject vaultPrefab) => TestKit.BuildCost(vaultPrefab);

        private static Dictionary<string, int> Add(Dictionary<string, int> d, List<KeyValuePair<ItemDrop, int>> cost)
        {
            foreach (var kv in cost) { d.TryGetValue(kv.Key.gameObject.name, out int n); d[kv.Key.gameObject.name] = n + kv.Value; }
            return d;
        }

        private static Dictionary<string, int> Counts(Inventory inv) => TestKit.Counts(inv);

        private static int Total(Inventory inv) => TestKit.Total(inv);

        private static Dictionary<Vector2i, string> Slots(Inventory inv)
        {
            var d = new Dictionary<Vector2i, string>();
            foreach (var it in inv.GetAllItems()) d[it.m_gridPos] = it.m_shared.m_name + " x" + it.m_stack;
            return d;
        }

        private static bool SameSlots(Dictionary<Vector2i, string> a, Dictionary<Vector2i, string> b)
            => a.Count == b.Count && a.All(kv => b.TryGetValue(kv.Key, out var v) && v == kv.Value);

        private static string Diff(Dictionary<string, int> a, Dictionary<string, int> b) => TestKit.Diff(a, b);

        private static string Text(Dictionary<string, int> d) => TestKit.Text(d);
    }
}
