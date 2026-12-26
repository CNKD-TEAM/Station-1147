// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: Apache-2.0
using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace Plugin.Station1147
{
    sealed class MapLocations
    {
        sealed class Point
        {
            public Guid Id;
            public NetRoom Room;
            public Vector3 Offset;
            public string Caption;
        }

        static readonly Dictionary<string, string> Names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            {"LC_012","轻收容区 · SCP-012"}, {"LC_372","轻收容区 · SCP-372"},
            {"LC_914","轻收容区 · SCP-914"}, {"LC_173","轻收容区 · SCP-173"},
            {"LC_Armory","轻收容区 · 军械库"}, {"LC_Cells","轻收容区 · 牢房"},
            {"LC_Archive","轻收容区 · 档案室"},
            {"LC_Closets","轻收容区 · 储物间"}, {"LC_Storage","轻收容区 · 仓库"},
            {"LC_TestRoom","轻收容区 · 实验室"}, {"LC_Toilets","轻收容区 · 洗手间"},
            {"HC_035","重收容区 · SCP-035"}, {"HC_096","重收容区 · SCP-096"},
            {"HC_106","重收容区 · SCP-106"}, {"HC_049","重收容区 · SCP-049"},
            {"HC_079","重收容区 · SCP-079"}, {"HC_HID","重收容区 · HID 房"},
            {"HC_Nuke","重收容区 · 核弹室"}, {"HC_Tesla","重收容区 · 特斯拉门"},
            {"HC_Stairs","重收容区 · 楼梯"}, {"EZ_Cafeteria","入口区 · 食堂"},
            {"EZ_Intercom","入口区 · 广播室"}, {"EZ_Medibay","入口区 · 医务室"},
            {"EZ_SRoom","入口区 · 服务器机房"}, {"AWRoom","弹头控制室"}
        };
        static readonly Vector3[] Offsets =
        {
            Vector3.zero, new Vector3(2,0,0), new Vector3(-2,0,0),
            new Vector3(0,0,2), new Vector3(0,0,-2)
        };
        readonly Dictionary<int, Point> points = new Dictionary<int, Point>();
        long nextSearch;

        public void Reset()
        {
            points.Clear();
            nextSearch = 0;
        }

        public void Refresh(long now)
        {
            if (now < nextSearch) return;
            nextSearch = now + 6;
            var active = new HashSet<int>();
            var rooms = UnityEngine.Object.FindObjectsByType<NetRoom>(FindObjectsSortMode.InstanceID);
            Array.Sort(rooms, (a,b) => Importance(b).CompareTo(Importance(a)));
            foreach (var room in rooms)
            {
                if (active.Count >= 48) break;
                if (room == null || room.roomObj == null || !room.roomObj.activeInHierarchy || Name(room).Length == 0) continue;
                int index = room.GetInstanceID();
                Point prior;
                Vector3 position;
                if (points.TryGetValue(index, out prior) && prior.Room == room && Floor(room, prior.Offset, out position))
                {
                    active.Add(index);
                    continue;
                }
                foreach (var offset in Offsets)
                {
                    if (!Floor(room, offset, out position)) continue;
                    points[index] = new Point { Id = Guid.NewGuid(), Room = room, Offset = offset, Caption = Name(room) };
                    active.Add(index);
                    break;
                }
            }
            foreach (var index in new List<int>(points.Keys))
                if (!active.Contains(index)) points.Remove(index);
        }

        public void WriteTo(StringBuilder output)
        {
            var names = new Dictionary<string, int>();
            foreach (var point in points.Values)
            {
                int sequence;
                names.TryGetValue(point.Caption, out sequence);
                names[point.Caption] = ++sequence;
                var name = LiveGame.Clip(point.Caption, 72, 70) + (sequence > 1 ? " #" + sequence : "");
                output.Append("L\t").Append(point.Id.ToString("D")).Append('\t').Append(LiveGame.Encode(name)).Append('\n');
            }
        }

        public string Teleport(Guid id, Player target)
        {
            foreach (var point in points.Values)
            {
                if (point.Id != id) continue;
                Vector3 landing;
                if (!Floor(point.Room, point.Offset, out landing)) return "location_unavailable";
                target.Teleport(landing, point.Room);
                return "invoked";
            }
            return "location_unavailable";
        }

        static bool Floor(NetRoom room, Vector3 offset, out Vector3 landing)
        {
            landing = Vector3.zero;
            if (room == null || room.roomObj == null || !room.roomObj.activeInHierarchy) return false;
            var root = room.roomObj.transform;
            RaycastHit hit;
            // The dedicated server may combine room floors into a shared mesh outside the room hierarchy.
            var anchor = root.TransformPoint(offset);
            if (!Physics.Raycast(anchor + Vector3.up * 2.5f, Vector3.down,
                out hit, 4.5f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) return false;
            if (hit.collider == null || hit.normal.y < .75f) return false;
            if (!hit.collider.transform.IsChildOf(root) && Math.Abs(hit.point.y - anchor.y) > .45f) return false;
            var floor = hit.point;
            if (Physics.CheckCapsule(floor + Vector3.up * .42f, floor + Vector3.up * 1.6f, .32f,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) return false;
            landing = floor + Vector3.up * .25f;
            return true;
        }

        static int Importance(NetRoom room)
        {
            return room != null && Names.ContainsKey((room.roomName ?? "").Trim()) ? 1 : 0;
        }

        public static string Zone(NetRoom room)
        {
            if (room == null) return null;
            string name = (room.roomName ?? "").Trim();
            if (name.StartsWith("LC_", StringComparison.OrdinalIgnoreCase)) return "light";
            if (name.StartsWith("HC_", StringComparison.OrdinalIgnoreCase)) return "heavy";
            if (name.StartsWith("EZ_", StringComparison.OrdinalIgnoreCase)) return "entrance";
            return null;
        }

        public static string Name(NetRoom room)
        {
            if (room == null) return "";
            var raw = (room.roomName ?? "").Replace("(Clone)", "").Trim();
            if (string.IsNullOrWhiteSpace(raw)) return "";
            string translated;
            if (Names.TryGetValue(raw, out translated)) return translated;
            if (room.roomObj != null && Names.TryGetValue(room.roomObj.name.Replace("(Clone)", "").Trim(), out translated))
                return translated;
            return raw;
        }
    }
}
