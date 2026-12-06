using System.Collections.Generic;
using UnityEngine;

namespace SEAN.AutoTrial
{
    /// <summary>
    /// --environment mall | shopstreet: a commercial setting generated around the scripted-robot
    /// encounter from the project's own assets (the AE New York shop materials and props, the
    /// Environments furniture), since no ready-made commercial scene exists in the project.
    ///
    ///   mall        indoor shopping concourse: tiled floor, ceiling with light panels, a row of
    ///               glass shopfronts on each side (sign band with the shop's name, a lit display
    ///               behind the glass), columns, planters and benches against the shop fronts
    ///   shopstreet  outdoor pedestrian shopping street: paving, the same shopfronts with
    ///               awnings and upper storeys on both sides, lampposts, planters, benches, bins
    ///
    /// Frame: x along the robot's travel from its start, z to its left. The walkway is centred
    /// between the robot's line and the pedestrian's (0.8 m apart, as on the sidewalk) and is
    /// clear of props over a 3 m band; shopfronts stand halfWidth either side of the centre. Only
    /// the facades carry colliders (BoxColliders, which SFAgent's wall force sees); the Outdoor
    /// plaza is hidden but its flat ground colliders stay, so trajectories are unchanged.
    /// </summary>
    public static class CommercialEnvironment
    {
        public const string MallName = "mall";
        public const string StreetName = "shopstreet";
        // Shops on the robot's left only; on its right a kerb, a two-lane road and the far side's
        // pavement and shopfronts. The setting for the bus stop and the bus (--element).
        public const string BusStreetName = "busstreet";
        public static bool IsCommercial(string env) { return env == MallName || env == StreetName || env == BusStreetName; }

        private static bool busStreet;
        private static float kerbZ, leftFacadeZ;
        private static readonly HashSet<int> openDoors = new HashSet<int>();

        private const string AE = "Assets/SidewalkEnvironment/AE_New_York/";
        // busstreet look (2026-11-18): props, ground textures and sky from the UrbanSim export
        // (E:\UrbanSim_Unity_Export, converted to FBX; Props/props.json lists the sources).
        private const string US = "Assets/ExternalAssets/UrbanSim/";
        // Element footprints (x0, x1, z0, z1) that street furniture must keep out of.
        private static readonly List<Vector4> occupied = new List<Vector4>();
        // busstreet weather (overcast|sunny|rain|fog|dusk|snow) and pavement surface
        // (smooth|cracked|cobble|wet|broken), set by the bootstrap from the trial config.
        public static string Weather = "overcast", Surface = "smooth";
        // Study invariance edits: rotate which shop sits in which shopfront (element "shops:offset=K").
        public static int ShopOffset = 0;
        private static bool Wet { get { return Weather == "rain" || Surface == "wet"; } }
        private static bool Snowy { get { return Weather == "snow"; } }

        // Pavement material for the surface condition (and snow), with its tile size in metres.
        private static Material PavementMat(out float tile)
        {
            string set = "PavingStones081"; tile = 1.6f;
            if (Snowy) { set = "Snow008A"; tile = 2.5f; var sm = GroundMat(set, new Color(0.8f, 0.82f, 0.86f), 0.3f); return sm; }
            else if (Surface == "cracked") { set = "degraded_concrete"; tile = 2.4f; }
            else if (Surface == "cobble") { set = "PavingStones068"; tile = 1.3f; }
            // broken: the usual paving, with potholes and lifted slabs added in StreetConditions
            var m = GroundMat(set, new Color(0.95f, 0.95f, 0.93f), 0.15f);
            return Wet ? WetMat(m) : m;
        }

        // A rain-soaked version of a ground material: darker and glossy so it mirrors the sky.
        private static Material WetMat(Material m)
        {
            if (m == null) { return null; }
            var w = new Material(m);
            w.color = m.color * 0.58f;
            w.SetFloat("_Glossiness", 0.82f);
            return w;
        }
        private const float X0 = -12f, X1 = 66f, ShopWidth = 6f, ShopDepth = 4f;

        private struct Shop
        {
            public string name; public Color sign; public string wall; public string[] props;
            public Shop(string n, Color c, string w, params string[] p) { name = n; sign = c; wall = w; props = p; }
        }

        private static readonly Shop[] Shops =
        {
            new Shop("CAFE", new Color(0.25f, 0.45f, 0.30f), "House/Bakery_Wall", "table_chairs", "Props/Coffee_Machine"),
            new Shop("BOOKS", new Color(0.55f, 0.18f, 0.16f), "House/Wallpaper_01", "shelf", "shelf"),
            new Shop("PHARMACY", new Color(0.12f, 0.50f, 0.42f), "", "cabinet", "shelf"),
            new Shop("BAKERY", new Color(0.70f, 0.45f, 0.18f), "House/Bakery_Wall", "Props/Cash_Register_Machine", "bread"),
            new Shop("FASHION", new Color(0.15f, 0.15f, 0.18f), "House/Wallpaper_02", "couch", "shelf"),
            new Shop("ELECTRONICS", new Color(0.12f, 0.28f, 0.60f), "", "computer", "computer"),
            new Shop("FLOWERS", new Color(0.62f, 0.25f, 0.45f), "", "pots", "pots"),
            new Shop("SHOES", new Color(0.35f, 0.30f, 0.28f), "House/Wallpaper_01", "shelf", "couch"),
            new Shop("BANK", new Color(0.20f, 0.22f, 0.35f), "", "cabinet", "computer"),
            new Shop("TOYS", new Color(0.85f, 0.55f, 0.10f), "House/Wallpaper_02", "shelf", "pots"),
            new Shop("OPTICS", new Color(0.30f, 0.30f, 0.55f), "", "cabinet", "shelf"),
            new Shop("DELI", new Color(0.50f, 0.12f, 0.12f), "House/Bakery_Wall", "table_chairs", "bread"),
        };

        private static Transform root;
        private static bool indoor;
        private static Font font;
        private static Material textMat;
        private static readonly Dictionary<string, Material> mats = new Dictionary<string, Material>();

        public static GameObject Build(string kind, Vector3 robotPos, Vector3 travel, Vector3 pedPos, string elements = "")
        {
            indoor = kind == MallName;
            busStreet = kind == BusStreetName;
            var els = ParseElements(elements);
            openDoors.Clear();
            ShopOffset = 0;
            foreach (var e in els) { if (e.kind == "door") { openDoors.Add(Mathf.RoundToInt(e.F("x", 0f))); } if (e.kind == "shops") { ShopOffset = Mathf.RoundToInt(e.F("offset", 0f)); } }
            occupied.Clear();
            foreach (var e in els)
            {
                float x = e.F("x", 14f);
                switch (e.kind)
                {
                    case "busstop": occupied.Add(new Vector4(x - 2.8f, x + 3.4f, -2.6f, -0.6f)); break;
                    case "kiosk": float kz = e.F("z", 2.4f); occupied.Add(new Vector4(x - 1.4f, x + 1.4f, kz - 1.1f, kz + 1.1f)); break;
                    case "barrier":
                        float bz = e.F("z", -1.2f), bw = e.F("width", 1.2f);
                        occupied.Add(new Vector4(x - 1.2f, x + e.F("len", 4f) + 0.4f, bz - bw * 0.5f - 0.4f, bz + bw * 0.5f + 0.4f)); break;
                    case "cafe": occupied.Add(new Vector4(x - 0.8f, x + e.F("len", 5f) + 0.8f, 3.6f - e.F("depth", 1.8f) - 0.4f, 3.6f)); break;
                    // Where scripted walkers step on/off the kerb or pass close to the shops.
                    case "clear": occupied.Add(new Vector4(e.F("x0", 0f), e.F("x1", 0f), e.F("z0", 0f), e.F("z1", 0f))); break;
                }
            }
            travel.y = 0f;
            travel.Normalize();
            Vector3 leftW = -Vector3.Cross(Vector3.up, travel);
            float pedLateral = Vector3.Dot(pedPos - robotPos, leftW);
            float centre = pedLateral * 0.5f;
            leftFacadeZ = busStreet ? 3.6f : centre + (indoor ? 3.8f : 4.6f);
            kerbZ = -2.6f;   // busstreet: fixed 6.2 m pavement, kerb 2.6 m right of the robot line
            float halfWidth = indoor ? 3.8f : 4.6f;

            var go = new GameObject(indoor ? "MallEnvironment" : busStreet ? "BusStreetEnvironment" : "ShopStreetEnvironment");
            root = go.transform;
            root.SetPositionAndRotation(new Vector3(robotPos.x, 0f, robotPos.z), Quaternion.LookRotation(travel, Vector3.up));
            // Local frame: +z is the robot's travel in Unity's LookRotation convention; build in
            // (x along, z left) and map with Local() below.
            font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            // Put every glyph in the dynamic font texture first, so the texture the sign material
            // samples is not rebuilt (and replaced) by a later sign.
            textMat = null;
            if (font != null) { font.RequestCharactersInTexture("ABCDEFGHIJKLMNOPQRSTUVWXYZ >", 96); }

            // Floor
            // (The AE floor and sidewalk materials are texture atlases: tiled over a whole floor they
            // read as a patchwork of wood and sand.) Polished stone tiles indoors, grey pavers out.
            float tile = indoor ? 1.2f : 0.6f;
            Material floorMat = indoor
                ? TileMat(new Color(0.86f, 0.84f, 0.80f), new Color(0.80f, 0.78f, 0.74f), new Color(0.6f, 0.58f, 0.55f), 0.55f)
                : TileMat(new Color(0.58f, 0.57f, 0.55f), new Color(0.52f, 0.51f, 0.50f), new Color(0.36f, 0.35f, 0.34f), 0.1f);
            float floorZ = centre, floorW = halfWidth * 2f + 2f * ShopDepth + 1f;
            if (busStreet)
            {
                // Pavement from the kerb to behind the left shopfronts (the road is built separately).
                float zl = leftFacadeZ + ShopDepth + 0.5f;
                floorZ = (zl + kerbZ) * 0.5f; floorW = zl - kerbZ;
            }
            var floorBox = Box("Floor", new Vector3((X0 + X1) * 0.5f, -0.04f, floorZ), new Vector3(X1 - X0, 0.1f, floorW), floorMat, false, 1f);
            floorBox.GetComponent<Renderer>().material.mainTextureScale =
                new Vector2(floorW / (2f * tile), (X1 - X0) / (2f * tile));
            if (busStreet)
            {
                var paving = PavementMat(out float ptile);
                if (paving != null)
                {
                    floorBox.GetComponent<Renderer>().sharedMaterial = paving;
                    Tile(floorBox, floorW / ptile, (X1 - X0) / ptile);
                }
            }

            int n = 0;
            if (busStreet) { BuildRoad(centre); }
            for (int side = 0; side < 2; side++)
            {
                float sgn = side == 0 ? 1f : -1f;            // +1 = left facade
                float zf = centre + sgn * halfWidth;
                if (busStreet && side == 0) { zf = leftFacadeZ; }
                if (busStreet && side == 1) { zf = kerbZ - RoadWidth - FarPavement; }
                // busstreet far side: real Brooklyn-style row buildings (Sketchfab, CC-BY) instead of
                // the generated shopfronts; nobody walks there, so no doors or colliders are needed.
                if (busStreet && side == 1 && FarBlock(zf)) { continue; }
                for (float x = X0; x + ShopWidth <= X1 + 0.01f; x += ShopWidth)
                {
                    // Every third bay on the left a column/planter gap instead of a shop keeps rhythm.
                    BuildShop(Shops[(n * 5 + side * 7 + ShopOffset) % Shops.Length], x, zf, sgn);
                    n++;
                }
                // One continuous collider along the facades.
                var col = new GameObject("FacadeCollider").AddComponent<BoxCollider>();
                col.transform.SetParent(root, false);
                col.center = Local(new Vector3((X0 + X1) * 0.5f, 1.5f, zf + sgn * 0.15f));
                col.size = new Vector3(0.3f, 3f, X1 - X0);
                if (!busStreet || side == 0) { Furnish(zf, sgn); }
            }
            lamps.Clear(); Puddles.Clear();
            if (busStreet) { FurnishKerb(); }
            foreach (var e in els) { BuildElement(e); }
            if (busStreet && UrbanSimAvailable()) { StreetConditions(); }
            // Far end and near end: a closing row so the view down the concourse does not end in sky.
            if (indoor)
            {
                Material ceil = Mat("House/Ceiling", new Color(0.93f, 0.93f, 0.92f), 0.1f, 0.4f);
                Box("Ceiling", new Vector3((X0 + X1) * 0.5f, 5.0f, centre), new Vector3(X1 - X0, 0.15f, halfWidth * 2f + 2f * ShopDepth + 1f), ceil, false, 1f);
                Material panel = Emissive(new Color(1f, 0.98f, 0.92f), 1.6f);
                for (float x = X0 + 3f; x < X1; x += 6f)
                {
                    Box("LightPanel", new Vector3(x, 4.9f, centre - 1.2f), new Vector3(2.4f, 0.05f, 0.6f), panel, false, 1f);
                    Box("LightPanel", new Vector3(x, 4.9f, centre + 1.2f), new Vector3(2.4f, 0.05f, 0.6f), panel, false, 1f);
                }
                Material wall = Mat("", new Color(0.88f, 0.86f, 0.82f), 0.2f, 1f);
                Box("EndWall", new Vector3(X1 + 0.2f, 2.5f, centre), new Vector3(0.3f, 5f, halfWidth * 2f), wall, false, 1f);
                Box("EndWall", new Vector3(X0 - 0.2f, 2.5f, centre), new Vector3(0.3f, 5f, halfWidth * 2f), wall, false, 1f);
                Sign("EndSign", "FOOD COURT  >", new Vector3(X1, 3.6f, centre), -1f, true, new Color(0.15f, 0.3f, 0.55f), 3.6f);
            }
            else
            {
                Material backdrop = Mat("", new Color(0.70f, 0.62f, 0.55f), 0.1f, 1f);
                Box("Backdrop", new Vector3(X1 + 10f, 6f, centre), new Vector3(1f, 12f, halfWidth * 2f + 12f), backdrop, false, 1f);
                for (int k = -1; k <= 1; k++)
                {
                    BuildShop(Shops[(k + 4) % Shops.Length], X1 + 5.4f, centre + k * ShopWidth - ShopWidth * 0.5f, 0f);
                }
            }

            Relight();
            int hidden = HidePlaza();
            Debug.Log("[Commercial] " + kind + " built: " + n + " shopfronts, walkway " + (halfWidth * 2f).ToString("F1")
                + " m centred " + centre.ToString("F2") + " m left of the robot line, " + hidden + " plaza renderers hidden");
            return go;
        }

