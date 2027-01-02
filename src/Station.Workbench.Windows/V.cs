// SPDX-FileCopyrightText: 2027 CNKD
// SPDX-License-Identifier: Apache-2.0
using System;
using System.Linq;
using System.Collections.Generic;
using System.Globalization;
using System.Diagnostics;
using Row=System.Collections.Generic.Dictionary<string,object>;

sealed class V {
    public readonly object data;
    public V(){data=new Row();}
    public V(object value){data=value;}
    public static object raw(object v)=>v is V x?x.data:v;
    public object at(string key)=>data is Row row&&row.TryGetValue(key,out var v)?v:null;
    public V sub(string key)=>new V(at(key));
    public string val()=>data is bool flag?(flag?"true":"false"):Convert.ToString(data,CultureInfo.InvariantCulture)??"";
    public string s(string k)=>sub(k).val();
    public string s(string k,string d)=>s(k)==""?d:s(k);
    public int n(string k)=>number(s(k));
    public bool b(string k)=>at(k) is bool x&&x;
    public bool has(string k)=>at(k)!=null;
    public V put(string k,object v){((Row)data)[k]=raw(v);return this;}
    public V[] all()=>data is IEnumerable<object> a?a.Select(x=>new V(x)).ToArray():new V[0];
    public V[] arr(string k)=>sub(k).all();
    public string[] keys()=>data is Row row?row.Keys.ToArray():new string[0];
    public static string describe(object value)=>new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(value);
    public static string platform()=>"windows";
    public static string hash(string raw){
        using(var sha=System.Security.Cryptography.SHA256.Create())return BitConverter.ToString(sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(raw))).Replace("-","");
    }
    public static V parse(string s){try{return new V(new System.Web.Script.Serialization.JavaScriptSerializer().DeserializeObject(s));}catch{return new V();}}
    public static V colors(V fields,V previous){
        var s=fields.s("label"); var style=fields.s("style");var a=fields.s("first");var b=fields.s("last");var old=previous.all();
        if(style=="keep"&&string.Concat(old.Select(x=>x.s("text")))==s)return old.Length>0?previous:array();
        var chars=new List<string>();for(int p=0;p<s.Length;p++){if(char.IsSurrogatePair(s,p))chars.Add(s.Substring(p++,2));else chars.Add(s[p].ToString());}
        V result=array();
        for(int i=0;i<chars.Count;i++){
            var color=a;
            if(style=="keep"&&old.Length>0)color=old[Math.Min(i,old.Length-1)].s("color",a);
            if(style=="mix"&&i%2!=0)color=b;
            if(style=="gradient"&&chars.Count>1&&new[]{a,b}.All(x=>System.Text.RegularExpressions.Regex.IsMatch(x,"^#[0-9a-fA-F]{6}$"))){
                color="#";for(int j=1;j<7;j+=2){
                    int x=Convert.ToInt32(a.Substring(j,2),16),y=Convert.ToInt32(b.Substring(j,2),16);
                    color+=((int)Math.Round(x+(y-x)*(double)i/(chars.Count-1),MidpointRounding.AwayFromZero)).ToString("x2");
                }
            }
            result.add(new V().put("text",chars[i]).put("color",color));
        }return result;
    }
    public static bool older(string a,string b)=>Version.TryParse(a,out var v)&&Version.TryParse(b,out var u)&&v<u;
    public static V array()=>new V(new List<object>());
    public V add(object v){((List<object>)data).Add(raw(v));return this;}
    public bool contains(string key)=>all().Any(v=>v.val()==key);
    public static string url(string s)=>Uri.EscapeDataString(s);
    public static string id()=>Guid.NewGuid().ToString();
    public static string[] split(string s,string sep)=>s.Split(new[]{sep},StringSplitOptions.None);
    public static int number(string s)=>int.TryParse(s,out var x)?x:0;
    public static bool match(string a,string q)=>a.IndexOf(q,StringComparison.OrdinalIgnoreCase)>=0;
    public static string time(string s)=>DateTimeOffset.TryParse(s,out var t)?t.ToLocalTime().ToString("yyyy/MM/dd HH:mm:ss"):s==""?"—":s;
    public static bool past(string s)=>DateTimeOffset.TryParse(s,out var t)&&t<DateTimeOffset.Now;
    public static long clock()=>Stopwatch.GetTimestamp()*1000L/Stopwatch.Frequency;
}
