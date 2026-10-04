using System;
using System.Collections.Generic;
using UnityEngine;

namespace StorageCore
{
    /// <summary>
    /// Conservation check around every item operation: count the affected item in the player's
    /// inventory and all usable chests before and after. If the change is not exactly what the
    /// operation intended, the difference is corrected (extra items removed, missing items given
    /// back) and a warning is written to the log. Counting only touches the one item type, so it
    /// is cheap even with many chests.
    /// </summary>
    internal static class Safety
    {
        public static bool Debug => ModConfig.DebugLogging != null && ModConfig.DebugLogging.Value;

        public static void Log(string msg)
        {
            if (Debug) Plugin.Log.LogInfo("[Transfer] " + msg);
        }

        public static int Count(Inventory player, IEnumerable<Container> chests, Func<ItemDrop.ItemData, bool> match)
        {
            int n = 0;
            if (player != null)
                foreach (var it in player.GetAllItems())
                    if (match(it)) n += it.m_stack;
            foreach (var c in chests)
            {
                if (c == null) continue;
                var inv = c.GetInventory();
                if (inv == null) continue;
                foreach (var it in inv.GetAllItems())
                    if (match(it)) n += it.m_stack;
            }
            return n;
        }

        /// <summary>
        /// Compare the real change with the expected change and fix any difference.
        /// Returns true when everything matched.
        /// </summary>
        public static bool Enforce(string op, ItemDrop.ItemData sample, int before, int after, int expectedDelta,
            Inventory player, IEnumerable<Container> chests, Func<ItemDrop.ItemData, bool> match)
        {
            int diff = (after - before) - expectedDelta;
            if (diff == 0)
            {
                // the normal case on every item move: no name lookup and no text unless the transfer log is on
                if (Debug) Log($"{op}: {(sample != null ? Util.ItemName(sample) : "?")} {before} -> {after} (expected {expectedDelta:+#;-#;0}) OK");
                return true;
            }
            string name = sample != null ? Util.ItemName(sample) : "?";

            Plugin.Log.LogWarning($"[Safety] {op}: {name} changed by {after - before}, expected {expectedDelta}. Correcting {diff:+#;-#;0}.");
            try
            {
                if (diff > 0)
                {
                    // Too many items: remove the surplus, player inventory first (never equipped items).
                    int left = diff;
                    if (player != null) left -= RemoveMatching(player, match, left);
                    foreach (var c in chests)
                    {
                        if (left <= 0) break;
                        if (c == null || !Util.IsOwner(c)) continue;
                        left -= RemoveMatching(c.GetInventory(), match, left);
                    }
                    if (left > 0) Plugin.Log.LogError($"[Safety] Could not remove {left} surplus {name}");
                }
                else if (sample != null && player != null)
                {
                    // Items went missing: give them back - into the inventory, else into a chest with room.
                    // Only if everything is full they are dropped (a fish dropped into water would swim away).
                    int missing = -diff;
                    int given = InvUtil.MoveInto(player, sample, missing);
                    foreach (var c in chests)
                    {
                        if (given >= missing) break;
                        if (c == null || !Util.IsOwner(c) || c.GetInventory() == null) continue;
                        given += InvUtil.MoveInto(c.GetInventory(), sample, missing - given);
                    }
                    if (given < missing)
                    {
                        var rest = sample.Clone();
                        rest.m_stack = missing - given;
                        var p = Player.m_localPlayer;
                        if (p != null)
                        {
                            Plugin.Log.LogWarning($"[Safety] Inventory and chests are full: dropped {rest.m_stack} {name} at your feet");
                            ItemDrop.DropItem(rest, rest.m_stack, p.transform.position + Vector3.up, Quaternion.identity);
                        }
                    }
                }
                Util.Message("Storage Core fixed an item count mismatch (see log)");
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"[Safety] Correction failed: {e}");
            }
            return false;
        }

        private static int RemoveMatching(Inventory inv, Func<ItemDrop.ItemData, bool> match, int amount)
        {
            if (inv == null || amount <= 0) return 0;
            int removed = 0;
            var list = new List<ItemDrop.ItemData>();
            foreach (var it in inv.GetAllItems())
                if (!it.m_equipped && match(it)) list.Add(it);
            foreach (var it in list)
            {
                if (removed >= amount) break;
                int n = Mathf.Min(it.m_stack, amount - removed);
                if (inv.RemoveItem(it, n)) removed += n;
            }
            return removed;
        }

        // The matchers run for every item in every chest, twice per operation: they compare values and build no strings.
        public static Func<ItemDrop.ItemData, bool> ByGroup(string groupKey) => it => InvUtil.InGroup(it, groupKey);
        /// <summary>Same item type, quality, style and world level as the sample (= same group key).</summary>
        public static Func<ItemDrop.ItemData, bool> Same(ItemDrop.ItemData sample) => it => InvUtil.SameStack(it, sample);
        public static Func<ItemDrop.ItemData, bool> ByName(string name) => it => it.m_shared.m_name == name;
        public static Func<ItemDrop.ItemData, bool> ByName(string name, int quality) =>
            it => it.m_shared.m_name == name && (quality < 0 || it.m_quality == quality);
    }
}