        // ---- shops ----

        // A shopfront whose facade plane is at z = zf, facing the walkway (inward = -sgn). sgn 0 =
        // the far-end row, facing back along -x.
        private static void BuildShop(Shop s, float x, float zf, float sgn)
        {
            bool endRow = sgn == 0f;
            // Shop frame: a = along the facade, nIn = into the walkway, origin at the facade's left end.
            Vector3 o = endRow ? new Vector3(x, 0f, zf) : new Vector3(x, 0f, zf);
            Vector3 a = endRow ? new Vector3(0f, 0f, 1f) : new Vector3(1f, 0f, 0f);
            Vector3 nIn = endRow ? new Vector3(-1f, 0f, 0f) : new Vector3(0f, 0f, -sgn);
            float W = ShopWidth;
            Material pier = Mat("House/Plinths", new Color(0.78f, 0.76f, 0.72f), 0.15f, 1f);
            Material glass = Mat("House/Glass_02(Fade)", new Color(0.7f, 0.8f, 0.85f, 0.25f), 0.9f, 1f);
            Material wallMat = Mat(s.wall, Color.Lerp(s.sign, Color.white, 0.75f), 0.1f, 1f);
            Material dark = Mat("", new Color(0.16f, 0.16f, 0.17f), 0.4f, 1f);
            float h = indoor ? 5f : 3.6f;
            // busstreet shopfront remodel (2026-11-19): stone piers and header, reflective shop glass,
            // dark bronze frames, a printed sign board and a striped canvas awning per shop.
            Material stone = busStreet ? GroundMat("Concrete015", new Color(0.86f, 0.84f, 0.8f), 0.12f) : null;
            if (stone != null)
            {
                pier = stone;
                glass = Mat("", new Color(0.5f, 0.58f, 0.62f, 0.32f), 0.97f, 1f);
                dark = Mat("", new Color(0.12f, 0.1f, 0.08f), 0.55f, 1f);
            }

            // Piers either side, a header band with the sign, the upper wall.
            var pl = BoxF("Pier", o, a, nIn, 0.25f, 0.2f, 0f, 0.5f, h, 0.4f, pier);
            var pr = BoxF("Pier", o, a, nIn, W - 0.25f, 0.2f, 0f, 0.5f, h, 0.4f, pier);
            var hd = BoxF("Header", o, a, nIn, W * 0.5f, 0.15f, 3.0f, W, 0.8f, 0.3f, pier);
            if (stone != null) { Tile(pl, 0.5f, h / 1.2f); Tile(pr, 0.5f, h / 1.2f); Tile(hd, W / 1.2f, 0.7f); }
            if (indoor) { BoxF("Upper", o, a, nIn, W * 0.5f, 0.2f, 3.8f, W, h - 3.8f, 0.4f, pier); }
            Vector3 signPos = o + a * (W * 0.5f) + nIn * 0.31f + Vector3.up * 3.4f;   // in front of the header band (front face 0.3 m out)
            if (!(busStreet && SignBoard(s.name, signPos, nIn, W - 0.9f, 0.62f)))
            {
                Sign("Sign_" + s.name, s.name, signPos, 0f, false, s.sign, W - 1.2f, nIn);
            }
            // Glass: window bay and a glass door, black frames.
            BoxF("Window", o, a, nIn, 2.35f, 0.05f, 0.4f, 3.7f, 2.6f, 0.03f, glass);
            // --element door:x=X leaves that left-side door open (someone steps out through it).
            bool doorOpen = sgn > 0f && openDoors.Contains(Mathf.RoundToInt(x + 5f));
            if (!doorOpen) { BoxF("Door", o, a, nIn, 5.0f, 0.05f, 0f, 1.0f, 2.6f, 0.03f, glass); }
            BoxF("Sill", o, a, nIn, 2.35f, 0.05f, 0f, 3.7f, 0.4f, 0.2f, dark);
            BoxF("Transom", o, a, nIn, W * 0.5f, 0.05f, 2.6f, W - 1f, 0.4f, 0.12f, dark);
            BoxF("Mullion", o, a, nIn, 4.3f, 0.05f, 0f, 0.1f, 2.6f, 0.12f, dark);
            // Interior: floor, back wall, side walls, ceiling, all lit by the ambient light.
            BoxF("ShopFloor", o, a, nIn, W * 0.5f, -ShopDepth * 0.5f, 0.0f, W, 0.02f, ShopDepth, Mat("House/Floor", new Color(0.7f, 0.66f, 0.6f), 0.2f, 1f));
            BoxF("ShopBack", o, a, nIn, W * 0.5f, -ShopDepth, 0f, W, 3f, 0.1f, wallMat);
            BoxF("ShopSideL", o, a, nIn, 0.05f, -ShopDepth * 0.5f, 0f, 0.1f, 3f, ShopDepth, wallMat);
            BoxF("ShopSideR", o, a, nIn, W - 0.05f, -ShopDepth * 0.5f, 0f, 0.1f, 3f, ShopDepth, wallMat);
            BoxF("ShopCeil", o, a, nIn, W * 0.5f, -ShopDepth * 0.5f, 3.0f, W, 0.05f, ShopDepth, Emissive(new Color(1f, 0.97f, 0.9f), 0.5f));
            // Displays behind the glass.
            for (int i = 0; i < s.props.Length; i++)
            {
                Vector3 p = o + a * (1.5f + 1.7f * i) - nIn * (0.9f + 0.6f * i);
                Display(s.props[i], p, nIn);
            }
            if (!indoor)
            {
                // Awning and two storeys of windows above.
                Material awn = (busStreet ? AwningMat(s.name) : null) ?? Mat("", Color.Lerp(s.sign, Color.white, 0.15f), 0.05f, 1f);
                var aw = BoxF("Awning", o, a, nIn, W * 0.5f, 0.6f, 2.95f, W - 0.6f, 0.06f, 1.3f, awn);
                if (busStreet) { Tile(aw, 1f, (W - 0.6f) / 0.75f); }
                // Slope down toward the walkway: turn about the facade axis so the outer edge drops.
                Vector3 axis = Vector3.Cross(LocalDir(nIn), Vector3.up);
                aw.transform.rotation = Quaternion.AngleAxis(-14f, axis) * aw.transform.rotation;
                Material facade = Mat("", new Color(0.62f, 0.42f, 0.34f) * (0.85f + 0.3f * Mathf.PerlinNoise(x * 0.3f, zf)), 0.1f, 1f);
                // busstreet: brick upper storeys (a brick paver texture standing in as brickwork),
                // two shades alternating along the street.
                Material brick = busStreet ? GroundMat(((int)(x / W) & 1) == 0 ? "PavingStones086" : "PavingStones090", Color.white, 0.08f) : null;
                var upper = BoxF("Upper", o, a, nIn, W * 0.5f, 0.2f, 3.8f, W, 6.4f, 0.4f, brick ?? facade);
                if (brick != null) { Tile(upper, W / 1.4f, 6.4f / 1.4f); }
                Material win = Mat("House/Glass_01", new Color(0.35f, 0.42f, 0.5f), 0.8f, 1f);
                for (int fl = 0; fl < 2; fl++)
                    for (int k = 0; k < 3; k++)
                        BoxF("UpperWindow", o, a, nIn, 1.2f + 1.8f * k, 0.42f, 4.6f + 3f * fl, 1.0f, 1.7f, 0.05f, win);
            }
        }

