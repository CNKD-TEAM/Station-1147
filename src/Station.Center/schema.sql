-- SPDX-FileCopyrightText: 2026 CNKD
-- SPDX-License-Identifier: FSL-1.1-MIT
CREATE TABLE IF NOT EXISTS station_server (
  id uuid PRIMARY KEY, name text NOT NULL, translate boolean NOT NULL DEFAULT false
);
CREATE TABLE IF NOT EXISTS station_account (
  id uuid PRIMARY KEY, name text NOT NULL, token_hash text UNIQUE NOT NULL
);
ALTER TABLE station_account ADD COLUMN IF NOT EXISTS disabled_at timestamptz;
CREATE TABLE IF NOT EXISTS station_access (
  account_id uuid REFERENCES station_account, server_id uuid REFERENCES station_server,
  role text NOT NULL CHECK(role IN ('owner','manager')), PRIMARY KEY(account_id,server_id)
);
CREATE TABLE IF NOT EXISTS station_template (
  id uuid PRIMARY KEY, server_id uuid REFERENCES station_server NOT NULL,
  version integer NOT NULL, body text NOT NULL, tag text NOT NULL,
  kind text NOT NULL CHECK(kind IN ('warning','ban','both')), deleted boolean NOT NULL DEFAULT false
);
ALTER TABLE station_template ADD COLUMN IF NOT EXISTS min_seconds integer;
ALTER TABLE station_template ADD COLUMN IF NOT EXISTS max_seconds integer;
ALTER TABLE station_server ADD COLUMN IF NOT EXISTS duration_presets text[] NOT NULL DEFAULT '{15m,30m,1h,2h,1d}';
CREATE TABLE IF NOT EXISTS station_penalty (
  id uuid PRIMARY KEY, server_id uuid REFERENCES station_server NOT NULL,
  actor uuid REFERENCES station_account NOT NULL, request_id uuid NOT NULL,
  player text NOT NULL, kind text NOT NULL CHECK(kind IN ('warning','ban')),
  original text NOT NULL, template_id uuid REFERENCES station_template, template_version integer,
  at timestamptz NOT NULL DEFAULT now(), expires timestamptz, revoked timestamptz,
  translation_status text NOT NULL CHECK(translation_status IN ('off','pending','done','failed')),
  english text, lease uuid, lease_until timestamptz,
  UNIQUE(server_id,actor,request_id)
);
CREATE TABLE IF NOT EXISTS station_audit (
  seq bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY, at timestamptz NOT NULL DEFAULT now(),
  server_id uuid NOT NULL REFERENCES station_server, actor text NOT NULL, role text NOT NULL,
  operation text NOT NULL, target text, reason text NOT NULL, before_data jsonb, after_data jsonb, ip inet
);
CREATE INDEX IF NOT EXISTS station_audit_scope ON station_audit(server_id,seq DESC);
CREATE INDEX IF NOT EXISTS station_audit_operation_at ON station_audit(operation,at DESC);
CREATE INDEX IF NOT EXISTS station_penalty_history ON station_penalty(server_id,player,at DESC);
CREATE INDEX IF NOT EXISTS station_penalty_player_archive ON station_penalty(player,at DESC,id DESC);
CREATE OR REPLACE FUNCTION station_protect_audit() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN RAISE EXCEPTION 'audit is append-only'; END $$;
DROP TRIGGER IF EXISTS station_audit_guard ON station_audit;
CREATE TRIGGER station_audit_guard BEFORE UPDATE OR DELETE OR TRUNCATE ON station_audit
FOR EACH STATEMENT EXECUTE FUNCTION station_protect_audit();
ALTER TABLE station_server ADD COLUMN IF NOT EXISTS sync_group uuid;
ALTER TABLE station_server ADD COLUMN IF NOT EXISTS sync_enabled boolean NOT NULL DEFAULT false;
CREATE TABLE IF NOT EXISTS station_invite (
 id uuid PRIMARY KEY, group_id uuid NOT NULL, source uuid NOT NULL REFERENCES station_server,
 destination uuid NOT NULL REFERENCES station_server, status text NOT NULL DEFAULT 'pending',
 created_at timestamptz NOT NULL DEFAULT now()
);
CREATE UNIQUE INDEX IF NOT EXISTS station_invite_pending ON station_invite(source,destination) WHERE status='pending';
ALTER TABLE station_template ADD COLUMN IF NOT EXISTS family uuid;
UPDATE station_template SET family=id WHERE family IS NULL;
CREATE UNIQUE INDEX IF NOT EXISTS station_template_family ON station_template(server_id,family);
CREATE TABLE IF NOT EXISTS station_warning_delivery (
 warning_id uuid NOT NULL REFERENCES station_penalty, server_id uuid NOT NULL REFERENCES station_server,
 counted boolean NOT NULL DEFAULT true, PRIMARY KEY(warning_id,server_id)
);
ALTER TABLE station_server ADD COLUMN IF NOT EXISTS auto_actions boolean NOT NULL DEFAULT false;
CREATE TABLE IF NOT EXISTS station_rule (
 server_id uuid REFERENCES station_server, family uuid NOT NULL, version integer NOT NULL, threshold integer NOT NULL CHECK(threshold>0),
 action text NOT NULL CHECK(action IN ('popup','broadcast','mute','kick','ban')),
 seconds integer NOT NULL, enabled boolean NOT NULL, deleted boolean NOT NULL DEFAULT false,
 PRIMARY KEY(server_id,family)
);
CREATE TABLE IF NOT EXISTS station_disposition (
 id uuid PRIMARY KEY, server_id uuid NOT NULL REFERENCES station_server,
 warning_id uuid REFERENCES station_penalty NOT NULL, family uuid NOT NULL, rule_version integer NOT NULL,
 count_at_trigger integer NOT NULL, action text NOT NULL, seconds integer NOT NULL,
 state text NOT NULL DEFAULT 'pending', created_at timestamptz NOT NULL DEFAULT now(),
 UNIQUE(server_id,warning_id,family)
);
CREATE TABLE IF NOT EXISTS station_node_credential (
 server_id uuid PRIMARY KEY REFERENCES station_server, token_hash text UNIQUE NOT NULL
);
ALTER TABLE station_server ADD COLUMN IF NOT EXISTS last_poll timestamptz;
CREATE TABLE IF NOT EXISTS station_reviewer(account_id uuid PRIMARY KEY REFERENCES station_account);
CREATE TABLE IF NOT EXISTS station_platform_admin(account_id uuid PRIMARY KEY REFERENCES station_account);

CREATE TABLE IF NOT EXISTS station_workspace (
 id uuid PRIMARY KEY, owner_id uuid NOT NULL UNIQUE REFERENCES station_account,
 name text NOT NULL, entry_code text NOT NULL UNIQUE
);
CREATE TABLE IF NOT EXISTS station_workspace_server (
 server_id uuid PRIMARY KEY REFERENCES station_server,
 workspace_id uuid NOT NULL REFERENCES station_workspace,
 UNIQUE(workspace_id,server_id)
);
CREATE TABLE IF NOT EXISTS station_workspace_group (
 id uuid PRIMARY KEY, workspace_id uuid NOT NULL REFERENCES station_workspace,
 name text NOT NULL, permissions text[] NOT NULL,
 UNIQUE(workspace_id,id), UNIQUE(workspace_id,name)
);
CREATE TABLE IF NOT EXISTS station_workspace_group_server (
 workspace_id uuid NOT NULL, group_id uuid NOT NULL, server_id uuid NOT NULL,
 PRIMARY KEY(group_id,server_id),
 FOREIGN KEY(workspace_id,group_id) REFERENCES station_workspace_group(workspace_id,id),
 FOREIGN KEY(workspace_id,server_id) REFERENCES station_workspace_server(workspace_id,server_id)
);
CREATE TABLE IF NOT EXISTS station_workspace_member (
 workspace_id uuid NOT NULL REFERENCES station_workspace,
 email text NOT NULL, group_id uuid NOT NULL,
 PRIMARY KEY(workspace_id,email),
 FOREIGN KEY(workspace_id,group_id) REFERENCES station_workspace_group(workspace_id,id)
);
CREATE TABLE IF NOT EXISTS station_workspace_login (
 id uuid PRIMARY KEY REFERENCES station_account,
 scope uuid NOT NULL, email text NOT NULL, salt bytea NOT NULL, password_hash bytea NOT NULL,
 UNIQUE(scope,email)
);
ALTER TABLE station_workspace_login ADD COLUMN IF NOT EXISTS owner_enabled boolean NOT NULL DEFAULT true;
CREATE TABLE IF NOT EXISTS station_workspace_verification (
 id uuid PRIMARY KEY, scope uuid NOT NULL, email text NOT NULL,
 code_hash text NOT NULL, attempts integer NOT NULL DEFAULT 0,
 expires timestamptz NOT NULL, sent_at timestamptz NOT NULL DEFAULT now(),
 UNIQUE(scope,email)
);
CREATE TABLE IF NOT EXISTS station_workspace_session (
 token_hash text PRIMARY KEY, account_id uuid NOT NULL REFERENCES station_workspace_login(id),
 expires timestamptz NOT NULL
);
CREATE INDEX IF NOT EXISTS station_workspace_session_expiry ON station_workspace_session(expires);
ALTER TABLE station_workspace_session ADD COLUMN IF NOT EXISTS role text NOT NULL DEFAULT 'owner'
 CHECK(role IN ('platform','owner','member'));
