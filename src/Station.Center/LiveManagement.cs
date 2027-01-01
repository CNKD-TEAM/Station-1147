// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
using System.Globalization;
using System.Text;
using System.Text.Json;
using Npgsql;
using static Store;

static class LiveManagement
{
    sealed record RosterPlayer(string Identity, string Session, string Name, bool Protected, string? Location = null, int? LatencyMs = null);
    sealed record MapPoint(Guid Id, string Name);
    static readonly UTF8Encoding Utf8 = new(false, true);

    // For actions initiated on the live list, retain the session binding through commit.
    public static async Task<bool> CheckSession(NpgsqlConnection connection, Guid server, JsonElement body, string player,bool canOverride)
    {
        if(!body.TryGetProperty("session",out _)&&!body.TryGetProperty("boot",out _)){
            // A UID-only penalty must respect the same protection when the target is online.
            var protectedNow=(await Query(connection,"""
                SELECT 1 FROM station_live WHERE server_id=@p0 AND seen>clock_timestamp()-interval '20 seconds'
                AND EXISTS(SELECT FROM jsonb_array_elements(roster) p WHERE p->>'Identity'=@p1 AND p->>'Protected'='true') FOR SHARE
                """,server,player)).Count!=0;
            if(protectedNow&&!canOverride)throw new Problem(403,"目标受原生管理员保护");
            return protectedNow;
        }
        var boot = Input.Id(body,"boot");
        var session = Input.Id(body,"session").ToString("D");
        var current = (await Query(connection, """
            SELECT roster FROM station_live WHERE server_id=@p0 AND boot=@p1
              AND seen>clock_timestamp()-interval '20 seconds' FOR SHARE
            """,server,boot)).SingleOrDefault();
        if (current == null) throw new Problem(409,"名单已过期或游戏服已重启，请刷新后重新选择");
        var roster = JsonSerializer.Deserialize<List<RosterPlayer>>((string)current["roster"]!)!;
        var matches = roster.Where(p=>p.Identity==player).ToArray();
        if (matches.Length!=1 || matches[0].Session!=session)
            throw new Problem(409,"玩家已离开、重新连接或有多个会话，请重新选择");
        if (matches[0].Protected&&!canOverride) throw new Problem(403,"目标受原生管理员保护");
        return matches[0].Protected;
    }

    public static async Task<object> Read(NpgsqlConnection connection, Guid server)
    {
        var snapshot = (await Query(connection, """
            SELECT boot,seen,seen>now()-interval '20 seconds' AS current,roster,locations,plugin_version,game_state FROM station_live WHERE server_id=@p0
            """, server)).SingleOrDefault();
        var commands = await Query(connection, """
            SELECT id,boot,kind,target,message,destination_label,created,deadline,
              (SELECT nickname FROM station_player_name n WHERE n.server_id=@p0 AND n.player=target) AS nickname,
              (SELECT nickname FROM station_player_name n WHERE n.server_id=@p0 AND n.player=destination_label) AS destination_name,
              COALESCE(result,CASE WHEN deadline<=now() AND sent IS NOT NULL THEN 'unknown'
                WHEN deadline<=now() THEN 'expired' WHEN sent IS NOT NULL THEN 'sent' ELSE 'queued' END) AS status
            FROM station_live_command WHERE server_id=@p0 ORDER BY created DESC LIMIT 30
            """, server);
        return new { snapshot, commands };
    }

