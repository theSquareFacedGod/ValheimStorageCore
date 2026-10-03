using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace StorageCore
{
    internal static class InvUtil
    {
        public static bool SameStack(ItemDrop.ItemData a, ItemDrop.ItemData b)
        {
            return a != null && b != null &&
                   a.m_shared.m_name == b.m_shared.m_name &&
                   a.m_quality == b.m_quality &&
                   a.m_variant == b.m_variant &&
                   a.m_worldLevel == b.m_worldLevel;
        }

        public static string GroupKey(ItemDrop.ItemData i)
        {
            return i.m_shared.m_name + "|" + i.m_quality + "|" + i.m_variant + "|" + i.m_worldLevel;
        }

        /// <summary>
        /// GroupKey(i) == key, but the key string is only built for items with the right name: searching all chests for
        /// one item type no longer creates a string for every item.
        /// </summary>
        public static bool InGroup(ItemDrop.ItemData i, string key)
        {
            string name = i.m_shared.m_name ?? "";
            if (key == null || key.Length <= name.Length || key[name.Length] != '|' ||
                string.CompareOrdinal(key, 0, name, 0, name.Length) != 0) return false;
            return GroupKey(i) == key;
        }

        private static bool[,] Occupancy(Inventory inv)
        {
            int w = inv.GetWidth(), h = inv.GetHeight();
            var occ = new bool[w, h];
            foreach (var it in inv.GetAllItems())
            {
                var p = it.m_gridPos;
                if (p.x >= 0 && p.y >= 0 && p.x < w && p.y < h) occ[p.x, p.y] = true;
            }
            return occ;
        }

        public static int EmptySlots(Inventory inv)
        {
            var occ = Occupancy(inv);
            int n = 0;
            foreach (bool b in occ) if (!b) n++;
            return n;
        }

        public static int TotalSlots(Inventory inv) => inv.GetWidth() * inv.GetHeight();

        /// <summary>How many of this item could be added to the inventory.</summary>
        public static int FreeSpaceFor(Inventory inv, ItemDrop.ItemData item)
        {
            int max = Mathf.Max(1, item.m_shared.m_maxStackSize);
            int space = 0;
            if (max > 1)
                foreach (var t in inv.GetAllItems())
                    if (Mergeable(t, item) && t.m_stack < max) space += max - t.m_stack;
            space += EmptySlots(inv) * max;
            return space;
        }

        public static bool HasStackOf(Inventory inv, ItemDrop.ItemData item)
        {
            foreach (var t in inv.GetAllItems())
                if (t.m_shared.m_name == item.m_shared.m_name) return true;
            return false;
        }

        /// <summary>
        /// Can these two items share one stack? Like vanilla, plus the same style (variant): the safety check counts
        /// items by style, so merging two styles into one stack would look like missing items and be "given back".
        /// </summary>
        private static bool Mergeable(ItemDrop.ItemData stack, ItemDrop.ItemData item)
        {
            return stack.m_shared.m_name == item.m_shared.m_name &&
                   stack.m_quality == item.m_quality &&
                   stack.m_variant == item.m_variant &&
                   stack.m_worldLevel == item.m_worldLevel;
        }

        /// <summary>
        /// Adds up to <paramref name="amount"/> copies of <paramref name="src"/> to <paramref name="target"/>.
        /// Existing stacks are topped up first, then empty slots are used. The source item is not modified.
        /// Returns how many were actually added.
        /// </summary>
        public static int MoveInto(Inventory target, ItemDrop.ItemData src, int amount, bool avoidHotbar = false)
        {
            if (target == null || src == null || amount <= 0) return 0;
            int max = Mathf.Max(1, src.m_shared.m_maxStackSize);
            int remaining = amount;

            // 1. Top up existing stacks (same rules vanilla uses for stacking).
            if (max > 1)
            {
                bool changed = false;
                foreach (var t in target.GetAllItems())
                {
                    if (remaining <= 0) break;
                    if (t.m_stack >= max || !Mergeable(t, src)) continue;
                    int n = Mathf.Min(max - t.m_stack, remaining);
                    t.m_stack += n;
                    remaining -= n;
                    changed = true;
                }
                if (changed) Util.MarkChanged(target);
            }

            // 2. Fill empty slots. Valheim's public AddItem(item, pos) would first top up any non-full stack with the
            //    same name, quality and world level - also one of a different style - so AddAt places the copy
            //    exactly in the slot (Valheim's private AddItem(item, amount, x, y)).
            if (remaining > 0)
            {
                var occ = Occupancy(target);
                int w = target.GetWidth(), h = target.GetHeight();
                foreach (var pos in SlotOrder(w, h, avoidHotbar))
                {
                    if (remaining <= 0) break;
                    if (occ[pos.x, pos.y]) continue;
                    int n = Mathf.Min(max, remaining);
                    var tmp = src.Clone();
                    tmp.m_stack = n;
                    tmp.m_equipped = false;
                    if (AddAt(target, tmp, pos))
                    {
                        occ[pos.x, pos.y] = true;
                        remaining -= n;
                    }
                    else break;
                }
            }
            return amount - remaining;
        }

        private static readonly MethodInfo AddItemAt = AccessTools.Method(typeof(Inventory), "AddItem",
            new[] { typeof(ItemDrop.ItemData), typeof(int), typeof(int), typeof(int), typeof(bool) });

        /// <summary>Put a whole stack into one empty slot without merging it anywhere else.</summary>
        private static bool AddAt(Inventory target, ItemDrop.ItemData item, Vector2i pos)
        {
            if (AddItemAt != null)
            {
                try { return (bool)AddItemAt.Invoke(target, new object[] { item, item.m_stack, pos.x, pos.y, false }); }
                catch (Exception e) { Plugin.Log.LogDebug($"Inventory.AddItem(x, y) failed: {e.Message}"); }
            }
            return target.AddItem(item, pos); // fallback if a game update renamed it: may merge styles, Safety corrects
        }

        private static IEnumerable<Vector2i> SlotOrder(int w, int h, bool avoidHotbar)
        {
            if (!avoidHotbar)
            {
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++) yield return new Vector2i(x, y);
                yield break;
            }
            for (int y = 1; y < h; y++)
                for (int x = 0; x < w; x++) yield return new Vector2i(x, y);
            for (int x = 0; x < w; x++) yield return new Vector2i(x, 0);
        }

        /// <summary>Valheim only crafts with items made for the current world level (or higher).</summary>
        public static bool WorldLevelOk(ItemDrop.ItemData it) => it.m_worldLevel >= Game.m_worldLevel;

        public static int CountByName(Inventory inv, string name, int quality = -1, bool skipEquipped = true, bool matchWorldLevel = false)
        {
            int n = 0;
            foreach (var it in inv.GetAllItems())
            {
                if (it.m_shared.m_name != name) continue;
                if (quality >= 0 && it.m_quality != quality) continue;
                if (skipEquipped && it.m_equipped) continue;
                if (matchWorldLevel && !WorldLevelOk(it)) continue;
                n += it.m_stack;
            }
            return n;
        }

        /// <summary>Remove up to amount items by name (smallest stacks first). Returns removed count.</summary>
        public static int RemoveByName(Inventory inv, string name, int amount, int quality = -1, bool skipEquipped = true)
        {
            if (amount <= 0) return 0;
            var list = new List<ItemDrop.ItemData>();
            foreach (var it in inv.GetAllItems())
            {
                if (it.m_shared.m_name != name) continue;
                if (quality >= 0 && it.m_quality != quality) continue;
                if (skipEquipped && it.m_equipped) continue;
                list.Add(it);
            }
            list.Sort((a, b) => a.m_stack.CompareTo(b.m_stack));
            int removed = 0;
            foreach (var it in list)
            {
                if (removed >= amount) break;
                int n = Mathf.Min(it.m_stack, amount - removed);
                if (inv.RemoveItem(it, n)) removed += n;
            }
            return removed;
        }
    }
}
