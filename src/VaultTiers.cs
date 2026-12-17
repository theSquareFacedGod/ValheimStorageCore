using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace StorageCore
{
    /// <summary>
    /// Rune Vault tiers and in-place upgrades. A vault's tier is an int on its ZDO; the tier decides how many rows its
    /// chest grid has (always 8 wide). Upgrading only raises the tier and the grid height - items never move, and a
    /// vault never shrinks. Everything paid for upgrades is written to the ZDO and dropped again when the vault is
    /// removed or destroyed, together with the normal build cost.
    /// </summary>
    internal static class VaultTiers
    {
        public const string PaidKey = "StorageCore_VaultPaid";
        /// <summary>
        /// Rows the vault was upgraded to. Stored on the vault because the tier table can differ between clients (the
        /// server's table only arrives after spawning, a server without the mod syncs nothing, admins can edit it): a
        /// grid sized from a smaller table would lose its empty rows (capacity). Items are never lost that way:
        /// Inventory.Load keeps items below the grid and Container.UpdateRows grows the grid to the lowest used row.
        /// </summary>
        public const string RowsKey = "StorageCore_VaultRows";
        private static readonly int RowsHash = RowsKey.GetStableHashCode(); // read before every load of a vault
        private const int MaxRows = 16;

        internal class Tier
        {
            public int Number;
            public int Rows;
            public string Cost = "";          // PrefabName:Amount,... ("" for tier 1: the build cost)
            public string StationPrefab;      // e.g. "forge"; null = no station needed
            internal List<KeyValuePair<ItemDrop, int>> CostCache;
            internal CraftingStation StationCache;
            internal bool StationResolved;
        }

        /// <summary>Default table: tier 1 = the build piece, tiers 2-7 follow the biomes (Deep North comes later).</summary>
        public const string DefaultTable =
            "24=Bronze:4,FineWood:10@forge; 32=Iron:6,Stone:10@forge; 40=Silver:6,Obsidian:6@forge; " +
            "48=BlackMetal:8,LinenThread:6@forge; 56=BlackMarble:10,Eitr:4@blackforge; 64=FlametalNew:6,Grausten:10@blackforge";

        private static string _parsedFrom;
        private static List<Tier> _tiers = new List<Tier>();

        /// <summary>Only set by the self-test (storagecore_selftest): a tier table used instead of the setting, never saved.</summary>
        internal static string TestTableOverride;

        /// <summary>All tiers, index 0 = tier 1. Parsed from the (server's) VaultTiers setting.</summary>
        public static List<Tier> All
        {
            get
            {
                string raw = TestTableOverride ?? ConfigSync.VaultTiers;
                if (string.IsNullOrWhiteSpace(raw)) raw = DefaultTable; // an emptied setting must not switch upgrades off
                if (raw != _parsedFrom)
                {
                    _parsedFrom = raw;
                    _tiers = Parse(raw);
                    NextTextCache.Clear();
                }
                return _tiers;
            }
        }

        public static int MaxTier => All.Count;

        public static Tier Get(int tier) => tier >= 1 && tier <= All.Count ? All[tier - 1] : null;

        private static List<Tier> Parse(string raw)
        {
            var list = new List<Tier> { new Tier { Number = 1, Rows = VaultPiece.Tier1Rows } };
            foreach (var part in (raw ?? "").Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                try
                {
                    var p = part.Trim();
                    if (p.Length == 0) continue;
                    int eq = p.IndexOf('=');
                    if (eq <= 0) throw new FormatException("missing '='");
                    int slots = int.Parse(p.Substring(0, eq).Trim());
                    string rest = p.Substring(eq + 1);
                    string station = null;
                    int at = rest.IndexOf('@');
                    if (at >= 0) { station = rest.Substring(at + 1).Trim(); rest = rest.Substring(0, at); }
                    int rows = Mathf.Max(list[list.Count - 1].Rows, Mathf.CeilToInt(slots / (float)VaultPiece.Width)); // never shrink
                    rows = Mathf.Min(rows, MaxRows);
                    list.Add(new Tier { Number = list.Count + 1, Rows = rows, Cost = rest.Trim(), StationPrefab = string.IsNullOrEmpty(station) ? null : station });
                }
                catch (Exception e)
                {
                    // A half-read table would silently change or switch off upgrades; use the default instead.
                    if (raw == DefaultTable) { Plugin.Log.LogError($"VaultTiers: default table unreadable ({e.Message})"); break; }
                    Plugin.Log.LogWarning($"VaultTiers: could not read '{part.Trim()}' ({e.Message}) - using the default tier table instead. " +
                                          "Check the VaultTiers line in StorageCore.cfg (it must start with 'VaultTiers =' only once).");
                    Util.Message(Tr.T("vault.msg.tiererror"));
                    return Parse(DefaultTable);
                }
            }
            return list;
        }

        // ------------------------------------------------------------------ grid size
        /// <summary>
        /// Rows for this vault: its tier's rows in the table (tiers above the table's end keep the biggest known size),
        /// but never fewer than the rows stored on the vault when it was upgraded.
        /// </summary>
        public static int RowsFor(Container c)
        {
            int t = Mathf.Min(Vault.Tier(c), MaxTier);
            int rows = Get(t)?.Rows ?? VaultPiece.Tier1Rows;
            var zdo = Util.GetZDO(c);
            int stored = zdo != null ? Mathf.Min(zdo.GetInt(RowsHash, 0), MaxRows) : 0;
            return Mathf.Max(rows, stored);
        }

        /// <summary>
        /// Sets the grid height from the tier. Container.m_height is what Valheim's own UpdateRows() uses on every
        /// load, so setting it (not only the inventory) keeps the size; the inventory is grown right away too.
        /// </summary>
        public static void Apply(Container c)
        {
            if (c == null || !Vault.Is(c)) return;
            int rows = RowsFor(c);
            if (rows < c.m_height) rows = c.m_height; // never shrink (e.g. before the server's table arrived)
            c.m_height = rows;
            var inv = c.GetInventory();
            if (inv != null && inv.GetHeight() < rows) inv.SetHeight(rows);
        }

        /// <summary>Harmony prefix for Container.Load: a tier change from another player grows the grid before loading.</summary>
        public static void Container_Load_Prefix(Container __instance)
        {
            try { if (Vault.Is(__instance)) Apply(__instance); }
            catch (Exception e) { Diagnostics.Error("Vault grid before loading", e); }
        }

        /// <summary>After the server's table arrived: resize all loaded vaults.</summary>
        public static void ApplyAll()
        {
            foreach (var c in Registry.Containers)
                if (c != null && Vault.Is(c)) Apply(c);
        }

        /// <summary>
        /// One check per vault shortly after it loaded and after each tier change. With LogEveryTransfer on it writes
        /// the vault's state (tier, grid, stored and table rows, items), so one LogOutput.log shows whether a vault
        /// ever loads at the wrong size. Always logged as a warning: a grid smaller than the stored rows (capacity lost,
        /// items are safe) and items outside the grid (beside it, Valheim drops them on the next load).
        /// </summary>
        public static bool CheckState(Container c)
        {
            try
            {
                var zdo = Util.GetZDO(c);
                var inv = c != null ? c.GetInventory() : null;
                if (zdo == null || inv == null) return false;
                int tier = Vault.Tier(c);
                int stored = zdo.GetInt(RowsKey, 0);
                int tableRows = Get(Mathf.Min(tier, MaxTier))?.Rows ?? VaultPiece.Tier1Rows;
                int w = inv.GetWidth(), h = inv.GetHeight();
                int stacks = 0, total = 0, lastRow = 0, outside = 0;
                foreach (var it in inv.GetAllItems())
                {
                    stacks++;
                    total += it.m_stack;
                    var p = it.m_gridPos;
                    if (p.x < 0 || p.y < 0 || p.x >= w || p.y >= h) outside++;
                    else lastRow = Mathf.Max(lastRow, p.y + 1);
                }
                string where = $"Rune Vault at {c.transform.position:F0}";
                if (Safety.Debug)
                    Diagnostics.Log($"[Vault] {where}: tier {tier}, grid {w}x{h} ({w * h} slots), stored rows {(stored > 0 ? stored.ToString() : "none")}, " +
                                    $"table rows {tableRows} ({(ConfigSync.FromServer ? "server" : "local")} table), {stacks} stacks / {total} items, " +
                                    $"last used row {lastRow}, owner {(Util.IsOwner(c) ? "yes" : "no")}");
                bool ok = true;
                if (stored > 0 && h < Mathf.Min(stored, MaxRows))
                {
                    ok = false;
                    Plugin.Log.LogWarning($"[Safety] {where}: grid has {h} rows but the vault was upgraded to {stored} rows");
                }
                if (outside > 0)
                {
                    ok = false;
                    Plugin.Log.LogWarning($"[Safety] {where}: {outside} item stack(s) lie outside its {w}x{h} grid");
                }
                return ok;
            }
            catch (Exception e) { Diagnostics.Error("Vault state check", e); return false; }
        }

        // ------------------------------------------------------------------ costs
        /// <summary>
        /// The tier's upgrade cost as items. Cached on the tier (the Vaults tab asks for every vault on every refresh,
        /// and looking the items up searches thousands of prefabs); a new table creates new tiers, so no stale cache.
        /// </summary>
        internal static List<KeyValuePair<ItemDrop, int>> Costs(Tier t)
        {
            if (t == null || ZNetScene.instance == null) return new List<KeyValuePair<ItemDrop, int>>();
            if (t.CostCache != null) return t.CostCache;
            var list = new List<KeyValuePair<ItemDrop, int>>();
            foreach (var r in CorePiece.ParseRecipe(ZNetScene.instance.m_prefabs, t.Cost, fallback: false))
                if (r.m_resItem != null && r.m_amount > 0) list.Add(new KeyValuePair<ItemDrop, int>(r.m_resItem, r.m_amount));
            t.CostCache = list;
            return list;
        }

        internal static string CostText(Tier t) =>
            string.Join(", ", Costs(t).Select(kv => $"{kv.Value} {Util.Localize(kv.Key.m_itemData.m_shared.m_name)}").ToArray());

        internal static CraftingStation StationPrefab(Tier t)
        {
            if (t?.StationPrefab == null || ZNetScene.instance == null) return null;
            if (t.StationResolved) return t.StationCache;
            var go = CorePiece.Find(ZNetScene.instance.m_prefabs, t.StationPrefab);
            t.StationCache = go != null ? go.GetComponent<CraftingStation>() : null;
            t.StationResolved = true;
            return t.StationCache;
        }

        internal static string StationName(Tier t)
        {
            var st = StationPrefab(t);
            return st != null ? Util.Localize(st.m_name) : t?.StationPrefab;
        }

        private static readonly Dictionary<int, string> NextTextCache = new Dictionary<int, string>();

        /// <summary>The cached texts are in the old language after a language change.</summary>
        internal static void ClearTextCache() => NextTextCache.Clear();

        /// <summary>One line for hover text and the panel: "Tier 3 (32 slots): 6 Iron, 10 Stone - needs Forge" (cached).</summary>
        internal static string NextText(Container c)
        {
            int tier = Vault.Tier(c);
            var next = Get(tier + 1);
            if (next == null) return Tr.T("vault.highest");
            int rows = RowsAfterUpgrade(c, next);
            bool free = UpgradesFree(Player.m_localPlayer);
            int key = next.Number * 100 + rows + (free ? 100000 : 0);
            if (NextTextCache.TryGetValue(key, out var s)) return s;
            string st = next.StationPrefab != null ? " - " + Tr.F("vault.next.station", StationName(next)) : "";
            s = Tr.F("vault.next", next.Number, rows * VaultPiece.Width, free ? Tr.T("vault.free") : CostText(next)) + st;
            NextTextCache[key] = s;
            return s;
        }

        /// <summary>Rows the vault has after upgrading to <paramref name="next"/>: a vault never shrinks, even if the table was made smaller.</summary>
        private static int RowsAfterUpgrade(Container c, Tier next)
        {
            int now = RowsFor(c);
            var inv = c != null ? c.GetInventory() : null;
            if (inv != null) now = Mathf.Max(now, inv.GetHeight());
            return Mathf.Max(now, next.Rows);
        }

        // ------------------------------------------------------------------ upgrade
        /// <summary>
        /// Upgrade the vault by one tier with materials from the inventory and (if a core covers the vault) the
        /// connected chests. All or nothing; every material move is checked by Safety.
        /// </summary>
        public static void TryUpgrade(Container vault, Action<string> done)
        {
            if (vault == null) return;
            int tier = Vault.Tier(vault);
            var next = Get(tier + 1);
            if (next == null) { done?.Invoke(Tr.T("vault.msg.maxtier")); return; }
            var player = Player.m_localPlayer;
            if (player == null) return;

            var station = StationPrefab(next);
            if (next.StationPrefab != null && station == null)
            {
                done?.Invoke("<color=#ff9a6a>" + Tr.F("vault.msg.nostation", next.StationPrefab) + "</color>");
                return;
            }
            if (station != null && CraftingStation.HaveBuildStationInRange(station.m_name, vault.transform.position) == null)
            {
                done?.Invoke("<color=#ff9a6a>" + Tr.F("vault.msg.needstation", Util.Localize(station.m_name)) + "</color>");
                return;
            }
            var costs = Costs(next);
            if (costs.Count == 0 && !string.IsNullOrEmpty(next.Cost))
            {
                done?.Invoke("<color=#ff9a6a>" + Tr.T("vault.msg.badcost") + "</color>");
                return;
            }

            var net = StorageNetwork.ForPosition(vault.transform.position);
            var names = new HashSet<string>(costs.Select(kv => kv.Key.m_itemData.m_shared.m_name));
            var claim = new List<Container> { vault };
            if (net != null) { net.ViewAll = true; claim.AddRange(net.HoldingAny(names)); net.ViewAll = false; }

            Ownership.Use(claim, () =>
            {
                if (vault == null || Player.m_localPlayer == null) return;
                if (!Util.IsOwner(vault))
                {
                    done?.Invoke("<color=#ff9a6a>" + Tr.T("vault.msg.inuse") + "</color>");
                    return;
                }
                if (Vault.Tier(vault) != tier) { done?.Invoke(Tr.T("vault.msg.changed")); return; }
                var inv = Player.m_localPlayer.GetInventory();
                bool free = UpgradesFree(Player.m_localPlayer);
                var chests = net != null ? net.Usable.ToList() : new List<Container>();

                // enough of everything?
                var missing = new List<string>();
                foreach (var kv in costs)
                {
                    string n = kv.Key.m_itemData.m_shared.m_name;
                    int have = InvUtil.CountByName(inv, n) + (net != null ? net.CountByName(n) : 0);
                    if (have < kv.Value) missing.Add($"{kv.Value - have} {Util.Localize(n)}");
                }
                if (!free && missing.Count > 0)
                {
                    done?.Invoke("<color=#ff9a6a>" + Tr.F("vault.msg.missing", string.Join(", ", missing.ToArray())) + "</color>");
                    return;
                }

                if (!free)
                {
                    foreach (var kv in costs)
                    {
                        string n = kv.Key.m_itemData.m_shared.m_name;
                        var match = Safety.ByName(n);
                        int before = Safety.Count(inv, chests, match);
                        int got = InvUtil.RemoveByName(inv, n, kv.Value);
                        if (got < kv.Value && net != null) got += net.RemoveByName(n, kv.Value - got);
                        int after = Safety.Count(inv, chests, match);
                        var sample = kv.Key.m_itemData.Clone();
                        sample.m_dropPrefab = kv.Key.gameObject;
                        Safety.Enforce("Vault upgrade", sample, before, after, -kv.Value, inv, chests, match);
                    }
                }

                int rows = RowsAfterUpgrade(vault, next);
                var zdo = Util.GetZDO(vault);
                zdo.Set(Vault.TierKey, next.Number);
                zdo.Set(RowsKey, rows);
                if (!free && !string.IsNullOrEmpty(next.Cost))
                {
                    string paid = zdo.GetString(PaidKey, "");
                    zdo.Set(PaidKey, string.IsNullOrEmpty(paid) ? next.Cost : paid + ";" + next.Cost);
                }
                Apply(vault);
                VanillaCrafting.Invalidate();
                try
                {
                    var fx = station != null ? station.m_craftItemDoneEffects : InventoryGui.instance?.m_craftItemDoneEffects;
                    fx?.Create(vault.transform.position + Vector3.up * 0.5f, Quaternion.identity);
                }
                catch { }
                if (Safety.Debug) Safety.Log($"Vault upgrade: tier {tier} -> {next.Number}, {rows * VaultPiece.Width} slots, " +
                           (free ? "free (no-cost mode or a world without build costs, nothing to refund)" : $"paid {next.Cost}"));
                done?.Invoke(Tr.F("vault.msg.upgraded", next.Number, rows * VaultPiece.Width));
            });
        }

        /// <summary>
        /// Upgrades cost nothing in no-cost mode and in worlds without build costs (like building there). Nothing is
        /// recorded as paid then, so nothing is refunded either.
        /// </summary>
        internal static bool UpgradesFree(Player p) =>
            (p != null && p.NoCostCheat()) || (ZoneSystem.instance != null && ZoneSystem.instance.GetGlobalKey(GlobalKeys.NoBuildCost));

        // ------------------------------------------------------------------ refund
        /// <summary>
        /// Harmony postfix for Piece.DropResources (runs when a piece is removed with the hammer or destroyed): a vault
        /// also gives back everything paid for its upgrades, the same way Valheim returns the build cost. Always exactly
        /// what was recorded as paid - also in a world without build costs, where Valheim itself drops nothing.
        /// </summary>
        public static void Piece_DropResources_Postfix(Piece __instance)
        {
            try
            {
                if (__instance == null) return;
                var c = __instance.GetComponent<Container>();
                if (c == null || !Vault.Is(c)) return;
                var zdo = Util.GetZDO(c);
                string paid = zdo != null ? zdo.GetString(PaidKey, "") : "";
                if (string.IsNullOrEmpty(paid) || ObjectDB.instance == null) return;
                var pos = __instance.transform.position + Vector3.up * 0.6f;
                int total = 0;
                foreach (var part in paid.Split(new[] { ';', ',' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    var kv = part.Split(':');
                    if (kv.Length != 2 || !int.TryParse(kv[1].Trim(), out int amount) || amount <= 0) continue;
                    var prefab = ObjectDB.instance.GetItemPrefab(kv[0].Trim());
                    if (prefab == null) { Plugin.Log.LogWarning($"Vault refund: unknown item '{kv[0].Trim()}'"); continue; }
                    while (amount > 0)
                    {
                        var drop = UnityEngine.Object.Instantiate(prefab, pos + UnityEngine.Random.insideUnitSphere * 0.2f, Quaternion.identity).GetComponent<ItemDrop>();
                        if (drop == null) break;
                        drop.SetStack(Mathf.Min(amount, drop.m_itemData.m_shared.m_maxStackSize));
                        ItemDrop.OnCreateNew(drop);
                        amount -= drop.m_itemData.m_stack;
                        total += drop.m_itemData.m_stack;
                    }
                }
                if (Safety.Debug) Safety.Log($"Vault refund: {total} upgrade materials dropped ({paid})");
            }
            catch (Exception e) { Plugin.Log.LogError(e); }
        }
    }
}
