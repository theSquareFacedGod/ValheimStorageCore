using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace StorageCore
{
    /// <summary>
    /// Lets the vanilla crafting UI and building use materials stored in the chests of a nearby
    /// Storage Core. Only active inside specific game methods (requirement checks, resource
    /// consumption, requirement display) so other uses of the inventory are untouched.
    ///
    /// Multiplayer: only the client that holds a chest (its ZDO owner) may change it. The build menu and the station
    /// lists count every connected chest nobody has open (StorageNetwork.Claimable), so two players at one core see the
    /// same materials. Right before materials are used up, only chests this client holds count ("strict"): building
    /// (TryPlacePiece_Prefix) and crafting (DoCrafting_StrictPrefix) take over the chests they still need and skip
    /// that one click; the next click works. Nothing is ever built or crafted without its full cost. (Before, each
    /// client re-claimed the chests every 3 s while building, and only counted chests it held: two players building at
    /// one core kept taking the chests away from each other, and one of them could not build.)
    /// </summary>
    internal static class VanillaCrafting
    {
        private static int _scope;
        private static bool _suppress;
        /// <summary>&gt; 0 right before materials are used up: count only chests this client holds.</summary>
        private static int _strict;
        /// <summary>The guards are patched: only then may other players' chests be counted (else they would build for free).</summary>
        private static bool _guardBuild, _guardCraft;

        private static StorageNetwork _net;
        private static float _netTime = -10f;
        private static Dictionary<string, int> _counts;
        private static readonly Dictionary<string, int> QualityCounts = new Dictionary<string, int>();
        private static float _countsTime = -10f;

        private const string Fetching = "Taking the materials from the Storage Core chests";

        /// <summary>Set while the Storage Core window crafts through Valheim's code: use exactly this network.</summary>
        internal static StorageNetwork Override;

        public static void Apply(Harmony h)
        {
            var enter = Patches.Hm(typeof(VanillaCrafting), nameof(ScopePrefix));
            var exit = Patches.Hm(typeof(VanillaCrafting), nameof(ScopeFinalizer));

            foreach (var name in new[] { "HaveRequirements", "HaveRequirementItems", "ConsumeResources", "GetFirstRequiredItem" })
                Patches.Patch(h, typeof(Player), name, prefix: enter, finalizer: exit, allOverloads: true, optional: name == "GetFirstRequiredItem");

            foreach (var name in new[] { "SetupRequirement", "SetupRequirementList" })
                Patches.Patch(h, typeof(InventoryGui), name, prefix: enter, finalizer: exit, allOverloads: true, optional: true);
            Patches.Patch(h, typeof(Hud), "SetupPieceInfo", prefix: enter, finalizer: exit, allOverloads: true, optional: true);
            // The whole vanilla craft, so "one of these ingredients" recipes also take their ingredient from the chests.
            Patches.Patch(h, typeof(InventoryGui), "DoCrafting", prefix: enter, finalizer: exit, allOverloads: true, optional: true);
            // Material check around every craft that uses chest materials (see CraftCheck).
            Patches.Patch(h, typeof(InventoryGui), "DoCrafting", prefix: Patches.Hm(typeof(VanillaCrafting), nameof(DoCrafting_CheckPrefix)),
                postfix: Patches.Hm(typeof(VanillaCrafting), nameof(DoCrafting_CheckPostfix)), allOverloads: true, optional: true);
            Patches.Patch(h, typeof(InventoryGui), "UpdateCraftingPanel", prefix: Patches.Hm(typeof(VanillaBridge), nameof(VanillaBridge.UpdateCraftingPanel_Prefix)),
                allOverloads: true, optional: true);
            Patches.Patch(h, typeof(Player), "GetFirstRequiredItem", postfix: Patches.Hm(typeof(VanillaCrafting), nameof(GetFirstRequiredItem_Postfix)),
                allOverloads: true, optional: true);

            Patches.Patch(h, typeof(Inventory), "CountItems", postfix: Patches.Hm(typeof(VanillaCrafting), nameof(CountItems_Postfix)),
                filter: m =>
                {
                    var ps = m.GetParameters();
                    return m.ReturnType == typeof(int) && ps.Length == 3 && ps[0].ParameterType == typeof(string) &&
                           ps[1].ParameterType == typeof(int) && ps[2].ParameterType == typeof(bool);
                },
                allOverloads: true);
            Patches.Patch(h, typeof(Inventory), "RemoveItem", prefix: Patches.Hm(typeof(VanillaCrafting), nameof(RemoveItem_Prefix)),
                filter: m => m.GetParameters().Length >= 3 && m.GetParameters()[0].ParameterType == typeof(string) && m.GetParameters()[1].ParameterType == typeof(int)
                            && m.GetParameters()[1].Name == "amount" && m.GetParameters()[2].Name == "itemQuality",
                allOverloads: true);

            Patches.Patch(h, typeof(InventoryGui), "Show", postfix: Patches.Hm(typeof(VanillaCrafting), nameof(InventoryGui_Show_Postfix)), allOverloads: true, optional: true);

            // Multiplayer: take over other players' chests right before their materials are used (see the class summary).
            _guardBuild = Patches.Patch(h, typeof(Player), "TryPlacePiece", prefix: Patches.Hm(typeof(VanillaCrafting), nameof(TryPlacePiece_Prefix)),
                filter: m => m.ReturnType == typeof(bool), optional: true);
            _guardCraft = Patches.Patch(h, typeof(InventoryGui), "DoCrafting", prefix: Patches.Hm(typeof(VanillaCrafting), nameof(DoCrafting_StrictPrefix)),
                finalizer: Patches.Hm(typeof(VanillaCrafting), nameof(DoCrafting_StrictFinalizer)), optional: true);
            Patches.Patch(h, typeof(InventoryGui), "OnCraftPressed", postfix: Patches.Hm(typeof(VanillaCrafting), nameof(OnCraftPressed_Postfix)), optional: true);
            if (!_guardBuild || !_guardCraft)
                Plugin.Log.LogWarning("Building/crafting guard not available (game update?): only chests this client holds are counted.");
        }

        /// <summary>One line for storagecore_dump.</summary>
        internal static string StateText() =>
            $"building guard {(_guardBuild ? "on" : "NOT patched")}, crafting guard {(_guardCraft ? "on" : "NOT patched")}, " +
            $"stations use chests {(ConfigSync.VanillaStationsUseNetwork ? "yes" : "no")}, building uses chests {(ConfigSync.BuildingUsesNetwork ? "yes" : "no")}, " +
            $"Valheim Plus craft from chest {(ModCompat.OtherCraftFromChest ? "on (it handles stations and building)" : "off")}";

        public static void ScopePrefix() => _scope++;

        public static Exception ScopeFinalizer(Exception __exception)
        {
            if (_scope > 0) _scope--;
            return __exception;
        }

        public static void Invalidate()
        {
            _countsTime = -10f;
            _netTime = -10f;
        }

        private static bool IsPlayerInventory(Inventory inv)
        {
            var p = Player.m_localPlayer;
            return p != null && ReferenceEquals(inv, p.GetInventory());
        }

        private static StorageNetwork CurrentNet()
        {
            var p = Player.m_localPlayer;
            if (p == null) return null;
            if (Time.time - _netTime > 0.5f)
            {
                _netTime = Time.time;
                long t = Diagnostics.PerfStart();
                _net = StorageNetwork.ForPosition(p.transform.position);
                Diagnostics.PerfEnd(t, "Finding the chests for building/crafting", () => _net != null ? $"{_net.All.Count} chests" : "no core in range");
            }
            return _net;
        }

        private static bool NetworkActive(out StorageNetwork net)
        {
            net = null;
            if (_scope <= 0 || _suppress) return false;
            if (Override != null) { net = Override; return true; }
            if (ModCompat.OtherCraftFromChest) return false; // the other mod already adds the chests
            var p = Player.m_localPlayer;
            if (p == null) return false;
            bool building = p.InPlaceMode();
            if (building ? !ConfigSync.BuildingUsesNetwork : !ConfigSync.VanillaStationsUseNetwork) return false;
            net = CurrentNet();
            return net != null && net.All.Count > 0;
        }

        /// <summary>
        /// The chests whose materials count: only the ones this client holds right before materials are used up (and for
        /// the Storage Core window, which claims its chests itself), else also the ones it can take over.
        /// </summary>
        private static IEnumerable<Container> Counted(StorageNetwork net)
        {
            if (_strict > 0 || Override != null) return net.Usable;
            var p = Player.m_localPlayer;
            bool guarded = p != null && p.InPlaceMode() ? _guardBuild : _guardCraft;
            return guarded ? net.Claimable : net.Usable;
        }

        /// <summary>Building/station crafting uses the chests of a core here (the same rules as NetworkActive, without a scope).</summary>
        private static bool ChestNetwork(Player p, bool building, out StorageNetwork net)
        {
            net = null;
            if (p == null || Override != null || ModCompat.OtherCraftFromChest) return false;
            if (building ? !ConfigSync.BuildingUsesNetwork : !ConfigSync.VanillaStationsUseNetwork) return false;
            net = CurrentNet();
            return net != null && net.All.Count > 0;
        }

        /// <summary>
        /// Takes over the chests (held by another player right now) with the materials that the inventory and the chests
        /// this client holds do not cover. Returns how many chests were asked for.
        /// </summary>
        private static int ClaimMissing(Player p, StorageNetwork net, Piece.Requirement[] reqs, int quality, int multiplier,
            bool onlyOne, CraftingStation station, string label)
        {
            if (p == null || net == null || reqs == null) return 0;
            var inv = p.GetInventory();
            var held = net.Usable.ToList();
            var lacking = new HashSet<string>();
            bool oneEnough = false;
            foreach (var r in reqs)
            {
                if (!Consumed(r, station)) continue;
                int need = r.GetAmount(quality) * Mathf.Max(1, multiplier);
                if (need <= 0) continue;
                string n = r.m_resItem.m_itemData.m_shared.m_name;
                int have = InvUtil.CountByName(inv, n, -1, true, matchWorldLevel: true) + StorageNetwork.CountByName(held, n, -1, true);
                if (have >= need) oneEnough = true;
                else lacking.Add(n);
            }
            if (lacking.Count == 0 || (onlyOne && oneEnough)) return 0;
            var todo = net.Claimable
                .Where(c => !Util.IsOwner(c) && !Ownership.IsPending(c) && c.GetInventory().GetAllItems().Any(i => lacking.Contains(i.m_shared.m_name)))
                .ToList();
            if (todo.Count == 0) return 0;
            if (Safety.Debug) Diagnostics.Log($"[Ownership] {Util.Localize(label)}: taking over {todo.Count} chest(s) with its materials from another player");
            Ownership.Acquire(todo, Invalidate);
            return todo.Count;
        }

        /// <summary>
        /// Building: Valheim checks the materials (counting other players' chests too, see Counted) and then places the
        /// piece and uses them up. Here, in between, the check is repeated with only the chests this client holds; if
        /// that is not enough, the missing chests are taken over and this click is skipped - the next one builds.
        /// </summary>
        public static bool TryPlacePiece_Prefix(Player __instance, Piece piece, ref bool __result)
        {
            try
            {
                if (__instance != Player.m_localPlayer || piece == null || __instance.NoCostCheat()) return true;
                if (ZoneSystem.instance != null && ZoneSystem.instance.GetGlobalKey(piece.FreeBuildKey())) return true;
                if (!ChestNetwork(__instance, true, out var net)) return true;
                bool enough;
                _strict++;
                try { enough = __instance.HaveRequirements(piece, Player.RequirementMode.CanBuild); }
                finally { _strict--; }
                if (enough) return true;
                ClaimMissing(__instance, net, piece.m_resources, 0, 1, false, null, piece.m_name);
                Util.Message(Fetching + " - place again", true);
                __result = false;
                return false;
            }
            catch (Exception e)
            {
                Plugin.Log.LogError(e);
                return true;
            }
        }

        /// <summary>
        /// Crafting at a station: inside DoCrafting only chests this client holds count, so Valheim's own check there
        /// refuses a craft whose materials sit in another player's chest. Those chests are taken over (usually already
        /// when Craft was pressed, see OnCraftPressed_Postfix) and the player is told to craft again.
        /// </summary>
        public static void DoCrafting_StrictPrefix(InventoryGui __instance, Player player)
        {
            _strict++;
            try
            {
                if (player == null || player != Player.m_localPlayer || Override != null || VanillaBridge.CraftRecipe == null) return;
                if (player.NoCostCheat() || (ZoneSystem.instance != null && ZoneSystem.instance.GetGlobalKey(GlobalKeys.NoCraftCost))) return;
                if (!ChestNetwork(player, false, out var net)) return;
                var recipe = VanillaBridge.CraftRecipe.GetValue(__instance) as Recipe;
                if (recipe == null) return;
                CraftAmounts(__instance, out var upgrade, out int quality, out int multiplier);
                if (player.HaveRequirements(recipe, false, quality, multiplier)) return; // enough in the chests this client holds
                bool withOthers;
                _strict--;
                try { withOthers = player.HaveRequirements(recipe, false, quality, multiplier); }
                finally { _strict++; }
                if (!withOthers) return; // not enough anywhere: Valheim refuses as usual
                ClaimMissing(player, net, recipe.m_resources, quality, multiplier, recipe.m_requireOnlyOneIngredient,
                    player.GetCurrentCraftingStation(), recipe.name);
                Util.Message(Fetching + " - craft again", true);
            }
            catch (Exception e) { Plugin.Log.LogError(e); }
        }

        public static Exception DoCrafting_StrictFinalizer(Exception __exception)
        {
            if (_strict > 0) _strict--;
            return __exception;
        }

        /// <summary>Craft pressed at a station: take over the chests the craft still needs while the crafting animation runs.</summary>
        public static void OnCraftPressed_Postfix(InventoryGui __instance)
        {
            try
            {
                var p = Player.m_localPlayer;
                if (p == null || p.NoCostCheat() || VanillaBridge.CraftRecipe == null) return;
                if (!ChestNetwork(p, false, out var net)) return;
                var recipe = VanillaBridge.CraftRecipe.GetValue(__instance) as Recipe;
                if (recipe == null) return;
                CraftAmounts(__instance, out _, out int quality, out int multiplier);
                ClaimMissing(p, net, recipe.m_resources, quality, multiplier, recipe.m_requireOnlyOneIngredient,
                    p.GetCurrentCraftingStation(), recipe.name);
            }
            catch (Exception e) { Diagnostics.Error("Craft pressed", e); }
        }

        /// <summary>Quality and amount of the craft Valheim is running (same as InventoryGui.DoCrafting works them out).</summary>
        private static void CraftAmounts(InventoryGui gui, out ItemDrop.ItemData upgrade, out int quality, out int multiplier)
        {
            upgrade = VanillaBridge.CraftUpgradeItem?.GetValue(gui) as ItemDrop.ItemData;
            quality = upgrade == null ? 1 : upgrade.m_quality + 1;
            bool multi = VanillaBridge.MultiCrafting?.GetValue(gui) is bool b && b;
            multiplier = multi && VanillaBridge.MultiCraftAmount?.GetValue(gui) is int m ? Mathf.Max(1, m) : 1;
        }

        /// <summary>Debug: Valheim takes building/crafting materials, but not from the chests - say why.</summary>
        private static void LogWhyNoNetwork(string name, int amount)
        {
            var p = Player.m_localPlayer;
            if (p == null) return;
            bool building = p.InPlaceMode();
            string why;
            if (ModCompat.OtherCraftFromChest) why = "Valheim Plus 'Craft From Chest' is on";
            else if (building ? !ConfigSync.BuildingUsesNetwork : !ConfigSync.VanillaStationsUseNetwork)
                why = building ? "setting BuildingUsesNetwork is off" : "setting VanillaStationsUseNetwork is off";
            else
            {
                var net = CurrentNet();
                why = net == null ? $"no Storage Core within {ConfigSync.CoreRadius:0} m of you"
                    : "the Storage Core in range has no chests connected";
            }
            Diagnostics.Log($"[Transfer] {(building ? "Build" : "Station craft")}: {Util.Localize(name)} x{amount} -> all from inventory, chests not used: {why}");
        }

        private static bool? _lastNoCost;

        private static Dictionary<string, int> Counts(StorageNetwork net)
        {
            if (_counts == null || Time.time - _countsTime > 0.25f)
            {
                _countsTime = Time.time;
                _counts = StorageNetwork.CountsByName(Counted(net), matchWorldLevel: true);
                QualityCounts.Clear();
            }
            return _counts;
        }

        // Inventory.CountItems(string name, int quality = -1, bool matchWorldLevel = true): the game calls it constantly
        // (e.g. for every piece in the build menu), so the parameters are taken directly - "__args" would create an
        // array on every call. (It has no ref/out parameters, so either way is safe from the 1.1.0 problem.)
        public static void CountItems_Postfix(Inventory __instance, string name, int quality, bool matchWorldLevel, ref int __result)
        {
            try
            {
                if (name == null || !IsPlayerInventory(__instance) || !NetworkActive(out var net)) return;
                if (_strict > 0 || Override != null)
                {
                    // Right before materials are used up: exactly what this client can take (not cached).
                    __result += StorageNetwork.CountByName(net.Usable, name, quality, matchWorldLevel);
                    return;
                }
                var counts = Counts(net);
                if (quality >= 0 || !matchWorldLevel)
                {
                    // Vanilla asks once per quality level for every requirement; cache it.
                    string key = name + "|" + quality + "|" + matchWorldLevel;
                    if (!QualityCounts.TryGetValue(key, out int qn))
                    {
                        qn = counts.ContainsKey(name) || !matchWorldLevel ? StorageNetwork.CountByName(Counted(net), name, quality, matchWorldLevel) : 0;
                        QualityCounts[key] = qn;
                    }
                    __result += qn;
                }
                else if (counts.TryGetValue(name, out int n)) __result += n;
            }
            catch (Exception e) { Diagnostics.Error("Counting chest materials", e); }
        }

        // Inventory.RemoveItem(string name, int amount, int itemQuality = -1, bool worldLevelBased = true)
        public static void RemoveItem_Prefix(Inventory __instance, string name, ref int amount, int itemQuality, bool worldLevelBased)
        {
            try
            {
                if (!IsPlayerInventory(__instance)) return;
                if (!NetworkActive(out var net))
                {
                    if (Safety.Debug && _scope > 0 && !_suppress && amount > 0) LogWhyNoNetwork(name, amount);
                    return;
                }
                if (name == null || amount <= 0) return;
                int quality = itemQuality;

                int inPlayer;
                _suppress = true;
                try { inPlayer = __instance.CountItems(name, quality, worldLevelBased); }
                finally { _suppress = false; }
                int fromNet;
                if (ModConfig.UseInventoryFirst.Value) fromNet = Mathf.Max(0, amount - inPlayer);
                else fromNet = Mathf.Min(amount, StorageNetwork.CountByName(net.Usable, name, quality, worldLevelBased));

                int removed = 0;
                if (fromNet > 0)
                {
                    removed = net.RemoveByName(name, fromNet, quality, worldLevelBased);
                    Invalidate();
                }
                if (Safety.Debug)
                {
                    string what = Override != null ? "Core craft" : Player.m_localPlayer.InPlaceMode() ? "Build" : "Station craft";
                    Diagnostics.Log($"[Transfer] {what}: {Util.Localize(name)} x{amount} -> {removed} from chests, {amount - removed} from inventory (had {inPlayer})");
                }
                amount -= removed;
            }
            catch (Exception e) { Plugin.Log.LogError(e); }
        }

        /// <summary>
        /// Vanilla picks the first ingredient (lowest quality first) that the player has enough of. With chest
        /// materials counted it finds one, but then looks the item up in the player's inventory only and gets
        /// nothing when it is in a chest. Give it the chest item instead (only its name and quality are used; the
        /// items are then taken by name, from the inventory and the chests).
        ///
        /// Important: this patch must not take the "__args" array. Harmony writes that array back into the
        /// out parameters after the patch, and it was filled before the game set them, so "amount" (how many to
        /// use up) and "extraAmount" (the fish bonus) became 0: raw fish was free and gave too little (1.1.0 bug).
        /// </summary>
        public static void GetFirstRequiredItem_Postfix(Player __instance, Inventory inventory, Recipe recipe, int qualityLevel,
            ref int amount, ref int extraAmount, int craftMultiplier, ref ItemDrop.ItemData __result)
        {
            try
            {
                if (__result != null || amount <= 0 || recipe == null || inventory == null) return;
                if (!NetworkActive(out var net)) return;
                int multiplier = Mathf.Max(1, craftMultiplier);
                var station = __instance.GetCurrentCraftingStation();
                foreach (var req in recipe.m_resources)
                {
                    if ((station != null && station.m_upgrader != req.m_upgraderResource) || (station == null && req.m_upgraderResource) || !req.m_resItem) continue;
                    int need = req.GetAmount(qualityLevel) * multiplier;
                    string name = req.m_resItem.m_itemData.m_shared.m_name;
                    for (int q = 0; q <= req.m_resItem.m_itemData.m_shared.m_maxQuality; q++)
                    {
                        if (inventory.CountItems(name, q) < need) continue;
                        var found = inventory.GetItem(name, q) ?? FindInNetwork(net, name, q);
                        if (found == null) continue;
                        __result = found;
                        amount = need;
                        extraAmount = req.m_extraAmountOnlyOneIngredient;
                        return;
                    }
                }
            }
            catch (Exception e) { Diagnostics.Error("Picking the ingredient", e); }
            finally { RememberPick(__result, amount); }
        }

        private static ItemDrop.ItemData FindInNetwork(StorageNetwork net, string name, int quality)
        {
            foreach (var c in Counted(net)) // the same chests the counts came from
                foreach (var it in c.GetInventory().GetAllItems())
                    if (it.m_shared.m_name == name && (quality < 0 || it.m_quality == quality) && InvUtil.WorldLevelOk(it)) return it;
            return null;
        }

        // ------------------------------------------------------------------ material check
        /// <summary>
        /// Checks every craft that uses chest materials (at normal stations and in the Storage Core window):
        /// exactly what Valheim's recipe costs must be gone from the inventory + chests afterwards. For "one of
        /// these" recipes (raw fish) that is the one ingredient Valheim picked, of that type and level (fish
        /// levels are separate stacks). Any difference is corrected and written to the log.
        /// </summary>
        private class CraftCheck
        {
            public Recipe Recipe;
            public CraftingStation Station;
            public ItemDrop.ItemData Upgrade;
            public int Quality;
            public int Multiplier;
            public Inventory Inv;
            public List<Container> Chests;
            public string ResultName;
            public int ResultBefore;
            public readonly Dictionary<string, int> Before = new Dictionary<string, int>();
            public string PickName;
            public int PickQuality;
            public int PickNeed;
            public ItemDrop.ItemData PickSample;
        }

        private static CraftCheck _check;

        private static bool Consumed(Piece.Requirement req, CraftingStation station) =>
            req != null && req.m_resItem != null &&
            (station == null || station.m_upgrader == req.m_upgraderResource) &&
            (station != null || !req.m_upgraderResource);

        private static string Key(string name, int quality) => quality < 0 ? name : name + "|" + quality;

        private static void RememberPick(ItemDrop.ItemData item, int need)
        {
            var c = _check;
            if (c == null || !c.Recipe.m_requireOnlyOneIngredient) return;
            if (item == null) { c.PickName = null; return; }
            c.PickName = item.m_shared.m_name;
            c.PickQuality = item.m_quality;
            c.PickNeed = need;
            c.PickSample = item.Clone();
        }

        /// <summary>The chests of the craft that is about to run, or null if no chest materials are used.</summary>
        private static StorageNetwork CraftNet()
        {
            if (Override != null) return Override;
            if (ModCompat.OtherCraftFromChest || !ConfigSync.VanillaStationsUseNetwork) return null;
            var net = CurrentNet();
            return net != null && net.All.Count > 0 ? net : null;
        }

        public static void DoCrafting_CheckPrefix(InventoryGui __instance, Player player)
        {
            _check = null;
            try
            {
                if (player == null || player != Player.m_localPlayer || VanillaBridge.CraftRecipe == null) return;
                var recipe = VanillaBridge.CraftRecipe.GetValue(__instance) as Recipe;
                if (recipe == null || recipe.m_item == null) return;
                if (player.NoCostCheat() || (ZoneSystem.instance != null && ZoneSystem.instance.GetGlobalKey(GlobalKeys.NoCraftCost))) return;
                var station = player.GetCurrentCraftingStation();
                if (station != null && station.m_upgrader) return; // upgrade stations of other mods: can break or refund items
                var net = CraftNet();
                if (net == null) return;

                var upgrade = VanillaBridge.CraftUpgradeItem?.GetValue(__instance) as ItemDrop.ItemData;
                bool multi = VanillaBridge.MultiCrafting?.GetValue(__instance) is bool b && b;
                int multiAmount = VanillaBridge.MultiCraftAmount?.GetValue(__instance) is int m ? m : 1;
                var c = new CraftCheck
                {
                    Recipe = recipe,
                    Station = station,
                    Upgrade = upgrade,
                    Quality = upgrade == null ? 1 : upgrade.m_quality + 1,
                    Multiplier = multi ? Mathf.Max(1, multiAmount) : 1,
                    Inv = player.GetInventory(),
                    Chests = net.Usable.ToList(),
                    ResultName = recipe.m_item.m_itemData.m_shared.m_name
                };
                c.ResultBefore = InvUtil.CountByName(c.Inv, c.ResultName, -1, false);

                // One pass over the inventory and the chests: every ingredient by name, and by name + level.
                var names = new HashSet<string>();
                foreach (var req in recipe.m_resources)
                    if (Consumed(req, station)) names.Add(req.m_resItem.m_itemData.m_shared.m_name);
                names.Remove(c.ResultName); // e.g. a recipe that gives back one of its ingredients: not checked
                foreach (var n in names) c.Before[n] = 0;
                void Add(ItemDrop.ItemData it)
                {
                    if (!names.Contains(it.m_shared.m_name)) return;
                    c.Before[it.m_shared.m_name] += it.m_stack;
                    string k = Key(it.m_shared.m_name, it.m_quality);
                    c.Before.TryGetValue(k, out int v);
                    c.Before[k] = v + it.m_stack;
                }
                foreach (var it in c.Inv.GetAllItems()) Add(it);
                foreach (var ch in c.Chests)
                    if (ch != null && ch.GetInventory() != null)
                        foreach (var it in ch.GetInventory().GetAllItems()) Add(it);
                _check = c;
            }
            catch (Exception e) { Diagnostics.Error("Craft check (before)", e); }
        }

        public static void DoCrafting_CheckPostfix()
        {
            var c = _check;
            _check = null;
            if (c == null) return;
            try
            {
                bool crafted = c.Upgrade != null
                    ? !c.Inv.ContainsItem(c.Upgrade)
                    : InvUtil.CountByName(c.Inv, c.ResultName, -1, false) > c.ResultBefore;
                if (!crafted) return; // Valheim only takes materials when it gave the item

                if (c.Recipe.m_requireOnlyOneIngredient)
                {
                    if (c.PickName == null || c.PickNeed <= 0 || c.PickName == c.ResultName) return;
                    if (!c.Before.TryGetValue(Key(c.PickName, c.PickQuality), out int before)) before = 0;
                    var match = Safety.ByName(c.PickName, c.PickQuality);
                    int after = Safety.Count(c.Inv, c.Chests, match);
                    Safety.Enforce("Craft " + Util.Localize(c.Recipe.m_item.m_itemData.m_shared.m_name), c.PickSample,
                        before, after, -c.PickNeed, c.Inv, c.Chests, match);
                    return;
                }

                // Same rule as Player.ConsumeResources.
                var expected = new Dictionary<string, int>();
                var samples = new Dictionary<string, ItemDrop>();
                foreach (var req in c.Recipe.m_resources)
                {
                    if (!Consumed(req, c.Station)) continue;
                    string name = req.m_resItem.m_itemData.m_shared.m_name;
                    if (!c.Before.ContainsKey(name)) continue;
                    int amount = req.GetAmount(c.Quality) * c.Multiplier;
                    if (amount <= 0) continue;
                    expected.TryGetValue(name, out int e);
                    expected[name] = e - amount;
                    samples[name] = req.m_resItem;
                }
                foreach (var kv in expected)
                {
                    var match = Safety.ByName(kv.Key);
                    int after = Safety.Count(c.Inv, c.Chests, match);
                    var sample = samples[kv.Key].m_itemData.Clone();
                    sample.m_dropPrefab = samples[kv.Key].gameObject;
                    Safety.Enforce("Craft " + Util.Localize(c.Recipe.m_item.m_itemData.m_shared.m_name), sample,
                        c.Before[kv.Key], after, kv.Value, c.Inv, c.Chests, match);
                }
            }
            catch (Exception e) { Plugin.Log.LogError(e); }
            finally { Invalidate(); }
        }

        public static void InventoryGui_Show_Postfix()
        {
            if (!ConfigSync.VanillaStationsUseNetwork || ModCompat.OtherCraftFromChest) return;
            AcquireNearby(force: true);
        }

        private static readonly System.Reflection.FieldInfo SelectedRecipeField = AccessTools.Field(typeof(InventoryGui), "m_selectedRecipe");
        private static readonly System.Reflection.PropertyInfo SelectedRecipeProp = SelectedRecipeField?.FieldType.GetProperty("Recipe");
        private static object _lastWanted;
        private static float _nextSelectionCheck;

        /// <summary>The build piece or station recipe the player has selected right now (null if none).</summary>
        private static object Selected(Player p, out Piece.Requirement[] reqs, out string name)
        {
            reqs = null; name = null;
            if (p.InPlaceMode())
            {
                var piece = p.GetSelectedPiece();
                if (piece == null) return null;
                reqs = piece.m_resources; name = piece.m_name;
                return piece;
            }
            if (InventoryGui.instance == null || SelectedRecipeField == null || SelectedRecipeProp == null) return null;
            try
            {
                var recipe = SelectedRecipeProp.GetValue(SelectedRecipeField.GetValue(InventoryGui.instance), null) as Recipe;
                if (recipe == null) return null;
                reqs = recipe.m_resources; name = recipe.name;
                return recipe;
            }
            catch { return null; }
        }

        /// <summary>
        /// When the selected build piece or recipe changes: take over the chests (from other players) with the materials
        /// it still lacks, so the first click usually works at once. Only then - chests do not move between players while
        /// nobody builds or crafts (see the class summary). Single player: everything is held already, nothing happens.
        /// </summary>
        private static void AcquireNearby(bool force)
        {
            var p = Player.m_localPlayer;
            if (p == null) return;
            if (!force && Time.time < _nextSelectionCheck) return; // reading the selection uses reflection: 4x a second is enough
            _nextSelectionCheck = Time.time + 0.25f;
            var what = Selected(p, out var reqs, out var label);
            if (!force && ReferenceEquals(what, _lastWanted)) return;
            _lastWanted = what;
            if (reqs == null || reqs.Length == 0 || p.NoCostCheat()) return;
            bool building = p.InPlaceMode();
            if (!ChestNetwork(p, building, out var net)) return;
            var recipe = what as Recipe;
            ClaimMissing(p, net, reqs, building ? 0 : 1, 1, recipe != null && recipe.m_requireOnlyOneIngredient,
                building ? null : p.GetCurrentCraftingStation(), label);
        }

        public static void Update()
        {
            _scope = 0; // never leaks across frames
            _strict = 0;
            var p = Player.m_localPlayer;
            if (p == null || StorageUI.IsOpen) return;
            bool crafting = ConfigSync.VanillaStationsUseNetwork && InventoryGui.IsVisible() && p.GetCurrentCraftingStation() != null;
            bool building = ConfigSync.BuildingUsesNetwork && p.InPlaceMode();
            if ((crafting || building) && !ModCompat.OtherCraftFromChest) AcquireNearby(force: false);
            // Debug: with no-cost mode on nothing is taken at all (from the inventory or the chests) - say so once
            // when building starts or the mode changes, so a test log is never ambiguous.
            if (Safety.Debug && p.InPlaceMode())
            {
                bool nc = p.NoCostCheat();
                if (_lastNoCost != nc)
                {
                    _lastNoCost = nc;
                    Diagnostics.Log($"[Build] No-cost mode is {(nc ? "ON: building takes no materials at all" : "off")}");
                }
            }
        }
    }
}
