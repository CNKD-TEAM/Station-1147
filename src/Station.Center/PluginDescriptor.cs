// SPDX-FileCopyrightText: 2027 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

// A plugin contributes data, never executable code to the dashboard.
sealed class PluginDescriptor
{
    public JsonElement Manifest {get;}
    public string[] Permissions {get;}
    public Dictionary<string,string> Views {get;}=new();
    public Dictionary<string,string> Hashes {get;}=new();
    public byte[] Binary {get;}
    public string Digest {get;}
    public static PluginDescriptor? Voice {get;private set;}
    public static void Load()
    {
        try{Voice=new PluginDescriptor(Path.Combine(AppContext.BaseDirectory,"market","voice"));}
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or JsonException or ArgumentException or InvalidOperationException or KeyNotFoundException or InvalidDataException){
            Console.Error.WriteLine("Station Market: voice unavailable ("+e.GetType().Name+").");
        }
    }
    public PluginDescriptor(string directory)
    {
        string Read(string name){
            var f=Path.Combine(directory,name);
            if(new FileInfo(f).Length is <=0 or >65536)throw new InvalidDataException(name);
            return File.ReadAllText(f,Encoding.UTF8);
        }
        void Require(bool valid){if(!valid)throw new InvalidDataException("Incomplete plugin contract");}
        Manifest=JsonSerializer.Deserialize<JsonElement>(Read("plugin.json"));
        var m=Manifest;
        Require(m.GetProperty("id").GetString()==PluginMarket.Voice&&m.GetProperty("game").GetString()=="classified"&&
            m.GetProperty("server").GetString()==PluginMarket.FileName&&m.GetProperty("receiver").GetBoolean()&&
            m.GetProperty("version").GetString()==PluginMarket.Version&&m.GetProperty("protocol").GetInt32()==1);
        var required=new Dictionary<string,string>{{"targets","view"},{"status","view"},{"preview","view"},{"submit","view"},
            {"recorder","record"},{"pushToTalk","live"},{"audioFile","file"},{"synthesizer","speech"},{"stop","stop"}};
        Permissions=m.GetProperty("permissions").EnumerateArray().Select(p=>{
            Require(!string.IsNullOrWhiteSpace(p.GetProperty("name").GetString()));return p.GetProperty("id").GetString()!;
        }).ToArray();
        Require(Permissions.Length==Permissions.Distinct().Count()&&required.Values.ToHashSet().SetEquals(Permissions));
        foreach(string platform in new[]{"web","windows","android"}){
            string raw=Read(platform+".json");
            var v=JsonSerializer.Deserialize<JsonElement>(raw);
            Require(v.GetProperty("platform").GetString()==platform&&v.GetProperty("plugin").GetString()==PluginMarket.Voice&&
                v.GetProperty("schema").GetInt32()==1&&v.GetProperty("version").GetString()==PluginMarket.Version&&
                !string.IsNullOrWhiteSpace(v.GetProperty("title").GetString())&&!string.IsNullOrWhiteSpace(v.GetProperty("hint").GetString()));
            var missing=new Dictionary<string,string>(required);
            foreach(var block in v.GetProperty("blocks").EnumerateArray()){
                Require(missing.Remove(block.GetProperty("type").GetString()!,out var key)&&key==block.GetProperty("permission").GetString()
                    &&!string.IsNullOrWhiteSpace(block.GetProperty("title").GetString()));
            }
            Require(missing.Count==0);
            Views[platform]=raw;Hashes[platform]=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(raw)));
        }
        var dll=Path.Combine(directory,PluginMarket.FileName);
        Require(new FileInfo(dll).Length is >512 and <1048576);
        var name=System.Reflection.AssemblyName.GetAssemblyName(dll);
        Require(name.Name=="Station.Voice.Classified"&&name.Version?.ToString(3)==PluginMarket.Version);
        Binary=File.ReadAllBytes(dll);Digest=Convert.ToHexString(SHA256.HashData(Binary));
        Require(Read("sha256.txt").Trim()==Digest);
    }
}
