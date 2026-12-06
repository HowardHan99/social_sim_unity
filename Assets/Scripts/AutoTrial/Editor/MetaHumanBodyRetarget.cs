using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace SEAN.AutoTrial
{
    /// <summary>
    /// Re-fits a clothed Peds24 / Rocketbox body onto a MetaHuman's own skeleton and body shape, keeping the MetaHuman
    /// head (face mesh + grooms) on its own neck. Each source vertex is expressed per influencing humanoid bone in a
    /// canonical segment frame (along = bone axis normalised by bone length, radial distance + angle around it) and
    /// re-emitted in the matching MetaHuman segment: bone lengths come from the MetaHuman, and the radial distance is
    /// shifted by how much this MetaHuman's body surface deviates from the mean MetaHuman body of the same gender
    /// (ray-measured per segment on a t x angle grid), so heavy bodies widen the clothes while loose garments keep
    /// their own drape. Skin weights move to the MetaHuman humanoid joints. Both rigs are posed with the animator in
    /// standing idle first and the new mesh is bound in that pose.
    /// Output: Resources/Prefabs/Rocketbox/Mhb_&lt;Mh&gt;_&lt;Source&gt;.prefab.
    ///   env MHB_JOBS = "Jorge:Peds24_Male_Afro_V1,Sunita:Medical_Female_01" (default: a small demo set)
    /// </summary>
    public static class MetaHumanBodyRetarget
    {
        const string Prefabs = "Assets/Resources/Prefabs/Rocketbox";
        const string OutDir = "Assets/PedestrianAssets/MetaHumans/_Fit";
        static readonly HashSet<string> Female = new HashSet<string> { "Sunita", "Ada", "Aera", "Asha", "Celeste", "Etta", "Grace", "Jelena", "Lani", "Sook-ja", "Tuya", "Vivian", "Zuri" };
        const int TB = 10, AB = 24;   // delta grid: along-bone bins x angle bins

        static string Env(string k) { return System.Environment.GetEnvironmentVariable(k); }

        // segment chain shared by both rigs (UpperChest folded into Chest so the spine splits identically)
        static readonly HumanBodyBones[] Segs =
        {
            HumanBodyBones.Hips, HumanBodyBones.Spine, HumanBodyBones.Chest, HumanBodyBones.Neck, HumanBodyBones.Head,
            HumanBodyBones.LeftShoulder, HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand,
            HumanBodyBones.RightShoulder, HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand,
            HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot, HumanBodyBones.LeftToes,
            HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot, HumanBodyBones.RightToes,
            HumanBodyBones.LeftThumbProximal, HumanBodyBones.LeftThumbIntermediate, HumanBodyBones.LeftThumbDistal,
            HumanBodyBones.LeftIndexProximal, HumanBodyBones.LeftIndexIntermediate, HumanBodyBones.LeftIndexDistal,
            HumanBodyBones.LeftMiddleProximal, HumanBodyBones.LeftMiddleIntermediate, HumanBodyBones.LeftMiddleDistal,
            HumanBodyBones.LeftRingProximal, HumanBodyBones.LeftRingIntermediate, HumanBodyBones.LeftRingDistal,
            HumanBodyBones.LeftLittleProximal, HumanBodyBones.LeftLittleIntermediate, HumanBodyBones.LeftLittleDistal,
            HumanBodyBones.RightThumbProximal, HumanBodyBones.RightThumbIntermediate, HumanBodyBones.RightThumbDistal,
            HumanBodyBones.RightIndexProximal, HumanBodyBones.RightIndexIntermediate, HumanBodyBones.RightIndexDistal,
            HumanBodyBones.RightMiddleProximal, HumanBodyBones.RightMiddleIntermediate, HumanBodyBones.RightMiddleDistal,
            HumanBodyBones.RightRingProximal, HumanBodyBones.RightRingIntermediate, HumanBodyBones.RightRingDistal,
            HumanBodyBones.RightLittleProximal, HumanBodyBones.RightLittleIntermediate, HumanBodyBones.RightLittleDistal,
        };

        static HumanBodyBones Fold(HumanBodyBones h) { return h == HumanBodyBones.UpperChest ? HumanBodyBones.Chest : h; }

        /// <summary>Geometric segment: spine joints sit at different heights on different rigs (MH spine_03 vs CARLA
        /// upper chest), so the whole torso maps as one pelvis-to-neck segment; skin weights keep the spine joints.</summary>
        static HumanBodyBones Geo(HumanBodyBones h) { return h == HumanBodyBones.Spine || h == HumanBodyBones.Chest || h == HumanBodyBones.UpperChest ? HumanBodyBones.Hips : h; }

        /// <summary>Per-rig segment frames at the current pose (world space).</summary>
        class Rig
        {
            public Animator an;
            public Dictionary<HumanBodyBones, Transform> bone = new Dictionary<HumanBodyBones, Transform>();
            public Dictionary<HumanBodyBones, Vector3> o = new Dictionary<HumanBodyBones, Vector3>(), a = new Dictionary<HumanBodyBones, Vector3>(),
                u = new Dictionary<HumanBodyBones, Vector3>(), w = new Dictionary<HumanBodyBones, Vector3>();
            public Dictionary<HumanBodyBones, float> len = new Dictionary<HumanBodyBones, float>();
            public Dictionary<Transform, HumanBodyBones> owner = new Dictionary<Transform, HumanBodyBones>();

            public Rig(GameObject go)
            {
                an = go.GetComponent<Animator>();
                foreach (var h in Segs) { var t = an.GetBoneTransform(h); if (t != null) { bone[h] = t; } }
                var fwd = go.transform.forward; var up = go.transform.up;
                foreach (var h in bone.Keys.ToList())
                {
                    var p = bone[h].position;
                    var tip = Tip(h);
                    var ax = tip - p;
                    float L = ax.magnitude;
                    if (L < 1e-4f) { L = 0.05f; ax = up * L; }
                    ax /= L;
                    var refv = Mathf.Abs(Vector3.Dot(fwd, ax)) > 0.7f ? up : fwd;
                    var uu = (refv - Vector3.Dot(refv, ax) * ax).normalized;
                    o[h] = p; a[h] = ax; u[h] = uu; w[h] = Vector3.Cross(ax, uu); len[h] = L;
                }
                // every transform belongs to its nearest humanoid segment ancestor
                foreach (var t in go.GetComponentsInChildren<Transform>(true))
                {
                    for (var c = t; c != null; c = c.parent)
                    {
                        var hit = bone.FirstOrDefault(kv => kv.Value == c);
                        if (hit.Value != null) { owner[t] = hit.Key; break; }
                        var hb = HumanFor(c);
                        if (hb.HasValue && bone.ContainsKey(Fold(hb.Value))) { owner[t] = Fold(hb.Value); break; }
                    }
                    if (!owner.ContainsKey(t)) { owner[t] = HumanBodyBones.Hips; }
                }
            }

            HumanBodyBones? HumanFor(Transform t)
            {
                for (int i = 0; i < (int)HumanBodyBones.LastBone; i++) { if (an.GetBoneTransform((HumanBodyBones)i) == t) { return (HumanBodyBones)i; } }
                return null;
            }

            Vector3 P(HumanBodyBones h) { return bone.TryGetValue(h, out var t) ? t.position : Vector3.zero; }
            bool Has(HumanBodyBones h) { return bone.ContainsKey(h); }

            Vector3 Tip(HumanBodyBones h)
            {
                var p = P(h);
                switch (h)
                {
                    case HumanBodyBones.Hips: return P(HumanBodyBones.Neck);
                    case HumanBodyBones.Spine: return P(HumanBodyBones.Chest);
                    case HumanBodyBones.Chest: return P(HumanBodyBones.Neck);
                    case HumanBodyBones.Neck: return P(HumanBodyBones.Head);
                    case HumanBodyBones.Head: return p + (p - P(HumanBodyBones.Neck)).normalized * 0.2f;
                    case HumanBodyBones.LeftShoulder: return P(HumanBodyBones.LeftUpperArm);
                    case HumanBodyBones.LeftUpperArm: return P(HumanBodyBones.LeftLowerArm);
                    case HumanBodyBones.LeftLowerArm: return P(HumanBodyBones.LeftHand);
                    case HumanBodyBones.LeftHand: return Has(HumanBodyBones.LeftMiddleProximal) ? P(HumanBodyBones.LeftMiddleProximal) : p + (p - P(HumanBodyBones.LeftLowerArm)).normalized * 0.09f;
                    case HumanBodyBones.RightShoulder: return P(HumanBodyBones.RightUpperArm);
                    case HumanBodyBones.RightUpperArm: return P(HumanBodyBones.RightLowerArm);
                    case HumanBodyBones.RightLowerArm: return P(HumanBodyBones.RightHand);
                    case HumanBodyBones.RightHand: return Has(HumanBodyBones.RightMiddleProximal) ? P(HumanBodyBones.RightMiddleProximal) : p + (p - P(HumanBodyBones.RightLowerArm)).normalized * 0.09f;
                    case HumanBodyBones.LeftUpperLeg: return P(HumanBodyBones.LeftLowerLeg);
                    case HumanBodyBones.LeftLowerLeg: return P(HumanBodyBones.LeftFoot);
                    case HumanBodyBones.LeftFoot: return Has(HumanBodyBones.LeftToes) ? P(HumanBodyBones.LeftToes) : p + an.transform.forward * 0.12f;
                    case HumanBodyBones.LeftToes: return p + (p - P(HumanBodyBones.LeftFoot)).normalized * 0.06f;
                    case HumanBodyBones.RightUpperLeg: return P(HumanBodyBones.RightLowerLeg);
                    case HumanBodyBones.RightLowerLeg: return P(HumanBodyBones.RightFoot);
                    case HumanBodyBones.RightFoot: return Has(HumanBodyBones.RightToes) ? P(HumanBodyBones.RightToes) : p + an.transform.forward * 0.12f;
                    case HumanBodyBones.RightToes: return p + (p - P(HumanBodyBones.RightFoot)).normalized * 0.06f;
                }
                // fingers: next phalanx, distal extends its parent direction
                int i = (int)h;
                bool isDistal = h.ToString().EndsWith("Distal");
                if (!isDistal && Has((HumanBodyBones)(i + 1))) { return P((HumanBodyBones)(i + 1)); }
                var par = (HumanBodyBones)(i - 1);
                return Has(par) && !h.ToString().EndsWith("Proximal") ? p + (p - P(par)).normalized * 0.02f : p + an.transform.right * 0.03f;
            }

            public void Local(HumanBodyBones h, Vector3 v, out float t, out float r, out float ang, out Vector3 radial)
            {
                var d = v - o[h];
                float along = Vector3.Dot(d, a[h]);
                t = along / len[h];
                radial = d - along * a[h];
                r = radial.magnitude;
                ang = Mathf.Atan2(Vector3.Dot(radial, w[h]), Vector3.Dot(radial, u[h]));
            }

            /// <summary>Inside the segment the along-axis position scales with bone length; beyond either end it
            /// continues in absolute source units (no stretching of collars, shoe tips, cuffs).</summary>
            public Vector3 World(HumanBodyBones h, float t, float srcLen, float r, float ang)
            {
                float al = t < 0 ? t * srcLen : t > 1 ? len[h] + (t - 1) * srcLen : t * len[h];
                return o[h] + a[h] * al + (u[h] * Mathf.Cos(ang) + w[h] * Mathf.Sin(ang)) * r;
            }

            public Quaternion Frame(HumanBodyBones h) { return Quaternion.LookRotation(w[h], a[h]); }
        }

        /// <summary>Body surface radius per segment on a (t, angle) grid, measured from the segment axis outward
        /// against only that segment's (and its neighbours') triangles.</summary>
        static float[,] RadiusGrid(Rig rig, HumanBodyBones h, Vector3[] wv, int[] tris, HumanBodyBones[] vOwner)
        {
            var g = new float[TB, AB];
            var region = new HashSet<HumanBodyBones> { h };
            if (h == HumanBodyBones.Hips) { region.Add(HumanBodyBones.Spine); region.Add(HumanBodyBones.Chest); }
            else
            {
                var par = HumanTrait.GetParentBone((int)h);
                if (par >= 0) { region.Add(Geo(Fold((HumanBodyBones)par))); }
                foreach (var c in Segs) { int pp = HumanTrait.GetParentBone((int)c); if (pp >= 0 && Fold((HumanBodyBones)pp) == h) { region.Add(c); } }
            }
            var sel = new List<int>();
            for (int i = 0; i < tris.Length; i += 3)
            {
                if (region.Contains(vOwner[tris[i]]) || region.Contains(vOwner[tris[i + 1]]) || region.Contains(vOwner[tris[i + 2]])) { sel.Add(i); }
            }
            for (int ti = 0; ti < TB; ti++)
            {
                float t = (ti + 0.5f) / TB;
                var origin = rig.o[h] + rig.a[h] * (t * rig.len[h]);
                for (int ai = 0; ai < AB; ai++)
                {
                    float ang = (ai + 0.5f) / AB * Mathf.PI * 2f - Mathf.PI;
                    var dir = rig.u[h] * Mathf.Cos(ang) + rig.w[h] * Mathf.Sin(ang);
                    float best = float.NaN;
                    foreach (int i in sel)
                    {
                        if (Ray(origin, dir, wv[tris[i]], wv[tris[i + 1]], wv[tris[i + 2]], out float d) && d < 0.6f && (float.IsNaN(best) || d < best)) { best = d; }
                    }
                    g[ti, ai] = best;
                }
            }
            return g;
        }

        static bool Ray(Vector3 o, Vector3 d, Vector3 v0, Vector3 v1, Vector3 v2, out float t)
        {
            t = 0;
            var e1 = v1 - v0; var e2 = v2 - v0;
            var p = Vector3.Cross(d, e2);
            float det = Vector3.Dot(e1, p);
            if (Mathf.Abs(det) < 1e-9f) { return false; }
            float inv = 1f / det;
            var s = o - v0;
            float uu = Vector3.Dot(s, p) * inv;
            if (uu < 0 || uu > 1) { return false; }
            var q = Vector3.Cross(s, e1);
            float vv = Vector3.Dot(d, q) * inv;
            if (vv < 0 || uu + vv > 1) { return false; }
            t = Vector3.Dot(e2, q) * inv;
            return t > 1e-4f;
        }

        static float Sample(float[,] g, float t, float ang)
        {
            float ft = Mathf.Clamp(t * TB - 0.5f, 0, TB - 1);
            float fa = (ang + Mathf.PI) / (Mathf.PI * 2f) * AB - 0.5f;
            int t0 = Mathf.FloorToInt(ft), t1 = Mathf.Min(TB - 1, t0 + 1);
            int a0 = Mathf.FloorToInt(fa); float wa = fa - a0; float wt = ft - t0;
            a0 = ((a0 % AB) + AB) % AB; int a1 = (a0 + 1) % AB;
            float S(int ti, int ai) { float v = g[ti, ai]; return float.IsNaN(v) ? 0f : v; }
            return Mathf.Lerp(Mathf.Lerp(S(t0, a0), S(t0, a1), wa), Mathf.Lerp(S(t1, a0), S(t1, a1), wa), wt);
        }

        class Shape { public Dictionary<HumanBodyBones, float[,]> r = new Dictionary<HumanBodyBones, float[,]>(); }

        static void Idle(GameObject go)
        {
            var an = go.GetComponent<Animator>();
            if (an == null) { return; }
            var p = go.transform.position; var q = go.transform.rotation;
            an.applyRootMotion = false;
            an.Rebind();
            an.SetFloat("Forward", 0f);
            an.SetBool("OnGround", true);
            for (int k = 0; k < 15; k++) { an.Update(1f / 30f); }
            go.transform.SetPositionAndRotation(p, q);
        }

        static GameObject Spawn(string prefab)
        {
            var go = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>($"{Prefabs}/{prefab}.prefab"));
            PrefabUtility.UnpackPrefabInstance(go, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            go.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            // Rocketbox prefabs imported with "Optimize Game Objects" hide their skeleton: expose it
            foreach (var a in go.GetComponentsInChildren<Animator>(true)) { if (a.avatar != null && a.isHuman && a.GetBoneTransform(HumanBodyBones.Head) == null) { AnimatorUtility.DeoptimizeTransformHierarchy(a.gameObject); } }
            Idle(go);
            return go;
        }

        static Vector3[] BakeWorld(SkinnedMeshRenderer smr, out Mesh baked)
        {
            baked = new Mesh();
            smr.BakeMesh(baked, true);
            var m = Matrix4x4.TRS(smr.transform.position, smr.transform.rotation, Vector3.one);
            return baked.vertices.Select(v => m.MultiplyPoint3x4(v)).ToArray();
        }

        static HumanBodyBones[] Owners(SkinnedMeshRenderer smr, Rig rig)
        {
            var bw = smr.sharedMesh.boneWeights;
            var bo = smr.bones.Select(b => b != null && rig.owner.TryGetValue(b, out var h) ? h : HumanBodyBones.Hips).ToArray();
            return bw.Select(w => bo[w.boneIndex0]).ToArray();
        }

        static Shape Measure(string mh)
        {
            var go = Spawn("Mh_" + mh);
            var rig = new Rig(go);
            var body = go.GetComponentsInChildren<SkinnedMeshRenderer>(true).First(s => s.name.EndsWith("_BodyMesh"));
            var wv = BakeWorld(body, out var baked);
            var tris = body.sharedMesh.triangles;
            var own = Owners(body, rig);
            var sh = new Shape();
            foreach (var h in rig.bone.Keys) { if (h != HumanBodyBones.Spine && h != HumanBodyBones.Chest && h != HumanBodyBones.Neck && h != HumanBodyBones.Head && !h.ToString().Contains("Proximal") && !h.ToString().Contains("Intermediate") && !h.ToString().Contains("Distal")) { sh.r[h] = RadiusGrid(rig, h, wv, tris, own); } }
            Object.DestroyImmediate(baked);
            Object.DestroyImmediate(go);
            return sh;
        }

        static readonly Dictionary<string, Shape> shapes = new Dictionary<string, Shape>();

        public static void Run()
        {
            Directory.CreateDirectory(OutDir);
            string spec = Env("MHB_JOBS") ?? "Jorge:Peds24_Male_Afro_V1,Jorge:Medical_Male_02,Omari:Peds24_Male_Euro_W_Owv_V2_O1,Sunita:Medical_Female_01,Sunita:Peds24_Female_Euro,Walter:Business_Male_01,Aoi:Peds24_Male_Asia_V1";
            var jobs = spec.Split(',').Select(s => s.Split(':')).Select(kv => (mh: kv[0], src: kv[1])).ToList();
            var mhs = Directory.GetFiles(Prefabs, "Mh_*.prefab").Select(p => Path.GetFileNameWithoutExtension(p).Substring(3)).ToList();
            foreach (var mh in mhs) { shapes[mh] = Measure(mh); }
            int ok = 0;
            foreach (var (mh, src) in jobs)
            {
                try { Build(mh, src, mhs); ok++; }
                catch (System.Exception e) { Debug.LogError($"[MHB] {mh} on {src} failed: {e}"); }
            }
            AssetDatabase.SaveAssets();
            Debug.Log($"[MHB] built {ok}/{jobs.Count}");
        }

        static float[,] Mean(IEnumerable<Shape> set, HumanBodyBones h)
        {
            var g = new float[TB, AB];
            for (int i = 0; i < TB; i++)
            {
                for (int j = 0; j < AB; j++)
                {
                    var vals = set.Where(s => s.r.ContainsKey(h)).Select(s => s.r[h][i, j]).Where(v => !float.IsNaN(v)).ToList();
                    g[i, j] = vals.Count > 0 ? vals.Average() : float.NaN;
                }
            }
            return g;
        }

        static void Build(string mh, string src, List<string> mhs)
        {
            string name = $"Mhb_{mh}_{src.Replace("Peds24_", "")}";
            var tgt = Spawn("Mh_" + mh);
            tgt.name = name;
            var srcGo = Spawn(src);
            var rt = new Rig(tgt);
            var rs = new Rig(srcGo);

            // shape delta: this MetaHuman vs the mean MetaHuman of the same gender
            bool fem = Female.Contains(mh);
            var peers = mhs.Where(m => Female.Contains(m) == fem).Select(m => shapes[m]).ToList();
            var delta = new Dictionary<HumanBodyBones, float[,]>();
            foreach (var kv in shapes[mh].r)
            {
                var mean = Mean(peers, kv.Key);
                var d = new float[TB, AB];
                for (int i = 0; i < TB; i++) { for (int j = 0; j < AB; j++) { float a = kv.Value[i, j], b = mean[i, j]; d[i, j] = float.IsNaN(a) || float.IsNaN(b) ? 0f : a - b; } }
                delta[kv.Key] = d;
            }
            float dScale = float.TryParse(Env("MHB_DELTA"), out float ds) ? ds : 1f;

            // source skinned parts (no props / inactive LODs)
            var parts = srcGo.GetComponentsInChildren<SkinnedMeshRenderer>(false).Where(s => s.sharedMesh != null && !s.name.StartsWith("prop_")).ToList();
            var headT = rs.bone[HumanBodyBones.Head];
            // target humanoid joints used for skinning
            var tBones = rt.bone.Keys.ToList();
            var tIndex = tBones.Select((h, i) => (h, i)).ToDictionary(x => x.h, x => x.i);
            var container = new GameObject("fit_body");
            container.transform.SetParent(tgt.transform, false);
            var tone = MhSkinTone(mh);
            int pi = 0;
            foreach (var smr in parts)
            {
                var wv = BakeWorld(smr, out var baked);
                var nrot = Matrix4x4.TRS(Vector3.zero, smr.transform.rotation, Vector3.one);
                var bn = baked.normals.Select(q => nrot.MultiplyVector(q).normalized).ToArray();
                bool mirrored = smr.transform.localToWorldMatrix.determinant < 0;
                var src_m = smr.sharedMesh;
                var bw = src_m.boneWeights;
                var bOwner = smr.bones.Select(b => b != null && rs.owner.TryGetValue(b, out var h) ? h : HumanBodyBones.Hips).ToArray();
                bool[] isHead = smr.bones.Select(b => b != null && (b == headT || b.IsChildOf(headT))).ToArray();
                int n = wv.Length;
                var nv = new Vector3[n]; var nn = new Vector3[n]; var nbw = new BoneWeight[n];
                var headW = new float[n];
                for (int v = 0; v < n; v++)
                {
                    var w = bw[v];
                    var infl = new (int bi, float wt)[] { (w.boneIndex0, w.weight0), (w.boneIndex1, w.weight1), (w.boneIndex2, w.weight2), (w.boneIndex3, w.weight3) };
                    var acc = Vector3.zero; var accN = Vector3.zero; float tw = 0;
                    var tw4 = new Dictionary<HumanBodyBones, float>();
                    foreach (var (bi, wt) in infl)
                    {
                        if (wt <= 0) { continue; }
                        if (isHead[bi]) { headW[v] += wt; }
                        var h = bOwner[bi];
                        if (!rt.bone.ContainsKey(h) || !rs.bone.ContainsKey(h))
                        {
                            // finger/toe missing on one rig: fall back to the hand / foot segment
                            var ph = h;
                            while ((!rt.bone.ContainsKey(ph) || !rs.bone.ContainsKey(ph)) && HumanTrait.GetParentBone((int)ph) >= 0) { ph = Fold((HumanBodyBones)HumanTrait.GetParentBone((int)ph)); }
                            h = ph;
                        }
                        var g = Geo(h);
                        rs.Local(g, wv[v], out float t, out float r, out float ang, out _);
                        float dr = delta.TryGetValue(g, out var dg) ? Mathf.Clamp(Sample(dg, t, ang) * dScale, -0.06f, 0.1f) : 0f;
                        acc += rt.World(g, t, rs.len[g], Mathf.Max(0.001f, r + dr), ang) * wt;
                        accN += (rt.Frame(g) * (Quaternion.Inverse(rs.Frame(g)) * bn[v])) * wt;
                        tw += wt;
                        tw4[h] = (tw4.TryGetValue(h, out var e) ? e : 0) + wt;
                    }
                    nv[v] = tw > 0 ? acc / tw : wv[v];
                    nn[v] = accN.sqrMagnitude > 0 ? accN.normalized : bn[v];
                    var top = tw4.OrderByDescending(kv => kv.Value).Take(4).ToList();
                    float s = top.Sum(kv => kv.Value);
                    var o = new BoneWeight();
                    if (top.Count > 0) { o.boneIndex0 = tIndex[top[0].Key]; o.weight0 = top[0].Value / s; }
                    if (top.Count > 1) { o.boneIndex1 = tIndex[top[1].Key]; o.weight1 = top[1].Value / s; }
                    if (top.Count > 2) { o.boneIndex2 = tIndex[top[2].Key]; o.weight2 = top[2].Value / s; }
                    if (top.Count > 3) { o.boneIndex3 = tIndex[top[3].Key]; o.weight3 = top[3].Value / s; }
                    nbw[v] = o;
                }
                Object.DestroyImmediate(baked);
                if (Env("MHB_DEBUG") == "1")
                {
                    var hy = rt.bone[HumanBodyBones.Head].position;
                    var cutv = Enumerable.Range(0, n).Where(v => headW[v] < 0.5f).OrderByDescending(v => nv[v].y).Take(8);
                    foreach (int v in cutv)
                    {
                        var w = bw[v];
                        string inf = string.Join(" ", new[] { (w.boneIndex0, w.weight0), (w.boneIndex1, w.weight1), (w.boneIndex2, w.weight2), (w.boneIndex3, w.weight3) }
                            .Where(x => x.Item2 > 0).Select(x => { var h = bOwner[x.Item1]; rs.Local(h, wv[v], out float t, out float r, out float ang, out _); return $"{smr.bones[x.Item1].name}->{h}:{x.Item2:F2}(t={t:F2},r={r:F3},a={ang:F1})"; }));
                        Debug.Log($"[MHB] dbg {name} v{v} src={wv[v]:F3} new={nv[v]:F3} tgtHead={hy:F3} srcHead={headT.position:F3} headW={headW[v]:F2} {inf}");
                    }
                    foreach (var h in new[] { HumanBodyBones.Chest, HumanBodyBones.Neck, HumanBodyBones.Head })
                    {
                        Debug.Log($"[MHB] dbg frame {h} src o={rs.o[h]:F3} a={rs.a[h]:F2} L={rs.len[h]:F3} bone={rs.bone[h].name} | tgt o={rt.o[h]:F3} a={rt.a[h]:F2} L={rt.len[h]:F3} bone={rt.bone[h].name}");
                    }
                }

                // new mesh in the container's space, bound at the current (idle) pose
                var go = new GameObject("fit_" + smr.name);
                go.transform.SetParent(container.transform, false);
                var toLocal = go.transform.worldToLocalMatrix;
                var mesh = new Mesh { name = $"{name}_{pi}", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
                mesh.vertices = nv.Select(p => toLocal.MultiplyPoint3x4(p)).ToArray();
                mesh.normals = nn.Select(q => toLocal.MultiplyVector(q).normalized).ToArray();
                mesh.uv = src_m.uv;
                if (src_m.uv2 != null && src_m.uv2.Length == n) { mesh.uv2 = src_m.uv2; }
                mesh.boneWeights = nbw;
                mesh.subMeshCount = src_m.subMeshCount;
                // masked uniforms (surgeon / radiographer): mask straps and cap are only partly head-weighted
                bool masked = src == "Medical_Male_04" || src == "Medical_Male_05";
                float cut = float.TryParse(Env("MHB_CUT"), out float ct) ? ct : (masked ? 0.12f : 0.5f);
                var mats = smr.sharedMaterials.ToArray();
                for (int sidx = 0; sidx < src_m.subMeshCount; sidx++)
                {
                    var tri = src_m.GetTriangles(sidx);
                    if (mirrored) { for (int i = 0; i < tri.Length; i += 3) { int x = tri[i + 1]; tri[i + 1] = tri[i + 2]; tri[i + 2] = x; } }
                    var keep = new List<int>(tri.Length);
                    string mn = sidx < mats.Length && mats[sidx] ? mats[sidx].name : "";
                    bool drop = mn.Contains("_eye") || mn.Contains("hair");
                    if (!drop)
                    {
                        for (int i = 0; i < tri.Length; i += 3)
                        {
                            if (headW[tri[i]] >= cut || headW[tri[i + 1]] >= cut || headW[tri[i + 2]] >= cut) { continue; }
                            keep.Add(tri[i]); keep.Add(tri[i + 1]); keep.Add(tri[i + 2]);
                        }
                    }
                    mesh.SetTriangles(keep, sidx);
                }
                mesh.bindposes = tBones.Select(h => rt.bone[h].worldToLocalMatrix * go.transform.localToWorldMatrix).ToArray();
                mesh.RecalculateTangents();
                mesh.RecalculateBounds();
                string mp = $"{OutDir}/{name}_{pi}.asset";
                AssetDatabase.DeleteAsset(mp);
                AssetDatabase.CreateAsset(mesh, mp);
                var nsmr = go.AddComponent<SkinnedMeshRenderer>();
                nsmr.sharedMesh = mesh;
                nsmr.bones = tBones.Select(h => rt.bone[h]).ToArray();
                nsmr.rootBone = rt.bone[HumanBodyBones.Hips];
                nsmr.localBounds = new Bounds(Vector3.zero, Vector3.one * 2.4f);
                // Peds24 skin tinted to the MetaHuman face tone
                for (int s = 0; s < mats.Length; s++)
                {
                    if (mats[s] == null || !mats[s].name.EndsWith("_skin")) { continue; }
                    var tex = mats[s].mainTexture;
                    var st = tex ? SkinTone(tex) : tone;
                    var m = new Material(mats[s]) { name = $"{name}_{mats[s].name}" };
                    m.color = new Color(Mathf.Clamp(tone.r / Mathf.Max(0.05f, st.r), 0.5f, 1.6f), Mathf.Clamp(tone.g / Mathf.Max(0.05f, st.g), 0.5f, 1.6f), Mathf.Clamp(tone.b / Mathf.Max(0.05f, st.b), 0.5f, 1.6f), 1f);
                    string matp = $"{OutDir}/{m.name}.mat";
                    AssetDatabase.DeleteAsset(matp);
                    AssetDatabase.CreateAsset(m, matp);
                    mats[s] = m;
                }
                nsmr.sharedMaterials = mats;
                pi++;
            }

            // drop the MetaHuman body + default outfit; trim the face neck skirt that would poke through collars
            foreach (var s in tgt.GetComponentsInChildren<SkinnedMeshRenderer>(true).ToList())
            {
                if (s.name.EndsWith("_BodyMesh") || s.name.EndsWith("_Outfits")) { Object.DestroyImmediate(s.gameObject); }
            }
            var face = tgt.GetComponentsInChildren<SkinnedMeshRenderer>(true).FirstOrDefault(s => s.name.EndsWith("_FaceMesh"));
            if (face != null) { TrimNeck(face, name); }

            Object.DestroyImmediate(srcGo);
            PrefabUtility.SaveAsPrefabAsset(tgt, $"{Prefabs}/{name}.prefab");
            Object.DestroyImmediate(tgt);
            Debug.Log($"[MHB] built {name} ({parts.Count} parts)");
        }

        static void TrimNeck(SkinnedMeshRenderer face, string name)
        {
            var headT = face.bones.FirstOrDefault(b => b != null && b.name == "head");
            var fm = Object.Instantiate(face.sharedMesh);
            fm.name = name + "_face";
            var fbw = fm.boneWeights;
            var torso = face.bones.Select(b => b != null && (headT == null || !b.IsChildOf(headT)) && !b.name.StartsWith("neck")).ToArray();
            float tc = float.TryParse(Env("MHB_TRIM"), out float tt) ? tt : 0.3f;
            float trunk(int v) { var w = fbw[v]; return (torso[w.boneIndex0] ? w.weight0 : 0) + (torso[w.boneIndex1] ? w.weight1 : 0) + (torso[w.boneIndex2] ? w.weight2 : 0) + (torso[w.boneIndex3] ? w.weight3 : 0); }
            var tri = fm.GetTriangles(0);
            var keep = new List<int>();
            for (int i = 0; i < tri.Length; i += 3)
            {
                if (trunk(tri[i]) > tc && trunk(tri[i + 1]) > tc && trunk(tri[i + 2]) > tc) { continue; }
                keep.Add(tri[i]); keep.Add(tri[i + 1]); keep.Add(tri[i + 2]);
            }
            fm.SetTriangles(keep, 0);
            string fp = $"{OutDir}/{name}_face.asset";
            AssetDatabase.DeleteAsset(fp);
            AssetDatabase.CreateAsset(fm, fp);
            face.sharedMesh = fm;
        }

        static Color SkinTone(Texture tex)
        {
            var rt = RenderTexture.GetTemporary(128, 128, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            Graphics.Blit(tex, rt);
            var prev = RenderTexture.active; RenderTexture.active = rt;
            var t2 = new Texture2D(128, 128, TextureFormat.RGBA32, false, false);
            t2.ReadPixels(new Rect(0, 0, 128, 128), 0, 0); t2.Apply();
            RenderTexture.active = prev; RenderTexture.ReleaseTemporary(rt);
            var px = t2.GetPixels().Where(c => c.r + c.g + c.b > 0.12f).OrderBy(c => c.r + c.g + c.b).ToList();
            Object.DestroyImmediate(t2);
            if (px.Count == 0) { return Color.gray; }
            px = px.Skip(px.Count / 4).Take(px.Count / 2).ToList();
            return new Color(px.Average(c => c.r), px.Average(c => c.g), px.Average(c => c.b));
        }

        static Color MhSkinTone(string mh)
        {
            var t = AssetDatabase.LoadAssetAtPath<Texture2D>($"Assets/PedestrianAssets/MetaHumans/{mh}/tex/body_bc.png");
            return t ? SkinTone(t) : Color.gray;
        }
    }
}
