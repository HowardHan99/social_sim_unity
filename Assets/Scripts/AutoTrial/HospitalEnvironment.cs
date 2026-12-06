using System.Collections.Generic;
using UnityEngine;

namespace SEAN.AutoTrial
{
    /// <summary>
    /// --environment hospital: an indoor hospital ward corridor generated around the scripted-robot
    /// encounter (same frame as CommercialEnvironment: x m along the robot's line from its start, z m
    /// to its left). Speckled vinyl floor with a coloured wayfinding stripe, pale walls with wooden
    /// handrails and bumper strips, a tiled ceiling with light panels, ward doors on both sides (open
    /// ones show a lit patient room with a bed), room numbers, hanging direction signs, hand-sanitiser
    /// and extinguisher boxes, double doors at the far end.
    ///
    /// Corridor: right wall at z = -wR, left wall at z = +wL (default 1.5 / 1.6, a 3.1 m corridor;
    /// --element width:right=..,left=..). Walls and every element carry BoxColliders (SFAgent's wall
    /// force and the robot's depth camera see them). Elements (--element kind:k=v,...):
    ///   station:x=..           nurses' station in a 1.3 m alcove on the left wall
    ///   chairs:x=..,n=4,side=r waiting chairs against a wall (0.55 m deep)
    ///   wheelchair:x=..,z=..,yaw=..   parked wheelchair
    ///   bed:x=..,z=..,yaw=..   hospital bed / gurney parked along a wall
    ///   cart:x=..,z=..         medication / linen cart
    ///   ivpole:x=..,z=..       IV drip stand
    ///   door:x=..,side=l|r     force an open door (room visible) at that bay
    ///   width:right=..,left=.. corridor half widths
    ///   clear:x0,x1,z0,z1      keep-clear zone (no wall furniture placed there)
    /// </summary>
    public static class HospitalEnvironment
    {
        public const string Name = "hospital";
        public static bool IsHospital(string env) { return env == Name; }

        private const float X0 = -10f, X1 = 62f, H = 2.85f, Bay = 4.2f;
        private static Transform root;
        private static float wR = 1.5f, wL = 1.6f;
        private static Font font;
        private static Material textMat;
        private static readonly Dictionary<string, Material> mats = new Dictionary<string, Material>();
        private static readonly List<Vector2> openDoors = new List<Vector2>();   // (door centre x, side +1 left / -1 right)
        private static readonly List<float> stations = new List<float>();
        private static readonly List<Vector4> clear = new List<Vector4>();

        private class El
        {
            public string kind; public Dictionary<string, string> kv = new Dictionary<string, string>();
            public float F(string k, float d) { return kv.TryGetValue(k, out var s) && float.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var f) ? f : d; }
            public string S(string k, string d) { return kv.TryGetValue(k, out var s) ? s : d; }
        }

        private static List<El> Parse(string elements)
        {
            var list = new List<El>();
            if (string.IsNullOrEmpty(elements)) { return list; }
            foreach (var raw in elements.Split(';'))
            {
                var s = raw.Trim();
                if (s.Length == 0) { continue; }
                var e = new El();
                int c = s.IndexOf(':');
                e.kind = c < 0 ? s : s.Substring(0, c);
                if (c >= 0)
                {
                    foreach (var kv in s.Substring(c + 1).Split(','))
                    {
                        int q = kv.IndexOf('=');
                        if (q > 0) { e.kv[kv.Substring(0, q).Trim()] = kv.Substring(q + 1).Trim(); }
                    }
                }
                list.Add(e);
            }
            return list;
        }