        private static void Display(string what, Vector3 p, Vector3 nIn)
        {
            float yaw = Quaternion.LookRotation(LocalDir(nIn), Vector3.up).eulerAngles.y;
            switch (what)
            {
                case "table_chairs":
                    Prop(AE + "Prefabs/Props/Table_01.prefab", p, yaw, 0.75f);
                    Prop(AE + "Prefabs/Props/Chair_01.prefab", p + LocalPerp(nIn) * 0.7f, yaw + 90f, 0.9f);
                    Prop(AE + "Prefabs/Props/Chair_01.prefab", p - LocalPerp(nIn) * 0.7f, yaw - 90f, 0.9f);
                    break;
                case "shelf": Prop("Assets/Environments/Prefabs/shelf.prefab", p - nIn * 0.6f, yaw, 2.0f); break;
                case "cabinet": Prop("Assets/Environments/Prefabs/cabinet_large.prefab", p - nIn * 0.5f, yaw, 1.6f); break;
                case "couch": Prop("Assets/Environments/Prefabs/couch.prefab", p, yaw, 0.85f); break;
                case "computer":
                    Prop("Assets/Environments/Prefabs/table.prefab", p, yaw, 0.75f);
                    Prop("Assets/Environments/Prefabs/Computer.prefab", p + Vector3.up * 0.75f, yaw + 180f, 0.45f);
                    break;
                case "bread":
                    Prop(AE + "Prefabs/Props/Table_01.prefab", p, yaw, 0.85f);
                    Prop(AE + "Prefabs/Props/Bread_01.prefab", p + Vector3.up * 0.86f, yaw, 0.12f);
                    Prop(AE + "Prefabs/Props/Croissant.prefab", p + Vector3.up * 0.86f + LocalPerp(nIn) * 0.3f, yaw, 0.08f);
                    break;
                case "pots":
                    Prop(AE + "Prefabs/Street/Flower_Pot_01.prefab", p, yaw, 0.8f);
                    Prop(AE + "Prefabs/Street/Flower_Pot_03.prefab", p + LocalPerp(nIn) * 0.8f, yaw, 0.6f);
                    break;
                default: Prop(AE + what.Insert(0, "Prefabs/") + ".prefab", p + Vector3.up * 0.0f, yaw, 0.5f); break;
            }
        }

        // Benches, planters and bins (and, outdoors, lampposts) against the shop fronts, between the
        // doors: never in the central band.
        private static void Furnish(float zf, float sgn)
        {
            float z = zf - sgn * 0.75f;
            if (busStreet)
            {
                // Against the shopfronts: a bench, a planter and a bin between doors, a sandwich
                // board now and then; never inside an element's footprint.
                float yawIn = Quaternion.LookRotation(LocalDir(new Vector3(0f, 0f, -sgn)), Vector3.up).eulerAngles.y;
                int k = 0;
                for (float x = X0 + ShopWidth; x < X1; x += ShopWidth * 2f, k++)
                {
                    if (Free(x - 1.6f, x + 3.0f, z - 0.6f, z + 0.6f))
                    {
                        UProp(k % 2 == 0 ? "bench_wood" : "bench_slat", new Vector3(x, 0f, z), yawIn, 0.85f);
                        Prop(AE + "Prefabs/Street/Flower_Pot_02.prefab", new Vector3(x + 1.7f, 0f, z), yawIn, 0.9f);
                        UProp("bin_post", new Vector3(x + 2.6f, 0f, z + 0.1f), yawIn, 1.0f);
                    }
                    float xb = x + ShopWidth - 0.8f;
                    if (k % 3 == 1 && Free(xb - 0.6f, xb + 0.6f, z - 0.5f, z + 0.5f))
                    {
                        UProp("board_chalk", new Vector3(xb, 0f, z + 0.05f), yawIn + 90f, 1.1f);
                    }
                }
                return;
            }
            for (float x = X0 + ShopWidth; x < X1; x += ShopWidth * 2f)
            {
                float yaw = Quaternion.LookRotation(LocalDir(new Vector3(0f, 0f, -sgn)), Vector3.up).eulerAngles.y;
                Prop(AE + "Prefabs/Props/Bench_01.prefab", new Vector3(x + 0.0f, 0f, z), yaw, 0.85f);
                Prop(AE + "Prefabs/Street/Flower_Pot_0" + (indoor ? "5" : "2") + ".prefab", new Vector3(x + 1.6f, 0f, z), yaw, 0.9f);
                if (!indoor)
                {
                    Prop("Assets/Environments/Prefabs/street_light_low.prefab", new Vector3(x - 2.2f, 0f, z - sgn * 0.2f), yaw, 3.6f);
                    Prop(AE + "Prefabs/Props/Garbage_Can_0" + (1 + ((int)x & 1)) + ".prefab", new Vector3(x + 2.6f, 0f, z), yaw, 0.95f);
                }
                else
                {
                    Material col = Mat("", new Color(0.9f, 0.89f, 0.86f), 0.3f, 1f);
                    Box("Column", new Vector3(x - 3f, 2.5f, zf - sgn * 0.3f), new Vector3(0.6f, 5f, 0.6f), col, false, 1f);
                }
            }
        }

        // ---- road, kerb and scene elements (--element kind:key=value,...;...) ----

        private const float RoadWidth = 7f, FarPavement = 3f, RoadDrop = 0.12f;

        public class Element
        {
            public string kind;
            public readonly Dictionary<string, string> kv = new Dictionary<string, string>();
            public float F(string k, float d)
            {
                return kv.TryGetValue(k, out var s) && float.TryParse(s, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var f) ? f : d;
            }
        }

        public static List<Element> ParseElements(string spec)
        {
            var list = new List<Element>();
            if (string.IsNullOrEmpty(spec)) { return list; }
            foreach (string part in spec.Split(';'))
            {
                string p = part.Trim();
                if (p.Length == 0) { continue; }
                var e = new Element();
                int c = p.IndexOf(':');
                e.kind = (c < 0 ? p : p.Substring(0, c)).Trim().ToLowerInvariant();
                if (c >= 0)
                {
                    foreach (string item in p.Substring(c + 1).Split(','))
                    {
                        int eq = item.IndexOf('=');
                        if (eq > 0) { e.kv[item.Substring(0, eq).Trim()] = item.Substring(eq + 1).Trim(); }
                    }
                }
                list.Add(e);
            }
            return list;
        }

        // Asphalt two-lane road on the robot's right, a granite kerb, lane markings, the far pavement.
        private static void BuildRoad(float centre)
        {
            Material asphalt = TileMat(new Color(0.24f, 0.24f, 0.25f), new Color(0.23f, 0.23f, 0.24f), new Color(0.22f, 0.22f, 0.23f), 0.05f);
            float zr = kerbZ - RoadWidth * 0.5f;
            var road = Box("Road", new Vector3((X0 + X1) * 0.5f, -RoadDrop - 0.05f, zr), new Vector3(X1 - X0 + 30f, 0.1f, RoadWidth), asphalt, false, 1f);
            road.GetComponent<Renderer>().material.mainTextureScale = new Vector2(RoadWidth / 2f, (X1 - X0 + 30f) / 2f);
            var asphaltTex = Snowy ? GroundMat("Snow005", new Color(0.92f, 0.93f, 0.95f), 0.25f) : GroundMat("Asphalt015", new Color(0.8f, 0.8f, 0.82f), 0.2f);
            if (Wet) { asphaltTex = WetMat(asphaltTex); }
            if (asphaltTex != null)
            {
                road.GetComponent<Renderer>().sharedMaterial = asphaltTex;
                Tile(road, RoadWidth / 3f, (X1 - X0 + 30f) / 3f);
            }
            Material kerb = GroundMat("Concrete015", new Color(0.8f, 0.79f, 0.76f), 0.1f) ?? Mat("", new Color(0.66f, 0.65f, 0.62f), 0.1f, 1f);
            var kerbBox = Box("Kerb", new Vector3((X0 + X1) * 0.5f, -RoadDrop * 0.5f, kerbZ - 0.1f), new Vector3(X1 - X0 + 30f, RoadDrop + 0.02f, 0.2f), kerb, false, 1f);
            Tile(kerbBox, (X1 - X0 + 30f) / 1.2f, 0.2f);
            Material paint = Mat("", new Color(0.92f, 0.92f, 0.88f), 0.2f, 1f);
            Material yellow = Mat("", new Color(0.9f, 0.75f, 0.15f), 0.2f, 1f);
            for (float x = X0 - 15f; x < X1 + 15f; x += 6f)
            {
                Box("LaneDash", new Vector3(x, -RoadDrop + 0.002f, zr), new Vector3(3f, 0.01f, 0.15f), paint, false, 1f);
            }
            Box("EdgeLine", new Vector3((X0 + X1) * 0.5f, -RoadDrop + 0.002f, kerbZ - 0.45f), new Vector3(X1 - X0 + 30f, 0.01f, 0.12f), paint, false, 1f);
            Box("FarEdgeLine", new Vector3((X0 + X1) * 0.5f, -RoadDrop + 0.002f, kerbZ - RoadWidth + 0.35f), new Vector3(X1 - X0 + 30f, 0.01f, 0.12f), yellow, false, 1f);
            Material pave = TileMat(new Color(0.58f, 0.57f, 0.55f), new Color(0.52f, 0.51f, 0.50f), new Color(0.36f, 0.35f, 0.34f), 0.1f);
            float zf = kerbZ - RoadWidth - FarPavement * 0.5f;
            var far = Box("FarPavement", new Vector3((X0 + X1) * 0.5f, -0.04f, zf), new Vector3(X1 - X0, 0.1f, FarPavement + 1f), pave, false, 1f);
            far.GetComponent<Renderer>().material.mainTextureScale = new Vector2((FarPavement + 1f) / 1.2f, (X1 - X0) / 1.2f);
            var farTex = Snowy ? GroundMat("Snow008A", new Color(0.95f, 0.95f, 0.95f), 0.2f) : GroundMat("PavingStones071", new Color(0.95f, 0.95f, 0.93f), 0.15f);
            if (Wet) { farTex = WetMat(farTex); }
            if (farTex != null)
            {
                far.GetComponent<Renderer>().sharedMaterial = farTex;
                Tile(far, (FarPavement + 1f) / 1.6f, (X1 - X0) / 1.6f);
            }
            Box("FarKerb", new Vector3((X0 + X1) * 0.5f, -RoadDrop * 0.5f, kerbZ - RoadWidth + 0.1f), new Vector3(X1 - X0 + 30f, RoadDrop + 0.02f, 0.2f), kerb, false, 1f);
        }

