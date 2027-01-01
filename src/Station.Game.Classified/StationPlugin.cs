// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: Apache-2.0
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;
using Akequ.Plugins;

[assembly: System.Reflection.AssemblyVersion("0.9.19.0")]
[assembly: System.Reflection.AssemblyFileVersion("0.9.19.0")]

namespace Plugin.Station1147
{
    public sealed class Info : PluginInfo
    {
        public override string Name { get { return "Station Governance"; } }
        internal const string PluginId = "com.cnkd.station";
        public override string Id { get { return PluginId; } }
        internal const string Build = "0.9.19";
        public override string Version { get { return Build; } }
        public override ushort BundleVersion { get { return 1; } }
    }

    public sealed class Initializator : PluginInitializator
    {
        public override void InitClient() { }
        public override void InitServer() { GameSession.Start(); }
    }

    internal sealed partial class GameSession
    {
        static GameSession active;
        bool Active { get { return ReferenceEquals(active,this) && host != null; } }
        sealed class Entry
        {
            public long Expiry;
            public string Reason;
        }

        readonly Guid boot = Guid.NewGuid();
        sealed class Frame
        {
            public string Digest;
            public Dictionary<long,List<Entry>> Bans;
            public List<LiveGame.Command> Commands;
            public IdentityPolicy Identity;
            public bool MapLocations;
            public string NativeScope;
            public bool ReleaseSupported;
            public NativeRelease Release;
        }
        Frame frame;
        string bridge;
        string banPath;
        long latestSent;
        long nextPacket;
        RoundManager host;
        CoroutineHandler bootstrap;
        LiveGame live;

        internal static void Start()
        {
            var next = UnityEngine.Object.FindFirstObjectByType<CoroutineHandler>();
            if (next == null)
            {
                active = null;
                Debug.LogError("[Station] Game coroutine host unavailable.");
                return;
            }
            if (active != null && (active.bootstrap == next || active.Active)) return;
            active = new GameSession { bootstrap = next };
            active.Begin();
        }

        void Begin()
        {
            string root = Directory.GetParent(Application.dataPath).FullName;
            if (!File.Exists(Path.Combine(root, "admins.ini")) || !File.Exists(Path.Combine(root, "bans.ini")))
                Debug.LogWarning("[Station] Native administration files missing at the game root.");
            bridge = Path.Combine(root, "StationBridge");
            banPath = Path.Combine(root, "bans.ini");
            live = new LiveGame(boot);
            Debug.Log("[Station] Classified plugin " + Info.PluginId + " v" + Info.Build + " initialized. Waiting for node policy and game world.");
            string direct=Path.Combine(root,"Station","direct.txt");
            string marker=Path.Combine(root,"Station","mode.txt");
            cloud = File.Exists(marker) ? File.ReadAllText(marker).Trim()=="mcsm" : File.Exists(direct);
            bootstrap.StartCoroutine(Attach(direct));
        }

        // The global handler outlives the plugin at map unload. Finish its iterator
        // before play and let the current round own every long-lived coroutine.
        IEnumerator Attach(string direct)
        {
            yield return null;
            while (ReferenceEquals(active,this) && bootstrap != null)
            {
                var round = UnityEngine.Object.FindFirstObjectByType<RoundManager>();
                if (round != null)
                {
                    host = round;
                    bootstrap = null;
                    if (cloud) host.StartCoroutine(Direct(direct));
                    host.StartCoroutine(ApplyPolicy());
                    yield break;
                }
                // Keep launch diagnostics available to the supervisor during DNS stalls.
                if (!cloud) ReportStarting();
                yield return new WaitForSecondsRealtime(2);
            }
        }

        void ReportStarting()
        {
            try
            {
                ReadBridge();
                if (frame == null) return;
                long now = (DateTime.UtcNow.Ticks - 621355968000000000L) / 10000000L;
                live.Observe("round","unavailable",now);
                long through;
                string telemetry = live.Collect(Array.Empty<Player>(),null,now,out through,false);
                WriteBridge(frame.Digest, telemetry, through);
            }
            catch (Exception e) { Debug.LogWarning("[Station] Launch report: " + e.GetType().Name); }
        }

