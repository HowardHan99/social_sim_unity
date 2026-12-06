using UnityEditor;
using UnityEngine;

namespace SEAN.AutoTrial.EditorTools
{
    /// <summary>
    /// Diagnostic (2026-11-18): instantiates the Sketchfab-derived FBX props at the origin with
    /// identity yaw and logs their world bounds and where named parts land, so the street builder
    /// knows each model's long axis and which way its front/doors/shopfront face in Unity.
    /// Run via run_trial.py --exec-editor-method SEAN.AutoTrial.EditorTools.UrbanSimAxisProbe.Run
    /// </summary>
    public static class UrbanSimAxisProbe
    {
        private static readonly string[][] Probes =
        {
            new[] { "sf_bus", "Wheel_RR", "Wheel_RL", "Object_16" },     // rear-right wheel, rear-left wheel, front panel
            new[] { "sf_shelter" },
            new[] { "sf_row", "Object_776" },                              // pavement strip in front of the shops
            new[] { "sf_twin", "Object_50" },
            new[] { "sf_hotdog", "e07_low" },
        };

        public static void Run()
        {
            foreach (var p in Probes)
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/ExternalAssets/UrbanSim/Props/" + p[0] + ".fbx");
                if (prefab == null) { Debug.Log("[AxisProbe] missing " + p[0]); continue; }
                var g = Object.Instantiate(prefab);
                g.transform.position = Vector3.zero;
                var rs = g.GetComponentsInChildren<Renderer>();
                Bounds b = rs[0].bounds;
                foreach (var r in rs) { b.Encapsulate(r.bounds); }
                Debug.Log("[AxisProbe] " + p[0] + " rootRot=" + prefab.transform.rotation.eulerAngles.ToString("F0")
                    + " min=" + b.min.ToString("F2") + " max=" + b.max.ToString("F2") + " renderers=" + rs.Length);
                for (int i = 1; i < p.Length; i++)
                {
                    foreach (var r in rs)
                    {
                        if (!r.name.StartsWith(p[i])) { continue; }
                        Debug.Log("[AxisProbe]   " + p[0] + "." + r.name + " centre=" + r.bounds.center.ToString("F2"));
                        break;
                    }
                }
                Object.DestroyImmediate(g);
            }
        }
    }
}