        public static GameObject Build(Vector3 robotPos, Vector3 travel, string elements = "")
        {
            var els = Parse(elements);
            wR = 1.5f; wL = 1.6f;
            openDoors.Clear(); clear.Clear(); stations.Clear();
            foreach (var e in els)
            {
                if (e.kind == "width") { wR = e.F("right", wR); wL = e.F("left", wL); }
                if (e.kind == "door") { openDoors.Add(new Vector2(e.F("x", 0f), e.S("side", "l") == "r" ? -1f : 1f)); }
                if (e.kind == "clear") { clear.Add(new Vector4(e.F("x0", 0), e.F("x1", 0), e.F("z0", 0), e.F("z1", 0))); }
                if (e.kind == "station") { stations.Add(e.F("x", 10f)); clear.Add(new Vector4(e.F("x", 10f) - 2.2f, e.F("x", 10f) + 2.2f, 0f, 9f)); }
                if (e.kind == "chairs")
                {
                    float x = e.F("x", 10f), clen = e.F("n", 4f) * 0.6f;
                    bool right = e.S("side", "r") == "r";
                    clear.Add(new Vector4(x - 0.5f, x + clen + 0.5f, right ? -9f : 0f, right ? 0f : 9f));
                }
            }
            travel.y = 0f; travel.Normalize();
            var go = new GameObject("HospitalEnvironment");
            root = go.transform;
            root.SetPositionAndRotation(new Vector3(robotPos.x, 0f, robotPos.z), Quaternion.LookRotation(travel, Vector3.up));
            font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            textMat = null;
            if (font != null) { font.RequestCharactersInTexture("ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789 <>'-", 96); }

            float len = X1 - X0, cx = (X0 + X1) * 0.5f;
            // floor: speckled vinyl, a blue wayfinding stripe on the left half
            var floor = Box("Floor", new Vector3(cx, -0.05f, (wL - wR) * 0.5f), new Vector3(len, 0.1f, wL + wR + 0.2f), VinylMat(), true);
            Tile(floor, (wL + wR) / 1.5f, len / 1.5f);
            Box("WayStripe", new Vector3(cx, 0.002f, wL - 0.55f), new Vector3(len, 0.004f, 0.12f), Mat(new Color(0.16f, 0.42f, 0.70f), 0.35f), false);
            Box("WayStripe2", new Vector3(cx, 0.002f, wL - 0.75f), new Vector3(len, 0.004f, 0.05f), Mat(new Color(0.20f, 0.62f, 0.45f), 0.35f), false);

            // ceiling: tiles + light panels
            Box("Ceiling", new Vector3(cx, H + 0.05f, (wL - wR) * 0.5f), new Vector3(len, 0.1f, wL + wR + 0.2f), CeilingMat(), false);
            var panel = Emissive(new Color(1f, 0.99f, 0.95f), 1.4f);
            for (float x = X0 + 1.2f; x < X1; x += 2.4f)
            {
                Box("LightPanel", new Vector3(x, H - 0.005f, (wL - wR) * 0.5f), new Vector3(1.18f, 0.02f, 0.58f), panel, false);
            }

            int bay = 0;
            for (int side = 0; side < 2; side++)
            {
                float sg = side == 0 ? 1f : -1f;             // +1 = left wall
                float zw = side == 0 ? wL : -wR;
                // doors first (which are open decides the wall gaps), then the wall runs between the gaps
                var doors = new List<(float x, bool open, int bay)>();
                var gaps = new List<Vector3>();
                if (side == 0) { foreach (float st in stations) { gaps.Add(new Vector3(st - 2.1f, st + 2.1f, 0f)); } }
                for (float x = X0 + 1.4f; x + Bay <= X1; x += Bay)
                {
                    float dx = x + (side == 0 ? 0f : Bay * 0.5f);   // the two sides' doors are staggered
                    if (dx + 1.3f > X1 || Blocked(dx - 0.2f, dx + 1.4f, zw)) { bay++; continue; }
                    bool open = (Hash(bay) % 5 == 0 && dx > 3f);
                    foreach (var od in openDoors) { if (od.y == sg && Mathf.Abs(od.x - (dx + 0.625f)) < 1.2f) { open = true; } }
                    doors.Add((dx, open, bay));
                    if (open) { gaps.Add(new Vector3(dx, dx + 1.25f, 1f)); }
                    bay++;
                }
                Walls(zw, sg, gaps);
                foreach (var d in doors)
                {
                    Door(d.x, zw, sg, 200 + (side == 0 ? 2 : 1) + d.bay * 2, d.open);
                    if (Hash(d.bay + 31) % 3 == 0 && !Blocked(d.x + 2.0f, d.x + 2.6f, zw)) { Sanitiser(d.x + 2.3f, zw, sg); }
                }
            }
            // hanging direction signs and exit signs
            for (float x = X0 + 9f; x < X1 - 4f; x += 14f)
            {
                HangSign(x, "<  RADIOLOGY      WARD B  >", new Color(0.12f, 0.30f, 0.55f));
            }
            Extinguisher(X0 + 16.5f, -wR, -1f);
            Extinguisher(X0 + 38.5f, wL, 1f);
            // far end: double doors with windows, near end: plain wall
            EndDoors(X1);
            Box("EndWallNear", new Vector3(X0 - 0.15f, H * 0.5f, (wL - wR) * 0.5f), new Vector3(0.3f, H, wL + wR), WallMat(), true);

            foreach (var e in els)
            {
                switch (e.kind)
                {
                    case "station": Station(e.F("x", 10f)); break;
                    case "chairs": Chairs(e.F("x", 10f), Mathf.RoundToInt(e.F("n", 4f)), e.S("side", "r") == "r"); break;
                    case "wheelchair": Wheelchair(new Vector3(e.F("x", 10f), 0f, e.F("z", -1.1f)), e.F("yaw", 0f)); break;
                    case "bed": Bed(new Vector3(e.F("x", 10f), 0f, e.F("z", -1.05f)), e.F("yaw", 0f)); break;
                    case "cart": Cart(new Vector3(e.F("x", 10f), 0f, e.F("z", 1.25f)), e.F("yaw", 0f)); break;
                    case "ivpole": IvPole(new Vector3(e.F("x", 10f), 0f, e.F("z", 1.2f))); break;
                }
            }
            Relight();
            int hidden = HidePlaza();
            Debug.Log($"[Hospital] built: corridor {wL + wR:F1} m (right {wR:F2}, left {wL:F2}), {bay} door bays, {els.Count} elements, {hidden} plaza renderers hidden");
            return go;
        }

        private static int Hash(int i) { unchecked { uint h = (uint)i * 2654435761u; h ^= h >> 13; return (int)(h % 1000); } }

        private static bool Blocked(float x0, float x1, float zw)
        {
            foreach (var c in clear)
            {
                bool zHit = zw > 0 ? c.w > zw - 0.9f : c.z < zw + 0.9f;
                if (zHit && x1 > c.x && x0 < c.y) { return true; }
            }
            return false;
        }

        // ---- walls ----

