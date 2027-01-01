// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: Apache-2.0
using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Text.Json;
using Plugin.Station1147;

namespace UnityEngine
{
    public static class JsonUtility
    {
        public static readonly JsonSerializerOptions Options=new JsonSerializerOptions{IncludeFields=true};
        public static T FromJson<T>(string value){return JsonSerializer.Deserialize<T>(value,Options);}
    }
    public struct Vector3 {
        public float x,y,z;
        public Vector3(float x,float y,float z) {this.x=x;this.y=y;this.z=z;}
        public static Vector3 zero {get{return new Vector3();}}
        public static Vector3 up {get{return new Vector3(0,1,0);}}
        public static Vector3 down {get{return new Vector3(0,-1,0);}}
        public static Vector3 operator +(Vector3 a,Vector3 b){return new Vector3(a.x+b.x,a.y+b.y,a.z+b.z);}
        public static Vector3 operator *(Vector3 a,float n){return new Vector3(a.x*n,a.y*n,a.z*n);}
    }
    public sealed class Transform {
        public Vector3 position;
        public Transform parent;
        public Vector3 TransformPoint(Vector3 offset){return position+offset;}
        public bool IsChildOf(Transform ancestor){return this==ancestor || parent==ancestor;}
    }
    public sealed class GameObject { public bool activeInHierarchy=true;public Transform transform=new Transform();public string name=""; }
    public sealed class Collider { public Transform transform; }
    public struct RaycastHit { public Collider collider;public Vector3 normal,point; }
    public enum QueryTriggerInteraction { Ignore }
    public enum FindObjectsSortMode { InstanceID }
    public static class Physics {
        public const int DefaultRaycastLayers=-1;
        public static bool Obstructed, CombinedFloor;
        public static bool Raycast(Vector3 from,Vector3 direction,out RaycastHit hit,float distance,int layers,QueryTriggerInteraction triggers){
            hit=new RaycastHit();
            foreach(var room in NetRoom.Current){
                var root=room.roomObj.transform;
                if(Math.Abs(root.position.x-from.x)>3)continue;
                hit=new RaycastHit{collider=new Collider{transform=CombinedFloor?new Transform():root},normal=Vector3.up,point=new Vector3(from.x,root.position.y,from.z)};
                return true;
            }
            return false;
        }
        public static bool CheckCapsule(Vector3 bottom,Vector3 top,float radius,int layers,QueryTriggerInteraction triggers){return Obstructed;}
    }
    public class Object
    {
        public static T FindFirstObjectByType<T>() where T : class { return AdminPanel.Current as T; }
        public static T[] FindObjectsByType<T>(FindObjectsSortMode sort) where T : class { return NetRoom.Current as T[] ?? new T[0]; }
    }
    public static class Debug
    {
        public static void LogWarning(string value) { }
    }
}
namespace Plugin.Station1147 {
    sealed class Info { internal const string Build="0.9.0"; } }
