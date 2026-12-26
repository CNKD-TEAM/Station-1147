// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: Apache-2.0
using System;
using System.IO;
using System.Text;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Net.Security;

namespace Station.Local
{
    public static class Transport
    {
        public static string Digest(string text){using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(text))).Replace("-","");}
        public static string Setting(string key)
        {
            string text=Environment.GetEnvironmentVariable("STATION_"+key);
            if(string.IsNullOrWhiteSpace(text))throw new InvalidOperationException("Missing STATION_"+key);
            return text.Trim();
        }
        public static X509Certificate2 Certificate()
        {
            using(var store=new X509Store(StoreName.My,StoreLocation.CurrentUser)){
                store.Open(OpenFlags.ReadOnly);
                var found=store.Certificates.Find(X509FindType.FindByThumbprint,Setting("CERT"),false);
                if(found.Count!=1||!found[0].HasPrivateKey)throw new InvalidOperationException("Service certificate unavailable");
                return found[0];
            }
        }
        public static bool Verify(object sender,X509Certificate cert,X509Chain chain,SslPolicyErrors errors)
        {
            if(cert==null)return false;
            using(var x=new X509Certificate2(cert))
            using(var sha=SHA256.Create()){
                string digest=BitConverter.ToString(sha.ComputeHash(x.RawData)).Replace("-","");
                return DateTime.UtcNow>=x.NotBefore.ToUniversalTime() && DateTime.UtcNow<x.NotAfter.ToUniversalTime()
                    && string.Equals(digest,Setting("PEER_SHA256"),StringComparison.OrdinalIgnoreCase);
            }
        }
        public static void Send(Stream stream,string data)
        {
            byte[] bytes=Encoding.UTF8.GetBytes(data);
            if(bytes.Length>4194304)throw new InvalidDataException("Policy exceeds maximum size");
            var writer=new BinaryWriter(stream,Encoding.UTF8,true);writer.Write(bytes.Length);writer.Write(bytes);writer.Flush();
        }
        public static string Receive(Stream stream)
        {
            var reader=new BinaryReader(stream,Encoding.UTF8,true);
            int length=reader.ReadInt32();if(length<1||length>4194304)throw new InvalidDataException();
            var bytes=reader.ReadBytes(length);if(bytes.Length!=length)throw new EndOfStreamException();
            return new UTF8Encoding(false,true).GetString(bytes);
        }
    }
}