    public static async Task<object> Submit(NpgsqlConnection connection, Guid server, Guid actor, string role, string game, JsonElement body, string? ip,bool canOverride)
    {
        if (game != "classified") throw new Problem(409, "此实例尚未支持在线管理");
        if((await Query(connection,"SELECT 1 WHERE NOT station_operable(@p0) OR EXISTS(SELECT FROM station_plugin_requirement WHERE server_id=@p0 AND verified IS NULL AND source<>'owner')",server)).Count>0)
            throw new Problem(409,"请先完成中心要求的插件更新，并等待新版游戏服回报");
        var request = Input.Id(body, "requestId");
        var kind = Input.Text(body, "kind", 16);
        if (kind is not ("broadcast" or "kick" or "teleport" or "teleport_point")) throw new Problem(400, "未知游戏操作");
        var message = kind switch { "teleport"=>"传送至玩家", "teleport_point"=>"传送至地图地点", _=>Input.Text(body,"message",180) };
        if (message.Any(ch => char.IsControl(ch) || ch is '<' or '>')) throw new Problem(400, "游戏提示只接受单行纯文本");
        var reason = Input.AuditNote(body, 250);
        Guid? session = kind != "broadcast" ? Input.Id(body, "session") : null;
        Guid? destination = kind=="teleport"?Input.Id(body,"destination"):null;
        Guid? point = kind=="teleport_point"?Input.Id(body,"point"):null;
        if(destination!=null&&destination==session)throw new Problem(400,"请选不同的目标与参照玩家");
        var old = (await Query(connection, """
            SELECT id,kind,message,target_session,destination_session,destination_point,reason FROM station_live_command WHERE server_id=@p0 AND actor=@p1 AND request_id=@p2
            """, server, actor, request)).SingleOrDefault();
        if (old != null)
        {
            if (!Equals(old["kind"], kind) || !Equals(old["message"], message) || !Equals(old["target_session"], session) || !Equals(old["destination_session"], destination) || !Equals(old["destination_point"], point) || !Equals(old["reason"], reason))
                throw new Problem(409, "请求编号已用于其他命令");
            return new { id = old["id"] };
        }
        if (kind=="kick" && body.TryGetProperty("boot",out _))
            await CheckSession(connection,server,body,PlayerIdentity.ForGame(Input.Text(body,"player",128),game),canOverride);
        var snapshot = (await Query(connection, """
            SELECT boot,roster,locations,plugin_version FROM station_live WHERE server_id=@p0 AND seen>now()-interval '20 seconds' FOR SHARE
            """, server)).SingleOrDefault() ?? throw new Problem(409, "没有近期游戏主线程回执");
        string? target = null;
        string? destinationLabel = null;
        bool nativeOverride=false;
        if (session != null)
        {
            var players = JsonSerializer.Deserialize<List<RosterPlayer>>((string)snapshot["roster"]!)!;
            var player = players.SingleOrDefault(p => p.Session == session.Value.ToString("D"))
                ?? throw new Problem(409, "玩家会话已经离开");
            if (player.Protected&&!canOverride) throw new Problem(403, "目标受原生管理员保护");
            nativeOverride=player.Protected;
            target = player.Identity;
            await WorkspacePermissions.CheckTarget(connection,server,actor,role,target,canOverride);
            if(destination!=null){
                var reference=players.SingleOrDefault(p=>p.Session==destination.Value.ToString("D"))
                    ?? throw new Problem(409,"参照玩家会话已离开或不可选");
                if(reference.Protected&&!canOverride)throw new Problem(403,"参照玩家受原生管理员保护");
                nativeOverride|=reference.Protected;
                destinationLabel=reference.Identity;
            }
            if(point!=null){
                var location=JsonSerializer.Deserialize<List<MapPoint>>((string)snapshot["locations"]!)!.SingleOrDefault(p=>p.Id==point)
                    ?? throw new Problem(409,"地图地点已变更或暂时不可用");
                destinationLabel=location.Name;
            }
        }
        if(nativeOverride&&(!Version.TryParse(snapshot["plugin_version"] as string,out var installed)||installed<new Version(0,9,8)))
            throw new Problem(409,"操作原生管理员需要插件 0.9.8 或更高版本，请先更新本服插件。");
        var recent = (long)(await Query(connection, """
            SELECT count(*) AS count FROM station_live_command WHERE server_id=@p0 AND created>now()-interval '30 seconds'
            """, server)).Single()["count"]!;
        if (recent >= 8) throw new Problem(429, "本服指令过于频繁");
        var id = Guid.NewGuid();
        await Query(connection, """
            INSERT INTO station_live_command(id,server_id,actor,request_id,boot,kind,target,target_session,message,reason,deadline,destination_session,destination_point,destination_label,native_override)
            VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6,@p7,@p8,@p9,now()+interval '30 seconds',@p10,@p11,@p12,@p13)
            """, id, server, actor, request, snapshot["boot"], kind, target, session, message, reason,destination,point,destinationLabel,nativeOverride);
        await Audit(connection, server, actor.ToString(), role, "game."+kind+".request", target,
            reason, null, new { id, message, session, destination, point, destinationLabel, nativeOverride, boot = snapshot["boot"] }, ip);
        return new { id };
    }

