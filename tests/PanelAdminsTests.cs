// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: Apache-2.0
using System;
using System.Collections;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;
using Plugin.Station1147;
class PanelAdminsTests
{
    static void Main(string[] args)
    {
        var file=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N")+".ini");
        try {
            File.WriteAllText(file,"[10]\ntag=头衔\"\\测试\nAPAccess=true\nReservedSlot=true\nrights=bankick, Teleport\n123=10\n222=12\npassword=SECRET\nother=SECRET\n[12]\nrights=unknownSECRET\n345=12",Encoding.UTF8);
            var numbers=new System.Collections.Generic.List<string>();
            var data=PanelAdmins.Read(file,numbers);
            if(!numbers.SequenceEqual(new[]{"10","12"}))throw new InvalidDataException("Native reservations must include invalid groups");
            var json=new JavaScriptSerializer();
            var packet=json.Deserialize<Packet>(PanelAdmins.Body(PanelAdmins.Digest(data),data));
            if(packet.data!=data||packet.data.Contains("SECRET")||packet.stamp.Length!=64||PanelAdmins.Body(packet.stamp,null).Contains("data"))throw new InvalidDataException();
            var g=json.Deserialize<Inventory>(packet.data).groups;
            if(g.Length!=2||!g[0].panel||!g[0].reservedSlot||g[0].uids.Single()!="123"||g[0].tag!="头衔\"\\测试"||
               g[0].rights.Length!=2||!g[1].invalid)throw new InvalidDataException();
            Console.WriteLine("PASS: quoting, public permissions, invalid rights, UID references, credential exclusion, stamp handshake.");
            if(args.Length>0){
                using(var zip=ZipFile.OpenRead(args[0])){
                    var entry=zip.Entries.Single(x=>x.Name=="admins.ini");
                    if(entry.Length>4194304)throw new InvalidDataException();
                    using(var input=entry.Open())using(var output=File.Create(file))input.CopyTo(output);
                }
                var groups=json.Deserialize<Inventory>(PanelAdmins.Read(file,new System.Collections.Generic.List<string>())).groups;
                Console.WriteLine("Sample groups={0}, invalid={1}, distinct members={2}",groups.Length, groups.Count(x=>x.invalid),groups.SelectMany(x=>x.uids).Distinct().Count());
            }
        }finally{File.Delete(file);}
    }
    public class Packet {public string data {get;set;} public string stamp {get;set;}}
    public class Inventory {public Group[] groups {get;set;}}
    public class Group {
        public bool invalid {get;set;} public bool panel {get;set;} public bool reservedSlot {get;set;}
        public string[] uids {get;set;} public string[] rights {get;set;} public string tag {get;set;}
    }
}
