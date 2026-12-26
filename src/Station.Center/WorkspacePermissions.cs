// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
static class WorkspacePermissions
{
    public static readonly string[] Keys=["live.read","live.broadcast","live.kick","live.teleport",
        "penalty.read","warning.read","warning.issue","warning.revoke","ban.issue","ban.revoke","ban.sync",
        "audit.read","audit.export","rule.read","rule.edit","template.edit","proposal.read","proposal.submit","appeal.submit",
        "member.moderate","member.override","native.panel","native.reserved","native.giveitem","native.forceclass","native.other"];

    public static bool CanOverride(Dictionary<string,object?> access)=>
        access["role"] is "owner" || (access["role"] is "manager" &&
        access.TryGetValue("permissions",out var list) && list is string[] granted && granted.Contains("member.override"));

    static readonly Dictionary<string,string[]> Legacy=new()
    {
        ["live"]=["live.read","live.broadcast","live.kick","live.teleport"],
        ["penalties"]=["penalty.read","warning.issue","warning.revoke","ban.issue","ban.revoke"],
        ["warnings"]=["warning.read"],
        ["audit"]=["audit.read","audit.export"],
        ["rules"]=["rule.read","rule.edit","template.edit"],
        ["proposals"]=["proposal.read","proposal.submit"]
    };

    public static bool IsKnown(string value)=>Keys.Contains(value)||Legacy.ContainsKey(value);
    public static string[] Expand(string[] scopes)=>scopes.SelectMany(scope=>Legacy.GetValueOrDefault(scope)??[scope]).Distinct().ToArray();

    public static string[] For(string resource,bool write)=> (resource,write) switch
    {
        ("live",false)=>["live.read"],
        ("live",true)=>["live.broadcast","live.kick","live.teleport"],
        ("penalties",false)=>["penalty.read"],
        ("ban-scope",false)=>["ban.sync","ban.issue","ban.revoke"],
        ("penalties",true)=>["warning.issue","ban.issue"],
        ("revoke",true)=>["warning.revoke","ban.revoke"],
        ("warnings",false)=>["warning.read"],
        ("templates",false)=>["penalty.read","warning.issue","ban.issue","template.edit"],
        ("durations",false)=>["warning.issue","ban.issue","template.edit"],
        ("templates",true)=>["template.edit"],
        ("rules" or "dispositions",false)=>["rule.read","rule.edit"],
        ("moderation-config",false)=>["rule.read","rule.edit","template.edit"],
        ("rules",true)=>["rule.edit"],
        ("audit" or "events",false)=>["audit.read"],
        ("audit-export",false)=>["audit.export"],
        ("proposals",false)=>["proposal.read","proposal.submit"],
        ("proposals",true)=>["proposal.submit"],
        ("ban-appeal",true)=>["appeal.submit"],
        ("proposal-candidates",false)=>["proposal.submit"],
        ("player-history",false)=>["penalty.read"],
        _=>[]
    };

    public static async Task CheckTarget(Npgsql.NpgsqlConnection c,Guid server,Guid actor,string role,string player,bool nativeOverride=false)
    {
        if(!player.EndsWith("@classified",StringComparison.Ordinal))return;
        var rule=(await Store.Query(c,"""
            SELECT m.bound_account,m.panel_access,subject.priority AS target_rank,
                   source.priority AS actor_rank,source.permissions,
                   EXISTS(SELECT 1 FROM station_platform_admin WHERE account_id=m.bound_account) AS platform
            FROM station_game_identity m
            LEFT JOIN station_authorized_account subject ON subject.server_id=m.server_id
                AND subject.account=m.bound_account AND subject.team=m.bound_group AND NOT m.suspended
            LEFT JOIN station_authorized_account source ON source.server_id=m.server_id AND source.account=@p1
            WHERE m.server_id=@p0 AND m.uid::text||'@classified'=@p2
            """,server,actor,player)).SingleOrDefault();
        if(rule==null)return;
        if(Equals(actor,rule["bound_account"]))throw new Problem(403,"不能对本人关联 UID 执行此操作");
        if(rule["platform"] is true)throw new Problem(403,"此成员由中心保护，请提交复核");
        if(role=="owner")return;
        if(rule["target_rank"] is not int target){
            if(rule["panel_access"] is true&&!nativeOverride)throw new Problem(403,"独立游戏管理员需由服主或已授权高管处理");
            return;
        }
        if(rule["actor_rank"] is not int rank||rank>=target||rule["permissions"] is not string[] list||!list.Contains("member.moderate"))
            throw new Problem(403,"处理管理成员需具备互管权限且等级高于对方");
    }

    public static void Require(Dictionary<string,object?> access,string permission)
    {
        if(access["role"] is "manager"&&access.TryGetValue("permissions",out var raw)&&
           raw is string[] scopes&&!scopes.Contains(permission))throw new Problem(403,"没有此管理操作权限");
    }
}