        // Lampposts, a bin and street trees in pots along the kerb, clear of the walkway.
        private static void FurnishKerb()
        {
            float yaw = Quaternion.LookRotation(LocalDir(new Vector3(0f, 0f, 1f)), Vector3.up).eulerAngles.y;
            if (UrbanSimAvailable())
            {
                // Kerbside strip, 0.3-0.9 m in from the kerb: lamp posts every 12 m with street trees
                // in grates half-way between, a bin, a bike or a hydrant here and there; the far
                // pavement gets lamps and trees too. Element footprints stay clear.
                Material grate = Mat("", new Color(0.16f, 0.15f, 0.14f), 0.3f, 1f);
                string[] trees = { "tree_c", "tree_c", "tree_c" };   // tree_a and tree_b lose their leaf textures in the FBX export
                int k = 0;
                for (float x = X0 + 4f; x < X1; x += 12f, k++)
                {
                    float zl = kerbZ + 0.45f;
                    if (Free(x - 0.5f, x + 0.5f, zl - 0.5f, zl + 0.5f)) { UProp("lamp_modern", new Vector3(x, 0f, zl), yaw + 90f, 7.0f); lamps.Add(new Vector3(x, 6.6f, zl)); }
                    // Parked e-scooters half-way between lamp and tree, now and then.
                    float xe = x + 8.8f, ze = kerbZ + 0.55f;
                    if (k % 2 == 0 && Free(xe - 0.9f, xe + 0.9f, ze - 0.5f, ze + 0.5f))
                    {
                        UProp(k % 4 == 0 ? "uv_escooter_b" : "uv_escooter_c", new Vector3(xe, 0f, ze), yaw + 70f + 25f * (k % 3), 1.1f);
                        UProp("uv_escooter_a", new Vector3(xe + 0.7f, 0f, ze + 0.05f), yaw + 100f, 1.1f);
                    }
                    float xt = x + 6f, zt = kerbZ + 0.75f;
                    if (Free(xt - 0.8f, xt + 0.8f, zt - 0.7f, zt + 0.7f))
                    {
                        Box("TreeGrate", new Vector3(xt, 0.005f, zt), new Vector3(1.2f, 0.01f, 1.2f), grate, false, 1f);
                        UProp(trees[k % 3], new Vector3(xt, 0f, zt), yaw + 37f * k, 6.5f + 0.6f * (k % 3));
                    }
                    float xs = x + 2.2f, zs = kerbZ + 0.5f;
                    if (Free(xs - 0.8f, xs + 0.8f, zs - 0.5f, zs + 0.5f))
                    {
                        switch (k % 4)
                        {
                            case 0: UProp("bin_metal", new Vector3(xs, 0f, zs), yaw, 1.0f); break;
                            case 1: UProp("bike_b", new Vector3(xs, 0f, zs + 0.05f), yaw + 90f, 1.05f); break;
                            case 2: UProp("hydrant", new Vector3(xs, 0f, zs), yaw, 0.8f); break;
                            case 3: UProp("bollard_steel", new Vector3(xs, 0f, zs), yaw, 1.0f); break;
                        }
                    }
                    float zfar = kerbZ - RoadWidth - 0.5f;
                    UProp("lamp_modern", new Vector3(x + 6f, 0f, zfar), yaw - 90f, 7.0f);
                    lamps.Add(new Vector3(x + 6f, 6.6f, zfar));
                    if (k == 2) { UProp("uv_foodcart_red", new Vector3(x + 2.5f, 0f, zfar - 1.2f), yaw, 2.1f); }
                    if (k == 3) { UProp("uv_vespa", new Vector3(x + 1.5f, 0f, zfar - 0.4f), yaw + 80f, 1.05f); }
                    UProp(trees[(k + 1) % 3], new Vector3(x, 0f, zfar - 0.3f), yaw + 53f * k, 7f);
                }
                return;
            }
            for (float x = X0 + 4f; x < X1; x += 12f)
            {
                Prop("Assets/Environments/Prefabs/street_light_low.prefab", new Vector3(x, 0f, kerbZ + 0.35f), yaw, 4.2f);
                Prop("Assets/Environments/Prefabs/street_light_low.prefab", new Vector3(x + 6f, 0f, kerbZ - RoadWidth - 0.4f), yaw + 180f, 4.2f);
            }
        }

        private static void BuildElement(Element e)
        {
            switch (e.kind)
            {
                case "busstop": BusStop(e.F("x", 16f), e.F("depth", 1.3f)); break;
                case "bus": Bus(e.F("stop", 17f), e.F("arrive", 12f), e.F("depart", -1f), e.kv.TryGetValue("route", out var r) ? r : "12  CENTRAL"); break;
                case "kiosk": Kiosk(e.F("x", 14f), e.F("z", 2.4f)); break;
                case "barrier": Barrier(e.F("x", 14f), e.F("z", -1.2f), e.F("len", 4f), e.F("width", 1.2f)); break;
                case "cafe": Cafe(e.F("x", 14f), e.F("len", 5f), e.F("depth", 1.8f)); break;
                case "door": break;   // handled while building the shopfronts
                case "shops": return;  // shop rotation (invariance edit), applied while building the shopfronts
                case "clear": return;  // a keep-clear zone for the furniture, nothing to build
                default: Debug.LogWarning("[Commercial] unknown element '" + e.kind + "'"); break;
            }
            Debug.Log("[Commercial] element " + e.kind + " " + string.Join(",", System.Linq.Enumerable.Select(e.kv, p => p.Key + "=" + p.Value)));
        }

        // Bus shelter at the kerb, centred at x, open toward the shops: glass back along the kerb, a
        // roof, a bench, and at its near end (toward the robot) an opaque advertising panel that hides
        // whoever stands inside the shelter behind it. A bus-stop pole with the stop sign beyond.
        private static void BusStop(float x, float depth)
        {
            float zb = kerbZ + 0.4f;                       // back wall line
            Material frame = Mat("", new Color(0.25f, 0.27f, 0.3f), 0.5f, 1f);
            Material glass = Mat("House/Glass_02(Fade)", new Color(0.7f, 0.8f, 0.85f, 0.25f), 0.9f, 1f);
            Material roof = Mat("", new Color(0.32f, 0.34f, 0.38f), 0.4f, 1f);
            Material ad = Emissive(new Color(0.95f, 0.55f, 0.15f), 0.35f);
            // busstreet: a real shelter model (Sketchfab, CC-BY), 4 m long, back to the kerb,
            // mirrored so its own ad end is the near end. The opaque ad panel below stays exactly
            // where it was (it hides the person who steps out in the emerge scenes).
            bool model = busStreet && Place("sf_shelter", root, 90f, true, 4f / 3.39f,
                new Vector3(x, 0f, zb - 0.05f), new Vector3(0.5f, 0f, 0f)) != null;
            if (!model)
            {
                Box("ShelterBack", new Vector3(x, 1.25f, zb), new Vector3(4f, 2.1f, 0.04f), glass, false, 1f);
                Box("ShelterRoof", new Vector3(x, 2.45f, zb + depth * 0.5f), new Vector3(4.3f, 0.08f, depth + 0.2f), roof, false, 1f);
                foreach (float px in new[] { x - 2f, x + 2f })
                    foreach (float pz in new[] { zb, zb + depth })
                        Box("ShelterPost", new Vector3(px, 1.2f, pz), new Vector3(0.08f, 2.4f, 0.08f), frame, false, 1f);
            }
            // Near-end ad panel (opaque) and far-end glass side.
            // busstreet: the panel is a lightbox, a dark aluminium case with a backlit poster behind
            // a pane of glass on both faces. The case stays the same opaque box (it still hides
            // whoever stands behind it in the emerge scenes).
            Texture2D poster = null;
#if UNITY_EDITOR
            if (busStreet) { poster = UnityEditor.AssetDatabase.LoadAssetAtPath<Texture2D>(US + "Ground/Poster/poster_city.png"); }
#endif
            Material caseMat = poster != null ? Mat("", new Color(0.2f, 0.21f, 0.23f), 0.6f, 1f) : ad;
            Box("ShelterAd", new Vector3(x - 2f, 1.15f, zb + depth * 0.5f), new Vector3(0.12f, 2.3f, depth), caseMat, false, 1f);
            if (!model) Box("ShelterSide", new Vector3(x + 2f, 1.25f, zb + depth * 0.5f), new Vector3(0.04f, 2.1f, depth), glass, false, 1f);
            if (poster != null)
            {
                var pm = new Material(Shader.Find("Standard")) { mainTexture = poster, color = Color.white };
                pm.SetFloat("_Glossiness", 0.2f);
                pm.EnableKeyword("_EMISSION");
                pm.SetTexture("_EmissionMap", poster);
                pm.SetColor("_EmissionColor", Color.white * 0.75f);
                pm.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
                Material pane = Mat("", new Color(0.86f, 0.9f, 0.95f, 0.16f), 0.97f, 1f);
                float pw = depth - 0.16f, ph = 2.0f, pz = zb + depth * 0.5f;
                for (int face = 0; face < 2; face++)
                {
                    float sx = face == 0 ? -1f : 1f;   // near face (toward the robot), far face
                    var q = GameObject.CreatePrimitive(PrimitiveType.Quad);
                    Object.Destroy(q.GetComponent<Collider>());
                    q.name = "ShelterPoster";
                    q.transform.SetParent(root, false);
                    q.transform.localPosition = Local(new Vector3(x - 2f + sx * 0.062f, 1.2f, pz));
                    q.transform.localRotation = Quaternion.Euler(0f, face == 0 ? 0f : 180f, 0f);
                    q.transform.localScale = new Vector3(pw, ph, 1f);
                    q.GetComponent<Renderer>().sharedMaterial = pm;
                    Box("ShelterPosterGlass", new Vector3(x - 2f + sx * 0.075f, 1.2f, pz), new Vector3(0.006f, ph + 0.06f, pw + 0.06f), pane, false, 1f);
                }
            }
            else
            {
                Sign("ShelterAdText", "SALE", new Vector3(x - 2.07f, 1.5f, zb + depth * 0.5f), 0f, false, new Color(0.85f, 0.2f, 0.25f), depth - 0.3f, new Vector3(-1f, 0f, 0f));
            }
            float yaw = Quaternion.LookRotation(LocalDir(new Vector3(0f, 0f, -1f)), Vector3.up).eulerAngles.y;
            if (!model) Prop(AE + "Prefabs/Props/Bench_01.prefab", new Vector3(x + 0.3f, 0f, zb + 0.35f), yaw + 180f, 0.85f);
            // Stop pole and sign, kerbside, beyond the shelter.
            Box("StopPole", new Vector3(x + 2.8f, 1.4f, kerbZ + 0.3f), new Vector3(0.07f, 2.8f, 0.07f), frame, false, 1f);
            Sign("StopSign", "BUS", new Vector3(x + 2.8f, 2.5f, kerbZ + 0.3f), 0f, false, new Color(0.1f, 0.35f, 0.7f), 0.7f, new Vector3(-1f, 0f, 0f));
            Material line = Mat("", new Color(0.9f, 0.75f, 0.15f), 0.2f, 1f);
            Box("BusBay", new Vector3(x + 1f, -RoadDrop + 0.003f, kerbZ - 1.7f), new Vector3(14f, 0.01f, 0.15f), line, false, 1f);
        }

