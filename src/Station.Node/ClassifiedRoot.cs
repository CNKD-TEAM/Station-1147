// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: Apache-2.0
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

static class ClassifiedRoot
{
    const int Limit = 4 * 1024 * 1024;
    static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);

    internal static string PortNotice(string root,int registered)
    {
        string prefix="[Station] 游戏服登记端口 UDP "+registered+"。守护程序主动连接中心。";
        try
        {
            var file=new FileInfo(Path.Combine(root,"config.ini"));
            if(file.Exists && file.Length<=Limit && (file.Attributes&FileAttributes.ReparsePoint)==0)
            {
                var matches=Regex.Matches(File.ReadAllText(file.FullName,Utf8),
                    @"^[ \t]*port[ \t]*[:=][ \t]*([0-9]{1,5})[ \t]*(?:[;#][^\n]*)?\r?$",
                    RegexOptions.IgnoreCase|RegexOptions.CultureInvariant|RegexOptions.Multiline);
                int port;
                if(matches.Count==1&&int.TryParse(matches[0].Groups[1].Value,out port)&&port>0&&port<=65535)
                    return prefix+(port==registered?"与 config.ini 一致。":"注意：config.ini 的游戏端口为 "+port+"，请核对后台部署设置。游戏配置未被改写。");
            }
        }
        catch(Exception e) when(e is IOException||e is UnauthorizedAccessException||e is DecoderFallbackException){}
        return prefix+"未能确定 config.ini 的 port，请核对游戏实际监听端口。";
    }

    public static void Inspect(string path)
    {
        var root = new DirectoryInfo(Path.GetFullPath(path));
        if (!root.Exists) throw new DirectoryNotFoundException("Game root not found.");
        if (!Directory.Exists(Path.Combine(root.FullName, "SCP Classified Site_Data")))
            throw new InvalidDataException("Expected the SCP Classified Site game root.");
        var sections = new HashSet<string>(StringComparer.Ordinal);
        int mappings = 0, passwords = 0, unresolved = 0, duplicates = 0;
        var refs = new List<string>();
        string section = null;
        foreach (string line in Read(root, "admins.ini").Split('\n'))
        {
            string text = line.Trim();
            if (text.Length == 0 || text.StartsWith(";") || text.StartsWith("#")) continue;
            if (text.StartsWith("[") && text.EndsWith("]"))
            {
                section = text.Substring(1, text.Length - 2).Trim();
                if (!sections.Add(section)) duplicates++;
                continue;
            }
            int separator = text.IndexOf('=');
            if (separator < 1 || section == null) { unresolved++; continue; }
            string name = text.Substring(0, separator).Trim();
            string value = text.Substring(separator + 1).Trim();
            if (name.Equals("Password", StringComparison.OrdinalIgnoreCase)) passwords++;
            long id;
            if (long.TryParse(name, NumberStyles.None, CultureInfo.InvariantCulture, out id))
            {
                mappings++;
                refs.Add(value);
            }
        }
        foreach (string group in refs) if (!sections.Contains(group)) unresolved++;

        var serializer = new JavaScriptSerializer { MaxJsonLength = Limit, RecursionLimit = 12 };
        var bans = serializer.DeserializeObject(Read(root, "bans.ini")) as object[];
        if (bans == null) throw new InvalidDataException("bans.ini must contain a JSON array.");
        int active = 0, expired = 0, unknown = 0;
        foreach (object item in bans)
        {
            var row = item as Dictionary<string, object>;
            if (row == null) { unknown++; continue; }
            object end;
            if (!row.TryGetValue("unbanTime", out end) || !(end is long) || (long)end <= 0)
            {
                unknown++;
                continue;
            }
            try
            {
                var utc = DateTime.FromFileTimeUtc((long)end);
                if (utc.Year < 2000) unknown++;
                else if (utc > DateTime.UtcNow) active++;
                else expired++;
            }
            catch (ArgumentOutOfRangeException) { unknown++; }
        }
        Console.WriteLine(serializer.Serialize(new
        {
            game = "classified",
            pluginsDirectory = Directory.Exists(Path.Combine(root.FullName, "Plugins")),
            adminGroups = sections.Count,
            userMappings = mappings,
            duplicateGroupHeaders = duplicates,
            uncertainAdminLines = unresolved,
            groupsWithPasswords = passwords,
            banRecords = bans.Length,
            fileTimeFuture = active,
            fileTimeElapsed = expired,
            unknownExpiry = unknown
        }));
    }

    public static int[] ReadGroupIds(string root)
    {
        var directory=new DirectoryInfo(root);
        var file=new FileInfo(Path.Combine(root,"admins.ini"));
        if(!file.Exists)return new int[0];
        if((file.Attributes&FileAttributes.ReparsePoint)!=0)throw new IOException("Native admin file is a link");
        var ids=new SortedSet<int>();
        foreach(string raw in Read(directory,"admins.ini").Split('\n'))
        {
            string line=raw.Trim();
            int id;
            if(line.Length>=3&&line[0]=='['&&line[line.Length-1]==']'&&
                int.TryParse(line.Substring(1,line.Length-2).Trim(),NumberStyles.None,CultureInfo.InvariantCulture,out id)&&id>0)ids.Add(id);
        }
        var result=new int[ids.Count];ids.CopyTo(result);return result;
    }
    static string Read(DirectoryInfo root, string name)
    {
        var file = new FileInfo(Path.Combine(root.FullName, name));
        if (!file.Exists) throw new FileNotFoundException("Missing game-root file " + name);
        if (file.Length > Limit) throw new InvalidDataException("Game-root file exceeds inspection size: " + name);
        return File.ReadAllText(file.FullName, Utf8);
    }
}