        /// <summary>Wall run along one side, broken at the gaps (x0, x1): open doorways (lintel kept above
        /// them) and the nurses' station alcove.</summary>
        private static void Walls(float zw, float sg, List<Vector3> gaps)
        {
            var wall = WallMat();
            var guard = Mat(new Color(0.72f, 0.80f, 0.82f), 0.35f);
            var skirt = Mat(new Color(0.30f, 0.33f, 0.36f), 0.3f);
            var bump = Mat(new Color(0.55f, 0.58f, 0.60f), 0.5f);
            var wood = Mat(new Color(0.62f, 0.45f, 0.30f), 0.45f);
            var steel = Mat(new Color(0.75f, 0.76f, 0.78f), 0.7f);
            gaps.Sort((p, q) => p.x.CompareTo(q.x));
            float cur = X0;
            var runs = new List<Vector2>();
            foreach (var g in gaps)
            {
                if (g.x > cur) { runs.Add(new Vector2(cur, g.x)); }
                // lintel above a doorway (z = 1 marks a door, 0 the station alcove which has its own walls)
                if (g.z > 0.5f) { Box("Lintel", new Vector3((g.x + g.y) * 0.5f, (2.23f + H) * 0.5f, zw + sg * 0.1f), new Vector3(g.y - g.x, H - 2.23f, 0.2f), wall, false); }
                cur = Mathf.Max(cur, g.y);
            }
            if (cur < X1) { runs.Add(new Vector2(cur, X1)); }
            foreach (var r in runs)
            {
                float len = r.y - r.x, cx = (r.x + r.y) * 0.5f;
                if (len < 0.01f) { continue; }
                Box("Wall", new Vector3(cx, H * 0.5f, zw + sg * 0.1f), new Vector3(len, H, 0.2f), wall, true);
                Box("WallGuard", new Vector3(cx, 0.55f, zw - sg * 0.006f), new Vector3(len, 0.7f, 0.012f), guard, false);
                Box("Skirting", new Vector3(cx, 0.05f, zw - sg * 0.012f), new Vector3(len, 0.1f, 0.024f), skirt, false);
                Box("Bumper", new Vector3(cx, 0.32f, zw - sg * 0.03f), new Vector3(len, 0.12f, 0.05f), bump, false);
                if (len > 0.5f)
                {
                    Box("Handrail", new Vector3(cx, 0.92f, zw - sg * 0.075f), new Vector3(len - 0.1f, 0.07f, 0.06f), wood, false);
                    for (float x = r.x + 0.3f; x < r.y - 0.1f; x += 1.2f)
                    {
                        Box("RailBracket", new Vector3(x, 0.88f, zw - sg * 0.04f), new Vector3(0.03f, 0.03f, 0.08f), steel, false);
                    }
                }
            }
        }

        private static void Door(float x, float zw, float sg, int number, bool open)
        {
            // frame flush with the wall, 1.2 m leaf (bed-width ward door), number plate beside
            float w = 1.25f, h = 2.15f;
            var frameM = Mat(new Color(0.42f, 0.46f, 0.50f), 0.4f);
            float cxd = x + w * 0.5f;
            Box("DoorFrameL", new Vector3(x - 0.04f, h * 0.5f, zw - sg * 0.02f), new Vector3(0.08f, h, 0.06f), frameM, false);
            Box("DoorFrameR", new Vector3(x + w + 0.04f, h * 0.5f, zw - sg * 0.02f), new Vector3(0.08f, h, 0.06f), frameM, false);
            Box("DoorFrameT", new Vector3(cxd, h + 0.04f, zw - sg * 0.02f), new Vector3(w + 0.16f, 0.08f, 0.06f), frameM, false);
            var leafM = Mat(new Color(0.78f, 0.66f, 0.50f), 0.35f);
            var glass = Mat(new Color(0.55f, 0.65f, 0.70f), 0.9f);
            if (!open)
            {
                Box("DoorLeaf", new Vector3(cxd, h * 0.5f, zw - sg * 0.01f), new Vector3(w, h, 0.05f), leafM, false);
                Box("DoorWindow", new Vector3(cxd - 0.25f, 1.45f, zw - sg * 0.04f), new Vector3(0.14f, 0.6f, 0.01f), glass, false);
                Box("DoorKick", new Vector3(cxd, 0.15f, zw - sg * 0.04f), new Vector3(w - 0.04f, 0.3f, 0.01f), Mat(new Color(0.7f, 0.71f, 0.73f), 0.7f), false);
                Box("DoorHandle", new Vector3(x + w - 0.12f, 1.02f, zw - sg * 0.07f), new Vector3(0.16f, 0.03f, 0.03f), Mat(new Color(0.8f, 0.8f, 0.82f), 0.8f), false);
            }
            else
            {
                // leaf swung into the room against its side wall, the room behind lit, a bed inside
                Box("DoorLeafOpen", new Vector3(x + 0.03f, h * 0.5f, zw + sg * (w * 0.5f + 0.05f)), new Vector3(0.05f, h, w), leafM, false);
                var room = Mat(new Color(0.90f, 0.89f, 0.85f), 0.15f);
                float rz = zw + sg * 2.2f;
                Box("RoomBack", new Vector3(cxd, H * 0.5f, zw + sg * 4.2f), new Vector3(4f, H, 0.1f), room, false);
                Box("RoomSideA", new Vector3(cxd - 2f, H * 0.5f, rz), new Vector3(0.1f, H, 4.2f), room, false);
                Box("RoomSideB", new Vector3(cxd + 2f, H * 0.5f, rz), new Vector3(0.1f, H, 4.2f), room, false);
                Box("RoomFloor", new Vector3(cxd, -0.04f, rz), new Vector3(4f, 0.08f, 4.2f), VinylMat(), false);
                Box("RoomCeiling", new Vector3(cxd, H + 0.05f, rz), new Vector3(4f, 0.1f, 4.2f), CeilingMat(), false);
                Box("RoomLight", new Vector3(cxd, H - 0.01f, rz), new Vector3(1.2f, 0.02f, 0.6f), Emissive(new Color(1f, 0.98f, 0.93f), 1.2f), false);
                Box("RoomWindow", new Vector3(cxd, 1.5f, zw + sg * 4.14f), new Vector3(2.2f, 1.2f, 0.02f), Emissive(new Color(0.75f, 0.85f, 0.95f), 0.9f), false);
                Bed(new Vector3(cxd + 0.6f, 0f, zw + sg * 3.0f), 90f, false);
                var l = new GameObject("RoomLamp").AddComponent<Light>();
                l.transform.SetParent(root, false);
                l.transform.localPosition = Local(new Vector3(cxd, H - 0.3f, rz));
                l.type = LightType.Point; l.range = 4.5f; l.intensity = 0.8f; l.color = new Color(1f, 0.97f, 0.9f); l.shadows = LightShadows.None;
            }
            // room number plate and a small name slot
            Plate(x + w + 0.3f, 1.55f, zw, sg, number.ToString(), new Color(0.15f, 0.30f, 0.55f), 0.28f);
        }