        // A city bus from boxes: white body with a blue band, dark window strip, a lit destination
        // board, wheels, two door leaves per door on the kerb side; BusMover drives it.
        private static void Bus(float stopX, float arrive, float depart, string route)
        {
            const float L = 11f, Wd = 2.5f, H = 3.0f;
            var bus = new GameObject("Bus").transform;
            bus.SetParent(root, false);
            bus.localPosition = new Vector3(0f, -RoadDrop, 0f);
            Material body = Mat("", new Color(0.93f, 0.93f, 0.9f), 0.6f, 1f);
            Material band = Mat("", new Color(0.1f, 0.35f, 0.7f), 0.5f, 1f);
            Material win = Mat("", new Color(0.12f, 0.14f, 0.17f), 0.9f, 1f);
            Material tyre = Mat("", new Color(0.06f, 0.06f, 0.06f), 0.1f, 1f);
            Material doorM = Mat("", new Color(0.2f, 0.24f, 0.28f), 0.9f, 1f);
            GameObject B(string n, Vector3 c, Vector3 s, Material m)   // c, s in (along, up, left), relative to the bus centre
            {
                var g = GameObject.CreatePrimitive(PrimitiveType.Cube);
                g.name = n;
                Object.Destroy(g.GetComponent<Collider>());
                g.transform.SetParent(bus, false);
                g.transform.localPosition = new Vector3(-c.z, c.y, c.x);
                g.transform.localScale = new Vector3(s.z, s.y, s.x);
                g.GetComponent<Renderer>().sharedMaterial = m;
                return g;
            }
            B("BusBody", new Vector3(0f, 0.35f + (H - 0.35f) * 0.5f, 0f), new Vector3(L, H - 0.35f, Wd), body);
            B("BusBand", new Vector3(0f, 0.95f, 0f), new Vector3(L + 0.02f, 0.25f, Wd + 0.02f), band);
            B("BusWindows", new Vector3(-0.3f, 2.1f, 0f), new Vector3(L - 1.2f, 1.0f, Wd + 0.03f), win);
            B("BusWindscreen", new Vector3(L * 0.5f, 1.85f, 0f), new Vector3(0.03f, 1.6f, Wd - 0.2f), win);
            B("BusRearWindow", new Vector3(-L * 0.5f, 2.1f, 0f), new Vector3(0.03f, 0.9f, Wd - 0.4f), win);
            var board = B("BusBoard", new Vector3(L * 0.5f + 0.02f, 2.78f, 0f), new Vector3(0.03f, 0.28f, Wd - 0.5f), Emissive(new Color(1f, 0.6f, 0.1f), 1.2f));
            foreach (float ax in new[] { L * 0.5f - 2.2f, -L * 0.5f + 2.6f })
                foreach (float sz in new[] { Wd * 0.5f - 0.15f, -Wd * 0.5f + 0.15f })
                {
                    var w = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                    Object.Destroy(w.GetComponent<Collider>());
                    w.name = "BusWheel";
                    w.transform.SetParent(bus, false);
                    w.transform.localPosition = new Vector3(-sz, 0.48f, ax);
                    w.transform.localRotation = Quaternion.Euler(0f, 0f, 90f);
                    w.transform.localScale = new Vector3(0.96f, 0.16f, 0.96f);
                    w.GetComponent<Renderer>().sharedMaterial = tyre;
                }
            // Doors on the kerb side (+left in the frame): front door at the front axle, middle door.
            var doors = new List<Transform>();
            foreach (float dx in new[] { L * 0.5f - 0.9f, -0.4f })
            {
                doors.Add(B("BusDoor", new Vector3(dx + 0.3f, 1.35f, Wd * 0.5f + 0.01f), new Vector3(0.6f, 2.3f, 0.04f), doorM).transform);
                doors.Add(B("BusDoor", new Vector3(dx - 0.3f, 1.35f, Wd * 0.5f + 0.01f), new Vector3(0.6f, 2.3f, 0.04f), doorM).transform);
            }
            if (font != null)
            {
                var t = new GameObject("BusRoute");
                t.transform.SetParent(board.transform.parent, false);
                t.transform.localPosition = new Vector3(0f, 2.78f, L * 0.5f + 0.05f);
                t.transform.localRotation = Quaternion.LookRotation(Vector3.back, Vector3.up);
                var tm = t.AddComponent<TextMesh>();
                tm.text = route; tm.font = font; tm.fontSize = 96; tm.characterSize = 0.016f;
                tm.anchor = TextAnchor.MiddleCenter; tm.color = new Color(0.15f, 0.05f, 0f);
                if (textMat == null) { var sh = Shader.Find("SEAN/TextDepth"); textMat = sh != null ? new Material(sh) { mainTexture = font.material.mainTexture } : font.material; }
                t.GetComponent<MeshRenderer>().sharedMaterial = textMat;
            }
            // busstreet: a real city bus model (Sketchfab, CC-BY) over the same mover. It imports
            // mirrored, which puts its doors on its left, the kerb side of this street. The box
            // bus stays as the (hidden) door rig BusMover animates.
            if (busStreet)
            {
                var boxes = bus.GetComponentsInChildren<Renderer>(true);
                var model = Place("sf_bus", bus, 0f, false, 1f, new Vector3(L * 0.5f + 0.6f, 0f, 0f), new Vector3(1f, 0f, 0.5f));
                if (model != null)
                {
                    foreach (var r in boxes) { r.enabled = false; }
                    Debug.Log("[Commercial] bus: Sketchfab city bus model");
                }
            }
            // Kerb lane centre; the stop puts the front door at stopX.
            var mover = bus.gameObject.AddComponent<BusMover>();
            mover.laneZ = kerbZ - 1.75f;
            mover.stopX = stopX - (L * 0.5f - 0.9f);
            mover.arriveClock = arrive;
            mover.departClock = depart;
            mover.doors = doors.ToArray();
        }

        // Newsstand: an opaque kiosk on the pavement, another occluder.
        private static void Kiosk(float x, float z)
        {
            // (The UrbanSim food cart was tried here: its footprint, about 2.9 x 4.1 m at kiosk
            // height, hid the customers standing at the kiosk.) busstreet: a New York hot-dog cart
            // (Sketchfab, CC-BY) with umbrellas, about 1.6 x 1.6 m, inside the kiosk's footprint;
            // the collider is the kiosk's.
            if (busStreet && Place("sf_hotdog", root, 90f, false, 2.3f / 2.03f, new Vector3(x, 0f, z), new Vector3(0.5f, 0f, 0.5f)) != null)
            {
                var colH = new GameObject("KioskCollider").AddComponent<BoxCollider>();
                colH.transform.SetParent(root, false);
                colH.center = Local(new Vector3(x, 1.2f, z));
                colH.size = new Vector3(1.4f, 2.4f, 1.8f);
                return;
            }
            Material green = Mat("", new Color(0.18f, 0.32f, 0.24f), 0.3f, 1f);
            Box("Kiosk", new Vector3(x, 1.2f, z), new Vector3(1.8f, 2.4f, 1.4f), green, false, 1f);
            Box("KioskRoof", new Vector3(x, 2.48f, z), new Vector3(2.2f, 0.12f, 1.8f), Mat("", new Color(0.12f, 0.2f, 0.16f), 0.3f, 1f), false, 1f);
            Sign("KioskSign", "NEWS", new Vector3(x - 0.92f, 2.0f, z), 0f, false, new Color(0.75f, 0.1f, 0.1f), 1.0f, new Vector3(-1f, 0f, 0f));
            var col = new GameObject("KioskCollider").AddComponent<BoxCollider>();
            col.transform.SetParent(root, false);
            col.center = Local(new Vector3(x, 1.2f, z));
            col.size = new Vector3(1.4f, 2.4f, 1.8f);
        }

        // Construction barrier: a run of red-and-white panels along x from x to x+len, enclosing a
        // strip [z - width/2, z + width/2], plus cones at the near end. Narrows the walkway.
        private static void Barrier(float x, float z, float len, float width)
        {
            Material red = Mat("", new Color(0.85f, 0.15f, 0.12f), 0.3f, 1f);
            Material white = Mat("", new Color(0.95f, 0.95f, 0.93f), 0.3f, 1f);
            Material foot = Mat("", new Color(0.2f, 0.2f, 0.2f), 0.2f, 1f);
            for (int side = -1; side <= 1; side += 2)
            {
                float zz = z + side * width * 0.5f;
                for (float u = 0f; u < len - 0.01f; u += 1f)
                {
                    bool r = (Mathf.RoundToInt(u) & 1) == 0;
                    Box("BarrierPanel", new Vector3(x + u + 0.5f, 0.75f, zz), new Vector3(0.98f, 0.5f, 0.05f), r ? red : white, false, 1f);
                    Box("BarrierFoot", new Vector3(x + u + 0.05f, 0.25f, zz), new Vector3(0.05f, 0.5f, 0.05f), foot, false, 1f);
                    Box("BarrierBase", new Vector3(x + u + 0.05f, 0.03f, zz), new Vector3(0.12f, 0.06f, 0.45f), foot, false, 1f);
                }
            }
            Box("BarrierEnd", new Vector3(x, 0.75f, z), new Vector3(0.05f, 0.5f, width), red, false, 1f);
            Box("BarrierEnd", new Vector3(x + len, 0.75f, z), new Vector3(0.05f, 0.5f, width), white, false, 1f);
            Material cone = Mat("", new Color(1f, 0.45f, 0.05f), 0.3f, 1f);
            if (busStreet && UrbanSimAvailable())
            {
                for (int k = 0; k < 2; k++) { UProp("cone_a", new Vector3(x - 0.7f, 0f, z + (k - 0.5f) * width * 0.6f), 0f, 0.75f); }
                UProp("drum", new Vector3(x + len + 0.45f, 0f, z), 0f, 1.0f);
            }
            for (int k = 0; k < (busStreet && UrbanSimAvailable() ? 0 : 2); k++)
            {
                var c = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                Object.Destroy(c.GetComponent<Collider>());
                c.name = "Cone";
                c.transform.SetParent(root, false);
                c.transform.localPosition = Local(new Vector3(x - 0.7f, 0.3f, z + (k - 0.5f) * width * 0.6f));
                c.transform.localScale = new Vector3(0.3f, 0.3f, 0.3f);
                c.GetComponent<Renderer>().sharedMaterial = cone;
            }
            var col = new GameObject("BarrierCollider").AddComponent<BoxCollider>();
            col.transform.SetParent(root, false);
            col.center = Local(new Vector3(x + len * 0.5f, 0.75f, z));
            col.size = new Vector3(width, 1.5f, len);
        }

        // Café seating in front of the left shopfronts: tables with chairs over [x, x+len], from the
        // facade out to depth, edged by a low planter line.
        private static void Cafe(float x, float len, float depth)
        {
            float zf = leftFacadeZ;
            float yaw = Quaternion.LookRotation(LocalDir(new Vector3(1f, 0f, 0f)), Vector3.up).eulerAngles.y;
            for (float u = 0.8f; u < len; u += 1.7f)
            {
                Vector3 p = new Vector3(x + u, 0f, zf - depth * 0.5f);
                Prop(AE + "Prefabs/Props/Table_01.prefab", p, yaw, 0.75f);
                Prop(AE + "Prefabs/Props/Chair_01.prefab", p + new Vector3(0f, 0f, 0.55f), yaw + 180f, 0.9f);
                Prop(AE + "Prefabs/Props/Chair_01.prefab", p + new Vector3(0f, 0f, -0.55f), yaw, 0.9f);
                if (busStreet && UrbanSimAvailable() && ((int)(u / 1.7f) % 2 == 0)) { UProp("uv_parasol", p, yaw, 2.3f); }
            }
            Material hedge = Mat("", new Color(0.25f, 0.4f, 0.2f), 0.1f, 1f);
            Box("CafePlanter", new Vector3(x + len * 0.5f, 0.25f, zf - depth), new Vector3(len, 0.5f, 0.3f), hedge, false, 1f);
            if (busStreet && UrbanSimAvailable())
            {
                // Menu board at the cafe's near end, inside the planter line.
                UProp("board_chalk", new Vector3(x + 0.35f, 0f, zf - depth + 0.45f), yaw + 90f, 1.1f);
            }
            var col = new GameObject("CafeCollider").AddComponent<BoxCollider>();
            col.transform.SetParent(root, false);
            col.center = Local(new Vector3(x + len * 0.5f, 0.5f, zf - depth * 0.5f));
            col.size = new Vector3(depth, 1f, len);
        }

