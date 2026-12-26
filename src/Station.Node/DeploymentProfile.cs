// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: Apache-2.0
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Security.Principal;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using Station.Local;

sealed class DeploymentProfile
{
    public string ServerId { get; set; }
    public string Center { get; set; }
    public string GameRoot { get; set; }
    public int GamePort { get; set; }
    public string GameSid { get; set; }
    public string Mode { get; set; }
    public string NodeTokenFile { get; set; }
    public string CacheRoot { get; set; }
    public string GameArguments { get; set; }
    public bool AllowForceStop { get; set; }
    public bool EnableGameDnsFallback { get; set; }
    public string ReleasePublicCert { get; set; }

    internal string ProfilePath;
    internal string Token;
    internal string Executable;

    public static DeploymentProfile Read(string path)
    {
        string full=Path.GetFullPath(path);
        var json=new JavaScriptSerializer{MaxJsonLength=65536,RecursionLimit=12};
        if(new FileInfo(full).Length>65536)throw new InvalidDataException("Profile exceeds size limit: "+full);
        var profile=json.Deserialize<DeploymentProfile>(File.ReadAllText(full));
        string home=Path.GetDirectoryName(full);
        if(profile==null)throw new InvalidDataException("Invalid instance profile: "+full);
        profile.ProfilePath=full;
        var marker=Path.Combine(home,"mode.txt");
        if(File.Exists(marker)&&File.ReadAllText(marker).Trim()!=profile.Mode)throw new InvalidDataException("Instance mode changed. Check Station/mode.txt.");
        Guid id;
        if(!Guid.TryParse(profile.ServerId,out id)||id==Guid.Empty)throw new InvalidDataException("Invalid ServerId: "+full);
        profile.ServerId=id.ToString("D");
        Uri center;
        if(!Uri.TryCreate(profile.Center,UriKind.Absolute,out center)||center.UserInfo.Length!=0||
            center.Query.Length!=0||center.Fragment.Length!=0||
            (center.Scheme!="https"&&!(center.IsLoopback&&center.Scheme=="http")))
            throw new InvalidDataException("Center requires HTTPS (local tests allow loopback HTTP): "+full);
        profile.Center=center.AbsoluteUri.TrimEnd('/');
        if(profile.GamePort<1||profile.GamePort>65535)throw new InvalidDataException("Invalid GamePort: "+full);
        if(profile.Mode!="managed"&&profile.Mode!="platform")throw new InvalidDataException("Mode must be managed or platform: "+full);
        profile.GameRoot=Resolve(home,profile.GameRoot,"GameRoot");
        profile.Executable=Path.Combine(profile.GameRoot,"SCP Classified Site.exe");
        string plugins=Path.Combine(profile.GameRoot,"Plugins");
        if(!File.Exists(profile.Executable)||!Directory.Exists(plugins)||
           !Directory.Exists(Path.Combine(profile.GameRoot,"SCP Classified Site_Data")))
            throw new InvalidDataException("Classified Site root should contain game EXE, data directory and Plugins: "+profile.GameRoot);
        if(string.IsNullOrWhiteSpace(profile.GameSid))profile.GameSid=WindowsIdentity.GetCurrent().User.Value;
        profile.GameSid=new SecurityIdentifier(profile.GameSid).Value;
        profile.CacheRoot=string.IsNullOrWhiteSpace(profile.CacheRoot)
            ?Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Station")
            :Resolve(home,profile.CacheRoot,"CacheRoot");
        profile.NodeTokenFile=Resolve(home,profile.NodeTokenFile,"NodeTokenFile");
        if(new FileInfo(profile.NodeTokenFile).Length>256)throw new InvalidDataException("Invalid node token file: "+full);
        profile.Token=File.ReadAllText(profile.NodeTokenFile).Trim();
        if(!Regex.IsMatch(profile.Token,@"\A[0-9a-fA-F]{64}\z"))throw new InvalidDataException("Invalid node token file: "+full);
        if(profile.Mode=="platform"&&(!string.IsNullOrWhiteSpace(profile.GameArguments)||profile.AllowForceStop||
            !string.IsNullOrWhiteSpace(profile.ReleasePublicCert)))throw new InvalidDataException("Platform profile must leave process and file replacement to the platform: "+full);
        if(!string.IsNullOrWhiteSpace(profile.ReleasePublicCert)){
            profile.ReleasePublicCert=Resolve(home,profile.ReleasePublicCert,"ReleasePublicCert");
            if(!File.Exists(profile.ReleasePublicCert))throw new FileNotFoundException("Missing release public certificate",profile.ReleasePublicCert);
        }
        return profile;
    }

    public static List<DeploymentProfile> ReadManifest(string path)
    {
        string full=Path.GetFullPath(path);
        if(new FileInfo(full).Length>65536)throw new InvalidDataException("Manifest exceeds size limit");
        var items=new JavaScriptSerializer().Deserialize<string[]>(File.ReadAllText(full));
        if(items==null||items.Length==0||items.Length>64)throw new InvalidDataException("Manifest requires 1 to 64 profile paths");
        var profiles=new List<DeploymentProfile>();
        var ids=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var roots=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var tokens=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var ports=new HashSet<int>();
        foreach(string item in items){
            var profile=Read(Resolve(Path.GetDirectoryName(full),item,"Profile path"));
            if(!ids.Add(profile.ServerId))throw new InvalidDataException("Duplicate ServerId: "+profile.ServerId);
            if(!roots.Add(profile.GameRoot))throw new InvalidDataException("Duplicate game root: "+profile.GameRoot);
            if(!tokens.Add(profile.Token))throw new InvalidDataException("Duplicate node credential: "+profile.ServerId);
            if(!ports.Add(profile.GamePort))throw new InvalidDataException("Duplicate game port in this host manifest: "+profile.GamePort);
            profiles.Add(profile);
        }
        return profiles;
    }

    public void Apply()
    {
        var variables=new Dictionary<string,string>{
            {"SERVER_ID",ServerId},{"CENTER",Center},{"NODE_TOKEN",Token},{"CLASSIFIED_ROOT",GameRoot},{"CACHE_DIR",CacheRoot},
            {"GAME_SID",GameSid},{"GAME_KIND","classified"},{"PLUGIN_DIR",Path.Combine(GameRoot,"Plugins")},
            {"GAME_PORT",GamePort.ToString(System.Globalization.CultureInfo.InvariantCulture)},
            {"GAME_DNS_FALLBACK",Mode=="managed"&&EnableGameDnsFallback?"1":null},
            {"GAME_EXE",Mode=="managed"?Executable:null},{"GAME_ARGS",Mode=="managed"?GameArguments:null},
            {"ALLOW_FORCE_STOP",AllowForceStop?"1":null},{"RELEASE_PUBLIC_CERT",ReleasePublicCert}
        };
        foreach(var pair in variables)Environment.SetEnvironmentVariable("STATION_"+pair.Key,pair.Value);
    }

    static string Resolve(string home,string path,string label)
    {
        if(string.IsNullOrWhiteSpace(path))throw new InvalidDataException("Missing "+label);
        string result=Path.GetFullPath(Path.IsPathRooted(path)?path:Path.Combine(home,path));
        return result.TrimEnd(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar);
    }
}