        private static void Plate(float x, float y, float zw, float sg, string text, Color bg, float width)
        {
            Box("Plate", new Vector3(x, y, zw - sg * 0.015f), new Vector3(width, 0.16f, 0.02f), Mat(bg, 0.3f), false);
            Text(text, new Vector3(x, y, zw - sg * 0.03f), new Vector3(0f, 0f, -sg), 0.018f, Color.white);
        }

        private static void HangSign(float x, string text, Color bg)
        {
            float zc = (wL - wR) * 0.5f;
            Box("HangSign", new Vector3(x, H - 0.42f, zc), new Vector3(0.05f, 0.3f, 2.4f), Mat(bg, 0.3f), false);
            var steel = Mat(new Color(0.7f, 0.7f, 0.72f), 0.7f);
            Box("HangRod", new Vector3(x, H - 0.13f, zc - 0.9f), new Vector3(0.015f, 0.26f, 0.015f), steel, false);
            Box("HangRod", new Vector3(x, H - 0.13f, zc + 0.9f), new Vector3(0.015f, 0.26f, 0.015f), steel, false);
            Text(text, new Vector3(x - 0.03f, H - 0.42f, zc), new Vector3(-1f, 0f, 0f), 0.022f, Color.white);
            Text(text.Replace("<", "#").Replace(">", "<").Replace("#", ">"), new Vector3(x + 0.03f, H - 0.42f, zc), new Vector3(1f, 0f, 0f), 0.022f, Color.white);
        }

        private static void Sanitiser(float x, float zw, float sg)
        {
            Box("Sanitiser", new Vector3(x, 1.25f, zw - sg * 0.06f), new Vector3(0.12f, 0.24f, 0.1f), Mat(new Color(0.93f, 0.93f, 0.94f), 0.5f), false);
            Box("SanitiserBtn", new Vector3(x, 1.2f, zw - sg * 0.115f), new Vector3(0.06f, 0.05f, 0.012f), Mat(new Color(0.15f, 0.45f, 0.75f), 0.5f), false);
        }

        private static void Extinguisher(float x, float zw, float sg)
        {
            Box("ExtCabinet", new Vector3(x, 0.95f, zw - sg * 0.09f), new Vector3(0.4f, 0.75f, 0.18f), Mat(new Color(0.75f, 0.10f, 0.08f), 0.5f), false);
            Box("ExtGlass", new Vector3(x, 0.95f, zw - sg * 0.185f), new Vector3(0.32f, 0.6f, 0.01f), Mat(new Color(0.7f, 0.75f, 0.78f), 0.95f), false);
        }

        private static void EndDoors(float x)
        {
            float zc = (wL - wR) * 0.5f, w = wL + wR;
            Box("EndWall", new Vector3(x + 0.15f, H * 0.5f, zc), new Vector3(0.3f, H, w), WallMat(), true);
            var leaf = Mat(new Color(0.55f, 0.66f, 0.72f), 0.4f);
            var glass = Mat(new Color(0.65f, 0.75f, 0.8f), 0.92f);
            for (int k = -1; k <= 1; k += 2)
            {
                Box("EndDoor", new Vector3(x - 0.02f, 1.08f, zc + k * 0.62f), new Vector3(0.05f, 2.15f, 1.2f), leaf, false);
                Box("EndDoorWin", new Vector3(x - 0.05f, 1.4f, zc + k * 0.62f), new Vector3(0.01f, 0.7f, 0.7f), glass, false);
                Box("EndDoorPush", new Vector3(x - 0.07f, 1.0f, zc + k * 0.62f), new Vector3(0.03f, 0.05f, 0.9f), Mat(new Color(0.8f, 0.8f, 0.82f), 0.8f), false);
            }
            Box("EndSignBox", new Vector3(x - 0.05f, 2.45f, zc), new Vector3(0.06f, 0.28f, 1.6f), Mat(new Color(0.12f, 0.30f, 0.55f), 0.3f), false);
            Text("WARD B", new Vector3(x - 0.09f, 2.45f, zc), new Vector3(-1f, 0f, 0f), 0.03f, Color.white);
            Box("ExitSign", new Vector3(x - 0.05f, 2.72f, zc + 1.0f), new Vector3(0.05f, 0.14f, 0.36f), Emissive(new Color(0.1f, 0.65f, 0.25f), 1.2f), false);
        }