ALTER TABLE station_workspace_session ADD COLUMN IF NOT EXISTS context_id uuid REFERENCES station_workspace;
CREATE INDEX IF NOT EXISTS station_workspace_session_account ON station_workspace_session(account_id);
ALTER TABLE station_workspace_session ADD COLUMN IF NOT EXISTS session_id uuid NOT NULL DEFAULT gen_random_uuid();
ALTER TABLE station_workspace_session ADD COLUMN IF NOT EXISTS created_at timestamptz;
ALTER TABLE station_workspace_session ADD COLUMN IF NOT EXISTS client_label text;
ALTER TABLE station_workspace_session ADD COLUMN IF NOT EXISTS native_remember boolean NOT NULL DEFAULT false;
CREATE UNIQUE INDEX IF NOT EXISTS station_workspace_session_public_id ON station_workspace_session(session_id);
CREATE TABLE IF NOT EXISTS station_workspace_mfa (
    account_id uuid PRIMARY KEY REFERENCES station_workspace_login(id), secret bytea,
    pending bytea, pending_expires timestamptz, last_step bigint NOT NULL DEFAULT -1
);
CREATE TABLE IF NOT EXISTS station_workspace_mfa_code (
    account_id uuid NOT NULL REFERENCES station_workspace_mfa(account_id) ON DELETE CASCADE,
    code_hash text NOT NULL, PRIMARY KEY(account_id,code_hash)
);
ALTER TABLE station_workspace_mfa ADD COLUMN IF NOT EXISTS failures integer NOT NULL DEFAULT 0;
ALTER TABLE station_workspace_mfa ADD COLUMN IF NOT EXISTS failure_since timestamptz;
ALTER TABLE station_server ADD COLUMN IF NOT EXISTS credential_revision bigint NOT NULL DEFAULT 1;
ALTER TABLE station_server ADD COLUMN IF NOT EXISTS credential_changed_at timestamptz;
CREATE TABLE IF NOT EXISTS station_node_host (
    id uuid PRIMARY KEY, workspace_id uuid NOT NULL REFERENCES station_workspace,
    name text NOT NULL, created_at timestamptz NOT NULL DEFAULT now(), UNIQUE(workspace_id,name)
);
ALTER TABLE station_server ADD COLUMN IF NOT EXISTS node_id uuid REFERENCES station_node_host;
CREATE INDEX IF NOT EXISTS station_server_host ON station_server(node_id);

CREATE TABLE IF NOT EXISTS station_workspace_recovery (
 account_id uuid NOT NULL REFERENCES station_workspace_login(id),
 kind text NOT NULL CHECK(kind IN ('email','operator')),
 token_hash text NOT NULL, attempts integer NOT NULL DEFAULT 0,
 expires timestamptz NOT NULL, sent_at timestamptz NOT NULL DEFAULT now(),
 PRIMARY KEY(account_id,kind)
);

CREATE OR REPLACE FUNCTION station_platform_set_account_role(actor_id uuid, target_id uuid, enabled boolean)
RETURNS boolean
LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog AS $$
BEGIN
    PERFORM pg_advisory_xact_lock(11471001);
    IF actor_id=target_id OR NOT EXISTS (
        SELECT 1 FROM public.station_platform_admin p
        JOIN public.station_account a ON a.id=p.account_id
        JOIN public.station_workspace_login l ON l.id=a.id AND l.scope='00000000-0000-0000-0000-000000000000'
        WHERE p.account_id=actor_id AND a.disabled_at IS NULL
    ) OR NOT EXISTS (
        SELECT 1 FROM public.station_workspace_login l JOIN public.station_account a ON a.id=l.id
        WHERE l.id=target_id AND l.scope='00000000-0000-0000-0000-000000000000' AND
          (NOT enabled OR a.disabled_at IS NULL)
    ) THEN
        RETURN false;
    END IF;

    IF enabled THEN
        INSERT INTO public.station_platform_admin(account_id) VALUES(target_id) ON CONFLICT DO NOTHING;
    ELSE
        DELETE FROM public.station_platform_admin WHERE account_id=target_id;
        DELETE FROM public.station_workspace_session WHERE account_id=target_id AND role='platform';
    END IF;
    RETURN true;
END $$;
REVOKE ALL ON FUNCTION station_platform_set_account_role(uuid,uuid,boolean) FROM PUBLIC;
CREATE OR REPLACE FUNCTION station_platform_set_reviewer(actor_id uuid,target_id uuid,enabled boolean)
RETURNS boolean LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog AS $$
BEGIN
    PERFORM pg_advisory_xact_lock(11471001);
    IF actor_id=target_id OR NOT EXISTS (
        SELECT 1 FROM public.station_platform_admin p JOIN public.station_account a ON a.id=p.account_id
        WHERE a.id=actor_id AND a.disabled_at IS NULL
    ) OR NOT EXISTS (
        SELECT 1 FROM public.station_workspace_login l JOIN public.station_account a ON a.id=l.id
        WHERE l.id=target_id AND l.scope='00000000-0000-0000-0000-000000000000' AND (NOT enabled OR a.disabled_at IS NULL)
    ) THEN RETURN false;
    END IF;
    IF enabled THEN
        INSERT INTO public.station_reviewer(account_id) VALUES(target_id) ON CONFLICT DO NOTHING;
    ELSE
        DELETE FROM public.station_reviewer WHERE account_id=target_id;
        DELETE FROM public.station_workspace_session WHERE account_id=target_id AND role='platform';
    END IF;
    RETURN true;
END $$;
REVOKE ALL ON FUNCTION station_platform_set_reviewer(uuid,uuid,boolean) FROM PUBLIC;
CREATE TABLE IF NOT EXISTS station_proposal(
 id uuid PRIMARY KEY, request_id uuid NOT NULL, server_id uuid REFERENCES station_server NOT NULL,
 source_ban uuid REFERENCES station_penalty NOT NULL, player text NOT NULL,
 submitter uuid REFERENCES station_account NOT NULL, created timestamptz NOT NULL DEFAULT now(),
 description text NOT NULL, suggested_seconds integer, note text NOT NULL DEFAULT '',
 evidence_hash text NOT NULL, evidence bytea NOT NULL, evidence_mime text NOT NULL,
 history_snapshot jsonb NOT NULL, log_status text NOT NULL DEFAULT 'not_collected',
 status text NOT NULL DEFAULT 'Pending' CHECK(status IN ('Pending','Approved','Rejected')),
 reviewer uuid REFERENCES station_account, reviewed timestamptz, review_comment text,
 CHECK(reviewer IS NULL OR reviewer<>submitter), UNIQUE(submitter,server_id,request_id)
);
ALTER TABLE station_proposal
 ALTER COLUMN source_ban DROP NOT NULL,
 ADD COLUMN IF NOT EXISTS extra_images bytea[] NOT NULL DEFAULT '{}' CHECK(cardinality(extra_images)<=9),
 ADD COLUMN IF NOT EXISTS extra_mimes text[] NOT NULL DEFAULT '{}',
 ADD COLUMN IF NOT EXISTS extra_hashes text[] NOT NULL DEFAULT '{}';
DO $$ BEGIN
 IF NOT EXISTS(SELECT FROM pg_constraint WHERE conrelid='station_proposal'::regclass AND conname='proposal_source_or_direct') THEN
  ALTER TABLE station_proposal ADD CONSTRAINT proposal_source_or_direct CHECK
   (source_ban IS NOT NULL OR (status='Approved' AND reviewer IS NULL AND reviewed IS NOT NULL));
 END IF;
END $$;
CREATE INDEX IF NOT EXISTS station_proposal_queue ON station_proposal(status,created DESC);
CREATE INDEX IF NOT EXISTS station_proposal_source ON station_proposal(server_id,player,created DESC);
ALTER TABLE station_penalty ADD COLUMN IF NOT EXISTS proposal_id uuid REFERENCES station_proposal;
CREATE UNIQUE INDEX IF NOT EXISTS station_global_source ON station_penalty(proposal_id) WHERE proposal_id IS NOT NULL;
ALTER TABLE station_penalty ADD COLUMN IF NOT EXISTS custom_message text;
CREATE TABLE IF NOT EXISTS station_ban_group (
    id uuid PRIMARY KEY, workspace_id uuid NOT NULL REFERENCES station_workspace,
    name text NOT NULL, game_kind text NOT NULL CHECK(game_kind IN ('classified','scpsl')),
    UNIQUE(workspace_id,name)
);
CREATE TABLE IF NOT EXISTS station_ban_group_server (
    group_id uuid NOT NULL REFERENCES station_ban_group, server_id uuid NOT NULL REFERENCES station_server,
    PRIMARY KEY(group_id,server_id)
);
CREATE INDEX IF NOT EXISTS station_ban_group_server_lookup ON station_ban_group_server(server_id,group_id);
ALTER TABLE station_penalty ADD COLUMN IF NOT EXISTS ban_group_id uuid REFERENCES station_ban_group;
CREATE INDEX IF NOT EXISTS station_penalty_ban_group ON station_penalty(ban_group_id,at DESC) WHERE ban_group_id IS NOT NULL;
CREATE TABLE IF NOT EXISTS station_governance_config (
 singleton boolean PRIMARY KEY CHECK(singleton), permanent text NOT NULL, temporary text NOT NULL, appeal_group text NOT NULL
);
INSERT INTO station_governance_config VALUES(true,'站点全局封禁（永久）。原因：{{Reason}}。申诉：{{AppealGroup}}',
 '站点全局封禁至 {{ExpireTime}}。原因：{{Reason}}。申诉：{{AppealGroup}}','中心玩家申诉工单') ON CONFLICT DO NOTHING;
