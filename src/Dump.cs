using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace StorageCore
{
    /// <summary>
    /// Console command "storagecore_dump": writes a snapshot of everything around the player to the log - the session,
    /// settings, the cores nearby and every chest of the nearest one (who holds it, open, filter, fill, vault tier) plus
    /// the chests in range that are not connected and why. When something looks wrong, the player types it and sends
    /// the log. Read-only (changes nothing), no cheat needed. Never writes player names: other clients are only
    /// "another player" or "the server".
    /// </summary>
    internal static class Dump
    {
        private const string Command = "storagecore_dump";
        private const float CoreSearch = 60f;
        private const int MaxChests = 200;
        private static bool _registered;

        public static void RegisterCommand()
        {
            if (_registered) return;
            _registered = true;
            try
            {
                new Terminal.ConsoleCommand(Command, "Storage Core: write the state of the cores and chests around you to the log (for bug reports)",
                    (Terminal.ConsoleEvent)(args =>
                    {
                        int lines = Write();
                        args.Context?.AddString(lines > 0
                            ? $"Storage Core: {lines} lines written to BepInEx\\LogOutput.log ([Dump] lines)."
                            : "Storage Core: load a world first.");
                    }));
            }
            catch (Exception e) { Plugin.Log.LogWarning($"Dump command not available: {e.Message}"); }
        }

        private static int _lines;

        private static void Line(string s)
        {
            Plugin.Log.LogInfo("[Dump] " + s);
            _lines++;
        }

        /// <summary>Writes the snapshot; returns the number of lines (0 = no world loaded).</summary>
        public static int Write()
        {
            _lines = 0;
            var p = Player.m_localPlayer;
            if (p == null || ZNet.instance == null) return 0;
            try
            {
                Line($"---- {Plugin.ModName} {Plugin.ModVersion} ----");
                Line("Session: " + Session());
                Line(Diagnostics.SettingsSummary());
                Line("Building/crafting: " + VanillaCrafting.StateText());
                Line("Chest claims: " + Ownership.StateText());
                Line("Other mods on the same game methods: " + Diagnostics.OtherModsText());
                Line($"Loaded: {Registry.Containers.Count} chests, {Registry.Cores.Count} cores; you are near ({p.transform.position.x:0}, {p.transform.position.z:0}), " +
                     $"in build mode: {(p.InPlaceMode() ? "yes" : "no")}, no-cost mode: {(p.NoCostCheat() ? "ON" : "off")}");

                var pos = p.transform.position;
                var cores = Registry.Cores.Where(c => c != null && (c.transform.position - pos).sqrMagnitude <= CoreSearch * CoreSearch)
                    .OrderBy(c => (c.transform.position - pos).sqrMagnitude).ToList();
                Line($"Cores within {CoreSearch:0} m: {cores.Count}");
                foreach (var core in cores)
                {
                    var net = StorageNetwork.ForCore(core);
                    Line($"  {Utils.GetPrefabName(core.gameObject)} at {core.transform.position:F0}, {Vector3.Distance(core.transform.position, pos):0} m away, " +
                         $"colour {ObeliskColor.Pack(ObeliskColor.Current(core)):X6}, held by {Holder(core)}, {net.All.Count} chests connected");
                }
                if (cores.Count == 0) return _lines;

                var nearest = cores[0];
                var all = StorageNetwork.ForCore(nearest);
                all.ViewAll = true;
                Line($"Chests of the nearest core ({all.All.Count}, nearest first):");
                foreach (var c in all.All.Take(MaxChests)) Line("  " + Describe(c, nearest.transform.position));
                if (all.All.Count > MaxChests) Line($"  ... and {all.All.Count - MaxChests} more");

                // In range but not connected, with the reason
                float r = ConfigSync.CoreRadius;
                var connected = new HashSet<Container>(all.All);
                var others = Registry.Containers
                    .Where(c => c != null && !connected.Contains(c) && (c.transform.position - nearest.transform.position).sqrMagnitude <= r * r)
                    .ToList();
                Line($"Chests in range but not connected: {others.Count}");
                foreach (var c in others.Take(MaxChests))
                    Line($"  {Utils.GetPrefabName(c.gameObject)} at {c.transform.position:F0}: {WhyNotConnected(c)}");
            }
            catch (Exception e) { Diagnostics.Error("storagecore_dump", e); }
            return _lines;
        }

        private static string Session()
        {
            var z = ZNet.instance;
            int peers = z.GetPeers().Count;
            if (z.IsServer())
                return peers == 0 ? "single player (or hosting alone)" : $"hosting with {peers} other player(s)";
            string server = z.IsCurrentServerDedicated() ? "a dedicated server" : "a player-hosted game";
            return $"joined {server}; server settings received: {(ConfigSync.FromServer ? "yes (server has the mod)" : "no")}";
        }

        /// <summary>Who may change the object right now. Never a name: other clients are "another player" or "the server".</summary>
        private static string Holder(Component c)
        {
            var zdo = Util.GetZDO(c);
            if (zdo == null) return "nobody (not loaded)";
            long owner = zdo.GetOwner();
            if (owner == 0) return "nobody";
            if (owner == ZDOMan.GetSessionID()) return "this client";
            var server = ZNet.instance.GetServerPeer();
            if (!ZNet.instance.IsServer() && server != null && server.m_uid == owner) return "the server";
            return "another player";
        }

        private static string Describe(Container c, Vector3 corePos)
        {
            if (c == null) return "(destroyed)";
            var inv = c.GetInventory();
            int stacks = inv != null ? inv.GetAllItems().Count : 0;
            int items = inv != null ? inv.GetAllItems().Sum(i => i.m_stack) : 0;
            int slots = inv != null ? inv.GetWidth() * inv.GetHeight() : 0;
            string what = Vault.Is(c)
                ? $"Rune Vault tier {Vault.Tier(c)} (grid {inv?.GetWidth()}x{inv?.GetHeight()})"
                : Utils.GetPrefabName(c.gameObject);
            var filter = ChestFilter.Get(c);
            bool open = Util.IsOwner(c) ? c.IsInUse() : StorageNetwork.OpenByOthers(c);
            return $"{what} at {c.transform.position:F0}, {Vector3.Distance(c.transform.position, corePos):0} m from the core: held by {Holder(c)}" +
                   $"{(open ? ", OPEN in a chest window" : "")}{(Ownership.IsPending(c) ? ", claim waiting" : "")}{(Ownership.IsHeld(c) ? ", held for an action" : "")}" +
                   $"{(Ownership.RecentlyDenied(c) ? ", refused a moment ago" : "")}, {stacks}/{slots} slots, {items} items" +
                   (filter != null ? $", filter: {ChestFilter.Describe(filter, 6)}" : "");
        }

        private static string WhyNotConnected(Container c)
        {
            if (Util.GetZDO(c) == null) return "not loaded";
            if (Registry.IsExcluded(c)) return "disconnected with K";
            if (!StorageNetwork.IsEligibleType(c))
            {
                if (c.GetComponent<TombStone>()) return "a grave";
                if (c.GetComponentInParent<Vagon>() || c.GetComponentInParent<Ship>()) return "cart or ship (IncludeCartsAndShips is off)";
                return "not built by a player (OnlyPlayerBuiltChests)";
            }
            if (!StorageNetwork.PrivacyAllows(c, Util.LocalPlayerId())) return "private chest of another player";
            if (!StorageNetwork.HasAccess(c)) return "protected by a ward you are not on";
            return "unknown (please report)";
        }
    }
}
