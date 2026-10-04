using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace StorageCore
{
    internal class StorageEntry
    {
        public string Key;
        public ItemDrop.ItemData Sample;
        public int Count;
        public int Chests;
        public string DisplayName;
    }

    /// <summary>The set of chests connected to one or more Storage Cores.</summary>
    internal class StorageNetwork
    {
        public Vector3 Center;
        /// <summary>Chests in range that the local player may access (privacy + wards).</summary>
        public readonly List<Container> All = new List<Container>();

        /// <summary>
        /// View mode (the Storage Core window): show the contents of every connected chest, also the ones another
        /// player owns right now. Every client gets the chest data from the network, so this needs no locking.
        /// Items are only ever changed in <see cref="Usable"/> chests, which the window claims just for the action.
        /// </summary>
        public bool ViewAll;

        /// <summary>Only set by the self-test: "vaults first" without writing the config file.</summary>
        internal static bool? TestVaultsFirstOverride;
        private static bool VaultsFirstOn => TestVaultsFirstOverride ?? ModConfig.VaultsFirst.Value;

        /// <summary>Chests this client may change right now (it owns them and nobody has them open).</summary>
        public IEnumerable<Container> Usable => All.Where(c => c != null && Util.IsOwner(c) && !c.IsInUse());

        /// <summary>Chests whose contents are shown and counted.</summary>
        public IEnumerable<Container> Readable => ViewAll ? All.Where(c => c != null && Util.GetZDO(c) != null) : Usable;

        /// <summary>
        /// Chests this client can use now or after taking them over: its own (not open in a chest window) and the ones
        /// another player holds right now but nobody has open (or refused a moment ago). Building and station crafting
        /// count these, so both players at one core see the same materials; the chests are taken over right before the
        /// materials are used, and only chests this client holds are ever changed.
        /// </summary>
        public IEnumerable<Container> Claimable => All.Where(c => c != null && Util.GetZDO(c) != null &&
            (Util.IsOwner(c) ? !c.IsInUse() : !OpenByOthers(c) && !Ownership.RecentlyDenied(c)));

        /// <summary>Chests another player has open in the normal chest window.</summary>
        public int BusyCount => All.Count(c => c == null || OpenByOthers(c));

        public static bool OpenByOthers(Container c)
        {
            var zdo = Util.GetZDO(c);
            if (zdo == null) return true;
            if (Util.IsOwner(c)) return false;
            return zdo.GetInt(ZDOVars.s_inUse, 0) == 1;
        }

        /// <summary>Chests that (as far as this client knows) hold any item with one of these names.</summary>
        public List<Container> HoldingAny(ICollection<string> names) =>
            Readable.Where(c => c.GetInventory().GetAllItems().Any(i => names.Contains(i.m_shared.m_name))).ToList();

        /// <summary>
        /// Chests a deposit of this item can go to, so only those are claimed: filtered chests for it and chests that
        /// already hold it; all unfiltered chests only if those do not have room.
        /// </summary>
        public List<Container> DepositTargets(ItemDrop.ItemData item, int amount)
        {
            string name = item.m_shared.m_name;
            var list = new List<Container>();
            int space = 0;
            foreach (var c in Readable)
            {
                var f = ChestFilter.Get(c);
                bool fits = f != null ? ChestFilter.Accepts(f, item) : InvUtil.CountByName(c.GetInventory(), name, -1, false) > 0;
                if (!fits) continue;
                list.Add(c);
                space += InvUtil.FreeSpaceFor(c.GetInventory(), item);
            }
            if (space < amount)
            {
                foreach (var c in Readable)
                    if (ChestFilter.Get(c) == null && !list.Contains(c)) list.Add(c);
            }
            else if (VaultsFirstOn)
            {
                foreach (var c in Readable) // vaults with room come before normal chests, so claim them too
                    if (Vault.Is(c) && ChestFilter.Get(c) == null && !list.Contains(c) && InvUtil.EmptySlots(c.GetInventory()) > 0) list.Add(c);
            }
            return list;
        }

        /// <summary>
        /// "Move into vaults": moves everything from normal chests into Rune Vaults with room. Filters are respected:
        /// an item only goes to a vault that wants it at least as much as the chest it is in (an item in a Food chest
        /// stays there unless a vault is tagged Food). Vaults that already hold the item come first. Every item type
        /// moved is checked by Safety. Returns the number of stacks moved; 'emptied' lists the chests that are empty now.
        /// </summary>
        public int MoveIntoVaults(out List<Container> emptied)
        {
            emptied = new List<Container>();
            var usable = Usable.ToList();
            foreach (var c in usable) Util.RefreshContainer(c);
            var vaults = usable.Where(Vault.Is).ToList();
            var chests = usable.Where(c => !Vault.Is(c)).ToList();
            if (vaults.Count == 0 || chests.Count == 0) return 0;
            var filters = usable.ToDictionary(c => c, ChestFilter.Get);
            var hadItems = new HashSet<Container>(chests.Where(c => c.GetInventory().NrOfItems() > 0));
            int moves = 0;
            using (var batch = new ContainerBatch())
            {
                foreach (var src in chests)
                {
                    foreach (var it in src.GetInventory().GetAllItems().ToList())
                    {
                        if (it.m_equipped) continue;
                        int srcSpec = ChestFilter.Specificity(filters[src], it);
                        var targets = vaults
                            .Where(v => filters[v] == null ? srcSpec == 0 : ChestFilter.Specificity(filters[v], it) >= Mathf.Max(1, srcSpec))
                            .Where(v => InvUtil.FreeSpaceFor(v.GetInventory(), it) > 0)
                            .OrderByDescending(v => ChestFilter.Specificity(filters[v], it))
                            .ThenByDescending(v => InvUtil.CountByName(v.GetInventory(), it.m_shared.m_name, -1, false))
                            .ToList();
                        if (targets.Count == 0) continue;
                        var sample = it.Clone();
                        var match = Safety.Same(sample);
                        int before = Safety.Count(null, usable, match);
                        int left = it.m_stack;
                        batch.Touch(src);
                        foreach (var v in targets)
                        {
                            if (left <= 0) break;
                            batch.Touch(v);
                            int n = InvUtil.MoveInto(v.GetInventory(), it, left);
                            if (n <= 0) continue;
                            src.GetInventory().RemoveItem(it, n);
                            left -= n;
                        }
                        if (left < sample.m_stack) moves++;
                        int after = Safety.Count(null, usable, match);
                        Safety.Enforce("Move into vaults", sample, before, after, 0, null, usable, match);
                    }
                }
            }
            foreach (var c in hadItems)
                if (c.GetInventory().NrOfItems() == 0) emptied.Add(c);
            if (Safety.Debug) Safety.Log($"Move into vaults: {moves} stacks moved, {emptied.Count} chest(s) empty now");
            return moves;
        }

        /// <summary>Chests that (as far as this client knows) hold items of the group.</summary>
        public List<Container> Holding(string groupKey) =>
            Readable.Where(c => c.GetInventory().GetAllItems().Any(i => InvUtil.InGroup(i, groupKey))).ToList();

        // ------------------------------------------------------------------ building
        // What a chest is never changes, so the (slow) component lookups are done once per chest.
        private const int FlagTomb = 1, FlagCartOrShip = 2, FlagPlayerBuilt = 4;
        private static readonly Dictionary<Container, int> TypeFlags = new Dictionary<Container, int>();

        private static int Flags(Container c)
        {
            if (TypeFlags.TryGetValue(c, out int f)) return f;
            if (TypeFlags.Count > 4096) TypeFlags.Clear(); // forget destroyed chests now and then
            f = 0;
            if (c.GetComponent<TombStone>()) f |= FlagTomb;
            if (c.GetComponentInParent<Vagon>() || c.GetComponentInParent<Ship>()) f |= FlagCartOrShip;
            var piece = c.GetComponentInParent<Piece>();
            if (piece != null && piece.IsPlacedByPlayer()) f |= FlagPlayerBuilt;
            TypeFlags[c] = f;
            return f;
        }

        public static bool IsEligibleType(Container c)
        {
            if (c == null) return false;
            var nview = Util.GetNView(c);
            if (nview == null || !nview.IsValid()) return false;
            int f = Flags(c);
            if ((f & FlagTomb) != 0) return false;
            if (!ModConfig.IncludeCartsAndShips.Value && (f & FlagCartOrShip) != 0) return false;
            if (ConfigSync.OnlyPlayerBuilt && (f & FlagPlayerBuilt) == 0) return false;
            return true;
        }

        public static bool HasAccess(Container c)
        {
            if (!PrivacyAllows(c, Util.LocalPlayerId())) return false;
            if (c.m_checkGuardStone && !PrivateArea.CheckAccess(c.transform.position, 0f, false, false)) return false;
            return true;
        }

        /// <summary>Same rules as vanilla Container.CheckAccess (which is private).</summary>
        public static bool PrivacyAllows(Container c, long playerId)
        {
            switch (c.m_privacy)
            {
                case Container.PrivacySetting.Public:
                    return true;
                case Container.PrivacySetting.Private:
                    var piece = c.GetComponent<Piece>();
                    return piece != null && piece.GetCreator() == playerId;
                default:
                    return false; // vanilla: "Group" chests can't be opened
            }
        }

        public static StorageNetwork ForCore(CoreBlock core)
        {
            var net = new StorageNetwork { Center = core.transform.position };
            float r = ConfigSync.CoreRadius;
            float r2 = r * r;
            foreach (var c in Registry.Containers)
            {
                if (c == null) continue;
                if ((c.transform.position - net.Center).sqrMagnitude > r2) continue;
                if (!IsEligibleType(c) || Registry.IsExcluded(c) || !HasAccess(c)) continue;
                net.All.Add(c);
            }
            net.All.Sort((a, b) => (a.transform.position - net.Center).sqrMagnitude.CompareTo((b.transform.position - net.Center).sqrMagnitude));
            return net;
        }

        /// <summary>Union of all networks whose core covers the given position (used for vanilla crafting/building).</summary>
        public static StorageNetwork ForPosition(Vector3 pos)
        {
            var cores = Registry.CoresCovering(pos);
            if (cores.Count == 0) return null;
            var net = new StorageNetwork { Center = pos };
            var seen = new HashSet<Container>();
            foreach (var core in cores)
                foreach (var c in ForCore(core).All)
                    if (seen.Add(c)) net.All.Add(c);
            return net;
        }

        // ------------------------------------------------------------------ queries
        public List<StorageEntry> Aggregate()
        {
            var map = new Dictionary<string, StorageEntry>();
            foreach (var c in Readable)
            {
                var seenInThis = new HashSet<string>();
                foreach (var it in c.GetInventory().GetAllItems())
                {
                    string key = InvUtil.GroupKey(it);
                    if (!map.TryGetValue(key, out var e))
                    {
                        e = new StorageEntry { Key = key, Sample = it, DisplayName = Util.ItemName(it) };
                        map[key] = e;
                    }
                    e.Count += it.m_stack;
                    if (seenInThis.Add(key)) e.Chests++;
                }
            }
            return map.Values.ToList();
        }

        public void SlotStats(out int used, out int total)
        {
            used = 0; total = 0;
            foreach (var c in Readable)
            {
                var inv = c.GetInventory();
                total += InvUtil.TotalSlots(inv);
                used += inv.GetAllItems().Count;
            }
        }

        /// <param name="matchWorldLevel">Only items Valheim's crafting accepts (world level, see InvUtil.WorldLevelOk).</param>
        public int CountByName(string name, int quality = -1, bool matchWorldLevel = false) =>
            CountByName(Readable, name, quality, matchWorldLevel);

        public static int CountByName(IEnumerable<Container> chests, string name, int quality, bool matchWorldLevel)
        {
            int n = 0;
            foreach (var c in chests) n += InvUtil.CountByName(c.GetInventory(), name, quality, false, matchWorldLevel);
            return n;
        }

        public Dictionary<string, int> CountsByName(bool matchWorldLevel = false) => CountsByName(Readable, matchWorldLevel);

        public static Dictionary<string, int> CountsByName(IEnumerable<Container> chests, bool matchWorldLevel)
        {
            var d = new Dictionary<string, int>();
            foreach (var c in chests)
                foreach (var it in c.GetInventory().GetAllItems())
                {
                    if (matchWorldLevel && !InvUtil.WorldLevelOk(it)) continue;
                    d.TryGetValue(it.m_shared.m_name, out int n);
                    d[it.m_shared.m_name] = n + it.m_stack;
                }
            return d;
        }

        // ------------------------------------------------------------------ operations
        /// <summary>Remove items by name from the network (smallest stacks first). Returns removed count.</summary>
        public int RemoveByName(string name, int amount, int quality = -1, bool matchWorldLevel = false)
        {
            if (amount <= 0) return 0;
            var sources = new List<KeyValuePair<Container, ItemDrop.ItemData>>();
            foreach (var c in Usable)
            {
                Util.RefreshContainer(c);
                foreach (var it in c.GetInventory().GetAllItems())
                    if (it.m_shared.m_name == name && (quality < 0 || it.m_quality == quality) && (!matchWorldLevel || InvUtil.WorldLevelOk(it)))
                        sources.Add(new KeyValuePair<Container, ItemDrop.ItemData>(c, it));
            }
            sources.Sort((a, b) => a.Value.m_stack.CompareTo(b.Value.m_stack));
            int removed = 0;
            var from = new HashSet<Container>();
            using (var batch = new ContainerBatch())
            {
                foreach (var s in sources)
                {
                    if (removed >= amount) break;
                    if (!Util.IsOwner(s.Key)) continue;
                    int n = Mathf.Min(s.Value.m_stack, amount - removed);
                    batch.Touch(s.Key);
                    if (s.Key.GetInventory().RemoveItem(s.Value, n)) { removed += n; from.Add(s.Key); }
                }
            }
            if (Safety.Debug) Safety.Log($"RemoveByName {Util.Localize(name)} x{amount}: removed {removed} from {from.Count} chest{(from.Count == 1 ? "" : "s")}");
            return removed;
        }

        /// <summary>Move up to amount items of the given group into the target inventory.</summary>
        public int Take(string groupKey, int amount, Inventory target)
        {
            if (amount <= 0 || target == null) return 0;
            var usable = Usable.ToList();
            var sources = new List<KeyValuePair<Container, ItemDrop.ItemData>>();
            foreach (var c in usable)
            {
                Util.RefreshContainer(c);
                foreach (var it in c.GetInventory().GetAllItems())
                    if (InvUtil.InGroup(it, groupKey))
                        sources.Add(new KeyValuePair<Container, ItemDrop.ItemData>(c, it));
            }
            if (sources.Count == 0) return 0;
            // Empty the smallest stacks first so chests get tidier over time.
            sources.Sort((a, b) => a.Value.m_stack.CompareTo(b.Value.m_stack));

            var match = Safety.ByGroup(groupKey);
            var sample = sources[0].Value.Clone();
            int before = Safety.Count(target, usable, match);

            int moved = 0;
            using (var batch = new ContainerBatch())
            {
                foreach (var s in sources)
                {
                    if (moved >= amount) break;
                    if (!Util.IsOwner(s.Key)) continue;
                    int want = Mathf.Min(s.Value.m_stack, amount - moved);
                    int n = InvUtil.MoveInto(target, s.Value, want, avoidHotbar: true);
                    if (n <= 0) break; // player inventory is full
                    batch.Touch(s.Key);
                    s.Key.GetInventory().RemoveItem(s.Value, n);
                    moved += n;
                }
            }

            int after = Safety.Count(target, usable, match);
            Safety.Enforce("Take", sample, before, after, 0, target, usable, match);
            return moved;
        }

        /// <summary>
        /// Smart deposit:
        ///   0. chests whose filter accepts this item,
        ///   1. unfiltered chests that already contain the item (top up stacks, then their free slots),
        ///   2. if enabled, any unfiltered chest with room, preferring chests that hold similar items.
        /// Filtered chests never receive items outside their filter.
        /// </summary>
        public int Deposit(Inventory from, ItemDrop.ItemData item, int amount, ContainerBatch sharedBatch = null)
        {
            if (from == null || item == null || amount <= 0) return 0;
            if (item.m_equipped) return 0; // never store an item the player is wearing (see DepositAll)
            int remaining = Mathf.Min(amount, item.m_stack);
            var usable = Usable.ToList();
            if (sharedBatch == null) foreach (var c in usable) Util.RefreshContainer(c);

            string name = item.m_shared.m_name;
            string group = InvUtil.GroupKey(item);
            var match = Safety.ByGroup(group);
            var sample = item.Clone();
            int before = Safety.Count(from, usable, match);

            var batch = sharedBatch ?? new ContainerBatch();
            try
            {
                var filtered = new List<Container>();
                var spec = new Dictionary<Container, int>();
                var open = new List<Container>();
                foreach (var c in usable)
                {
                    var f = ChestFilter.Get(c);
                    if (f == null) { open.Add(c); continue; }
                    int sp = ChestFilter.Specificity(f, item);
                    if (sp > 0) { filtered.Add(c); spec[c] = sp; }
                }

                int Put(Container c, int n)
                {
                    batch.Touch(c);
                    return InvUtil.MoveInto(c.GetInventory(), item, n);
                }

                // Pass 0: chests that are set up for this item: exact item filters first, then Smelter, then other tags.
                foreach (var c in filtered.OrderByDescending(c => spec[c])
                             .ThenByDescending(c => VaultsFirstOn && Vault.Is(c))
                             .ThenByDescending(c => InvUtil.CountByName(c.GetInventory(), name, -1, false)))
                {
                    if (remaining <= 0) break;
                    remaining -= Put(c, remaining);
                }

                // Pass 1: chests that already hold this item, most of it first. With VaultsFirst: Rune Vaults that hold it,
                // then vaults with free slots, and only then normal chests that hold it - so items move into the vaults
                // over time and the old chests run empty.
                bool vaultsFirst = VaultsFirstOn;
                var holders = open
                    .Select(c => new { c, n = InvUtil.CountByName(c.GetInventory(), name, -1, false), v = vaultsFirst && Vault.Is(c) })
                    .Where(x => x.n > 0)
                    .OrderByDescending(x => x.v)
                    .ThenByDescending(x => x.n)
                    .Select(x => x.c)
                    .ToList();
                var emptyVaults = vaultsFirst
                    ? open.Where(c => Vault.Is(c) && !holders.Contains(c) && InvUtil.EmptySlots(c.GetInventory()) > 0)
                          .OrderBy(c => (c.transform.position - Center).sqrMagnitude).ToList()
                    : new List<Container>();
                int firstChestHolder = vaultsFirst ? holders.FindIndex(c => !Vault.Is(c)) : 0;
                if (firstChestHolder < 0) firstChestHolder = holders.Count;
                var order = new List<Container>(holders.Take(firstChestHolder));
                order.AddRange(emptyVaults);
                order.AddRange(holders.Skip(firstChestHolder));
                foreach (var c in order)
                {
                    if (remaining <= 0) break;
                    remaining -= Put(c, remaining);
                }
                holders.AddRange(emptyVaults); // not again in pass 2

                // Pass 2: any chest with room, preferring chests that hold items of the same kind.
                if (remaining > 0 && ModConfig.DepositIntoEmptyChests.Value)
                {
                    var type = item.m_shared.m_itemType;
                    var others = open
                        .Where(c => !holders.Contains(c) && InvUtil.EmptySlots(c.GetInventory()) > 0)
                        .Select(c => new
                        {
                            c,
                            similar = c.GetInventory().GetAllItems().Count(i => i.m_shared.m_itemType == type),
                            dist = (c.transform.position - Center).sqrMagnitude
                        })
                        .OrderByDescending(x => x.similar)
                        .ThenBy(x => x.dist)
                        .Select(x => x.c)
                        .ToList();
                    foreach (var c in others)
                    {
                        if (remaining <= 0) break;
                        remaining -= Put(c, remaining);
                    }
                }

                int deposited = Mathf.Min(amount, item.m_stack) - remaining;
                if (deposited > 0) from.RemoveItem(item, deposited);

                int after = Safety.Count(from, usable, match);
                Safety.Enforce("Deposit", sample, before, after, 0, from, usable, match);
                return deposited;
            }
            finally
            {
                if (sharedBatch == null) batch.Dispose();
            }
        }

        /// <summary>
        /// Tidy the connected chests:
        ///   1. items a filtered chest accepts move into it (from chests without that filter) until it is full,
        ///   2. half-full stacks of the same item are merged, into filtered chests for that item first, then into
        ///      the chest that already holds most of it. Items never leave a chest whose filter accepts them.
        /// Returns freed slots.
        /// </summary>
        public int Tidy(out int moves)
        {
            moves = 0;
            var usable = Usable.ToList();
            foreach (var c in usable) Util.RefreshContainer(c);
            int slotsBefore = usable.Sum(c => c.GetInventory().GetAllItems().Count);
            var filters = new Dictionary<Container, HashSet<string>>();
            foreach (var c in usable) filters[c] = ChestFilter.Get(c);
            int Spec(Container c, ItemDrop.ItemData it) => filters.TryGetValue(c, out var f) ? ChestFilter.Specificity(f, it) : 0;

            using (var batch = new ContainerBatch())
            {
                // Pass 1: fill filtered chests with the items they are set up for.
                foreach (var home in usable)
                {
                    if (filters[home] == null) continue;
                    foreach (var src in usable)
                    {
                        if (src == home) continue;
                        foreach (var it in src.GetInventory().GetAllItems().ToList())
                        {
                            // Move only into a chest that fits the item better than the one it is in now.
                            if (Spec(home, it) <= Spec(src, it)) continue;
                            if (InvUtil.FreeSpaceFor(home.GetInventory(), it) <= 0) continue;
                            var sample = it.Clone();
                            var match = Safety.Same(sample);
                            int before = Safety.Count(null, usable, match);
                            batch.Touch(home);
                            batch.Touch(src);
                            int n = InvUtil.MoveInto(home.GetInventory(), it, it.m_stack);
                            if (n > 0)
                            {
                                src.GetInventory().RemoveItem(it, n);
                                moves++;
                            }
                            int after = Safety.Count(null, usable, match);
                            Safety.Enforce("Tidy", sample, before, after, 0, null, usable, match);
                        }
                    }
                }

                // Pass 2: merge half-full stacks.
                var groups = new Dictionary<string, List<KeyValuePair<Container, ItemDrop.ItemData>>>();
                foreach (var c in usable)
                    foreach (var it in c.GetInventory().GetAllItems())
                    {
                        if (it.m_shared.m_maxStackSize <= 1 || it.m_stack >= it.m_shared.m_maxStackSize) continue;
                        string key = InvUtil.GroupKey(it); // same style only, like every other move (see InvUtil.Mergeable)
                        if (!groups.TryGetValue(key, out var list)) groups[key] = list = new List<KeyValuePair<Container, ItemDrop.ItemData>>();
                        list.Add(new KeyValuePair<Container, ItemDrop.ItemData>(c, it));
                    }

                foreach (var g in groups.Values)
                {
                    if (g.Count < 2) continue;
                    var first = g[0].Value;
                    var sample = first.Clone();
                    var match = Safety.Same(sample);
                    int before = Safety.Count(null, usable, match);

                    // 0 = filtered chest for this item, 1 = no filter, 2 = filtered for other items (only ever a source)
                    int Rank(Container c) => filters[c] == null ? 1 : (ChestFilter.Accepts(filters[c], first) ? 0 : 2);
                    var chestTotals = g.GroupBy(x => x.Key).ToDictionary(x => x.Key, x => x.Sum(y => y.Value.m_stack));
                    var partial = g.OrderBy(x => Rank(x.Key))
                                   .ThenByDescending(x => ChestFilter.Specificity(filters[x.Key], first))
                                   .ThenByDescending(x => chestTotals[x.Key])
                                   .ThenByDescending(x => x.Value.m_stack).ToList();
                    int max = first.m_shared.m_maxStackSize;
                    int i = 0, j = partial.Count - 1;
                    while (i < j)
                    {
                        var t = partial[i];
                        var s = partial[j];
                        if (Rank(t.Key) == 2) break; // never fill up a chest that is filtered for something else
                        int space = max - t.Value.m_stack;
                        if (space <= 0) { i++; continue; }
                        int n = Mathf.Min(space, s.Value.m_stack);
                        batch.Touch(t.Key);
                        batch.Touch(s.Key);
                        t.Value.m_stack += n;
                        Util.MarkChanged(t.Key.GetInventory());
                        s.Key.GetInventory().RemoveItem(s.Value, n);
                        moves++;
                        if (s.Value.m_stack <= 0 || !s.Key.GetInventory().ContainsItem(s.Value)) j--;
                        if (t.Value.m_stack >= max) i++;
                    }

                    int after = Safety.Count(null, usable, match);
                    Safety.Enforce("Tidy", sample, before, after, 0, null, usable, match);
                }
            }

            int slotsAfter = usable.Sum(c => c.GetInventory().GetAllItems().Count);
            if (Safety.Debug) Safety.Log($"Tidy: {moves} moves, {slotsBefore - slotsAfter} slots freed");
            return slotsBefore - slotsAfter;
        }

        /// <summary>Only food, meads/potions and ammo are ever refilled. Gear never is.</summary>
        public static bool IsRefillable(ItemDrop.ItemData it)
        {
            if (it == null || it.m_shared.m_maxStackSize <= 1) return false;
            var t = it.m_shared.m_itemType;
            return t == ItemDrop.ItemData.ItemType.Consumable ||
                   t == ItemDrop.ItemData.ItemType.Ammo ||
                   t == ItemDrop.ItemData.ItemType.AmmoNonEquipable;
        }

        /// <summary>
        /// Top up food, meads and ammo the player already carries to one full stack per item type,
        /// from the connected chests. Items stay in their slots (hotbar and quiver unchanged).
        /// </summary>
        public void Refill(Inventory inv, out int items, out int stacks)
        {
            items = 0; stacks = 0;
            if (inv == null) return;
            var usable = Usable.ToList();
            foreach (var c in usable) Util.RefreshContainer(c);

            // One target stack per item type: the biggest one the player carries.
            var targets = inv.GetAllItems()
                .Where(IsRefillable)
                .GroupBy(i => i.m_shared.m_name)
                .Select(g => g.OrderByDescending(i => i.m_stack).First())
                .Where(i => i.m_stack < i.m_shared.m_maxStackSize)
                .ToList();
            if (targets.Count == 0) return;

            using (var batch = new ContainerBatch())
            {
                foreach (var target in targets)
                {
                    string key = InvUtil.GroupKey(target);
                    var match = Safety.ByGroup(key);
                    var sample = target.Clone();
                    int before = Safety.Count(inv, usable, match);

                    var sources = new List<KeyValuePair<Container, ItemDrop.ItemData>>();
                    foreach (var c in usable)
                        foreach (var it in c.GetInventory().GetAllItems())
                            if (InvUtil.InGroup(it, key))
                                sources.Add(new KeyValuePair<Container, ItemDrop.ItemData>(c, it));
                    if (sources.Count == 0) continue;
                    sources.Sort((a, b) => a.Value.m_stack.CompareTo(b.Value.m_stack));

                    int need = target.m_shared.m_maxStackSize - target.m_stack;
                    int got = 0;
                    foreach (var s in sources)
                    {
                        if (got >= need) break;
                        if (!Util.IsOwner(s.Key)) continue;
                        int n = Mathf.Min(s.Value.m_stack, need - got);
                        batch.Touch(s.Key);
                        if (!s.Key.GetInventory().RemoveItem(s.Value, n)) continue;
                        target.m_stack += n;
                        got += n;
                    }
                    if (got > 0)
                    {
                        Util.MarkChanged(inv);
                        items += got;
                        stacks++;
                    }

                    int after = Safety.Count(inv, usable, match);
                    Safety.Enforce("Refill", sample, before, after, 0, inv, usable, match);
                }
            }
        }

        public static bool ShouldKeep(ItemDrop.ItemData it)
        {
            if (it == null) return true;
            if (ModConfig.KeepEquipped.Value && it.m_equipped) return true;
            if (ModConfig.KeepHotbar.Value && it.m_gridPos.y == 0) return true;
            var t = it.m_shared.m_itemType;
            if (ModConfig.KeepAmmo.Value && (t == ItemDrop.ItemData.ItemType.Ammo || t == ItemDrop.ItemData.ItemType.AmmoNonEquipable)) return true;
            if (ModConfig.KeepFood.Value && t == ItemDrop.ItemData.ItemType.Consumable) return true;
            if (KeepList.Contains(it)) return true;
            return false;
        }

        /// <summary>Deposit everything the player carries that is not kept. Returns (items, stacks).</summary>
        public void DepositAll(Player player, out int items, out int stacks, out int leftover)
        {
            items = 0; stacks = 0; leftover = 0;
            var inv = player.GetInventory();
            var list = inv.GetAllItems().Where(i => !ShouldKeep(i)).ToList();
            foreach (var c in Usable) Util.RefreshContainer(c);
            using (var batch = new ContainerBatch())
            {
                foreach (var it in list)
                {
                    int want = it.m_stack;
                    // AlwaysKeepEquipped is off: take the item off first. Removing it from the inventory while it is
                    // equipped would leave the player wearing it while it also lies in the chest.
                    bool wasEquipped = it.m_equipped;
                    if (wasEquipped) player.UnequipItem(it, false);
                    int n = Deposit(inv, it, want, batch);
                    if (wasEquipped && inv.ContainsItem(it)) player.EquipItem(it, false); // (partly) did not fit: put it back on
                    items += n;
                    if (n > 0) stacks++;
                    leftover += want - n;
                }
            }
        }
    }
}
