// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: Apache-2.0
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

namespace Plugin.Station1147
{
    sealed class LiveGame
    {
        sealed class Member
        {
            public Guid Session;
            public long Uid;
            public Player Player;
            public string Role;
            public string Team;
            public string Zone;
            public bool Admin;
            public bool Invulnerable;
        }

        sealed class Result
        {
            public long Expires;
            public string Status;
        }

        internal sealed class Command
        {
            public Guid Id;
            public Guid Boot;
            public Guid Target;
            public Guid Destination;
            public string Kind;
            public long Deadline;
            public string Message;
            public bool NativeOverride { get; private set; }

            public void ApplyGrant(Dictionary<Guid,Guid> grants)
            {
                Guid grantedBoot;
                NativeOverride = (Kind=="kick" || Kind=="teleport" || Kind=="teleport_point") &&
                    Id!=Guid.Empty && Boot!=Guid.Empty && grants.TryGetValue(Id,out grantedBoot) && grantedBoot==Boot;
            }

            public static Command Parse(string[] fields)
            {
                if (fields.Length < 7 || (fields[3] == "teleport" || fields[3] == "teleport_point" ? fields.Length != 8 :
                    fields.Length != 7 || (fields[3] != "broadcast" && fields[3] != "kick" && fields[3] != "warning")))
                    throw new ArgumentException("Unrecognized game bridge payload");
                return new Command
                {
                    Id = Guid.Parse(fields[1]),
                    Boot = Guid.Parse(fields[2]),
                    Kind = fields[3],
                    Target = fields[4] == "-" ? Guid.Empty : Guid.Parse(fields[4]),
                    Deadline = long.Parse(fields[5], CultureInfo.InvariantCulture),
                    Message = Decode(fields[6]),
                    Destination = fields.Length == 8 ? Guid.Parse(fields[7]) : Guid.Empty
                };
            }
        }

        readonly Guid boot;
        readonly Dictionary<int, Member> connected = new Dictionary<int, Member>();
        readonly Dictionary<Guid, Result> processed = new Dictionary<Guid, Result>();
        readonly MapLocations map = new MapLocations();
        sealed class GameEvent
        {
            public long Id, At, Player, Other;
            public string Kind;
            public string State;
        }

        readonly Queue<GameEvent> events = new Queue<GameEvent>();
        long ordinal, dropped;
        long tick;
        readonly Dictionary<string,string> observed = new Dictionary<string,string>();

        public LiveGame(Guid bootId) { boot = bootId; }

        public void EndWorld(long now)
        {
            foreach (var member in connected.Values) Remember("leave", member.Uid, 0, now);
            connected.Clear();
            observed.Clear();
            map.Reset();
            // The boot and its sequence continue. Retain unacknowledged events and command receipts.
        }

        public string Collect(Player[] players, List<Command> commands, long now)
        {
            long last;
            return Collect(players, commands, now, out last);
        }

