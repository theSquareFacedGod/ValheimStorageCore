using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace StorageCore
{
    /// <summary>Key queries through the game's own input layer (Valheim uses Unity's new Input System).</summary>
    internal static class KeyInput
    {
        public static bool GetKeyDown(KeyCode key)
        {
            InputBlock.Bypass = true;
            try { return ZInput.GetKeyDown(key, false); }
            catch { return false; }
            finally { InputBlock.Bypass = false; }
        }

        public static bool GetKey(KeyCode key)
        {
            InputBlock.Bypass = true;
            try { return ZInput.GetKey(key, false); }
            catch { return false; }
            finally { InputBlock.Bypass = false; }
        }

        public static bool Shift => GetKey(KeyCode.LeftShift) || GetKey(KeyCode.RightShift);
        public static bool Ctrl => GetKey(KeyCode.LeftControl) || GetKey(KeyCode.RightControl);
    }

    /// <summary>While the Storage Core window is open, the game must not react to keys or the mouse.</summary>
    internal static class InputBlock
    {
        public static bool Bypass;

        /// <summary>True while one of the mod's windows (core window, vault panel) is open.</summary>
        public static bool AnyOpen => StorageUI.IsOpen || VaultPanel.IsOpen;

        public static bool Blocked => !Bypass && (AnyOpen || Time.frameCount <= Mathf.Max(StorageUI.ClosedFrame, VaultPanel.ClosedFrame) + 1);

        private static readonly string[] BoolMethods =
        {
            "GetButton", "GetButtonDown", "GetButtonUp", "GetKey", "GetKeyDown", "GetKeyUp",
            "GetMouseButton", "GetMouseButtonDown", "GetMouseButtonUp"
        };

        public static void Apply(Harmony h)
        {
            var boolPrefix = Patches.Hm(typeof(InputBlock), nameof(BlockBool));
            foreach (var name in BoolMethods)
                Patches.Patch(h, typeof(ZInput), name, prefix: boolPrefix,
                    filter: m => m.IsStatic && m.ReturnType == typeof(bool), allOverloads: true, optional: true);

            Patches.Patch(h, typeof(ZInput), "GetMouseScrollWheel", prefix: Patches.Hm(typeof(InputBlock), nameof(BlockFloat)),
                filter: m => m.ReturnType == typeof(float), allOverloads: true, optional: true);
            Patches.Patch(h, typeof(ZInput), "GetMouseDelta", prefix: Patches.Hm(typeof(InputBlock), nameof(BlockVector2)),
                filter: m => m.ReturnType == typeof(Vector2), allOverloads: true, optional: true);

            Patches.Patch(h, typeof(Player), "TakeInput", postfix: Patches.Hm(typeof(InputBlock), nameof(FalsePostfix)),
                filter: m => m.ReturnType == typeof(bool), allOverloads: true);
            Patches.Patch(h, typeof(PlayerController), "TakeInput", postfix: Patches.Hm(typeof(InputBlock), nameof(FalsePostfix)),
                filter: m => m.ReturnType == typeof(bool), allOverloads: true, optional: true);
            Patches.Patch(h, typeof(Player), "GetHoverObject", postfix: Patches.Hm(typeof(InputBlock), nameof(NullHoverPostfix)), optional: true);
            Patches.Patch(h, typeof(PlayerController), "InInventoryEtc", postfix: Patches.Hm(typeof(InputBlock), nameof(TruePostfix)), optional: true);
            Patches.Patch(h, typeof(GameCamera), "UpdateMouseCapture", prefix: Patches.Hm(typeof(InputBlock), nameof(CursorPrefix)));
        }

        public static bool BlockBool(ref bool __result)
        {
            if (!Blocked) return true;
            __result = false;
            return false;
        }

        public static bool BlockFloat(ref float __result)
        {
            if (!Blocked) return true;
            __result = 0f;
            return false;
        }

        public static bool BlockVector2(ref Vector2 __result)
        {
            if (!Blocked) return true;
            __result = Vector2.zero;
            return false;
        }

        public static void FalsePostfix(ref bool __result)
        {
            if (AnyOpen) __result = false;
        }

        /// <summary>Hides the "looking at ..." hover text while the window is open.</summary>
        public static void NullHoverPostfix(ref GameObject __result)
        {
            if (AnyOpen) __result = null;
        }

        public static void TruePostfix(ref bool __result)
        {
            if (AnyOpen) __result = true;
        }

        /// <summary>
        /// While the window is open the game must not capture the mouse at all. (Before, the game locked and hid the
        /// cursor every frame and we unlocked it right after, which made the cursor flicker.)
        /// </summary>
        public static bool CursorPrefix()
        {
            if (!AnyOpen) return true;
            ZCursor.LockState = CursorLockMode.None;
            ZCursor.Show();
            return false;
        }
    }

    internal static class Hotkeys
    {
        public static void Update()
        {
            if (InputBlock.AnyOpen) return;
            var player = Player.m_localPlayer;
            if (player == null) return;
            if (KeyInput.GetKeyDown(ModConfig.VaultUpgradeKey.Value) && !GameUIBusy())
            {
                // U on a Rune Vault: upgrade it (works without a core too; the core only adds its chests' materials)
                var h = player.GetHoverObject();
                var v = h ? h.GetComponentInParent<Container>() : null;
                if (v != null && Vault.Is(v))
                {
                    if (!StorageNetwork.HasAccess(v)) { Util.Message("$msg_cantopen", true); return; }
                    VaultTiers.TryUpgrade(v, msg => Util.Message(msg, true));
                    return;
                }
            }
            bool exclude = KeyInput.GetKeyDown(ModConfig.ExcludeChestKey.Value);
            bool filter = !exclude && KeyInput.GetKeyDown(ModConfig.FilterChestKey.Value);
            bool clearFilter = filter && KeyInput.Shift;
            if (!exclude && !filter) return;
            if (GameUIBusy()) return;

            var hover = player.GetHoverObject();
            var c = hover ? hover.GetComponentInParent<Container>() : null;
            if (c == null || !StorageNetwork.IsEligibleType(c) || !Registry.IsInAnyCoreRange(c.transform.position)) return;
            if (!StorageNetwork.HasAccess(c))
            {
                Util.Message("$msg_cantopen", true);
                return;
            }

            Ownership.Use(new[] { c }, () =>
            {
                if (c == null) return;
                var zdo = Util.GetZDO(c);
                if (zdo == null || !Util.IsOwner(c))
                {
                    Util.Message("That chest is in use by someone else", true);
                    return;
                }
                if (exclude)
                {
                    bool excluded = !zdo.GetBool(Registry.ExcludedKey, false);
                    zdo.Set(Registry.ExcludedKey, excluded);
                    Util.Message(excluded ? "Chest disconnected from Storage Core" : "Chest connected to Storage Core", true);
                    return;
                }

                Util.RefreshContainer(c);
                var current = ChestFilter.Get(c);
                if (clearFilter)
                {
                    if (current == null) { Util.Message("This chest has no filter", true); return; }
                    ChestFilter.Clear(c);
                    Util.Message("Chest filter removed - it accepts anything again", true);
                    return;
                }
                // L cycles: (off) -> only what is inside -> Food -> Armor -> ... -> Misc -> off
                var tag = ChestFilter.TagOf(current);
                int next;
                if (current == null) next = -1;                       // start with the contents filter
                else if (tag == null) next = 0;                       // contents filter -> first tag
                else next = System.Array.IndexOf(ChestFilter.TagOrder, tag.Value) + 1;

                if (next == -1)
                {
                    if (c.GetInventory().NrOfItems() > 0)
                    {
                        var names = ChestFilter.SetFromContents(c);
                        Util.Message("This chest now only accepts: " + ChestFilter.Describe(new HashSet<string>(names), 6) +
                                     "\n<size=18>Press L again for category tags (Food, Armor, Smelter ...)</size>", true);
                        return;
                    }
                    next = 0; // empty chest: go straight to the tags
                }
                if (next >= ChestFilter.TagOrder.Length)
                {
                    ChestFilter.Clear(c);
                    Util.Message("Chest filter removed - it accepts anything again", true);
                    return;
                }
                var cat = ChestFilter.TagOrder[next];
                ChestFilter.SetTag(c, cat);
                Util.Message($"{cat} chest: {ChestFilter.TagDescription(cat)} go here first", true);
            });
        }

        public static bool GameUIBusy()
        {
            if (Chat.instance != null && Chat.instance.HasFocus()) return true;
            if (global::Console.IsVisible()) return true;
            if (TextInput.IsVisible()) return true;
            if (Menu.IsVisible()) return true;
            if (InventoryGui.IsVisible()) return true;
            if (Minimap.IsOpen()) return true;
            return false;
        }
    }
}
