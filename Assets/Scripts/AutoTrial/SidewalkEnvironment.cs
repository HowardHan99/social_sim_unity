using UnityEngine;

namespace SEAN.AutoTrial
{
    /// <summary>
    /// --environment sidewalk: dresses the scripted-robot encounter as a residential street. The
    /// AE New York street (ResidentialNY.prefab, ResidentialEnvironmentBuilder) is laid over the
    /// Outdoor scene so that its south sidewalk runs along the robot's line -- the building
    /// fronts on the pedestrian's side, the curb and road on the robot's -- and the Outdoor plaza
    /// is hidden. The plaza's flat ground colliders stay (the robot and the pedestrians keep
    /// walking on them), so trajectories, NavMesh and ROS are unchanged.
    ///
    /// The south sidewalk (prefab frame, metres): curb at z -1.5, building fronts at z -4.8, walkable
    /// from x -47 to +11. Lampposts, tree pits, bins and bags line the curb (z -2 .. -2.5) and stoops
    /// the fronts (z -4 .. -4.5), leaving a clear band z -3.95 .. -2.45; the robot and the pedestrian
    /// (0.8 m apart) are centred on it. Low props inside the band in the street's length are
    /// removed, the street's own colliders are switched off (a 10 cm curb or a stoop would catch
    /// the robot) and one box collider is put along the building fronts: SFAgent's wall force only
    /// sees BoxColliders.
    /// </summary>
    public static class SidewalkEnvironment
    {
        public const string Name = "sidewalk";
        private const string PrefabPath = "Assets/Environments/Prefabs/ResidentialNY.prefab";
        private const float BandCenterZ = -3.2f, BandHalfWidth = 0.75f, FrontsZ = -4.45f;
        private const float StreetMinX = -47f, StreetMaxX = 11f;
        // Robot start along the street: 45 m of sidewalk ahead when it walks toward -x.
        private const float RobotStartXWest = -2f, RobotStartXEast = -36f;
        // The street block's footprint (renderer bounds x -54..61, z -48..52); copies tile around it.
        private static readonly Vector3 BlockSize = new Vector3(115.3f, 0f, 99.8f);
        private static readonly Vector3 BlockCenter = new Vector3(3.65f, 0f, 2.3f);

        public static GameObject Build(Vector3 robotPos, Vector3 travel, Vector3 pedPos)
        {
            GameObject prefab = null;
#if UNITY_EDITOR
            prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
#endif
            if (prefab == null)
            {
                Debug.LogError("[Sidewalk] cannot load " + PrefabPath + " -- keeping the Outdoor plaza.");
                return null;
            }
            travel.y = 0f;
            travel.Normalize();
            Vector3 leftW = -Vector3.Cross(Vector3.up, travel);
            Vector3 toPed = pedPos - robotPos;
            float lateral = Vector3.Dot(toPed, leftW);
            // Fronts on the pedestrian's side: walking toward the prefab's -x the fronts (-z) are
            // on the left, toward +x on the right.
            bool pedOnLeft = lateral >= 0f;
            Vector3 travelP = pedOnLeft ? Vector3.left : Vector3.right;
            Vector3 robotP = new Vector3(pedOnLeft ? RobotStartXWest : RobotStartXEast, 0f,
                BandCenterZ + Mathf.Abs(lateral) * 0.5f);

            var street = Object.Instantiate(prefab);
            street.name = "SidewalkEnvironment";
            int removed = 0;
            foreach (var r in street.GetComponentsInChildren<Renderer>(true))
            {
                var b = r.bounds;
                if (b.size.y > 3f || b.max.y < 0.05f || r.name.StartsWith("Optimized_Scene") || r.name.StartsWith("Fallen_Leaves")) { continue; }
                if (b.max.x < StreetMinX || b.min.x > StreetMaxX) { continue; }
                if (b.max.z < BandCenterZ - BandHalfWidth || b.min.z > BandCenterZ + BandHalfWidth) { continue; }
                r.gameObject.SetActive(false);
                removed++;
            }
            foreach (var c in street.GetComponentsInChildren<Collider>(true)) { c.enabled = false; }
            var fronts = new GameObject("BuildingFronts").AddComponent<BoxCollider>();
            fronts.transform.SetParent(street.transform, false);
            fronts.center = new Vector3((StreetMinX + StreetMaxX) * 0.5f, 1.5f, FrontsZ - 0.15f);
            fronts.size = new Vector3(StreetMaxX - StreetMinX, 3f, 0.3f);

            var rot = Quaternion.Euler(0f, Vector3.SignedAngle(travelP, travel, Vector3.up), 0f);
            street.transform.rotation = rot;
            Vector3 pos = robotPos - rot * robotP;
            street.transform.position = new Vector3(pos.x, 0f, pos.z);

            // The block alone ends in empty sky down every cross street and between the far
            // buildings (with the skybox's yellow horizon showing); ring it with copies, every
            // other one turned round so the repeat is less obvious, over a road-coloured floor.
            for (int i = -1; i <= 1; i++)
                for (int j = -1; j <= 1; j++)
                {
                    if (i == 0 && j == 0) { continue; }
                    var tile = Object.Instantiate(prefab, street.transform, false);
                    tile.name = "Backdrop_" + i + "_" + j;
                    bool turn = ((i + j) & 1) != 0;
                    tile.transform.localRotation = Quaternion.Euler(0f, turn ? 180f : 0f, 0f);
                    Vector3 offset = new Vector3(i * BlockSize.x, 0f, j * BlockSize.z);
                    tile.transform.localPosition = turn ? 2f * BlockCenter + offset : offset;
                    foreach (var c in tile.GetComponentsInChildren<Collider>(true)) { c.enabled = false; }
                }
            var floor = GameObject.CreatePrimitive(PrimitiveType.Plane);
            floor.name = "BackdropFloor";
            Object.Destroy(floor.GetComponent<Collider>());
            floor.transform.SetParent(street.transform, false);
            floor.transform.localPosition = new Vector3(BlockCenter.x, -0.15f, BlockCenter.z);
            floor.transform.localScale = new Vector3(80f, 1f, 80f);
            var floorMat = floor.GetComponent<Renderer>().material;
            floorMat.color = new Color(0.27f, 0.28f, 0.3f);
            if (floorMat.HasProperty("_Glossiness")) { floorMat.SetFloat("_Glossiness", 0.05f); }

            // The pack's *_Collider meshes carry a MeshRenderer with an untextured white material,
            // coincident with the real ground and house surfaces: in sun they wash the street out.
            // The ground's materials are smoothness 0.5, so at the camera's grazing angle the road
            // and paving mirror the bright sky and read as white; concrete and asphalt are rough.
            // Per-renderer instances, so the pack's material assets stay untouched.
            foreach (var r in street.GetComponentsInChildren<Renderer>(true))
            {
                if (r.name.EndsWith("_Collider")) { r.enabled = false; continue; }
                // Lightmap indices from the pack's own bake would sample the Outdoor scene's maps.
                r.lightmapIndex = -1;
                if (!r.name.StartsWith("Optimized_Scene")) { continue; }
                foreach (var m in r.materials)
                {
                    if (m.HasProperty("_Glossiness")) { m.SetFloat("_Glossiness", 0.12f); }
                }
            }

            // Each copy of the pack brings its own directional light: nine extra suns.
            foreach (var l in street.GetComponentsInChildren<Light>(true)) { l.enabled = false; }

            Relight(rot);
            int hidden = HidePlaza();
            Debug.Log("[Sidewalk] street placed at " + street.transform.position.ToString("F2") + " yaw "
                + rot.eulerAngles.y.ToString("F1") + ", pedestrian on the " + (pedOnLeft ? "left" : "right")
                + " (lateral " + lateral.ToString("F2") + " m), " + removed + " props cleared from the band, "
                + hidden + " plaza renderers hidden");
            return street;
        }