        IEnumerator ApplyPolicy()
        {
            var notified = new Dictionary<long, DateTime>();
            var managed = new HashSet<long>();
            HashSet<long> pendingRemoval = null;
            bool failed = false;
            int waiting = 0;

            yield return null;
            bool hooked=false;
            bool nativeFailed=false;
            NativeRelease previousRelease=null;
            while (Active)
            {
                if(!cloud)ReadBridge();
                var current = frame;
                if (current == null)
                {
                    if (++waiting == 10)
                        Debug.LogWarning(cloud?"[Station] Direct connection pending. Check center URL and panel egress.":"[Station] No node policy yet. Check Station.Node.exe and its GameRoot.");
                }
                else try
                {
                    long now = ((DateTime.UtcNow.Ticks - 621355968000000000L) / 10000000L);
                    if (ObserveGame(now))
                    {
                        notified.Clear();
                        pendingData = null;
                    }
                    if (worldReady && !hooked)
                    {
                        hooked=true;
                        HookManager.AddAfterHook(host.gameObject, "onPlayerDeath", OnDeath);
                    }
                    string releaseReceipt=null;
                    if (worldReady && current.ReleaseSupported && current.Release!=null && current.Release.Boot==boot)
                    {
                        if (previousRelease==null || previousRelease.Id!=current.Release.Id)
                            previousRelease=current.Release;
                        releaseReceipt=previousRelease.Apply(banPath);
                    }
                    if (worldReady && current.NativeScope != null)
                    {
                        try { live.ObserveNative(Config.banData, current.NativeScope, now, current.ReleaseSupported); nativeFailed=false; }
                        catch (Exception e)
                        {
                            if (!nativeFailed) Debug.LogWarning("[Station] Native ban observation unavailable: "+e.GetType().Name);
                            nativeFailed=true;
                        }
                    }
                    var policy = current.Identity ?? IdentityPolicy.Empty;
                    var withdrawn = worldReady ? policy.ApplyNative(managed,now) : null;
                    if (pendingRemoval == null) pendingRemoval = withdrawn;
                    else if (withdrawn != null) pendingRemoval.UnionWith(withdrawn);
                    var present = new HashSet<long>();
                    var players = worldReady ? UnityEngine.Object.FindObjectsByType<Player>(FindObjectsSortMode.None) : Array.Empty<Player>();
                    foreach (var player in players)
                    {
                        if (player == null) continue;
                        long uid = player.accountUID;
                        if (uid <= 0) continue;
                        present.Add(uid);
                        policy.Apply(player,now,pendingRemoval);
                        List<Entry> entries;
                        if (!current.Bans.TryGetValue(uid, out entries)) { notified.Remove(uid); continue; }
                        foreach (var entry in entries)
                        {
                            if (entry.Expiry != 0 && entry.Expiry <= now) continue;
                            DateTime last;
                            if (notified.TryGetValue(uid, out last) && (DateTime.UtcNow - last).TotalSeconds < 5) break;
                            player.KickMessage(entry.Reason);
                            notified[uid] = DateTime.UtcNow;
                            break;
                        }
                    }
                    if (worldReady) pendingRemoval = null;
                    foreach (long uid in new List<long>(notified.Keys))
                        if (!present.Contains(uid)) notified.Remove(uid);
                    long through;
                    string telemetry = live.Collect(players,worldReady ? current.Commands : null,now,out through,worldReady && current.MapLocations);
                    if (releaseReceipt!=null) telemetry+=releaseReceipt;
                    if(cloud){
                        pendingDigest=current.Digest;
                        pendingData=telemetry;
                        pendingThrough=through;
                    }else WriteBridge(current.Digest, telemetry, through);
                    if (failed) Debug.Log("[Station] Game thread sync recovered.");
                    failed = false;
                }
                catch (Exception e)
                {
                    if (!failed) Debug.LogWarning("[Station] Game thread sync interrupted, retrying: " + e.GetType().Name);
                    failed = true;
                }
                yield return new WaitForSecondsRealtime(2);
            }
        }

        bool worldReady;
        int worldId;
        int waitingForWorld;

        bool ObserveGame(long now)
        {
            var round=host;
            int id=round==null ? 0 : round.GetInstanceID();
            // The old and new managers can both fall between two polls, with no null frame.
            bool changed=worldReady && (round==null || id!=worldId);
            if (changed)
            {
                worldReady=false;
                live.EndWorld(now);
                Debug.Log("[Station] Previous game world released.");
            }
            if (round != null && !worldReady)
            {
                worldId=id;
                worldReady = true;
                waitingForWorld = 0;
                Debug.Log("[Station] Game round manager available.");
            }
            if (round == null)
            {
                worldReady = false;
                if (++waitingForWorld == 15)
                    Debug.LogWarning("[Station] Policy loaded but game world not ready. Check server startup, plugin IDs and master server connection.");
            }
            live.Observe("round",round==null?"unavailable":round.isStarted()?"started":"waiting",now);
            if(!worldReady){
                live.Observe("warhead","unavailable",now);
                live.Observe("decontamination","unavailable",now);
                live.Observe("power","unavailable",now);
                return changed;
            }
            var warhead=UnityEngine.Object.FindFirstObjectByType<AlphaWarhead>();
            live.Observe("warhead",warhead==null?"unavailable":warhead.GetStatus().ToString().ToLowerInvariant(),now);
            var decontamination=UnityEngine.Object.FindFirstObjectByType<LCZDecontamination>();
            live.Observe("decontamination",decontamination==null?"unavailable":decontamination.GetStatus().ToString().ToLowerInvariant(),now);
            var power=UnityEngine.Object.FindFirstObjectByType<OverchargeManager>();
            live.Observe("power",power==null?"unavailable":OverchargeManager.GetActiveGenerators().ToString(CultureInfo.InvariantCulture),now);
            return changed;
        }

