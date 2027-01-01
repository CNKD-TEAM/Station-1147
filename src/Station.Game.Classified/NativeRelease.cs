// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: Apache-2.0
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;

namespace Plugin.Station1147
{
    // An explicit source-only instruction. A missing ban in a policy is never a release.
    internal sealed class NativeRelease
    {
        [Serializable]
        public sealed class Snapshot { public Config.BanData[] rows = null; }

        public Guid Id, Boot;
        long uid, until;
        string reasonHash, receipt;

        public static NativeRelease Parse(string id,string value)
        {
            var parts=value.Split(':');
            Guid batch,boot;
            long player,expiry;
            if (parts.Length!=4 || !Guid.TryParse(id,out batch) || batch==Guid.Empty ||
                !Guid.TryParse(parts[0],out boot) || boot==Guid.Empty ||
                !long.TryParse(parts[1],NumberStyles.None,CultureInfo.InvariantCulture,out player) || player<=0 ||
                !long.TryParse(parts[2],NumberStyles.None,CultureInfo.InvariantCulture,out expiry) || expiry<=0 ||
                parts[3].Length!=64) return null;
            return new NativeRelease { Id=batch, Boot=boot, uid=player, until=expiry, reasonHash=parts[3] };
        }

        public string Apply(string path)
        {
            if (receipt!=null) return receipt;
            if (Config.banData==null) return null;
            string result;
            try { result=Remove(path,Config.banData); }
            catch (Exception e)
            {
                Debug.LogWarning("[Station] Native release interrupted: "+e.GetType().Name);
                result="failed";
            }
            receipt="U\t"+Id.ToString("D")+"\t"+result+"\n";
            return receipt;
        }

        string Remove(string path,List<Config.BanData> rows)
        {
            int index=-1;
            for (int i=0;i<rows.Count;i++)
            {
                var candidate=rows[i];
                if (candidate.uid!=uid || candidate.unbanTime!=until) continue;
                if (index>=0 || PanelAdmins.Digest(candidate.reason ?? "")!=reasonHash) return "conflict";
                index=i;
            }
            // Refuse to overwrite edits made outside the running game.
            if (!MatchesDisk(path,rows)) return "conflict";
            if (index<0) return "absent";
            var entry=rows[index];
            rows.RemoveAt(index);
            bool saved=false;
            try
            {
                Config.UpdateBans();
                saved=MatchesDisk(path,Config.banData);
                if (saved)
                    foreach (var current in Config.banData)
                        if (current.uid==uid && current.unbanTime==until) return "failed";
                return saved ? "removed" : "failed";
            }
            finally
            {
                if (!saved && ReferenceEquals(Config.banData,rows))
                    rows.Insert(Math.Min(index,rows.Count),entry);
            }
        }

        static bool MatchesDisk(string path,List<Config.BanData> rows)
        {
            var file=new FileInfo(path);
            if (!file.Exists || (file.Attributes&FileAttributes.ReparsePoint)!=0 || file.Length>4194304) return false;
            var text=File.ReadAllText(path).Trim();
            if (text.Length<2 || text[0]!='[' || text[text.Length-1]!=']') return false;
            var data=JsonUtility.FromJson<Snapshot>("{\"rows\":"+text+"}");
            if (data==null || data.rows==null || data.rows.Length!=rows.Count) return false;
            // Device/address fields are compared locally only. Never include them in a receipt.
            for (int i=0;i<rows.Count;i++)
            {
                var a=rows[i];
                var b=data.rows[i];
                if (a.uid!=b.uid || a.unbanTime!=b.unbanTime || a.reason!=b.reason || a.ip!=b.ip ||
                    (a.did==null)!=(b.did==null)) return false;
                if (a.did==null) continue;
                if (a.did.Length!=b.did.Length) return false;
                for (int j=0;j<a.did.Length;j++) if (a.did[j]!=b.did[j]) return false;
            }
            return true;
        }
    }
}