CREATE TABLE IF NOT EXISTS station_site_settings (
 singleton boolean PRIMARY KEY DEFAULT true CHECK(singleton),
 revision bigint NOT NULL DEFAULT 1,
 settings jsonb NOT NULL DEFAULT '{}'
);
INSERT INTO station_site_settings(singleton) VALUES(true) ON CONFLICT DO NOTHING;
ALTER TABLE station_audit ALTER COLUMN server_id DROP NOT NULL;
ALTER TABLE station_audit ADD COLUMN IF NOT EXISTS workspace_id uuid REFERENCES station_workspace;
CREATE INDEX IF NOT EXISTS station_audit_workspace ON station_audit(workspace_id,seq DESC);
CREATE TABLE IF NOT EXISTS station_alert_acknowledgment (
    alert_key text PRIMARY KEY, occurrence text NOT NULL,
    account_id uuid NOT NULL REFERENCES station_account, acknowledged_at timestamptz NOT NULL DEFAULT now()
);
CREATE OR REPLACE FUNCTION station_check_global() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
 IF NEW.proposal_id IS NOT NULL AND NOT EXISTS (
   SELECT 1 FROM station_proposal p WHERE p.id=NEW.proposal_id AND p.status='Approved'
   AND ((p.source_ban IS NOT NULL AND p.reviewer=NEW.actor)
        OR (p.source_ban IS NULL AND p.submitter=NEW.actor AND p.reviewer IS NULL
            AND (TG_OP='UPDATE' AND OLD.proposal_id=NEW.proposal_id AND OLD.actor=NEW.actor
                 OR EXISTS(SELECT FROM station_platform_admin WHERE account_id=NEW.actor))))
   AND p.player=NEW.player AND p.server_id=NEW.server_id AND NEW.kind='ban'
 ) THEN RAISE EXCEPTION 'global ban requires matching approved proposal'; END IF;
 RETURN NULL;
END $$;
DROP TRIGGER IF EXISTS station_global_guard ON station_penalty;
CREATE CONSTRAINT TRIGGER station_global_guard AFTER INSERT OR UPDATE ON station_penalty
 DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION station_check_global();
ALTER TABLE station_server ADD COLUMN IF NOT EXISTS policy_digest text;
ALTER TABLE station_server ADD COLUMN IF NOT EXISTS issued_bans uuid[] NOT NULL DEFAULT '{}';
ALTER TABLE station_server ADD COLUMN IF NOT EXISTS applied_bans uuid[] NOT NULL DEFAULT '{}';
ALTER TABLE station_server ADD COLUMN IF NOT EXISTS acknowledged_at timestamptz;
ALTER TABLE station_server ADD COLUMN IF NOT EXISTS acknowledged_boot uuid;
ALTER TABLE station_proposal ADD COLUMN IF NOT EXISTS game_log jsonb;
ALTER TABLE station_proposal ADD COLUMN IF NOT EXISTS evidence_removed_at timestamptz;
ALTER TABLE station_proposal ALTER COLUMN evidence DROP NOT NULL;
CREATE INDEX IF NOT EXISTS station_proposal_retention ON station_proposal(reviewed)
    WHERE reviewed IS NOT NULL AND evidence IS NOT NULL;
CREATE TABLE IF NOT EXISTS station_player (
 account_id uuid PRIMARY KEY REFERENCES station_account, platform_identity text UNIQUE NOT NULL
);
CREATE TABLE IF NOT EXISTS station_appeal (
 id uuid PRIMARY KEY, account_id uuid NOT NULL REFERENCES station_player,
 request_id uuid NOT NULL, penalty_id uuid NOT NULL REFERENCES station_penalty,
 body text NOT NULL, created timestamptz NOT NULL DEFAULT now(),
 status text NOT NULL DEFAULT 'pending' CHECK(status IN ('pending','closed')),
 decision text, handled_by uuid REFERENCES station_account, handled_at timestamptz,
 UNIQUE(account_id,request_id)
);
CREATE UNIQUE INDEX IF NOT EXISTS station_appeal_open ON station_appeal(account_id,penalty_id) WHERE status='pending';
ALTER TABLE station_appeal ALTER COLUMN account_id DROP NOT NULL;
ALTER TABLE station_appeal ADD COLUMN IF NOT EXISTS created_by uuid REFERENCES station_account;
ALTER TABLE station_appeal ADD COLUMN IF NOT EXISTS source text;
ALTER TABLE station_appeal ADD COLUMN IF NOT EXISTS outcome text CHECK(outcome IN ('uphold','revoke'));
ALTER TABLE station_proposal ADD COLUMN IF NOT EXISTS assigned_to uuid REFERENCES station_account;
ALTER TABLE station_proposal ADD COLUMN IF NOT EXISTS assigned_until timestamptz;
CREATE UNIQUE INDEX IF NOT EXISTS station_appeal_staff_request ON station_appeal(created_by,request_id) WHERE created_by IS NOT NULL;
CREATE UNIQUE INDEX IF NOT EXISTS station_appeal_staff_open ON station_appeal(penalty_id) WHERE created_by IS NOT NULL AND status='pending';
ALTER TABLE station_server ADD COLUMN IF NOT EXISTS game_kind text NOT NULL DEFAULT 'scpsl' CHECK(game_kind IN ('scpsl','classified'));
ALTER TABLE station_server ADD COLUMN IF NOT EXISTS desired_process text CHECK(desired_process IN ('running','stopped'));
ALTER TABLE station_server ADD COLUMN IF NOT EXISTS process_revision bigint NOT NULL DEFAULT 0;
ALTER TABLE station_server ADD COLUMN IF NOT EXISTS process_reset boolean NOT NULL DEFAULT false;
ALTER TABLE station_server ADD COLUMN IF NOT EXISTS process_status text;
ALTER TABLE station_server ADD COLUMN IF NOT EXISTS process_reported_at timestamptz;
CREATE TABLE IF NOT EXISTS station_release(
 id uuid PRIMARY KEY, server_id uuid NOT NULL REFERENCES station_server, actor uuid NOT NULL REFERENCES station_account,
 manifest jsonb NOT NULL, content bytea NOT NULL, created timestamptz NOT NULL DEFAULT now(),
 UNIQUE(server_id,id)
);
CREATE TABLE IF NOT EXISTS station_rollout(
 server_id uuid PRIMARY KEY REFERENCES station_server, release_id uuid NOT NULL, action text NOT NULL CHECK(action IN ('install','rollback')),
 revision bigint NOT NULL DEFAULT 1, status text NOT NULL DEFAULT 'queued',
 reported_at timestamptz, FOREIGN KEY(server_id,release_id) REFERENCES station_release(server_id,id)
);
DO $$ BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_attribute WHERE attrelid='station_rollout'::regclass AND attname='delivered_at') THEN
        ALTER TABLE station_rollout ADD COLUMN delivered_at timestamptz;
        UPDATE station_rollout SET delivered_at=coalesce(reported_at,now());
    END IF;
END $$;
CREATE TABLE IF NOT EXISTS station_live (
 server_id uuid PRIMARY KEY REFERENCES station_server, boot uuid NOT NULL, tick bigint NOT NULL,
 seen timestamptz NOT NULL, roster jsonb NOT NULL
);
CREATE TABLE IF NOT EXISTS station_live_command (
 id uuid PRIMARY KEY, server_id uuid NOT NULL REFERENCES station_server, actor uuid NOT NULL REFERENCES station_account,
 request_id uuid NOT NULL, boot uuid NOT NULL, kind text NOT NULL CHECK(kind IN ('broadcast','kick')),
 target text, target_session uuid, message text NOT NULL, reason text NOT NULL,
 created timestamptz NOT NULL DEFAULT now(), deadline timestamptz NOT NULL,
 sent timestamptz, completed timestamptz, result text,
 UNIQUE(server_id,actor,request_id)
);
CREATE INDEX IF NOT EXISTS station_live_pending ON station_live_command(server_id,boot,created) WHERE completed IS NULL;
ALTER TABLE station_live_command DROP CONSTRAINT IF EXISTS station_live_command_kind_check;
ALTER TABLE station_live_command ADD COLUMN IF NOT EXISTS warning_id uuid REFERENCES station_penalty;
ALTER TABLE station_live ADD COLUMN IF NOT EXISTS events_dropped bigint NOT NULL DEFAULT 0;
-- Display-only, last observed per server. Never use names as command or authorization keys.
CREATE TABLE IF NOT EXISTS station_player_name (
  server_id uuid NOT NULL REFERENCES station_server(id) ON DELETE CASCADE,
  player text NOT NULL, nickname varchar(80) NOT NULL, seen timestamptz NOT NULL,
  PRIMARY KEY(server_id,player)
);
CREATE INDEX IF NOT EXISTS station_player_name_recent ON station_player_name(player,seen DESC);
CREATE TABLE IF NOT EXISTS station_game_event (
 id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY, server_id uuid NOT NULL REFERENCES station_server,
 boot uuid NOT NULL, ordinal bigint NOT NULL, at timestamptz NOT NULL,
 kind text NOT NULL CHECK(kind IN ('join','leave','death','kill')),
 player text NOT NULL, other_player text, received timestamptz NOT NULL DEFAULT now(),
 UNIQUE(server_id,boot,ordinal)
);
CREATE INDEX IF NOT EXISTS station_event_scope ON station_game_event(server_id,id DESC);
CREATE INDEX IF NOT EXISTS station_event_occurred ON station_game_event(server_id,at DESC,id DESC);
CREATE INDEX IF NOT EXISTS station_event_player ON station_game_event(server_id,player,id DESC);
CREATE INDEX IF NOT EXISTS station_event_other_player ON station_game_event(server_id,other_player,id DESC);
ALTER TABLE station_game_event ALTER COLUMN player DROP NOT NULL;
ALTER TABLE station_game_event ADD COLUMN IF NOT EXISTS state text;
ALTER TABLE station_game_event DROP CONSTRAINT IF EXISTS station_game_event_kind_check;
ALTER TABLE station_game_event ADD CONSTRAINT station_game_event_kind_check CHECK(kind IN ('join','leave','death','kill','role','team','zone','admin','invulnerable','round','warhead','decontamination','power','native_ban'));
ALTER TABLE station_live ADD COLUMN IF NOT EXISTS game_state jsonb NOT NULL DEFAULT '{}';
ALTER TABLE station_disposition ADD COLUMN IF NOT EXISTS penalty_id uuid REFERENCES station_penalty;
ALTER TABLE station_live_command ADD COLUMN IF NOT EXISTS disposition_id uuid REFERENCES station_disposition;
CREATE UNIQUE INDEX IF NOT EXISTS station_unique_disposition_command
 ON station_live_command(disposition_id) WHERE disposition_id IS NOT NULL;
