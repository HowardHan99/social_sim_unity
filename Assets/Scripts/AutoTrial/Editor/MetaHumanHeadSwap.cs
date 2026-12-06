using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace SEAN.AutoTrial
{
    /// <summary>
    /// MetaHuman head on a clothed Peds24 body: the Peds24 head skin (head-weighted triangles), eyes and hair are cut
    /// from its body mesh, the MetaHuman face mesh + grooms are re-bound to proxy joints under the crl_* neck/head so
    /// the existing Peds24 avatar drives them, the MH eyes land on the Peds24 eye line, and the Peds24 body skin is
    /// tinted to the MH face tone. Output: Resources/Prefabs/Rocketbox/Mhx_&lt;Mh&gt;_&lt;Peds24 suffix&gt;.prefab.
    ///   env MH_SWAP = "Omari:Peds24_Male_Afro_V1,Omari:auto" (auto = closest skin tone of the given gender);
    ///   default: every Mh_* prefab x MH_SWAP_N (2) auto bodies.
    /// </summary>
    public static class MetaHumanHeadSwap
    {
        const string Prefabs = "Assets/Resources/Prefabs/Rocketbox";
        const string OutDir = "Assets/PedestrianAssets/MetaHumans/_Swap";
        static readonly HashSet<string> Female = new HashSet<string> { "Sunita", "Ada", "Aera", "Asha", "Celeste", "Etta", "Grace", "Jelena", "Lani", "Sook-ja", "Tuya", "Vivian", "Zuri" };

        static bool Under(Transform t, string name)
        {
            for (; t != null; t = t.parent) { if (t.name == name) { return true; } }
            return false;
        }

        static Transform Find(Transform root, string name) { return root.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == name); }

        static string Env(string k) { return System.Environment.GetEnvironmentVariable(k); }

        /// <summary>Mean sRGB colour of a texture region, skipping near-black atlas padding and the extremes.</summary>
        static Color Avg(Texture tex, Rect uv)
        {
            if (tex == null) { return Color.gray; }
            var rt = RenderTexture.GetTemporary(256, 256, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            Graphics.Blit(tex, rt, new Vector2(uv.width, uv.height), new Vector2(uv.x, uv.y));
            var prev = RenderTexture.active; RenderTexture.active = rt;
            var t2 = new Texture2D(256, 256, TextureFormat.RGBA32, false, false);
            t2.ReadPixels(new Rect(0, 0, 256, 256), 0, 0); t2.Apply();
            RenderTexture.active = prev; RenderTexture.ReleaseTemporary(rt);
            var px = t2.GetPixels();
            Object.DestroyImmediate(t2);
            var keep = px.Where(c => c.r + c.g + c.b > 0.12f).ToList();
            if (keep.Count == 0) { return Color.gray; }
            keep = keep.OrderBy(c => c.r + c.g + c.b).Skip(keep.Count / 4).Take(keep.Count / 2).ToList();
            return new Color(keep.Average(c => c.r), keep.Average(c => c.g), keep.Average(c => c.b));
        }

        static SkinnedMeshRenderer PedBody(GameObject go) { return go.GetComponentsInChildren<SkinnedMeshRenderer>(true).FirstOrDefault(s => s.name == "body"); }

        static Color PedSkin(GameObject pedPrefab)
        {
            var smr = PedBody(pedPrefab);
            if (smr == null) { return Color.gray; }
            var m = smr.sharedMesh; var bw = m.boneWeights;
            float best = 1f; Material bodySkin = null;
            for (int s = 0; s < m.subMeshCount && s < smr.sharedMaterials.Length; s++)
            {
                var mat = smr.sharedMaterials[s];
                if (mat == null || !mat.name.EndsWith("_skin")) { continue; }
                var vs = new HashSet<int>(m.GetTriangles(s));
                float hf = vs.Count(v => Under(smr.bones[bw[v].boneIndex0], "crl_Head__C")) / (float)Mathf.Max(1, vs.Count);
                if (hf < best) { best = hf; bodySkin = mat; }
            }
            return bodySkin ? Avg(bodySkin.mainTexture, new Rect(0, 0, 1, 1)) : Color.gray;
        }

        static Color MhSkin(string mh)
        {
            var t = AssetDatabase.LoadAssetAtPath<Texture2D>($"Assets/PedestrianAssets/MetaHumans/{mh}/tex/head_bc.png");
            return Avg(t, new Rect(0.35f, 0.35f, 0.3f, 0.3f));   // cheeks / nose / forehead block
        }

        static Transform MapBone(Transform mhBone, Transform ped)
        {
            string n = mhBone.name.ToLowerInvariant();
            if (Under(mhBone, "head")) { return Find(ped, "crl_Head__C"); }
            if (n.StartsWith("neck")) { return Find(ped, "crl_neck__C"); }
            if (n == "clavicle_l") { return Find(ped, "crl_shoulder__L"); }
            if (n == "clavicle_r") { return Find(ped, "crl_shoulder__R"); }
            if (n == "spine_01" || n == "spine_02" || n == "pelvis") { return Find(ped, "crl_spine__C"); }
            return Find(ped, "crl_spine01__C");
        }

        public static void Probe()
        {
            var rx = new System.Text.RegularExpressions.Regex(Env("MH_PROBE") ?? "^Medical_Female_01$");
            foreach (var p in Directory.GetFiles(Prefabs, "*.prefab").Where(f => rx.IsMatch(Path.GetFileNameWithoutExtension(f))))
            {
                var go = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(p.Replace('\\', '/')));
                Idle(go);
                var an = go.GetComponent<Animator>();
                var hd = an.GetBoneTransform(HumanBodyBones.Head);
                Debug.Log($"[HS] {go.name} head={hd.name}{hd.position:F3} lossy={hd.lossyScale:F3} neck={an.GetBoneTransform(HumanBodyBones.Neck)?.name} leye={an.GetBoneTransform(HumanBodyBones.LeftEye)?.name}");
                foreach (var t in hd.GetComponentsInChildren<Transform>(true)) { Debug.Log($"[HS]    under head: {t.name} {t.position:F3}"); }
                foreach (var smr in go.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    var m = smr.sharedMesh; var bw = m.boneWeights;
                    for (int s = 0; s < m.subMeshCount; s++)
                    {
                        var vs = new HashSet<int>(m.GetTriangles(s));
                        int head = vs.Count(v => Under(smr.bones[bw[v].boneIndex0], hd.name));
                        var mat = s < smr.sharedMaterials.Length ? smr.sharedMaterials[s] : null;
                        Debug.Log($"[HS]   {smr.name} active={smr.gameObject.activeInHierarchy} sub{s} mat={(mat ? mat.name + "/" + mat.shader.name : "-")} verts={vs.Count} headDominant={head}");
                    }
                }
                Object.DestroyImmediate(go);
            }
        }

        static float Dist(Color a, Color b) { return Mathf.Abs(a.r - b.r) + Mathf.Abs(a.g - b.g) + Mathf.Abs(a.b - b.b); }

        public static void Run()
        {
            Directory.CreateDirectory(OutDir);
            var mhs = Directory.GetFiles(Prefabs, "Mh_*.prefab").Select(p => Path.GetFileNameWithoutExtension(p).Substring(3)).ToList();
            var peds = Directory.GetFiles(Prefabs, "Peds24_*.prefab").Select(p => Path.GetFileNameWithoutExtension(p))
                .Where(p => (p.StartsWith("Peds24_Male_") || p.StartsWith("Peds24_Female_")) && !p.Contains("Cop")).ToList();
            var pedTone = new Dictionary<string, Color>();
            foreach (var p in peds) { pedTone[p] = PedSkin(AssetDatabase.LoadAssetAtPath<GameObject>($"{Prefabs}/{p}.prefab")); }

            int n = int.TryParse(Env("MH_SWAP_N"), out int nn) ? nn : 2;
            string spec = Env("MH_SWAP");
            var jobs = new List<(string mh, string ped)>();
            var usedBase = new HashSet<string>();
            string Base(string p) { return System.Text.RegularExpressions.Regex.Replace(p, "_O[12]$", ""); }
            List<string> Auto(string mh, int k)
            {
                var tone = MhSkin(mh);
                string g = Female.Contains(mh) ? "Peds24_Female_" : "Peds24_Male_";
                // closest tone, one recolour per base body, base bodies not reused across MetaHumans
                return peds.Where(p => p.StartsWith(g) && !usedBase.Contains(Base(p)))
                    .OrderBy(p => Dist(pedTone[p], tone))
                    .GroupBy(Base).Select(gr => gr.First()).Take(k).ToList();
            }
            if (!string.IsNullOrEmpty(spec))
            {
                foreach (var it in spec.Split(','))
                {
                    var kv = it.Split(':');
                    var p = kv[1] == "auto" ? Auto(kv[0], 1).First() : kv[1];
                    usedBase.Add(Base(p)); jobs.Add((kv[0], p));
                }
            }
            else
            {
                foreach (var mh in mhs) { foreach (var p in Auto(mh, n)) { usedBase.Add(Base(p)); jobs.Add((mh, p)); } }
            }

            foreach (var old in Directory.GetFiles(Prefabs, "Mhx_*.prefab")) { AssetDatabase.DeleteAsset(old.Replace('\\', '/')); }
            int ok = 0;
            foreach (var (mh, ped) in jobs)
            {
                try { Build(mh, ped, pedTone[ped]); ok++; }
                catch (System.Exception e) { Debug.LogError($"[HS] {mh} on {ped} failed: {e}"); }
            }
            AssetDatabase.SaveAssets();
            Debug.Log($"[HS] built {ok}/{jobs.Count} head swaps");
        }

        static void Idle(GameObject go)
        {
            var an = go.GetComponent<Animator>();
            if (an == null) { return; }
            var p = go.transform.position; var r = go.transform.rotation;
            bool rm = an.applyRootMotion;
            an.applyRootMotion = false;
            an.Rebind();
            an.SetFloat("Forward", 0f);
            an.SetBool("OnGround", true);
            for (int k = 0; k < 15; k++) { an.Update(1f / 30f); }
            an.applyRootMotion = rm;
            go.transform.SetPositionAndRotation(p, r);
        }

        static void Build(string mh, string ped, Color pedTone)
        {
            string name = $"Mhx_{mh}_{ped.Replace("Peds24_", "")}";
            var root = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>($"{Prefabs}/{ped}.prefab"));
            PrefabUtility.UnpackPrefabInstance(root, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            root.name = name;
            var mhGo = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>($"{Prefabs}/Mh_{mh}.prefab"));
            PrefabUtility.UnpackPrefabInstance(mhGo, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            mhGo.transform.SetPositionAndRotation(root.transform.position, root.transform.rotation);
            // align in the pose the animator actually produces (standing idle), not the saved prefab pose
            Idle(root); Idle(mhGo);

            var pedHead = Find(root.transform, "crl_Head__C");
            Debug.Log($"[HS] dbg {name} rootScale={root.transform.lossyScale:F3} headLossy={pedHead.lossyScale:F3} headRot={pedHead.rotation.eulerAngles:F1} neckLossy={Find(root.transform, "crl_neck__C").lossyScale:F3} bodyLossy={PedBody(root).transform.lossyScale:F3}");
            var pedEyes = (Find(root.transform, "crl_eye__L").position + Find(root.transform, "crl_eye__R").position) * 0.5f;
            var mhEyes = (Find(mhGo.transform, "FACIAL_L_Eye").position + Find(mhGo.transform, "FACIAL_R_Eye").position) * 0.5f;
            float back = float.TryParse(Env("MH_SWAP_BACK"), out float bk) ? bk : 0f;
            float up = float.TryParse(Env("MH_SWAP_UP"), out float uu) ? uu : 0f;
            mhGo.transform.position += pedEyes - mhEyes - root.transform.forward * back + Vector3.up * up;

            // 1) cut the Peds24 head skin, eyes and hair
            var body = PedBody(root);
            var src = body.sharedMesh;
            var bw = src.boneWeights;
            var headW = new float[bw.Length];
            for (int v = 0; v < bw.Length; v++)
            {
                var w = bw[v]; float h = 0;
                if (Under(body.bones[w.boneIndex0], "crl_Head__C")) { h += w.weight0; }
                if (Under(body.bones[w.boneIndex1], "crl_Head__C")) { h += w.weight1; }
                if (Under(body.bones[w.boneIndex2], "crl_Head__C")) { h += w.weight2; }
                if (Under(body.bones[w.boneIndex3], "crl_Head__C")) { h += w.weight3; }
                headW[v] = h;
            }
            float cut = float.TryParse(Env("MH_SWAP_CUT"), out float ct) ? ct : 0.6f;
            var mesh = Object.Instantiate(src);
            mesh.name = name + "_body";
            var mats = body.sharedMaterials.ToArray();
            for (int s = 0; s < mesh.subMeshCount; s++)
            {
                var mat = s < mats.Length ? mats[s] : null;
                string mn = mat ? mat.name : "";
                var tri = mesh.GetTriangles(s);
                if (mn.Contains("_eye") || mn.Contains("hair")) { tri = new int[0]; }
                else if (mn.EndsWith("_skin"))
                {
                    var keep = new List<int>();
                    for (int i = 0; i < tri.Length; i += 3)
                    {
                        if (headW[tri[i]] >= cut || headW[tri[i + 1]] >= cut || headW[tri[i + 2]] >= cut) { continue; }
                        keep.Add(tri[i]); keep.Add(tri[i + 1]); keep.Add(tri[i + 2]);
                    }
                    tri = keep.ToArray();
                }
                mesh.SetTriangles(tri, s);
            }
            // 2) tint the remaining Peds24 skin towards the MH face tone
            var tone = MhSkin(mh);
            var tint = new Color(Mathf.Clamp(tone.r / Mathf.Max(0.05f, pedTone.r), 0.5f, 1.6f),
                                 Mathf.Clamp(tone.g / Mathf.Max(0.05f, pedTone.g), 0.5f, 1.6f),
                                 Mathf.Clamp(tone.b / Mathf.Max(0.05f, pedTone.b), 0.5f, 1.6f), 1f);
            for (int s = 0; s < mats.Length; s++)
            {
                if (mats[s] == null || !mats[s].name.EndsWith("_skin")) { continue; }
                string mp = $"{OutDir}/{name}_{mats[s].name}.mat";
                AssetDatabase.DeleteAsset(mp);
                var m = new Material(mats[s]) { name = name + "_" + mats[s].name };
                m.color = tint;
                AssetDatabase.CreateAsset(m, mp);
                mats[s] = m;
            }
            string meshPath = $"{OutDir}/{name}_body.asset";
            AssetDatabase.DeleteAsset(meshPath);
            AssetDatabase.CreateAsset(mesh, meshPath);
            body.sharedMesh = mesh;
            body.sharedMaterials = mats;

            // 3) MH face: proxy joints under the crl neck/head carrying the (offset) MH rest transforms
            var face = mhGo.GetComponentsInChildren<SkinnedMeshRenderer>(true).First(r => r.name.EndsWith("_FaceMesh"));
            var proxies = new Dictionary<Transform, Transform>();
            Transform Proxy(Transform b)
            {
                if (proxies.TryGetValue(b, out var p)) { return p; }
                var go = new GameObject("mh_" + b.name);
                go.transform.SetParent(MapBone(b, root.transform), false);
                go.transform.SetPositionAndRotation(b.position, b.rotation);
                proxies[b] = go.transform;
                return go.transform;
            }
            // trim the MH neck skirt that reaches over the shoulders: triangles mostly driven by spine/clavicle joints
            // would poke through slimmer Peds24 clothing (the collar hides the seam)
            {
                var fm = Object.Instantiate(face.sharedMesh);
                fm.name = name + "_face";
                var fbw = fm.boneWeights;
                var torso = face.bones.Select(b => b != null && !Under(b, "head") && !b.name.StartsWith("neck")).ToArray();
                float trunk(int v)
                {
                    var w = fbw[v];
                    return (torso[w.boneIndex0] ? w.weight0 : 0) + (torso[w.boneIndex1] ? w.weight1 : 0) + (torso[w.boneIndex2] ? w.weight2 : 0) + (torso[w.boneIndex3] ? w.weight3 : 0);
                }
                float tc = float.TryParse(Env("MH_SWAP_TRIM"), out float tt) ? tt : 0.3f;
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
            var newBones = face.bones.Select(b => b == null ? null : Proxy(b)).ToArray();
            face.transform.SetParent(body.transform.parent, true);
            face.bones = newBones;
            face.rootBone = Proxy(Find(mhGo.transform, "head"));
            face.localBounds = new Bounds(Vector3.zero, Vector3.one * 0.8f);

            // 4) grooms ride the Peds24 head
            foreach (var mr in Find(mhGo.transform, "head").GetComponentsInChildren<MeshRenderer>(true).ToList())
            {
                mr.transform.SetParent(pedHead, true);
            }
            Object.DestroyImmediate(mhGo);

            PrefabUtility.SaveAsPrefabAsset(root, $"{Prefabs}/{name}.prefab");
            Object.DestroyImmediate(root);
            Debug.Log($"[HS] built {name} tone mh={tone} ped={pedTone} tint={tint}");
        }
    }
}