        // ---- elements ----

        private static void Station(float x)
        {
            // alcove 1.3 m deep in the left wall, counter flush with the corridor wall line
            float d = 1.3f, w = 4.2f, zb = wL + d;
            var wall = WallMat();
            Box("StationBack", new Vector3(x, H * 0.5f, zb + 0.1f), new Vector3(w, H, 0.2f), wall, true);
            Box("StationSideA", new Vector3(x - w * 0.5f, H * 0.5f, wL + d * 0.5f), new Vector3(0.2f, H, d), wall, true);
            Box("StationSideB", new Vector3(x + w * 0.5f, H * 0.5f, wL + d * 0.5f), new Vector3(0.2f, H, d), wall, true);
            Box("StationFloor", new Vector3(x, -0.04f, wL + d * 0.5f), new Vector3(w, 0.08f, d), VinylMat(), false);
            Box("StationCeil", new Vector3(x, H + 0.05f, wL + d * 0.5f), new Vector3(w, 0.1f, d), CeilingMat(), false);
            var counter = Mat(new Color(0.85f, 0.86f, 0.88f), 0.4f);
            var top = Mat(new Color(0.42f, 0.30f, 0.22f), 0.55f);
            Box("Counter", new Vector3(x, 0.55f, wL + 0.25f), new Vector3(w - 0.6f, 1.1f, 0.35f), counter, true);
            Box("CounterTop", new Vector3(x, 1.12f, wL + 0.2f), new Vector3(w - 0.5f, 0.04f, 0.5f), top, false);
            Box("Desk", new Vector3(x, 0.74f, wL + 0.75f), new Vector3(w - 0.6f, 0.04f, 0.6f), top, false);
            var dark = Mat(new Color(0.08f, 0.08f, 0.09f), 0.6f);
            for (int k = -1; k <= 1; k += 2)
            {
                Box("Monitor", new Vector3(x + k * 0.8f, 1.0f, wL + 0.85f), new Vector3(0.5f, 0.32f, 0.04f), dark, false);
                Box("Screen", new Vector3(x + k * 0.8f, 1.0f, wL + 0.83f), new Vector3(0.46f, 0.28f, 0.005f), Emissive(new Color(0.55f, 0.7f, 0.85f), 0.8f), false);
            }
            Box("StationSign", new Vector3(x, 2.3f, wL + 0.05f), new Vector3(1.8f, 0.3f, 0.05f), Mat(new Color(0.12f, 0.30f, 0.55f), 0.3f), false);
            Text("NURSES' STATION", new Vector3(x, 2.3f, wL + 0.02f), new Vector3(0f, 0f, -1f), 0.024f, Color.white);
            Box("Shelves", new Vector3(x + 1.4f, 1.5f, zb - 0.15f), new Vector3(1.0f, 1.4f, 0.3f), Mat(new Color(0.75f, 0.75f, 0.73f), 0.3f), false);
            Box("Binders", new Vector3(x + 1.4f, 1.7f, zb - 0.2f), new Vector3(0.9f, 0.28f, 0.22f), Mat(new Color(0.20f, 0.35f, 0.60f), 0.3f), false);
        }

        private static void Chairs(float x, int n, bool right)
        {
            float zw = right ? -wR : wL, sg = right ? -1f : 1f;
            var seat = Mat(new Color(0.20f, 0.42f, 0.55f), 0.35f);
            var steel = Mat(new Color(0.6f, 0.62f, 0.64f), 0.7f);
            for (int i = 0; i < n; i++)
            {
                float cx = x + 0.3f + i * 0.6f;
                Box("ChairSeat", new Vector3(cx, 0.45f, zw - sg * 0.3f), new Vector3(0.52f, 0.06f, 0.46f), seat, false);
                Box("ChairBack", new Vector3(cx, 0.75f, zw - sg * 0.08f), new Vector3(0.52f, 0.5f, 0.05f), seat, false);
            }
            Box("ChairBeam", new Vector3(x + n * 0.3f, 0.38f, zw - sg * 0.3f), new Vector3(n * 0.6f, 0.05f, 0.08f), steel, false);
            Box("ChairLeg", new Vector3(x + 0.15f, 0.19f, zw - sg * 0.3f), new Vector3(0.05f, 0.38f, 0.4f), steel, false);
            Box("ChairLeg", new Vector3(x + n * 0.6f - 0.15f, 0.19f, zw - sg * 0.3f), new Vector3(0.05f, 0.38f, 0.4f), steel, false);
            var col = Box("ChairsCollider", new Vector3(x + n * 0.3f, 0.5f, zw - sg * 0.28f), new Vector3(n * 0.6f, 1f, 0.56f), seat, true);
            col.GetComponent<Renderer>().enabled = false;
        }