ALTER TABLE station_rule ADD COLUMN IF NOT EXISTS changed_at timestamptz NOT NULL DEFAULT statement_timestamp();
CREATE TABLE IF NOT EXISTS station_announcement_group(id uuid PRIMARY KEY, name text NOT NULL);
ALTER TABLE station_server ADD COLUMN IF NOT EXISTS announcement_group uuid REFERENCES station_announcement_group;
CREATE TABLE IF NOT EXISTS station_announcement (
 id uuid PRIMARY KEY, actor uuid NOT NULL REFERENCES station_account, server_id uuid REFERENCES station_server,
 group_id uuid REFERENCES station_announcement_group, title text NOT NULL, body text NOT NULL,
 starts timestamptz NOT NULL, expires timestamptz NOT NULL, game boolean NOT NULL, player boolean NOT NULL,
 created timestamptz NOT NULL DEFAULT now(), revoked timestamptz,
 CHECK(server_id IS NULL OR group_id IS NULL), CHECK(starts<expires), CHECK(game OR player)
);
ALTER TABLE station_live_command ADD COLUMN IF NOT EXISTS announcement_id uuid REFERENCES station_announcement;
CREATE UNIQUE INDEX IF NOT EXISTS station_announcement_once
 ON station_live_command(announcement_id,server_id) WHERE announcement_id IS NOT NULL;
ALTER TABLE station_live_command DROP CONSTRAINT IF EXISTS station_live_command_kind_check;
ALTER TABLE station_live_command ADD CONSTRAINT station_live_command_kind_check CHECK(kind IN ('broadcast','kick','warning','teleport','teleport_point'));
ALTER TABLE station_live_command ADD COLUMN IF NOT EXISTS destination_session uuid;
ALTER TABLE station_live_command ADD COLUMN IF NOT EXISTS destination_point uuid;
ALTER TABLE station_live_command ADD COLUMN IF NOT EXISTS destination_label text;
ALTER TABLE station_live_command ADD COLUMN IF NOT EXISTS native_override boolean NOT NULL DEFAULT false;

ALTER TABLE station_template ADD COLUMN IF NOT EXISTS changed_at timestamptz NOT NULL DEFAULT statement_timestamp();
ALTER TABLE station_live ADD COLUMN IF NOT EXISTS plugin_version text;
ALTER TABLE station_live ADD COLUMN IF NOT EXISTS locations jsonb NOT NULL DEFAULT '[]';
ALTER TABLE station_live ADD COLUMN IF NOT EXISTS session_floor jsonb NOT NULL DEFAULT '{}';
CREATE INDEX IF NOT EXISTS station_event_roster ON station_game_event(server_id,boot,player,ordinal DESC)
 WHERE kind IN ('join','leave','role','team');
ALTER TABLE station_server ADD COLUMN IF NOT EXISTS process_owner text CHECK(process_owner IN ('managed','platform'));
CREATE TABLE IF NOT EXISTS station_identity_config (
    server_id uuid PRIMARY KEY REFERENCES station_server,
    group_start integer NOT NULL DEFAULT 1 CHECK(group_start>0),
    title_start integer NOT NULL DEFAULT 1 CHECK(title_start>0),
    native_ids integer[] NOT NULL DEFAULT '{}',
    native_seen timestamptz
);
CREATE TABLE IF NOT EXISTS station_identity_number (
    server_id uuid NOT NULL REFERENCES station_server,
    number integer NOT NULL CHECK(number>0),
    kind text NOT NULL CHECK(kind IN ('group','title')),
    entry uuid NOT NULL,
    assigned timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY(server_id,number)
);
CREATE TABLE IF NOT EXISTS station_identity_group (
    server_id uuid NOT NULL REFERENCES station_server,
    id uuid NOT NULL,
    number integer NOT NULL,
    revision integer NOT NULL DEFAULT 1,
    name text NOT NULL,
    rights text[] NOT NULL,
    title jsonb NOT NULL DEFAULT '[]',
    PRIMARY KEY(server_id,id),
    FOREIGN KEY(server_id,number) REFERENCES station_identity_number(server_id,number)
);
ALTER TABLE station_identity_group ADD COLUMN IF NOT EXISTS panel_access boolean;
ALTER TABLE station_identity_group ADD COLUMN IF NOT EXISTS reserved_slot boolean NOT NULL DEFAULT false;
CREATE TABLE IF NOT EXISTS station_identity_member (
    server_id uuid NOT NULL REFERENCES station_server,
    uid bigint NOT NULL CHECK(uid>0),
    group_id uuid,
    title_number integer,
    custom_title jsonb NOT NULL DEFAULT '[]',
    revision integer NOT NULL DEFAULT 1,
    PRIMARY KEY(server_id,uid),
    FOREIGN KEY(server_id,group_id) REFERENCES station_identity_group(server_id,id),
    FOREIGN KEY(server_id,title_number) REFERENCES station_identity_number(server_id,number)
);
CREATE TABLE IF NOT EXISTS station_identity_palette (
    server_id uuid NOT NULL REFERENCES station_server,
    id uuid NOT NULL,
    name text NOT NULL,
    colors text[] NOT NULL,
    PRIMARY KEY(server_id,id),
    UNIQUE(server_id,name)
);
CREATE TABLE IF NOT EXISTS station_native_scan (
    server_id uuid PRIMARY KEY REFERENCES station_server,
    credential_revision bigint NOT NULL,
    stamp text NOT NULL, inventory jsonb NOT NULL,
    seen timestamptz NOT NULL DEFAULT now(),
    mode text NOT NULL DEFAULT 'once' CHECK (mode IN ('once','watch','center')),
    authorized_by uuid REFERENCES station_account,
    version bigint NOT NULL DEFAULT 1
);
CREATE TABLE IF NOT EXISTS station_native_batch (
    id uuid PRIMARY KEY, server_id uuid NOT NULL REFERENCES station_server,
    actor uuid NOT NULL REFERENCES station_account, created timestamptz NOT NULL DEFAULT now(),
    stamp text NOT NULL, automatic boolean NOT NULL, changes jsonb NOT NULL,
    undone timestamptz, undone_by uuid REFERENCES station_account
);
CREATE INDEX IF NOT EXISTS station_native_batch_server ON station_native_batch(server_id,created DESC);
ALTER TABLE station_penalty ADD COLUMN IF NOT EXISTS native_batch uuid REFERENCES station_native_batch;

-- Keep observations scoped to a logical server. Backfill once, including victims.
CREATE TABLE IF NOT EXISTS station_player_alias (
    server_id uuid NOT NULL REFERENCES station_server ON DELETE CASCADE,
    player text NOT NULL, nickname varchar(80) NOT NULL,
    first_seen timestamptz NOT NULL, last_seen timestamptz NOT NULL,
    PRIMARY KEY(server_id,player,nickname)
);
CREATE TABLE IF NOT EXISTS station_player_activity (
    server_id uuid NOT NULL REFERENCES station_server ON DELETE CASCADE,
    player text NOT NULL, first_seen timestamptz NOT NULL, last_seen timestamptz NOT NULL,
    PRIMARY KEY(server_id,player)
);
CREATE TABLE IF NOT EXISTS station_profile_migration (
    version integer PRIMARY KEY, started timestamptz NOT NULL DEFAULT now()
);
DO $profile$
BEGIN
    INSERT INTO station_profile_migration(version) VALUES(1) ON CONFLICT DO NOTHING;
    IF FOUND THEN
        INSERT INTO station_player_alias
        SELECT server_id,player,nickname,seen,seen FROM station_player_name WHERE nickname<>''
        ON CONFLICT DO NOTHING;
        INSERT INTO station_player_activity AS a
        SELECT server_id,uid,min(at),max(at) FROM station_game_event
        CROSS JOIN LATERAL unnest(ARRAY[player,other_player]) AS participant(uid)
        WHERE uid IS NOT NULL GROUP BY server_id,uid
        ON CONFLICT(server_id,player) DO UPDATE SET first_seen=least(a.first_seen,excluded.first_seen),
            last_seen=greatest(a.last_seen,excluded.last_seen);
    END IF;
