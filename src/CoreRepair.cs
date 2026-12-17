using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace StorageCore
{
    /// <summary>
    /// Repair everything the player carries (worn gear included) using the crafting stations in
    /// range of a core. Same rules as the vanilla repair button, just for all stations at once.
    /// Only the player's own inventory is touched, so this costs no network traffic.
    /// </summary>
    internal static class CoreRepair
    {
        public static void RepairAll(CoreBlock core, out int repaired, out string problems)
        {
            repaired = 0;
            problems = "";
            var player = Player.m_localPlayer;
            if (player == null || core == null || ObjectDB.instance == null) return;

            var worn = new List<ItemDrop.ItemData>();
            player.GetInventory().GetWornItems(worn);
            if (worn.Count == 0) return;

            float r = ConfigSync.CoreRadius;
            float r2 = r * r;
            var stations = Registry.Stations()
                .Where(s => s != null && s.m_canRepair && (s.transform.position - core.transform.position).sqrMagnitude <= r2)
                .ToList();
            bool free = player.NoCostCheat() || !ConfigSync.RepairNeedsStation;

            var missing = new Dictionary<string, int>();
            var usedStations = new HashSet<CraftingStation>();
            foreach (var item in worn)
            {
                if (!item.m_shared.m_canBeReparied) { Count(missing, Tr.T("repair.cant")); continue; }

                CraftingStation station = null;
                if (!free)
                {
                    var recipe = ObjectDB.instance.GetRecipe(item);
                    if (recipe == null || (recipe.m_craftingStation == null && recipe.m_repairStation == null))
                    {
                        Count(missing, Tr.T("repair.nostation"));
                        continue;
                    }
                    station = FindStation(stations, recipe, item, player);
                    if (station == null)
                    {
                        var needed = recipe.m_repairStation ?? recipe.m_craftingStation;
                        Count(missing, recipe.m_minStationLevel > 1
                            ? Tr.F("repair.needslevel", Util.Localize(needed.m_name), recipe.m_minStationLevel)
                            : Tr.F("repair.needs", Util.Localize(needed.m_name)));
                        continue;
                    }
                }

                float max = item.GetMaxDurability();
                if (max > 0f) player.RaiseSkill(Skills.SkillType.Crafting, 1f - item.m_durability / max);
                item.m_durability = max;
                repaired++;
                if (station != null) usedStations.Add(station);
            }

            foreach (var st in usedStations)
            {
                try { st.m_repairItemDoneEffects.Create(st.transform.position, Quaternion.identity); } catch { }
            }
            if (missing.Count > 0)
                problems = string.Join(", ", missing.Select(kv => $"{kv.Value} {kv.Key}").ToArray());
        }

        // Same checks as vanilla InventoryGui.CanRepair, for every station in range.
        private static CraftingStation FindStation(List<CraftingStation> stations, Recipe recipe, ItemDrop.ItemData item, Player player)
        {
            foreach (var st in stations)
            {
                bool fits = (recipe.m_repairStation != null && recipe.m_repairStation.m_name == st.m_name) ||
                            (recipe.m_craftingStation != null && recipe.m_craftingStation.m_name == st.m_name) ||
                            item.m_worldLevel < Game.m_worldLevel;
                if (!fits) continue;
                if (Mathf.Min(st.GetLevel(), 4) < recipe.m_minStationLevel) continue;
                if (!st.CheckUsable(player, false)) continue;
                return st;
            }
            return null;
        }

        private static void Count(Dictionary<string, int> d, string key)
        {
            d.TryGetValue(key, out int n);
            d[key] = n + 1;
        }
    }
}