    public static async Task<bool> QueueWarning(NpgsqlConnection connection, Guid server, Guid actor, string role, Guid warning, string player, string original, string? ip, string kind="warning", Guid? disposition=null)
    {
        var snapshot = (await Query(connection, """
            SELECT boot,roster FROM station_live WHERE server_id=@p0 AND seen>now()-interval '20 seconds'
            """, server)).SingleOrDefault();
        if (snapshot == null) return false;
        var roster = JsonSerializer.Deserialize<List<RosterPlayer>>((string)snapshot["roster"]!)!;
        var matches = roster.Where(p => p.Identity == player).Take(2).ToList();
        if (kind!="broadcast" && (matches.Count!=1 || kind=="kick"&&matches[0].Protected))return false;
        var member = kind=="broadcast"?null:matches[0];
        string display = PlainPreview(kind=="broadcast"?"警告处置 "+PlayerIdentity.Display(player)+" "+original:original);
        if (display.Length == 0) return false;
        var command = Guid.NewGuid();
        await Query(connection, """
            INSERT INTO station_live_command(id,server_id,actor,request_id,boot,kind,target,target_session,message,reason,deadline,warning_id,disposition_id)
            VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6,@p7,@p8,@p9,now()+interval '30 seconds',@p10,@p11)
            """,command,server,actor,Guid.NewGuid(),snapshot["boot"],kind,member?.Identity,member==null?null:Guid.Parse(member.Session),display,original,warning,disposition);
        await Audit(connection,server,actor.ToString(),role,"game."+kind+".request",player,disposition==null?"警告登记后提示在线玩家":"警告阈值处置",
            null,new{command,warning,session=member?.Session,disposition},ip);
        return true;
    }
    public static string PublicAppeal(string channel) =>
        channel.Trim()=="中心玩家申诉工单" ? "" :
        string.Join("\n",channel.Split('\n').Select(line=>PlainPreview(line,300)).Where(line=>line.Length>0));