END $profile$;
CREATE INDEX IF NOT EXISTS station_audit_player_idx ON station_audit(server_id,target,seq DESC);

ALTER TABLE station_server ADD COLUMN IF NOT EXISTS retired_at timestamptz;
ALTER TABLE station_server ADD COLUMN IF NOT EXISTS retired_by uuid;
ALTER TABLE station_server ADD COLUMN IF NOT EXISTS successor_id uuid REFERENCES station_server;
ALTER TABLE station_server ADD COLUMN IF NOT EXISTS package_root text;
ALTER TABLE station_server ADD COLUMN IF NOT EXISTS package_port integer;
ALTER TABLE station_server ADD COLUMN IF NOT EXISTS deploy_mode text CHECK (deploy_mode IN ('mcsm','platform','managed'));
ALTER TABLE station_server ADD COLUMN IF NOT EXISTS deploy_port integer CHECK (deploy_port BETWEEN 1 AND 65535);
ALTER TABLE station_server ADD COLUMN IF NOT EXISTS deploy_revision bigint NOT NULL DEFAULT 0;
ALTER TABLE station_server ADD COLUMN IF NOT EXISTS refresh_requested timestamptz;
ALTER TABLE station_server ADD COLUMN IF NOT EXISTS refresh_confirmed timestamptz;
ALTER TABLE station_server ADD COLUMN IF NOT EXISTS refresh_attempts bigint NOT NULL DEFAULT 0;
ALTER TABLE station_server ADD COLUMN IF NOT EXISTS retired_space uuid REFERENCES station_workspace;
ALTER TABLE station_server ADD COLUMN IF NOT EXISTS removed_by_center boolean NOT NULL DEFAULT false;
ALTER TABLE station_server ADD COLUMN IF NOT EXISTS center_locked boolean NOT NULL DEFAULT false;
ALTER TABLE station_server ADD COLUMN IF NOT EXISTS maintenance boolean NOT NULL DEFAULT false;
ALTER TABLE station_server ADD COLUMN IF NOT EXISTS host_boot bigint;
ALTER TABLE station_server ADD COLUMN IF NOT EXISTS boot_resume boolean NOT NULL DEFAULT false;
ALTER TABLE station_server ADD COLUMN IF NOT EXISTS game_session text;
ALTER TABLE station_server ADD COLUMN IF NOT EXISTS game_pid integer;
ALTER TABLE station_server ADD COLUMN IF NOT EXISTS node_elevated boolean;
ALTER TABLE station_server ADD COLUMN IF NOT EXISTS node_service boolean;
ALTER TABLE station_server ADD COLUMN IF NOT EXISTS node_version text;
ALTER TABLE station_server ADD COLUMN IF NOT EXISTS node_updater boolean NOT NULL DEFAULT false;
CREATE TABLE IF NOT EXISTS station_node_upgrade(
    server_id uuid PRIMARY KEY REFERENCES station_server ON DELETE CASCADE,
    job uuid NOT NULL, target text NOT NULL, digest text NOT NULL, prior text NOT NULL,
    actor uuid NOT NULL, credential_revision bigint NOT NULL, status text NOT NULL,
    requested timestamptz NOT NULL DEFAULT now()
);
ALTER TABLE station_node_upgrade ADD COLUMN IF NOT EXISTS resume_revision bigint;
ALTER TABLE station_server ADD COLUMN IF NOT EXISTS terminate_session text;
ALTER TABLE station_server ADD COLUMN IF NOT EXISTS terminate_before timestamptz;
ALTER TABLE station_server ADD COLUMN IF NOT EXISTS restart_paused boolean NOT NULL DEFAULT false;
ALTER TABLE station_server ADD COLUMN IF NOT EXISTS restart_pending boolean NOT NULL DEFAULT false;
ALTER TABLE station_server ADD COLUMN IF NOT EXISTS process_ack_revision bigint;
ALTER TABLE station_server ADD COLUMN IF NOT EXISTS process_control_v2 boolean NOT NULL DEFAULT false;
ALTER TABLE station_server ADD COLUMN IF NOT EXISTS ever_connected boolean NOT NULL DEFAULT false;
UPDATE station_server SET ever_connected=true WHERE NOT ever_connected AND
    (last_poll IS NOT NULL OR acknowledged_at IS NOT NULL OR process_owner IS NOT NULL
     OR EXISTS(SELECT 1 FROM station_game_event e WHERE e.server_id=station_server.id));
CREATE OR REPLACE FUNCTION station_track_connection() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
    IF NEW.last_poll IS NOT NULL OR NEW.acknowledged_at IS NOT NULL OR NEW.process_owner IS NOT NULL THEN
        NEW.ever_connected=true;
    END IF;
    IF NEW.retired_at IS NOT NULL AND (NEW.last_poll IS NOT NULL OR NEW.acknowledged_at IS NOT NULL) THEN
        RAISE EXCEPTION 'retired instance';
    END IF;
    RETURN NEW;
END $$;
DROP TRIGGER IF EXISTS station_connection_guard ON station_server;
CREATE TRIGGER station_connection_guard BEFORE UPDATE ON station_server FOR EACH ROW EXECUTE FUNCTION station_track_connection();
CREATE OR REPLACE VIEW station_workspace_history AS
    SELECT server_id,workspace_id FROM station_workspace_server
    UNION ALL SELECT id,retired_space FROM station_server WHERE retired_at IS NOT NULL AND retired_space IS NOT NULL;
CREATE TABLE IF NOT EXISTS station_ops_grant (
    account_id uuid NOT NULL REFERENCES station_account, server_id uuid NOT NULL REFERENCES station_server,
    duty text NOT NULL CHECK(duty IN ('observer','operator','supervisor')), PRIMARY KEY(account_id,server_id)
);
ALTER TABLE station_server ADD COLUMN IF NOT EXISTS identity_issued_hash text;
ALTER TABLE station_server ADD COLUMN IF NOT EXISTS identity_applied_hash text;
ALTER TABLE station_workspace_group ADD COLUMN IF NOT EXISTS priority integer NOT NULL DEFAULT 20 CHECK(priority BETWEEN 2 AND 9999);
ALTER TABLE station_identity_member ADD COLUMN IF NOT EXISTS bound_account uuid REFERENCES station_account;
ALTER TABLE station_identity_member ADD COLUMN IF NOT EXISTS bound_group uuid;
ALTER TABLE station_identity_member ADD COLUMN IF NOT EXISTS binding_revoked boolean NOT NULL DEFAULT false;
CREATE UNIQUE INDEX IF NOT EXISTS station_one_game_identity ON station_identity_member(server_id,bound_account)
 WHERE bound_account IS NOT NULL;
ALTER TABLE station_penalty ADD COLUMN IF NOT EXISTS coop_batch uuid;
ALTER TABLE station_penalty ADD COLUMN IF NOT EXISTS coop_group uuid;
CREATE TABLE IF NOT EXISTS station_staff_hours (
 server_id uuid REFERENCES station_server, player text NOT NULL, label text NOT NULL,
 PRIMARY KEY(server_id,player)
);
CREATE TABLE IF NOT EXISTS station_staff_request (
 server_id uuid NOT NULL REFERENCES station_server, account uuid NOT NULL REFERENCES station_account,
 workspace_id uuid NOT NULL REFERENCES station_workspace, player text NOT NULL,
 PRIMARY KEY(server_id,account)
);
CREATE TABLE IF NOT EXISTS station_owner_api_key (
    issuer uuid PRIMARY KEY REFERENCES station_account(id) ON DELETE CASCADE,
    workspace_id uuid NOT NULL REFERENCES station_workspace(id) ON DELETE CASCADE,
    id uuid NOT NULL UNIQUE, digest text NOT NULL UNIQUE, suffix text NOT NULL,
    created timestamptz NOT NULL DEFAULT now()
);
CREATE TABLE IF NOT EXISTS station_chat_key (
 id uuid PRIMARY KEY, server_id uuid NOT NULL REFERENCES station_server,
 issuer uuid NOT NULL REFERENCES station_account, workspace_id uuid REFERENCES station_workspace,
 group_ref text NOT NULL, alias text NOT NULL, digest text NOT NULL UNIQUE,
 created timestamptz NOT NULL DEFAULT now(), revoked timestamptz
);
CREATE INDEX IF NOT EXISTS station_hours_events ON station_game_event(server_id,player,boot,ordinal)
 WHERE kind IN ('join','leave');
