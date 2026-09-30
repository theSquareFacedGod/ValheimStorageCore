using System;
using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

namespace StorageCore
{
    /// <summary>
    /// Creates the Rune Vault build piece: a normal Valheim chest (clone of the wood chest) with a 8 x 2 grid and the
    /// chest model replaced by a rune-carved stone block. Because it stays a real Container, everything the Storage
    /// Core does with chests (take, deposit, filters, Tidy, crafting) works with it unchanged.
    /// </summary>
    internal static class VaultPiece
    {
        public const string PrefabName = "piece_storagevault"; // fixed once released: saves depend on it
        public const string DisplayName = "Rune Vault";
        public const int Width = 8;
        public const int Tier1Rows = 2;

        private static GameObject _prefab;
        private static bool _created;
        private static GameObject _holder;

        public static void ZNetScene_Awake_Prefix(ZNetScene __instance)
        {
            try
            {
                var prefabs = __instance.m_prefabs;
                if (!_created)
                {
                    _created = true;
                    _prefab = Create(prefabs);
                }
                if (_prefab != null && !prefabs.Contains(_prefab)) prefabs.Add(_prefab);
                ApplyBuildCost(ConfigSync.VaultBuildCost, prefabs);
                AddToHammer(prefabs);
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"Failed to register the Rune Vault piece: {e}");
            }
        }

        private static GameObject Create(List<GameObject> prefabs)
        {
            var baseGo = CorePiece.Find(prefabs, "piece_chest_wood");
            if (baseGo == null)
            {
                Plugin.Log.LogError("Rune Vault: base prefab piece_chest_wood not found");
                return null;
            }
            if (_holder == null)
            {
                _holder = new GameObject("StorageCore_VaultHolder");
                _holder.SetActive(false);
                Object.DontDestroyOnLoad(_holder);
            }

            var go = Object.Instantiate(baseGo, _holder.transform, false);
            go.name = PrefabName;

            var container = go.GetComponent<Container>();
            var piece = go.GetComponent<Piece>();
            if (container == null || piece == null)
            {
                Plugin.Log.LogError("Rune Vault: the wood chest has no Container/Piece component");
                return null;
            }

            // Own name: other mods that resize chests by name (e.g. Valheim Plus) leave the vault alone.
            container.m_name = DisplayName;
            container.m_width = Width;
            container.m_height = Tier1Rows;
            container.m_privacy = Container.PrivacySetting.Public;
            container.m_checkGuardStone = true;
            container.m_autoDestroyEmpty = false;
            container.m_open = null;
            container.m_closed = null;
            container.m_destroyedLootPrefab = CratePrefab(prefabs); // destroyed by damage: contents into crates

            var workbench = CorePiece.Find(prefabs, "piece_workbench");
            piece.m_name = DisplayName;
            piece.m_description = "Stone storage block for the Storage Core: 16 slots, filled and emptied through the core. " +
                                  "Can only be removed when empty.";
            piece.m_craftingStation = workbench ? workbench.GetComponent<CraftingStation>() : null;
            var wbPiece = workbench ? workbench.GetComponent<Piece>() : null;
            if (wbPiece != null) piece.m_category = wbPiece.m_category; // same tab as the Storage Core
            piece.m_resources = CorePiece.ParseRecipe(prefabs, ConfigSync.VaultBuildCost);
            piece.m_comfort = 0;

            var nview = go.GetComponent<ZNetView>();
            if (nview != null) nview.m_persistent = true;

            // Remove the chest model, its colliders and snap points; the vault builds its own.
            var wnt = go.GetComponent<WearNTear>();
            if (wnt != null)
            {
                wnt.m_new = null;
                wnt.m_worn = null;
                wnt.m_broken = null;
                wnt.m_fragmentRoots = null;
                wnt.m_snow = null;
                wnt.m_snowWorn = null;
                wnt.m_snowBroken = null;
                wnt.m_nonSolidRenderers?.Clear();
                // Keeps the chest's wood support rules on purpose: a "stone" piece would break on wooden floors.
                wnt.m_health = Mathf.Max(wnt.m_health, 1000f);
            }
            foreach (var lod in go.GetComponentsInChildren<LODGroup>(true)) Object.DestroyImmediate(lod);
            var children = new List<Transform>();
            foreach (Transform child in go.transform) children.Add(child);
            foreach (var child in children) Object.DestroyImmediate(child.gameObject);
            foreach (var c in go.GetComponents<Collider>()) Object.DestroyImmediate(c);
            foreach (var r in go.GetComponents<Renderer>()) r.enabled = false;

            ObeliskBuilder.BuildVault(go, prefabs, ModConfig.ObeliskGlow.Value);
            go.AddComponent<Vault>();

            Plugin.Log.LogInfo($"Created Rune Vault piece '{PrefabName}' from '{baseGo.name}' ({Width}x{Tier1Rows}), " +
                               $"loot crate: {(container.m_destroyedLootPrefab != null ? container.m_destroyedLootPrefab.name : "none, items drop on the ground")}");
            return go;
        }

        /// <summary>
        /// The floating crate Valheim uses for the cargo of a destroyed ship. Found by name, else taken from a ship
        /// prefab; null means items are dropped on the ground instead.
        /// </summary>
        internal static GameObject CratePrefab(List<GameObject> prefabs)
        {
            var crate = CorePiece.Find(prefabs, "CargoCrate");
            if (crate != null && crate.GetComponent<Container>() != null) return crate;
            foreach (var ship in new[] { "Karve", "VikingShip", "Longship" })
            {
                var s = CorePiece.Find(prefabs, ship);
                var c = s != null ? s.GetComponentInChildren<Container>(true) : null;
                if (c != null && c.m_destroyedLootPrefab != null) return c.m_destroyedLootPrefab;
            }
            return null;
        }

        public static void ApplyBuildCost(string cost, List<GameObject> prefabs = null)
        {
            try
            {
                if (_prefab == null) return;
                if (prefabs == null) prefabs = ZNetScene.instance != null ? ZNetScene.instance.m_prefabs : null;
                if (prefabs == null) return;
                var piece = _prefab.GetComponent<Piece>();
                if (piece != null) piece.m_resources = CorePiece.ParseRecipe(prefabs, cost);
            }
            catch (Exception e) { Plugin.Log.LogWarning($"Could not set the Rune Vault build cost: {e.Message}"); }
        }

        private static void AddToHammer(List<GameObject> prefabs)
        {
            if (_prefab == null) return;
            var tool = CorePiece.Find(prefabs, "Hammer");
            var table = tool != null ? tool.GetComponent<ItemDrop>()?.m_itemData.m_shared.m_buildPieces : null;
            if (table == null) return;
            bool wanted = ModConfig.ShowVault.Value;
            if (wanted && !table.m_pieces.Contains(_prefab)) table.m_pieces.Add(_prefab);
            if (!wanted) table.m_pieces.Remove(_prefab);
        }
    }
}
