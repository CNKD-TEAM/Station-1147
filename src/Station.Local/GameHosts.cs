// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: Apache-2.0
using System.Net;
using System.Net.Sockets;

namespace Station.Local
{
    public static class GameHosts
    {
        public static readonly System.Collections.ObjectModel.ReadOnlyCollection<string> Names=System.Array.AsReadOnly(
            new[]{"api1.alobgames.com","api2.alobgames.com","api3.alobgames.com","api4.alobgames.com","api5.alobgames.com"});
        public static bool Allowed(string name) { return Names.Contains(name); }

        public static bool PublicAddress(IPAddress address)
        {
            if(address.AddressFamily!=AddressFamily.InterNetwork)return false;
            var b=address.GetAddressBytes();
            return b[0]>0 && b[0]<224 && b[0]!=10 && b[0]!=127 &&
                !(b[0]==100 && b[1]>=64 && b[1]<=127) &&
                !(b[0]==169 && b[1]==254) && !(b[0]==172 && b[1]>=16 && b[1]<=31) &&
                !(b[0]==192 && (b[1]==168 || b[1]==0 || b[1]==88 && b[2]==99)) &&
                !(b[0]==198 && (b[1]==18 || b[1]==19 || b[1]==51 && b[2]==100)) &&
                !(b[0]==203 && b[1]==0 && b[2]==113);
        }
    }
}
