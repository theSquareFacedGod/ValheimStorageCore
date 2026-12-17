using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;

namespace StorageCore
{
    /// <summary>
    /// Applies every Harmony patch individually so a single renamed game method
    /// only disables one feature instead of the whole mod.
    /// </summary>
    internal static class Patches
    {
        private static int _ok;
        private static int _failed;

        public static void ApplyAll(Harmony h)
        {
            // Piece + prefab registration
            Patch(h, typeof(ZNetScene), "Awake", prefix: Hm(typeof(CorePiece), nameof(CorePiece.ZNetScene_Awake_Prefix)));
            Patch(h, typeof(ZNetScene), "Awake", prefix: Hm(typeof(VaultPiece), nameof(VaultPiece.ZNetScene_Awake_Prefix)));

            // Language: piece names in Valheim's localization after every language load; old known-piece names carried over
            Patch(h, typeof(Localization), "SetupLanguage", postfix: Hm(typeof(Tr), nameof(Tr.Localization_SetupLanguage_Postfix)), optional: true);
            Patch(h, typeof(Player), "Load", postfix: Hm(typeof(Tr), nameof(Tr.Player_Load_Postfix)), optional: true);

            // Rune Vaults: network-only (E opens the vault panel), removable only when empty
            Patch(h, typeof(Container), "Interact", prefix: Hm(typeof(Vault), nameof(Vault.Container_Interact_Prefix)));
            Patch(h, typeof(Container), "CanBeRemoved", postfix: Hm(typeof(Vault), nameof(Vault.Container_CanBeRemoved_Postfix)));
            // Rune Vault tiers: grid grows before every load; upgrade materials are refunded with the build cost
            Patch(h, typeof(Container), "Load", prefix: Hm(typeof(VaultTiers), nameof(VaultTiers.Container_Load_Prefix)));
            Patch(h, typeof(Piece), "DropResources", postfix: Hm(typeof(VaultTiers), nameof(VaultTiers.Piece_DropResources_Postfix)));

            // Tracking of containers / stations
            Patch(h, typeof(Container), "Awake", postfix: Hm(typeof(Registry), nameof(Registry.Container_Awake_Postfix)));
            Patch(h, typeof(Container), "GetHoverText", postfix: Hm(typeof(Registry), nameof(Registry.Container_GetHoverText_Postfix)));

            // Ownership: refuse vanilla open requests for chests that are being used through our core
            Patch(h, typeof(Container), "RPC_RequestOpen", prefix: Hm(typeof(Ownership), nameof(Ownership.Container_RPC_RequestOpen_Prefix)));
            Patch(h, typeof(Container), "RPC_RequestStack", prefix: Hm(typeof(Ownership), nameof(Ownership.Container_RPC_RequestStack_Prefix)), optional: true);
            Patch(h, typeof(Container), "RPC_RequestTakeAll", prefix: Hm(typeof(Ownership), nameof(Ownership.Container_RPC_RequestTakeAll_Prefix)), optional: true);

            // Input blocking while the core window is open
            InputBlock.Apply(h);

            // Vanilla crafting / building with network materials
            VanillaCrafting.Apply(h);

            // Server config sync
            Patch(h, typeof(ZNet), "Awake", postfix: Hm(typeof(ConfigSync), nameof(ConfigSync.ZNet_Awake_Postfix)));
            Patch(h, typeof(Player), "OnSpawned", postfix: Hm(typeof(ConfigSync), nameof(ConfigSync.Player_OnSpawned_Postfix)));

            // Version mismatch warning
            Patch(h, typeof(ZNet), "Awake", postfix: Hm(typeof(VersionCheck), nameof(VersionCheck.ZNet_Awake_Postfix)));
            Patch(h, typeof(Player), "OnSpawned", postfix: Hm(typeof(VersionCheck), nameof(VersionCheck.Player_OnSpawned_Postfix)));

            // Console commands storagecore_selftest (cheat command, only with devcommands) and storagecore_mptest
            Patch(h, typeof(Terminal), "InitTerminal", postfix: Hm(typeof(SelfTest), nameof(SelfTest.Terminal_InitTerminal_Postfix)), optional: true);
            Patch(h, typeof(ZNet), "Awake", postfix: Hm(typeof(MpTest), nameof(MpTest.ZNet_Awake_Postfix)), optional: true);

            // Settings summary in the log
            Patch(h, typeof(Player), "OnSpawned", postfix: Hm(typeof(Diagnostics), nameof(Diagnostics.Player_OnSpawned_Postfix)));

            Plugin.Log.LogInfo($"Harmony: {_ok} patches applied, {_failed} failed");
        }

        public static HarmonyMethod Hm(Type t, string name)
        {
            var m = AccessTools.Method(t, name);
            if (m == null) throw new Exception($"Patch method {t.Name}.{name} not found");
            return new HarmonyMethod(m);
        }

        /// <summary>Patch one method (first overload unless a filter is given).</summary>
        public static bool Patch(Harmony h, Type type, string method,
            HarmonyMethod prefix = null, HarmonyMethod postfix = null, HarmonyMethod finalizer = null,
            Func<MethodInfo, bool> filter = null, bool allOverloads = false, bool optional = false)
        {
            List<MethodInfo> targets;
            try
            {
                targets = AccessTools.GetDeclaredMethods(type)
                    .Where(m => m.Name == method && !m.IsAbstract && !m.IsGenericMethodDefinition)
                    .Where(m => filter == null || filter(m))
                    .ToList();
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"Could not inspect {type.Name}.{method}: {e.Message}");
                _failed++;
                return false;
            }

            if (targets.Count == 0)
            {
                if (!optional)
                {
                    Plugin.Log.LogWarning($"Patch target {type.Name}.{method} not found - related feature disabled");
                    _failed++;
                }
                return false;
            }
            if (!allOverloads) targets = targets.Take(1).ToList();

            bool any = false;
            foreach (var t in targets)
            {
                try
                {
                    h.Patch(t, prefix, postfix, null, finalizer, null);
                    _ok++;
                    any = true;
                }
                catch (Exception e)
                {
                    _failed++;
                    Plugin.Log.LogWarning($"Failed to patch {type.Name}.{t.Name}: {e.Message}");
                }
            }
            return any;
        }
    }
}