CREATE UNIQUE INDEX IF NOT EXISTS station_coop_ban_server ON station_penalty(coop_batch,server_id) WHERE coop_batch IS NOT NULL;
CREATE TABLE IF NOT EXISTS station_workspace_group_sync (
 workspace_id uuid NOT NULL, group_id uuid NOT NULL, sync_group uuid NOT NULL,
 PRIMARY KEY(group_id,sync_group),
 FOREIGN KEY(workspace_id,group_id) REFERENCES station_workspace_group(workspace_id,id) ON DELETE CASCADE
);
CREATE TABLE IF NOT EXISTS station_branch (
 id uuid PRIMARY KEY, workspace_id uuid NOT NULL REFERENCES station_workspace,
 name text NOT NULL, leader uuid NOT NULL, features text[] NOT NULL,
 revision bigint NOT NULL DEFAULT 1, enabled boolean NOT NULL DEFAULT true,
 UNIQUE(workspace_id,id), UNIQUE(workspace_id,name),
 FOREIGN KEY(workspace_id,leader) REFERENCES station_workspace_server(workspace_id,server_id) ON DELETE CASCADE
);
CREATE TABLE IF NOT EXISTS station_branch_member (
 workspace_id uuid NOT NULL, branch_id uuid NOT NULL, server_id uuid PRIMARY KEY,
 FOREIGN KEY(workspace_id,branch_id) REFERENCES station_branch(workspace_id,id) ON DELETE CASCADE,
 FOREIGN KEY(workspace_id,server_id) REFERENCES station_workspace_server(workspace_id,server_id) ON DELETE CASCADE
);
CREATE INDEX IF NOT EXISTS station_branch_members ON station_branch_member(branch_id);
ALTER TABLE station_penalty ADD COLUMN IF NOT EXISTS branch_batch uuid;
ALTER TABLE station_penalty ADD COLUMN IF NOT EXISTS branch_id uuid;
CREATE UNIQUE INDEX IF NOT EXISTS station_branch_penalty ON station_penalty(branch_batch,server_id) WHERE branch_batch IS NOT NULL;

-- Only the source copy of a live native ban has this binding. PostgreSQL
-- timestamps round FILETIME to microseconds, so keep the original integer too.
CREATE TABLE IF NOT EXISTS station_native_ban_origin (
 penalty_id uuid PRIMARY KEY REFERENCES station_penalty(id) ON DELETE CASCADE,
 server_id uuid NOT NULL REFERENCES station_server,
 workspace_id uuid NOT NULL REFERENCES station_workspace,
 file_time bigint NOT NULL,
 reason_hash text NOT NULL CHECK(length(reason_hash)=64),
 outcome text CHECK(outcome IN ('removed','absent','conflict','failed')),
 confirmed_at timestamptz
);
CREATE INDEX IF NOT EXISTS station_native_ban_pending ON station_native_ban_origin(server_id,penalty_id) WHERE outcome IS NULL;
ALTER TABLE station_native_ban_origin ADD COLUMN IF NOT EXISTS attempt_id uuid;
ALTER TABLE station_native_ban_origin ADD COLUMN IF NOT EXISTS sent_boot uuid;
ALTER TABLE station_native_ban_origin ADD COLUMN IF NOT EXISTS sent_at timestamptz;
ALTER TABLE station_native_ban_origin ADD COLUMN IF NOT EXISTS deliveries integer NOT NULL DEFAULT 0;
CREATE UNIQUE INDEX IF NOT EXISTS station_native_attempt ON station_native_ban_origin(attempt_id) WHERE attempt_id IS NOT NULL;

CREATE OR REPLACE VIEW station_branch_active AS
 SELECT b.id,b.name,b.workspace_id,b.leader,b.features,m.server_id
 FROM station_branch b JOIN station_branch_member m ON m.branch_id=b.id
 JOIN station_server s ON s.id=m.server_id JOIN station_server l ON l.id=b.leader
 WHERE b.enabled AND s.retired_at IS NULL AND l.retired_at IS NULL AND s.game_kind=l.game_kind
 AND EXISTS(SELECT FROM station_branch_member h WHERE h.branch_id=b.id AND h.server_id=b.leader);

CREATE OR REPLACE VIEW station_branch_peers AS
 SELECT a.id,a.leader,a.features,a.server_id AS source,b.server_id AS dest
 FROM station_branch_active a JOIN station_branch_active b ON a.id=b.id AND a.server_id<>b.server_id;

CREATE OR REPLACE VIEW station_direct_group_server AS
 SELECT workspace_id,group_id,server_id FROM station_workspace_group_server
 UNION
 SELECT g.workspace_id,g.group_id,s.id FROM station_workspace_group_sync g
 JOIN station_workspace_server w ON w.workspace_id=g.workspace_id
 JOIN station_server s ON s.id=w.server_id AND s.sync_group=g.sync_group
 WHERE s.sync_enabled AND s.retired_at IS NULL;

CREATE OR REPLACE VIEW station_effective_group_server AS
 SELECT workspace_id,group_id,server_id FROM station_direct_group_server
 UNION
 SELECT g.workspace_id,g.group_id,b.server_id FROM station_direct_group_server g
 JOIN station_branch_active b ON b.workspace_id=g.workspace_id AND b.leader=g.server_id
 WHERE 'web'=ANY(b.features);
CREATE OR REPLACE VIEW station_authorized_account AS
 SELECT gs.server_id,l.id AS account,a.name AS account_name,g.id AS team,g.name AS team_name,g.priority,g.permissions
 FROM station_effective_group_server gs JOIN station_workspace_group g ON g.id=gs.group_id
 JOIN station_workspace_member m ON m.workspace_id=g.workspace_id AND m.group_id=g.id
 JOIN station_workspace_login l ON l.email=m.email AND l.scope='00000000-0000-0000-0000-000000000000'
 JOIN station_account a ON a.id=l.id AND a.disabled_at IS NULL;
CREATE OR REPLACE VIEW station_identity_policy AS
 SELECT m.server_id,m.uid,m.bound_account,m.bound_group,
   (m.bound_account IS NOT NULL AND (a.account IS NULL OR m.binding_revoked)) AS suspended,
   CASE WHEN m.bound_account IS NULL THEN coalesce(g.rights,'{}')
        ELSE ARRAY(
          SELECT right_name FROM unnest(g.rights) right_name
          WHERE NOT m.binding_revoked AND 'native.panel'=ANY(a.permissions) AND
            CASE right_name WHEN 'teleport' THEN 'live.teleport'=ANY(a.permissions)
              WHEN 'bankick' THEN 'live.kick'=ANY(a.permissions) AND 'ban.issue'=ANY(a.permissions)
              WHEN 'giveitem' THEN 'native.giveitem'=ANY(a.permissions)
              WHEN 'forceclass' THEN 'native.forceclass'=ANY(a.permissions)
              WHEN 'other' THEN 'native.other'=ANY(a.permissions)
              ELSE false END)
   END AS rights,
   coalesce(g.panel_access,cardinality(g.rights)>0,false) AND
        (m.bound_account IS NULL OR (NOT m.binding_revoked AND coalesce('native.panel'=ANY(a.permissions),false))) AS panel_access,
   coalesce(g.reserved_slot,false) AND
        (m.bound_account IS NULL OR (NOT m.binding_revoked AND coalesce('native.reserved'=ANY(a.permissions),false))) AS reserved_slot
 FROM station_identity_member m LEFT JOIN station_identity_group g ON g.server_id=m.server_id AND g.id=m.group_id
 LEFT JOIN station_authorized_account a ON a.server_id=m.server_id AND a.account=m.bound_account AND a.team=m.bound_group;
-- A title-only edit never assigns a new identity or copies admin privileges.
ALTER TABLE station_identity_member ADD COLUMN IF NOT EXISTS hide_group_title boolean NOT NULL DEFAULT false;
CREATE TABLE IF NOT EXISTS station_title_override (
    server_id uuid NOT NULL REFERENCES station_server,
    uid bigint NOT NULL CHECK(uid>0),
    source_key text NOT NULL,
    revision integer NOT NULL DEFAULT 1,
    -- NULL follows the current source, [] explicitly hides its title.
    title jsonb CHECK(jsonb_typeof(title)='array'),
    PRIMARY KEY(server_id,uid,source_key)
);
-- Read normalized game configuration only. Credentials and unknown rights never enter the projection.
CREATE OR REPLACE VIEW station_branch_native AS
 SELECT n.server_id, u.uid::bigint AS uid, g.item->>'name' AS group_name,
   ARRAY(SELECT jsonb_array_elements_text(g.item->'rights')) AS rights,
   (g.item->>'panel')::boolean AS panel_access,(g.item->>'reservedSlot')::boolean AS reserved_slot,
   g.item->'title' AS title, count(*) OVER (PARTITION BY n.server_id,u.uid) AS matches,
   (g.item->>'number')::integer AS group_number
 FROM station_native_scan n JOIN station_server s ON s.id=n.server_id AND s.credential_revision=n.credential_revision
 CROSS JOIN LATERAL jsonb_array_elements(n.inventory->'groups') g(item)
 CROSS JOIN LATERAL jsonb_array_elements_text(g.item->'uids') u(uid);

CREATE OR REPLACE VIEW station_native_title AS
 SELECT n.*,o.title AS local_title,o.revision AS local_revision
 FROM station_branch_native n LEFT JOIN station_title_override o
 ON o.server_id=n.server_id AND o.uid=n.uid AND o.source_key='native:'||n.group_number
 WHERE n.matches=1
 AND NOT EXISTS(SELECT FROM station_identity_member m WHERE m.server_id=n.server_id AND m.uid=n.uid);

CREATE OR REPLACE VIEW station_branch_source AS
 SELECT m.server_id,m.uid,m.bound_account,m.bound_group,p.suspended,p.rights,p.panel_access,p.reserved_slot,
    CASE WHEN m.hide_group_title THEN '[]'::jsonb WHEN m.custom_title<>'[]' THEN m.custom_title ELSE coalesce(g.title,'[]') END AS title,
    g.name AS group_name,false AS native
 FROM station_identity_member m JOIN station_identity_policy p USING(server_id,uid)
 LEFT JOIN station_identity_group g ON g.id=m.group_id AND g.server_id=m.server_id
 UNION ALL
 SELECT n.server_id,n.uid,NULL::uuid,NULL::uuid,false,n.rights,n.panel_access,n.reserved_slot,coalesce(n.local_title,n.title),n.group_name,true
 FROM station_native_title n;