        // ---- primitives ----

        private static Vector3 Local(Vector3 xz) { return new Vector3(-xz.z, xz.y, xz.x); }   // (x along, z left) -> root local (x right, z forward)
        private static Vector3 LocalDir(Vector3 d) { return root.rotation * Local(d); }
        private static Vector3 LocalPerp(Vector3 nIn) { return new Vector3(-nIn.z, 0f, nIn.x); }   // along the facade, in the build frame

        private static GameObject Box(string name, Vector3 centreXZ, Vector3 sizeAlongUpLeft, Material m, bool collider, float tiling)
        {
            var g = GameObject.CreatePrimitive(PrimitiveType.Cube);
            g.name = name;
            if (!collider) { Object.Destroy(g.GetComponent<Collider>()); }
            g.transform.SetParent(root, false);
            g.transform.localPosition = Local(centreXZ);
            g.transform.localScale = new Vector3(sizeAlongUpLeft.z, sizeAlongUpLeft.y, sizeAlongUpLeft.x);
            var r = g.GetComponent<Renderer>();
            r.sharedMaterial = m;
            if (tiling != 1f && m.mainTexture != null)
            {
                r.material.mainTextureScale = new Vector2(sizeAlongUpLeft.z / 3f, tiling);
            }
            return g;
        }

        // A box in a shopfront's frame: centre at along u, inward v (negative = inside the shop),
        // bottom at height y; size along-facade w, height hh, depth d.
        private static GameObject BoxF(string name, Vector3 o, Vector3 a, Vector3 nIn, float u, float v, float y, float w, float hh, float d, Material m)
        {
            Vector3 c = o + a * u + nIn * v + Vector3.up * (y + hh * 0.5f);
            Vector3 size = Mathf.Abs(a.x) > 0.5f ? new Vector3(w, hh, d) : new Vector3(d, hh, w);
            return Box(name, c, size, m, false, 1f);
        }

        private static void Sign(string name, string text, Vector3 pXZ, float sgnUnused, bool endWall, Color bg, float width, Vector3 nIn = default(Vector3))
        {
            if (endWall) { nIn = new Vector3(-1f, 0f, 0f); }
            Vector3 size = Mathf.Abs(nIn.x) > 0.5f ? new Vector3(0.08f, 0.55f, width) : new Vector3(width, 0.55f, 0.08f);
            Box(name, pXZ + nIn * 0.05f, size, Mat("", bg, 0.3f, 1f), false, 1f);
            if (font == null) { return; }
            var t = new GameObject(name + "_Text");
            t.transform.SetParent(root, false);
            t.transform.localPosition = Local(pXZ + nIn * 0.1f);
            // TextMesh reads from the side its forward points away from.
            t.transform.rotation = Quaternion.LookRotation(-LocalDir(nIn), Vector3.up);
            var tm = t.AddComponent<TextMesh>();
            tm.text = text;
            tm.font = font;
            tm.fontSize = 96;
            tm.characterSize = 0.035f;
            tm.anchor = TextAnchor.MiddleCenter;
            tm.alignment = TextAlignment.Center;
            tm.color = Color.white;
            // The font's own material (GUI/Text Shader) ignores depth and drew the names over people.
            if (textMat == null)
            {
                var sh = Shader.Find("SEAN/TextDepth");
                textMat = sh != null ? new Material(sh) { mainTexture = font.material.mainTexture } : font.material;
            }
            t.GetComponent<MeshRenderer>().sharedMaterial = textMat;
        }

        private static void Prop(string path, Vector3 posXZ, float yawWorld, float height)
        {
            GameObject prefab = null;
#if UNITY_EDITOR
            prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(path);
#endif
            if (prefab == null) { Debug.LogWarning("[Commercial] missing prop " + path); return; }
            var g = Object.Instantiate(prefab, root, false);
            foreach (var c in g.GetComponentsInChildren<Collider>(true)) { c.enabled = false; }
            foreach (var l in g.GetComponentsInChildren<Light>(true)) { l.enabled = false; }
            // Keep the prefab root's own rotation (Blender FBX roots carry the -90 deg X axis fix).
            g.transform.rotation = Quaternion.Euler(0f, yawWorld, 0f) * (path.EndsWith(".fbx") ? prefab.transform.rotation : Quaternion.identity);
            var rs = g.GetComponentsInChildren<Renderer>();
            if (rs.Length == 0) { return; }
            Bounds b = rs[0].bounds;
            foreach (var r in rs) { b.Encapsulate(r.bounds); r.lightmapIndex = -1; }
            if (b.size.y > 1e-3f) { g.transform.localScale *= height / b.size.y; }
            rs = g.GetComponentsInChildren<Renderer>();
            b = rs[0].bounds;
            foreach (var r in rs) { b.Encapsulate(r.bounds); }
            Vector3 want = root.TransformPoint(Local(posXZ));
            g.transform.position += new Vector3(want.x - b.center.x, want.y - b.min.y, want.z - b.center.z);
        }

        // ---- UrbanSim assets (busstreet) ----

        private static bool? urbanSim;
        private static bool UrbanSimAvailable()
        {
            if (urbanSim == null)
            {
#if UNITY_EDITOR
                urbanSim = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(US + "Props/lamp_modern.fbx") != null;
#else
                urbanSim = false;
#endif
                if (urbanSim == false) { Debug.LogWarning("[Commercial] UrbanSim props not found under " + US + "; using the old props."); }
            }
            return urbanSim.Value;
        }

        private static void UProp(string name, Vector3 posXZ, float yawWorld, float height)
        {
            Prop(US + "Props/" + name + ".fbx", posXZ, yawWorld, height);
        }

        private static readonly List<Vector3> lamps = new List<Vector3>();

        // Puddles and potholes in world space (x, z, radius): pedestrians step around them in rain (WeatherOutfit).
        public static readonly List<Vector3> Puddles = new List<Vector3>();

        // Weather and pavement effects for busstreet, all visual (no colliders): rain or snow falling
        // over the encounter, puddles when wet, lamps lit at dusk, asphalt patches on cracked paving,
        // potholes and lifted slabs on broken paving.
        private static void StreetConditions()
        {
            var rnd = new System.Random(11);
            float R(float a, float b) { return a + (float)rnd.NextDouble() * (b - a); }
            if (Weather == "rain" || Weather == "snow") { Precipitation(Weather == "snow"); WeatherOutfitter.Install(Weather); }
            if (Wet)
            {
                var pud = DecalMat("puddle", new Color(0.09f, 0.1f, 0.11f, 0.85f), 0.98f);
                for (int i = 0; i < 26; i++)
                {
                    Decal(pud, new Vector3(R(-2f, 50f), 0.016f, R(kerbZ + 0.3f, leftFacadeZ - 0.4f)), R(0.6f, 2.2f), R(0.4f, 1.3f), R(0f, 180f));
                }
                for (int i = 0; i < 14; i++)
                {
                    Decal(pud, new Vector3(R(-2f, 55f), -RoadDrop + 0.006f, R(kerbZ - RoadWidth + 0.5f, kerbZ - 0.4f)), R(0.8f, 3f), R(0.5f, 1.4f), R(0f, 180f));
                }
            }
            if (Surface == "cracked")
            {
                var patch = DecalMat("patch", new Color(0.2f, 0.2f, 0.21f, 0.9f), 0.2f);
                for (int i = 0; i < 14; i++)
                {
                    Decal(patch, new Vector3(R(0f, 48f), 0.014f, R(kerbZ + 0.4f, leftFacadeZ - 0.6f)), R(0.5f, 1.8f), R(0.3f, 0.9f), R(-15f, 15f));
                }
            }
            if (Surface == "broken")
            {
                var hole = DecalMat("hole", new Color(0.07f, 0.06f, 0.05f, 0.95f), 0.1f);
                for (int i = 0; i < 12; i++)
                {
                    Decal(hole, new Vector3(R(2f, 46f), 0.015f, R(kerbZ + 0.4f, leftFacadeZ - 0.6f)), R(0.35f, 0.9f), R(0.3f, 0.7f), R(0f, 180f));
                }
                PavementMat(out float t);
                var slabMat = PavementMat(out t);
                for (int i = 0; i < 16; i++)
                {
                    var g = Box("LiftedSlab", new Vector3(R(2f, 46f), 0.03f, R(kerbZ + 0.4f, leftFacadeZ - 0.6f)), new Vector3(0.6f, 0.05f, 0.6f), slabMat, false, 1f);
                    Tile(g, 0.6f / t, 0.6f / t);
                    g.transform.rotation = Quaternion.Euler(R(-4f, 4f), root.eulerAngles.y + R(-6f, 6f), R(-4f, 4f));
                }
            }
            if (Weather == "dusk")
            {
                foreach (var p in lamps)
                {
                    var l = new GameObject("StreetLampLight").AddComponent<Light>();
                    l.transform.SetParent(root, false);
                    l.transform.localPosition = Local(p);
                    l.type = LightType.Point;
                    l.range = 13f;
                    l.intensity = 3.2f;
                    l.color = new Color(1f, 0.78f, 0.5f);
                    l.shadows = LightShadows.None;
                    l.renderMode = LightRenderMode.ForcePixel;
                }
            }
        }

        private static Texture2D blobTex;
        // Soft-edged irregular blob (alpha), shared by puddles, patches and holes.
        private static Material DecalMat(string name, Color c, float smooth)
        {
            if (blobTex == null)
            {
                const int N = 128;
                blobTex = new Texture2D(N, N, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp };
                var px = new Color[N * N];
                for (int y = 0; y < N; y++)
                    for (int x = 0; x < N; x++)
                    {
                        float u = (x + 0.5f) / N * 2f - 1f, v = (y + 0.5f) / N * 2f - 1f;
                        float ang = Mathf.Atan2(v, u);
                        float edge = 0.78f + 0.12f * Mathf.PerlinNoise(Mathf.Cos(ang) * 2f + 5f, Mathf.Sin(ang) * 2f + 5f) + 0.06f * Mathf.Sin(ang * 5f);
                        float r = Mathf.Sqrt(u * u + v * v);
                        float a = Mathf.Clamp01((edge - r) / 0.08f);
                        px[y * N + x] = new Color(1f, 1f, 1f, a);
                    }
                blobTex.SetPixels(px);
                blobTex.Apply(true);
            }
            var m = new Material(Shader.Find("Standard")) { name = name, mainTexture = blobTex, color = c };
            m.SetFloat("_Glossiness", smooth);
            m.SetFloat("_Mode", 2f);   // Fade
            m.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            m.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            m.SetInt("_ZWrite", 0);
            m.EnableKeyword("_ALPHABLEND_ON");
            m.renderQueue = 2460;
            return m;
        }

