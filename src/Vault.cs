using System;
using System.Collections.Generic;
using UnityEngine;

namespace StorageCore
{
    /// <summary>Marks a Rune Vault. The vault itself is a normal Container on the same object.</summary>
    internal class Vault : MonoBehaviour
    {
        public const string TierKey = "StorageCore_VaultTier"; // missing = tier 1
        private static readonly int TierHash = TierKey.GetStableHashCode(); // read on every load, hover and refresh

        public Container Container { get; private set; }
        private Transform _tierParts;
        private int _shownTier = -1;
        private float _next;
        private float _checkAt = -1f; // when to write the state line / run the grid check (-1 = nothing due)

        private struct GlowSlot
        {
            public Renderer Renderer;
            public int Index;
            public ObeliskBuilder.GlowSpec Spec;
        }

        private static readonly int EmissionId = Shader.PropertyToID("_EmissionColor");
        private static readonly int ColorId = Shader.PropertyToID("_Color");
        private readonly List<GlowSlot> _glow = new List<GlowSlot>();
        private MaterialPropertyBlock _block;
        private int _glowKey = int.MinValue;

        private void Awake()
        {
            Container = GetComponent<Container>();
            _tierParts = transform.Find("VaultModel/TierParts");
            _checkAt = Time.time + 2f; // after Valheim loaded the items
            foreach (var r in GetComponentsInChildren<MeshRenderer>(true))
            {
                var mats = r.sharedMaterials;
                for (int i = 0; i < mats.Length; i++)
                    if (mats[i] != null && ObeliskBuilder.VaultGlowMaterials.Contains(mats[i]) && ObeliskBuilder.GlowSpecs.TryGetValue(mats[i], out var spec))
                        _glow.Add(new GlowSlot { Renderer = r, Index = i, Spec = spec });
            }
        }

        /// <summary>
        /// The runes glow in the colour of the nearest Storage Core (its colour dots) and brighter the fuller the vault
        /// is - a wall of vaults shows at a glance where there is room. Recoloured with MaterialPropertyBlocks, only
        /// when the colour or the fill step (10 %) changed.
        /// </summary>
        private void UpdateGlow()
        {
            if (_glow.Count == 0) return;
            // Nearest core in range, without a new list per vault and second (Registry.CoresCovering makes one).
            CoreBlock nearest = null;
            float r = ConfigSync.CoreRadius;
            float best = r * r;
            var pos = transform.position;
            foreach (var core in Registry.Cores)
            {
                if (!core) continue;
                float d = (core.transform.position - pos).sqrMagnitude;
                if (d <= best) { best = d; nearest = core; }
            }
            var color = nearest != null ? ObeliskColor.Current(nearest) : ModConfig.ObeliskGlow.Value;
            int total = TotalSlots(Container);
            int step = total > 0 ? Mathf.RoundToInt(10f * UsedSlots(Container) / total) : 0;
            int key = ObeliskColor.Pack(color) * 16 + step;
            if (key == _glowKey) return;
            _glowKey = key;
            float bright = 0.3f + 0.07f * step; // empty 30 %, full 100 %
            if (_block == null) _block = new MaterialPropertyBlock();
            foreach (var s in _glow)
            {
                if (s.Renderer == null) continue;
                var c = Color.Lerp(color, Color.white, s.Spec.WhiteMix);
                float k = s.Spec.Intensity * bright;
                _block.Clear();
                if (s.Spec.Standard)
                {
                    _block.SetColor(EmissionId, new Color(c.r * k, c.g * k, c.b * k, 1f));
                    _block.SetColor(ColorId, new Color(c.r * 0.12f, c.g * 0.12f, c.b * 0.12f, 1f));
                }
                else _block.SetColor(ColorId, new Color(c.r * k, c.g * k, c.b * k, 1f));
                s.Renderer.SetPropertyBlock(_block, s.Index);
            }
        }