CREATE OR REPLACE VIEW station_branch_inherited AS
 SELECT b.server_id,m.uid,m.bound_account,m.bound_group,m.suspended,
    CASE WHEN 'admins'=ANY(b.features) THEN m.rights ELSE '{}'::text[] END AS rights,
    'admins'=ANY(b.features) AND m.panel_access AS panel_access,
    'admins'=ANY(b.features) AND m.reserved_slot AS reserved_slot,
    CASE WHEN 'titles'=ANY(b.features) THEN coalesce(o.title,m.title) ELSE '[]'::jsonb END AS title,
    m.group_name,m.native,b.leader,m.title AS original_title,o.title AS local_title,
    o.revision AS local_revision,b.id AS branch_id,'titles'=ANY(b.features) AS titles_enabled
 FROM station_branch_active b JOIN station_branch_source m ON m.server_id=b.leader
 LEFT JOIN station_title_override o ON o.server_id=b.server_id AND o.uid=m.uid
   AND o.source_key='branch:'||b.id||':'||b.leader
 WHERE b.server_id<>b.leader AND ('admins'=ANY(b.features) OR ('titles'=ANY(b.features) AND m.title<>'[]'))
 AND (NOT m.native OR 'native'=ANY(b.features))
 AND NOT EXISTS(SELECT FROM station_identity_member d WHERE d.server_id=b.server_id AND
   (d.uid=m.uid OR d.bound_account=m.bound_account))
 AND NOT EXISTS(SELECT FROM station_branch_native n WHERE n.server_id=b.server_id AND n.uid=m.uid)
 AND (m.bound_account IS NULL OR EXISTS(
    SELECT FROM station_authorized_account a WHERE a.server_id=b.server_id AND a.account=m.bound_account AND a.team=m.bound_group));

CREATE OR REPLACE VIEW station_game_identity AS
 SELECT m.server_id,m.uid,m.bound_account,m.bound_group,m.suspended,m.rights,m.panel_access,m.reserved_slot,
        m.title,m.group_name,NULL::uuid AS leader FROM station_branch_source m WHERE NOT m.native
 UNION ALL
 -- Keep restored native UIDs in policy so a withdrawal cannot remove the game's native admin entry.
 SELECT n.server_id,n.uid,NULL::uuid,NULL::uuid,false,n.rights,n.panel_access,n.reserved_slot,
        coalesce(n.local_title,n.title),n.group_name,NULL::uuid
 FROM station_native_title n WHERE n.local_revision IS NOT NULL
 UNION ALL
 SELECT m.server_id,m.uid,m.bound_account,m.bound_group,m.suspended,m.rights,m.panel_access,m.reserved_slot,
        m.title,m.group_name,m.leader FROM station_branch_inherited m;

CREATE OR REPLACE FUNCTION station_suspend_identity() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
 IF TG_TABLE_NAME='station_account' THEN
   UPDATE station_identity_member SET binding_revoked=true,revision=revision+1 WHERE bound_account=OLD.id AND NOT binding_revoked;
 ELSE
   UPDATE station_identity_member m SET binding_revoked=true,revision=revision+1
   FROM station_workspace_login l WHERE l.id=m.bound_account AND l.email=OLD.email AND m.bound_group=OLD.group_id AND NOT m.binding_revoked;
 END IF;
 RETURN NULL;
END $$;
CREATE OR REPLACE TRIGGER station_suspend_member_remove AFTER DELETE ON station_workspace_member
 FOR EACH ROW EXECUTE FUNCTION station_suspend_identity();
CREATE OR REPLACE TRIGGER station_suspend_member_move AFTER UPDATE OF group_id ON station_workspace_member
 FOR EACH ROW WHEN (NEW.group_id<>OLD.group_id) EXECUTE FUNCTION station_suspend_identity();
CREATE OR REPLACE TRIGGER station_suspend_account AFTER UPDATE OF disabled_at ON station_account
 FOR EACH ROW WHEN (NEW.disabled_at IS NOT NULL) EXECUTE FUNCTION station_suspend_identity();

CREATE TABLE IF NOT EXISTS station_ops_team (
 id uuid PRIMARY KEY,name text NOT NULL UNIQUE,duty text NOT NULL CHECK(duty IN ('observer','operator','supervisor')),
 version bigint NOT NULL DEFAULT 1
);
CREATE TABLE IF NOT EXISTS station_ops_team_member (
 team_id uuid REFERENCES station_ops_team ON DELETE CASCADE,account_id uuid REFERENCES station_account,PRIMARY KEY(team_id,account_id)
);
CREATE TABLE IF NOT EXISTS station_ops_team_server (
 team_id uuid REFERENCES station_ops_team ON DELETE CASCADE,server_id uuid REFERENCES station_server,PRIMARY KEY(team_id,server_id)
);
CREATE OR REPLACE VIEW station_ops_effective AS
 SELECT DISTINCT ON (account_id,server_id) account_id,server_id,duty
 FROM (
    SELECT account_id,server_id,duty FROM station_ops_grant
    UNION ALL
    SELECT m.account_id,s.server_id,t.duty FROM station_ops_team_member m
     JOIN station_ops_team t ON m.team_id=t.id JOIN station_ops_team_server s ON s.team_id=t.id
 ) combined ORDER BY account_id,server_id,CASE duty WHEN 'supervisor' THEN 3 WHEN 'operator' THEN 2 ELSE 1 END DESC;
CREATE TABLE IF NOT EXISTS station_fleet_request (
    actor uuid NOT NULL, request_id uuid NOT NULL, server_id uuid NOT NULL REFERENCES station_server,
    action text NOT NULL, revision bigint NOT NULL, PRIMARY KEY(actor,request_id)
);
CREATE TABLE IF NOT EXISTS station_lock_appeal (
    id uuid PRIMARY KEY, server_id uuid REFERENCES station_server NOT NULL,
    applicant uuid NOT NULL REFERENCES station_account, description text NOT NULL,
    created timestamptz NOT NULL DEFAULT now(), reviewed timestamptz,
    reviewer uuid REFERENCES station_account, decision text, comment text,
    CHECK(reviewer IS NULL OR reviewer<>applicant)
);
CREATE UNIQUE INDEX IF NOT EXISTS station_open_lock_appeal ON station_lock_appeal(server_id) WHERE reviewed IS NULL;

CREATE TABLE IF NOT EXISTS station_plugin_policy(
 game text PRIMARY KEY, minimum text, actor uuid REFERENCES station_account, revision bigint NOT NULL DEFAULT 0
);
INSERT INTO station_plugin_policy(game) VALUES ('classified') ON CONFLICT DO NOTHING;
CREATE TABLE IF NOT EXISTS station_plugin_requirement(
 server_id uuid PRIMARY KEY REFERENCES station_server, target text NOT NULL, actor uuid NOT NULL REFERENCES station_account,
 requested timestamptz NOT NULL DEFAULT now(), source text NOT NULL, release_id uuid REFERENCES station_release,
 verified timestamptz
);
ALTER TABLE station_server ADD COLUMN IF NOT EXISTS updater_seen timestamptz;
ALTER TABLE station_plugin_requirement ADD COLUMN IF NOT EXISTS initial_boot uuid;
ALTER TABLE station_plugin_requirement ADD COLUMN IF NOT EXISTS requested_digest text;
CREATE TABLE IF NOT EXISTS station_presence (
    server_id uuid NOT NULL REFERENCES station_server ON DELETE CASCADE,
    boot uuid NOT NULL, session_id uuid NOT NULL, player text NOT NULL,
    started timestamptz NOT NULL, confirmed timestamptz NOT NULL CHECK(confirmed>=started),
    PRIMARY KEY(server_id,boot,session_id,started)
);
CREATE INDEX IF NOT EXISTS station_presence_lookup ON station_presence(server_id,player,started);

CREATE TABLE IF NOT EXISTS station_panel_update (
    server_id uuid PRIMARY KEY REFERENCES station_server(id) ON DELETE CASCADE,
    job uuid UNIQUE NOT NULL, owner_id uuid NOT NULL, space uuid NOT NULL,
    revision bigint NOT NULL, binding_stamp text NOT NULL,
    initial_boot uuid NOT NULL, previous text NOT NULL, target text NOT NULL, digest text NOT NULL,
    phase text NOT NULL, detail text NOT NULL, resume boolean NOT NULL DEFAULT false, original_hash text,
    created timestamptz NOT NULL DEFAULT now(), changed timestamptz NOT NULL DEFAULT now(),
    finished boolean NOT NULL DEFAULT false
);

CREATE TABLE IF NOT EXISTS station_panel_binding (
    server_id uuid PRIMARY KEY REFERENCES station_server ON DELETE CASCADE,
    workspace_id uuid NOT NULL REFERENCES station_workspace ON DELETE CASCADE,
    revision bigint NOT NULL, endpoint text NOT NULL, daemon text NOT NULL, instance text NOT NULL,
    protected_key text NOT NULL, UNIQUE(daemon,instance)
);

