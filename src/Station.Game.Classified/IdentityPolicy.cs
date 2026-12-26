// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: Apache-2.0
using System;
using System.Collections.Generic;
using System.Globalization;

namespace Plugin.Station1147
{
    sealed class IdentityPolicy
    {
        sealed class Assignment
        {
            public string Title;
            public string[] Rights;
            public bool Panel;
            public bool Reserved;
        }

        readonly long deadline;
        public static readonly IdentityPolicy Empty=new IdentityPolicy(0);
        readonly Dictionary<long,Assignment> members=new Dictionary<long,Assignment>();
        IdentityPolicy(long expires) { deadline=expires; }

        public static IdentityPolicy Decode(string end,string encoded)
        {
            long expires=long.Parse(end,CultureInfo.InvariantCulture);
            var policy=new IdentityPolicy(expires);
            foreach(string line in LiveGame.Decode(encoded).Split('\n'))
            {
                if(line.Length==0)continue;
                string[] parts=line.Split('\t');
                if(parts.Length!=3&&parts.Length!=5)throw new ArgumentException("Invalid identity policy");
                long uid=long.Parse(parts[0],CultureInfo.InvariantCulture);
                if(uid<=0)throw new ArgumentException("Invalid identity UID");
                string[] rights=parts[1]==""?new string[0]:parts[1].Split(',');
                bool all=rights.Length==1&&rights[0]=="all";
                if(all)rights=new[] {"giveitem","forceclass","teleport","bankick","other"};
                if(parts.Length==5&&(parts[3]!="0"&&parts[3]!="1"||parts[4]!="0"&&parts[4]!="1"))
                    throw new ArgumentException("Invalid identity policy flags");
                policy.members.Add(uid,new Assignment { Title=LiveGame.Decode(parts[2]),Rights=rights,
                    Panel=parts.Length==3?rights.Length>0:parts[3]=="1", Reserved=parts.Length==5&&parts[4]=="1" });
            }
            return policy;
        }

        bool Fresh(long now) { return deadline>now&&deadline<=now+65; }

        public HashSet<long> ApplyNative(HashSet<long> managed,long now)
        {
            var config=Config.adminsData;
            bool fresh=Fresh(now);
            HashSet<long> withdrawn=null;
            foreach(long uid in managed)
                if(!members.ContainsKey(uid))
                {
                    config.Remove(uid);
                    if(withdrawn==null)withdrawn=new HashSet<long>();
                    withdrawn.Add(uid);
                }
            managed.Clear();
            foreach(var row in members)
            {
                long uid=row.Key;
                var assignment=row.Value;
                managed.Add(uid);
                bool panel=fresh&&assignment.Panel;
                bool reserved=fresh&&assignment.Reserved;
                string[] rights=panel?assignment.Rights:NoRights;
                Config.AdminData existing;
                if(config.TryGetValue(uid,out existing)&&existing.APAccess==panel&&existing.useReservedSlot==reserved&&
                    existing.tag==assignment.Title&&SameRights(existing.rights,rights))continue;
                config[uid]=new Config.AdminData { APAccess=panel,useReservedSlot=reserved,tag=assignment.Title,rights=new List<string>(rights) };
            }
            return withdrawn;
        }

        static readonly string[] NoRights=new string[0];

        static bool SameRights(List<string> current,string[] expected)
        {
            if(current==null||current.Count!=expected.Length)return false;
            for(int i=0;i<expected.Length;i++)if(current[i]!=expected[i])return false;
            return true;
        }

        public void Apply(Player player,long now,HashSet<long> withdrawn=null)
        {
            Assignment member;
            if(!members.TryGetValue(player.accountUID,out member) &&
               (withdrawn==null || !withdrawn.Contains(player.accountUID)))return;
            bool admin=member!=null&&Fresh(now)&&member.Panel;
            string[] expected=admin?member.Rights:NoRights;
            bool hadAdmin=player.isAdmin||player.globalAdmin;
            bool permissionsChanged=player.isAdmin!=admin||player.globalAdmin||!SameRights(player.rights,expected);
            player.globalTag=member==null?string.Empty:member.Title;
            player.globalAdmin=false;
            player.isAdmin=admin;
            if(permissionsChanged)
            {
                player.rights=new List<string>(expected);
                if(admin||hadAdmin)
                {
                    var panel=UnityEngine.Object.FindFirstObjectByType<global::AdminPanel>();
                    if(panel!=null)panel.AuthoriseUser(player);
                }
            }
        }
    }
}