        private static GameObject Group(string name, Vector3 p, float yaw)
        {
            var g = new GameObject(name);
            g.transform.SetParent(root, false);
            g.transform.localPosition = Local(p);
            g.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
            return g;
        }

        // parts in the group's own frame (x along, y up, z left), same convention as Box
        private static GameObject Part(Transform g, PrimitiveType t, Vector3 c, Vector3 size, Material m, Vector3 euler = default(Vector3))
        {
            var p = GameObject.CreatePrimitive(t);
            Object.Destroy(p.GetComponent<Collider>());
            p.transform.SetParent(g, false);
            p.transform.localPosition = Local(c);
            p.transform.localRotation = Quaternion.Euler(euler);
            p.transform.localScale = t == PrimitiveType.Cube ? new Vector3(size.z, size.y, size.x) : size;
            p.GetComponent<Renderer>().sharedMaterial = m;
            return p;
        }

        private static void Collide(Transform g, Vector3 c, Vector3 size)
        {
            var b = g.gameObject.AddComponent<BoxCollider>();
            b.center = Local(c);
            b.size = new Vector3(size.z, size.y, size.x);
        }

        private static void Wheelchair(Vector3 p, float yaw)
        {
            var g = Group("Wheelchair", p, yaw).transform;
            var frame = Mat(new Color(0.12f, 0.13f, 0.14f), 0.6f);
            var chrome = Mat(new Color(0.78f, 0.79f, 0.8f), 0.85f);
            var fabric = Mat(new Color(0.10f, 0.18f, 0.32f), 0.2f);
            Part(g, PrimitiveType.Cube, new Vector3(0f, 0.5f, 0f), new Vector3(0.45f, 0.05f, 0.44f), fabric);
            Part(g, PrimitiveType.Cube, new Vector3(-0.22f, 0.75f, 0f), new Vector3(0.04f, 0.45f, 0.42f), fabric);
            for (int k = -1; k <= 1; k += 2)
            {
                Part(g, PrimitiveType.Cylinder, new Vector3(-0.08f, 0.3f, k * 0.29f), new Vector3(0.6f, 0.015f, 0.6f), frame, new Vector3(0f, 0f, 90f));
                Part(g, PrimitiveType.Cylinder, new Vector3(-0.08f, 0.3f, k * 0.31f), new Vector3(0.5f, 0.01f, 0.5f), chrome, new Vector3(0f, 0f, 90f));
                Part(g, PrimitiveType.Cylinder, new Vector3(0.26f, 0.07f, k * 0.2f), new Vector3(0.13f, 0.02f, 0.13f), frame, new Vector3(0f, 0f, 90f));
                Part(g, PrimitiveType.Cube, new Vector3(0f, 0.65f, k * 0.24f), new Vector3(0.4f, 0.03f, 0.04f), frame);
                Part(g, PrimitiveType.Cube, new Vector3(-0.27f, 0.95f, k * 0.2f), new Vector3(0.12f, 0.03f, 0.03f), frame);
                Part(g, PrimitiveType.Cube, new Vector3(0.3f, 0.25f, k * 0.12f), new Vector3(0.03f, 0.35f, 0.03f), chrome, new Vector3(0f, 0f, 0f));
                Part(g, PrimitiveType.Cube, new Vector3(0.32f, 0.08f, k * 0.12f), new Vector3(0.12f, 0.02f, 0.1f), frame);
            }
            Collide(g, new Vector3(0f, 0.5f, 0f), new Vector3(0.75f, 1f, 0.65f));
        }

        private static void Bed(Vector3 p, float yaw, bool collider = true)
        {
            var g = Group("HospitalBed", p, yaw).transform;
            var frame = Mat(new Color(0.82f, 0.83f, 0.85f), 0.5f);
            var mattress = Mat(new Color(0.30f, 0.55f, 0.62f), 0.3f);
            var sheet = Mat(new Color(0.95f, 0.95f, 0.96f), 0.2f);
            var dark = Mat(new Color(0.15f, 0.15f, 0.16f), 0.5f);
            Part(g, PrimitiveType.Cube, new Vector3(0f, 0.5f, 0f), new Vector3(2.05f, 0.1f, 0.92f), frame);
            Part(g, PrimitiveType.Cube, new Vector3(0f, 0.62f, 0f), new Vector3(1.95f, 0.14f, 0.86f), mattress);
            Part(g, PrimitiveType.Cube, new Vector3(0.15f, 0.7f, 0f), new Vector3(1.5f, 0.03f, 0.88f), sheet);
            Part(g, PrimitiveType.Cube, new Vector3(-0.8f, 0.72f, 0f), new Vector3(0.35f, 0.1f, 0.6f), sheet);
            Part(g, PrimitiveType.Cube, new Vector3(-1.03f, 0.8f, 0f), new Vector3(0.05f, 0.55f, 0.92f), frame);
            Part(g, PrimitiveType.Cube, new Vector3(1.03f, 0.7f, 0f), new Vector3(0.05f, 0.4f, 0.92f), frame);
            for (int k = -1; k <= 1; k += 2)
            {
                Part(g, PrimitiveType.Cube, new Vector3(-0.35f, 0.85f, k * 0.46f), new Vector3(0.8f, 0.2f, 0.03f), frame);
                for (int j = -1; j <= 1; j += 2)
                {
                    Part(g, PrimitiveType.Cube, new Vector3(j * 0.9f, 0.27f, k * 0.38f), new Vector3(0.05f, 0.45f, 0.05f), frame);
                    Part(g, PrimitiveType.Cylinder, new Vector3(j * 0.9f, 0.06f, k * 0.38f), new Vector3(0.11f, 0.02f, 0.11f), dark, new Vector3(0f, 0f, 90f));
                }
            }
            if (collider) { Collide(g, new Vector3(0f, 0.5f, 0f), new Vector3(2.1f, 1f, 0.95f)); }
        }