        /// <summary>
        /// Shows the metal work of the vault's tier (timber, bronze, iron ...) and keeps the grid size in step.
        /// Checked about once a second; costs nothing when unchanged. Shortly after loading and after every tier
        /// change the vault's state is checked once (see <see cref="VaultTiers.CheckState"/>).
        /// </summary>
        private void Update()
        {
            if (Time.time < _next || Container == null) return;
            _next = Time.time + 1f + UnityEngine.Random.value * 0.2f;
            if (Util.GetZDO(Container) == null) return;
            int tier = Tier(Container);
            if (tier != _shownTier)
            {
                if (_shownTier >= 0) _checkAt = Time.time; // tier changed: check again on the next tick
                _shownTier = tier;
                VaultTiers.Apply(Container);
                ShowTier(tier);
            }
            if (_checkAt >= 0f && Time.time >= _checkAt)
            {
                _checkAt = -1f;
                VaultTiers.CheckState(Container);
            }
            UpdateGlow();
        }

        private void ShowTier(int tier)
        {
            if (_tierParts == null) return;
            int look = Mathf.Clamp(tier, 1, _tierParts.childCount); // higher tiers from a custom table keep the last look
            foreach (Transform t in _tierParts)
                if (int.TryParse(t.name.Replace("Tier", ""), out int n)) t.gameObject.SetActive(n == look);
        }

        // Is() runs for every chest once a second (Container.Load prefix) and on every hover: cache the answer per
        // object instead of calling GetComponent each time. Instance ids are never reused in a session.
        private static readonly Dictionary<int, bool> IsCache = new Dictionary<int, bool>();

        public static bool Is(Container c)
        {
            if (c == null) return false;
            int id = c.GetInstanceID();
            if (IsCache.TryGetValue(id, out bool v)) return v;
            if (IsCache.Count > 8192) IsCache.Clear();
            v = c.GetComponent<Vault>() != null;
            IsCache[id] = v;
            return v;
        }

        public static int Tier(Container c)
        {
            var zdo = Util.GetZDO(c);
            return zdo != null ? Mathf.Max(1, zdo.GetInt(TierHash, 1)) : 1;
        }

        public static int UsedSlots(Container c) => c?.GetInventory()?.GetAllItems().Count ?? 0;
        public static int TotalSlots(Container c) => c?.GetInventory() != null ? InvUtil.TotalSlots(c.GetInventory()) : 0;

        // ------------------------------------------------------------------ patches
        /// <summary>
        /// E on a vault opens the vault panel instead of Valheim's chest window: vaults are used through the Storage
        /// Core only (network-only), the panel shows info and can drop everything (e.g. while rebuilding a house).
        /// </summary>
        public static bool Container_Interact_Prefix(Container __instance, Humanoid character, bool hold, ref bool __result)
        {
            try
            {
                if (!Is(__instance)) return true;
                __result = true;
                if (hold || character != Player.m_localPlayer) return false;
                if (__instance.m_checkGuardStone && !PrivateArea.CheckAccess(__instance.transform.position)) return false;
                if (!StorageNetwork.PrivacyAllows(__instance, Util.LocalPlayerId()))
                {
                    character.Message(MessageHud.MessageType.Center, "$msg_cantopen");
                    return false;
                }
                VaultPanel.Open(__instance);
                return false;
            }
            catch (Exception e)
            {
                Plugin.Log.LogError(e);
                return true;
            }
        }

        private static float _lastHint = -10f;

        /// <summary>A vault with items can not be removed with the hammer (a chest full of items would spill them).</summary>
        public static void Container_CanBeRemoved_Postfix(Container __instance, ref bool __result)
        {
            try
            {
                if (!__result || !Is(__instance)) return;
                if (__instance.GetInventory() != null && __instance.GetInventory().NrOfItems() > 0)
                {
                    __result = false;
                    // Valheim also asks this for Ashlands damage (full vaults are spared, like private chests), so the
                    // hint is only shown to a player holding the hammer, at most every few seconds.
                    var p = Player.m_localPlayer;
                    if (p != null && p.InPlaceMode() && Time.time - _lastHint > 3f)
                    {
                        _lastHint = Time.time;
                        Util.Message("Empty the Rune Vault first (E on the vault: Drop all items)");
                    }
                }
            }
            catch (Exception e) { Plugin.Log.LogError(e); }
        }

