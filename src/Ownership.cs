using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace StorageCore
{
    /// <summary>
    /// Multiplayer-safe access to chests.
    ///
    /// Valheim only lets the ZDO owner of a chest change its contents. Vanilla chests hand
    /// ownership over when you open them (RequestOpen RPC). We do the same with our own RPC,
    /// but without opening the chest UI, and for many chests in parallel so it stays fast.
    /// A chest that is open by someone else (or being changed by their Storage Core right now) is
    /// refused and treated as locked. In single player you own everything, so this is instant.
    ///
    /// Chests are only "held" while items are actually moving (plus a short grace time), not while
    /// a Storage Core window is open, so other players can use the same chests and cores.
    /// </summary>
    internal static class Ownership
    {
        private const string RpcRequest = "StorageCore_RequestOwnership";
        private const string RpcResponse = "StorageCore_OwnershipResponse";

        private class Pending
        {
            public Container Container;
            public float Sent;
            public bool Granted;   // owner said yes, waiting for the ZDO to arrive
        }

        private class Batch
        {
            public readonly HashSet<Container> Waiting = new HashSet<Container>();
            public Action Done;
        }

        private static readonly Dictionary<Container, Pending> PendingMap = new Dictionary<Container, Pending>();
        private static readonly Dictionary<Container, float> DeniedAt = new Dictionary<Container, float>();
        private static readonly List<Batch> Batches = new List<Batch>();
        private static readonly Dictionary<Container, float> HeldUntil = new Dictionary<Container, float>();
        private static float _nextHoldCleanup;

        /// <summary>How long a chest stays reserved after an action, so quick repeated clicks stay fast.</summary>
        public const float Grace = 1f;

        /// <summary>True while this client is moving items in the chest (or just did).</summary>
        public static bool IsHeld(Container c) => c != null && HeldUntil.TryGetValue(c, out float t) && Time.time < t;

        private static void SetHold(List<Container> list, float seconds)
        {
            float until = Time.time + seconds;
            foreach (var c in list) if (c != null) HeldUntil[c] = until;
        }

        /// <summary>
        /// Get ownership of the chests, hold them while onReady runs, then release them after the grace time.
        /// onReady always runs (on the chests that could be claimed); chests that are busy are simply not owned.
        /// </summary>
        public static void Use(IEnumerable<Container> chests, Action onReady)
        {
            var list = new List<Container>();
            var seen = new HashSet<Container>();
            foreach (var c in chests) if (c != null && seen.Add(c)) list.Add(c);
            float wait = Mathf.Max(0.25f, ModConfig.OwnershipTimeout.Value) * 2f + 0.5f;
            SetHold(list, wait); // our own chests are not handed away while we wait for the others
            int asked = Safety.Debug ? list.Count(c => !Util.IsOwner(c)) : 0;
            float started = Time.realtimeSinceStartup;
            Acquire(list, () =>
            {
                if (Safety.Debug && list.Count > 0)
                {
                    int busy = list.Count(c => c == null || !Util.IsOwner(c) || c.IsInUse());
                    Diagnostics.Log($"[Ownership] Claim {list.Count} chest{(list.Count == 1 ? "" : "s")} ({asked} asked from other players): " +
                                    $"{list.Count - busy} ready, {busy} busy, " +
                                    (Time.realtimeSinceStartup - started).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + " s");
                }
                SetHold(list, wait);
                try { onReady?.Invoke(); }
                catch (Exception e) { Plugin.Log.LogError(e); }
                finally { SetHold(list, Grace); }
            });
        }

        public static void RegisterRpcs(Container container, ZNetView nview)
        {
            try
            {
                nview.Register<long>(RpcRequest, (sender, playerId) => OnRequest(container, nview, sender, playerId));
                nview.Register<bool>(RpcResponse, (sender, granted) => OnResponse(container, granted));
            }
            catch (Exception e)
            {
                Diagnostics.Error("Chest RPC registration", e);
            }
        }

        public static bool IsPending(Container c) => c != null && PendingMap.ContainsKey(c);

        /// <summary>One line for storagecore_dump.</summary>
        internal static string StateText()
        {
            int held = HeldUntil.Count(kv => kv.Key != null && Time.time < kv.Value);
            int denied = DeniedAt.Count(kv => kv.Key != null && Time.time - kv.Value < 3f);
            return $"{PendingMap.Count} chest request(s) waiting for an answer, {held} chest(s) held for an action of this client, " +
                   $"{denied} refused in the last 3 s, request timeout {ModConfig.OwnershipTimeout.Value:0.0} s";
        }

        public static bool RecentlyDenied(Container c)
        {
            return c != null && DeniedAt.TryGetValue(c, out float t) && Time.time - t < 3f;
        }

        /// <summary>Request ownership of every container we don't own yet; calls onDone when all answered or timed out.</summary>
        public static void Acquire(IEnumerable<Container> containers, Action onDone)
        {
            var batch = new Batch { Done = onDone };
            foreach (var c in containers)
            {
                if (c == null) continue;
                var nview = Util.GetNView(c);
                if (nview == null || !nview.IsValid()) continue;
                if (nview.IsOwner()) continue;
                if (c.IsInUse()) continue; // someone has it open right now

                batch.Waiting.Add(c);
                if (!PendingMap.ContainsKey(c))
                {
                    PendingMap[c] = new Pending { Container = c, Sent = Time.time };
                    try { nview.InvokeRPC(RpcRequest, Util.LocalPlayerId()); }
                    catch (Exception e) { Diagnostics.Error("Chest request", e); PendingMap.Remove(c); batch.Waiting.Remove(c); }
                }
            }

            if (batch.Waiting.Count == 0) onDone?.Invoke();
            else Batches.Add(batch);
        }

        // Runs on the client that currently owns the chest.
        private static void OnRequest(Container container, ZNetView nview, long sender, long playerId)
        {
            if (container == null || nview == null || !nview.IsValid() || !nview.IsOwner()) return;

            string refused =
                !StorageNetwork.PrivacyAllows(container, playerId) ? "private chest" :
                container.IsInUse() || (container.m_wagon != null && container.m_wagon.InUse()) ? "open in a chest window here" :
                IsHeld(container) ? "this client is moving items in it right now" :
                InventoryGui.instance != null && InventoryGui.IsVisible() && IsCurrentContainer(container) ? "open in the inventory window here" : null;
            bool busy = refused != null;
            if (!busy)
            {
                var zdo = nview.GetZDO();
                zdo.SetOwner(sender);
                ZDOMan.instance.ForceSendZDO(sender, zdo.m_uid);
            }
            nview.InvokeRPC(sender, RpcResponse, !busy);
            // The other side of every handover, so one log shows chests moving between players (with LogEveryTransfer)
            if (Safety.Debug)
                Diagnostics.Log(busy ? $"[Ownership] Refused the chest at {container.transform.position:F0} to another player: {refused}"
                                     : $"[Ownership] Gave the chest at {container.transform.position:F0} to another player");
        }

        private static readonly System.Reflection.FieldInfo CurrentContainerField =
            HarmonyLib.AccessTools.Field(typeof(InventoryGui), "m_currentContainer");

        private static bool IsCurrentContainer(Container c)
        {
            try { return CurrentContainerField != null && ReferenceEquals(CurrentContainerField.GetValue(InventoryGui.instance), c); }
            catch { return false; }
        }

        // Runs on the requesting client.
        private static void OnResponse(Container container, bool granted)
        {
            if (container == null) return;
            if (!PendingMap.TryGetValue(container, out var p)) return;
            if (granted)
            {
                p.Granted = true;
                if (Util.IsOwner(container)) Resolve(container, true);
                // else: wait in Update() until the ZDO with the new owner arrives
            }
            else
            {
                Resolve(container, false);
            }
        }

        private static void Resolve(Container c, bool ok)
        {
            PendingMap.Remove(c);
            if (ok)
            {
                DeniedAt.Remove(c);
                Util.RefreshContainer(c);
            }
            else
            {
                DeniedAt[c] = Time.time;
                if (c != null && Safety.Debug) Diagnostics.Log($"[Ownership] Chest at {c.transform.position:F0} was refused or did not answer (in use by someone else)");
            }

            for (int i = Batches.Count - 1; i >= 0; i--)
            {
                var b = Batches[i];
                if (b.Waiting.Remove(c) && b.Waiting.Count == 0)
                {
                    Batches.RemoveAt(i);
                    try { b.Done?.Invoke(); } catch (Exception e) { Plugin.Log.LogError(e); }
                }
            }
        }

        public static void Update()
        {
            if ((HeldUntil.Count > 0 || DeniedAt.Count > 0) && Time.time > _nextHoldCleanup)
            {
                _nextHoldCleanup = Time.time + 5f;
                var old = new List<Container>();
                foreach (var kv in HeldUntil) if (kv.Key == null || Time.time > kv.Value) old.Add(kv.Key);
                foreach (var c in old) HeldUntil.Remove(c);
                // refusals only matter for 3 s (RecentlyDenied); without this the map grew for the whole session
                old.Clear();
                foreach (var kv in DeniedAt) if (kv.Key == null || Time.time - kv.Value > 10f) old.Add(kv.Key);
                foreach (var c in old) DeniedAt.Remove(c);
            }
            if (PendingMap.Count == 0) return;
            float timeout = Mathf.Max(0.25f, ModConfig.OwnershipTimeout.Value);
            List<Container> done = null;
            foreach (var kv in PendingMap)
            {
                var c = kv.Key;
                var p = kv.Value;
                if (c == null) { (done ??= new List<Container>()).Add(c); continue; }
                if (Util.IsOwner(c)) { (done ??= new List<Container>()).Add(c); continue; }
                if (Time.time - p.Sent > (p.Granted ? timeout * 2f : timeout)) (done ??= new List<Container>()).Add(c);
            }
            if (done == null) return;
            foreach (var c in done)
                Resolve(c, c != null && Util.IsOwner(c));
        }

        /// <summary>
        /// Harmony prefix for Container.RPC_RequestOpen (runs on the owner): while our Storage Core
        /// is moving items in the chest, refuse vanilla open requests like vanilla does for chests in use.
        /// </summary>
        public static bool Container_RPC_RequestOpen_Prefix(Container __instance, object[] __args)
            => RefuseIfUsed(__instance, __args, "RPC_OpenResponse");

        public static bool Container_RPC_RequestStack_Prefix(Container __instance, object[] __args)
            => RefuseIfUsed(__instance, __args, "RPC_StackResponse");

        public static bool Container_RPC_RequestTakeAll_Prefix(Container __instance, object[] __args)
            => RefuseIfUsed(__instance, __args, "RPC_TakeAllResponse");

        private static bool RefuseIfUsed(Container container, object[] args, string response)
        {
            try
            {
                // Rune Vaults are used through the Storage Core only: never open, stack into or take all from one
                // through Valheim's chest window (from any client).
                if (Vault.Is(container))
                {
                    var vnview = Util.GetNView(container);
                    if (vnview != null && vnview.IsOwner()) vnview.InvokeRPC((long)args[0], response, false);
                    return false;
                }
                if (!IsHeld(container)) return true;
                long uid = (long)args[0];
                if (uid == ZNet.GetUID()) return true;
                var nview = Util.GetNView(container);
                if (nview == null || !nview.IsOwner()) return true;
                nview.InvokeRPC(uid, response, false);
                return false;
            }
            catch
            {
                return true;
            }
        }
    }
}