        void OnDeath(object[] args)
        {
            if (!Active || !worldReady || args == null || args.Length < 2) return;
            try
            {
                var victim = args[0] as Player;
                var damage = args[1] as DamageHandler;
                if (victim == null) return;
                long killer = damage == null || damage.killer == null ? 0 : damage.killer.accountUID;
                live.Death(victim.accountUID, killer, victim.currentRoom);
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Station] Death record skipped: " + e.GetType().Name);
            }
        }

        void ReadBridge()
        {
            try
            {
                if (!Directory.Exists(bridge)) return;
                string confirmed = Path.Combine(bridge, "confirmed.txt");
                if (File.Exists(confirmed))
                {
                    string[] ack = File.ReadAllText(confirmed).Trim().Split(' ');
                    long through;
                    if (ack.Length == 2 && ack[0] == boot.ToString("D") &&
                        long.TryParse(ack[1], out through) && through > 0 && through <= latestSent) live.Confirm(through);
                }
                string input = Path.Combine(bridge, "policy.txt");
                if (!File.Exists(input)) return;
                string payload = File.ReadAllText(input);
                if (payload == null || payload.Length > 4194304) return;
                int line = payload.IndexOf('\n');
                if(line != 64 || !payload.EndsWith("\nstation-file-end\n", StringComparison.Ordinal)) return;
                string digest = payload.Substring(0,line);
                string data = payload.Substring(line+1,payload.Length-line-1-"station-file-end\n".Length);
                if (frame == null || frame.Digest != digest)
                {
                    bool initial = frame == null;
                    frame = Parse(data);
                    frame.Digest = digest;
                    if (initial) Debug.Log("[Station] Node policy loaded. Game readiness is checked separately.");
                }
            }
            catch (Exception e) { Debug.LogWarning("[Station] Bridge read: " + e.GetType().Name); }
        }

        void WriteBridge(string digest, string data, long through)
        {
            try
            {
                if (!Directory.Exists(bridge)) return;
                ++nextPacket;
                if (through > latestSent) latestSent = through;
                string output = Path.Combine(bridge, "receipt.txt");
                string receipt = boot.ToString("D")+" "+digest+" "+through.ToString(CultureInfo.InvariantCulture)+" "+
                    nextPacket.ToString(CultureInfo.InvariantCulture)+" "+LiveGame.Encode(data)+"\nstation-file-end\n";
                File.WriteAllText(output,receipt);
            }
            catch (Exception e) { Debug.LogWarning("[Station] Bridge write: " + e.GetType().Name); }
        }

        static Frame Parse(string payload)
        {
            string[] lines = payload.Split('\n');
            if (lines[0] != "station-policy-v1") throw new ArgumentException("Unrecognized game bridge payload");
            var result = new Dictionary<long, List<Entry>>();
            var commands = new List<LiveGame.Command>();
            var overrides = new Dictionary<Guid,Guid>();
            IdentityPolicy identities=null;
            bool mapLocations=false;
            string nativeScope=null;
            bool releaseSupported=false;
            NativeRelease release=null;
            for (int i = 1; i < lines.Length; i++)
            {
                if (lines[i].Length == 0) continue;
                string[] fields = lines[i].Split('\t');
                if (fields[0] == "C") { commands.Add(LiveGame.Command.Parse(fields)); continue; }
                if (fields.Length != 4) throw new ArgumentException("Unrecognized game bridge payload");
                if (fields[0] == "Q") {
                    if(fields[1]=="station-identity-v1")identities=IdentityPolicy.Decode(fields[2],fields[3]);
                    if(fields[1]=="station-identity-v2")identities=IdentityPolicy.Decode(fields[2],fields[3]);
                    if(fields[1]=="station-map-v1")mapLocations=true;
                    if(fields[1]=="station-native-bans-v1"){nativeScope=fields[2];releaseSupported=fields[3]=="release-v1";}
                    if(fields[1]=="station-native-release-v1")release=NativeRelease.Parse(fields[2],fields[3]);
                    if(fields[1]=="station-admin-action-v1")overrides.Add(Guid.Parse(fields[2]),Guid.Parse(fields[3]));
                    continue;
                }
                string identity = Encoding.UTF8.GetString(Convert.FromBase64String(fields[0]));
                const string suffix = "@classified";
                long uid;
                if (!identity.EndsWith(suffix, StringComparison.Ordinal) ||
                    !long.TryParse(identity.Substring(0, identity.Length - suffix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out uid) ||
                    uid <= 0) continue;
                List<Entry> entries;
                if (!result.TryGetValue(uid, out entries))
                {
                    entries = new List<Entry>();
                    result.Add(uid, entries);
                }
                entries.Add(new Entry
                {
                    Expiry = long.Parse(fields[1], CultureInfo.InvariantCulture),
                    Reason = Encoding.UTF8.GetString(Convert.FromBase64String(fields[2]))
                });
            }
            foreach(var command in commands)command.ApplyGrant(overrides);
            return new Frame { Bans=result, Commands=commands,Identity=identities,MapLocations=mapLocations,
                NativeScope=nativeScope,ReleaseSupported=releaseSupported,Release=release };
        }
    }
}






