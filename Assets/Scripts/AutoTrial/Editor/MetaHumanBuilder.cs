using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace SEAN.AutoTrial
{
    /// <summary>
    /// MetaHuman Creator characters (UE 5.8, Optimized pipeline, exported by C:/UE/Projects/MHExport/Scripts/mh_export.py
    /// and prepared by C:/valdrada_work/peds/mh_prep.mjs) -> Humanoid pedestrian prefabs
    /// Resources/Prefabs/Rocketbox/Mh_&lt;Name&gt;.prefab (appearance "mh_&lt;name&gt;").
    ///
    /// Body.fbx is the Humanoid root (importer avatar, auto-mapped UE skeleton). Face.fbx's facial joints are grafted
    /// onto the body skeleton and its skinned mesh rebound by bone name; Outfits.fbx is rebound the same way. Groom
    /// cards (static meshes in component space) hang off the head bone, duplicated back-to-front for Standard.
    ///   Unity -batchmode -projectPath ... -executeMethod SEAN.AutoTrial.MetaHumanBuilder.Run -quit
    /// </summary>
    public static class MetaHumanBuilder
    {
        public const string Src = "Assets/PedestrianAssets/MetaHumans";
        const string OutPrefabs = "Assets/Resources/Prefabs/Rocketbox";
        const string TemplatePrefab = "Assets/Resources/Prefabs/Rocketbox/Male_Adult_01.prefab";

        [System.Serializable] class G { public string groom, kind; public float[] colour; public bool atlas; }
        [System.Serializable] class O { public string slot, part, bc, n, msk; }
        [System.Serializable] class Meta { public string name; public G[] grooms; public O[] outfits; }
        static readonly Dictionary<string, Meta> metaCache = new Dictionary<string, Meta>();
        static Meta MetaOf(string dir)
        {
            if (!metaCache.TryGetValue(dir, out var m)) { m = File.Exists(dir + "/meta.json") ? JsonUtility.FromJson<Meta>(File.ReadAllText(dir + "/meta.json")) : null; metaCache[dir] = m; }
            return m;
        }

        static Texture2D Tex(string dir, string f) { return AssetDatabase.LoadAssetAtPath<Texture2D>($"{dir}/tex/{f}.png"); }

        static Material Mat(string dir, string key, System.Action<Material> setup, string shader = "Standard")
        {
            Directory.CreateDirectory(dir + "/Materials");
            string path = $"{dir}/Materials/{key}.mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            bool fresh = m == null;
            if (fresh) { m = new Material(Shader.Find(shader)); }
            m.shader = Shader.Find(shader);
            m.shaderKeywords = new string[0];
            m.color = Color.white;
            m.SetFloat("_Mode", 0f); m.SetOverrideTag("RenderType", ""); m.renderQueue = -1;
            m.SetInt("_SrcBlend", 1); m.SetInt("_DstBlend", 0); m.SetInt("_ZWrite", 1);
            setup(m);
            m.enableInstancing = true;
            if (fresh) { AssetDatabase.CreateAsset(m, path); } else { EditorUtility.SetDirty(m); }
            return m;
        }

        static void Lit(Material m, Texture2D bc, Texture2D n, Texture2D msk, float bump, float occl)
        {
            m.SetTexture("_MainTex", bc);
            if (n != null) { m.SetTexture("_BumpMap", n); m.SetFloat("_BumpScale", bump); m.EnableKeyword("_NORMALMAP"); }
            if (msk != null)
            {
                m.SetTexture("_MetallicGlossMap", msk); m.SetFloat("_GlossMapScale", 1f); m.SetFloat("_SmoothnessTextureChannel", 0f);
                m.EnableKeyword("_METALLICGLOSSMAP");
            }
            else { m.SetFloat("_Metallic", 0f); }
        }

        static void Skin(Material m, Texture2D bc, Texture2D n, Texture2D msk)
        {
            m.SetTexture("_MainTex", bc); m.SetTexture("_BumpMap", n); m.SetTexture("_MaskTex", msk);
        }

        static void Cutout(Material m, float cutoff)
        {
            m.SetFloat("_Mode", 1f); m.SetFloat("_Cutoff", cutoff);
            m.SetOverrideTag("RenderType", "TransparentCutout");
            m.EnableKeyword("_ALPHATEST_ON");
            m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.AlphaTest;
        }

        /// <summary>Material for an imported slot name; null = hide that submesh.</summary>
        static Material ForSlot(string dir, string slot)
        {
            string s = slot.ToLowerInvariant();
            if (s.StartsWith("m_hide") || s.Contains("eyeshell") || s.Contains("lacrimal")) { return null; }
            if (s.Contains("face_skin")) { return Mat(dir, "head", m => Skin(m, Tex(dir, "head_bc"), Tex(dir, "head_n"), Tex(dir, "head_msk")), "MH/Skin"); }
            if (s.Contains("body_baked")) { return Mat(dir, "body", m => Skin(m, Tex(dir, "body_bc"), Tex(dir, "body_n"), Tex(dir, "body_msk")), "MH/Skin"); }
            if (s.Contains("teeth")) { return Mat(dir, "teeth", m => { Lit(m, Tex(dir, "teeth_bc"), Tex(dir, "teeth_n"), null, 1f, 1f); m.SetFloat("_Glossiness", 0.55f); }); }
            if (s.Contains("eyel_baked") || s.Contains("eyer_baked")) { return Mat(dir, "eyes", m => { Lit(m, Tex(dir, "eyes_bc"), null, null, 1f, 1f); m.SetFloat("_Glossiness", 0.88f); }); }
            if (s.Contains("eyelashes"))
            {
                return Mat(dir, "lashes", m => { var t = Tex(dir, "lashes_bc"); m.SetTexture("_MainTex", t); m.color = new Color(0.05f, 0.04f, 0.035f); Cutout(m, 0.4f); m.SetFloat("_Glossiness", 0.2f); });
            }
            if (s.Contains("shirt") || s.Contains("short"))
            {
                bool top = s.Contains("shirt");
                return Mat(dir, top ? "garment_top" : "garment_bottom", m =>
                {
                    m.color = top ? new Color(0.62f, 0.63f, 0.66f) : new Color(0.16f, 0.18f, 0.22f);
                    m.SetFloat("_Glossiness", 0.12f); m.SetFloat("_Metallic", 0f);
                });
            }
            // Fab parametric outfits (meta.outfits): FBX slots repeat with _2, _3 ... suffixes
            var mo = MetaOf(dir);
            string bare = System.Text.RegularExpressions.Regex.Replace(slot, @"_\d+$", "");
            var o = mo?.outfits?.FirstOrDefault(x => bare.StartsWith(x.slot, System.StringComparison.OrdinalIgnoreCase) || slot.StartsWith(x.slot, System.StringComparison.OrdinalIgnoreCase));
            if (o != null)
            {
                return Mat(dir, "outfit_" + o.part, m => { Lit(m, Tex(dir, o.bc), Tex(dir, o.n), Tex(dir, o.msk), 1f, 1f); });
            }
            Debug.LogWarning("[MH] unmapped material slot " + slot);
            return Mat(dir, "fallback", m => { m.color = Color.magenta; });
        }

        static readonly string[] FaceSections =
        {
            "MI_Face_Skin_Baked_LOD1", "MI_Teeth_Baked", "M_Hide", "MI_EyeL_Baked", "MI_EyeR_Baked",
            "MI_Face_EyeShell", "MI_Face_Eyelashes", "MI_Face_LacrimalFluid", "M_Hide_7",
        };

        /// <summary>Copy of a skinned mesh with hidden submeshes emptied.</summary>
        static Mesh StripSubmeshes(Mesh src, bool[] keep)
        {
            var m = Object.Instantiate(src);
            m.name = src.name;
            for (int s = 0; s < m.subMeshCount; s++) { if (!keep[s]) { m.SetTriangles(new int[0], s, false); } }
            return m;
        }

        /// <summary>A static groom card mesh with every triangle duplicated back-to-front (flipped normals).</summary>
        static Mesh DoubleSided(Mesh src)
        {
            var v = new List<Vector3>(); src.GetVertices(v);
            var n = new List<Vector3>(); src.GetNormals(n);
            var uv = new List<Vector2>(); src.GetUVs(0, uv);
            int c = v.Count;
            var tri = new List<int>();
            for (int s = 0; s < src.subMeshCount; s++) { tri.AddRange(src.GetTriangles(s)); }
            var v2 = new List<Vector3>(v); v2.AddRange(v);
            var n2 = new List<Vector3>(n); n2.AddRange(n.Select(x => -x));
            var uv2 = new List<Vector2>(uv); uv2.AddRange(uv);
            var t2 = new List<int>(tri);
            for (int i = 0; i < tri.Count; i += 3) { t2.Add(tri[i] + c); t2.Add(tri[i + 2] + c); t2.Add(tri[i + 1] + c); }
            var m = new Mesh { name = src.name, indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            m.SetVertices(v2); m.SetNormals(n2); m.SetUVs(0, uv2); m.SetTriangles(t2, 0);
            m.RecalculateBounds();
            return m;
        }

        /// <summary>Moves a skinned model (Face.fbx / Outfits.fbx instance) onto the body skeleton: joints the body lacks
        /// are re-parented (with their local rest pose) under the matching body joint, renderers rebound by name.</summary>
        static void Graft(GameObject part, Transform bodyRoot, Dictionary<string, Transform> body, string dir, Object container, List<Mesh> meshes)
        {
            var map = new Dictionary<Transform, Transform>();
            foreach (var t in part.GetComponentsInChildren<Transform>(true))
            {
                if (t == part.transform) { continue; }
                if (body.TryGetValue(t.name, out var b) && t.GetComponent<Renderer>() == null) { map[t] = b; }
            }
            // re-home joints whose parent is a shared joint (their subtree comes along)
            foreach (var t in part.GetComponentsInChildren<Transform>(true).ToList())
            {
                if (map.ContainsKey(t) || t == part.transform || t.GetComponent<Renderer>() != null) { continue; }
                if (t.parent != null && map.TryGetValue(t.parent, out var bp))
                {
                    t.SetParent(bp, false);
                    foreach (var d in t.GetComponentsInChildren<Transform>(true)) { if (!body.ContainsKey(d.name)) { body[d.name] = d; } }
                }
            }
            foreach (var smr in part.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                smr.bones = smr.bones.Select(b => b != null && map.TryGetValue(b, out var r) ? r : b).ToArray();
                if (smr.rootBone != null && map.TryGetValue(smr.rootBone, out var rb)) { smr.rootBone = rb; }
                var slots = smr.sharedMaterials;
                var slotNames = slots.Select(x => x != null ? x.name : "").ToArray();
                // Unity names the face sections off by one (the FBX also lists the unused LOD3/LOD5-7/HiLOD materials);
                // MetaHuman heads share one topology with a fixed section order, so assign by order instead
                if (smr.name.EndsWith("_FaceMesh") && slots.Length == FaceSections.Length)
                {
                    slotNames = FaceSections;
                }
                var keep = new bool[slots.Length];
                var mats = new Material[slots.Length];
                for (int i = 0; i < slots.Length; i++)
                {
                    if (i < smr.sharedMesh.subMeshCount) { var sd = smr.sharedMesh.GetSubMesh(i); Debug.Log($"[MH] slot {smr.name}[{i}] {slotNames[i]} (fbx {(slots[i] ? slots[i].name : "null")}) verts={sd.vertexCount}"); }
                    mats[i] = ForSlot(dir, slotNames[i]);
                    keep[i] = mats[i] != null;
                }
                if (keep.Any(k => !k))
                {
                    smr.sharedMesh = StripSubmeshes(smr.sharedMesh, keep);
                    meshes.Add(smr.sharedMesh);
                    for (int i = 0; i < mats.Length; i++) { if (mats[i] == null) { mats[i] = mats.First(x => x != null); } }
                }
                smr.sharedMaterials = mats;
                smr.updateWhenOffscreen = false;
                smr.skinnedMotionVectors = true;
                smr.transform.SetParent(bodyRoot, true);
            }
        }

        static Dictionary<string, string> HumanMap()
        {
            var m = new Dictionary<string, string>
            {
                { "Hips", "pelvis" }, { "Spine", "spine_01" }, { "Chest", "spine_03" }, { "UpperChest", "spine_05" },
                { "Neck", "neck_01" }, { "Head", "head" }, { "LeftEye", "FACIAL_L_Eye" }, { "RightEye", "FACIAL_R_Eye" }, { "Jaw", "FACIAL_C_Jaw" },
            };
            foreach (var (U, s) in new[] { ("Left", "l"), ("Right", "r") })
            {
                m[U + "Shoulder"] = "clavicle_" + s; m[U + "UpperArm"] = "upperarm_" + s; m[U + "LowerArm"] = "lowerarm_" + s; m[U + "Hand"] = "hand_" + s;
                m[U + "UpperLeg"] = "thigh_" + s; m[U + "LowerLeg"] = "calf_" + s; m[U + "Foot"] = "foot_" + s; m[U + "Toes"] = "ball_" + s;
                foreach (var (hf, uf) in new[] { ("Thumb", "thumb"), ("Index", "index"), ("Middle", "middle"), ("Ring", "ring"), ("Little", "pinky") })
                {
                    m[$"{U} {hf} Proximal"] = $"{uf}_01_{s}"; m[$"{U} {hf} Intermediate"] = $"{uf}_02_{s}"; m[$"{U} {hf} Distal"] = $"{uf}_03_{s}";
                }
            }
            return m;
        }

        static void Aim(Transform from, Transform to, Vector3 dir)
        {
            if (from == null || to == null) { return; }
            var cur = to.position - from.position;
            if (cur.sqrMagnitude < 1e-8f) { return; }
            from.rotation = Quaternion.FromToRotation(cur.normalized, dir.normalized) * from.rotation;
        }

        /// <summary>Humanoid avatar from the instance: MetaHumans rest in an A-pose, so arms/legs are aimed into a T-pose
        /// for the avatar's reference pose and restored afterwards.</summary>
        static Avatar BuildAvatar(GameObject root, Dictionary<string, Transform> b)
        {
            Transform B(string n) { return b.TryGetValue(n, out var t) ? t : null; }
            var all = root.GetComponentsInChildren<Transform>(true);
            var saved = all.ToDictionary(t => t, t => (t.localPosition, t.localRotation));
            // character frame from the rest pose: up = world up, left = pelvis -> thigh_l, forward from the feet
            var up = Vector3.up;
            var left = Vector3.ProjectOnPlane(B("thigh_l").position - B("thigh_r").position, up).normalized;
            foreach (var s in new[] { "l", "r" })
            {
                var side = s == "l" ? left : -left;
                Aim(B("thigh_" + s), B("calf_" + s), -up);
                Aim(B("calf_" + s), B("foot_" + s), -up);
                Aim(B("upperarm_" + s), B("lowerarm_" + s), side);
                Aim(B("lowerarm_" + s), B("hand_" + s), side);
                Aim(B("hand_" + s), B("middle_01_" + s), side);
            }
            var human = new List<HumanBone>();
            foreach (var kv in HumanMap())
            {
                string hn = HumanTrait.BoneName.FirstOrDefault(n => n.Replace(" ", "") == kv.Key.Replace(" ", ""));
                if (hn == null || B(kv.Value) == null) { continue; }
                var hb = new HumanBone { humanName = hn, boneName = kv.Value };
                hb.limit.useDefaultValues = true;
                human.Add(hb);
            }
            var skel = all.Select(t => new SkeletonBone { name = t.name, position = t.localPosition, rotation = t.localRotation, scale = t.localScale }).ToArray();
            var desc = new HumanDescription
            {
                human = human.ToArray(), skeleton = skel,
                upperArmTwist = 0.5f, lowerArmTwist = 0.5f, upperLegTwist = 0.5f, lowerLegTwist = 0.5f,
                armStretch = 0.05f, legStretch = 0.05f, feetSpacing = 0f, hasTranslationDoF = false,
            };
            var av = AvatarBuilder.BuildHumanAvatar(root, desc);
            foreach (var kv in saved) { kv.Key.localPosition = kv.Value.Item1; kv.Key.localRotation = kv.Value.Item2; }
            return av != null && av.isValid && av.isHuman ? av : null;
        }

        // Mh_<Name>[_<Outfit>], each segment capitalised so the trial's appearance resolver ("mh_aoi_techwear") finds it
        public static string PrefabName(string mh) { return "Mh_" + string.Join("_", mh.Split('_').Select(x => x.Length == 0 ? x : char.ToUpperInvariant(x[0]) + x.Substring(1).ToLowerInvariant())); }

        public static void Run()
        {
            AssetDatabase.Refresh();
            var template = AssetDatabase.LoadAssetAtPath<GameObject>(TemplatePrefab);
            var tAnim = template.GetComponent<Animator>();
            string only = System.Environment.GetEnvironmentVariable("MH_ONLY");
            int ok = 0;
            foreach (string d in Directory.GetDirectories(Src))
            {
                string dir = d.Replace('\\', '/');
                string name = Path.GetFileName(dir);
                if (!string.IsNullOrEmpty(only) && !System.Text.RegularExpressions.Regex.IsMatch(name, only)) { continue; }
                var bodyAsset = AssetDatabase.LoadAssetAtPath<GameObject>(dir + "/Body.fbx");
                if (bodyAsset == null) { continue; }
                var meta = JsonUtility.FromJson<Meta>(File.ReadAllText(dir + "/meta.json"));
                string pname = PrefabName(name);

                var root = (GameObject)PrefabUtility.InstantiatePrefab(bodyAsset);
                PrefabUtility.UnpackPrefabInstance(root, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
                root.name = pname;
                var body = new Dictionary<string, Transform>();
                foreach (var t in root.GetComponentsInChildren<Transform>(true)) { if (!body.ContainsKey(t.name)) { body[t.name] = t; } }
                var meshes = new List<Mesh>();
                // body's own renderer
                foreach (var smr in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    smr.sharedMaterials = smr.sharedMaterials.Select(m => ForSlot(dir, m != null ? m.name : "") ?? ForSlot(dir, "body_baked")).ToArray();
                    smr.skinnedMotionVectors = true;
                }
                foreach (string part in new[] { "Face", "Outfits" })
                {
                    var pa = AssetDatabase.LoadAssetAtPath<GameObject>($"{dir}/{part}.fbx");
                    if (pa == null) { continue; }
                    var pi = (GameObject)PrefabUtility.InstantiatePrefab(pa);
                    PrefabUtility.UnpackPrefabInstance(pi, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
                    pi.transform.SetParent(root.transform, false);
                    Graft(pi, root.transform, body, dir, null, meshes);
                    Object.DestroyImmediate(pi);
                }
                // grooms: component-space static meshes -> children of the head joint
                var head = body.TryGetValue("head", out var h) ? h : root.transform;
                foreach (var g in meta.grooms ?? new G[0])
                {
                    var ga = AssetDatabase.LoadAssetAtPath<GameObject>($"{dir}/groom/{g.groom}.fbx");
                    if (ga == null) { continue; }
                    var gi = (GameObject)PrefabUtility.InstantiatePrefab(ga);
                    PrefabUtility.UnpackPrefabInstance(gi, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
                    // card vertices are in UE component space; the skeleton's axis conversion sits on its 'root' joint
                    gi.transform.SetParent(body.TryGetValue("root", out var rj) ? rj : root.transform, false);
                    gi.transform.localPosition = Vector3.zero; gi.transform.localRotation = Quaternion.identity; gi.transform.localScale = Vector3.one;
                    var hairTex = Tex(dir, "hair_" + g.groom);
                    var c = g.colour != null && g.colour.Length == 3 ? new Color(g.colour[0], g.colour[1], g.colour[2]) : Color.gray;
                    System.Action<Material> hairSetup = m =>
                    {
                        m.SetTexture("_MainTex", hairTex);
                        if (hairTex == null) { m.color = c.gamma; }
                        m.SetFloat("_Cutoff", g.kind == "Hair" ? 0.55f : 0.35f);
                        if (g.kind != "Hair") { m.SetFloat("_SpecScale", 0.12f); }
                    };
                    var mat = Mat(dir, "hair_" + g.groom, hairSetup, "MH/Hair");
                    var fringe = Mat(dir, "hairfringe_" + g.groom, hairSetup, "MH/HairFringe");
                    foreach (var mf in gi.GetComponentsInChildren<MeshFilter>(true))
                    {
                        var dm = DoubleSided(mf.sharedMesh);
                        dm.name = g.groom;
                        meshes.Add(dm);
                        mf.sharedMesh = dm;
                        var mr = mf.GetComponent<MeshRenderer>();
                        mr.sharedMaterials = new[] { mat, fringe };   // both draw the single submesh: opaque core + soft edges
                        mr.shadowCastingMode = g.kind == "Hair" ? UnityEngine.Rendering.ShadowCastingMode.On : UnityEngine.Rendering.ShadowCastingMode.Off;
                        mf.transform.SetParent(head, true);
                        mf.gameObject.name = "groom_" + g.groom;
                    }
                    // single-node FBX: the mesh sits on the instance root itself, which now hangs off the head
                    if (gi != null && gi.GetComponent<MeshFilter>() == null) { Object.DestroyImmediate(gi); }
                }
                // imported skinned bounds are in the UE (Z-up) frame of the 'root' joint: re-anchor on the pelvis
                var pelvis = body.TryGetValue("pelvis", out var pv) ? pv : root.transform;
                foreach (var smr in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    smr.rootBone = pelvis;
                    smr.localBounds = new Bounds(Vector3.zero, Vector3.one * 2.4f);
                }
                string meshPath = $"{dir}/{pname}_meshes.asset";
                AssetDatabase.DeleteAsset(meshPath);
                if (meshes.Count > 0)
                {
                    AssetDatabase.CreateAsset(meshes[0], meshPath);
                    foreach (var m in meshes.Skip(1)) { AssetDatabase.AddObjectToAsset(m, meshPath); }
                }

                var avatar = BuildAvatar(root, body);
                if (avatar == null) { Debug.LogWarning("[MH] avatar invalid for " + name); Object.DestroyImmediate(root); continue; }
                avatar.name = pname + "Avatar";
                string avPath = $"{dir}/{pname}Avatar.asset";
                AssetDatabase.DeleteAsset(avPath);
                AssetDatabase.CreateAsset(avatar, avPath);
                var anim = root.GetComponent<Animator>(); if (anim == null) { anim = root.AddComponent<Animator>(); }
                anim.avatar = avatar;
                anim.runtimeAnimatorController = tAnim.runtimeAnimatorController;
                anim.applyRootMotion = tAnim.applyRootMotion;
                anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                var rbody = template.GetComponent<Rigidbody>();
                if (rbody != null && UnityEditorInternal.ComponentUtility.CopyComponent(rbody)) { UnityEditorInternal.ComponentUtility.PasteComponentAsNew(root); }
                var cc = template.GetComponent<CapsuleCollider>();
                if (cc != null && UnityEditorInternal.ComponentUtility.CopyComponent(cc)) { UnityEditorInternal.ComponentUtility.PasteComponentAsNew(root); }
                PrefabUtility.SaveAsPrefabAsset(root, $"{OutPrefabs}/{pname}.prefab");
                Object.DestroyImmediate(root);
                ok++;
                Debug.Log($"[MH] built {pname}");
            }
            AssetDatabase.SaveAssets();
            Debug.Log("[MH] built " + ok + " MetaHuman prefabs");
        }

        /// <summary>Identity thumbnails for casting: for every pedestrian prefab whose name matches env ID_RX, a face
        /// close-up and a full-body shot (standing idle, front, 3/4 light) -> ID_OUT/&lt;prefab&gt;_face.png / _body.png.</summary>
        public static void IdentityShots()
        {
            string outDir = System.Environment.GetEnvironmentVariable("ID_OUT") ?? "D:/SEAN_trial_outputs/identity";
            var rx = new System.Text.RegularExpressions.Regex(System.Environment.GetEnvironmentVariable("ID_RX") ?? "^(Female|Male|Business|Medical)_");
            Directory.CreateDirectory(outDir);
            EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
            ShaderUtil.allowAsyncCompilation = false;
            var sun = Object.FindObjectOfType<Light>();
            sun.transform.rotation = Quaternion.Euler(30f, -30f, 0f);
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat; RenderSettings.ambientLight = new Color(0.45f, 0.45f, 0.47f);
            var cam = Camera.main;
            cam.backgroundColor = new Color(0.5f, 0.5f, 0.5f); cam.clearFlags = CameraClearFlags.SolidColor;
            int n = 0;
            foreach (var p in Directory.GetFiles(OutPrefabs, "*.prefab").Where(f => rx.IsMatch(Path.GetFileNameWithoutExtension(f))).OrderBy(f => f))
            {
                string pn = Path.GetFileNameWithoutExtension(p);
                var src = AssetDatabase.LoadAssetAtPath<GameObject>(p.Replace('\\', '/'));
                // some Rocketbox prefabs carry only the mesh (no skeleton): shoot the source FBX instead
                if (src.GetComponentsInChildren<Transform>(true).Length < 5)
                {
                    var fbx = AssetDatabase.FindAssets(pn + " t:Model").Select(AssetDatabase.GUIDToAssetPath).FirstOrDefault(x => Path.GetFileNameWithoutExtension(x) == pn);
                    if (fbx != null) { src = AssetDatabase.LoadAssetAtPath<GameObject>(fbx); }
                }
                var go = (GameObject)PrefabUtility.InstantiatePrefab(src);
                go.transform.SetPositionAndRotation(Vector3.zero, Quaternion.Euler(0f, 180f, 0f));
                var an = go.GetComponentsInChildren<Animator>(true).FirstOrDefault(x => x.avatar != null && x.avatar.isHuman);
                if (an == null) { Debug.Log("[MH] id skip (no humanoid) " + go.name); Object.DestroyImmediate(go); continue; }
                an.applyRootMotion = false; an.Rebind(); an.SetFloat("Forward", 0f); an.SetBool("OnGround", true);
                for (int k = 0; k < 10; k++) { an.Update(1f / 30f); }
                foreach (Transform t in go.GetComponentsInChildren<Transform>(true)) { if (t.name.StartsWith("prop_")) { t.gameObject.SetActive(false); } }
                var hb = an.GetBoneTransform(HumanBodyBones.Head);
                if (hb == null) { hb = go.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == "Bip01 Head" || t.name == "head"); }
                Vector3 headPos;
                if (hb != null) { headPos = hb.position; }
                else { var bb = go.GetComponentsInChildren<Renderer>().Select(r => r.bounds).Aggregate((x, y) => { x.Encapsulate(y); return x; }); headPos = new Vector3(bb.center.x, bb.max.y - 0.13f, bb.center.z); }
                string nm = pn;
                void Shot(string file, Vector3 pos, Vector3 look, float fov, int w, int h)
                {
                    cam.fieldOfView = fov;
                    var rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
                    cam.targetTexture = rt; cam.transform.position = pos; cam.transform.LookAt(look); cam.Render();
                    RenderTexture.active = rt;
                    var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
                    tex.ReadPixels(new Rect(0, 0, w, h), 0, 0); tex.Apply();
                    File.WriteAllBytes(Path.Combine(outDir, file), tex.EncodeToPNG());
                    RenderTexture.active = null; cam.targetTexture = null; Object.DestroyImmediate(tex); rt.Release();
                }
                var hp = headPos + Vector3.up * 0.05f;
                Shot(nm + "_face.png", hp + new Vector3(0.05f, 0.02f, -0.6f), hp, 30f, 320, 320);
                Shot(nm + "_body.png", new Vector3(0f, 1.0f, -4.2f), new Vector3(0f, 0.9f, 0f), 30f, 220, 320);
                Object.DestroyImmediate(go);
                n++;
            }
            Debug.Log($"[MH] identity shots: {n} -> {outDir}");
        }

        /// <summary>Side-by-side render of the MetaHuman prefabs (and a few Peds24 for reference) mid-walk, plus face
        /// close-ups. env MH_THUMBS = output folder, MH_COMPARE = regex of extra prefabs.</summary>
        public static void Verify()
        {
            string outDir = System.Environment.GetEnvironmentVariable("MH_THUMBS") ?? "D:/SEAN_trial_outputs/mh_verify";
            string cmp = System.Environment.GetEnvironmentVariable("MH_COMPARE") ?? "Peds24_Male_Euro_W_Owv_V2_O1|Peds24_Female_Afro";
            Directory.CreateDirectory(outDir);
            EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
            ShaderUtil.allowAsyncCompilation = false;
            var sun = Object.FindObjectOfType<Light>();
            sun.transform.rotation = Quaternion.Euler(38f, -30f, 0f);
            sun.shadows = LightShadows.Soft;
            var ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.transform.localScale = new Vector3(10f, 1f, 10f);
            ground.GetComponent<Renderer>().sharedMaterial = new Material(Shader.Find("Standard")) { color = new Color(0.55f, 0.55f, 0.53f) };
            var cam = Camera.main;
            cam.fieldOfView = 26f;
            cam.allowHDR = true;
            if (System.Environment.GetEnvironmentVariable("PEDS24_POVLOOK") == "1") { PovLook.Apply(cam); }
            var paths = Directory.GetFiles(OutPrefabs, System.Environment.GetEnvironmentVariable("MH_VERIFY_GLOB") ?? "Mh_*.prefab").OrderBy(p => p).Take(10).ToList();
            paths.AddRange(Directory.GetFiles(OutPrefabs, "Peds24_*.prefab").Where(p => System.Text.RegularExpressions.Regex.IsMatch(p, cmp)).OrderBy(p => p).Take(2));
            var gos = new List<GameObject>();
            for (int i = 0; i < paths.Count; i++)
            {
                var go = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(paths[i].Replace('\\', '/')));
                go.transform.position = new Vector3((i - (paths.Count - 1) / 2f) * 0.95f, 0f, 0f);
                go.transform.rotation = Quaternion.Euler(0f, 160f, 0f);
                var an = go.GetComponent<Animator>();
                an.applyRootMotion = false;
                an.Rebind();
                an.SetFloat("Forward", 0.5f);
                an.SetBool("OnGround", true);
                for (int k = 0; k < 40 + i * 3; k++) { an.Update(1f / 30f); }
                gos.Add(go);
                var hbd = an.GetBoneTransform(HumanBodyBones.Head);
                Debug.Log($"[MH] dbg {go.name} head={(hbd ? hbd.position.ToString("F2") : "null")}");
                foreach (var r in go.GetComponentsInChildren<Renderer>(true))
                {
                    var sm = r as SkinnedMeshRenderer;
                    Debug.Log($"[MH] dbg   {r.name} {r.GetType().Name} bounds={r.bounds.center:F2}/{r.bounds.size:F2} root={(sm && sm.rootBone ? sm.rootBone.name : "-")} parent={r.transform.parent.name} lossy={r.transform.lossyScale:F3}");
                }
            }
            void Shot(string file, Vector3 pos, Vector3 look, int w, int h)
            {
                var rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32) { antiAliasing = 8 };
                cam.targetTexture = rt;
                cam.transform.position = pos; cam.transform.LookAt(look);
                cam.Render();
                RenderTexture.active = rt;
                var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, w, h), 0, 0); tex.Apply();
                File.WriteAllBytes(Path.Combine(outDir, file), tex.EncodeToPNG());
                RenderTexture.active = null; cam.targetTexture = null;
            }
            Shot("mh_lineup.png", new Vector3(0f, 1.3f, -9.5f), new Vector3(0f, 0.9f, 0f), 2400, 1000);
            // robot-camera framing (~1.1 m high) at the distances pedestrians are actually seen
            float fov = cam.fieldOfView;
            cam.fieldOfView = 60f;
            Shot("robot_5m.png", new Vector3(0f, 1.1f, -5f), new Vector3(0f, 1.0f, 0f), 1280, 720);
            cam.fieldOfView = 40f;
            Shot("robot_3m_left.png", new Vector3(-1.4f, 1.1f, -3f), new Vector3(-1.4f, 1.1f, 0f), 1280, 720);
            Shot("robot_3m_right.png", new Vector3(1.4f, 1.1f, -3f), new Vector3(1.4f, 1.1f, 0f), 1280, 720);
            cam.fieldOfView = fov;
            for (int i = 0; i < gos.Count; i++)
            {
                var hb = gos[i].GetComponent<Animator>().GetBoneTransform(HumanBodyBones.Head);
                if (hb == null) { continue; }
                var hp = hb.position + new Vector3(0f, 0.06f, 0f);
                var f = gos[i].transform.forward;
                Shot($"face_{i:00}_{Path.GetFileNameWithoutExtension(paths[i])}.png", hp + f * 0.75f + new Vector3(0.1f, 0.02f, 0f), hp, 900, 900);
            }
            Debug.Log("[MH] verify -> " + outDir);
        }
    }

    /// <summary>Import settings for the prepared MetaHuman folders.</summary>
    public class MetaHumanAssetPost : AssetPostprocessor
    {
        void OnPreprocessTexture()
        {
            if (!assetPath.StartsWith(MetaHumanBuilder.Src + "/")) { return; }
            var ti = (TextureImporter)assetImporter;
            string f = Path.GetFileNameWithoutExtension(assetPath);
            int max = 4096;
            if (int.TryParse(System.Environment.GetEnvironmentVariable("MH_MAXTEX"), out int mx)) { max = mx; }
            ti.maxTextureSize = max;
            ti.textureCompression = TextureImporterCompression.CompressedHQ;
            if (f.EndsWith("_n")) { ti.textureType = TextureImporterType.NormalMap; }
            else if (f.EndsWith("_msk")) { ti.sRGBTexture = false; }
            else if (f.StartsWith("hair_") || f.StartsWith("lashes"))
            {
                ti.alphaIsTransparency = true;
                ti.mipMapsPreserveCoverage = true;
                ti.alphaTestReferenceValue = 0.4f;
            }
        }

        void OnPreprocessModel()
        {
            if (!assetPath.StartsWith(MetaHumanBuilder.Src + "/")) { return; }
            var mi = (ModelImporter)assetImporter;
            mi.importBlendShapes = false;
            mi.importCameras = false; mi.importLights = false;
            mi.importAnimation = false;
            mi.isReadable = false;
            mi.materialImportMode = ModelImporterMaterialImportMode.ImportStandard;
            mi.materialLocation = ModelImporterMaterialLocation.InPrefab;
            string f = Path.GetFileNameWithoutExtension(assetPath);
            if (assetPath.Contains("/groom/"))
            {
                mi.animationType = ModelImporterAnimationType.None;
                mi.isReadable = true;
            }
            else
            {
                mi.animationType = ModelImporterAnimationType.Generic;
                mi.avatarSetup = ModelImporterAvatarSetup.NoAvatar;
                mi.isReadable = true;
            }
        }
    }
}
