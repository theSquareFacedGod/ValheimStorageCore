using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace StorageCore
{
    /// <summary>
    /// Chest filters, stored on the chest itself so every player sees the same rules. A filter is a list of
    /// tokens: item names ("this chest only takes what was inside when I pressed L") and/or category tags such as
    /// "#Food" or "#Smelter" ("all food goes here"). Press the filter key (L) on a chest to cycle:
    /// contents filter -> Food -> Armor -> ... -> off. Shift + L removes the filter at once.
    /// </summary>
    internal static class ChestFilter
    {
        public const string Key = "StorageCore_Filter";
        private static readonly int KeyHash = Key.GetStableHashCode(); // Get runs for every chest on every deposit

        /// <summary>Tags in the order the L key cycles through them.</summary>
        public static readonly StorageUI.Category[] TagOrder =
        {
            StorageUI.Category.Food, StorageUI.Category.Armor, StorageUI.Category.Weapons, StorageUI.Category.Materials,
            StorageUI.Category.Smelter, StorageUI.Category.Tools, StorageUI.Category.Trophies, StorageUI.Category.Misc
        };

        private static readonly Dictionary<Container, KeyValuePair<string, HashSet<string>>> Cache =
            new Dictionary<Container, KeyValuePair<string, HashSet<string>>>();

        /// <summary>Accepted tokens, or null if the chest has no filter.</summary>
        public static HashSet<string> Get(Container c)
        {
            var zdo = Util.GetZDO(c);
            if (zdo == null) return null;
            string raw = zdo.GetString(KeyHash, "");
            if (string.IsNullOrEmpty(raw)) return null;
            if (Cache.TryGetValue(c, out var cached) && cached.Key == raw) return cached.Value;
            var set = new HashSet<string>(raw.Split(new[] { '|' }, System.StringSplitOptions.RemoveEmptyEntries));
            if (Cache.Count > 4096) Cache.Clear(); // forget destroyed chests now and then (like StorageNetwork.TypeFlags)
            Cache[c] = new KeyValuePair<string, HashSet<string>>(raw, set);
            return set;
        }

        public static string TagToken(StorageUI.Category cat) => "#" + cat;

        /// <summary>The category tag of a filter (null if it is an item filter or empty).</summary>
        public static StorageUI.Category? TagOf(HashSet<string> filter)
        {
            if (filter == null) return null;
            foreach (var t in filter)
                if (t.StartsWith("#") && System.Enum.TryParse(t.Substring(1), out StorageUI.Category cat)) return cat;
            return null;
        }

        /// <summary>
        /// How well a filter matches an item: 3 = the exact item was set, 2 = Smelter tag, 1 = other category tag,
        /// 0 = not accepted. Deposits and Tidy prefer the most specific chest.
        /// </summary>
        public static int Specificity(HashSet<string> filter, ItemDrop.ItemData item)
        {
            if (filter == null || item == null) return 0;
            if (filter.Contains(item.m_shared.m_name)) return 3;
            int best = 0;
            foreach (var t in filter)
            {
                if (t.Length < 2 || t[0] != '#') continue;
                if (!System.Enum.TryParse(t.Substring(1), out StorageUI.Category cat)) continue;
                if (!StorageUI.InCategory(item, cat)) continue;
                best = Mathf.Max(best, cat == StorageUI.Category.Smelter ? 2 : 1);
            }
            return best;
        }

        public static bool Accepts(HashSet<string> filter, ItemDrop.ItemData item) => Specificity(filter, item) > 0;

        /// <summary>Set the filter to the item types currently inside. Returns the new filter.</summary>
        public static List<string> SetFromContents(Container c)
        {
            var zdo = Util.GetZDO(c);
            if (zdo == null) return null;
            var names = c.GetInventory().GetAllItems().Select(i => i.m_shared.m_name).Distinct().OrderBy(s => s).ToList();
            zdo.Set(Key, string.Join("|", names.ToArray()));
            return names;
        }

        public static void SetTag(Container c, StorageUI.Category cat)
        {
            var zdo = Util.GetZDO(c);
            zdo?.Set(Key, TagToken(cat));
        }

        public static void Clear(Container c)
        {
            var zdo = Util.GetZDO(c);
            zdo?.Set(Key, "");
        }

        public static string TagDescription(StorageUI.Category cat)
        {
            switch (cat)
            {
                case StorageUI.Category.Food: return "food, meads and fish";
                case StorageUI.Category.Armor: return "armor, capes and trinkets";
                case StorageUI.Category.Weapons: return "weapons, shields and ammo";
                case StorageUI.Category.Materials: return "materials";
                case StorageUI.Category.Smelter: return "ores, scrap and coal for smelters and furnaces";
                case StorageUI.Category.Tools: return "tools";
                case StorageUI.Category.Trophies: return "trophies";
                default: return "everything else";
            }
        }

        public static string Describe(HashSet<string> filter, int max = 4)
        {
            if (filter == null || filter.Count == 0) return "";
            var names = filter.Select(t => t.StartsWith("#") ? "[" + t.Substring(1) + "]" : Util.Localize(t)).OrderBy(s => s).ToList();
            string s = string.Join(", ", names.Take(max).ToArray());
            if (names.Count > max) s += $" +{names.Count - max} more";
            return s;
        }

        // ------------------------------------------------------------------ smelter items
        private static HashSet<string> _smelter;

        /// <summary>
        /// Items that go into a smelter or blast furnace (and modded furnaces like them): every station that burns
        /// coal and converts items. Its inputs (ores, scrap ...) and the coal count. The eitr refinery burns sap, so
        /// sap and soft tissue are not included; charcoal kiln, windmill and spinning wheel burn nothing, so wood,
        /// barley and flax are not included either.
        /// </summary>
        public static bool IsSmelterItem(ItemDrop.ItemData item)
        {
            if (item == null) return false;
            if (_smelter == null) BuildSmelterList();
            return _smelter != null && _smelter.Contains(item.m_shared.m_name);
        }

        private static void BuildSmelterList()
        {
            var set = new HashSet<string>();
            try
            {
                if (ZNetScene.instance == null) return; // try again later
                foreach (var go in ZNetScene.instance.m_prefabs)
                {
                    if (go == null) continue;
                    var sm = go.GetComponent<Smelter>();
                    if (sm == null || sm.m_fuelItem == null || sm.m_conversion == null || sm.m_conversion.Count == 0) continue;
                    if (sm.m_fuelItem.gameObject.name != "Coal") continue; // smelter + blast furnace, not the eitr refinery
                    set.Add(sm.m_fuelItem.m_itemData.m_shared.m_name);
                    foreach (var conv in sm.m_conversion)
                        if (conv?.m_from != null) set.Add(conv.m_from.m_itemData.m_shared.m_name);
                }
            }
            catch (System.Exception e) { Plugin.Log.LogWarning("Could not read smelter recipes: " + e.Message); }
            finally
            {
                if (ZNetScene.instance != null) _smelter = set;
            }
        }
    }
}
