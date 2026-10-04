using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Object = UnityEngine.Object;

namespace StorageCore
{
    /// <summary>Creates the Storage Core build piece from a vanilla model and adds it to the hammer.</summary>
    internal static class CorePiece
    {
        public const string PrefabName = "piece_storagecore";           // the obelisk (new default look)
        public const string ClassicPrefabName = "piece_storagecore_classic"; // tinted vanilla model
        public const string TallPrefabName = "piece_storagecore_4m";        // 4 m obelisk (new prefab, never replaces the others)
        private const float TallScale = 1.5f;
        public const string DisplayName = "Storage Core";

        private static readonly List<GameObject> _prefabs = new List<GameObject>();
        private static bool _created;
        private static GameObject _holder;

        private static readonly Type[] StripTypes =
        {
            typeof(PrivateArea), typeof(Container), typeof(CraftingStation), typeof(StationExtension),
            typeof(Fireplace), typeof(Smelter), typeof(Door), typeof(Bed), typeof(Beehive), typeof(Fermenter),
            typeof(CookingStation), typeof(ItemStand), typeof(Sign), typeof(TeleportWorld)
        };

        public static void ZNetScene_Awake_Prefix(ZNetScene __instance)
        {
            try
            {
                var prefabs = __instance.m_prefabs;
                if (!_created)
                {
                    _created = true;
                    // Both prefabs are always registered so existing cores of either kind keep loading;
                    // the config only decides which ones appear in the hammer menu.
                    // Each look is its own prefab: already placed cores keep their prefab name and look.
                    var obelisk = Create(prefabs, PrefabName, true);
                    var tall = Create(prefabs, TallPrefabName, true, TallScale);
                    var classic = Create(prefabs, ClassicPrefabName, false);
                    if (obelisk) _prefabs.Add(obelisk);
                    if (tall) _prefabs.Add(tall);
                    if (classic) _prefabs.Add(classic);
                }
                foreach (var p in _prefabs)
                    if (p != null && !prefabs.Contains(p)) prefabs.Add(p);
                // A new world/server starts with the local cost and radius; the server's values arrive after joining.
                ApplyBuildCost(ConfigSync.BuildCost, prefabs);
                ApplyRadius(ConfigSync.CoreRadius);
                AddToTool(prefabs, "Hammer");
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"Failed to register Storage Core piece: {e}");
            }
        }

        internal static GameObject Find(List<GameObject> prefabs, string name)
        {
            for (int i = 0; i < prefabs.Count; i++)
                if (prefabs[i] != null && prefabs[i].name == name) return prefabs[i];
            return null;
        }

        private static GameObject Create(List<GameObject> prefabs, string prefabName, bool obelisk, float scale = 1f)
        {
            var baseGo = (obelisk ? Find(prefabs, "guard_stone") : Find(prefabs, ModConfig.CoreBasePrefab.Value))
                         ?? Find(prefabs, "guard_stone") ?? Find(prefabs, "piece_chest_wood");
            if (baseGo == null)
            {
                Plugin.Log.LogError("No base prefab found for the Storage Core");
                return null;
            }

            if (_holder == null)
            {
                _holder = new GameObject("StorageCore_PrefabHolder");
                _holder.SetActive(false);
                Object.DontDestroyOnLoad(_holder);
            }

            var go = Object.Instantiate(baseGo, _holder.transform, false);
            go.name = prefabName;

            foreach (var t in StripTypes)
                foreach (var comp in go.GetComponentsInChildren(t, true))
                    Object.DestroyImmediate(comp);

            var piece = go.GetComponent<Piece>();
            if (piece == null)
            {
                Plugin.Log.LogError($"Base prefab {baseGo.name} has no Piece component");
                return null;
            }

            var workbench = Find(prefabs, "piece_workbench");
            piece.m_name = !obelisk ? DisplayName + " (Classic)" : scale > 1f ? DisplayName + " (4 m)" : DisplayName;
            piece.m_description = Description(prefabName, ConfigSync.CoreRadius);
            piece.m_enabled = true;
            piece.m_craftingStation = workbench ? workbench.GetComponent<CraftingStation>() : null;
            var wbPiece = workbench ? workbench.GetComponent<Piece>() : null;
            if (wbPiece != null) piece.m_category = wbPiece.m_category;
            piece.m_resources = ParseRecipe(prefabs, ConfigSync.BuildCost);
            piece.m_comfort = 0;

            var nview = go.GetComponent<ZNetView>();
            if (nview != null) nview.m_persistent = true;

            go.AddComponent<CoreBlock>();
            if (obelisk)
            {
                MakeObelisk(go, prefabs, scale);
                var icon = Util.Headless ? null : LoadIcon(); // a dedicated server shows no build menu
                if (icon != null) piece.m_icon = icon;
            }
            else if (!Util.Headless)
            {
                Tint(go, ModConfig.CoreTint.Value);
            }

            Plugin.Log.LogInfo($"Created Storage Core piece '{prefabName}' from '{baseGo.name}'");
            return go;
        }

        private static string Description(string prefabName, float radius)
        {
            string s = "Connects every chest you can access within " + radius.ToString("0") + " m. Search, take, deposit and craft from one place.";
            if (prefabName == ClassicPrefabName) return s + " Classic vanilla look.";
            return s + (prefabName == TallPrefabName ? " A towering 4 m rune-carved storage obelisk." : " A rune-carved storage obelisk.");
        }

        /// <summary>
        /// Build menu text with the radius that really applies. The pieces are created before the server's settings
        /// arrive, so on a server with another radius the text is updated then.
        /// </summary>
        public static void ApplyRadius(float radius)
        {
            foreach (var p in _prefabs)
            {
                var piece = p != null ? p.GetComponent<Piece>() : null;
                if (piece != null) piece.m_description = Description(p.name, radius);
            }
        }