        private static void Cart(Vector3 p, float yaw)
        {
            var g = Group("MedCart", p, yaw).transform;
            var body = Mat(new Color(0.85f, 0.87f, 0.9f), 0.45f);
            var accent = Mat(new Color(0.18f, 0.48f, 0.72f), 0.45f);
            var dark = Mat(new Color(0.15f, 0.15f, 0.16f), 0.5f);
            Part(g, PrimitiveType.Cube, new Vector3(0f, 0.55f, 0f), new Vector3(0.75f, 0.85f, 0.5f), body);
            for (int i = 0; i < 4; i++) { Part(g, PrimitiveType.Cube, new Vector3(0f, 0.25f + i * 0.2f, 0.255f), new Vector3(0.68f, 0.16f, 0.01f), accent); }
            Part(g, PrimitiveType.Cube, new Vector3(0f, 1.0f, 0f), new Vector3(0.8f, 0.04f, 0.55f), dark);
            for (int k = -1; k <= 1; k += 2) for (int j = -1; j <= 1; j += 2) { Part(g, PrimitiveType.Cylinder, new Vector3(j * 0.3f, 0.05f, k * 0.2f), new Vector3(0.09f, 0.02f, 0.09f), dark, new Vector3(0f, 0f, 90f)); }
            Collide(g, new Vector3(0f, 0.5f, 0f), new Vector3(0.8f, 1f, 0.55f));
        }

        private static void IvPole(Vector3 p)
        {
            var g = Group("IvPole", p, 0f).transform;
            var steel = Mat(new Color(0.78f, 0.79f, 0.8f), 0.85f);
            Part(g, PrimitiveType.Cylinder, new Vector3(0f, 0.95f, 0f), new Vector3(0.025f, 0.9f, 0.025f), steel);
            for (int k = 0; k < 5; k++)
            {
                float a = k * 72f * Mathf.Deg2Rad;
                Part(g, PrimitiveType.Cube, new Vector3(Mathf.Cos(a) * 0.15f, 0.05f, Mathf.Sin(a) * 0.15f), new Vector3(0.3f, 0.02f, 0.03f), steel, new Vector3(0f, -k * 72f, 0f));
            }
            Part(g, PrimitiveType.Cube, new Vector3(0f, 1.82f, 0f), new Vector3(0.3f, 0.015f, 0.015f), steel);
            Part(g, PrimitiveType.Cube, new Vector3(0.1f, 1.65f, 0f), new Vector3(0.1f, 0.2f, 0.04f), Mat(new Color(0.85f, 0.92f, 0.95f, 1f), 0.9f));
            Collide(g, new Vector3(0f, 0.9f, 0f), new Vector3(0.35f, 1.8f, 0.35f));
        }

        // ---- primitives ----

        private static Vector3 Local(Vector3 xz) { return new Vector3(-xz.z, xz.y, xz.x); }

        private static GameObject Box(string name, Vector3 c, Vector3 size, Material m, bool collider)
        {
            var g = GameObject.CreatePrimitive(PrimitiveType.Cube);
            g.name = name;
            if (!collider) { Object.Destroy(g.GetComponent<Collider>()); }
            g.transform.SetParent(root, false);
            g.transform.localPosition = Local(c);
            g.transform.localScale = new Vector3(size.z, size.y, size.x);
            g.GetComponent<Renderer>().sharedMaterial = m;
            return g;
        }

        private static void Tile(GameObject g, float u, float v)
        {
            var r = g.GetComponent<Renderer>();
            r.material.mainTextureScale = new Vector2(u, v);
        }

        private static void Text(string text, Vector3 p, Vector3 facing, float size, Color c)
        {
            if (font == null) { return; }
            var t = new GameObject("Text_" + text);
            t.transform.SetParent(root, false);
            t.transform.localPosition = Local(p);
            t.transform.rotation = Quaternion.LookRotation(-(root.rotation * Local(facing)), Vector3.up);
            var tm = t.AddComponent<TextMesh>();
            tm.text = text; tm.font = font; tm.fontSize = 96; tm.characterSize = size;
            tm.anchor = TextAnchor.MiddleCenter; tm.alignment = TextAlignment.Center; tm.color = c;
            if (textMat == null)
            {
                var sh = Shader.Find("SEAN/TextDepth");
                textMat = sh != null ? new Material(sh) { mainTexture = font.material.mainTexture } : font.material;
            }
            t.GetComponent<MeshRenderer>().sharedMaterial = textMat;
        }

