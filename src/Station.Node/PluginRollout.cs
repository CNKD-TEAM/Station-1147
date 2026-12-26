// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: Apache-2.0
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using Station.Local;

sealed class PluginRollout
{
    readonly Supervisor supervisor;
    readonly string root, game, journal, token, backups;
    readonly Uri endpoint;
    readonly X509Certificate2 publicCert;
    readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = 1600000, RecursionLimit = 12 };

    public sealed class Receipt
    {
        public long Revision { get; set; }
        public string Status { get; set; }
        public long LaunchSerial { get; set; }
        public long InstalledUtcTicks { get; set; }
    }

    public PluginRollout(Supervisor supervisor, Uri endpoint, string token, string data, string pluginDirectory, string certificate, string game)
    {
        this.supervisor = supervisor;
        this.endpoint = endpoint;
        this.token = token;
        this.game = game;
        root = Path.GetFullPath(pluginDirectory);
        if (!Directory.Exists(root)) throw new DirectoryNotFoundException(root);
        CheckDirectory(root);
        publicCert = new X509Certificate2(certificate);
        journal = Path.Combine(data, "rollout.json");
        backups = game == "classified" && String.Equals(new DirectoryInfo(root).Name,"Plugins",StringComparison.OrdinalIgnoreCase)
            ? Path.Combine(new DirectoryInfo(root).Parent.FullName, "Station", "Backups")
            : Path.Combine(data,"Backups");
        try { BackupPath(Path.Combine(root,new ReleaseManifest { Game=game }.FileName())); }
        catch (Exception ex) { Console.Error.WriteLine("Backup migration: " + ex.GetType().Name); }
    }

    string BackupPath(string target)
    {
        CheckDirectory(root);
        var parent = Directory.GetParent(backups);
        if (parent.Exists) CheckDirectory(parent.FullName);
        Directory.CreateDirectory(backups);
        CheckDirectory(backups);
        var legacy = target + ".previous";
        string path = Path.Combine(backups, Path.GetFileName(target) + ".previous");
        CheckFile(path);
        CheckFile(legacy);
        if (File.Exists(legacy))
        {
            // A legacy installation can have an older archive at the new location.
            if (File.Exists(path))
                File.Move(path, path + "." + Guid.NewGuid().ToString("N"));
            File.Move(legacy, path);
        }
        return path;
    }

    public void Run()
    {
        while (true)
        {
            try
            {
                var previous = File.Exists(journal) ? json.Deserialize<Receipt>(File.ReadAllText(journal)) : null;
                if (previous != null) RecoverFailedRelease(previous);
                var task = Fetch();
                if (task != null)
                {
                    long revision = Convert.ToInt64(task["revision"]);
                    if (revision <= 0) throw new InvalidDataException();
                    if (previous != null && revision < previous.Revision) throw new InvalidDataException("Stale rollout");
                    var receipt = previous != null && revision == previous.Revision ? previous : Execute(task, revision);
                    Report(revision, receipt.Status);
                }
            }
            catch (Exception e) { Console.Error.WriteLine("Plugin rollout: " + e.GetType().Name); }
            Thread.Sleep(5000);
        }
    }

    Receipt Execute(Dictionary<string, object> task, long revision)
    {
        var receipt = new Receipt { Revision = revision, Status = "invalid_signature" };
        var manifest = json.Deserialize<ReleaseManifest>((string)task["manifest"]);
        if (manifest.Game != game) return Remember(receipt);
        byte[] content = Convert.FromBase64String((string)task["content"]);
        try { if (!manifest.Verify(publicCert, content)) return Remember(receipt); }
        catch (ArgumentException) { return Remember(receipt); }
        catch (FormatException) { return Remember(receipt); }
        bool rollback = Equals(task["action"], "rollback");
        string target = Path.Combine(root, manifest.FileName());
        receipt.Status = "waiting_stop";
        supervisor.WhileStopped(delegate
        {
            try
            {
                CheckDirectory(root);
                CheckFile(target);
                string backup = BackupPath(target);
                CheckFile(target + ".staging");
                if (rollback)
                {
                    // The previous DLL stays intact if a replacement is interrupted.
                    if (!Matches(target, manifest)) receipt.Status = "not_installed";
                    else receipt.Status = Restore(target) ? "rolled_back" : "no_backup";
                }
                else
                {
                    bool exists = File.Exists(target);
                    if (!exists || new FileInfo(target).Length != content.Length ||
                        ReleaseManifest.Hash(File.ReadAllBytes(target)) != manifest.Digest)
                    {
                        CheckSpace(content.Length, target, true);
                        string staging = target + ".staging";
                        Flush(staging, content);
                        if (exists) File.Replace(staging, target, backup);
                        else File.Move(staging, target);
                    }
                    receipt.LaunchSerial = supervisor.LaunchSerial;
                    receipt.InstalledUtcTicks = DateTime.UtcNow.Ticks;
                    receipt.Status = "installed";
                }
                Remember(receipt);
            }
            catch (Exception e)
            {
                Console.Error.WriteLine("Plugin swap: " + e.GetType().Name);
                receipt.Status = "error";
            }
        });
        return receipt;
    }

    void RecoverFailedRelease(Receipt receipt)
    {
        if (receipt.Status != "installed" || receipt.InstalledUtcTicks <= 0 ||
            DateTime.UtcNow.Ticks - receipt.InstalledUtcTicks > TimeSpan.FromMinutes(5).Ticks) return;
        supervisor.AfterFailedLaunch(receipt.LaunchSerial, delegate
        {
            CheckDirectory(root);
            var target = Path.Combine(root, new ReleaseManifest { Game = game }.FileName());
            receipt.Status = Restore(target) ? "auto_rolled_back" : "no_backup";
            Remember(receipt);
        });
    }

    Receipt Remember(Receipt receipt)
    {
        AtomicWrite(journal, Encoding.UTF8.GetBytes(json.Serialize(receipt)));
        return receipt;
    }

    bool Restore(string target)
    {
        string backup = BackupPath(target);
        CheckFile(target);
        CheckFile(backup);
        if (!File.Exists(backup)) return false;
        var old = new FileInfo(backup);
        if (old.Length <= 0 || old.Length > ReleaseManifest.MaxBytes) throw new InvalidDataException();
        CheckSpace(old.Length, target, false);
        AtomicWrite(target, File.ReadAllBytes(backup));
        return true;
    }

    static bool Matches(string target, ReleaseManifest manifest)
    {
        return File.Exists(target) && new FileInfo(target).Length == manifest.Length &&
            ReleaseManifest.Hash(File.ReadAllBytes(target)) == manifest.Digest;
    }

    static void CheckSpace(long size, string target, bool backup)
    {
        long previous = backup && File.Exists(target) ? new FileInfo(target).Length : 0;
        long required = checked(size + previous + 4L * 1024 * 1024);
        if (new DriveInfo(Path.GetPathRoot(target)).AvailableFreeSpace < required)
            throw new IOException("Insufficient temporary and backup space");
    }

    static void CheckDirectory(string path)
    {
        for (var current = new DirectoryInfo(path); current != null; current = current.Parent)
            if ((current.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Plugin path crosses a reparse point");
    }

    static void CheckFile(string path)
    {
        if (File.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("Plugin target is a reparse point");
    }

    static void AtomicWrite(string path, byte[] content)
    {
        string temp = path + ".new";
        CheckFile(temp);
        Flush(temp, content);
        if (File.Exists(path)) File.Replace(temp, path, null);
        else File.Move(temp, path);
    }

    static void Flush(string path, byte[] data)
    {
        using (var file = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            file.Write(data, 0, data.Length);
            file.Flush(true);
        }
    }

    HttpWebRequest Request()
    {
        var request = (HttpWebRequest)WebRequest.Create(endpoint);
        request.Timeout = 5000;
        request.ReadWriteTimeout = 5000;
        request.AllowAutoRedirect = false;
        request.Headers["Authorization"] = "Bearer " + token;
        return request;
    }

    Dictionary<string, object> Fetch()
    {
        using (var response = (HttpWebResponse)Request().GetResponse())
        {
            if (response.StatusCode == HttpStatusCode.NoContent) return null;
            using (var reader = new StreamReader(response.GetResponseStream()))
            {
                var buffer = new char[1600001];
                int length = reader.ReadBlock(buffer, 0, buffer.Length);
                if (length == buffer.Length) throw new InvalidDataException("Release size exceeded");
                return json.Deserialize<Dictionary<string, object>>(new string(buffer, 0, length));
            }
        }
    }

    void Report(long revision, string status)
    {
        var request = Request();
        request.Method = "POST";
        request.ContentType = "application/json";
        var data = Encoding.UTF8.GetBytes(json.Serialize(new { revision, status }));
        request.ContentLength = data.Length;
        using (var stream = request.GetRequestStream()) stream.Write(data, 0, data.Length);
        using (var response = request.GetResponse()) { }
    }
}


