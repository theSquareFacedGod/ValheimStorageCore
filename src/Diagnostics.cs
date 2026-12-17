using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.RegularExpressions;
using HarmonyLib;

namespace StorageCore
{
    /// <summary>
    /// Log lines that make a player's LogOutput.log useful for finding bugs. One settings summary is always written
    /// when the player spawns (and one line when a dedicated server starts); everything else only with LogEveryTransfer
    /// on, so normal play is neither slowed down nor logged - except errors caught inside hooks (at most once a minute
    /// per place; they cost nothing unless something breaks). Only item names, counts and settings, never player data.
    /// </summary>
    internal static class Diagnostics
    {
        private static readonly Regex Tags = new Regex("<[^>]+>");

        /// <summary>Debug line (LogEveryTransfer on). Rich-text colour tags are removed.</summary>
        public static void Log(string msg)
        {
            if (!Safety.Debug || string.IsNullOrEmpty(msg)) return;
            Plugin.Log.LogInfo(Tags.Replace(msg, "").Replace("\n", " "));
        }

        // ------------------------------------------------------------------ errors
        private static readonly Dictionary<string, float> NextReport = new Dictionary<string, float>();
        private static readonly Dictionary<string, int> Unreported = new Dictionary<string, int>();

        /// <summary>
        /// An error caught inside a hook. Always written as a warning - before, many were logged at debug level, which
        /// BepInEx does not write to LogOutput.log by default, so they were invisible - but at most once a minute per
        /// place, with how often it happened in between (a hook can run every frame).
        /// </summary>
        public static void Error(string where, Exception e)
        {
            try
            {
                if (!Throttle("error " + where, 60f, out int skipped)) return;
                Plugin.Log.LogWarning($"[Error] {where}: {e}" + (skipped > 0 ? $" ({skipped} more time(s) since the last report)" : ""));
            }
            catch { /* logging must never throw */ }
        }

        /// <summary>True when 'key' may be reported now (at most once per 'seconds'); 'skipped' = calls since the last report.</summary>
        private static bool Throttle(string key, float seconds, out int skipped)
        {
            float now = UnityEngine.Time.realtimeSinceStartup;
            Unreported.TryGetValue(key, out skipped);
            if (NextReport.TryGetValue(key, out float next) && now < next)
            {
                Unreported[key] = skipped + 1;
                return false;
            }
            NextReport[key] = now + seconds;
            Unreported[key] = 0;
            return true;
        }

        // ------------------------------------------------------------------ slow actions
        private const double SlowMs = 50.0;

        /// <summary>Start of a timed action; 0 (nothing measured) when LogEveryTransfer is off.</summary>
        public static long PerfStart() => Safety.Debug ? Stopwatch.GetTimestamp() : 0;

        /// <summary>
        /// With LogEveryTransfer on: "[Perf] ... took N ms" when an action took longer than 50 ms (one stuttering frame),
        /// at most every 30 s per action. 'details' is only built when slow.
        /// </summary>
        public static void PerfEnd(long start, string what, Func<string> details = null)
        {
            if (start == 0) return;
            try
            {
                double ms = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;
                if (ms < SlowMs || !Throttle("perf " + what, 30f, out int skipped)) return;
                string more = details != null ? ", " + details() : "";
                Plugin.Log.LogWarning($"[Perf] {what} took {ms:0} ms{more}" + (skipped > 0 ? $" ({skipped} more slow time(s) since the last report)" : ""));
            }
            catch { }
        }

        // ------------------------------------------------------------------ other mods
        private static bool _otherModsLogged;

        /// <summary>
        /// Once per session with LogEveryTransfer on (and in storagecore_dump): which other mods hook the same game
        /// methods as Storage Core (crafting, building, chests, inventory counts, input) - the first thing to know for a
        /// compatibility bug report. Written at the first spawn, when every mod has loaded.
        /// </summary>
        private static void LogOtherMods()
        {
            if (_otherModsLogged || !Safety.Debug) return;
            _otherModsLogged = true;
            Plugin.Log.LogInfo("Other mods on the same game methods: " + OtherModsText());
        }

        public static string OtherModsText()
        {
            if (Plugin.Harmony == null) return "unknown";
            try
            {
                var byOwner = new Dictionary<string, SortedSet<string>>();
                foreach (var m in Plugin.Harmony.GetPatchedMethods())
                {
                    var info = Harmony.GetPatchInfo(m);
                    if (info == null) continue;
                    foreach (var p in info.Prefixes.Concat(info.Postfixes).Concat(info.Transpilers).Concat(info.Finalizers))
                    {
                        if (p.owner == Plugin.ModGuid) continue;
                        if (!byOwner.TryGetValue(p.owner, out var set)) byOwner[p.owner] = set = new SortedSet<string>();
                        set.Add($"{m.DeclaringType?.Name}.{m.Name}");
                    }
                }
                if (byOwner.Count == 0) return "none";
                var parts = byOwner.OrderBy(kv => kv.Key).Select(kv =>
                    $"{kv.Key} ({string.Join(", ", kv.Value.Take(8).ToArray())}{(kv.Value.Count > 8 ? $" +{kv.Value.Count - 8} more" : "")})");
                return string.Join("; ", parts.ToArray());
            }
            catch (Exception e) { Error("Listing other mods", e); return "error"; }
        }

