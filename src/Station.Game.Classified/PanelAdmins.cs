// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: Apache-2.0
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Security.Cryptography;

namespace Plugin.Station1147
{
    // The direct panel connection has no Station.Node process. Mirror only the public
    // group fields; never serialize source lines, unknown values or file paths.
    internal static class PanelAdmins
    {
        private sealed class Group
        {
            internal int Number;
            internal bool Panel, Reserved, Invalid;
            internal string Tag = "";
            internal readonly List<string> Rights = new List<string>();
            internal readonly List<string> Uids = new List<string>();
            internal readonly HashSet<string> Fields = new HashSet<string>();
        }

        static string Quote(string text)
        {
            var b = new StringBuilder("\"");
            foreach (char ch in text)
            {
                if (ch == '"' || ch == '\\') b.Append('\\').Append(ch);
                else if (ch < ' ') b.Append("\\u").Append(((int)ch).ToString("x4", CultureInfo.InvariantCulture));
                else b.Append(ch);
            }
            return b.Append('"').ToString();
        }

        static string Quoted(List<string> values)
        {
            var parts = new List<string>();
            foreach(var item in values)parts.Add(Quote(item));
            return string.Join(",",parts.ToArray());
        }

        static string Serialize(Group g)
        {
            return "{\"number\":" + g.Number.ToString(CultureInfo.InvariantCulture) +
                ",\"tag\":" + Quote(g.Tag) +
                ",\"panel\":" + (g.Panel ? "true" : "false") +
                ",\"reservedSlot\":" + (g.Reserved ? "true" : "false") +
                ",\"invalid\":" + (g.Invalid ? "true" : "false") +
                ",\"rights\":[" + Quoted(g.Rights) +
                "],\"uids\":[" + Quoted(g.Uids) + "]}";
        }

        internal static string Read(string path, List<string> groupIds)
        {
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) throw new ArgumentException();
            var groups = new List<Group>();
            Group current = null;
            int users = 0;
            using (var stream = new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read))
            {
                if (stream.Length > 4194304) throw new ArgumentException();
                foreach (string raw in File.ReadAllLines(path))
                {
                    string line = raw.Trim();
                    if (line.Length==0 || line.StartsWith(";") || line.StartsWith("#") || line.StartsWith("//")) continue;
                    if (line.StartsWith("["))
                    {
                        int number;
                        if (!line.EndsWith("]") || !int.TryParse(line.Substring(1,line.Length-2).Trim(),NumberStyles.None,
                            CultureInfo.InvariantCulture,out number) || number<=0 || groups.Count>=1000)
                            throw new ArgumentException();
                        // Reserve all group numbers, including groups skipped during title validation.
                        groupIds.Add(number.ToString(CultureInfo.InvariantCulture));
                        current = new Group { Number=number };
                        groups.Add(current);
                        continue;
                    }
                    int split=line.IndexOf('=');
                    if (current==null || split<=0) continue;
                    string key=line.Substring(0,split).Trim().ToLowerInvariant();
                    string value=line.Substring(split+1).Trim();
                    long uid;
                    if (long.TryParse(key,NumberStyles.None,CultureInfo.InvariantCulture,out uid) && uid>0)
                    {
                        if (++users>5000) throw new ArgumentException();
                        if (value==current.Number.ToString(CultureInfo.InvariantCulture))
                            current.Uids.Add(uid.ToString(CultureInfo.InvariantCulture));
                        continue;
                    }
                    if (key!="tag" && key!="apaccess" && key!="reservedslot" && key!="rights") continue;
                    if (!current.Fields.Add(key)) { current.Invalid=true; continue; }
                    switch (key)
                    {
                        case "tag": current.Tag=value; break;
                        case "apaccess": if (!bool.TryParse(value,out current.Panel)) current.Invalid=true; break;
                        case "reservedslot": if (!bool.TryParse(value,out current.Reserved)) current.Invalid=true; break;
                        case "rights":
                            foreach (string field in value.Split(','))
                            {
                                string right=field.Trim().ToLowerInvariant();
                                if (right=="") continue;
                                switch(right)
                                {
                                    case "bankick": case "giveitem": case "forceclass": case "teleport": case "other": case "all":
                                        if (!current.Rights.Contains(right)) current.Rights.Add(right);
                                        break;
                                    default: current.Invalid=true; break;
                                }
                            }
                            break;
                    }
                }
            }
            var result=new List<string>();
            foreach(var group in groups)result.Add(Serialize(group));
            return "{\"groups\":[" + string.Join(",",result.ToArray()) +
                "],\"bans\":[],\"issues\":[],\"issueCount\":0}";
        }

        internal static string Digest(string text)
        {
            using (var sha=SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(text))).Replace("-","");
        }

        internal static string Body(string stamp,string data)
        {
            return "{\"stamp\":"+Quote(stamp)+(data==null?"":",\"data\":"+Quote(data))+"}";
        }
    }
}
