using System.Text.RegularExpressions;

namespace StorageCore
{
    /// <summary>
    /// Log lines that make a player's LogOutput.log useful for finding bugs. One settings summary is always written
    /// when the player spawns; everything else only with LogEveryTransfer on, so normal logs stay quiet.
    /// Only item names, counts and settings are logged, never player data.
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

        private static string YesNo(bool b) => b ? "yes" : "no";

        public static void Player_OnSpawned_Postfix(Player __instance)
        {
            try
            {
                if (__instance != Player.m_localPlayer) return;
                Plugin.Log.LogInfo(
                    $"{Plugin.ModName} {Plugin.ModVersion} settings: radius {ConfigSync.CoreRadius:0} m ({(ConfigSync.FromServer ? "server" : "local, server settings may follow")}), " +
                    $"stations use chests {YesNo(ConfigSync.VanillaStationsUseNetwork)}, building uses chests {YesNo(ConfigSync.BuildingUsesNetwork)}, " +
                    $"inventory first {YesNo(ModConfig.UseInventoryFirst.Value)}, only player-built chests {YesNo(ConfigSync.OnlyPlayerBuilt)}, " +
                    $"carts and ships {YesNo(ModConfig.IncludeCartsAndShips.Value)}, keep equipped {YesNo(ModConfig.KeepEquipped.Value)}, " +
                    $"keep hotbar {YesNo(ModConfig.KeepHotbar.Value)}, keep ammo {YesNo(ModConfig.KeepAmmo.Value)}, keep food {YesNo(ModConfig.KeepFood.Value)}, " +
                    $"deposit into any chest {YesNo(ModConfig.DepositIntoEmptyChests.Value)}, repair needs station {YesNo(ConfigSync.RepairNeedsStation)}, " +
                    $"vault tiers {VaultTiers.MaxTier} ({(string.IsNullOrWhiteSpace(ConfigSync.VaultTiers) || ConfigSync.VaultTiers == VaultTiers.DefaultTable ? "default" : "custom")} table), vaults first {YesNo(ModConfig.VaultsFirst.Value)}, " +
                    $"Valheim Plus craft from chest {(ModCompat.OtherCraftFromChest ? "on" : "off")}, transfer log {(Safety.Debug ? "on" : "off")}");
            }
            catch (System.Exception e) { Plugin.Log.LogDebug(e); }
        }
    }
}