        // ------------------------------------------------------------------ dedicated server
        /// <summary>
        /// One line when a dedicated server loads a world (servers never spawn a player, so they had no summary): version,
        /// whether the pieces were registered, and the settings this server sends to every player.
        /// </summary>
        public static void ServerStart(List<UnityEngine.GameObject> prefabs)
        {
            try
            {
                if (ZNet.instance == null || !ZNet.instance.IsDedicated()) return;
                var names = new[] { CorePiece.PrefabName, CorePiece.TallPrefabName, CorePiece.ClassicPrefabName, VaultPiece.PrefabName };
                var missing = names.Where(n => CorePiece.Find(prefabs, n) == null).ToArray();
                Plugin.Log.LogInfo(
                    $"{Plugin.ModName} {Plugin.ModVersion} on a dedicated server ({(Util.Headless ? "no graphics: pieces built without models" : "with graphics")}): " +
                    $"pieces {(missing.Length == 0 ? "all registered" : "MISSING " + string.Join(", ", missing))}; " +
                    "settings sent to every player: " + SyncedSettings() +
                    $"; MP test with this server: {(ModConfig.AllowMpTestOnServer.Value ? "allowed in worlds named *test*" : "off")}, transfer log {(Safety.Debug ? "on" : "off")}");
                if (Safety.Debug) Plugin.Log.LogInfo("Other mods on the same game methods: " + OtherModsText());
            }
            catch (Exception e) { Error("Server summary", e); }
        }

        /// <summary>The settings a server sends to its players, in a fixed form (compared by the MP test's MP0).</summary>
        public static string SyncedSettings() =>
            $"radius {ConfigSync.CoreRadius.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)} m, core cost {ConfigSync.BuildCost}, " +
            $"vault cost {ConfigSync.VaultBuildCost}, vault tiers {VaultTiers.MaxTier}, stations use chests {YesNo(ConfigSync.VanillaStationsUseNetwork)}, " +
            $"building uses chests {YesNo(ConfigSync.BuildingUsesNetwork)}, only player-built chests {YesNo(ConfigSync.OnlyPlayerBuilt)}, " +
            $"repair needs station {YesNo(ConfigSync.RepairNeedsStation)}";

        // ------------------------------------------------------------------ settings summary
        private static string YesNo(bool b) => b ? "yes" : "no";

        public static void Player_OnSpawned_Postfix(Player __instance)
        {
            try
            {
                if (__instance != Player.m_localPlayer) return;
                Plugin.Log.LogInfo(SettingsSummary());
                LogOtherMods();
            }
            catch (Exception e) { Error("Settings summary", e); }
        }

        /// <summary>The settings that decide how the mod behaves (also part of storagecore_dump).</summary>
        public static string SettingsSummary() =>
                    $"{Plugin.ModName} {Plugin.ModVersion} settings: radius {ConfigSync.CoreRadius:0} m ({(ConfigSync.FromServer ? "server" : "local, server settings may follow")}), " +
                    $"stations use chests {YesNo(ConfigSync.VanillaStationsUseNetwork)}, building uses chests {YesNo(ConfigSync.BuildingUsesNetwork)}, " +
                    $"inventory first {YesNo(ModConfig.UseInventoryFirst.Value)}, only player-built chests {YesNo(ConfigSync.OnlyPlayerBuilt)}, " +
                    $"carts and ships {YesNo(ModConfig.IncludeCartsAndShips.Value)}, keep equipped {YesNo(ModConfig.KeepEquipped.Value)}, " +
                    $"keep hotbar {YesNo(ModConfig.KeepHotbar.Value)}, keep ammo {YesNo(ModConfig.KeepAmmo.Value)}, keep food {YesNo(ModConfig.KeepFood.Value)}, " +
                    $"deposit into any chest {YesNo(ModConfig.DepositIntoEmptyChests.Value)}, repair needs station {YesNo(ConfigSync.RepairNeedsStation)}, " +
                    $"vault tiers {VaultTiers.MaxTier} ({(string.IsNullOrWhiteSpace(ConfigSync.VaultTiers) || ConfigSync.VaultTiers == VaultTiers.DefaultTable ? "default" : "custom")} table), vaults first {YesNo(ModConfig.VaultsFirst.Value)}, " +
                    $"Valheim Plus craft from chest {(ModCompat.OtherCraftFromChest ? "on" : "off")}, transfer log {(Safety.Debug ? "on" : "off")}, " +
                    $"language {Tr.Language} (setting {ModConfig.Language.Value})";
    }
}
