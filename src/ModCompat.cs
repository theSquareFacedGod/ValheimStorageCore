using System;
using System.Linq;
using System.Reflection;
using UnityEngine;

namespace StorageCore
{
    /// <summary>
    /// Other mods that also craft from nearby chests. When one of them is active, both mods would add the same
    /// chests to the counts at normal crafting stations and in the build menu (everything shows twice, and you
    /// could craft or build with half the materials). In that case Storage Core leaves normal stations and building
    /// to the other mod. The Storage Core window keeps working, because it uses exactly its own chests.
    /// </summary>
    internal static class ModCompat
    {
        private const string VPlusGuid = "org.bepinex.plugins.valheim_plus";

        private static bool? _vplusInstalled;
        private static Assembly _vplusAssembly;
        private static bool _vplusOnAtStart;

        /// <summary>
        /// Called in Plugin.Awake, after Valheim Plus has loaded (soft dependency). Valheim Plus decides at its start
        /// whether it changes the crafting code, so the setting at that moment counts for the whole session.
        /// </summary>
        public static void Init()
        {
            try { _vplusOnAtStart = VPlusInstalled() && SettingOn(); }
            catch (Exception e) { Plugin.Log.LogDebug($"Mod check failed: {e.Message}"); }
        }

        private static bool _state;
        private static bool _reported;
        private static float _next = -10f;

        /// <summary>True while another mod's "craft from chests" is active (checked every 2 seconds).</summary>
        public static bool OtherCraftFromChest
        {
            get
            {
                if (Time.time < _next) return _state;
                _next = Time.time + 2f;
                bool now = false;
                try { now = ValheimPlusCraftFromChest(); }
                catch (Exception e) { Plugin.Log.LogDebug($"Mod check failed: {e.Message}"); }
                if (now != _state || (now && !_reported))
                {
                    if (now)
                        Plugin.Log.LogWarning("Valheim Plus 'Craft From Chest' is on: Storage Core no longer adds chest items at normal " +
                                              "crafting stations and in the build menu, so nothing is counted twice. " +
                                              "The Storage Core window works as usual.");
                    else if (_reported)
                        Plugin.Log.LogInfo("Valheim Plus 'Craft From Chest' is off again: Storage Core uses the chests at normal stations and for building.");
                    _reported = now || _reported;
                }
                _state = now;
                return now;
            }
        }

        private static bool VPlusInstalled()
        {
            if (_vplusInstalled == null)
            {
                _vplusInstalled = BepInEx.Bootstrap.Chainloader.PluginInfos.TryGetValue(VPlusGuid, out var info);
                if (_vplusInstalled.Value)
                {
                    _vplusAssembly = info.Instance != null ? info.Instance.GetType().Assembly : null;
                    if (_vplusAssembly == null)
                        _vplusAssembly = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "ValheimPlus");
                }
            }
            return _vplusInstalled.Value;
        }

        // Valheim Plus always registers its crafting patches, but they only change the game code when the setting
        // was on at its start; its requirement display follows the current setting (which a server can change).
        private static bool ValheimPlusCraftFromChest() => VPlusInstalled() && (_vplusOnAtStart || SettingOn());

        private static bool SettingOn()
        {
            var type = _vplusAssembly?.GetType("ValheimPlus.Configurations.Configuration");
            var current = type?.GetProperty("Current", BindingFlags.Public | BindingFlags.Static)?.GetValue(null);
            var section = current?.GetType().GetProperty("CraftFromChest")?.GetValue(current);
            var enabled = section?.GetType().GetProperty("IsEnabled")?.GetValue(section);
            return enabled is bool b && b;
        }
    }
}
