// SPDX-FileCopyrightText: 2027 CNKD
// SPDX-License-Identifier: Apache-2.0
using System;
using System.IO;
using System.Text;
using System.Security.Cryptography;
namespace Station.Local
{
    // The only executable payload comes from the locally built host, never from a URL.
    internal sealed class MarketFiles
    {
        const string Dll="Station.Voice.Classified.dll";
        readonly string root;
        readonly byte[] image;
        readonly string hash;
        readonly string[] paths;
        string ack="";
        bool ok;
        public MarketFiles(string gameRoot){
            root=Path.GetFullPath(gameRoot);
            paths=new[]{Path.Combine(root,"Plugins",Dll),Path.Combine(root,"Station","voice.txt")};
            using(var stream=typeof(MarketFiles).Assembly.GetManifestResourceStream(Dll)){
                if(stream==null||stream.Length>1048576)throw new InvalidDataException();
                using(var ms=new MemoryStream()){stream.CopyTo(ms);image=ms.ToArray();}
            }
            using(var sha=SHA256.Create())hash=BitConverter.ToString(sha.ComputeHash(image)).Replace("-","");
        }
        static void Check(string path){
            for(var parent=new DirectoryInfo(Path.GetDirectoryName(path));parent!=null;parent=parent.Parent)
                if(parent.Exists&&(parent.Attributes&FileAttributes.ReparsePoint)!=0)throw new IOException();
            if(Directory.Exists(path)||File.Exists(path)&&(File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)throw new IOException();
        }
        bool Equal(byte[] a,byte[] b){
            if(a.Length!=b.Length)return false;
            for(int i=0;i<a.Length;i++)if(a[i]!=b[i])return false;
            return true;
        }
        bool Probe(out bool present){
            present=false;
            try{
                foreach(var path in paths){
                    Check(path);
                    if(File.Exists(path)){
                        present=true;
                        if(path.EndsWith(".dll")&&(new FileInfo(path).Length!=image.Length||!Equal(image,File.ReadAllBytes(path))))return false;
                        if(path.EndsWith(".txt")){
                            if(new FileInfo(path).Length>1024)return false;
                            var lines=File.ReadAllLines(path);
                            Uri address;Guid target;
                            if(lines.Length!=3||!Guid.TryParse(lines[1],out target)||!Uri.TryCreate(lines[0],UriKind.Absolute,out address)||
                               (address.Scheme!="https"&&!(address.Scheme=="http"&&address.IsLoopback))||lines[2].Length!=64)return false;
                        }
                    }
                }
                if(!File.Exists(Path.Combine(root,"SCP Classified Site.exe"))&&!Directory.Exists(Path.Combine(root,"SCP Classified Site_Data")))return false;
                foreach(var path in paths){
                    string d=Path.GetDirectoryName(path);
                    if(!Directory.Exists(d))d=Path.GetDirectoryName(d);
                    if(!Directory.Exists(d))return false;
                    string probe=Path.Combine(d,".station-check-"+Guid.NewGuid().ToString("N"));
                    using(new FileStream(probe,FileMode.CreateNew,FileAccess.Write,FileShare.None,1,FileOptions.DeleteOnClose)){}
                }
                return true;
            }catch{return false;}
        }
        public string Report(){
            bool present;bool writable=Probe(out present);
            return "{\"build\":\"1.0.0\",\"hash\":\""+hash+"\",\"writable\":"+(writable?"true":"false")+",\"present\":"+(present?"true":"false")+
                ",\"receipt\":\""+ack+"\",\"ok\":"+(ok?"true":"false")+"}";
        }
        public void Receive(string data,Guid server,Uri center){
            if(data=="idle"){ack="";return;}
            string[] f=data.Split('|');Guid job;Guid id;
            if(f.Length!=5||!Guid.TryParse(f[1],out job)||!Guid.TryParse(f[3],out id)||id!=server||job.ToString()==ack)return;
            if(f[0]!="install"&&f[0]!="uninstall")return;
            ack=job.ToString();ok=false;
            bool present; if(!Probe(out present))return;
            bool install=f[0]=="install";
            if(install&&((center.Scheme+"://"+center.Authority)!=f[2]||f[4].Length!=64||!System.Text.RegularExpressions.Regex.IsMatch(f[4],"^[A-F0-9]{64}$")))return;
            var contents=new[]{image,Encoding.UTF8.GetBytes(f[2]+"\n"+server+"\n"+f[4]+"\n")};
            // Keep the previous state in memory only during the two-file transaction.
            byte[][] old=new byte[paths.Length][];
            int done=0;
            try{
                for(int i=0;i<paths.Length;i++){
                    string path=paths[i];Check(path);
                    old[i]=File.Exists(path)?File.ReadAllBytes(path):null;
                    if(i==0&&old[i]!=null&&!Equal(old[i],image))throw new IOException();
                    if(i==1&&old[i]!=null&&File.ReadAllLines(path)[1]!=server.ToString())throw new IOException();
                    if(install){if(old[i]==null||!Equal(old[i],contents[i]))Write(path,contents[i]);}
                    else if(old[i]!=null)File.Delete(path);
                    done++;
                }
                ok=true;
            }catch{
                for(int i=done-1;i>=0;i--)try{
                    Check(paths[i]);if(old[i]==null)File.Delete(paths[i]);else Write(paths[i],old[i]);
                }catch{}
            }
        }
        static void Write(string path,byte[] bytes){
            Check(path);Directory.CreateDirectory(Path.GetDirectoryName(path));Check(path);
            string tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            try{
                using(var s=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None))s.Write(bytes,0,bytes.Length);
                if(File.Exists(path))File.Replace(tmp,path,null);else File.Move(tmp,path);
            }finally{if(File.Exists(tmp))File.Delete(tmp);}
        }
    }
}
