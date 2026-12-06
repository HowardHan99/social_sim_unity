using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace SEAN.AutoTrial
{
    /// <summary>
    /// --environment herald: the Valdrada Herald Square twin (native web-client shaders,
    /// Assets/ExternalAssets/Valdrada/Native/HeraldSquareNative.prefab, built by ValdradaNative.Build + SavePrefab) moved so
    /// that one sampled city route (C:/valdrada_work/tools/herald_scenes.cjs -> tools/city_scene.py) lies on the scripted
    /// robot's line: the route point at clock 0 sits on the line origin and the route heading on the line direction.
    /// The Outdoor scene's dressing is hidden (its flat ground colliders stay under the robot). Vehicles (the web client's
    /// fleet24, Assets/ExternalAssets/Valdrada/Fleet) run on the scene clock (ScriptedRobotDriver.Clock), like ScriptedWalker.
    ///   --element "city:file=C:/valdrada_work/scenes/trial/hs14_spec.json"
    /// spec: { origin:[x,z], dir:[dx,dz], groundY, vehicles:[{kind,taxi,role,r,g,b,metal,k:[s,x,z,...]}] } in city coords.
    /// </summary>
    public static class CityEnvironment
    {
        public const string Name = "herald";
        public static bool IsCity(string env) { return env == Name; }
        const string PrefabPath = "Assets/ExternalAssets/Valdrada/Native/HeraldSquareNative.prefab";
        const string FleetDir = "Assets/ExternalAssets/Valdrada/Fleet/";

        [System.Serializable] public class Veh { public string kind, role; public bool taxi; public float r = 1, g = 1, b = 1, metal; public float[] k; }
        [System.Serializable] public class Spec { public float[] origin; public float[] dir; public float groundY; public float[] sunDir; public Veh[] vehicles; }

        public static Transform CityRoot { get; private set; }

        public static GameObject Build(Vector3 robotOrigin, Vector3 travel, string elements)
        {
            string file = null;
            foreach (var e in (elements ?? "").Split(';'))
            {
                if (!e.StartsWith("city:")) continue;
                foreach (var kv in e.Substring(5).Split(',')) { var p = kv.Split(new[] { '=' }, 2); if (p.Length == 2 && p[0] == "file") file = p[1]; }
            }
            if (file == null || !File.Exists(file)) { Debug.LogError("[City] no spec file (--element city:file=...): " + file); return null; }
            var spec = JsonUtility.FromJson<Spec>(File.ReadAllText(file));
            GameObject prefab = null;
#if UNITY_EDITOR
            prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
#endif
            if (prefab == null) { Debug.LogError("[City] cannot load " + PrefabPath); return null; }
            var city = Object.Instantiate(prefab);
            city.name = "HeraldSquareCity";
            CityRoot = city.transform;

            travel.y = 0f; travel.Normalize();
            var cityDir = new Vector3(spec.dir[0], 0f, spec.dir[1]).normalized;
            var rot = Quaternion.LookRotation(travel, Vector3.up) * Quaternion.Inverse(Quaternion.LookRotation(cityDir, Vector3.up));
            var o = new Vector3(spec.origin[0], spec.groundY, spec.origin[1]);
            city.transform.SetPositionAndRotation(new Vector3(robotOrigin.x, 0f, robotOrigin.z) - rot * o, rot);

            int hidden = HideOutdoor();
            // city walkers run on timetables: their colliders only shove the scripted robot (it climbed one at the line start)
            // (disabling them dropped the walkers through the floor: they carry rigidbodies) -> ignore robot-walker pairs only
            int nc = 0;
            var drv = Object.FindObjectOfType<ScriptedRobotDriver>();
            var robotCols = drv != null ? drv.GetComponentsInChildren<Collider>(true) : new Collider[0];
            foreach (var w in Object.FindObjectsOfType<ScriptedWalker>())
                foreach (var c in w.GetComponentsInChildren<Collider>(true))
                    foreach (var rc in robotCols) { if (c != null && rc != null) { Physics.IgnoreCollision(c, rc, true); nc++; } }
            Debug.Log("[City] robot-walker collision pairs ignored: " + nc + " (robot colliders " + robotCols.Length + ")");
            // the web client's day sun, carried through the same rotation
            var sd = spec.sunDir != null && spec.sunDir.Length == 3 ? new Vector3(spec.sunDir[0], spec.sunDir[1], spec.sunDir[2]) : new Vector3(0.5856f, 0.6691f, -0.4575f);
            Light sun = null;
            foreach (var l in Object.FindObjectsOfType<Light>()) { if (l.type == LightType.Directional) { if (sun == null) sun = l; else l.enabled = false; } }
            if (sun != null)
            {
                sun.transform.rotation = Quaternion.LookRotation(-(rot * sd.normalized));
                sun.color = new Color(1f, 0.867f, 0.78f); sun.intensity = 1.15f; sun.shadows = LightShadows.Soft; sun.shadowStrength = 0.85f;
            }
            QualitySettings.shadowDistance = 120f;
            var binder = city.GetComponent<global::SEAN.Valdrada.ValdradaMaterialBinder>();
            if (binder != null) binder.Apply();

            int nv = 0;
            if (spec.vehicles != null)
            {
                var vroot = new GameObject("CityVehicles").transform; vroot.SetParent(city.transform, false);
                var mover = vroot.gameObject.AddComponent<CityVehicleMover>();
                foreach (var v in spec.vehicles)
                {
                    var go = SpawnVehicle(v, vroot); if (go == null) continue;
                    mover.Add(v, go.transform); nv++;
                }
                mover.Tick(0f);
            }
            Debug.Log($"[City] built from {Path.GetFileName(file)}: origin ({spec.origin[0]:F1},{spec.origin[1]:F1}) dir ({spec.dir[0]:F2},{spec.dir[1]:F2}), {nv} vehicles, {hidden} Outdoor renderers hidden");
            return city;
        }

        static int HideOutdoor()
        {
            var env = GameObject.Find("Environment");
            if (env == null) return 0;
            int n = 0;
            foreach (var r in env.GetComponentsInChildren<Renderer>(true)) { if (r.enabled) { r.enabled = false; n++; } }
            foreach (var c in env.GetComponentsInChildren<Collider>(true)) { if (c.bounds.size.y > 0.5f) c.enabled = false; }
            foreach (var t in env.GetComponentsInChildren<Terrain>(true)) t.drawHeightmap = false;
            return n;
        }

        static readonly Dictionary<string, GameObject> fleet = new Dictionary<string, GameObject>();
        static GameObject SpawnVehicle(Veh v, Transform parent)
        {
            GameObject src = null;
#if UNITY_EDITOR
            if (!fleet.TryGetValue(v.kind, out src)) { src = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(FleetDir + v.kind + ".glb"); fleet[v.kind] = src; }
#endif
            if (src == null) { Debug.LogWarning("[City] missing vehicle " + v.kind); return null; }
            var go = Object.Instantiate(src, parent); go.name = "veh_" + v.kind + "_" + v.role;
            var col = new Color(v.r, v.g, v.b, 1f);
            var c = QualitySettings.activeColorSpace == ColorSpace.Linear ? col : col.gamma;
            var mpb = new MaterialPropertyBlock();
            foreach (var rr in go.GetComponentsInChildren<Renderer>(true))
            {
                var mats = rr.sharedMaterials;
                for (int i = 0; i < mats.Length; i++)
                {
                    if (mats[i] == null || !mats[i].name.StartsWith("paint")) continue;
                    mpb.Clear(); mpb.SetColor("baseColorFactor", c); mpb.SetColor("_Color", c); mpb.SetColor("_BaseColor", c);
                    mpb.SetFloat("metallicFactor", v.metal); mpb.SetFloat("roughnessFactor", v.metal > 0 ? 0.4f : 0.32f);
                    rr.SetPropertyBlock(mpb, i);
                }
            }
            return go;
        }
    }

    /// <summary>City vehicles on the scene clock: keys (s, x, z) in city coords (the city root's local frame).</summary>
    public class CityVehicleMover : MonoBehaviour
    {
        readonly List<(CityEnvironment.Veh v, Transform t, float yaw)> items = new List<(CityEnvironment.Veh, Transform, float)>();
        ScriptedRobotDriver driver;

        public void Add(CityEnvironment.Veh v, Transform t)
        {
            var k = v.k; int n = k.Length / 3;
            float dx = k[n * 3 - 2] - k[1], dz = k[n * 3 - 1] - k[2];
            items.Add((v, t, Mathf.Atan2(dx, dz) * Mathf.Rad2Deg));
        }

        void Update()
        {
            if (driver == null) driver = FindObjectOfType<ScriptedRobotDriver>();
            Tick(driver != null ? driver.Clock : 0f);
        }

        public void Tick(float s)
        {
            foreach (var (v, t, yaw0) in items)
            {
                var k = v.k; int n = k.Length / 3; Vector2 vel = Vector2.zero; Vector3 p;
                if (s <= k[0]) p = new Vector3(k[1], 0, k[2]);
                else if (s >= k[n * 3 - 3]) p = new Vector3(k[n * 3 - 2], 0, k[n * 3 - 1]);
                else
                {
                    int i = 1; while (i < n - 1 && s > k[i * 3]) i++;
                    float s0 = k[i * 3 - 3], s1 = k[i * 3], u = (s - s0) / Mathf.Max(1e-4f, s1 - s0);
                    if (v.role == "bus" && (i == 1 || i == 3)) u = i == 1 ? 1f - (1f - u) * (1f - u) : u * u;
                    vel = new Vector2(k[i * 3 + 1] - k[i * 3 - 2], k[i * 3 + 2] - k[i * 3 - 1]);
                    p = new Vector3(Mathf.Lerp(k[i * 3 - 2], k[i * 3 + 1], u), 0, Mathf.Lerp(k[i * 3 - 1], k[i * 3 + 2], u));
                }
                // static vehicles: heading along their own key spread, or the stored direction sign (keys equal -> yaw0 from ds)
                float yaw = vel.sqrMagnitude > 1e-4f ? Mathf.Atan2(vel.x, vel.y) * Mathf.Rad2Deg : yaw0;
                t.localPosition = p; t.localRotation = Quaternion.Euler(0, yaw, 0);
            }
        }
    }
}