sealed class NetRoom
{
    public static NetRoom[] Current = new NetRoom[0];
    public string roomName;
    public UnityEngine.GameObject roomObj=new UnityEngine.GameObject();
    public int LocalId;
    public int GetInstanceID(){return LocalId;}
}
sealed class Player
{
    public long accountUID;
    public string accountName = "name";
    public string globalTag = "";
    public List<string> rights = new List<string>();
    public bool isAdmin, globalAdmin = false, godMode;
    public TestRole playerClass;
    public int Kicks, LocalId, Teleports;
    public NetRoom currentRoom;
    public NetRoom LastTeleportRoom;
    public UnityEngine.Vector3 LastTeleportPosition;
    public UnityEngine.Transform transform = new UnityEngine.Transform();
    public void Teleport(UnityEngine.Vector3 location,NetRoom room) { Teleports++;LastTeleportRoom=room;LastTeleportPosition=location; }
    public int GetInstanceID() { return LocalId; }
    public void KickMessage(string message) { Kicks++; }
}
sealed class TestRole
{
    public string Name;
    public string GetName(){return Name;}
    public string Team;
    public string GetTeamID(){return Team;}
}
static class Config
{
    public struct BanData { public long uid,unbanTime; public string reason,ip; public string[] did; }
    public static List<BanData> banData=new List<BanData>();
    public static string BanPath;
    public static bool FailWrite;
    public static int Writes;
    public static void UpdateBans()
    {
        if(FailWrite)throw new IOException();
        File.WriteAllText(BanPath,JsonSerializer.Serialize(banData,UnityEngine.JsonUtility.Options));
        Writes++;
    }
    public struct AdminData {public bool APAccess,useReservedSlot;public string tag;public List<string> rights;}
    public static readonly Dictionary<long,AdminData> adminsData=new Dictionary<long,AdminData>();
}
sealed class AdminPanel
{
    public static AdminPanel Current;
    public int Broadcasts, Warnings;
    public void ShowAdminMessage(string message, float seconds, Player player) { if (player != null) Warnings++; }
    public void ShowAdminMessage(string message, float seconds) { Broadcasts++; }
    public void AuthoriseUser(Player player) { }
}
static class TestLiveGame
{
    static void Ensure(bool condition, string scenario)
    {
        if (!condition) throw new Exception(scenario);
    }

    static List<LiveGame.Command> Commands(params LiveGame.Command[] commands)
    {
        return commands.ToList();
    }

    static LiveGame.Command Command(Guid boot, string kind, Guid target, long deadline)
    {
        return new LiveGame.Command { Id = Guid.NewGuid(), Boot = boot, Kind = kind, Target = target, Deadline = deadline, Message = "测试操作" };
    }
    static Guid Session(string output)
    {
        return Guid.Parse(output.Split('\n')[1].Split('\t')[2]);
    }

    static void TestNativeRelease(Guid boot,long until)
    {
        var first=new Config.BanData{uid=125,unbanTime=until,reason=new string('a',300)+"\told",ip="192.0.2.1",did=new[]{"device-test"}};
        var second=first;
        second.unbanTime++;
        var altered=first;
        altered.reason=new string('a',300)+"\tnew";
        var batch=Guid.NewGuid();
        NativeRelease Request()=>NativeRelease.Parse(batch.ToString(),boot+":125:"+until+":"+PanelAdmins.Digest(first.reason));
        Config.BanPath=Path.GetTempFileName();
        try{
            Config.banData.Add(first);
            Config.banData.Add(second);
            Config.UpdateBans();
            int before=Config.Writes;
            var live=new LiveGame(boot);
            var now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            live.ObserveNative(new List<Config.BanData>(),"-",now,true);
            live.ObserveNative(new List<Config.BanData>{first},"-",now,true);
            var sent=live.Collect(new Player[0],null,now);
            Ensure(sent.Contains(":"+PanelAdmins.Digest(first.reason))&&!sent.Contains(first.ip)&&!sent.Contains(first.did[0]),"full reason hash without addresses");
            Config.banData[0]=altered;
            Ensure(Request().Apply(Config.BanPath).EndsWith("\tconflict\n"),"full reason mismatch");
            Config.banData[0]=first;
            Config.banData.Add(first);
            Ensure(Request().Apply(Config.BanPath).EndsWith("\tconflict\n"),"ambiguous native rows");
            Config.banData.RemoveAt(2);
            var original=File.ReadAllText(Config.BanPath);
            File.WriteAllText(Config.BanPath,"[]");
            Ensure(Request().Apply(Config.BanPath).EndsWith("\tconflict\n") && File.ReadAllText(Config.BanPath)=="[]","external edit preserved");
            File.WriteAllText(Config.BanPath,original);
            Config.FailWrite=true;
            Ensure(Request().Apply(Config.BanPath).EndsWith("\tfailed\n") && Config.banData[0].unbanTime==until && Config.Writes==before,"restore on save failure");
            Config.FailWrite=false;
            var request=Request();
            var receipt=request.Apply(Config.BanPath);
            Ensure(receipt=="U\t"+batch+"\tremoved\n" && request.Apply(Config.BanPath)==receipt,"release acknowledgment replay");
            Ensure(Request().Apply(Config.BanPath).EndsWith("\tabsent\n") && Config.Writes==before+1,"already absent after restart");
            Ensure(Config.banData.Count==1 && Config.banData[0].unbanTime==until+1,"same UID, distinct FILETIME");
            Console.WriteLine("PASS: native release exact matching, conflict detection, persistence and idempotent replay.");
        }finally{File.Delete(Config.BanPath);}
    }

