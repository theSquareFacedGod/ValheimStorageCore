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
        public const string ContainerName = "Rune Vault"; // container name stays English: other mods match chests by name

        /// <summary>Name shown to players, in the chosen language.</summary>
        public static string DisplayName => Tr.T("vault.name");
        public const int Width = 8;
        public const int Tier1Rows = 2;

        private static GameObject _prefab;
        /// <summary>The build-menu icon of the vault (also used in the core window's Vaults tab).</summary>
        public static Sprite Icon => _prefab != null ? _prefab.GetComponent<Piece>()?.m_icon : null;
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
                Diagnostics.ServerStart(prefabs); // runs after the core pieces were registered (patched first)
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
            container.m_name = ContainerName;
            container.m_width = Width;
            container.m_height = Tier1Rows;
            container.m_privacy = Container.PrivacySetting.Public;
            container.m_checkGuardStone = true;
            container.m_autoDestroyEmpty = false;
            container.m_open = null;
            container.m_closed = null;
            container.m_destroyedLootPrefab = CratePrefab(prefabs); // destroyed by damage: contents into crates

            var workbench = CorePiece.Find(prefabs, "piece_workbench");
            piece.m_name = Tr.TokenVault; // language-independent (saved as known piece)
            piece.m_description = Tr.TokenDescVault;
            piece.m_craftingStation = workbench ? workbench.GetComponent<CraftingStation>() : null;
            var wbPiece = workbench ? workbench.GetComponent<Piece>() : null;
            if (wbPiece != null) piece.m_category = wbPiece.m_category; // same tab as the Storage Core
            piece.m_resources = CorePiece.ParseRecipe(prefabs, ConfigSync.VaultBuildCost);
            piece.m_comfort = 0;
            piece.m_enabled = true;
            var icon = Util.Headless ? null : DrawIcon(); // a dedicated server shows no build menu
            if (icon != null) piece.m_icon = icon;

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
                // Chests do not carry anything (Valheim refuses to place pieces on them); vaults must stack.
                wnt.m_supports = true;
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
            var drop = tool != null ? tool.GetComponent<ItemDrop>() : null;
            var table = drop != null ? drop.m_itemData.m_shared.m_buildPieces : null;
            if (table == null)
            {
                Plugin.Log.LogWarning("Rune Vault: the Hammer piece table was not found - the vault is not in the build menu");
                return;
            }
            _table = table;
            bool wanted = ModConfig.ShowVault.Value;
            if (wanted && !table.m_pieces.Contains(_prefab)) table.m_pieces.Add(_prefab);
            if (!wanted) table.m_pieces.Remove(_prefab);
        }

        private static PieceTable _table;
        private static float _checkAt = -1f;
        private static PlayerProfile _checkedProfile;
        private static readonly System.Reflection.MethodInfo UpdateKnownRecipesList =
            HarmonyLib.AccessTools.Method(typeof(Player), "UpdateKnownRecipesList");

        /// <summary>
        /// One log line ~15 s after spawning: is the vault in the hammer and does the player know it (Valheim only
        /// lists pieces whose station and materials the player has discovered)? Makes "I can't find it" reports clear.
        /// Runs once per loaded character (a new profile object each time a character is loaded, not on respawn).
        /// </summary>
        public static void Tick()
        {
            if (_prefab == null) return;
            var p = Player.m_localPlayer;
            if (p == null) { _checkAt = -1f; return; }
            var profile = Game.instance != null ? Game.instance.GetPlayerProfile() : null;
            if (profile == null || ReferenceEquals(profile, _checkedProfile)) return;
            if (_checkAt < 0f) { _checkAt = Time.time + 15f; return; }
            if (Time.time < _checkAt) return;
            _checkedProfile = profile;
            _checkAt = -1f;
            try
            {
                var piece = _prefab.GetComponent<Piece>();
                bool inHammer = _table != null && _table.m_pieces.Contains(_prefab);
                bool known = p.IsRecipeKnown(piece.m_name);
                bool station = piece.m_craftingStation == null || p.HaveRequirements(piece, Player.RequirementMode.IsKnown);
                var missing = new List<string>();
                foreach (var r in piece.m_resources)
                    if (r.m_resItem != null && !p.IsMaterialKnown(r.m_resItem.m_itemData.m_shared.m_name))
                        missing.Add(r.m_resItem.name);
                if (Safety.Debug || (inHammer && !known)) // normal case quiet: only with the transfer log, or when it is not unlocked
                    Plugin.Log.LogInfo($"Rune Vault: in hammer {(inHammer ? "yes" : "no")} (setting BuildMenuVault {ModConfig.ShowVault.Value}), " +
                                       $"known {(known ? "yes" : "no")}, requirements known {(station ? "yes" : "no")}, " +
                                       $"category {piece.m_category}, materials not discovered yet: {(missing.Count > 0 ? string.Join(", ", missing.ToArray()) : "none")}");
                // Valheim only looks for newly unlocked pieces when the inventory changes, so a player who already
                // knows workbench, wood and stone would not see the vault until picking something up. Check now.
                if (inHammer && !known && station && missing.Count == 0)
                {
                    if (UpdateKnownRecipesList == null)
                        Plugin.Log.LogWarning("Rune Vault: Player.UpdateKnownRecipesList not found - the vault appears once your inventory changes");
                    else
                    {
                        UpdateKnownRecipesList.Invoke(p, null);
                        Plugin.Log.LogInfo(p.IsRecipeKnown(piece.m_name)
                            ? "Rune Vault: unlocked for this character"
                            : "Rune Vault: not unlocked yet - it appears once Valheim checks again (e.g. when your inventory changes)");
                    }
                }
            }
            catch (Exception e) { Plugin.Log.LogWarning($"Rune Vault check failed: {e.Message}"); }
        }

        /// <summary>Build-menu icon drawn in code: grey block with cut corners, iron bands and a glowing rune strip.</summary>
        private static Sprite DrawIcon()
        {
            try
            {
                const int S = 128;
                var tex = new Texture2D(S, S, TextureFormat.RGBA32, false) { name = "StorageVaultIcon" };
                var px = new Color32[S * S];
                var rnd = new System.Random(7);
                int m = 14, cut = 18; // margin and corner cut
                var glow = ModConfig.ObeliskGlow.Value;
                for (int y = 0; y < S; y++)
                    for (int x = 0; x < S; x++)
                    {
                        int ix = x - m, iy = y - m, w = S - 2 * m;
                        bool inside = ix >= 0 && iy >= 0 && ix < w && iy < w &&
                                      ix + iy >= cut && (w - 1 - ix) + iy >= cut && ix + (w - 1 - iy) >= cut && (w - 1 - ix) + (w - 1 - iy) >= cut;
                        if (!inside) { px[y * S + x] = new Color32(0, 0, 0, 0); continue; }
                        bool edge = ix < 3 || iy < 3 || ix > w - 4 || iy > w - 4 || ix + iy < cut + 3 || (w - 1 - ix) + iy < cut + 3 ||
                                    ix + (w - 1 - iy) < cut + 3 || (w - 1 - ix) + (w - 1 - iy) < cut + 3;
                        float n = (float)rnd.NextDouble() * 0.08f;
                        Color c = new Color(0.46f + n, 0.46f + n, 0.48f + n);
                        if (iy < 12 || iy > w - 13) c = new Color(0.33f + n, 0.33f + n, 0.35f + n);             // slabs
                        if ((iy > 24 && iy < 31) || (iy > w - 32 && iy < w - 25)) c = new Color(0.22f, 0.22f, 0.24f); // iron bands
                        if (Mathf.Abs(ix - w / 2) < 5 && iy >= 31 && iy <= w - 32) c = Color.Lerp(glow, Color.white, 0.25f); // rune strip
                        if (Mathf.Abs(ix - w / 2) >= 5 && Mathf.Abs(ix - w / 2) < 8 && iy >= 31 && iy <= w - 32) c = new Color(0.2f, 0.2f, 0.22f);
                        if (edge) c = new Color(0.12f, 0.12f, 0.13f);
                        px[y * S + x] = c;
                    }
                tex.SetPixels32(px);
                tex.Apply();
                return Sprite.Create(tex, new Rect(0, 0, S, S), new Vector2(0.5f, 0.5f), 100f);
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"Could not draw the Rune Vault icon: {e.Message}");
                return null;
            }
        }
    }
}
