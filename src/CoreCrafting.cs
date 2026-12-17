using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace StorageCore
{
    internal class CraftRequirement
    {
        public ItemDrop Item;
        public string Name;
        public int Need;
        public int Have;
    }

    internal class CraftOption
    {
        public Recipe Recipe;
        public CraftingStation Station;
        public string Name;
        public string StationProblem; // null when the station is fine
        public bool OnlyOneIngredient;
        public readonly List<CraftRequirement> Reqs = new List<CraftRequirement>();
        public int MaxCrafts;
        public ItemDrop.ItemData UpgradeItem; // set for upgrades
        public int Quality = 1;                // resulting quality
        public bool IsUpgrade => UpgradeItem != null;
        public bool CanCraft => StationProblem == null && MaxCrafts > 0;
    }

    /// <summary>Crafting from the Storage Core window, using stations in range and network materials.</summary>
    internal static class CoreCrafting
    {
        public static Dictionary<string, CraftingStation> StationsNear(Vector3 center)
        {
            float r = ConfigSync.CoreRadius;
            float r2 = r * r;
            var best = new Dictionary<string, CraftingStation>();
            foreach (var st in Registry.Stations())
            {
                if (st == null) continue;
                if ((st.transform.position - center).sqrMagnitude > r2) continue;
                if (!best.TryGetValue(st.m_name, out var cur) || st.GetLevel() > cur.GetLevel()) best[st.m_name] = st;
            }
            return best;
        }

        /// <summary>
        /// Station roof/fire check, once per station per list: Valheim casts dozens of physics rays for every check, and
        /// the lists are rebuilt whenever a connected chest changes (e.g. Valheim Plus filling smelters from them).
        /// </summary>
        private static bool StationUsable(CraftingStation st, Player p, Dictionary<CraftingStation, bool> checkedStations)
        {
            if (!checkedStations.TryGetValue(st, out bool ok)) checkedStations[st] = ok = st.CheckUsable(p, false);
            return ok;
        }

        // Translated recipe names (and their lower-case form for the search), kept until the language changes.
        private static readonly Dictionary<string, KeyValuePair<string, string>> Names = new Dictionary<string, KeyValuePair<string, string>>();
        private static string _namesLanguage;

        private static void CheckLanguage()
        {
            string lang = Localization.instance != null ? Localization.instance.GetSelectedLanguage() : "";
            if (lang == _namesLanguage) return;
            _namesLanguage = lang;
            Names.Clear();
        }

        /// <summary>Key = translated name, Value = the same in lower case.</summary>
        private static KeyValuePair<string, string> NameOf(string token)
        {
            if (!Names.TryGetValue(token, out var n))
            {
                string display = Util.Localize(token);
                Names[token] = n = new KeyValuePair<string, string>(display, display.ToLowerInvariant());
            }
            return n;
        }

        private static Dictionary<string, int> PlayerCounts(Player p)
        {
            var d = new Dictionary<string, int>();
            foreach (var it in p.GetInventory().GetAllItems())
            {
                if (it.m_equipped || !InvUtil.WorldLevelOk(it)) continue;
                d.TryGetValue(it.m_shared.m_name, out int n);
                d[it.m_shared.m_name] = n + it.m_stack;
            }
            return d;
        }

        public static List<CraftOption> Options(CoreBlock core, StorageNetwork net, string filter)
        {
            var result = new List<CraftOption>();
            var player = Player.m_localPlayer;
            if (player == null || ObjectDB.instance == null || core == null) return result;

            var stations = StationsNear(core.transform.position);
            var pc = PlayerCounts(player);
            var nc = net.CountsByName(matchWorldLevel: true);
            bool cheat = player.NoCostCheat();
            filter = (filter ?? "").Trim().ToLowerInvariant();
            var checkedStations = new Dictionary<CraftingStation, bool>();
            CheckLanguage();

            foreach (var r in ObjectDB.instance.m_recipes)
            {
                if (r == null || r.m_item == null || !r.m_enabled || r.m_noCraftOnlyUpgrade) continue;
                var shared = r.m_item.m_itemData.m_shared;
                if (!cheat && !player.IsRecipeKnown(shared.m_name)) continue;
                if (shared.m_dlc.Length > 0 && !DLCMan.instance.IsDLCInstalled(shared.m_dlc)) continue;
                var name = NameOf(shared.m_name);
                if (filter.Length > 0 && !name.Value.Contains(filter)) continue;

                CraftingStation st = null;
                string problem = null;
                if (r.m_craftingStation != null)
                {
                    if (!stations.TryGetValue(r.m_craftingStation.m_name, out st)) continue; // no such station in range
                    if (st.m_upgrader) continue; // upgrade-only stations stay vanilla
                    if (st.GetLevel() < r.m_minStationLevel)
                        problem = Tr.F("craft.needslevel", Util.Localize(st.m_name), r.m_minStationLevel);
                    else if (!StationUsable(st, player, checkedStations))
                        problem = Tr.F("craft.needsroof", Util.Localize(st.m_name));
                }

                var opt = new CraftOption
                {
                    Recipe = r,
                    Station = st,
                    StationProblem = problem,
                    OnlyOneIngredient = r.m_requireOnlyOneIngredient,
                    Name = name.Key
                };

                FillRequirements(opt, 1, pc, nc, cheat, player.GetInventory(), net);

                if (!opt.CanCraft && !ModConfig.ShowUncraftable.Value) continue;
                result.Add(opt);
            }

            result.Sort((a, b) =>
            {
                int c = b.CanCraft.CompareTo(a.CanCraft);
                return c != 0 ? c : string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase);
            });
            return result;
        }

        private static void FillRequirements(CraftOption opt, int quality, Dictionary<string, int> pc, Dictionary<string, int> nc, bool cheat,
            Inventory inv, StorageNetwork net)
        {
            int max = int.MaxValue;
            int anyMax = 0;
            foreach (var req in opt.Recipe.m_resources)
            {
                if (req == null || req.m_resItem == null || req.m_upgraderResource) continue;
                int need = req.GetAmount(quality);
                if (need <= 0) continue;
                string name = req.m_resItem.m_itemData.m_shared.m_name;
                pc.TryGetValue(name, out int hp);
                nc.TryGetValue(name, out int hn);
                var cr = new CraftRequirement { Item = req.m_resItem, Name = name, Need = need, Have = hp + hn };
                opt.Reqs.Add(cr);
                int possible = cr.Have / need;
                max = Mathf.Min(max, possible);
                if (opt.OnlyOneIngredient) anyMax += OneOfCrafts(req, name, need, inv, net);
            }
            if (opt.OnlyOneIngredient) max = anyMax;
            if (opt.Reqs.Count == 0) max = 999;
            if (cheat) max = 999;
            opt.MaxCrafts = max == int.MaxValue ? 0 : max;
            if (opt.IsUpgrade) opt.MaxCrafts = Mathf.Min(1, opt.MaxCrafts);
        }

        /// <summary>
        /// Crafts a "one of these" ingredient (raw fish) allows: each craft uses 'need' items of ONE quality level, and
        /// every ingredient and level counts on its own - so per level, then added up (before 1.2.0 all levels were
        /// added together and only the best ingredient counted, which could be too many or too few for Ctrl = max).
        /// </summary>
        private static int OneOfCrafts(Piece.Requirement req, string name, int need, Inventory inv, StorageNetwork net)
        {
            if (need <= 0) return 0;
            int crafts = 0;
            int maxQ = Mathf.Max(1, req.m_resItem.m_itemData.m_shared.m_maxQuality);
            for (int q = 1; q <= maxQ; q++)
            {
                int have = 0;
                if (inv != null)
                    foreach (var it in inv.GetAllItems())
                        if (!it.m_equipped && it.m_quality == q && it.m_shared.m_name == name && InvUtil.WorldLevelOk(it)) have += it.m_stack;
                if (net != null) have += net.CountByName(name, q, matchWorldLevel: true);
                crafts += have / need;
            }
            return crafts;
        }

        /// <summary>Upgrade options for the gear the player is carrying (same rules as the vanilla Upgrade tab).</summary>
        public static List<CraftOption> Upgrades(CoreBlock core, StorageNetwork net, string filter)
        {
            var result = new List<CraftOption>();
            var player = Player.m_localPlayer;
            if (player == null || ObjectDB.instance == null || core == null) return result;

            var stations = StationsNear(core.transform.position);
            var pc = PlayerCounts(player);
            var nc = net.CountsByName(matchWorldLevel: true);
            bool cheat = player.NoCostCheat();
            filter = (filter ?? "").Trim().ToLowerInvariant();
            var inv = player.GetInventory();
            var checkedStations = new Dictionary<CraftingStation, bool>();
            CheckLanguage();

            foreach (var r in ObjectDB.instance.m_recipes)
            {
                if (r == null || r.m_item == null || !r.m_enabled) continue;
                var shared = r.m_item.m_itemData.m_shared;
                if (shared.m_maxQuality <= 1) continue;
                if (!cheat && !player.IsRecipeKnown(shared.m_name)) continue;
                var names = NameOf(shared.m_name);
                string name = names.Key;
                if (filter.Length > 0 && !names.Value.Contains(filter)) continue;

                foreach (var item in inv.GetAllItems())
                {
                    if (item.m_shared.m_name != shared.m_name || item.m_quality >= shared.m_maxQuality) continue;
                    int q = item.m_quality + 1;

                    CraftingStation st = null;
                    string problem = null;
                    var required = r.GetRequiredStation(q);
                    if (required != null)
                    {
                        if (!stations.TryGetValue(required.m_name, out st)) continue;
                        if (st.m_upgrader) continue;
                        int level = r.GetRequiredStationLevel(q);
                        if (st.GetLevel() < level)
                            problem = Tr.F("craft.needslevel", Util.Localize(st.m_name), level);
                        else if (!StationUsable(st, player, checkedStations))
                            problem = Tr.F("craft.needsroof", Util.Localize(st.m_name));
                    }

                    var opt = new CraftOption
                    {
                        Recipe = r,
                        Station = st,
                        StationProblem = problem,
                        OnlyOneIngredient = r.m_requireOnlyOneIngredient,
                        Name = name,
                        UpgradeItem = item,
                        Quality = q
                    };
                    FillRequirements(opt, q, pc, nc, cheat, inv, net);
                    if (!opt.CanCraft && !ModConfig.ShowUncraftable.Value) continue;
                    result.Add(opt);
                }
            }

            result.Sort((a, b) =>
            {
                int c = b.CanCraft.CompareTo(a.CanCraft);
                if (c != 0) return c;
                c = string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase);
                return c != 0 ? c : a.Quality.CompareTo(b.Quality);
            });
            return result;
        }

        /// <summary>Snapshot material counts (player + usable chests) for the safety check.</summary>
        private static Dictionary<string, int> MaterialSnapshot(CraftOption opt, Inventory inv, List<Container> chests)
        {
            var d = new Dictionary<string, int>();
            foreach (var r in opt.Reqs)
                if (!d.ContainsKey(r.Name)) d[r.Name] = Safety.Count(inv, chests, Safety.ByName(r.Name));
            return d;
        }

        /// <summary>Check that exactly 'times' x the recipe cost was consumed and fix any difference.</summary>
        private static void VerifyMaterials(string op, CraftOption opt, int times, Dictionary<string, int> before, Inventory inv, List<Container> chests)
        {
            if (opt.OnlyOneIngredient) return; // which ingredient was used is not fixed
            // A recipe that gives back one of its own ingredients (only mods have them) is not checked for that item:
            // the crafted item would look like too much and be taken away again (same rule as VanillaCrafting.CraftCheck).
            string result = opt.Recipe.m_item.m_itemData.m_shared.m_name;
            var expected = new Dictionary<string, int>();
            foreach (var r in opt.Reqs)
            {
                if (r.Name == result) continue;
                expected.TryGetValue(r.Name, out int e);
                expected[r.Name] = e - r.Need * times;
            }
            foreach (var r in opt.Reqs)
            {
                if (!expected.ContainsKey(r.Name)) continue;
                int after = Safety.Count(inv, chests, Safety.ByName(r.Name));
                var sample = r.Item.m_itemData.Clone();
                sample.m_dropPrefab = r.Item.gameObject;
                Safety.Enforce(op, sample, before[r.Name], after, expected[r.Name], inv, chests, Safety.ByName(r.Name));
                expected.Remove(r.Name);
            }
        }

        /// <summary>Upgrade one item by one quality level, like the vanilla Upgrade tab.</summary>
        public static bool Upgrade(CraftOption opt, StorageNetwork net)
        {
            var player = Player.m_localPlayer;
            if (player == null || opt == null || !opt.IsUpgrade || !opt.CanCraft) return false;
            var inv = player.GetInventory();
            var item = opt.UpgradeItem;
            if (!inv.ContainsItem(item) || item.m_quality + 1 != opt.Quality) return false;

            bool free = player.NoCostCheat() || (ZoneSystem.instance != null && ZoneSystem.instance.GetGlobalKey(GlobalKeys.NoCraftCost));
            var chests = net.Usable.ToList();
            var snapshot = MaterialSnapshot(opt, inv, chests);

            if (VanillaBridge.Available)
            {
                // Valheim's own upgrade code (same result, skill, stats and effects as the station's Upgrade tab).
                bool wasEquippedV = item.m_equipped;
                var posV = item.m_gridPos;
                VanillaBridge.Craft(player, opt.Recipe, opt.Station, item, net);
                bool done = !inv.ContainsItem(item);
                if (done && wasEquippedV)
                {
                    // Convenience: put the upgraded item back on (vanilla leaves it unequipped).
                    var upgradedV = inv.GetItemAt(posV.x, posV.y);
                    if (upgradedV != null && upgradedV.m_shared.m_name == opt.Recipe.m_item.m_itemData.m_shared.m_name) player.EquipItem(upgradedV);
                }
                if (!free) VerifyMaterials("Upgrade", opt, done ? 1 : 0, snapshot, inv, chests);
                VanillaCrafting.Invalidate();
                return done;
            }

            if (!free && !ConsumeOnce(opt, inv, net))
            {
                VerifyMaterials("Upgrade", opt, 0, snapshot, inv, chests);
                return false;
            }

            bool wasEquipped = item.m_equipped;
            var pos = item.m_gridPos;
            int variant = item.m_variant;
            player.UnequipItem(item);
            inv.RemoveItem(item);
            var upgraded = inv.AddItem(opt.Recipe.m_item.gameObject.name, Mathf.Max(1, opt.Recipe.m_amount), opt.Quality, variant,
                player.GetPlayerID(), player.GetPlayerName(), pos, false);
            if (upgraded != null && wasEquipped) player.EquipItem(upgraded);
            VerifyMaterials("Upgrade", opt, free || upgraded == null ? 0 : 1, snapshot, inv, chests);

            try
            {
                if (opt.Station != null)
                {
                    opt.Station.m_craftItemDoneEffects.Create(player.transform.position, Quaternion.identity);
                    if (opt.Station.m_craftingSkill != Skills.SkillType.None)
                        player.RaiseSkill(opt.Station.m_craftingSkill, 1f);
                }
                Game.instance.GetPlayerProfile().IncrementStat(PlayerStatType.CraftsOrUpgrades, 1f, false);
            }
            catch (Exception e) { Diagnostics.Error("Craft effects and stats", e); }
            VanillaCrafting.Invalidate();
            return upgraded != null;
        }

        /// <summary>
        /// Craft the option up to 'times' times. Returns how many crafts were done; 'items' is how many items the
        /// player got (lucky bonus crafts and "one of these" recipes can give more than the recipe amount).
        /// </summary>
        public static int Craft(CraftOption opt, int times, StorageNetwork net, out int items)
        {
            items = 0;
            var player = Player.m_localPlayer;
            if (player == null || opt == null || !opt.CanCraft) return 0;
            var inv = player.GetInventory();
            bool free = player.NoCostCheat() || (ZoneSystem.instance != null && ZoneSystem.instance.GetGlobalKey(GlobalKeys.NoCraftCost));
            int crafted = 0;
            var chests = net.Usable.ToList();
            var snapshot = free ? null : MaterialSnapshot(opt, inv, chests);

            if (VanillaBridge.Available)
            {
                // Valheim's own crafting code, once per craft (like clicking Craft at the station that many times):
                // lucky bonus crafts, better-ingredient output, skill, stats, effects and cheat marks all work as usual.
                string result = opt.Recipe.m_item.m_itemData.m_shared.m_name;
                for (int t = 0; t < times; t++)
                {
                    int before = InvUtil.CountByName(inv, result, -1, false);
                    int stacksBefore = inv.GetAllItems().Count;
                    if (!VanillaBridge.Craft(player, opt.Recipe, opt.Station, null, net)) break;
                    int after = InvUtil.CountByName(inv, result, -1, false);
                    if (after <= before && inv.GetAllItems().Count <= stacksBefore)
                    {
                        if (crafted == 0 && !inv.CanAddItem(opt.Recipe.m_item.gameObject, Mathf.Max(1, opt.Recipe.m_amount)))
                            Util.Message("$inventory_full", true);
                        break;
                    }
                    crafted++;
                    items += Mathf.Max(0, after - before);
                }
                if (!free) VerifyMaterials("Craft", opt, crafted, snapshot, inv, chests);
                VanillaCrafting.Invalidate();
                return crafted;
            }

            for (int t = 0; t < times; t++)
            {
                if (!inv.CanAddItem(opt.Recipe.m_item.gameObject, Mathf.Max(1, opt.Recipe.m_amount)))
                {
                    if (crafted == 0) Util.Message("$inventory_full", true);
                    break;
                }
                if (!free && !ConsumeOnce(opt, inv, net)) break;
                if (!GiveResult(opt.Recipe, player)) break;
                crafted++;
                items += Mathf.Max(1, opt.Recipe.m_amount);
            }
            // Exactly 'crafted' x the cost must be gone. A half-finished craft gets its materials back.
            if (!free) VerifyMaterials("Craft", opt, crafted, snapshot, inv, chests);

            if (crafted > 0)
            {
                try
                {
                    if (opt.Station != null)
                    {
                        opt.Station.m_craftItemDoneEffects.Create(player.transform.position, Quaternion.identity);
                        if (opt.Station.m_craftingSkill != Skills.SkillType.None)
                            player.RaiseSkill(opt.Station.m_craftingSkill, crafted);
                    }
                    else if (InventoryGui.instance != null)
                    {
                        InventoryGui.instance.m_craftItemDoneEffects.Create(player.transform.position, Quaternion.identity);
                    }
                    var profile = Game.instance.GetPlayerProfile();
                    profile.IncrementStat(PlayerStatType.CraftsOrUpgrades, crafted, false);
                    profile.IncrementStat(PlayerStatType.Crafts, crafted, false);
                }
                catch (Exception e) { Diagnostics.Error("Craft effects and stats", e); }
                VanillaCrafting.Invalidate();
            }
            return crafted;
        }

        private static int Available(string name, Inventory inv, StorageNetwork net)
            => InvUtil.CountByName(inv, name, -1, true) + net.CountByName(name);

        private static bool ConsumeOnce(CraftOption opt, Inventory inv, StorageNetwork net)
        {
            var reqs = opt.Reqs;
            if (opt.OnlyOneIngredient)
            {
                var pick = reqs.FirstOrDefault(r => Available(r.Name, inv, net) >= r.Need);
                if (pick == null) return false;
                return Take(pick.Name, pick.Need, inv, net);
            }

            foreach (var r in reqs)
                if (Available(r.Name, inv, net) < r.Need) return false;
            foreach (var r in reqs)
                if (!Take(r.Name, r.Need, inv, net))
                {
                    Plugin.Log.LogWarning($"Could not take {r.Need}x {r.Name} while crafting");
                    return false;
                }
            return true;
        }

        private static bool Take(string name, int need, Inventory inv, StorageNetwork net)
        {
            int got = 0;
            if (ModConfig.UseInventoryFirst.Value)
            {
                got += InvUtil.RemoveByName(inv, name, need, -1, true);
                if (got < need) got += net.RemoveByName(name, need - got);
            }
            else
            {
                got += net.RemoveByName(name, need);
                if (got < need) got += InvUtil.RemoveByName(inv, name, need - got, -1, true);
            }
            return got >= need;
        }

        private static bool GiveResult(Recipe r, Player player)
        {
            // Same call vanilla crafting uses: correct quality, durability, crafter name and world level.
            var item = player.GetInventory().AddItem(r.m_item.gameObject.name, Mathf.Max(1, r.m_amount), 1, 0,
                player.GetPlayerID(), player.GetPlayerName(), new Vector2i(-1, -1), false);
            return item != null;
        }
    }
}