        public string Collect(Player[] players, List<Command> commands, long now, out long last, bool includeMap = false)
        {
            var members = new Dictionary<Guid, Member>();
            var active = new HashSet<int>();
            foreach (Player player in players)
            {
                if (player == null || player.accountUID <= 0) continue;
                int id = player.GetInstanceID();
                active.Add(id);
                Member member;
                if (!connected.TryGetValue(id, out member) || member.Player != player || member.Uid != player.accountUID)
                {
                    if (member != null) Remember("leave", member.Uid, 0, now);
                    member = new Member { Session = Guid.NewGuid(), Uid = player.accountUID, Player = player };
                    connected[id] = member;
                    Remember("join", member.Uid, 0, now);
                }
                ObserveMember(member, now);
                members.Add(member.Session, member);
            }
            foreach (int id in new List<int>(connected.Keys))
                if (!active.Contains(id))
                {
                    Remember("leave", connected[id].Uid, 0, now);
                    connected.Remove(id);
                }

            foreach (Guid id in new List<Guid>(processed.Keys))
                if (processed[id].Expires < now) processed.Remove(id);

            if (includeMap) map.Refresh(now);
            if (commands != null)
            {
                foreach (Command command in commands)
                {
                    if (command.Boot != boot || command.Deadline <= now || command.Deadline > now + 35 ||
                        processed.ContainsKey(command.Id)) continue;
                    processed.Add(command.Id, new Result { Expires = now + 75, Status = "failed" });
                    processed[command.Id].Status = Invoke(command, members);
                }
            }

            var output = new StringBuilder("station-live-v1\t");
            output.Append((++tick).ToString(CultureInfo.InvariantCulture)).Append('\t').Append(now.ToString(CultureInfo.InvariantCulture));
            var eventsText = new StringBuilder();
            last = 0;
            lock (events)
            {
                while (events.Count > 0 && events.Peek().At < now - 7200)
                {
                    events.Dequeue();
                    dropped++;
                }
                output.Append('\t').Append(dropped.ToString(CultureInfo.InvariantCulture)).Append('\t').Append(Info.Build).Append('\n');
                int eventCount = 0;
                foreach (var item in events)
                {
                    if (++eventCount > 64 || item.At > now) break;
                    int before = eventsText.Length;
                    eventsText.Append("E\t").Append(item.Id.ToString(CultureInfo.InvariantCulture)).Append('\t').Append(item.At.ToString(CultureInfo.InvariantCulture)).Append('\t').Append(item.Kind)
                        .Append('\t').Append(item.Player > 0 ? item.Player.ToString(CultureInfo.InvariantCulture) : "-").Append('\t')
                        .Append(item.Other > 0 ? item.Other.ToString(CultureInfo.InvariantCulture) : "-");
                    if (item.State != null) eventsText.Append('\t').Append(item.State);
                    eventsText.Append('\n');
                    // The supervisor spools complete event lines in batches of at most 12000 characters.
                    if (eventsText.Length > 12000) { eventsText.Length = before; break; }
                    last = item.Id;
                }
            }
            int count = 0;
            foreach (var member in members.Values)
            {
                if (++count > 256) break;
                string name = Clip(member.Player.accountName, 80, 64);
                output.Append("P\t").Append(member.Uid.ToString(CultureInfo.InvariantCulture)).Append('\t').Append(member.Session.ToString("D")).Append('\t')
                    .Append(Protected(member.Player) ? '1' : '0').Append('\t').Append(Encode(name));
                if (includeMap) output.Append('\t').Append(Encode(Clip(MapLocations.Name(member.Player.currentRoom), 48, 36)));
                output.Append('\n');
            }
            if (includeMap) map.WriteTo(output);
            foreach(var item in observed)output.Append("S\t").Append(item.Key).Append('\t').Append(item.Value).Append('\n');
            count = 0;
            foreach (var receipt in processed)
            {
                if (++count > 64) break;
                output.Append("D\t").Append(receipt.Key.ToString("D")).Append('\t').Append(receipt.Value.Status).Append('\n');
            }
            return output.ToString() + eventsText.ToString();
        }

        static string EventText(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            string value = Clip(text.Trim(), 48, 48);
            foreach (char ch in value)
                if (char.IsControl(ch)) return null;
            return value;
        }

        void ObserveMember(Member member, long now)
        {
            var player = member.Player;
            if (player.playerClass != null)
            {
                var role = EventText(player.playerClass.GetName());
                var team = EventText(player.playerClass.GetTeamID());
                if (role != null && role != member.Role)
                {
                    member.Role = role;
                    Remember("role", member.Uid, 0, now, Encode(role));
                }
                if (team != null && team != member.Team)
                {
                    member.Team = team;
                    Remember("team", member.Uid, 0, now, Encode(team));
                }
            }

            string zone = MapLocations.Zone(player.currentRoom);
            if (zone != null && zone != member.Zone)
            {
                member.Zone = zone;
                Remember("zone", member.Uid, 0, now, zone);
            }
            bool admin = Protected(player);
            if (admin != member.Admin)
            {
                member.Admin = admin;
                Remember("admin", member.Uid, 0, now, admin ? "on" : "off");
            }
            if (player.godMode != member.Invulnerable)
            {
                member.Invulnerable = player.godMode;
                Remember("invulnerable", member.Uid, 0, now, member.Invulnerable ? "on" : "off");
            }
        }

        public void Death(long victim, long killer, NetRoom room = null)
        {
            long now = ((DateTime.UtcNow.Ticks - 621355968000000000L) / 10000000L);
            if(victim<=0)return;
            var location = EventText(MapLocations.Name(room));
            var state = location == null ? null : Encode(location);
            if(killer>0&&killer!=victim)Remember("kill",killer,victim,now,state);
            else Remember("death",victim,killer==victim?victim:0,now,state);
        }

        public void Observe(string kind,string state,long now)
        {
            string previous;
            if(observed.TryGetValue(kind,out previous)&&previous==state)return;
            observed[kind]=state;
            Remember(kind,0,0,now,state);
        }