    static void Main()
    {
        var boot = Guid.NewGuid();
        var game = new LiveGame(boot);
        var player = new Player { accountUID = 123, LocalId = 1 };
        var roster = new[]{player};
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var native=new LiveGame(boot);
        var until=DateTimeOffset.FromUnixTimeSeconds(now+300).UtcDateTime.ToFileTimeUtc();
        TestNativeRelease(boot,until);
        var rows=new List<Config.BanData>{new Config.BanData{uid=11,unbanTime=until,reason="old"}};
        native.ObserveNative(rows,"-",now);
        rows.Add(new Config.BanData{uid=22,unbanTime=until,reason="测试\n封禁"});
        rows.Add(rows[1]);
        rows.Add(new Config.BanData{uid=33,unbanTime=until-3000000000L,reason="expired"});
        native.ObserveNative(rows,"-",now);
        native.ObserveNative(rows,"-",now);
        long sent;
        string frame=native.Collect(new Player[0],null,now,out sent);
        Ensure(sent==1 && frame.Contains("\tnative_ban\t22\t-\t-:"+until+":"+LiveGame.Encode("测试 封禁")), "new bans only");
        native.Confirm(sent);
        native.ObserveNative(rows,"-",now+1);
        Ensure(!native.Collect(new Player[0],null,now+1).Contains("native_ban"), "unchanged list");
        for(int i=0;i<60;i++)rows.Add(new Config.BanData{uid=1000+i,unbanTime=until,reason=new string('测',300)});
        native.ObserveNative(rows,"-",now+2);
        int total=0;
        while(true){
            var packet=native.Collect(new Player[0],null,now+2,out sent);
            if(sent==0)break;
            Ensure(packet.Substring(packet.IndexOf('\n')+1).Length<=12000,"event spool size");
            total+=packet.Split('\n').Count(x=>x.StartsWith("E\t"));
            native.Confirm(sent);
        }
        Ensure(total==60,"split packets retain all bans");
        var worlds=new LiveGame(boot);
        var firstSession=Session(worlds.Collect(roster,null,now));
        var oldKick=Command(boot,"kick",firstSession,now+20);
        worlds.EndWorld(now+1);
        var nextFrame=worlds.Collect(roster,Commands(oldKick),now+2);
        Ensure(Session(nextFrame)!=firstSession && player.Kicks==0 && nextFrame.Contains("target_left"),
            "old-world command reached the replacement world");
        Ensure(nextFrame.Contains("\tleave\t123\t") && nextFrame.Split(new[]{"\tjoin\t123\t"},StringSplitOptions.None).Length==3,
            "world replacement lost queued session edges");
        var session = Session(game.Collect(roster, null, now));
        var kick = Command(boot, "kick", session, now + 20);
        game.Collect(roster, Commands(kick), now);
        game.Collect(roster, Commands(kick), now + 1);
        Ensure(player.Kicks == 1, "repeat receipt cannot kick twice");

        var reconnected = new Player { accountUID = 123, LocalId = 1 };
        roster = new[]{reconnected};
        var stale = Command(boot, "kick", session, now + 20);
        Ensure(game.Collect(roster, Commands(stale), now + 2).Contains("target_left"), "old session was accepted");
        Ensure(reconnected.Kicks == 0, "reconnection kicked");
        session = Session(game.Collect(roster, null, now + 3));
        var protect = Command(boot, "kick", session, now + 20);
        reconnected.isAdmin = true;
        Ensure(game.Collect(roster, Commands(protect), now + 4).Contains("protected"), "administrator was exposed");
        var granted = Command(boot, "kick", session, now + 20);
        granted.ApplyGrant(new System.Collections.Generic.Dictionary<Guid,Guid>{{granted.Id,Guid.NewGuid()}});
        Ensure(!granted.NativeOverride, "different boot accepted");
        granted.ApplyGrant(new System.Collections.Generic.Dictionary<Guid,Guid>{{granted.Id,boot}});
        game.Collect(roster, Commands(granted), now + 4);
        game.Collect(roster, Commands(granted), now + 4);
        Ensure(reconnected.Kicks==1, "owner authorization must apply exactly once");

        AdminPanel.Current = new AdminPanel();
        game.Collect(roster, Commands(Command(boot,"broadcast",Guid.Empty,now-1),
            Command(Guid.NewGuid(),"broadcast",Guid.Empty,now+20)), now + 5);
        Ensure(AdminPanel.Current.Broadcasts == 0, "stale broadcast invoked");
        var broadcast = Command(boot, "broadcast", Guid.Empty, now + 20);
        game.Collect(roster, Commands(broadcast), now + 6);
        game.Collect(roster, Commands(broadcast), now + 7);
        Ensure(AdminPanel.Current.Broadcasts == 1, "broadcast should only be invoked once");
        game.Collect(roster, Commands(Command(boot,"warning",session,now+20)), now+8);
        Ensure(AdminPanel.Current.Warnings == 1, "targeted warning did not reach native entry point");
        AdminPanel.Current = null;
        Ensure(game.Collect(roster, Commands(Command(boot,"broadcast",Guid.Empty,now+20)), now+8).Contains("panel_unavailable"), "missing native panel failure not reported");
        var destination = new Player { accountUID=456, LocalId=2, currentRoom=new NetRoom() };
        var movement = new LiveGame(boot);
        var movementRoster = new[]{player,destination};
        string[] positions = movement.Collect(movementRoster,null,now).Split('\n');
        Ensure(positions[2].Split('\t').Length==5,"default roster must not depend on a network probe");
        var move = Command(boot,"teleport",Guid.Parse(positions[1].Split('\t')[2]),now+20);
        move.Destination = Guid.Parse(positions[2].Split('\t')[2]);
        movement.Collect(movementRoster,Commands(move),now+1);
        movement.Collect(movementRoster,Commands(move),now+2);
        Ensure(player.Teleports==1,"teleport must execute once for the current two sessions");
        var room = new NetRoom { roomName="LC_914", LocalId=73 };
        room.roomObj.transform.position=new UnityEngine.Vector3(17,4,23);
        NetRoom.Current=new[]{room};
        UnityEngine.Physics.CombinedFloor=true;
        long through;
        var mapWire=movement.Collect(movementRoster,null,now+3,out through,true);
        var landmark=mapWire.Split('\n').Single(row=>row.StartsWith("L\t")).Split('\t');
        Ensure(LiveGame.Decode(landmark[2]).Contains("SCP-914"),"live room must be labelled for the dropdown");
        var mapMove=Command(boot,"teleport_point",move.Target,now+20);
        mapMove.Destination=Guid.Parse(landmark[1]);
        movement.Collect(movementRoster,Commands(mapMove),now+4,out through,true);
        Ensure(player.Teleports==2 && player.LastTeleportRoom==room && player.LastTeleportPosition.x==17 &&
            player.LastTeleportPosition.y==4.25f,"named map destination must use the selected room and its validated floor");
        var blocked=Command(boot,"teleport_point",move.Target,now+20);
        blocked.Destination=mapMove.Destination;
        UnityEngine.Physics.Obstructed=true;
        Ensure(movement.Collect(movementRoster,Commands(blocked),now+5,out through,true).Contains("location_unavailable")&&
            player.Teleports==2,"blocked point cannot teleport");
        UnityEngine.Physics.Obstructed=false;
        NetRoom.Current=new NetRoom[0];
        room.roomObj.activeInHierarchy=false;
        var removed=Command(boot,"teleport_point",move.Target,now+20);
        removed.Destination=mapMove.Destination;
        Ensure(movement.Collect(movementRoster,Commands(removed),now+6,out through,true).Contains("location_unavailable")&&
            player.Teleports==2,"despawned point cannot teleport");
        var timeline = new LiveGame(Guid.NewGuid());
        long last;
        Ensure(timeline.Collect(new[] { player }, null, now, out last).Contains("\tjoin\t"), "join missing");
        Ensure(timeline.Collect(new[] { player }, null, now, out last).Contains("\tjoin\t"), "unconfirmed event was dropped");
        timeline.Confirm(last);
        Ensure(!timeline.Collect(new[] { player }, null, now).Contains("\tjoin\t"), "confirmed event still queued");
        timeline.Death(player.accountUID, 456);
        string summary = timeline.Collect(new Player[0], null, now + 2);
        Ensure(!summary.Contains("\tdeath\t123\t456") && summary.Contains("\tkill\t456\t123") && summary.Contains("\tleave\t"), "one kill event must cover both players");
        timeline.Observe("warhead","active",now);
        timeline.Observe("warhead","active",now+1);
        player.playerClass=new TestRole { Name="Spectator" };
        summary=timeline.Collect(new[] { player },null,now+2);
        Ensure(summary.Split('\n').Count(line=>line.StartsWith("E\t")&&line.EndsWith("\twarhead\t-\t-\tactive"))==1&&
            summary.Contains("S\twarhead\tactive")&&summary.Contains("\trole\t123\t-\t"+LiveGame.Encode("Spectator")),
            "current status, deduplicated transition and player role were not reported");
        player.playerClass.Team="team-A";
        player.currentRoom=room;
        player.isAdmin=true;
        player.godMode=true;
        timeline.Collect(new[]{player},null,now+3);
        player.currentRoom=new NetRoom {roomName="LC_Archive"};
        summary=timeline.Collect(new[]{player},null,now+4,out last);
        Ensure(summary.Split('\n').Count(line=>line.Contains("\tzone\t123\t-\tlight"))==1 &&
            summary.Contains("\tteam\t123\t-\t"+LiveGame.Encode("team-A")) &&
            summary.Contains("\tadmin\t123\t-\ton") && summary.Contains("\tinvulnerable\t123\t-\ton"),
            "team, regional transitions and native privileges must be recorded once");
        timeline.Confirm(last);
        player.isAdmin=false;
        player.godMode=false;
        player.currentRoom=new NetRoom {roomName="HC_049"};
        timeline.Death(123,456,player.currentRoom);
        summary=timeline.Collect(new[]{player},null,now+5);
        Ensure(summary.Contains("\tadmin\t123\t-\toff") && summary.Contains("\tinvulnerable\t123\t-\toff") &&
            summary.Contains("\tzone\t123\t-\theavy") &&
            summary.Contains("\tkill\t456\t123\t"+LiveGame.Encode("重收容区 · SCP-049")),
            "death room, region and removal of native privileges must be recorded");
        string custom="<color=#33FFFF>[合作伙伴</color><color=#FFFF00>可乐</color>";
        string title=LiveGame.Encode(custom);
        var grant=IdentityPolicy.Decode((now+30).ToString(),LiveGame.Encode("123\tbankick,teleport\t"+title+"\n"));
        grant.Apply(player,now);
        Ensure(player.isAdmin && !player.globalAdmin && player.rights.SequenceEqual(new[]{"bankick","teleport"}) && player.globalTag==custom,
            "personal appearance must retain current group permissions");
        grant.Apply(player,now+31);
        Ensure(!player.isAdmin && player.rights.Count==0 && player.globalTag==custom,"expired lease must revoke rights while preserving personal title");
        IdentityPolicy.Decode((now+30).ToString(),LiveGame.Encode("123\t\t"+title+"\n")).Apply(player,now);
        Ensure(!player.isAdmin && player.rights.Count==0 && player.globalTag==custom,"removed group must leave zero authority");
        var authority = new HashSet<long>();
        var linked = IdentityPolicy.Decode((now+30).ToString(),LiveGame.Encode("123\tteleport\t"+title+"\t1\t1\n"));
        linked.ApplyNative(authority,now);
        linked.Apply(player,now);
        Ensure(player.isAdmin && player.rights.SequenceEqual(new[]{"teleport"}) &&
            Config.adminsData[123].APAccess && Config.adminsData[123].useReservedSlot &&
            Config.adminsData[123].rights.SequenceEqual(player.rights),"linked UID receives only the shared native permission");
        var revoked = IdentityPolicy.Decode((now+30).ToString(),LiveGame.Encode("123\t\t"+title+"\t0\t0\n"));
        revoked.ApplyNative(authority,now);
        revoked.Apply(player,now);
        Ensure(!player.isAdmin && player.rights.Count==0 && player.globalTag==custom &&
            !Config.adminsData[123].APAccess && !Config.adminsData[123].useReservedSlot &&
            Config.adminsData[123].rights.Count==0 && Config.adminsData[123].tag==custom,"revocation must reach both existing and reconnecting users");
        linked.ApplyNative(authority,now);
        linked.ApplyNative(authority,now+31);
        Ensure(!Config.adminsData[123].APAccess && !Config.adminsData[123].useReservedSlot &&
            Config.adminsData[123].rights.Count==0 && Config.adminsData[123].tag==custom,"lease expiry must clear native reservation");
        linked.ApplyNative(authority,now);
        linked.Apply(player,now);
        linked.Apply(reconnected,now);
        var localOnly=new Player{accountUID=777,isAdmin=true,globalTag="local",rights=new List<string>{"other"}};
        var withoutUid=IdentityPolicy.Decode((now+30).ToString(),LiveGame.Encode("456\tteleport\t"+title+"\t1\t0\n"));
        var withdrawn=withoutUid.ApplyNative(authority,now);
        foreach(var current in new[]{player,reconnected,localOnly,destination}) withoutUid.Apply(current,now,withdrawn);
        Ensure(!player.isAdmin && !reconnected.isAdmin && player.rights.Count==0 && reconnected.rights.Count==0 &&
            player.globalTag=="" && !Config.adminsData.ContainsKey(123),"removed UID retained session permissions");
        Ensure(localOnly.isAdmin && localOnly.globalTag=="local" && localOnly.rights.SequenceEqual(new[]{"other"}) &&
            destination.isAdmin,"withdrawal affected unrelated local or managed players");
        withdrawn=IdentityPolicy.Empty.ApplyNative(authority,now);
        IdentityPolicy.Empty.Apply(destination,now,withdrawn);
        Ensure(!destination.isAdmin && destination.rights.Count==0 && !Config.adminsData.ContainsKey(456),"empty policy retained rights");
        Ensure(IdentityPolicy.Empty.ApplyNative(authority,now)==null,"withdrawal repeated");
        Console.WriteLine("PASS: removed UID, parallel sessions, empty policy and independent native administrator with API stubs.");
        Console.WriteLine("PASS: V2 linked UID permissions, slot, in-session revocation and lease expiry with API stubs.");
        Console.WriteLine("PASS: Classified command logic with API stubs, repeat safety, stale boot, reconnected target, admin protection and missing panel.");
    }
}





