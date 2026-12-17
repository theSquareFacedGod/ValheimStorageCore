using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace StorageCore
{
    /// <summary>
    /// Console command "storagecore_mptest": an automated multiplayer test between two clients. One side drives every
    /// check ("run"), the other answers requests over the RPC StorageCore_MpTest, and "[MPTest] MPx PASS/FAIL" lines for
    /// both sides go into the driver's log - no log file has to be sent.
    ///   - Player-hosted world: the friend types "storagecore_mptest join" (no devcommands needed), the host types
    ///     "storagecore_mptest run" (devcommands, world name with "test").
    ///   - Dedicated server (solo check): the player types "storagecore_mptest run" and the server answers. The server only
    ///     agrees with AllowMpTestOnServer = true in its config and a world name with "test". A dedicated server never
    ///     creates the objects near players (only their games do; it stores and relays their data), so it cannot act like
    ///     a second player: this mode checks what a server does - its pieces and settings (MP0), the version check
    ///     (MP1, MP2) and that it has the test objects' data and knows their pieces (MP3; a server deletes objects of
    ///     pieces it does not know in the area it loads). Player-to-player behaviour needs the hosted test with a friend.
    /// The answering side only answers requests from the side it joined, for a limited time, only for the test objects it
    /// is sent, and copies its own Storage Core log lines to the driver meanwhile. Steps: docs/mp-testplan.md.
    /// </summary>
    internal static class MpTest
    {
        private const string Command = "storagecore_mptest";
        private const string Rpc = "StorageCore_MpTest";
        private const string FakeVersion = "0.0.0-mptest";
        private const int KindRequest = 0, KindReply = 1, KindReady = 2, KindFinished = 3, KindLog = 4, KindHello = 5, KindRefused = 6;

        // dedicated server as the second side (driver: this client; server: the session it answers)
        private static bool _dedicated, _awaitingServer, _serverSession;
        private static string _serverRefusal;

        private static bool _registered;

        // friend side
        private static long _host;
        private static float _armedUntil = -1f;

        // friend side: copies of this mod's log lines go to the host while joined (also for the hand checks after the
        // automatic test), so the host's log shows both sides and nobody has to send a file
        private static volatile bool _forwarding;
        private static float _forwardUntil = -1f, _nextFlush;
        private static bool _listenerAdded;
        private static readonly List<string> Outbox = new List<string>();

        private sealed class Forwarder : BepInEx.Logging.ILogListener
        {
            public void LogEvent(object sender, BepInEx.Logging.LogEventArgs e)
            {
                // only Storage Core's own lines (no Unity/Valheim lines with names or paths); checked without Unity calls,
                // because other mods may log from other threads
                if (!_forwarding || !ReferenceEquals(e.Source, Plugin.Log)) return;
                string line = e.Data?.ToString();
                if (string.IsNullOrEmpty(line)) return;
                if (line.IndexOf("version mismatch", StringComparison.OrdinalIgnoreCase) >= 0) return; // the one line with a player name
                if (line.Length > 1500) line = line.Substring(0, 1500) + " ...";
                string level = e.Level == BepInEx.Logging.LogLevel.Info || e.Level == BepInEx.Logging.LogLevel.Message ? "" : $"[{e.Level}] ";
                lock (Outbox) if (Outbox.Count < 1000) Outbox.Add(level + line);
            }

            public void Dispose() { }
        }

        /// <summary>Answering side, every frame: sends the collected log lines to the driver twice a second; ends a server session.</summary>
        public static void Tick()
        {
            if (_serverSession && (ZNet.instance == null || ZNet.instance.GetPeer(_host) == null || Time.time > _armedUntil + 10f))
                EndServerSession("the player left or the test timed out");
            if (!_forwarding) return;
            if (Time.time > _forwardUntil || ZNet.instance == null || ZNet.instance.GetPeer(_host) == null)
            {
                _forwarding = false;
                lock (Outbox) Outbox.Clear();
                return;
            }
            if (Time.time < _nextFlush) return;
            _nextFlush = Time.time + 0.5f;
            var batch = new List<string>();
            lock (Outbox)
            {
                int chars = 0;
                while (Outbox.Count > 0 && batch.Count < 60 && chars < 16000)
                {
                    chars += Outbox[0].Length;
                    batch.Add(Outbox[0]);
                    Outbox.RemoveAt(0);
                }
            }
            if (batch.Count > 0) Send(_host, KindLog, 0, string.Join("\n", batch.ToArray()), "", true, null);
        }

        // host side
        private static long _friend;
        private static string _friendVersion;
        private static bool _running;
        private static int _pass, _fail, _nextId;
        private static readonly Dictionary<int, KeyValuePair<bool, string>> Replies = new Dictionary<int, KeyValuePair<bool, string>>();
        private static readonly List<GameObject> Created = new List<GameObject>();
        private static KeyValuePair<bool, string>? _reply;

        // ------------------------------------------------------------------ registration
        public static void RegisterCommands()
        {
            if (_registered) return;
            _registered = true;
            try
            {
                // not a cheat command: the friend (no admin) must be able to type "join"; "run" checks devcommands itself
                new Terminal.ConsoleCommand(Command, "Storage Core: two-player test ('join' on the friend's PC, then 'run' on the host's)",
                    (Terminal.ConsoleEvent)OnCommand);
            }
            catch (Exception e) { Plugin.Log.LogWarning($"MP test command not available: {e.Message}"); }
        }

        public static void ZNet_Awake_Postfix()
        {
            _host = 0; _armedUntil = -1f; _friend = 0; _friendVersion = null;
            _forwarding = false;
            _dedicated = _awaitingServer = _serverSession = false;
            _serverRefusal = null;
            lock (Outbox) Outbox.Clear();
            try { ZRoutedRpc.instance?.Register(Rpc, new Action<long, ZPackage>(OnRpc)); }
            catch (Exception e) { Plugin.Log.LogWarning($"MP test disabled: {e.Message}"); }
        }

        private static void OnCommand(Terminal.ConsoleEventArgs args)
        {
            var t = args.Context;
            void Say(string s) { t?.AddString(s); Plugin.Log.LogInfo("[MPTest] " + s); }
            string sub = args.Args != null && args.Args.Length > 1 ? args.Args[1].ToLowerInvariant() : "";
            if (sub == "join") { Join(Say); return; }
            if (sub == "stop")
            {
                _armedUntil = -1f;
                _forwarding = false;
                lock (Outbox) Outbox.Clear();
                Say("MP test stopped: no more test requests are answered, no more log lines are copied to the host.");
                return;
            }
            if (sub == "run")
            {
                if (ZNet.instance != null && !ZNet.instance.IsServer() && ZNet.instance.IsCurrentServerDedicated())
                {
                    if (_running || _awaitingServer) { Say("The MP test is already running."); return; }
                    Plugin.Instance.StartCoroutine(RunWithServer(Player.m_localPlayer, Say));
                    return;
                }
                string why = WhyNot();
                if (why != null) { Say("MP test refused: " + why); return; }
                _dedicated = false;
                Plugin.Instance.StartCoroutine(Run(Player.m_localPlayer));
                Say("MP test started - about one minute, stay close together.");
                return;
            }
            Say("Two-player test of Storage Core (world whose name contains 'test'):");
            Say($"  Hosted game: 1. Friend: '{Command} join' (next to the host)  2. Host: 'devcommands', then '{Command} run'");
            Say($"  Dedicated server (solo): '{Command} run' - checks the server (needs AllowMpTestOnServer on the server)");
            Say("Everything is built in front of you and removed again; results go into your log.");
        }

        /// <summary>Solo test on a dedicated server: ask the server to be the second side, then run the same steps.</summary>
        private static IEnumerator RunWithServer(Player p, Action<string> say)
        {
            var server = ZNet.instance.GetServerPeer();
            if (p == null || server == null || ZNetScene.instance == null) { say("Join the server first."); yield break; }
            _awaitingServer = true;
            _serverRefusal = null;
            _friend = 0;
            Send(server.m_uid, KindHello, 0, Plugin.ModVersion, "", true, null);
            say("Asking the server to take part ...");
            float until = Time.time + 6f;
            while (_awaitingServer && Time.time < until) yield return null;
            if (_awaitingServer)
            {
                _awaitingServer = false;
                say("MP test refused: the server did not answer. It needs Storage Core 1.2.0 or newer with AllowMpTestOnServer = true " +
                    "in its StorageCore.cfg (see docs/mp-testplan.md).");
                yield break;
            }
            if (_serverRefusal != null) { say("MP test refused by the server: " + _serverRefusal); yield break; }
            _dedicated = true;
            say("MP server check started - a few seconds, stay where you are.");
            yield return Plugin.Instance.StartCoroutine(Run(p));
        }

        // ------------------------------------------------------------------ dedicated server side
        private static void ServerHello(long sender, string version, string unused)
        {
            string why = null;
            if (!ZNet.instance.IsDedicated()) why = "this is not a dedicated server (in a hosted game the friend types 'join')";
            else if (!ModConfig.AllowMpTestOnServer.Value) why = "AllowMpTestOnServer is off in the server's StorageCore.cfg";
            else if ((ZNet.instance.GetWorldName() ?? "").IndexOf("test", StringComparison.OrdinalIgnoreCase) < 0)
                why = "the server's world name does not contain 'test'";
            else if (_serverSession && _host != sender && ZNet.instance.GetPeer(_host) != null)
                why = "another player is running the MP test with this server right now";
            if (why != null)
            {
                Plugin.Log.LogInfo("[MPTest] Refused a test request: " + why);
                Send(sender, KindRefused, 0, why, "", false, null);
                return;
            }
            _serverSession = true;
            _host = sender;
            _armedUntil = Time.time + 10f * 60f;
            StartForwarding(_armedUntil);
            Plugin.Log.LogInfo($"[MPTest] A player started the MP server check with this server (Storage Core {version})");
            Send(sender, KindReady, 0, Plugin.ModVersion, "server", true, null);
        }

        private static void EndServerSession(string why)
        {
            if (!_serverSession) return;
            _serverSession = false;
            _armedUntil = -1f;
            _forwardUntil = Mathf.Min(_forwardUntil, Time.time + 5f); // the last lines (cleanup) still reach the player
            Plugin.Log.LogInfo($"[MPTest] MP server check ended ({why})");
        }

        private static void StartForwarding(float until)
        {
            _forwardUntil = until;
            if (!_listenerAdded)
            {
                BepInEx.Logging.Logger.Listeners.Add(new Forwarder());
                _listenerAdded = true;
            }
            _forwarding = true;
        }

        private static void Join(Action<string> say)
        {
            if (ZNet.instance == null || Player.m_localPlayer == null) { say("Join a world first."); return; }
            if (ZNet.instance.IsServer()) { say("You are the host: your friend types 'join', you type 'run'."); return; }
            if (ZNet.instance.IsCurrentServerDedicated())
            {
                say($"On a dedicated server type '{Command} run' yourself: it checks the server.");
                return;
            }
            var server = ZNet.instance.GetServerPeer();
            if (server == null) { say("Not connected to a host."); return; }
            _host = server.m_uid;
            _armedUntil = Time.time + 30f * 60f;
            StartForwarding(_armedUntil);
            Send(_host, KindReady, 0, Plugin.ModVersion, "", true, null); // no player name: the host's log stays free of it
            say("Ready for the MP test (30 minutes). Stay next to the host; the host now types 'storagecore_mptest run'.");
            say("Your Storage Core log lines are copied into the host's log meanwhile (only this mod's lines, no names). " +
                $"'{Command} stop' ends it.");
        }

        private static string WhyNot()
        {
            var p = Player.m_localPlayer;
            if (p == null || ZNet.instance == null || ZNetScene.instance == null) return "load a world first.";
            if (!ZNet.instance.IsServer()) return "only the host (who started the world) can run it - your friend types 'join'.";
            if (!Terminal.m_cheat) return "type 'devcommands' first.";
            string world = ZNet.instance.GetWorldName() ?? "";
            if (world.IndexOf("test", StringComparison.OrdinalIgnoreCase) < 0)
                return $"the world name '{world}' does not contain 'test' (protects your real worlds).";
            if (_friend == 0 || ZNet.instance.GetPeer(_friend) == null) return "no friend has typed 'storagecore_mptest join' yet.";
            if (_running) return "the MP test is already running.";
            return null;
        }

        // ------------------------------------------------------------------ RPC
        private static void Send(long target, int kind, int id, string text, string arg, bool ok, ZDOID[] objects)
        {
            var pkg = new ZPackage();
            pkg.Write(kind);
            pkg.Write(id);
            pkg.Write(text ?? "");
            pkg.Write(arg ?? "");
            pkg.Write(ok);
            pkg.Write(objects?.Length ?? 0);
            if (objects != null) foreach (var o in objects) pkg.Write(o);
            ZRoutedRpc.instance.InvokeRoutedRPC(target, Rpc, pkg);
        }

        private static void OnRpc(long sender, ZPackage pkg)
        {
            try
            {
                int kind = pkg.ReadInt(), id = pkg.ReadInt();
                string text = pkg.ReadString(), arg = pkg.ReadString();
                bool ok = pkg.ReadBool();
                int n = pkg.ReadInt();
                var objects = new ZDOID[n];
                for (int i = 0; i < n; i++) objects[i] = pkg.ReadZDOID();

                if (ZNet.instance == null) return;
                long serverUid = ZNet.instance.GetServerPeer()?.m_uid ?? 0;
                if (kind == KindReady && ZNet.instance.IsServer())
                {
                    if (ZNet.instance.IsDedicated()) return; // on a dedicated server the player runs the test (KindHello)
                    _friend = sender; _friendVersion = text;
                    Plugin.Log.LogInfo($"[MPTest] Your friend joined the MP test (Storage Core {text})");
                    Util.Message("MP test: your friend is ready - type 'devcommands' and 'storagecore_mptest run'", true);
                }
                else if (kind == KindReady && _awaitingServer && sender == serverUid)
                {
                    _friend = sender; _friendVersion = text;
                    _dedicated = true; // already now: the server's first log lines arrive right after this
                    _awaitingServer = false;
                }
                else if (kind == KindRefused && _awaitingServer && sender == serverUid)
                {
                    _serverRefusal = text;
                    _awaitingServer = false;
                }
                else if (kind == KindHello && ZNet.instance.IsServer()) ServerHello(sender, text, arg);
                else if (kind == KindReply && sender == _friend) Replies[id] = new KeyValuePair<bool, string>(ok, text);
                else if (kind == KindLog && sender == _friend)
                {
                    string tag = _dedicated ? "[Server] " : "[Friend] ";
                    foreach (var line in text.Split('\n')) Plugin.Log.LogInfo(tag + line);
                }
                else if (kind == KindFinished && sender == _host)
                {
                    _armedUntil = -1f;
                    VersionCheck.Forget(_host); // the fake version must not hide a real warning later
                    if (_serverSession) EndServerSession("finished");
                    else Util.Message("Storage Core MP test finished - the results are in the host's log", true);
                }
                else if (kind == KindRequest && sender == _host && Time.time < _armedUntil) Handle(sender, id, text, objects, arg);
            }
            catch (Exception e) { Plugin.Log.LogWarning($"[MPTest] bad message: {e.Message}"); }
        }

        // ------------------------------------------------------------------ friend side
        private static void Handle(long host, int id, string action, ZDOID[] ids, string arg)
        {
            void Reply(bool ok, string detail) => Send(host, KindReply, id, detail, "", ok, null);
            Container C(int i) => i < ids.Length ? Find(ids[i])?.GetComponent<Container>() : null;
            try
            {
                switch (action)
                {
                    case "forgetversion": // a repeated run must be able to show the warning again
                        VersionCheck.Forget(host);
                        Reply(true, "ok");
                        break;
                    case "versioncheck":
                        bool warned = VersionCheck.LastWarningVersion == arg && Time.time - VersionCheck.LastWarningAt < 15f;
                        Reply(warned, warned ? "the version warning was shown" : "no version warning");
                        break;
                    case "info": // MP0: this side's pieces and the settings it uses
                    {
                        var names = new[] { CorePiece.PrefabName, CorePiece.TallPrefabName, CorePiece.ClassicPrefabName, VaultPiece.PrefabName };
                        int found = names.Count(n => ZNetScene.instance != null && ZNetScene.instance.GetPrefab(n) != null);
                        Reply(found == names.Length, $"{found}/{names.Length} pieces|{(Util.Headless ? "no graphics" : "graphics")}|{Diagnostics.SyncedSettings()}");
                        break;
                    }
                    case "claim":
                    {
                        var c = C(0);
                        Util.GetNView(c)?.ClaimOwnership();
                        Reply(c != null && Util.IsOwner(c), c == null ? "chest not found" : $"owner: {(Util.IsOwner(c) ? "the answering side" : "not the answering side")}");
                        break;
                    }
                    case "fill": // "Prefab:amount", claims the chest first
                    {
                        var c = C(0);
                        if (c == null) { Reply(false, "chest not found"); break; }
                        Util.GetNView(c)?.ClaimOwnership();
                        Util.RefreshContainer(c);
                        var kv = arg.Split(':');
                        bool added = c.GetInventory().AddItem(TestKit.Make(kv[0], int.Parse(kv[1])));
                        Reply(added, $"added {arg}: {added}");
                        break;
                    }
                    case "count":
                    {
                        var c = C(0);
                        if (c == null) { Reply(false, "chest not found"); break; }
                        Util.RefreshContainer(c);
                        TestKit.Counts(c.GetInventory()).TryGetValue(arg, out int n);
                        Reply(true, n.ToString());
                        break;
                    }
                    case "inuse": // "1" = like the chest window is open, "0" = closed
                    {
                        var c = C(0);
                        if (c == null) { Reply(false, "chest not found"); break; }
                        Util.GetNView(c)?.ClaimOwnership();
                        SetInUse(c, arg == "1");
                        Reply(c.IsInUse() == (arg == "1"), $"in use: {c.IsInUse()}");
                        break;
                    }
                    case "report": // vault tier and grid rows as the friend sees them
                    {
                        var c = C(0);
                        if (c == null) { Reply(false, "vault not found"); break; }
                        Util.RefreshContainer(c);
                        Reply(true, $"{Vault.Tier(c)} {c.GetInventory().GetHeight()}");
                        break;
                    }
                    case "deposit": // "Prefab:amount" into the test network of all sent containers, like the core window
                    {
                        var list = Enumerable.Range(0, ids.Length).Select(C).Where(x => x != null).ToList();
                        var kv = arg.Split(':');
                        int amount = int.Parse(kv[1]);
                        Ownership.Use(list, () =>
                        {
                            var net = new StorageNetwork { Center = list.Count > 0 ? list[0].transform.position : Vector3.zero };
                            net.All.AddRange(list);
                            var tmp = new Inventory("MpTest", null, 8, 2);
                            tmp.AddItem(TestKit.Make(kv[0], amount));
                            int stored = tmp.NrOfItems() > 0 ? net.Deposit(tmp, tmp.GetAllItems()[0], amount) : 0;
                            int left = TestKit.Total(tmp);
                            // ok = nothing lost or doubled on this side (chests busy with the host may refuse a part)
                            Reply(stored + left == amount, $"{stored} {left}");
                        });
                        break;
                    }
                    case "colour":
                    {
                        var core = ids.Length > 0 ? Find(ids[0])?.GetComponent<CoreBlock>() : null;
                        Reply(core != null, core != null ? ObeliskColor.Pack(ObeliskColor.Current(core)).ToString() : "core not found");
                        break;
                    }
                    case "dropall":
                    {
                        var c = C(0);
                        if (c == null) { Reply(false, "vault not found"); break; }
                        // Success = the vault is empty now and was not empty before (the message is in the player's language).
                        Vault.DropAll(c, msg => Reply(msg != null && msg != Tr.T("vault.msg.empty") && c != null && c.GetInventory().NrOfItems() == 0, msg));
                        break;
                    }
                    case "exists":
                        Reply(true, ids.Length > 0 && Find(ids[0]) != null ? "yes" : "no");
                        break;
                    case "known": // MP3 (server): has the objects' data (ZDOs) and knows their pieces (prefabs)
                    {
                        int have = 0, known = 0;
                        foreach (var zid in ids)
                        {
                            var zdo = ZDOMan.instance != null ? ZDOMan.instance.GetZDO(zid) : null;
                            if (zdo == null) continue;
                            have++;
                            if (ZNetScene.instance != null && ZNetScene.instance.GetPrefab(zdo.GetPrefab()) != null) known++;
                        }
                        Reply(have == ids.Length && known == ids.Length, $"{have} {known} {ids.Length}");
                        break;
                    }
                    default:
                        Reply(false, "unknown request " + action);
                        break;
                }
            }
            catch (Exception e) { Reply(false, "error: " + e.Message); }
        }

        private static GameObject Find(ZDOID id) => ZNetScene.instance != null ? ZNetScene.instance.FindInstance(id) : null;

        private static readonly System.Reflection.FieldInfo InUseField = HarmonyLib.AccessTools.Field(typeof(Container), "m_inUse");

        /// <summary>
        /// Like the chest window being open (or closed). Container.SetInUse plays its effects for the local player, which a
        /// dedicated server does not have, so the server sets the same two values (field and ZDO) directly.
        /// </summary>
        private static void SetInUse(Container c, bool on)
        {
            if (Player.m_localPlayer != null) { c.SetInUse(on); return; }
            InUseField?.SetValue(c, on);
            Util.GetZDO(c)?.Set(ZDOVars.s_inUse, on ? 1 : 0);
        }

        // ------------------------------------------------------------------ host side helpers
        private static void Result(string step, bool ok, string detail)
        {
            if (ok) _pass++; else _fail++;
            string line = $"[MPTest] {step} {(ok ? "PASS" : "FAIL")} - {detail}";
            if (ok) Plugin.Log.LogInfo(line); else Plugin.Log.LogWarning(line);
        }

        private static void Info(string s) => Plugin.Log.LogInfo("[MPTest] " + s);

        /// <summary>Send a request to the friend without waiting; returns its id for <see cref="WaitReply"/>.</summary>
        private static int Request(string action, string arg, params GameObject[] objects) =>
            RequestIds(action, arg, objects.Select(Id).ToArray());

        private static int RequestIds(string action, string arg, params ZDOID[] ids)
        {
            int id = ++_nextId;
            Send(_friend, KindRequest, id, action, arg, true, ids);
            return id;
        }

        private static ZDOID Id(GameObject o) => Util.GetZDO(o != null ? o.GetComponent<ZNetView>() : null)?.m_uid ?? ZDOID.None;

        /// <summary>Wait for the friend's answer to a request (in _reply; null = no answer in time).</summary>
        private static IEnumerator WaitReply(int id, float timeout)
        {
            float until = Time.time + timeout;
            while (!Replies.ContainsKey(id) && Time.time < until) yield return null;
            if (Replies.TryGetValue(id, out var r)) { _reply = r; Replies.Remove(id); }
            else _reply = null;
        }

        /// <summary>Send a request to the friend and wait for the answer (in _reply).</summary>
        private static IEnumerator Ask(string action, string arg, float timeout, params GameObject[] objects)
        {
            yield return WaitReply(Request(action, arg, objects), timeout);
        }

        private static IEnumerator Wait(float seconds)
        {
            float until = Time.time + seconds;
            while (Time.time < until) yield return null;
        }

        /// <summary>Wait until a condition is true (ZDO changes from the other client need a moment); result in _waitOk.</summary>
        private static bool _waitOk;
        private static IEnumerator WaitFor(Func<bool> cond, float timeout)
        {
            float until = Time.time + timeout;
            _waitOk = false;
            while (Time.time < until)
            {
                bool ok;
                try { ok = cond(); } catch { ok = false; }
                if (ok) { _waitOk = true; yield break; }
                yield return null;
            }
        }

        private static int CountIn(Container c, string prefab)
        {
            if (c == null) return -1;
            Util.RefreshContainer(c);
            TestKit.Counts(c.GetInventory()).TryGetValue(prefab, out int n);
            return n;
        }

        private static string Detail(string fallback = "no answer from the other side") =>
            _reply.HasValue ? _reply.Value.Value : fallback;

        private static bool ReplyOk => _reply.HasValue && _reply.Value.Key;

        /// <summary>Take items from one chest of the test network the way the core window does (claim, then take).</summary>
        private static int _taken;
        private static IEnumerator Take(StorageNetwork net, Container chest, string prefab, int amount)
        {
            _taken = -1;
            bool done = false;
            var tmp = new Inventory("MpTest", null, 8, 4);
            string key = InvUtil.GroupKey(TestKit.Make(prefab, 1));
            Ownership.Use(new[] { chest }, () => { _taken = net.Take(key, amount, tmp); done = true; });
            float until = Time.time + 8f;
            while (!done && Time.time < until) yield return null;
        }

        private static GameObject Spawn(GameObject prefab, Vector3 pos, Quaternion rot, Player p)
        {
            if (ZoneSystem.instance != null) pos.y = ZoneSystem.instance.GetGroundHeight(pos);
            var go = TestKit.Spawn(prefab, pos, rot, p);
            Created.Add(go);
            return go;
        }

        // ------------------------------------------------------------------ the test (host)
        private static IEnumerator Run(Player p)
        {
            _running = true;
            _pass = _fail = 0;
            Created.Clear();
            Replies.Clear();
            bool noCost = p.NoCostCheat();
            var start = TestKit.Counts(p.GetInventory());
            var rot = Quaternion.LookRotation(-p.transform.forward.normalized, Vector3.up);
            var spot = p.transform.position + p.transform.forward * 4f;
            Info(_dedicated ? $"Started the dedicated server check at {spot:F1}."
                            : $"Started with your friend in world '{ZNet.instance.GetWorldName()}' at {spot:F1}.");
            Util.Message("Storage Core MP test running ...", true);

            var stack = new Stack<IEnumerator>();
            stack.Push(Steps(p, spot, rot));
            while (stack.Count > 0)
            {
                object current;
                try
                {
                    if (!stack.Peek().MoveNext()) { stack.Pop(); continue; }
                    current = stack.Peek().Current;
                }
                catch (Exception e)
                {
                    Result("--", false, "the test stopped with an error: " + e);
                    break;
                }
                if (current is IEnumerator sub) { stack.Push(sub); continue; }
                yield return current;
            }

            // MP12: cleanup (claim each object, then remove it) and the host's inventory
            if (p != null) p.SetNoPlacementCost(noCost);
            int left = 0;
            foreach (var go in Created)
            {
                if (go == null) continue;
                try
                {
                    var nv = go.GetComponent<ZNetView>();
                    if (nv != null && nv.IsValid() && !nv.IsOwner()) nv.ClaimOwnership();
                    ZNetScene.instance.Destroy(go);
                }
                catch { left++; Info($"Could not remove {go.name} at {go.transform.position:F1}"); }
            }
            Created.Clear();
            yield return null;
            yield return null;
            if (p != null)
            {
                string diff = TestKit.Diff(start, TestKit.Counts(p.GetInventory()));
                Result("MP12", left == 0 && diff == "", left == 0 && diff == ""
                    ? "all test objects removed, your inventory is unchanged"
                    : $"{left} object(s) not removed; inventory differences: {(diff == "" ? "none" : diff)}");
            }
            if (_friend != 0) Send(_friend, KindFinished, 0, "", "", true, null);
            int total = _pass + _fail;
            string summary = $"{_pass}/{total} passed" + (_dedicated ? " (dedicated server check)" : "") +
                             (_fail > 0 ? $", {_fail} FAILED - see [MPTest] lines in the log" : "");
            Info("Result: " + summary);
            Util.Message("Storage Core MP test: " + summary, true);
            _running = false;
        }

        /// <summary>
        /// MP3 on a dedicated server: build a chest, a Rune Vault and a core; the server must have their data and know
        /// their pieces. (A server deletes objects whose piece it does not know when it loads their area.)
        /// </summary>
        private static IEnumerator ServerObjects(Player p, Vector3 spot, Quaternion rot)
        {
            var prefabs = new[] { "piece_chest_wood", VaultPiece.PrefabName, CorePiece.PrefabName }
                .Select(n => ZNetScene.instance.GetPrefab(n)).ToArray();
            if (prefabs.Any(x => x == null)) { Result("MP3", false, "a prefab is missing here (chest, vault or core)"); yield break; }
            var objects = new List<GameObject>();
            for (int i = 0; i < prefabs.Length; i++) objects.Add(Spawn(prefabs[i], spot + rot * new Vector3(-1.5f + 1.5f * i, 0, 0), rot, p));
            yield return Wait(1f);
            var ids = objects.Select(Id).ToArray();
            float until = Time.time + 8f;
            while (true) // the objects' data reaches the server within a moment
            {
                yield return WaitReply(RequestIds("known", "", ids), 5f);
                if (ReplyOk || Time.time >= until) break;
                yield return Wait(0.5f);
            }
            var n = Detail("").Split(' ');
            Result("MP3", ReplyOk, n.Length == 3
                ? $"the server has {n[0]} of {n[2]} test objects (chest, Rune Vault, core) and knows the pieces of {n[1]}"
                : $"the server: {Detail()}");
        }

        private static IEnumerator Steps(Player p, Vector3 spot, Quaternion rot)
        {
            string other = _dedicated ? "the server" : "the friend";

            // MP0 the other side has all Storage Core pieces and uses the same settings as this side (synced from the
            // server/host); on a dedicated server also whether it built the pieces without graphics
            yield return Ask("info", "", 10f);
            var info = Detail("").Split('|');
            string mine = Diagnostics.SyncedSettings();
            bool sameSettings = info.Length == 3 && info[2] == mine;
            Result("MP0", ReplyOk && sameSettings,
                info.Length == 3 ? $"{other}: {info[0]}, {info[1]}; settings {(sameSettings ? "the same" : $"DIFFERENT - {other}: {info[2]} / here: {mine}")}"
                                 : $"{other}: {Detail()}");

            // MP1 same version
            Result("MP1", _friendVersion == Plugin.ModVersion, $"this side {Plugin.ModVersion}, {other} {_friendVersion}");

            // MP2 the version warning reaches the friend (fake version through the real version RPC)
            yield return Ask("forgetversion", "", 10f);
            ZRoutedRpc.instance.InvokeRoutedRPC(_friend, VersionCheck.Rpc, FakeVersion, true);
            yield return Wait(1f);
            yield return Ask("versioncheck", FakeVersion, 10f);
            Result("MP2", ReplyOk, $"fake version {FakeVersion} sent to {other}: {Detail()} ({other} logged a mismatch warning - expected)");

            if (_dedicated) { yield return ServerObjects(p, spot, rot); yield break; } // a server is not a second player

            // MP3 setup: two chests, a vault, a forge and an obelisk core; the friend takes chest B and fills it
            var chestPrefab = ZNetScene.instance.GetPrefab("piece_chest_wood");
            var vaultPrefab = ZNetScene.instance.GetPrefab(VaultPiece.PrefabName);
            var forgePrefab = ZNetScene.instance.GetPrefab("forge");
            var corePrefab = ZNetScene.instance.GetPrefab(CorePiece.PrefabName);
            if (chestPrefab == null || vaultPrefab == null || forgePrefab == null || corePrefab == null)
            {
                Result("MP3", false, "a prefab is missing (chest, vault, forge or core)");
                yield break;
            }
            Vector3 At(float x) => spot + rot * new Vector3(x, 0, 0);
            var goA = Spawn(chestPrefab, At(-3f), rot, p);
            var goB = Spawn(chestPrefab, At(-1.5f), rot, p);
            var goV = Spawn(vaultPrefab, At(0f), rot, p);
            Spawn(forgePrefab, At(2.5f), rot, p);
            var goC = Spawn(corePrefab, At(5f), rot, p);
            yield return Wait(1.5f); // Awake/Start here, the objects reach the other side
            var A = goA.GetComponent<Container>();
            var B = goB.GetComponent<Container>();
            var V = goV.GetComponent<Container>();
            // the other side must have created the objects too (a dedicated server first loads the test spot)
            var unseen = new List<string>();
            foreach (var go in new[] { goA, goB, goV, goC })
            {
                float seenUntil = Time.time + 8f;
                while (true)
                {
                    yield return Ask("exists", "", 5f, go);
                    if (Detail("") == "yes") break;
                    if (Time.time >= seenUntil) { unseen.Add(go.name); break; }
                    yield return Wait(0.5f);
                }
            }
            if (unseen.Count > 0) Info($"{other} does not see: {string.Join(", ", unseen.ToArray())} (the next steps will fail)");
            yield return Ask("fill", "Stone:10", 10f, goB);
            bool filled = ReplyOk;
            yield return WaitFor(() => !Util.IsOwner(B) && CountIn(B, "Stone") == 10, 6f);
            Result("MP3", filled && _waitOk, $"{other} took chest B and put 10 Stone in: {Detail()}; you see {other} as its holder: {!Util.IsOwner(B)}, Stone {CountIn(B, "Stone")}");
            var net = new StorageNetwork { Center = spot };
            net.All.Add(A); net.All.Add(B); net.All.Add(V);

            // MP4 the host takes the Stone out of the friend's chest (ownership is handed over)
            yield return Take(net, B, "Stone", 10);
            int taken4 = _taken;
            yield return Wait(1.5f);
            yield return Ask("count", "Stone", 10f, goB);
            Result("MP4", taken4 == 10 && ReplyOk && Detail() == "0", $"you took {taken4} of 10 from the chest {other} held; {other} sees {Detail()} Stone left (expected 0)");

            // MP5 the friend opens the chest (in use): the host must get nothing
            yield return Ask("fill", "Stone:5", 10f, goB);
            yield return Ask("inuse", "1", 10f, goB);
            bool inUse = ReplyOk;
            yield return WaitFor(() => !Util.IsOwner(B) && Util.GetZDO(B)?.GetInt(ZDOVars.s_inUse, 0) == 1 && CountIn(B, "Stone") == 5, 6f);
            yield return Take(net, B, "Stone", 5);
            Result("MP5", inUse && _waitOk && _taken == 0, $"chest open on {other}'s side: {inUse}; you took {_taken} (expected 0 - 'in use')");

            // MP6 the friend closes it: now the host gets the items
            yield return Ask("inuse", "0", 10f, goB);
            yield return WaitFor(() => Util.GetZDO(B)?.GetInt(ZDOVars.s_inUse, 0) == 0, 6f);
            yield return Take(net, B, "Stone", 5);
            Result("MP6", ReplyOk && _taken == 5, $"chest closed: {ReplyOk}; you took {_taken} (expected 5)");

            // MP7 the host upgrades the vault, the friend sees the new tier and grid
            p.SetNoPlacementCost(true);
            string upMsg = null;
            VaultTiers.TryUpgrade(V, m => upMsg = m);
            yield return WaitFor(() => upMsg != null, 8f);
            p.SetNoPlacementCost(false);
            yield return Wait(2f);
            Util.RefreshContainer(V);
            string hostView = $"{Vault.Tier(V)} {V.GetInventory().GetHeight()}";
            yield return Ask("report", "", 10f, goV);
            Result("MP7", Vault.Tier(V) == 2 && ReplyOk && Detail() == hostView,
                $"you: tier and rows '{hostView}' ({upMsg}); {other} sees '{Detail()}' (expected the same, tier 2)");

            // MP8 both store at the same moment: nothing may be lost or doubled. Chests the other side is busy with
            // refuse; the refused part stays with its owner and is stored on the retry.
            A.GetInventory().AddItem(TestKit.Make("Stone", 1));      // A holds Stone, so the host's Stone has a place
            yield return Ask("fill", "Wood:1", 10f, goB);           // B holds Wood (friend-owned), same for the friend
            yield return WaitFor(() => CountIn(B, "Wood") == 1, 6f);
            yield return Wait(1.5f);                                  // claims from the steps above expire
            var abv = new[] { A, B, V };
            int Sum(string prefab) => abv.Sum(c => CountIn(c, prefab));
            int stoneBefore = Sum("Stone"), woodBefore = Sum("Wood");
            var tmp = new Inventory("MpTest", null, 8, 2);
            tmp.AddItem(TestKit.Make("Stone", 20));
            int hostStored = 0, friendStored = 0, friendLeft = 20;
            bool conserved = true;
            var rounds = new List<string>();
            for (int round = 1; round <= 3 && (TestKit.Total(tmp) > 0 || friendLeft > 0); round++)
            {
                if (round > 1) yield return Wait(Ownership.Grace + 0.5f); // the other side's hold expires
                int fid = friendLeft > 0 ? Request("deposit", "Wood:" + friendLeft, goA, goB, goV) : -1;
                int hostNow = -1;
                if (TestKit.Total(tmp) > 0)
                    Ownership.Use(abv, () => hostNow = net.Deposit(tmp, tmp.GetAllItems()[0], TestKit.Total(tmp)));
                else hostNow = 0;
                yield return WaitFor(() => hostNow >= 0, 10f);
                if (hostNow > 0) hostStored += hostNow;
                conserved &= hostStored + TestKit.Total(tmp) == 20;
                string friendNow = "-";
                if (fid >= 0)
                {
                    yield return WaitReply(fid, 10f);
                    var parts = Detail("").Split(' ');
                    if (ReplyOk && parts.Length == 2) { friendStored += int.Parse(parts[0]); friendLeft = int.Parse(parts[1]); friendNow = parts[0]; }
                    else { conserved = false; friendNow = Detail(); break; }
                }
                rounds.Add($"round {round}: you {Math.Max(hostNow, 0)} Stone, {other} {friendNow} Wood");
            }
            yield return Wait(2f);
            int stoneAfter = Sum("Stone"), woodAfter = Sum("Wood");
            Result("MP8", conserved && hostStored == 20 && friendStored == 20 && stoneAfter == stoneBefore + 20 && woodAfter == woodBefore + 20,
                $"{string.Join("; ", rounds.ToArray())}; chests: Stone {stoneBefore} -> {stoneAfter}, Wood {woodBefore} -> {woodAfter} " +
                $"(expected +20 each, nothing lost or doubled: {conserved})");

            // MP9 the core's colour reaches the friend
            var core = goC.GetComponent<CoreBlock>();
            ObeliskColor.Set(core, ObeliskColor.Swatches[4]);
            int colour = ObeliskColor.Pack(ObeliskColor.Current(core));
            yield return Wait(2f);
            yield return Ask("colour", "", 10f, goC);
            Result("MP9", ReplyOk && Detail() == colour.ToString(),
                $"you set {colour:X6}; {other} sees {(int.TryParse(Detail(), out int col) ? col.ToString("X6") : Detail())}");

            // MP10 the friend drops everything from the vault into crates
            yield return Wait(1.5f);
            Util.RefreshContainer(V);
            int vaultTotal = TestKit.Total(V.GetInventory());
            if (vaultTotal == 0)
            {
                Util.GetNView(V)?.ClaimOwnership();
                V.GetInventory().AddItem(TestKit.Make("Wood", 7));
                vaultTotal = 7;
                yield return Wait(1f);
            }
            var known = new HashSet<Container>(Registry.Containers);
            yield return Ask("dropall", "", 15f, goV);
            bool dropped = ReplyOk;
            string dropMsg = Detail();
            yield return Wait(3f);
            var crates = Registry.Containers.Where(c => c != null && !known.Contains(c)).ToList();
            foreach (var c in crates) Created.Add(c.gameObject);
            int inCrates = 0;
            foreach (var c in crates) { Util.RefreshContainer(c); inCrates += TestKit.Total(c.GetInventory()); }
            Result("MP10", dropped && inCrates == vaultTotal, $"{other}: {dropMsg}; you see {crates.Count} crate(s) with {inCrates} items (vault had {vaultTotal})");

            // MP11 the host removes the vault (now owned by the friend): it disappears for both, the build cost comes back
            var vPos = goV.transform.position;
            var vId = Id(goV); // the host's copy is gone after the removal
            var knownDrops = new HashSet<ItemDrop>(UnityEngine.Object.FindObjectsOfType<ItemDrop>());
            var expected = TestKit.BuildCost(vaultPrefab);
            goV.GetComponent<WearNTear>()?.Remove();
            yield return Wait(3f);
            yield return WaitReply(RequestIds("exists", "", vId), 10f);
            var drops = TestKit.NewDropsNear(vPos, knownDrops, 6f, Created);
            bool free = ZoneSystem.instance != null && ZoneSystem.instance.GetGlobalKey(GlobalKeys.NoBuildCost);
            if (free) expected = new Dictionary<string, int>();
            string dd = TestKit.Diff(expected, drops);
            Result("MP11", goV == null && Detail() == "no" && dd == "",
                $"vault removed here: {goV == null}, at {other}: {(Detail() == "no" ? "yes" : Detail())}; dropped {TestKit.Text(drops)}, expected {TestKit.Text(expected)}");
        }
    }
}
