using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace StorageCore
{
    internal static class Util
    {
        private static readonly MethodInfo ContainerLoad = AccessTools.Method(typeof(Container), "Load");
        private static readonly MethodInfo InventoryChanged = AccessTools.Method(typeof(Inventory), "Changed");
        private static readonly FieldInfo ContainerNView = AccessTools.Field(typeof(Container), "m_nview");
        internal static readonly FieldInfo ContainerLoading = AccessTools.Field(typeof(Container), "m_loading");
        internal static readonly MethodInfo ContainerSave = AccessTools.Method(typeof(Container), "Save");

        /// <summary>
        /// No graphics device: a dedicated server (started with -nographics). The pieces are then built without models,
        /// textures and icons - the server only needs their data (piece, chest grid, collision) - which keeps the server
        /// start fast and avoids errors from materials and textures that need a graphics card.
        /// </summary>
        public static bool Headless => SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null;

        public static ZNetView GetNView(Component c)
        {
            if (!c) return null;
            if (c is Container container && ContainerNView != null)
            {
                var nv = ContainerNView.GetValue(container) as ZNetView;
                if (nv) return nv;
            }
            return c.GetComponent<ZNetView>();
        }

        public static ZDO GetZDO(Component c)
        {
            var nv = GetNView(c);
            return nv != null && nv.IsValid() ? nv.GetZDO() : null;
        }

        public static bool IsOwner(Component c)
        {
            var nv = GetNView(c);
            return nv != null && nv.IsValid() && nv.IsOwner();
        }

        /// <summary>Make sure the container's in-memory inventory matches the latest ZDO data.</summary>
        public static void RefreshContainer(Container c)
        {
            if (c == null || ContainerLoad == null) return;
            try { ContainerLoad.Invoke(c, null); }
            catch (Exception e) { Diagnostics.Error("Container.Load", e); }
        }

        public static void MarkChanged(Inventory inv)
        {
            if (inv == null || InventoryChanged == null) return;
            try
            {
                var ps = InventoryChanged.GetParameters();
                var args = new object[ps.Length];
                for (int i = 0; i < ps.Length; i++) args[i] = ps[i].HasDefaultValue ? ps[i].DefaultValue : false;
                InventoryChanged.Invoke(inv, args);
            }
            catch (Exception e) { Diagnostics.Error("Inventory.Changed", e); }
        }

        public static long LocalPlayerId()
        {
            var p = Player.m_localPlayer;
            return p ? p.GetPlayerID() : 0L;
        }

        public static string Localize(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return Localization.instance != null ? Localization.instance.Localize(s) : s;
        }

        public static void Message(string msg, bool center = false)
        {
            var p = Player.m_localPlayer;
            if (p) p.Message(center ? MessageHud.MessageType.Center : MessageHud.MessageType.TopLeft, msg);
            if (Safety.Debug) Diagnostics.Log("[Message] " + Localize(msg));
        }

        public static string ItemName(ItemDrop.ItemData item) => item == null ? "" : Localize(item.m_shared.m_name);

        public static string ShortCount(int n)
        {
            if (n >= 1000000) return (n / 1000000f).ToString("0.#") + "M";
            if (n >= 10000) return (n / 1000) + "k";
            if (n >= 1000) return (n / 1000f).ToString("0.#") + "k";
            return n.ToString();
        }
    }

    /// <summary>
    /// Groups many changes to the same chests into one save each. Without this every single
    /// stack change re-serializes the chest and creates a new network revision, which is what
    /// makes storage mods slow in multiplayer.
    /// </summary>
    internal sealed class ContainerBatch : IDisposable
    {
        private readonly List<Container> _touched = new List<Container>();

        /// <summary>Call before changing a container's inventory.</summary>
        public void Touch(Container c)
        {
            if (c == null || _touched.Contains(c)) return;
            if (Util.ContainerLoading == null || Util.ContainerSave == null) return; // fall back to vanilla saving
            _touched.Add(c);
            Util.ContainerLoading.SetValue(c, true); // suppresses the per-change Save()
        }

        public void Dispose()
        {
            foreach (var c in _touched)
            {
                if (c == null) continue;
                try
                {
                    Util.ContainerLoading.SetValue(c, false);
                    if (Util.IsOwner(c)) Util.ContainerSave.Invoke(c, null);
                }
                catch (Exception e) { Plugin.Log.LogError($"Saving chest failed: {e}"); }
            }
            _touched.Clear();
        }
    }
}