    public static async Task Append(NpgsqlConnection connection, Guid server, StringBuilder payload, string appeal)
    {
        payload.Append("Q\tstation-map-v1\t-\t-\n");
        payload.Append("Q\tstation-native-bans-v1\t").Append(await NativeBanSync.Scope(connection,server)).Append("\trelease-v1\n");
        await NativeBanSync.AppendRelease(connection,server,payload);
        await Announcements.QueueGame(connection,server);
        var rows = await Query(connection, """
            WITH eligible AS (
              SELECT c.id FROM station_live_command c JOIN station_live l ON l.server_id=c.server_id AND l.boot=c.boot
              JOIN station_account executor ON executor.id=c.actor AND executor.disabled_at IS NULL
              LEFT JOIN station_access a ON a.server_id=c.server_id AND a.account_id=c.actor
              LEFT JOIN station_penalty p ON p.id=c.warning_id
              WHERE c.server_id=@p0 AND station_operable(c.server_id) AND (
                  (a.account_id IS NOT NULL AND (NOT c.native_override OR a.role='owner')) OR c.disposition_id IS NOT NULL OR c.announcement_id IS NOT NULL OR EXISTS (
                    SELECT 1 FROM station_workspace_server ws JOIN station_workspace w ON w.id=ws.workspace_id
                    WHERE ws.server_id=c.server_id AND (w.owner_id=c.actor OR EXISTS (
                      SELECT 1 FROM station_workspace_login login
                      JOIN station_workspace_member m ON m.workspace_id=w.id AND m.email=login.email
                      JOIN station_workspace_group g ON g.id=m.group_id AND g.workspace_id=w.id
                      JOIN station_effective_group_server gs ON gs.group_id=g.id AND gs.server_id=ws.server_id
                      WHERE login.id=c.actor AND (login.scope=w.id OR login.scope='00000000-0000-0000-0000-000000000000')
                      AND (NOT c.native_override OR 'member.override'=ANY(g.permissions))
                      AND g.permissions&&CASE
                        WHEN c.warning_id IS NOT NULL THEN ARRAY['penalties','warning.issue']
                        WHEN c.kind IN ('teleport','teleport_point') THEN ARRAY['live','live.teleport']
                        ELSE ARRAY['live','live.'||c.kind] END
                    ))
                  )
                ) AND c.completed IS NULL AND (c.announcement_id IS NULL OR EXISTS (SELECT 1 FROM station_announcement n WHERE n.id=c.announcement_id AND n.revoked IS NULL AND n.expires>now())) AND c.deadline>now() AND l.seen>now()-interval '20 seconds' AND (c.warning_id IS NULL OR (p.revoked IS NULL AND (p.expires IS NULL OR p.expires>now())
                 AND (p.translation_status<>'pending' OR c.created<=now()-interval '2 seconds')))
              ORDER BY c.created LIMIT 8
            )
            UPDATE station_live_command c SET sent=COALESCE(sent,now()) FROM eligible e WHERE c.id=e.id
            RETURNING c.id,c.boot,c.kind,c.target_session,c.destination_session,c.destination_point,c.message,c.native_override,
              (SELECT english FROM station_penalty WHERE id=c.warning_id AND c.kind='warning') AS english,
              (SELECT expires FROM station_penalty WHERE id=c.warning_id AND c.kind='warning') AS warning_expires,
              extract(epoch from c.deadline)::bigint AS expires
            """, server);
        foreach(var row in rows)
        {
            string message = (string)row["message"]!;
            if((string)row["kind"]! == "warning")
            {
                string expiry = row["warning_expires"] is DateTime until
                    ? until.ToString("yyyy-MM-dd HH:mm 'UTC'",CultureInfo.InvariantCulture)
                    : "Never";
                // The original Classified client uses a font without Chinese glyphs for this overlay.
                string footer = "\nExpires: " + expiry + (appeal.Length==0 ? "" : "\nAppeal: " + appeal);
                // Preserve complete URLs even when the reason preview has to be shortened.
                const string prefix="Warning: ";
                message = prefix + PlainPreview(message,400-prefix.Length-footer.Length) + footer;
                const string translationLabel="\nMachine translation (for reference only):\n";
                if(row["english"] is string english && message.Length+translationLabel.Length<400 &&
                    PlainPreview(english,400-message.Length-translationLabel.Length) is { Length: >0 } translated)
                    message += translationLabel + translated;
            }
            if(row["native_override"] is true)
                payload.Append("Q\tstation-admin-action-v1\t").Append(row["id"]).Append('\t').Append(row["boot"]).Append('\n');
            payload.Append("C\t").Append(row["id"]).Append('\t').Append(row["boot"]).Append('\t').Append(row["kind"])
                .Append('\t').Append(row["target_session"]?.ToString()??"-").Append('\t').Append(row["expires"]).Append('\t')
                .Append(Convert.ToBase64String(Encoding.UTF8.GetBytes(message)));
            if(row["destination_session"] is Guid destination)payload.Append('\t').Append(destination);
            if(row["destination_point"] is Guid point)payload.Append('\t').Append(point);
            payload.Append('\n');
        }
    }

    static string PlainPreview(string text,int limit=180)
    {
        int length=Math.Min(text.Length,limit);
        if(length>0 && char.IsHighSurrogate(text[length-1]))length--;
        return new string(text.Take(length).Select(ch => char.IsControl(ch) ? ' ' :
            ch == '<' ? '＜' : ch == '>' ? '＞' : ch).ToArray()).Trim();
    }

