using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;

namespace StorageCore
{
    /// <summary>Helpers shared by the in-game tests (storagecore_selftest, storagecore_mptest). Not used in normal play.</summary>
    internal static class TestKit
    {
        private static readonly FieldInfo PieceCreator = AccessTools.Field(typeof(Piece), "m_creator");

        /// <summary>
        /// Instantiates a build piece and marks it as built by the player, like Piece.SetCreator (refund rules, Storage
        /// Core chest rules). SetCreator itself needs a platform user id type from another game DLL.
        /// </summary>
        public static GameObject Spawn(GameObject prefab, Vector3 pos, Quaternion rot, Player p)
        {
            var go = Object.Instantiate(prefab, pos, rot);
            var piece = go.GetComponent<Piece>();
            var zdo = Util.GetZDO(piece);
            if (piece != null && zdo != null && p != null)
            {
                PieceCreator?.SetValue(piece, p.GetPlayerID());
                zdo.Set(ZDOVars.s_creator, p.GetPlayerID());
            }
            return go;
        }

        /// <summary>
        /// A new item stack from a prefab name (stack capped at the item's max stack size), made for the current world
        /// level like Inventory.AddItem does - crafting and building only count items of that level or higher.
        /// </summary>
        public static ItemDrop.ItemData Make(string prefab, int stack)
        {
            var go = ObjectDB.instance.GetItemPrefab(prefab);
            var it = go.GetComponent<ItemDrop>().m_itemData.Clone();
            it.m_dropPrefab = go;
            it.m_stack = Mathf.Min(stack, it.m_shared.m_maxStackSize);
            it.m_worldLevel = Game.m_worldLevel;
            return it;
        }

        /// <summary>Item counts by prefab name (shared name if the prefab is unknown).</summary>
        public static Dictionary<string, int> Counts(Inventory inv)
        {
            var d = new Dictionary<string, int>();
            if (inv == null) return d;
            foreach (var it in inv.GetAllItems())
            {
                string n = it.m_dropPrefab != null ? it.m_dropPrefab.name : it.m_shared.m_name;
                d.TryGetValue(n, out int c);
                d[n] = c + it.m_stack;
            }
            return d;
        }

        public static int Total(Inventory inv) => inv == null ? 0 : inv.GetAllItems().Sum(i => i.m_stack);

        /// <summary>The build cost a piece gives back (recoverable requirements), by prefab name.</summary>
        public static Dictionary<string, int> BuildCost(GameObject prefab)
        {
            var d = new Dictionary<string, int>();
            var piece = prefab != null ? prefab.GetComponent<Piece>() : null;
            if (piece == null) return d;
            foreach (var r in piece.m_resources)
                if (r.m_resItem != null && r.m_amount > 0 && r.m_recover) { d.TryGetValue(r.m_resItem.name, out int n); d[r.m_resItem.name] = n + r.m_amount; }
            return d;
        }

        /// <summary>"" when equal, else e.g. "Stone 20 -> 10, Bronze 0 -> 4".</summary>
        public static string Diff(Dictionary<string, int> a, Dictionary<string, int> b)
        {
            var parts = new List<string>();
            foreach (var k in a.Keys.Union(b.Keys).OrderBy(k => k))
            {
                a.TryGetValue(k, out int x);
                b.TryGetValue(k, out int y);
                if (x != y) parts.Add($"{k} {x} -> {y}");
            }
            return string.Join(", ", parts.ToArray());
        }

        public static string Text(Dictionary<string, int> d) =>
            d.Count == 0 ? "nothing" : string.Join(", ", d.OrderBy(k => k.Key).Select(k => $"{k.Value} {k.Key}").ToArray());

        /// <summary>Item drops near a position that are not in 'known', counted by prefab name.</summary>
        public static Dictionary<string, int> NewDropsNear(Vector3 pos, HashSet<ItemDrop> known, float radius, List<GameObject> collect)
        {
            var got = new Dictionary<string, int>();
            foreach (var d in Object.FindObjectsOfType<ItemDrop>())
            {
                if (d == null || known.Contains(d) || (d.transform.position - pos).sqrMagnitude > radius * radius) continue;
                collect?.Add(d.gameObject);
                string n = d.m_itemData.m_dropPrefab != null ? d.m_itemData.m_dropPrefab.name : Utils.GetPrefabName(d.gameObject);
                got.TryGetValue(n, out int c);
                got[n] = c + d.m_itemData.m_stack;
            }
            return got;
        }
    }
}