        /// <summary>Set the build cost of both Storage Core pieces (used when the server's cost arrives).</summary>
        public static void ApplyBuildCost(string cost, List<GameObject> prefabs = null)
        {
            try
            {
                if (prefabs == null) prefabs = ZNetScene.instance != null ? ZNetScene.instance.m_prefabs : null;
                if (prefabs == null) return;
                var req = ParseRecipe(prefabs, cost);
                foreach (var p in _prefabs)
                {
                    var piece = p != null ? p.GetComponent<Piece>() : null;
                    if (piece != null) piece.m_resources = req;
                }
            }
            catch (Exception e) { Plugin.Log.LogWarning($"Could not set the Storage Core build cost: {e.Message}"); }
        }

        /// <param name="fallback">Build pieces need a cost: an empty/unreadable recipe becomes 10 Wood. Upgrade costs pass false.</param>
        internal static Piece.Requirement[] ParseRecipe(List<GameObject> prefabs, string recipe, bool fallback = true)
        {
            var list = new List<Piece.Requirement>();
            foreach (var part in (recipe ?? "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var kv = part.Split(':');
                if (kv.Length != 2 || !int.TryParse(kv[1].Trim(), out int amount)) continue;
                var itemGo = Find(prefabs, kv[0].Trim());
                var drop = itemGo ? itemGo.GetComponent<ItemDrop>() : null;
                if (drop == null)
                {
                    Plugin.Log.LogWarning($"Unknown item '{kv[0].Trim()}' in the cost '{recipe}' (check the prefab name in StorageCore.cfg)");
                    continue;
                }
                list.Add(new Piece.Requirement { m_resItem = drop, m_amount = amount, m_amountPerLevel = 0, m_recover = true });
            }
            if (list.Count == 0 && fallback)
            {
                var wood = Find(prefabs, "Wood");
                if (wood) list.Add(new Piece.Requirement { m_resItem = wood.GetComponent<ItemDrop>(), m_amount = 10, m_recover = true });
            }
            return list.ToArray();
        }

        /// <summary>Hide the vanilla model and its colliders, then build the obelisk in its place.</summary>
        /// <summary>Remove the vanilla model completely (keep only the range marker), then build the obelisk.</summary>
        private static void MakeObelisk(GameObject go, List<GameObject> prefabs, float scale)
        {
            // Keep the range circle, moved directly under the root.
            var marker = go.GetComponentInChildren<CircleProjector>(true);
            if (marker != null) marker.transform.SetParent(go.transform, true);

            // WearNTear toggles these visuals; with all of them null it leaves the model alone.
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
            }
            foreach (var lod in go.GetComponentsInChildren<LODGroup>(true)) Object.DestroyImmediate(lod);

            var children = new List<Transform>();
            foreach (Transform child in go.transform) children.Add(child);
            foreach (var child in children)
                if (marker == null || child != marker.transform) Object.DestroyImmediate(child.gameObject);

            foreach (var c in go.GetComponents<Collider>()) Object.DestroyImmediate(c);
            foreach (var r in go.GetComponents<Renderer>()) r.enabled = false;

            ObeliskBuilder.Build(go, prefabs, ModConfig.ObeliskGlow.Value, ModConfig.ObeliskLight.Value, scale);
            go.AddComponent<ObeliskColor>();
        }

        private static Sprite LoadIcon()
        {
            try
            {
                using (var s = typeof(CorePiece).Assembly.GetManifestResourceStream("StorageCore.piece_icon.png"))
                {
                    if (s == null) return null;
                    var bytes = new byte[s.Length];
                    int read = 0;
                    while (read < bytes.Length) read += s.Read(bytes, read, bytes.Length - read);
                    var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                    if (!tex.LoadImage(bytes)) return null;
                    tex.name = "StorageObeliskIcon";
                    return Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), 100f);
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"Could not load obelisk icon: {e.Message}");
                return null;
            }
        }

        private static void AddToTool(List<GameObject> prefabs, string toolName)
        {
            var tool = Find(prefabs, toolName);
            var drop = tool ? tool.GetComponent<ItemDrop>() : null;
            var table = drop != null ? drop.m_itemData.m_shared.m_buildPieces : null;
            if (table == null)
            {
                Plugin.Log.LogWarning($"Could not find the {toolName} piece table");
                return;
            }
            foreach (var p in _prefabs)
            {
                if (p == null) continue;
                bool wanted = p.name == PrefabName ? ModConfig.ShowObelisk.Value
                            : p.name == TallPrefabName ? ModConfig.ShowObelisk4m.Value
                            : ModConfig.ShowClassic.Value;
                if (wanted && !table.m_pieces.Contains(p)) table.m_pieces.Add(p);
                if (!wanted) table.m_pieces.Remove(p);
            }
        }

        private static void Tint(GameObject go, Color tint)
        {
            if (tint == Color.white) return;
            foreach (var r in go.GetComponentsInChildren<Renderer>(true))
            {
                if (r is ParticleSystemRenderer) continue;
                var mats = r.sharedMaterials;
                for (int i = 0; i < mats.Length; i++)
                {
                    if (mats[i] == null) continue;
                    var m = new Material(mats[i]);
                    if (m.HasProperty("_Color")) m.color = m.color * tint;
                    if (m.HasProperty("_EmissionColor"))
                    {
                        var e = m.GetColor("_EmissionColor");
                        if (e.maxColorComponent > 0.01f) m.SetColor("_EmissionColor", tint * Mathf.Max(1f, e.maxColorComponent));
                    }
                    mats[i] = m;
                }
                r.sharedMaterials = mats;
            }
            foreach (var l in go.GetComponentsInChildren<Light>(true)) l.color = tint;
        }
    }
}