        // The plaza's sun comes from behind the fronts and leaves the whole sidewalk in shadow
        // under a blue skybox ambient. Soft, lightly overcast daylight instead: a weak warm sun
        // high over the road side (fronts face the road, +z in the street frame) with light
        // shadows, a neutral three-colour ambient carrying most of the light, and dimmed sky
        // reflections. A strong sun gave people hard, plastic-looking shading.
        private static void Relight(Quaternion streetRot)
        {
            Light sun = RenderSettings.sun;
            if (sun == null)
            {
                foreach (var l in Object.FindObjectsOfType<Light>())
                {
                    if (l.type == LightType.Directional && (sun == null || l.intensity > sun.intensity)) { sun = l; }
                }
            }
            if (sun != null)
            {
                sun.transform.rotation = streetRot * Quaternion.Euler(52f, 205f, 0f);
                Debug.Log("[Sidewalk] plaza sun was " + sun.intensity.ToString("F2") + " " + sun.transform.eulerAngles.ToString("F0") + ", ambient " + RenderSettings.ambientMode + " x" + RenderSettings.ambientIntensity.ToString("F2"));
                sun.intensity = 0.85f;
                sun.color = new Color(1f, 0.96f, 0.9f);
                sun.shadows = LightShadows.Soft;
                sun.shadowStrength = 0.6f;
            }
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.42f, 0.45f, 0.5f);
            RenderSettings.ambientEquatorColor = new Color(0.36f, 0.35f, 0.33f);
            RenderSettings.ambientGroundColor = new Color(0.2f, 0.19f, 0.17f);
            RenderSettings.reflectionIntensity = 0.5f;
            DynamicGI.UpdateEnvironment();
            Debug.Log("[Sidewalk] relit: sun " + (sun != null ? sun.name + " " + sun.transform.eulerAngles.ToString("F0") : "none"));
        }

        // The Outdoor scene's dressing lives under its "Environment" root: hide every renderer and
        // switch off every collider that stands up (buildings, trees); keep the flat ground.
        private static int HidePlaza()
        {
            var env = GameObject.Find("Environment");
            if (env == null)
            {
                Debug.LogWarning("[Sidewalk] no 'Environment' root in the scene; plaza left visible.");
                return 0;
            }
            int hidden = 0;
            foreach (var r in env.GetComponentsInChildren<Renderer>(true))
            {
                if (r.enabled) { r.enabled = false; hidden++; }
            }
            foreach (var c in env.GetComponentsInChildren<Collider>(true))
            {
                if (c.bounds.size.y > 0.5f) { c.enabled = false; }
            }
            return hidden;
        }
    }
}