        private static void Decal(Material m, Vector3 posXZ, float len, float wid, float yawDeg)
        {
            var q = GameObject.CreatePrimitive(PrimitiveType.Quad);
            Object.Destroy(q.GetComponent<Collider>());
            q.name = "GroundDecal_" + m.name;
            q.transform.SetParent(root, false);
            q.transform.localPosition = Local(posXZ);
            q.transform.localRotation = Quaternion.Euler(90f, yawDeg, 0f);
            q.transform.localScale = new Vector3(len, wid, 1f);
            var r = q.GetComponent<Renderer>();
            r.sharedMaterial = m;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            if (m.name.Contains("puddle") || m.name.Contains("hole"))
            {
                Vector3 p = q.transform.position;
                Puddles.Add(new Vector3(p.x, p.z, 0.4f * Mathf.Max(len, wid) + 0.1f * Mathf.Min(len, wid)));
            }
        }

        // Rain (fast streaks) or snow (slow flakes) falling over the first 50 m of the street.
        private static void Precipitation(bool snow)
        {
            var go = new GameObject(snow ? "Snowfall" : "Rainfall");
            go.transform.SetParent(root, false);
            go.transform.localPosition = Local(new Vector3(22f, 9f, -1f));
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.loop = true;
            main.prewarm = true;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startLifetime = snow ? 9f : 0.85f;
            main.startSpeed = snow ? 1.1f : 13f;
            main.startSize = snow ? 0.05f : 0.016f;
            main.maxParticles = snow ? 12000 : 14000;
            main.startColor = snow ? new Color(1f, 1f, 1f, 0.95f) : new Color(0.8f, 0.84f, 0.9f, 0.6f);
            main.gravityModifier = snow ? 0.02f : 0.6f;
            var em = ps.emission;
            em.rateOverTime = snow ? 1300f : 11000f;
            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = new Vector3(14f, 56f, 0.1f);   // local X across, local Y along the street (after the turn below)
            var vel = ps.velocityOverLifetime;
            vel.enabled = true;
            vel.space = ParticleSystemSimulationSpace.World;
            // (All three axes as two-constant ranges: Unity rejects mixed modes and logs it every frame.)
            vel.y = new ParticleSystem.MinMaxCurve(snow ? -1.0f : -3.2f, snow ? -0.8f : -2.8f);
            vel.x = new ParticleSystem.MinMaxCurve(snow ? -0.25f : -0.4f, snow ? 0.25f : -0.1f);
            vel.z = new ParticleSystem.MinMaxCurve(snow ? -0.25f : 0f, snow ? 0.25f : 0.1f);
            // Emit downward: the box emits along its local +Z; turn that to straight down, with
            // local Y along the street.
            go.transform.rotation = root.rotation * Quaternion.Euler(90f, 0f, 0f);
            var r = go.GetComponent<ParticleSystemRenderer>();
            Material pm = null;
#if UNITY_EDITOR
            pm = UnityEditor.AssetDatabase.GetBuiltinExtraResource<Material>("Default-ParticleSystem.mat");
#endif
            if (pm != null) { r.sharedMaterial = new Material(pm); }
            if (snow) { r.renderMode = ParticleSystemRenderMode.Billboard; }
            else { r.renderMode = ParticleSystemRenderMode.Stretch; r.velocityScale = 0.035f; r.lengthScale = 1f; }
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            ps.Play(true);
        }

        private static readonly Dictionary<string, string> ShopHex = new Dictionary<string, string>
        {
            { "CAFE", "1f3d2b" }, { "BOOKS", "5a1a17" }, { "PHARMACY", "0f6b57" }, { "BAKERY", "7a4a1c" },
            { "FASHION", "151517" }, { "ELECTRONICS", "123a7a" }, { "FLOWERS", "7b2e57" }, { "SHOES", "3b322e" },
            { "BANK", "1e2238" }, { "TOYS", "c4790f" }, { "OPTICS", "2f2f5c" }, { "DELI", "641515" },
        };

        private static Texture2D LoadTex(string path)
        {
#if UNITY_EDITOR
            return UnityEditor.AssetDatabase.LoadAssetAtPath<Texture2D>(path);
#else
            return null;
#endif
        }

        // A printed, faintly lit sign board (generated texture per shop) facing the walkway.
        private static bool SignBoard(string shop, Vector3 pos, Vector3 nIn, float width, float height)
        {
            var tex = LoadTex(US + "Ground/Shopfront/sign_" + shop + ".png");
            if (tex == null) { return false; }
            string key = "sign|" + shop;
            if (!mats.TryGetValue(key, out var m))
            {
                m = new Material(Shader.Find("Standard")) { mainTexture = tex, color = Color.white };
                m.SetFloat("_Glossiness", 0.35f);
                m.EnableKeyword("_EMISSION");
                m.SetTexture("_EmissionMap", tex);
                m.SetColor("_EmissionColor", Color.white * (Weather == "dusk" ? 0.9f : 0.18f));
                m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
                mats[key] = m;
            }
            Box("SignBack_" + shop, pos + nIn * 0.02f, Mathf.Abs(nIn.x) > 0.5f ? new Vector3(0.06f, height + 0.1f, width + 0.1f) : new Vector3(width + 0.1f, height + 0.1f, 0.06f),
                Mat("", new Color(0.1f, 0.09f, 0.08f), 0.5f, 1f), false, 1f);
            var q = GameObject.CreatePrimitive(PrimitiveType.Quad);
            Object.Destroy(q.GetComponent<Collider>());
            q.name = "Sign_" + shop;
            q.transform.SetParent(root, false);
            q.transform.localPosition = Local(pos + nIn * 0.06f);
            q.transform.rotation = Quaternion.LookRotation(-LocalDir(nIn), Vector3.up);
            q.transform.localScale = new Vector3(width, height, 1f);
            q.GetComponent<Renderer>().sharedMaterial = m;
            return true;
        }

        private static Material AwningMat(string shop)
        {
            if (!ShopHex.TryGetValue(shop, out var hex)) { return null; }
            var tex = LoadTex(US + "Ground/Shopfront/awning_" + hex + ".png");
            if (tex == null) { return null; }
            var m = new Material(Shader.Find("Standard")) { mainTexture = tex, color = Color.white };
            m.SetFloat("_Glossiness", Wet ? 0.6f : 0.08f);
            return m;
        }

        // Places a model under `parent` (root or the bus) in the street frame (x along, z left):
        // turned yawRel about the parent's up axis, optionally mirrored, uniformly scaled, then
        // moved so the point at fractions `anchor` (along, -, left) of its bounding box, at its
        // base, lands on `target`. Returns null if the model is missing.
        private static GameObject Place(string name, Transform parent, float yawRel, bool mirror, float scale,
                                        Vector3 target, Vector3 anchor)
        {
            GameObject prefab = null;
#if UNITY_EDITOR
            prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(US + "Props/" + name + ".fbx");
#endif
            if (prefab == null) { return null; }
            var g = Object.Instantiate(prefab, parent, false);
            foreach (var c in g.GetComponentsInChildren<Collider>(true)) { c.enabled = false; }
            foreach (var l in g.GetComponentsInChildren<Light>(true)) { l.enabled = false; }
            g.transform.localRotation = Quaternion.Euler(0f, yawRel, 0f) * prefab.transform.localRotation;
            Vector3 s = prefab.transform.localScale * scale;
            if (mirror) { s.x = -s.x; }
            g.transform.localScale = s;
            g.transform.localPosition = Vector3.zero;
            var rs = g.GetComponentsInChildren<Renderer>();
            if (rs.Length == 0) { return g; }
            Vector3 mn = Vector3.positiveInfinity, mx = Vector3.negativeInfinity;
            foreach (var r in rs)
            {
                r.lightmapIndex = -1;
                Bounds b = r.bounds;
                for (int i = 0; i < 8; i++)
                {
                    Vector3 w = new Vector3((i & 1) == 0 ? b.min.x : b.max.x, (i & 2) == 0 ? b.min.y : b.max.y, (i & 4) == 0 ? b.min.z : b.max.z);
                    Vector3 p = parent.InverseTransformPoint(w);
                    mn = Vector3.Min(mn, p); mx = Vector3.Max(mx, p);
                }
            }
            // parent-local (x = -left, y, z = along) -> street frame (along, y, left)
            float aMin = mn.z, aMax = mx.z, lMin = -mx.x, lMax = -mn.x;
            float along = aMin + anchor.x * (aMax - aMin), left = lMin + anchor.z * (lMax - lMin);
            Vector3 shift = new Vector3(-(target.z - left), target.y - mn.y, target.x - along);
            g.transform.localPosition = shift;
            return g;
        }

        private static bool FarBlock(float zf)
        {
            // Row of buildings (66 m) from the near end, then a corner deli; their pavement strips
            // sit over the far pavement, facades on the line zf.
            var row = Place("sf_row", root, 0f, false, 1f, new Vector3(X0 + 33f, 0f, zf + 3.45f), new Vector3(0.5f, 0f, 1f));
            if (row == null) { return false; }
            Place("sf_twin", root, -90f, false, 1f, new Vector3(X0 + 66.2f, 0f, zf), new Vector3(0f, 0f, 1f));
            Debug.Log("[Commercial] far side: Sketchfab row buildings + corner deli");
            return true;
        }

        // Standard material from an UrbanSim ground set (BaseColor + Normal), or null if missing.
        private static Material GroundMat(string set, Color tint, float smooth)
        {
            string key = "us|" + set + "|" + tint;
            if (mats.TryGetValue(key, out var m)) { return m; }
            Texture2D baseTex = null, normal = null;
#if UNITY_EDITOR
            baseTex = UnityEditor.AssetDatabase.LoadAssetAtPath<Texture2D>(US + "Ground/" + set + "/" + set + "_2K_PNG_BaseColor.png")
                   ?? UnityEditor.AssetDatabase.LoadAssetAtPath<Texture2D>(US + "Ground/" + set + "/" + set + "_BaseColor.png");
            normal = UnityEditor.AssetDatabase.LoadAssetAtPath<Texture2D>(US + "Ground/" + set + "/" + set + "_2K_PNG_Normal.png")
                  ?? UnityEditor.AssetDatabase.LoadAssetAtPath<Texture2D>(US + "Ground/" + set + "/" + set + "_Normal.png");
#endif
            if (baseTex == null) { return null; }
            m = new Material(Shader.Find("Standard")) { mainTexture = baseTex, color = tint };
            m.SetFloat("_Glossiness", smooth);
            if (normal != null)
            {
                m.SetTexture("_BumpMap", normal);
                m.SetFloat("_BumpScale", 1f);
                m.EnableKeyword("_NORMALMAP");
            }
            mats[key] = m;
            return m;
        }

