using System;

namespace StorageCore
{
    /// <summary>
    /// Minimal server → client sync for the gameplay-relevant settings. If the server runs the
    /// mod, its values win; otherwise each client uses its own config.
    /// </summary>
    internal static class ConfigSync
    {
        private const string RpcRequest = "StorageCore_ConfigRequest";
        private const string RpcConfig = "StorageCore_Config";

        private static bool _fromServer;
        private static float _radius;
        private static bool _onlyPlayerBuilt;
        private static bool _building;
        private static bool _vanilla;
        private static bool _repairNeedsStation;
        private static string _buildCost;
        private static string _vaultCost;
        private static string _vaultTiers;

        /// <summary>True once the server's settings arrived (the server runs the mod).</summary>
        public static bool FromServer => _fromServer;
        public static float CoreRadius => _fromServer ? _radius : ModConfig.CoreRadius.Value;
        public static bool OnlyPlayerBuilt => _fromServer ? _onlyPlayerBuilt : ModConfig.OnlyPlayerBuilt.Value;
        public static bool BuildingUsesNetwork => _fromServer ? _building : ModConfig.BuildingUsesNetwork.Value;
        public static bool VanillaStationsUseNetwork => _fromServer ? _vanilla : ModConfig.VanillaStationsUseNetwork.Value;
        public static bool RepairNeedsStation => _fromServer ? _repairNeedsStation : ModConfig.RepairNeedsStation.Value;
        /// <summary>Build cost of the Storage Core: the server's value when it has the mod, so nobody can build it cheaper.</summary>
        public static string BuildCost => _fromServer && !string.IsNullOrEmpty(_buildCost) ? _buildCost : ModConfig.BuildCost.Value;
        /// <summary>Rune Vault tier table (slots, upgrade cost, station): the server's value when it has the mod.</summary>
        public static string VaultTiers => _fromServer && _vaultTiers != null ? _vaultTiers : ModConfig.VaultTiers.Value;
        /// <summary>Build cost of the Rune Vault: the server's value when it has the mod (1.2.0+).</summary>
        public static string VaultBuildCost => _fromServer && !string.IsNullOrEmpty(_vaultCost) ? _vaultCost : ModConfig.VaultBuildCost.Value;

        public static void ZNet_Awake_Postfix()
        {
            _fromServer = false;
            _buildCost = null;
            _vaultCost = null;
            _vaultTiers = null;
            try
            {
                if (ZRoutedRpc.instance == null) return;
                ZRoutedRpc.instance.Register(RpcRequest, new Action<long>(OnRequest));
                ZRoutedRpc.instance.Register(RpcConfig, new Action<long, ZPackage>(OnConfig));
            }
            catch (Exception e) { Plugin.Log.LogWarning($"Config sync disabled: {e.Message}"); }
        }

        public static void Player_OnSpawned_Postfix(Player __instance)
        {
            try
            {
                if (__instance != Player.m_localPlayer || ZNet.instance == null || ZNet.instance.IsServer()) return;
                ZRoutedRpc.instance?.InvokeRoutedRPC(RpcRequest);
            }
            catch (Exception e) { Diagnostics.Error("Config request", e); }
        }

        private static void OnRequest(long sender)
        {
            if (ZNet.instance == null || !ZNet.instance.IsServer()) return;
            var pkg = new ZPackage();
            pkg.Write(6); // package version; older clients read the fields they know and ignore the rest
            pkg.Write(ModConfig.CoreRadius.Value);
            pkg.Write(ModConfig.OnlyPlayerBuilt.Value);
            pkg.Write(ModConfig.BuildingUsesNetwork.Value);
            pkg.Write(ModConfig.VanillaStationsUseNetwork.Value);
            pkg.Write(ModConfig.RepairNeedsStation.Value);
            pkg.Write(ModConfig.BuildCost.Value ?? "");
            pkg.Write(Plugin.ModVersion);
            pkg.Write(ModConfig.VaultBuildCost.Value ?? ""); // v5
            pkg.Write(ModConfig.VaultTiers.Value ?? "");     // v6
            ZRoutedRpc.instance.InvokeRoutedRPC(sender, RpcConfig, pkg);
        }

        private static void OnConfig(long sender, ZPackage pkg)
        {
            if (ZNet.instance == null || ZNet.instance.IsServer()) return;
            var server = ZNet.instance.GetServerPeer();
            if (server != null && sender != server.m_uid) return; // only the server may send settings
            try
            {
                int version = pkg.ReadInt();
                if (version < 1) return;
                _radius = pkg.ReadSingle();
                _onlyPlayerBuilt = pkg.ReadBool();
                _building = pkg.ReadBool();
                _vanilla = pkg.ReadBool();
                _repairNeedsStation = version >= 2 ? pkg.ReadBool() : ModConfig.RepairNeedsStation.Value;
                _buildCost = version >= 3 ? pkg.ReadString() : null;
                string modVersion = version >= 4 ? pkg.ReadString() : null; // null: the server runs 1.1.1 or older
                _vaultCost = version >= 5 ? pkg.ReadString() : null;
                _vaultTiers = version >= 6 ? pkg.ReadString() : null;
                _fromServer = true;
                CorePiece.ApplyBuildCost(BuildCost);
                VaultPiece.ApplyBuildCost(VaultBuildCost);
                StorageCore.VaultTiers.ApplyAll();
                CorePiece.ApplyRadius(_radius);
                Plugin.Log.LogInfo($"Using server settings (server has {modVersion ?? "1.1.1 or older"}): radius {_radius} m, build cost {BuildCost}, vault cost {VaultBuildCost}, " +
                                   $"stations use chests {(_vanilla ? "yes" : "no")}, building uses chests {(_building ? "yes" : "no")}, " +
                                   $"only player-built chests {(_onlyPlayerBuilt ? "yes" : "no")}, repair needs station {(_repairNeedsStation ? "yes" : "no")}");
                VersionCheck.Compare(sender, modVersion);
            }
            catch (Exception e) { Plugin.Log.LogWarning($"Bad config package from server: {e.Message}"); }
        }
    }
}