        private static Material Mat(Color c, float smooth)
        {
            string key = "c|" + c + smooth;
            if (mats.TryGetValue(key, out var m)) { return m; }
            m = new Material(Shader.Find("Standard")) { color = c };
            m.SetFloat("_Glossiness", smooth);
            mats[key] = m;
            return m;
        }

        private static Material WallMat() { return Mat(new Color(0.90f, 0.89f, 0.85f), 0.12f); }

        private static Material Emissive(Color c, float intensity)
        {
            string key = "e|" + c + intensity;
            if (mats.TryGetValue(key, out var m)) { return m; }
            m = new Material(Shader.Find("Standard")) { color = c };
            m.EnableKeyword("_EMISSION");
            m.SetColor("_EmissionColor", c * intensity);
            m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            mats[key] = m;
            return m;
        }

        // speckled sheet vinyl (light grey-green with darker and lighter flecks), glossy
        private static Material VinylMat()
        {
            if (mats.TryGetValue("vinyl", out var m)) { return m; }
            const int N = 256;
            var tex = new Texture2D(N, N, TextureFormat.RGB24, true) { wrapMode = TextureWrapMode.Repeat, anisoLevel = 8 };
            var px = new Color[N * N];
            var rnd = new System.Random(11);
            var basec = new Color(0.74f, 0.77f, 0.75f);
            for (int i = 0; i < px.Length; i++)
            {
                float n = (float)rnd.NextDouble() * 0.04f - 0.02f;
                var c = new Color(basec.r + n, basec.g + n, basec.b + n);
                double f = rnd.NextDouble();
                if (f < 0.035) { c *= 0.72f; } else if (f < 0.06) { c = Color.Lerp(c, Color.white, 0.4f); } else if (f < 0.07) { c = Color.Lerp(c, new Color(0.3f, 0.45f, 0.6f), 0.5f); }
                px[i] = c;
            }
            tex.SetPixels(px); tex.Apply(true);
            m = new Material(Shader.Find("Standard")) { mainTexture = tex };
            m.SetFloat("_Glossiness", 0.62f);
            mats["vinyl"] = m;
            return m;
        }

        // 600 mm acoustic ceiling tiles with a thin grid
        private static Material CeilingMat()
        {
            if (mats.TryGetValue("ceil", out var m)) { return m; }
            const int N = 128;
            var tex = new Texture2D(N, N, TextureFormat.RGB24, true) { wrapMode = TextureWrapMode.Repeat };
            var px = new Color[N * N];
            var rnd = new System.Random(5);
            for (int y = 0; y < N; y++)
                for (int x = 0; x < N; x++)
                {
                    float n = (float)rnd.NextDouble() * 0.05f;
                    var c = new Color(0.9f - n, 0.9f - n, 0.88f - n);
                    if (x < 2 || y < 2) { c = new Color(0.8f, 0.8f, 0.8f); }
                    px[y * N + x] = c;
                }
            tex.SetPixels(px); tex.Apply(true);
            m = new Material(Shader.Find("Standard")) { mainTexture = tex, mainTextureScale = new Vector2((X1 - X0) / 0.6f, 6f) };
            m.SetFloat("_Glossiness", 0.05f);
            mats["ceil"] = m;
            return m;
        }

        private static void Relight()
        {
            Light sun = RenderSettings.sun;
            if (sun == null)
            {
                foreach (var l in Object.FindObjectsOfType<Light>()) { if (l.type == LightType.Directional && (sun == null || l.intensity > sun.intensity)) { sun = l; } }
            }
            if (sun != null)
            {
                // overhead panels: steep, soft, weak shadows that still ground the people
                sun.transform.rotation = Quaternion.Euler(78f, root.eulerAngles.y + 20f, 0f);
                sun.intensity = 0.55f;
                sun.shadows = LightShadows.Soft;
                sun.shadowStrength = 0.45f;
                sun.color = new Color(1f, 0.98f, 0.95f);
            }
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.86f, 0.86f, 0.85f);
            RenderSettings.ambientEquatorColor = new Color(0.72f, 0.73f, 0.71f);
            RenderSettings.ambientGroundColor = new Color(0.5f, 0.5f, 0.48f);
            RenderSettings.reflectionIntensity = 0.35f;
            RenderSettings.fog = false;
            // a few real lights along the ceiling for local fall-off on walls and people
            for (float x = 0f; x < 30f; x += 4.8f)
            {
                var l = new GameObject("CeilingLamp").AddComponent<Light>();
                l.transform.SetParent(root, false);
                l.transform.localPosition = Local(new Vector3(x, H - 0.2f, (wL - wR) * 0.5f));
                l.type = LightType.Point; l.range = 5.5f; l.intensity = 0.55f; l.color = new Color(1f, 0.98f, 0.94f); l.shadows = LightShadows.None;
            }
        }

        private static int HidePlaza()
        {
            var env = GameObject.Find("Environment");
            if (env == null) { return 0; }
            int hidden = 0;
            foreach (var r in env.GetComponentsInChildren<Renderer>(true)) { if (r.enabled) { r.enabled = false; hidden++; } }
            foreach (var c in env.GetComponentsInChildren<Collider>(true)) { if (c.bounds.size.y > 0.5f) { c.enabled = false; } }
            return hidden;
        }
    }
}