        // Texture repeats across a box's visible face (u, v), on its own material instance.
        private static void Tile(GameObject g, float u, float v)
        {
            var r = g.GetComponent<Renderer>();
            if (r == null || r.sharedMaterial == null || r.sharedMaterial.mainTexture == null) { return; }
            r.material.mainTextureScale = new Vector2(Mathf.Max(u, 0.01f), Mathf.Max(v, 0.01f));
        }

        // True when the rectangle (x0..x1, z0..z1) overlaps no element footprint or keep-clear zone.
        private static bool Free(float x0, float x1, float z0, float z1)
        {
            foreach (var o in occupied)
            {
                if (x1 > o.x && x0 < o.y && z1 > o.z && z0 < o.w) { return false; }
            }
            return true;
        }

        private static Material Mat(string aePath, Color fallback, float smooth, float tilingUnused)
        {
            string key = aePath + "|" + fallback;
            if (mats.TryGetValue(key, out var m)) { return m; }
            Material src = null;
#if UNITY_EDITOR
            if (!string.IsNullOrEmpty(aePath)) { src = UnityEditor.AssetDatabase.LoadAssetAtPath<Material>(AE + "Materials/" + aePath + ".mat"); }
#endif
            if (src != null) { m = new Material(src); }
            else
            {
                m = new Material(Shader.Find("Standard")) { color = fallback };
                m.SetFloat("_Glossiness", smooth);
                if (fallback.a < 1f)
                {
                    m.SetFloat("_Mode", 3f);
                    m.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.One);
                    m.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                    m.SetInt("_ZWrite", 0);
                    m.EnableKeyword("_ALPHAPREMULTIPLY_ON");
                    m.renderQueue = 3000;
                }
            }
            mats[key] = m;
            return m;
        }

        // A 2x2-tile texture (two alternating shades, thin grout lines), repeated.
        private static Material TileMat(Color a, Color b, Color grout, float smooth)
        {
            const int N = 256;
            var tex = new Texture2D(N, N, TextureFormat.RGB24, true) { wrapMode = TextureWrapMode.Repeat, anisoLevel = 8 };
            var px = new Color[N * N];
            var rnd = new System.Random(7);
            for (int y = 0; y < N; y++)
                for (int x = 0; x < N; x++)
                {
                    int tx = x / (N / 2), ty = y / (N / 2);
                    int lx = x % (N / 2), ly = y % (N / 2);
                    Color c = ((tx + ty) & 1) == 0 ? a : b;
                    if (lx < 2 || ly < 2) { c = grout; }
                    float n = (float)rnd.NextDouble() * 0.03f - 0.015f;
                    px[y * N + x] = new Color(c.r + n, c.g + n, c.b + n);
                }
            tex.SetPixels(px);
            tex.Apply(true);
            var m = new Material(Shader.Find("Standard")) { mainTexture = tex };
            m.SetFloat("_Glossiness", smooth);
            return m;
        }

        private static Material Emissive(Color c, float intensity)
        {
            string key = "emit|" + c + intensity;
            if (mats.TryGetValue(key, out var m)) { return m; }
            m = new Material(Shader.Find("Standard")) { color = c };
            m.EnableKeyword("_EMISSION");
            m.SetColor("_EmissionColor", c * intensity);
            m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            mats[key] = m;
            return m;
        }

        // ---- light and plaza ----

        private static void Relight()
        {
            Light sun = RenderSettings.sun;
            if (sun == null)
            {
                foreach (var l in Object.FindObjectsOfType<Light>())
                {
                    if (l.type == LightType.Directional && (sun == null || l.intensity > sun.intensity)) { sun = l; }
                }
            }
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Trilight;
            if (indoor)
            {
                // Under the ceiling: an even, bright, slightly warm indoor light, no sun shadows.
                if (sun != null)
                {
                    sun.transform.rotation = Quaternion.Euler(80f, root.eulerAngles.y + 30f, 0f);
                    sun.intensity = 0.35f;
                    sun.shadows = LightShadows.None;
                    sun.color = new Color(1f, 0.97f, 0.92f);
                }
                RenderSettings.ambientSkyColor = new Color(0.78f, 0.77f, 0.74f);
                RenderSettings.ambientEquatorColor = new Color(0.66f, 0.64f, 0.6f);
                RenderSettings.ambientGroundColor = new Color(0.42f, 0.4f, 0.37f);
                RenderSettings.reflectionIntensity = 0.3f;
                RenderSettings.fog = false;
            }
            else if (busStreet && UrbanSimAvailable() && WeatherLight(sun))
            {
                QualitySettings.shadowDistance = Mathf.Max(QualitySettings.shadowDistance, 60f);
            }
            else
            {
                if (sun != null)
                {
                    sun.transform.rotation = root.rotation * Quaternion.Euler(50f, 140f, 0f);
                    sun.intensity = 0.9f;
                    sun.shadows = LightShadows.Soft;
                    sun.shadowStrength = 0.55f;
                    sun.color = new Color(1f, 0.96f, 0.9f);
                }
                RenderSettings.ambientSkyColor = new Color(0.45f, 0.48f, 0.53f);
                RenderSettings.ambientEquatorColor = new Color(0.38f, 0.37f, 0.35f);
                RenderSettings.ambientGroundColor = new Color(0.22f, 0.21f, 0.19f);
                RenderSettings.reflectionIntensity = 0.5f;
            }
            DynamicGI.UpdateEnvironment();
        }

        // Sky, sun, ambient light and fog for the busstreet weather. Overcast, rain, fog and snow use
        // the real overcast HDR (no sun disc: sun pixels overflow half floats and the post-processed
        // sky goes black); sunny and dusk use Unity's procedural sky, whose sun stays in range.
        private static bool WeatherLight(Light sun)
        {
            float sunI = 0.9f, shadow = 0.6f, elev = 48f, amb = 1.0f;
            Color sunC = new Color(1f, 0.96f, 0.9f);
            bool ok;
            switch (Weather)
            {
                case "sunny": ok = ProceduralSky(1.25f, 1.0f, 0.045f); sunI = 1.35f; shadow = 0.9f; elev = 52f; break;
                case "dusk": ok = ProceduralSky(1.0f, 1.6f, 0.06f); sunI = 0.75f; shadow = 0.7f; elev = 5f; amb = 0.7f; sunC = new Color(1f, 0.58f, 0.32f); break;
                case "rain": ok = SkyFromHdr("overcast_soil_puresky", 0.55f); sunI = 0.3f; shadow = 0.25f; amb = 0.75f; break;
                case "fog": ok = SkyFromHdr("overcast_soil_puresky", 0.9f); sunI = 0.45f; shadow = 0.3f; break;
                case "snow": ok = SkyFromHdr("overcast_soil_puresky", 1.05f); sunI = 0.55f; shadow = 0.4f; break;
                default: ok = SkyFromHdr("overcast_soil_puresky", 1.0f); break;
            }
            if (!ok) { return false; }
            if (sun != null)
            {
                sun.transform.rotation = root.rotation * Quaternion.Euler(elev, 125f, 0f);
                sun.intensity = sunI;
                sun.shadows = LightShadows.Soft;
                sun.shadowStrength = shadow;
                sun.color = sunC;
                RenderSettings.sun = sun;
            }
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Skybox;
            RenderSettings.ambientIntensity = amb;
            RenderSettings.defaultReflectionMode = UnityEngine.Rendering.DefaultReflectionMode.Skybox;
            RenderSettings.reflectionIntensity = Wet ? 1.0f : 0.6f;
            RenderSettings.fog = true;
            switch (Weather)
            {
                case "fog": RenderSettings.fogMode = FogMode.Exponential; RenderSettings.fogDensity = 0.055f; RenderSettings.fogColor = new Color(0.77f, 0.79f, 0.81f); break;
                case "rain": RenderSettings.fogMode = FogMode.Linear; RenderSettings.fogStartDistance = 12f; RenderSettings.fogEndDistance = 85f; RenderSettings.fogColor = new Color(0.5f, 0.53f, 0.56f); break;
                case "snow": RenderSettings.fogMode = FogMode.Linear; RenderSettings.fogStartDistance = 18f; RenderSettings.fogEndDistance = 110f; RenderSettings.fogColor = new Color(0.82f, 0.84f, 0.87f); break;
                case "dusk": RenderSettings.fogMode = FogMode.Linear; RenderSettings.fogStartDistance = 40f; RenderSettings.fogEndDistance = 170f; RenderSettings.fogColor = new Color(0.52f, 0.43f, 0.42f); break;
                case "sunny": RenderSettings.fogMode = FogMode.Linear; RenderSettings.fogStartDistance = 70f; RenderSettings.fogEndDistance = 240f; RenderSettings.fogColor = new Color(0.72f, 0.8f, 0.9f); break;
                default: RenderSettings.fogMode = FogMode.Linear; RenderSettings.fogStartDistance = 45f; RenderSettings.fogEndDistance = 160f; RenderSettings.fogColor = new Color(0.78f, 0.8f, 0.83f); break;
            }
            Debug.Log("[Commercial] weather " + Weather + ", surface " + Surface);
            return true;
        }

        private static bool ProceduralSky(float exposure, float atmosphere, float sunSize)
        {
            var sh = Shader.Find("Skybox/Procedural");
            if (sh == null) { return false; }
            var sky = new Material(sh);
            sky.SetFloat("_Exposure", exposure);
            sky.SetFloat("_AtmosphereThickness", atmosphere);
            sky.SetFloat("_SunSize", sunSize);
            sky.SetColor("_SkyTint", new Color(0.5f, 0.5f, 0.5f));
            sky.SetColor("_GroundColor", new Color(0.37f, 0.35f, 0.34f));
            RenderSettings.skybox = sky;
            return true;
        }

        private static bool SkyFromHdr(string name, float exposure)
        {
            if (!SkyFromHdr(name)) { return false; }
            RenderSettings.skybox.SetFloat("_Exposure", exposure);
            return true;
        }

        // Panoramic skybox from an UrbanSim HDR; false if the file is missing.
        private static bool SkyFromHdr(string name)
        {
            Texture2D hdr = null;
#if UNITY_EDITOR
            hdr = UnityEditor.AssetDatabase.LoadAssetAtPath<Texture2D>(US + "Skies/" + name + ".hdr");
#endif
            var sh = Shader.Find("Skybox/Panoramic");
            if (hdr == null || sh == null) { Debug.LogWarning("[Commercial] sky " + name + " not available"); return false; }
            var sky = new Material(sh);
            sky.SetTexture("_MainTex", hdr);
            sky.SetFloat("_Exposure", 1.0f);
            sky.SetFloat("_Rotation", 0f);
            RenderSettings.skybox = sky;
            Debug.Log("[Commercial] sky " + name);
            return true;
        }

        private static int HidePlaza()
        {
            var env = GameObject.Find("Environment");
            if (env == null) { Debug.LogWarning("[Commercial] no 'Environment' root; plaza left visible."); return 0; }
            int hidden = 0;
            foreach (var r in env.GetComponentsInChildren<Renderer>(true)) { if (r.enabled) { r.enabled = false; hidden++; } }
            foreach (var c in env.GetComponentsInChildren<Collider>(true)) { if (c.bounds.size.y > 0.5f) { c.enabled = false; } }
            return hidden;
        }
    }
}
