// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: Apache-2.0
using System;
using System.IO;
using System.Net;
using System.Reflection;

// Run in a new .NET Framework process without a .config file. No real ticket
// is used. HTTP 410 proves the initial HTTPS request reached the exchange.
static class InstallerFirstConnection
{
    static int Main(string[] args)
    {
        var assembly = Assembly.LoadFile(Path.GetFullPath(args[0]));
        var setup = assembly.GetType("Setup", true);
        var flags = BindingFlags.NonPublic | BindingFlags.Static;
        Console.WriteLine("Setup {0}, process defaults {1}", assembly.GetName().Version,
            ServicePointManager.SecurityProtocol);
        try
        {
            setup.GetMethod("Download", flags).Invoke(null, new object[] { "invalid-test-ticket" });
            return 1;
        }
        catch (TargetInvocationException error) when (error.InnerException is WebException)
        {
            var failure = (WebException)error.InnerException;
            using (var response = failure.Response as HttpWebResponse)
            {
                Console.WriteLine("{0} HTTP {1}", failure.Status, response == null ? 0 : (int)response.StatusCode);
                if (response == null || response.StatusCode != HttpStatusCode.Gone ||
                    response.ResponseUri.AbsoluteUri != "https://station.example.org/station/setup/exchange")
                    return 2;
            }
        }
        var explain = setup.GetMethod("Explain", flags);
        foreach (var status in new[] {WebExceptionStatus.TrustFailure, WebExceptionStatus.SecureChannelFailure})
        {
            var message = (string)explain.Invoke(null, new object[]{new WebException("test", status)});
            if (!message.Contains(status == WebExceptionStatus.TrustFailure ? "证书" : "TLS 1.2")) return 3;
        }
        return 0;
    }
}
