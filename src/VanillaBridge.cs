using System;
using System.Reflection;
using HarmonyLib;

namespace StorageCore
{
    /// <summary>
    /// Crafting and upgrading from the Storage Core window run through Valheim's own crafting code
    /// (InventoryGui.DoCrafting), so everything works exactly like at a normal station: lucky bonus crafts,
    /// more output from better "one of these" ingredients, skill experience, stats, cheat marks, DLC checks and
    /// whatever other mods change in crafting.
    ///
    /// For the moment of the craft the game is told "the player is using this station" (the station in range of
    /// the core) and which recipe to craft; afterwards everything is put back. Materials come from the chests
    /// through the same patches the normal stations use (see VanillaCrafting).
    /// </summary>
    internal static class VanillaBridge
    {
        private static readonly FieldInfo CurrentStation = AccessTools.Field(typeof(Player), "m_currentStation");
        internal static readonly FieldInfo CraftRecipe = AccessTools.Field(typeof(InventoryGui), "m_craftRecipe");
        internal static readonly FieldInfo CraftUpgradeItem = AccessTools.Field(typeof(InventoryGui), "m_craftUpgradeItem");
        private static readonly FieldInfo CraftVariant = AccessTools.Field(typeof(InventoryGui), "m_craftVariant");
        internal static readonly FieldInfo MultiCrafting = AccessTools.Field(typeof(InventoryGui), "m_multiCrafting");
        internal static readonly FieldInfo MultiCraftAmount = AccessTools.Field(typeof(InventoryGui), "m_multiCraftAmount");
        private static readonly MethodInfo DoCrafting = AccessTools.Method(typeof(InventoryGui), "DoCrafting", new[] { typeof(Player) });

        private static bool _warned;

        /// <summary>True while a Storage Core craft is running inside Valheim's crafting code.</summary>
        public static bool Active { get; private set; }

        /// <summary>False if a game update renamed something; the mod then uses its own crafting code.</summary>
        public static bool Available
        {
            get
            {
                bool ok = CurrentStation != null && CraftRecipe != null && CraftUpgradeItem != null && CraftVariant != null &&
                          MultiCrafting != null && DoCrafting != null && InventoryGui.instance != null;
                if (!ok && !_warned)
                {
                    _warned = true;
                    Plugin.Log.LogWarning("Valheim's crafting code could not be found (game update?). The Storage Core uses its own crafting instead.");
                }
                return ok;
            }
        }

        /// <summary>
        /// Runs one vanilla craft (upgradeItem == null) or upgrade at 'station' with materials from 'net'.
        /// Returns false if the game code threw; whether something was crafted is checked by the caller.
        /// </summary>
        public static bool Craft(Player player, Recipe recipe, CraftingStation station, ItemDrop.ItemData upgradeItem, StorageNetwork net)
        {
            var gui = InventoryGui.instance;
            if (player == null || gui == null || recipe == null) return false;
            object oldStation = CurrentStation.GetValue(player);
            object oldRecipe = CraftRecipe.GetValue(gui);
            object oldUpgrade = CraftUpgradeItem.GetValue(gui);
            object oldVariant = CraftVariant.GetValue(gui);
            object oldMulti = MultiCrafting.GetValue(gui);
            try
            {
                Active = true;
                VanillaCrafting.Override = net;
                VanillaCrafting.Invalidate();
                CurrentStation.SetValue(player, station);
                CraftRecipe.SetValue(gui, recipe);
                CraftUpgradeItem.SetValue(gui, upgradeItem);
                CraftVariant.SetValue(gui, 0);        // default style (the variant picker is part of the station window)
                MultiCrafting.SetValue(gui, false);   // one craft per call, like clicking Craft once
                DoCrafting.Invoke(gui, new object[] { player });
                return true;
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"Crafting {recipe.name} through Valheim failed: {(e is TargetInvocationException t && t.InnerException != null ? t.InnerException : e)}");
                return false;
            }
            finally
            {
                try
                {
                    CurrentStation.SetValue(player, oldStation);
                    CraftRecipe.SetValue(gui, oldRecipe);
                    CraftUpgradeItem.SetValue(gui, oldUpgrade);
                    CraftVariant.SetValue(gui, oldVariant);
                    MultiCrafting.SetValue(gui, oldMulti);
                }
                catch (Exception e) { Plugin.Log.LogError(e); }
                VanillaCrafting.Override = null;
                VanillaCrafting.Invalidate();
                Active = false;
            }
        }

        /// <summary>The crafting panel of the (hidden) station window is not refreshed while the core crafts.</summary>
        public static bool UpdateCraftingPanel_Prefix() => !Active;
    }
}