-- Use the last reported version, independently of optional or completed rollout jobs.
CREATE OR REPLACE FUNCTION station_plugin_ok(sid uuid) RETURNS boolean
LANGUAGE sql STABLE AS $access$
 SELECT coalesce((SELECT CASE
    WHEN p.minimum IS NULL THEN true
    WHEN l.plugin_version ~ '^[0-9]{1,10}([.][0-9]{1,10}){2}([.][0-9]{1,10})?$'
      THEN (string_to_array(l.plugin_version,'.')::bigint[])[1:3] >= string_to_array(p.minimum,'.')::bigint[]
    ELSE false END
   FROM station_server s LEFT JOIN station_plugin_policy p ON p.game=s.game_kind
   LEFT JOIN station_live l ON l.server_id=s.id WHERE s.id=sid),false)
$access$;
CREATE OR REPLACE FUNCTION station_operable(sid uuid) RETURNS boolean
LANGUAGE sql STABLE AS $access$
 SELECT EXISTS(SELECT FROM station_server WHERE id=sid AND NOT center_locked AND station_plugin_ok(sid))
$access$;

ALTER TABLE station_penalty ADD COLUMN IF NOT EXISTS removed_at timestamptz;
CREATE OR REPLACE VIEW station_visible_penalty AS SELECT * FROM station_penalty WHERE removed_at IS NULL;
ALTER TABLE station_appeal ADD COLUMN IF NOT EXISTS intake_server uuid REFERENCES station_server;
ALTER TABLE station_appeal ADD COLUMN IF NOT EXISTS screenshots bytea[] NOT NULL DEFAULT '{}';
ALTER TABLE station_appeal ADD COLUMN IF NOT EXISTS screenshot_hashes text[] NOT NULL DEFAULT '{}';

-- The node only installs binaries bundled with its own release. The plugin
-- receives a separate, revocable credential restricted to the voice feed.
CREATE TABLE IF NOT EXISTS station_extension (
 server_id uuid NOT NULL REFERENCES station_server(id) ON DELETE CASCADE,
 plugin text NOT NULL,
 agent_seen timestamptz, writable boolean NOT NULL DEFAULT false,
 agent_build text, present boolean NOT NULL DEFAULT false,
 request_id uuid, requested_at timestamptz, operation text, result text,
 token_hash text, staged_hash text, staged_until timestamptz,
 version text, heartbeat timestamptz, listeners integer NOT NULL DEFAULT 0,
 PRIMARY KEY(server_id,plugin)
);

CREATE TABLE IF NOT EXISTS station_extension_grant (
 server_id uuid NOT NULL, plugin text NOT NULL, group_id uuid NOT NULL REFERENCES station_workspace_group(id) ON DELETE CASCADE,
 permissions text[] NOT NULL,
 PRIMARY KEY(server_id,plugin,group_id),
 FOREIGN KEY(server_id,plugin) REFERENCES station_extension(server_id,plugin) ON DELETE CASCADE
);

-- Moving a server to another workspace must not transfer plugin credentials or queued changes.
CREATE OR REPLACE FUNCTION station_detach_extension() RETURNS trigger LANGUAGE plpgsql AS $detach$
BEGIN
    IF TG_OP='DELETE' OR NEW.workspace_id IS DISTINCT FROM OLD.workspace_id OR NEW.server_id IS DISTINCT FROM OLD.server_id THEN
        DELETE FROM station_extension WHERE server_id=OLD.server_id;
    END IF;
    RETURN NULL;
END
$detach$;
CREATE OR REPLACE TRIGGER station_extension_detach
AFTER UPDATE OF workspace_id,server_id OR DELETE ON station_workspace_server
FOR EACH ROW EXECUTE FUNCTION station_detach_extension();

-- Pricing is evaluated on the server. Every order snapshots its scope and amount.
CREATE TABLE IF NOT EXISTS station_market_settings (
 singleton boolean PRIMARY KEY DEFAULT true CHECK(singleton),
 enabled boolean NOT NULL DEFAULT false, method text NOT NULL DEFAULT 'alipay',
 note text NOT NULL DEFAULT '', revision integer NOT NULL DEFAULT 1
);
INSERT INTO station_market_settings(singleton) VALUES(true) ON CONFLICT DO NOTHING;
CREATE TABLE IF NOT EXISTS station_market_listing (
 plugin text PRIMARY KEY, name text NOT NULL, version text NOT NULL, description text NOT NULL,
 author uuid REFERENCES station_account, cents integer NOT NULL CHECK(cents BETWEEN 0 AND 99999999),
 license text NOT NULL CHECK(license IN ('server','branch','owner','custom')),
 seats integer NOT NULL CHECK(seats BETWEEN 1 AND 100),
 revision integer NOT NULL DEFAULT 1, published boolean NOT NULL DEFAULT true,
 assembly_data bytea, views jsonb, digest text
);
INSERT INTO station_market_listing(plugin,name,version,description,cents,license,seats)
 VALUES('voice','游戏语音广播','1.0.0','游戏内实时喊话、录音、音频文件和文字播报',0,'server',1)
 ON CONFLICT DO NOTHING;
CREATE TABLE IF NOT EXISTS station_market_submission (
 id uuid PRIMARY KEY, author uuid NOT NULL REFERENCES station_account, plugin text NOT NULL,
 name text NOT NULL, version text NOT NULL, description text NOT NULL,
 cents integer NOT NULL, license text NOT NULL, seats integer NOT NULL,
 archive bytea NOT NULL, digest text NOT NULL, status text NOT NULL DEFAULT 'pending',
 created timestamptz NOT NULL DEFAULT now(), reviewed timestamptz, reviewer uuid REFERENCES station_account,
 note text NOT NULL DEFAULT ''
);
CREATE UNIQUE INDEX IF NOT EXISTS market_pending_plugin ON station_market_submission(plugin) WHERE status='pending';
CREATE TABLE IF NOT EXISTS station_market_order (
 id uuid PRIMARY KEY, buyer uuid NOT NULL REFERENCES station_account, plugin text NOT NULL REFERENCES station_market_listing,
 name text NOT NULL, cents integer NOT NULL CHECK(cents>0), license text NOT NULL, targets uuid[] NOT NULL,
 branch uuid, label text NOT NULL, method text NOT NULL, merchant text NOT NULL,
 status text NOT NULL DEFAULT 'pending' CHECK(status IN ('pending','paid','active','revoked','refunded','frozen')),
 created timestamptz NOT NULL DEFAULT now(), paid timestamptz, decided timestamptz, actor uuid REFERENCES station_account,
 trade text UNIQUE, note text NOT NULL DEFAULT ''
);
CREATE INDEX IF NOT EXISTS market_buyer ON station_market_order(buyer,plugin,status);
CREATE OR REPLACE FUNCTION station_market_allowed(sid uuid, product text)
RETURNS boolean LANGUAGE SQL STABLE AS $allow$
 SELECT EXISTS(
  SELECT FROM station_market_listing p JOIN station_workspace_server ws ON ws.server_id=sid
  JOIN station_workspace w ON w.id=ws.workspace_id
  WHERE p.plugin=product AND (p.cents=0 OR EXISTS(
   SELECT FROM station_market_order o WHERE o.buyer=w.owner_id AND o.plugin=product AND o.status='active'
    AND (o.license='owner' OR (o.license IN ('server','custom') AND sid=ANY(o.targets))
      OR (o.license='branch' AND EXISTS(SELECT FROM station_branch_active b
           WHERE b.id=o.branch AND b.workspace_id=w.id AND b.server_id=sid))))));
$allow$;

ALTER TABLE station_market_settings ADD COLUMN IF NOT EXISTS credentials bytea;
ALTER TABLE station_market_submission ADD COLUMN IF NOT EXISTS views jsonb;
ALTER TABLE station_market_listing ADD COLUMN IF NOT EXISTS downloads bigint NOT NULL DEFAULT 0;
CREATE TABLE IF NOT EXISTS station_developer (
 account_id uuid PRIMARY KEY REFERENCES station_account, display_name text NOT NULL, summary text NOT NULL,
 state text NOT NULL CHECK (state IN ('pending','approved','rejected')), note text NOT NULL DEFAULT '',
 submitted timestamptz NOT NULL DEFAULT now(), reviewer uuid REFERENCES station_account
);
ALTER TABLE station_market_listing ADD COLUMN IF NOT EXISTS recommended boolean NOT NULL DEFAULT false;
ALTER TABLE station_market_listing ADD COLUMN IF NOT EXISTS position integer NOT NULL DEFAULT 100;
ALTER TABLE station_market_submission ADD COLUMN IF NOT EXISTS ai_report text NOT NULL DEFAULT '';
ALTER TABLE station_market_submission ADD COLUMN IF NOT EXISTS ai_state text NOT NULL DEFAULT 'manual';
CREATE TABLE IF NOT EXISTS station_market_ai (
 singleton boolean PRIMARY KEY DEFAULT true CHECK(singleton), enabled boolean NOT NULL DEFAULT false,
 provider text NOT NULL DEFAULT 'qwen', model text NOT NULL DEFAULT 'qwen-plus',
 timeout_seconds integer NOT NULL DEFAULT 15, prompt text NOT NULL DEFAULT '',
 auto_reject boolean NOT NULL DEFAULT false, credential bytea, revision integer NOT NULL DEFAULT 1
);
INSERT INTO station_market_ai(singleton) VALUES(true) ON CONFLICT DO NOTHING;
CREATE TABLE IF NOT EXISTS station_market_skip (
 kind text NOT NULL CHECK(kind IN ('author','plugin')), value text NOT NULL,
 reason text NOT NULL, actor uuid NOT NULL, PRIMARY KEY(kind,value)
);