    public static async Task<bool> Accept(NpgsqlConnection connection, Guid server, Guid boot, string telemetry)
    {
        if (telemetry.Length>64000) throw new Problem(400,"游戏平台回执过大");
        string[] lines=telemetry.Split('\n',StringSplitOptions.RemoveEmptyEntries);
        if(lines.Length is <1 or >486)throw new Problem(400,"无效的游戏回执");
        string[] header=lines[0].Split('\t');
        long dropped=0;
        if((header.Length<3||header.Length>5)||(header.Length>=4&&(!long.TryParse(header[3],out dropped)||dropped<0))||header[0]!="station-live-v1"||!long.TryParse(header[1],out var tick)||tick<1||
           !long.TryParse(header[2],out var at)||Math.Abs((decimal)DateTimeOffset.UtcNow.ToUnixTimeSeconds()-at)>20)
            throw new Problem(400,"游戏主线程回执已过期或格式错误");
        string? plugin=header.Length==5?header[4]:null;
        if(plugin!=null&&(plugin.Length>32||!Version.TryParse(plugin,out _)))throw new Problem(400,"插件上报版本无效");
        var players=new List<RosterPlayer>();var receipts=new List<(Guid Id,string Status)>();
        (Guid Id,string Status)? nativeRelease=null;
        var sessions=new HashSet<Guid>();var events=new List<EventIngest.GameEvent>();
        var gameState=new Dictionary<string,string>();
        var locations=new List<MapPoint>();var points=new HashSet<Guid>();
        foreach(string line in lines.Skip(1))
        {
            var p=line.Split('\t');
            if(p.Length is 5 or 6 or 7&&p[0]=="P"&&players.Count<256&&long.TryParse(p[1],NumberStyles.None,CultureInfo.InvariantCulture,out long uid)&&uid>0&&
               Guid.TryParse(p[2],out var sid)&&sessions.Add(sid)&&(p[3] is "0" or "1"))
            {
                var name=DisplayName(Label(p[4],80));
                players.Add(new(uid.ToString(CultureInfo.InvariantCulture)+"@classified",sid.ToString("D"),name,p[3]=="1",
                    p.Length>=6&&p[5].Length>0?Label(p[5],48):null,
                    p.Length==7&&int.TryParse(p[6],NumberStyles.None,CultureInfo.InvariantCulture,out var ms)&&ms is >0 and <=5000?ms:null));
            }
            else if(p.Length==3&&p[0]=="L"&&locations.Count<96&&Guid.TryParse(p[1],out var point)&&point!=Guid.Empty&&points.Add(point))
                locations.Add(new(point,Label(p[2],80)));
            else if(p.Length==3&&p[0]=="S"&&EventIngest.StateValid(p[1],p[2])&&gameState.TryAdd(p[1],p[2])){}
            else if(events.Count<64&&EventIngest.Parse(p,at-7200,at) is {} gameEvent)events.Add(gameEvent);
            else if(p.Length==3&&p[0]=="U"&&nativeRelease==null&&Guid.TryParse(p[1],out var origin)&&
                    p[2] is ("removed" or "absent" or "conflict" or "failed"))
                nativeRelease=(origin,p[2]);
            else if(p.Length==3&&p[0]=="D"&&receipts.Count<64&&Guid.TryParse(p[1],out var id)&&
                    p[2] is ("invoked" or "target_left" or "protected" or "panel_unavailable" or "location_unavailable" or "failed"))
                receipts.Add((id,p[2]));
            else throw new Problem(400,"游戏回执条目无效");
        }
        var changed=await Query(connection,"""
            INSERT INTO station_live(server_id,boot,tick,seen,roster,events_dropped,plugin_version,locations,game_state)
            SELECT id,@p1,@p2,to_timestamp(@p3),@p4::jsonb,@p5,@p6,@p7::jsonb,@p8::jsonb FROM station_server WHERE id=@p0 AND game_kind='classified'
            ON CONFLICT(server_id) DO UPDATE SET boot=excluded.boot,tick=excluded.tick,seen=excluded.seen,roster=excluded.roster,events_dropped=excluded.events_dropped,plugin_version=excluded.plugin_version,locations=excluded.locations,game_state=excluded.game_state
            ,session_floor=CASE WHEN station_live.boot<>excluded.boot THEN '{}'::jsonb ELSE COALESCE((
                SELECT jsonb_object_agg(p->>'Session',CASE WHEN prior IS NOT NULL
                    THEN COALESCE(station_live.session_floor->(p->>'Session'),'0'::jsonb)
                    ELSE to_jsonb(extract(epoch FROM station_live.seen)::bigint) END)
                FROM jsonb_array_elements(excluded.roster) p
                LEFT JOIN jsonb_array_elements(station_live.roster) prior
                  ON prior->>'Session'=p->>'Session' AND prior->>'Identity'=p->>'Identity'
            ),'{}'::jsonb) END
            WHERE (station_live.boot=excluded.boot AND station_live.tick<excluded.tick) OR
                  (station_live.boot<>excluded.boot AND station_live.seen<=excluded.seen)
            RETURNING server_id
            """,server,boot,tick,at,JsonSerializer.Serialize(players),dropped,plugin,JsonSerializer.Serialize(locations),JsonSerializer.Serialize(gameState));
        if(changed.Count==0)return false;
        await PluginPolicy.Observe(connection,server,plugin);
        if(players.Count>0)await Query(connection,"""
            WITH samples AS MATERIALIZED (
                SELECT l.server_id,l.boot,(p->>'Session')::uuid AS sid,p->>'Identity' AS uid,l.seen,
                    to_timestamp(coalesce((l.session_floor->>(p->>'Session'))::bigint,0)) AS boundary
                FROM station_live l CROSS JOIN LATERAL jsonb_array_elements(l.roster) p
                WHERE l.server_id=@p0
            ), continued AS (
                UPDATE station_presence t SET confirmed=greatest(t.confirmed,s.seen)
                FROM samples s WHERE t.server_id=s.server_id AND t.boot=s.boot AND t.session_id=s.sid
                    AND t.player=s.uid AND t.confirmed>=s.seen-interval '25 seconds'
                    AND t.started>s.boundary AND t.started<=s.seen
                RETURNING t.session_id
            )
            INSERT INTO station_presence(server_id,boot,session_id,player,started,confirmed)
            SELECT server_id,boot,sid,uid,seen,seen FROM samples
            WHERE NOT EXISTS(SELECT FROM continued WHERE session_id=sid)
            ON CONFLICT DO NOTHING
            """,server);
        if(players.Count>0)await Query(connection,"""
            WITH changed_names AS (
            INSERT INTO station_player_name AS n(server_id,player,nickname,seen)
            SELECT @p0,entry->>'Identity',min(entry->>'Name'),to_timestamp(@p1)
            FROM station_live l CROSS JOIN LATERAL jsonb_array_elements(l.roster) AS entry
            WHERE l.server_id=@p0 AND entry->>'Name'<>''
            GROUP BY entry->>'Identity' HAVING count(DISTINCT entry->>'Name')=1
            ON CONFLICT(server_id,player) DO UPDATE SET nickname=excluded.nickname,seen=excluded.seen
            WHERE excluded.seen>=n.seen AND (n.nickname<>excluded.nickname OR excluded.seen>=n.seen+interval '1 minute')
            RETURNING server_id,player,nickname,seen
            )
            INSERT INTO station_player_alias AS a(server_id,player,nickname,first_seen,last_seen)
            SELECT server_id,player,nickname,seen,seen FROM changed_names
            ON CONFLICT(server_id,player,nickname) DO UPDATE SET last_seen=greatest(a.last_seen,excluded.last_seen)
            """,server,at);
        if(events.Count>0)await EventIngest.Save(connection,server,boot,events);
        if(nativeRelease is {} release)await NativeBanSync.ConfirmRelease(connection,server,boot,release.Id,release.Status);
        foreach(var receipt in receipts)
        {
            var completed=(await Query(connection,"""
                UPDATE station_live_command SET completed=now(),result=@p3 WHERE id=@p0 AND server_id=@p1 AND boot=@p2
                AND sent IS NOT NULL AND completed IS NULL AND deadline>now()-interval '45 seconds' RETURNING kind,target,disposition_id
                """,receipt.Id,server,boot,receipt.Status)).SingleOrDefault();
            if(completed?["disposition_id"] is Guid disposition)await Query(connection,"UPDATE station_disposition SET state=@p0 WHERE id=@p1",receipt.Status,disposition);
            if(completed!=null)await Audit(connection,server,"plugin:"+boot,"node","game."+completed["kind"]+".result",
                (string?)completed["target"],"游戏主线程执行回执",null,new{receipt.Id,receipt.Status},null);
        }
        return true;
    }

    static string DisplayName(string value)
    {
        var plain=System.Text.RegularExpressions.Regex.Replace(value,@"<[^<>]*>|[\p{Cc}\u061C\u200E\u200F\u202A-\u202E\u2066-\u2069]","");
        return plain.Trim();
    }

    static string Label(string encoded,int limit)
    {
        try{
            var text=Utf8.GetString(Convert.FromBase64String(encoded));
            if(text.Length<=limit)return text;
        }catch(Exception error) when(error is FormatException or DecoderFallbackException){}
        throw new Problem(400,"游戏名称编码无效或过长");
    }
}


