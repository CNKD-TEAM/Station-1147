// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
using System.Security.Cryptography.X509Certificates;
using Npgsql;
using Station.Local;
using static Store;

static class NodeUpdates
{
    public static ReleaseManifest? Latest { get; private set; }
    static byte[] content=[];
    internal static byte[] VerifiedBytes(string digest){
        if(Latest?.Digest!=digest||ReleaseManifest.Hash(content)!=digest)throw new Problem(409,"守护签名包已变化，请刷新");
        return content;
    }
    public static void Load(IConfiguration config)
    {
        var dir=config["Workspace:DeploymentDirectory"];
        if(string.IsNullOrWhiteSpace(dir))return;
        var path=Path.Combine(dir,"Station.Node.exe");
        if(!File.Exists(path+".sig")||PluginPolicy.Certificate.Length==0)return;
        try{
            using var cert=X509CertificateLoader.LoadCertificate(PluginPolicy.Certificate);
            var name=System.Reflection.AssemblyName.GetAssemblyName(path);
            if(name.Name!="Station.Node"||name.Version?.Revision!=0||new FileInfo(path).Length>ReleaseManifest.MaxBytes)
                throw new InvalidDataException();
            content=File.ReadAllBytes(path);
            var manifest=new ReleaseManifest{Game="station-node",Version=name.Version.ToString(3),Length=content.Length,
                Digest=ReleaseManifest.Hash(content),Signature=File.ReadAllText(path+".sig").Trim()};
            if(!manifest.Verify(cert,content))throw new InvalidDataException();
            Latest=manifest;
        }catch(Exception e){Console.Error.WriteLine("Signed node update unavailable: "+e.GetType().Name);}
    }

    // Called inside the authenticated policy transaction, with the server row locked.
    public static async Task<IResult?> Poll(NpgsqlConnection c,Guid id,HttpContext h,string? version,bool capable)
    {
        var headers=h.Request.Headers;
        var download=headers.ContainsKey("X-Station-Node-Download");
        var refused=download?Results.Conflict():null;
        var row=(await Query(c,"""
            SELECT u.*,s.center_locked,s.retired_at,s.desired_process,s.process_status,s.process_owner,s.restart_pending,
                s.process_revision,s.process_ack_revision,s.maintenance,s.game_session,
                u.requested<now()-interval '3 minutes' AS expired,
                EXISTS(SELECT FROM station_rollout r LEFT JOIN station_plugin_requirement p
                    ON p.server_id=r.server_id AND p.release_id=r.release_id
                    WHERE r.server_id=s.id AND (r.status IN ('queued','waiting_stop') OR
                    (r.status='installed' AND p.server_id IS NOT NULL AND p.verified IS NULL))) AS conflict
            FROM station_node_upgrade u JOIN station_server s ON s.id=u.server_id
            WHERE u.server_id=@p0 AND u.credential_revision=s.credential_revision AND u.status IN ('queued','installing')
            """,id)).SingleOrDefault();
        if(row==null)return refused;
        string job=((Guid)row["job"]!).ToString("N");
        var result=headers["X-Station-Node-Result"].ToString();
        var cycle=row["resume_revision"]!=null;
        var changed=cycle&&(!Equals(row["resume_revision"],row["process_revision"])||row["maintenance"] is true);
        var stopped=row["process_status"] is "stopped"&&(!cycle||
            Equals(row["resume_revision"],row["process_ack_revision"])&&row["game_session"]==null);
        var status=row["expired"] is true?"timeout":
            result==job+".failed"?"failed":
            result==job+".rollback"?"rollback":
            changed?"cancelled":
            !capable||row["center_locked"] is true||row["retired_at"]!=null||row["restart_pending"] is true||
            row["process_owner"] is not "managed"||row["desired_process"] is not "stopped"||
            !cycle&&!stopped||row["conflict"] is true||Latest==null||
            !Equals(row["digest"],Latest.Digest)||!Equals(row["target"],Latest.Version)?"cancelled":
            stopped&&version==row["target"] as string&&headers["X-Station-Node-Trial"]!="1"?"verified":null;
        if(status!=null){
            await Query(c,"UPDATE station_node_upgrade SET status=@p1 WHERE server_id=@p0",id,status);
            if(status=="verified"&&cycle){
                await Query(c,"""
                    UPDATE station_server SET desired_process='running',process_revision=process_revision+1,process_reset=true
                    WHERE id=@p0 AND process_revision=@p1 AND NOT center_locked AND NOT maintenance
                        AND desired_process='stopped' AND process_status='stopped'
                    """,id,row["resume_revision"]);
            }
            await Audit(c,id,id.ToString(),"node","node.update."+status,id.ToString(),"",null,new{job,version},null);
            return refused;
        }
        if(!stopped||version!=row["prior"] as string||Latest==null)return refused;
        if(download){
            if(headers["X-Station-Node-Download"]!=job)return refused;
            await Query(c,"UPDATE station_node_upgrade SET status='installing' WHERE server_id=@p0",id);
            h.Response.Headers["X-Station-Node-Signature"]=Latest.Signature;
            return Results.File(content,"application/octet-stream");
        }
        if(row["status"] is "queued"){
            h.Response.Headers["X-Station-Node-Job"]=job;
            h.Response.Headers["X-Station-Node-Target"]=Latest.Version;
        }
        return null;
    }
}
