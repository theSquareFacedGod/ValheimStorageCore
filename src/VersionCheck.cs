using System;
using UnityEngine;
using System.Collections.Generic;

namespace StorageCore
{
    /// <summary>
    /// Warns when players (or the server) run different Storage Core versions. Mixed versions are not supported and
    /// cause confusing bugs, so every client says its version to everyone when it spawns and everyone answers once.
    /// Versions before 1.1.2 do not send it; an older server is still noticed through its settings package
    /// (see ConfigSync).
    /// </summary>
    internal static class VersionCheck
    {
        internal const string Rpc = "StorageCore_Version";

        /// <summary>Peers we already warned about (one warning per peer and session).</summary>
        private static readonly HashSet<long> Warned = new HashSet<long>();

        public static void ZNet_Awake_Postfix()
        {
            Warned.Clear();
            try
            {
                ZRoutedRpc.instance?.Register(Rpc, new Action<long, string, bool>(OnVersion));
            }
            catch (Exception e) { Plugin.Log.LogWarning($"Version check disabled: {e.Message}"); }
        }

        public static void Player_OnSpawned_Postfix(Player __instance)
        {
            try
            {
                if (__instance != Player.m_localPlayer || ZNet.instance == null || ZRoutedRpc.instance == null) return;
                ZRoutedRpc.instance.InvokeRoutedRPC(ZRoutedRpc.Everybody, Rpc, Plugin.ModVersion, false);
            }
            catch (Exception e) { Diagnostics.Error("Version check", e); }
        }

        private static void OnVersion(long sender, string version, bool reply)
        {
            try
            {
                if (ZNet.instance == null || sender == ZNet.GetUID()) return; // "everybody" includes ourselves
                if (!reply) ZRoutedRpc.instance.InvokeRoutedRPC(sender, Rpc, Plugin.ModVersion, true);
                Compare(sender, version);
            }
            catch (Exception e) { Diagnostics.Error("Version check", e); }
        }

        /// <summary>When the last mismatch warning was shown, and for which version (read by the multiplayer test).</summary>
        internal static float LastWarningAt = -1f;
        internal static string LastWarningVersion;

        /// <summary>Warn once if the peer's version differs from ours (null = a version without the version check).</summary>
        public static void Compare(long peer, string version)
        {
            if (version == Plugin.ModVersion || !Warned.Add(peer)) return;
            string who = Who(peer);
            string theirs = string.IsNullOrEmpty(version) ? "an older version" : version;
            Plugin.Log.LogWarning($"Storage Core version mismatch: {who} has {theirs}, you have {Plugin.ModVersion}. Everyone needs the same version.");
            Util.Message(Tr.F("version.mismatch", who, string.IsNullOrEmpty(version) ? Tr.T("version.older") : version, Plugin.ModVersion), true);
            LastWarningAt = Time.time;
            LastWarningVersion = version;
        }

        /// <summary>Allow a new warning about this peer (the multiplayer test sends a fake version on every run).</summary>
        internal static void Forget(long peer) => Warned.Remove(peer);

        private static string Who(long peer)
        {
            try
            {
                // A player (also the host of a player-hosted game) is named; a dedicated server has no character.
                foreach (var info in ZNet.instance.GetPlayerList())
                    if (info.m_characterID.UserID == peer && !string.IsNullOrEmpty(info.m_name)) return info.m_name;
                var server = ZNet.instance.GetServerPeer();
                if (server != null && server.m_uid == peer && !ZNet.instance.IsServer()) return Tr.T("version.server");
            }
            catch { }
            return Tr.T("version.player");
        }
    }
}
