using System;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace StorageCore
{
    [BepInPlugin(ModGuid, ModName, ModVersion)]
    [BepInDependency("org.bepinex.plugins.valheim_plus", BepInDependency.DependencyFlags.SoftDependency)]
    public class Plugin : BaseUnityPlugin
    {
        public const string ModGuid = "valheim.storagecore";
        public const string ConfigFileName = "StorageCore.cfg";
        public const string ModName = "Storage Core";
        public const string ModVersion = "1.3.0";

        internal static Plugin Instance;
        internal static ManualLogSource Log;
        internal static Harmony Harmony;

        private void Awake()
        {
            Instance = this;
            Log = Logger;
            ModConfig.Bind(OpenConfig());
            KeepList.Init();
            Tr.Init();
            Tr.Changed += StorageUI.OnLanguageChanged;
            Tr.Changed += VaultTiers.ClearTextCache;

            Harmony = new Harmony(ModGuid);
            Patches.ApplyAll(Harmony);
            ModCompat.Init();

            Log.LogInfo($"{ModName} {ModVersion} loaded");
        }

        /// <summary>BepInEx/config/StorageCore.cfg; settings from the old file name are carried over once.</summary>
        private ConfigFile OpenConfig()
        {
            string path = System.IO.Path.Combine(Paths.ConfigPath, ConfigFileName);
            try
            {
                // Before 1.5.1 the file was named after the old plugin id ("<author>.StorageCore.cfg").
                if (!System.IO.File.Exists(path))
                    foreach (var old in System.IO.Directory.GetFiles(Paths.ConfigPath, "*.StorageCore.cfg"))
                    {
                        System.IO.File.Move(old, path);
                        Logger.LogInfo($"Moved settings from {System.IO.Path.GetFileName(old)} to {ConfigFileName}");
                        break;
                    }
            }
            catch (Exception e) { Logger.LogWarning($"Could not carry over the old settings file: {e.Message}"); }
            return new ConfigFile(path, true, Info.Metadata);
        }

        private void Update()
        {
            try
            {
                Ownership.Update();
                Locator.Update();
                StorageUI.Tick();
                VaultPanel.Tick();
                VaultPiece.Tick();
                Hotkeys.Update();
                VanillaCrafting.Update();
                MpTest.Tick();
            }
            catch (Exception e)
            {
                Log.LogError(e);
            }
        }

        private void OnDestroy()
        {
            try { Harmony?.UnpatchSelf(); } catch { }
            StorageUI.DestroyUI();
            VaultPanel.DestroyUI();
        }
    }

    internal static class ModConfig
    {
        // Network
        public static ConfigEntry<float> CoreRadius;
        public static ConfigEntry<bool> OnlyPlayerBuilt;
        public static ConfigEntry<bool> IncludeCartsAndShips;
        public static ConfigEntry<float> UIAutoCloseDistance;
        public static ConfigEntry<float> OwnershipTimeout;

        // Deposit
        public static ConfigEntry<bool> KeepHotbar;
        public static ConfigEntry<bool> KeepEquipped;
        public static ConfigEntry<bool> KeepFood;
        public static ConfigEntry<bool> KeepAmmo;
        public static ConfigEntry<bool> DepositIntoEmptyChests;
        public static ConfigEntry<bool> VaultsFirst;

        // Crafting
        public static ConfigEntry<bool> VanillaStationsUseNetwork;
        public static ConfigEntry<bool> BuildingUsesNetwork;
        public static ConfigEntry<bool> UseInventoryFirst;
        public static ConfigEntry<bool> ShowUncraftable;
        public static ConfigEntry<bool> RepairNeedsStation;

        // Piece
        public static ConfigEntry<string> BuildCost;
        public static ConfigEntry<string> CoreBasePrefab;
        public static ConfigEntry<Color> CoreTint;
        public static ConfigEntry<bool> ShowObelisk;
        public static ConfigEntry<bool> ShowClassic;
        public static ConfigEntry<bool> ShowObelisk4m;
        public static ConfigEntry<Color> ObeliskGlow;
        public static ConfigEntry<bool> ObeliskLight;
        public static ConfigEntry<float> ObeliskStoneBrightness;
        public static ConfigEntry<bool> ObeliskAura;
        public static ConfigEntry<bool> ShowVault;
        public static ConfigEntry<string> VaultBuildCost;
        public static ConfigEntry<string> VaultTiers;

        // Keys
        public static ConfigEntry<KeyCode> ExcludeChestKey;
        public static ConfigEntry<KeyCode> FilterChestKey;
        public static ConfigEntry<KeyCode> VaultUpgradeKey;
        public static ConfigEntry<bool> DebugLogging;
        public static ConfigEntry<bool> AllowMpTestOnServer;

        // UI
        public static ConfigEntry<float> UIScale;
        public static ConfigEntry<string> UITheme;
        public static ConfigEntry<float> ScrollSpeed;

        // Language
        public static ConfigEntry<string> Language;
        public static ConfigEntry<bool> WriteTranslationFile;

        /// <summary>Drops settings that no longer exist from the file (BepInEx keeps unknown entries otherwise).</summary>
        private static void RemoveOldEntries(ConfigFile cfg, params ConfigDefinition[] defs)
        {
            try
            {
                var prop = HarmonyLib.AccessTools.Property(typeof(ConfigFile), "OrphanedEntries");
                if (!(prop?.GetValue(cfg, null) is System.Collections.Generic.Dictionary<ConfigDefinition, string> orphans)) return;
                bool changed = false;
                foreach (var d in defs) changed |= orphans.Remove(d);
                if (changed) cfg.Save();
            }
            catch { }
        }

        public static void Bind(ConfigFile cfg)
        {
            CoreRadius = cfg.Bind("1 - Network", "CoreRadius", 20f,
                new ConfigDescription("Radius in meters around a Storage Core in which chests are connected automatically. Synced from the server if the server has the mod.",
                    new AcceptableValueRange<float>(2f, 100f)));
            OnlyPlayerBuilt = cfg.Bind("1 - Network", "OnlyPlayerBuiltChests", true,
                "Only connect chests that were built by a player (ignores dungeon loot chests, graves, etc.).");
            IncludeCartsAndShips = cfg.Bind("1 - Network", "IncludeCartsAndShips", false,
                "Also connect the storage of carts and ships in range.");
            UIAutoCloseDistance = cfg.Bind("1 - Network", "UIAutoCloseDistance", 8f,
                "The Storage Core window closes when you walk further than this away from the core.");
            OwnershipTimeout = cfg.Bind("1 - Network", "OwnershipRequestTimeout", 1.5f,
                "Multiplayer: seconds to wait for another player's client to hand over a chest before it is treated as locked.");

            KeepHotbar = cfg.Bind("2 - Deposit", "AlwaysKeepHotbar", true, "Never deposit items in your hotbar (top inventory row).");
            KeepEquipped = cfg.Bind("2 - Deposit", "AlwaysKeepEquipped", true, "Never deposit equipped items.");
            KeepFood = cfg.Bind("2 - Deposit", "AlwaysKeepFood", false, "Never deposit consumable food/meads.");
            KeepAmmo = cfg.Bind("2 - Deposit", "AlwaysKeepAmmo", true, "Never deposit arrows, bolts and other ammo.");
            DepositIntoEmptyChests = cfg.Bind("2 - Deposit", "DepositIntoAnyChest", true,
                "Smart stacking always fills chests that already hold the same item first. If this is on, leftovers go into any chest with free space; if off, leftovers stay in your inventory.");
            VaultsFirst = cfg.Bind("2 - Deposit", "VaultsFirst", true,
                "Storing prefers Rune Vaults: after chests filtered for the item, items go to vaults that hold it, then to vaults with room, and only then to normal chests.");

            VanillaStationsUseNetwork = cfg.Bind("3 - Crafting", "VanillaStationsUseNetwork", true,
                "Normal crafting stations can use materials from the chests of a Storage Core when you stand inside its radius.");
            BuildingUsesNetwork = cfg.Bind("3 - Crafting", "BuildingUsesNetwork", true,
                "Building with the hammer/hoe/cultivator can use materials from Storage Core chests when you stand inside its radius.");
            UseInventoryFirst = cfg.Bind("3 - Crafting", "UseInventoryFirst", true,
                "When crafting, take materials from your inventory before taking from chests.");
            ShowUncraftable = cfg.Bind("3 - Crafting", "ShowUncraftableRecipes", true,
                "Show recipes you are missing materials for (greyed out) in the Storage Core crafting tab.");

            RepairNeedsStation = cfg.Bind("3 - Crafting", "RepairNeedsStation", true,
                "Repair all only repairs items that a crafting station in range of the core could repair (same rules as vanilla). Set to false to repair everything. Synced from the server.");

            BuildCost = cfg.Bind("4 - Piece", "BuildCost", "FineWood:10,Bronze:5,SurtlingCore:2",
                "Build cost of the Storage Core, as PrefabName:Amount pairs separated by commas. Needs a workbench. Synced from the server: on a server with the mod, the server's cost applies to everyone.");
            CoreBasePrefab = cfg.Bind("4 - Piece", "CoreBasePrefab", "guard_stone",
                "Vanilla prefab whose model is used for the Classic Storage Core. Restart required.");
            CoreTint = cfg.Bind("4 - Piece", "CoreTint", new Color(0.55f, 0.85f, 1f, 1f),
                "Tint of the Classic Storage Core model. Restart required.");
            ShowObelisk = cfg.Bind("4 - Piece", "BuildMenuObelisk", true,
                "Show the Storage Obelisk (new look, about 2.6 m tall) in the hammer menu. Restart required.");
            ShowObelisk4m = cfg.Bind("4 - Piece", "BuildMenuObelisk4m", true,
                "Show the Storage Core (4 m), a bigger obelisk (about 4 m tall, 1.8 m footprint), in the hammer menu. Restart required.");
            ShowClassic = cfg.Bind("4 - Piece", "BuildMenuClassic", true,
                "Show the Storage Core (Classic), the tinted vanilla model, in the hammer menu. Restart required.");
            ObeliskGlow = cfg.Bind("4 - Piece", "ObeliskGlowColor", new Color(0.435f, 0.847f, 0.918f, 1f),
                "Default glow colour of obelisks that have no colour picked in game (the colour swatches in the core window). Restart required.");
            ObeliskLight = cfg.Bind("4 - Piece", "ObeliskLight", true,
                "The obelisk casts a soft light. Turn off for a bit more performance with many cores. Restart required.");
            ObeliskStoneBrightness = cfg.Bind("4 - Piece", "ObeliskStoneBrightness", 0.75f,
                new ConfigDescription("Brightness of the obelisk's stone compared to Valheim's stone walls (1 = same, lower = darker). Restart required.",
                    new AcceptableValueRange<float>(0.3f, 1.5f)));
            ObeliskAura = cfg.Bind("4 - Piece", "ObeliskAura", true,
                "The obelisk's crystal has the ward stone's glow and sparks, in the crystal colour. Restart required.");

            ShowVault = cfg.Bind("4 - Piece", "BuildMenuVault", true,
                "Show the Rune Vault (stone storage block for the Storage Core) in the hammer menu. Restart required.");
            VaultBuildCost = cfg.Bind("4 - Piece", "VaultBuildCost", "Wood:10,Stone:10",
                "Build cost of the Rune Vault, as PrefabName:Amount pairs separated by commas. Needs a workbench. Synced from the server.");
            VaultTiers = cfg.Bind("4 - Piece", "VaultTiers", StorageCore.VaultTiers.DefaultTable,
                "Rune Vault upgrades, one entry per tier from tier 2 on, separated by ';': Slots=Item:Amount,Item:Amount@StationPrefab. " +
                "Slots are rounded up to full rows of 8 and never go down from tier to tier. Synced from the server.");

            UIScale = cfg.Bind("6 - UI", "UIScale", 1f,
                new ConfigDescription("Size of the Storage Core window (also adjustable with the - / + buttons in the window). Only affects you.",
                    new AcceptableValueRange<float>(0.5f, 2f)));
            UITheme = cfg.Bind("6 - UI", "Theme", "Valheim",
                new ConfigDescription("Colours of the Storage Core window (also changeable with the Theme button in the window). Only affects you.",
                    new AcceptableValueList<string>(UIFactory.ThemeNames)));
            ScrollSpeed = cfg.Bind("6 - UI", "ScrollSpeed", 1f,
                new ConfigDescription("Mouse wheel speed in the Storage Core lists (1 = like Valheim's own lists).",
                    new AcceptableValueRange<float>(0.2f, 5f)));

            Language = cfg.Bind("8 - Language", "Language", "Auto",
                "Language of the Storage Core texts: Auto (the game's language), English, German, Chinese, Russian or Spanish. " +
                "Any other Valheim language name works with your own translation file (see WriteTranslationFile). " +
                "Also changeable with the language button in the core window. Only affects you.");
            WriteTranslationFile = cfg.Bind("8 - Language", "WriteTranslationFile", false,
                "Writes BepInEx/config/StorageCore.translation.<Language>.yaml with every text of the mod in the current language. " +
                "Texts changed there replace the built-in ones; an existing file is never overwritten, new texts are only added. Only affects you.");

            FilterChestKey = cfg.Bind("5 - Keys", "FilterChestKey", KeyCode.L,
                "Look at a chest and press this to make it only accept the item types currently inside it. Press again to cycle through the category tags (Food, Armor, Smelter ...), then off. Shift + this key removes the filter.");
            DebugLogging = cfg.Bind("7 - Debug", "LogEveryTransfer", false,
                "Write every take/store/craft with before/after item counts to the BepInEx log, plus the results of window actions, where building and crafting materials came from, chest claims in multiplayer, slow actions and which other mods hook the same game code. Useful for testing and bug reports; off = almost nothing is logged.");
            AllowMpTestOnServer = cfg.Bind("7 - Debug", "AllowMpTestOnServer", false,
                "Dedicated server only: lets a player run 'storagecore_mptest run' with this server as the second player, to test the mod's multiplayer behaviour alone. Only works in worlds whose name contains 'test'. Leave off on real servers.");

            ExcludeChestKey = cfg.Bind("5 - Keys", "ExcludeChestKey", KeyCode.K,
                "Look at a chest and press this to exclude it from (or re-include it in) nearby Storage Cores.");
            VaultUpgradeKey = cfg.Bind("5 - Keys", "VaultUpgradeKey", KeyCode.U,
                "Look at a Rune Vault and press this to upgrade it to the next tier (materials from your inventory and the connected chests).");

            RemoveOldEntries(cfg, new ConfigDefinition("4 - Piece", "CoreRecipe"), new ConfigDefinition("7 - Debug", "DumpMaterials"));
        }
    }
}
