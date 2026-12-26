// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: Apache-2.0
using System;
using System.Globalization;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace Station.Local
{
    public sealed class ReleaseManifest
    {
        public const int MaxBytes = 1024 * 1024;
        public string Game { get; set; } = "";
        public string Version { get; set; } = "";
        public string Digest { get; set; } = "";
        public int Length { get; set; }
        public string Signature { get; set; } = "";

        public string FileName()
        {
            if (Game == "classified") return "Station.Game.Classified.dll";
            if (Game == "scpsl") return "Station.Game.LabApi.dll";
            throw new ArgumentException("Unknown release game");
        }

        public byte[] SigningBytes()
        {
            
            // Node signatures have a separate domain and must never be accepted as a plugin filename.
            if(Game!="station-node")FileName();
            if (!System.Version.TryParse(Version, out var parsed) || parsed.ToString() != Version ||
                Digest == null || Digest.Length != 64 || Length <= 0 || Length > MaxBytes)
                throw new ArgumentException("Invalid release manifest");
            return Encoding.ASCII.GetBytes("station-release-v1\n" + Game + "\n" + Version + "\n" +
                Digest + "\n" + Length.ToString(CultureInfo.InvariantCulture) + "\n");
        }

        public bool Verify(X509Certificate2 certificate, byte[] content)
        {
            if (content.Length != Length || Digest != Hash(content)) return false;
            using (var rsa = certificate.GetRSAPublicKey())
            {
                if (rsa == null || rsa.KeySize < 2048) return false;
                return rsa.VerifyData(SigningBytes(), Convert.FromBase64String(Signature), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            }
        }

        public static string Hash(byte[] content)
        {
            using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(content)).Replace("-", "");
        }
    }
}