        // Poll only the public game list on the existing round coroutine. Do not retain
        // BanData objects (they also carry device and address information).
        Dictionary<long,long> nativeBans;
        Dictionary<long,long> nextBans = new Dictionary<long,long>();
        public void ObserveNative(List<Config.BanData> rows, string scope, long now, bool releaseSupported=false)
        {
            if (rows == null) return;
            nextBans.Clear();
            foreach (var row in rows)
            {
                if (row.uid <= 0 || row.unbanTime < 125911584000000000L || row.unbanTime > 2650467743999999999L) continue;
                if ((row.unbanTime - 116444736000000000L) / 10000000L <= now) continue;
                long until;
                if (!nextBans.TryGetValue(row.uid,out until) || row.unbanTime > until)
                    nextBans[row.uid]=row.unbanTime;
            }
            if (nativeBans != null)
            {
                foreach (var row in rows)
                {
                    long until, prior;
                    if (!nextBans.TryGetValue(row.uid,out until) || until != row.unbanTime ||
                        (nativeBans.TryGetValue(row.uid,out prior) && prior >= until)) continue;
                    var reason = new StringBuilder();
                    foreach (char ch in Clip(row.reason, 300, 900))
                        reason.Append(char.IsControl(ch) ? ' ' : ch);
                    // Display text is clipped and normalized. Match releases on the original reason.
                    var fingerprint=releaseSupported ? ":"+PanelAdmins.Digest(row.reason ?? "") : "";
                    Remember("native_ban",row.uid,0,now,scope+":"+until.ToString(CultureInfo.InvariantCulture)+":"+Encode(reason.ToString().Trim())+fingerprint);
                    nativeBans[row.uid]=until;
                }
            }
            var scratch=nativeBans;
            nativeBans=nextBans;
            nextBans=scratch ?? new Dictionary<long,long>();
        }

        public void Confirm(long through)
        {
            lock (events)
                while (events.Count > 0 && events.Peek().Id <= through) events.Dequeue();
        }

        void Remember(string kind, long player, long other, long at, string state = null)
        {
            if (player <= 0 && state == null) return;
            lock (events)
            {
                if (events.Count >= 2048)
                {
                    events.Dequeue();
                    dropped++;
                }
                events.Enqueue(new GameEvent { Id = ++ordinal, At = at, Kind = kind, Player = player, Other = other, State=state });
            }
        }

        string Invoke(Command command, Dictionary<Guid, Member> players)
        {
            bool warning = command.Kind == "warning";
            if (command.Message.Length < 1 || command.Message.Length > (warning ? 400 : 180)) return "failed";
            foreach (char ch in command.Message)
                if ((char.IsControl(ch) && (!warning || ch != '\n')) || ch == '<' || ch == '>') return "failed";
            try
            {
                if (command.Kind == "broadcast")
                {
                    var panel = UnityEngine.Object.FindFirstObjectByType<global::AdminPanel>();
                    if (panel == null) return "panel_unavailable";
                    panel.ShowAdminMessage(command.Message, 8f);
                }
                else
                {
                    Member target;
                    if (!players.TryGetValue(command.Target, out target) || target.Player == null ||
                        target.Player.accountUID != target.Uid) return "target_left";
                    if (command.Kind == "warning")
                    {
                        var panel = UnityEngine.Object.FindFirstObjectByType<global::AdminPanel>();
                        if (panel == null) return "panel_unavailable";
                        panel.ShowAdminMessage(command.Message, 8f, target.Player);
                    }
                    else
                    {
                        if (Protected(target.Player)&&!command.NativeOverride) return "protected";
                        if (command.Kind == "teleport") return Teleport(command, players, target);
                        if (command.Kind == "teleport_point") return map.Teleport(command.Destination, target.Player);
                        target.Player.KickMessage(command.Message);
                    }
                }
                return "invoked";
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Station] Native action failed: " + e.GetType().Name);
                return "failed";
            }
        }

        static string Teleport(Command command, Dictionary<Guid,Member> players, Member target)
        {
            Member destination;
            if (!players.TryGetValue(command.Destination, out destination) || destination.Player == null ||
                destination.Player.accountUID != destination.Uid || ReferenceEquals(target, destination)) return "target_left";
            if (Protected(destination.Player)&&!command.NativeOverride) return "protected";
            var room = destination.Player.currentRoom;
            if(room == null) return "location_unavailable";
            Vector3 location = destination.Player.transform.position;
            if(float.IsInfinity(location.x)||float.IsInfinity(location.y)||float.IsInfinity(location.z)||
                float.IsNaN(location.x)||float.IsNaN(location.y)||float.IsNaN(location.z)) return "location_unavailable";
            target.Player.Teleport(location, room);
            return "invoked";
        }
        static bool Protected(Player player) { return player.isAdmin || player.globalAdmin; }
        internal static string Clip(string text, int chars, int bytes)
        {
            text = text ?? "";
            var end = Math.Min(chars, text.Length);
            if (end == text.Length && Encoding.UTF8.GetByteCount(text) <= bytes) return text;
            while (end > 0 && Encoding.UTF8.GetByteCount(text.Substring(0, end)) > bytes) end--;
            if (end > 0 && char.IsHighSurrogate(text[end - 1])) end--;
            return text.Substring(0, end);
        }
        internal static string Encode(string value) { return Convert.ToBase64String(Encoding.UTF8.GetBytes(value)); }
        internal static string Decode(string value) { return new UTF8Encoding(false, true).GetString(Convert.FromBase64String(value)); }
    }
}




