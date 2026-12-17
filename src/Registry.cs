using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace StorageCore
{
    /// <summary>Keeps track of all loaded containers, crafting stations and cores.</summary>
    internal static class Registry
    {
        public const string ExcludedKey = "StorageCore_Excluded";
        private static readonly int ExcludedHash = ExcludedKey.GetStableHashCode(); // read for every chest of every network

        public static readonly HashSet<Container> Containers = new HashSet<Container>();
        public static readonly List<CoreBlock> Cores = new List<CoreBlock>();

        private static readonly FieldInfo AllStationsField = AccessTools.Field(typeof(CraftingStation), "m_allStations");
        private static List<CraftingStation> _stationCache = new List<CraftingStation>();
        private static float _stationCacheTime = -10f;

        // ---------------------------------------------------------------- containers
        public static void Container_Awake_Postfix(Container __instance)
        {
            if (__instance == null) return;
            var nview = Util.GetNView(__instance);
            if (nview == null || nview.GetZDO() == null) return; // placement ghost etc.

            if (!__instance.gameObject.GetComponent<ContainerTracker>())
                __instance.gameObject.AddComponent<ContainerTracker>().Container = __instance;
            Containers.Add(__instance);
            Ownership.RegisterRpcs(__instance, nview);
            // Rune Vault: grid size from its tier before the first load (Valheim loads the items right after Awake)
            if (Vault.Is(__instance)) VaultTiers.Apply(__instance);
        }

        public static bool IsExcluded(Container c)
        {
            var zdo = Util.GetZDO(c);
            return zdo != null && zdo.GetBool(ExcludedHash, false);
        }

        public static void Container_GetHoverText_Postfix(Container __instance, ref string __result)
        {
            try
            {
                if (__instance == null || string.IsNullOrEmpty(__result)) return;
                if (Vault.Is(__instance)) __result = Vault.HoverText(__instance);
                if (!StorageNetwork.IsEligibleType(__instance)) return;
                if (!IsInAnyCoreRange(__instance.transform.position)) return;

                string key = ModConfig.ExcludeChestKey.Value.ToString();
                string fkey = ModConfig.FilterChestKey.Value.ToString();
                if (IsExcluded(__instance))
                {
                    __result += $"\n<color=#ff8080>{Tr.T("chest.notconnected")}</color>  [<color=yellow><b>{key}</b></color>] {Tr.T("chest.connect")}";
                    return;
                }
                __result += $"\n<color=#80d0ff>{Tr.T("chest.connected")}</color>  [<color=yellow><b>{key}</b></color>] {Tr.T("chest.disconnect")}";
                var filter = ChestFilter.Get(__instance);
                var tag = ChestFilter.TagOf(filter);
                if (tag != null)
                    __result += $"\n<color=#ffd966>{Tr.F("chest.tagged", Tr.Cat(tag.Value))}</color>  [<color=yellow><b>{fkey}</b></color>] {Tr.T("chest.nexttag")}  [<color=yellow><b>Shift+{fkey}</b></color>] {Tr.T("chest.remove")}";
                else if (filter != null)
                    __result += $"\n<color=#ffd966>{Tr.F("chest.only", ChestFilter.Describe(filter))}</color>  [<color=yellow><b>{fkey}</b></color>] {Tr.T("chest.categorytags")}  [<color=yellow><b>Shift+{fkey}</b></color>] {Tr.T("chest.remove")}";
                else
                    __result += $"\n[<color=yellow><b>{fkey}</b></color>] {Tr.T("chest.setfilter")}";
            }
            catch { /* hover text must never throw */ }
        }

        public static bool IsInAnyCoreRange(Vector3 pos)
        {
            float r = ConfigSync.CoreRadius;
            float r2 = r * r;
            for (int i = 0; i < Cores.Count; i++)
            {
                var core = Cores[i];
                if (core && (core.transform.position - pos).sqrMagnitude <= r2) return true;
            }
            return false;
        }

        public static List<CoreBlock> CoresCovering(Vector3 pos, float extra = 0f)
        {
            var result = new List<CoreBlock>();
            float r = ConfigSync.CoreRadius + extra;
            float r2 = r * r;
            foreach (var core in Cores)
                if (core && (core.transform.position - pos).sqrMagnitude <= r2) result.Add(core);
            return result;
        }

        // ---------------------------------------------------------------- stations
        public static List<CraftingStation> Stations()
        {
            if (AllStationsField != null)
            {
                if (AllStationsField.GetValue(null) is List<CraftingStation> list) return list;
            }
            if (Time.time - _stationCacheTime > 2f)
            {
                _stationCacheTime = Time.time;
                _stationCache = new List<CraftingStation>(Object.FindObjectsOfType<CraftingStation>());
            }
            return _stationCache;
        }
    }

    internal class ContainerTracker : MonoBehaviour
    {
        public Container Container;
        // Only this chest: scanning all chests on every destroy made unloading a big base (or logging out) slow.
        // Everything that walks the set skips destroyed chests anyway.
        private void OnDestroy()
        {
            if (Container != null) Registry.Containers.Remove(Container);
        }
    }
}
