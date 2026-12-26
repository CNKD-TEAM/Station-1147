// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
using Npgsql;
using System.Text.Json;
using static Store;

static class AuditAccess
{
    public static async Task<IResult> Context(HttpContext h,CancellationToken _)
    {
        var c=(NpgsqlConnection)h.Items["connection"]!;
        var a=(WorkspacePrincipal)h.Items["workspace"]!;
        var central=(a.Platform||a.Reviewer)&&a.Role!="owner"&&a.Role!="member";
        var owner=a.Role=="owner";
        var rows=await Query(c,"""
            SELECT s.id,s.name,w.id AS space,w.name AS workspace,g.permissions
            FROM station_server s LEFT JOIN station_workspace_server ws ON ws.server_id=s.id
            LEFT JOIN station_workspace w ON w.id=ws.workspace_id
            LEFT JOIN station_workspace_member m ON m.workspace_id=w.id AND m.email=@p3
            LEFT JOIN station_workspace_group g ON g.id=m.group_id AND g.workspace_id=w.id
            LEFT JOIN station_effective_group_server gs ON gs.group_id=g.id AND gs.workspace_id=w.id AND gs.server_id=s.id
            WHERE @p0 OR (station_operable(s.id) AND @p1 AND w.owner_id=@p2)
                OR (station_operable(s.id) AND @p4='member' AND w.id=@p5 AND gs.server_id IS NOT NULL AND g.permissions&&ARRAY['audit','audit.read'])
            ORDER BY s.name,s.id
            """,central,owner,a.Id,a.Email,a.Role,a.Scope);
        if(!central&&!owner&&rows.Count==0)throw new Problem(403,"未授予审计查看权限");
        var first=rows.FirstOrDefault();
        var rights=central||owner?WorkspacePermissions.Keys:
            WorkspacePermissions.Expand(first?["permissions"] as string[]??[]);
        string[] permissions=rights.Where(p=>!central||p=="audit.read"||p=="audit.export"&&a.Platform).ToArray();
        return Results.Ok(new{actor=a.Id,a.Name,a.Role,central,canHandle=owner||a.Platform,
            workspace=central?"中心平台":first?["workspace"]??"管理空间",
            scope=central?Guid.Empty:first?["space"]??a.Scope,permissions,
            servers=rows.Select(r=>new{id=r["id"],name=r["name"]})});
    }

    public static async Task Denied(NpgsqlDataSource db,HttpContext h,WorkspacePrincipal a)
    {
        // Never persist raw URLs, form fields, credentials or a foreign server identifier.
        var pattern=(h.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText;
        if(pattern==null)return;
        Guid? server=null;
        if(pattern.StartsWith("/api/servers/")&&Guid.TryParse(h.Request.RouteValues["id"]?.ToString(),out var id))server=id;
        if(pattern=="/workspace/admin/audit"&&Guid.TryParse(h.Request.Query["server"],out var filter))server=filter;
        await using var c=await db.OpenConnectionAsync();
        await Query(c,"""
            WITH scope AS (SELECT id FROM station_workspace WHERE (@p1='owner' AND owner_id=@p0::uuid)
                OR (@p1='member' AND id=@p2))
            INSERT INTO station_audit(actor,role,operation,workspace_id,server_id,reason,after_data,ip)
            SELECT @p0::uuid::text,@p1,'access.denied',(SELECT id FROM scope),
                (SELECT server_id FROM station_workspace_server WHERE workspace_id IN (SELECT id FROM scope) AND server_id=@p3::uuid),
                '',@p4::jsonb,@p5::inet
            """,a.Id,a.Role,a.Scope,server,JsonSerializer.Serialize(new{route=pattern,method=h.Request.Method}),
            h.Connection.RemoteIpAddress?.ToString());
    }
}