        /// <summary>Hover text for vaults (the K/L lines are added afterwards by Registry).</summary>
        public static string HoverText(Container c)
        {
            if (c.m_checkGuardStone && !PrivateArea.CheckAccess(c.transform.position, 0f, false, false))
                return Util.Localize(VaultPiece.DisplayName + "\n$piece_noaccess");
            return Util.Localize(
                $"{VaultPiece.DisplayName}  <color=#b0b0b0>Tier {Tier(c)} · {UsedSlots(c)}/{TotalSlots(c)} slots</color>" +
                "\n[<color=yellow><b>$KEY_Use</b></color>] Vault info" +
                (Tier(c) < VaultTiers.MaxTier
                    ? $"\n[<color=yellow><b>{ModConfig.VaultUpgradeKey.Value}</b></color>] Upgrade to {VaultTiers.NextText(c)}"
                    : "") +
                (Registry.IsInAnyCoreRange(c.transform.position) ? "" : "\n<color=#ff9a6a>No Storage Core in range</color>"));
        }

        // ------------------------------------------------------------------ drop all
        /// <summary>
        /// Moves the whole content into loot crates next to the vault (Valheim's cargo crate, the same thing a
        /// destroyed ship leaves), or onto the ground if there is no crate prefab. Claims the vault first.
        /// </summary>
        public static void DropAll(Container vault, Action<string> done)
        {
            if (vault == null) return;
            Ownership.Use(new[] { vault }, () =>
            {
                if (vault == null) return;
                if (!Util.IsOwner(vault) || vault.IsInUse())
                {
                    done?.Invoke("<color=#ff9a6a>The vault is in use by someone else right now - try again in a moment</color>");
                    return;
                }
                Util.RefreshContainer(vault);
                var inv = vault.GetInventory();
                int items = 0;
                foreach (var it in inv.GetAllItems()) items += it.m_stack;
                if (items == 0) { done?.Invoke("The vault is already empty"); return; }

                var crate = ZNetScene.instance != null ? VaultPiece.CratePrefab(ZNetScene.instance.m_prefabs) : null;
                var pos = vault.transform.position + Vector3.up * 1.3f;
                if (crate != null)
                {
                    var crates = new List<Container>();
                    for (int guard = 0; guard < 40 && inv.NrOfItems() > 0; guard++)
                    {
                        int before = inv.NrOfItems();
                        var go = UnityEngine.Object.Instantiate(crate, pos + UnityEngine.Random.insideUnitSphere * 0.4f, UnityEngine.Random.rotation);
                        var cc = go.GetComponent<Container>();
                        if (cc == null || cc.GetInventory() == null) break;
                        cc.GetInventory().MoveAll(inv);
                        crates.Add(cc);
                        if (inv.NrOfItems() >= before) break; // crate took nothing: stop, the rest is dropped below
                    }
                    int inCrates = 0;
                    foreach (var cc in crates)
                        foreach (var it in cc.GetInventory().GetAllItems()) inCrates += it.m_stack;
                    int left = 0;
                    foreach (var it in inv.GetAllItems()) left += it.m_stack;
                    if (left > 0) DropOnGround(vault, inv);
                    if (inCrates + left != items)
                        Plugin.Log.LogWarning($"[Safety] Drop all: vault had {items} items, crates got {inCrates}, {left} dropped on the ground");
                    if (Safety.Debug) Safety.Log($"Drop all: {items} items -> {crates.Count} crate(s) ({inCrates}), ground {left}");
                    done?.Invoke($"Dropped {items} items into {crates.Count} crate{(crates.Count == 1 ? "" : "s")} next to the vault");
                }
                else
                {
                    DropOnGround(vault, inv);
                    if (Safety.Debug) Safety.Log($"Drop all: {items} items dropped on the ground (no crate prefab)");
                    done?.Invoke($"Dropped {items} items on the ground next to the vault");
                }
            });
        }

        private static void DropOnGround(Container vault, Inventory inv)
        {
            var pos = vault.transform.position + Vector3.up * 1.2f;
            foreach (var it in new List<ItemDrop.ItemData>(inv.GetAllItems()))
            {
                ItemDrop.DropItem(it, 0, pos + UnityEngine.Random.insideUnitSphere * 0.3f, Quaternion.Euler(0, UnityEngine.Random.Range(0, 360), 0));
                inv.RemoveItem(it);
            }
        }
    }
}
