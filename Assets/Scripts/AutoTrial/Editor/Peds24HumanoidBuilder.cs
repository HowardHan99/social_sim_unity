using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace SEAN.AutoTrial
{
    /// <summary>
    /// Turns the Valdrada peds24 walkers (CARLA bodies with real clothing, Assets/ExternalAssets/Valdrada/Peds/BP_*.gltf,
    /// glTFast import, Generic rig) into Humanoid pedestrian prefabs that the trial spawns like any Rocketbox avatar:
    /// Resources/Prefabs/Rocketbox/Peds24_&lt;name&gt;.prefab, appearance "peds24_&lt;name&gt;" (snake case).
    ///
    /// The crl_* skeleton rests in a T-pose, so the Humanoid avatar is built straight from the rest pose. The prefab
    /// copies the Rocketbox prefab layout: Animator (SocialForcesAnimatorController, root motion) + Rigidbody + capsule
    /// on the root, the unpacked model under it, props (bags, phones) hidden.
    ///   Unity -batchmode -projectPath ... -executeMethod SEAN.AutoTrial.Peds24HumanoidBuilder.Run -quit
    /// Thumbnails for picking outfits: ...Peds24HumanoidBuilder.Thumbs (env PEDS24_THUMBS = output folder).
    /// Licence: CC BY 4.0 (CARLA) plus Epic's MetaHuman terms; see the folder's NOTICE.md.
    /// </summary>
    public static class Peds24HumanoidBuilder
    {
        const string Src = "Assets/ExternalAssets/Valdrada/Peds";
        const string OutPrefabs = "Assets/Resources/Prefabs/Rocketbox";
        const string OutAvatars = "Assets/PedestrianAssets/Peds24/Avatars";
        const string TemplatePrefab = "Assets/Resources/Prefabs/Rocketbox/Male_Adult_01.prefab";

        static readonly Dictionary<string, string> Map = new Dictionary<string, string>
        {
            { "Hips", "crl_hips__C" }, { "Spine", "crl_spine__C" }, { "Chest", "crl_spine01__C" }, { "Neck", "crl_neck__C" }, { "Head", "crl_Head__C" },
            { "LeftEye", "crl_eye__L" }, { "RightEye", "crl_eye__R" },
            { "LeftShoulder", "crl_shoulder__L" }, { "LeftUpperArm", "crl_arm__L" }, { "LeftLowerArm", "crl_foreArm__L" }, { "LeftHand", "crl_hand__L" },
            { "RightShoulder", "crl_shoulder__R" }, { "RightUpperArm", "crl_arm__R" }, { "RightLowerArm", "crl_foreArm__R" }, { "RightHand", "crl_hand__R" },
            { "LeftUpperLeg", "crl_thigh__L" }, { "LeftLowerLeg", "crl_leg__L" }, { "LeftFoot", "crl_foot__L" }, { "LeftToes", "crl_toe__L" },
            { "RightUpperLeg", "crl_thigh__R" }, { "RightLowerLeg", "crl_leg__R" }, { "RightFoot", "crl_foot__R" }, { "RightToes", "crl_toe__R" },
        };

        static void AddFingers(Dictionary<string, string> m)
        {
            var f = new[] { ("Thumb", "Thumb"), ("Index", "Index"), ("Middle", "Middle"), ("Ring", "Ring"), ("Little", "Pinky") };
            foreach (var side in new[] { ("Left", "L"), ("Right", "R") })
            {
                foreach (var (u, c) in f)
                {
                    m[side.Item1 + " " + u + " Proximal"] = "crl_hand" + c + "__" + side.Item2;
                    m[side.Item1 + " " + u + " Intermediate"] = "crl_hand" + c + "01__" + side.Item2;
                    m[side.Item1 + " " + u + " Distal"] = "crl_hand" + c + "02__" + side.Item2;
                }
            }
        }

        // Unity's HumanTrait names use spaces for fingers but none for the body ("LeftUpperArm")
        static string HumanName(string key)
        {
            foreach (string n in HumanTrait.BoneName) { if (n.Replace(" ", "") == key.Replace(" ", "")) { return n; } }
            return null;
        }

        public static string PrefabName(string walker)
        {
            // BP_Walker_Male_EuroW_Owv_v2_o1 -> Peds24_Male_Euro_W_Owv_V2_O1 (each segment capitalised, as the
            // trial's appearance resolver rebuilds it from "peds24_male_euro_w_owv_v2_o1")
            string s = walker.Replace("BP_Walker_", "").Replace("BP_Walker", "");
            var parts = new List<string> { "Peds24" };
            foreach (string p in s.Split('_'))
            {
                if (p.Length == 0) { continue; }
                // split CamelCase (FemaleAfro02B -> Female Afro02b) so snake-case round-trips
                var cur = new System.Text.StringBuilder();
                for (int i = 0; i < p.Length; i++)
                {
                    if (i > 0 && char.IsUpper(p[i]) && char.IsLower(p[i - 1])) { parts.Add(Cap(cur.ToString())); cur.Clear(); }
                    cur.Append(p[i]);
                }
                parts.Add(Cap(cur.ToString()));
            }
            return string.Join("_", parts);
        }

        static string Cap(string s) { return s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s.Substring(1).ToLowerInvariant(); }

        [System.Serializable] class M { public string name, mode, albedo, normal, msk; }
        [System.Serializable] class W { public string name, skeleton, gender, age, uniform; public float scale; public M[] materials; }
        [System.Serializable] class Idx { public W[] walkers; }

        const string OutMeshes = "Assets/PedestrianAssets/Peds24/Meshes";
        const string OutMaterials = "Assets/PedestrianAssets/Peds24/Materials";

        /// <summary>Every CARLA peds24 walker: adults (base + recoloured outfits), the two police uniforms and the four
        /// children (two on the GEN3 skeleton, which has no fingers). The rb27 set is skipped: those are the Rocketbox
        /// avatars SEAN already ships natively.</summary>
        static IEnumerable<W> Walkers()
        {
            var idx = JsonUtility.FromJson<Idx>(File.ReadAllText(Path.Combine(Src, "walkers.json")));
            return idx.walkers.Where(w => w.name.StartsWith("BP_"));
        }

        static readonly Dictionary<string, Material> matCache = new Dictionary<string, Material>();

        static Texture2D Tex(string uri) { return string.IsNullOrEmpty(uri) ? null : AssetDatabase.LoadAssetAtPath<Texture2D>(Src + "/" + uri); }

        /// <summary>A Built-in Standard material from the exporter's side files: albedo, OpenGL normal map, and a mask
        /// with metal (R), occlusion (G) and smoothness (A) already remapped per surface class the way the web client
        /// shades them (skin 0.50-0.68 roughness, eyes 0.08, woven tops / bottoms 0.62-1.0, other cloth >= 0.35).</summary>
        static Material StandardMat(M info)
        {
            string key = Path.GetFileNameWithoutExtension(info.albedo) + (info.mode == "hair" ? "" : "_" + info.mode);
            if (matCache.TryGetValue(key, out var cached) && cached != null) { return cached; }
            string path = OutMaterials + "/" + key + ".mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            bool fresh = mat == null;
            if (fresh) { mat = new Material(Shader.Find("Standard")); }
            // experimental Peds24 skin / hair shaders only with PEDS24_SHADERS=1 (2026-11-20: the wrap-lit skin exaggerated
            // painted hairline patches of the CARLA head textures; Standard reads cleaner)
            bool custom = System.Environment.GetEnvironmentVariable("PEDS24_SHADERS") == "1";
            var skinSh = custom ? Shader.Find("SEAN/Peds24Skin") : null;
            var hairSh = custom ? Shader.Find("SEAN/Peds24Hair") : null;
            mat.shader = info.mode == "skin" && skinSh != null ? skinSh : info.mode == "hair" && hairSh != null ? hairSh : Shader.Find("Standard");
            mat.shaderKeywords = new string[0];
            mat.SetTexture("_MainTex", Tex(info.albedo));
            mat.color = Color.white;
            if (info.mode == "hair")
            {
                mat.SetFloat("_Mode", 1f);
                mat.SetFloat("_Cutoff", 0.35f);
                mat.SetFloat("_Glossiness", 0.3f);
                mat.SetFloat("_Metallic", 0f);
                mat.SetOverrideTag("RenderType", "TransparentCutout");
                mat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.One);
                mat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.Zero);
                mat.SetInt("_ZWrite", 1);
                mat.EnableKeyword("_ALPHATEST_ON");
                mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.AlphaTest;
                if (mat.shader == hairSh && hairSh != null) { mat.SetFloat("_Cutoff", 0.5f); mat.SetFloat("_FringeMin", 0.5f); mat.SetColor("_SpecColor1", new Color(0.09f, 0.085f, 0.08f)); mat.SetFloat("_SpecStrength2", 0.2f); }
            }
            else
            {
                mat.SetFloat("_Mode", 0f);
                mat.SetOverrideTag("RenderType", "");
                mat.renderQueue = -1;
                var n = Tex(info.normal);
                if (n != null)
                {
                    mat.SetTexture("_BumpMap", n);
                    mat.SetFloat("_BumpScale", info.mode == "skin" ? 0.9f : 1f);
                    mat.EnableKeyword("_NORMALMAP");
                }
                var msk = Tex(info.msk);
                if (msk != null)
                {
                    mat.SetTexture("_MetallicGlossMap", msk);
                    mat.SetFloat("_GlossMapScale", 1f);
                    mat.SetFloat("_SmoothnessTextureChannel", 0f);
                    mat.EnableKeyword("_METALLICGLOSSMAP");
                    mat.SetTexture("_OcclusionMap", msk);
                    mat.SetFloat("_OcclusionStrength", 0.8f);
                }
            }
            if (mat.shader == skinSh && skinSh != null) { mat.SetFloat("_DiffuseBlurMip", 1.5f); mat.SetFloat("_SheenStrength", 0.3f); }
            mat.enableInstancing = true;
            if (fresh) { mat.name = key; AssetDatabase.CreateAsset(mat, path); }
            else { EditorUtility.SetDirty(mat); }
            matCache[key] = mat;
            return mat;
        }

        /// <summary>A standalone copy of a glTFast mesh: MikkTSpace-style tangents for the normal maps, and every hair
        /// triangle duplicated back-to-front (flipped normals) so the cards render from both sides under Standard.</summary>
        static Mesh ConvertMesh(Mesh src, bool[] hairSub)
        {
            var v = new List<Vector3>(); src.GetVertices(v);
            var nrm = new List<Vector3>(); src.GetNormals(nrm);
            var uv = new List<Vector2>(); src.GetUVs(0, uv);
            var bw = src.boneWeights;
            var bwl = new List<BoneWeight>(bw);
            var subs = new List<int[]>();
            for (int s = 0; s < src.subMeshCount; s++)
            {
                var tri = src.GetTriangles(s);
                if (hairSub[s])
                {
                    var map = new Dictionary<int, int>();
                    var extra = new int[tri.Length];
                    for (int i = 0; i < tri.Length; i++)
                    {
                        int o = tri[i];
                        if (!map.TryGetValue(o, out int d))
                        {
                            d = v.Count; map[o] = d;
                            v.Add(v[o]); nrm.Add(-nrm[o]); uv.Add(uv[o]); bwl.Add(bw[o]);
                        }
                        extra[i] = d;
                    }
                    for (int i = 0; i < extra.Length; i += 3) { int t = extra[i + 1]; extra[i + 1] = extra[i + 2]; extra[i + 2] = t; }
                    tri = tri.Concat(extra).ToArray();
                }
                subs.Add(tri);
            }
            var m = new Mesh { name = src.name, indexFormat = v.Count > 65535 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16 };
            m.SetVertices(v); m.SetNormals(nrm); m.SetUVs(0, uv);
            m.boneWeights = bwl.ToArray();
            m.bindposes = src.bindposes;
            m.subMeshCount = subs.Count;
            for (int s = 0; s < subs.Count; s++) { m.SetTriangles(subs[s], s, false); }
            m.RecalculateTangents();
            m.bounds = src.bounds;
            m.UploadMeshData(false);
            return m;
        }

        /// <summary>Swaps every renderer of the instantiated glTF onto converted meshes and Standard materials; meshes are
        /// saved as sub-assets of one .asset per walker.</summary>
        static bool Nativise(GameObject model, W w, string pname)
        {
            if (w.materials == null || w.materials.Length == 0) { return false; }
            var infos = w.materials.ToDictionary(x => x.name, x => x);
            string meshPath = OutMeshes + "/" + pname + ".asset";
            AssetDatabase.DeleteAsset(meshPath);
            Object container = null;
            foreach (var smr in model.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                var srcMats = smr.sharedMaterials;
                var mats = new Material[srcMats.Length];
                var hair = new bool[srcMats.Length];
                for (int i = 0; i < srcMats.Length; i++)
                {
                    string n = srcMats[i] != null ? srcMats[i].name : "";
                    if (!infos.TryGetValue(n, out var info)) { Debug.LogWarning("[Peds24] " + w.name + ": no material info for " + n); return false; }
                    hair[i] = info.mode == "hair";
                    mats[i] = StandardMat(info);
                }
                var mesh = ConvertMesh(smr.sharedMesh, hair);
                mesh.name = smr.name;
                if (container == null) { AssetDatabase.CreateAsset(mesh, meshPath); container = mesh; }
                else { AssetDatabase.AddObjectToAsset(mesh, container); }
                smr.sharedMesh = mesh;
                smr.sharedMaterials = mats;
                smr.updateWhenOffscreen = false;
                smr.skinnedMotionVectors = true;
            }
            return true;
        }

        public static void Run()
        {
            AddFingers(Map);
            Directory.CreateDirectory(OutAvatars);
            Directory.CreateDirectory(OutMeshes);
            Directory.CreateDirectory(OutMaterials);
            matCache.Clear();
            var template = AssetDatabase.LoadAssetAtPath<GameObject>(TemplatePrefab);
            var tAnim = template.GetComponent<Animator>();
            int ok = 0;
            var list = new List<string>();
            string only = System.Environment.GetEnvironmentVariable("PEDS24_ONLY");
            foreach (var w in Walkers())
            {
                if (!string.IsNullOrEmpty(only) && !System.Text.RegularExpressions.Regex.IsMatch(w.name, only)) { continue; }
                var asset = AssetDatabase.LoadAssetAtPath<GameObject>(Src + "/" + w.name + ".gltf");
                if (asset == null) { Debug.LogWarning("[Peds24] missing " + w.name); continue; }
                string pname = PrefabName(w.name);
                var root = new GameObject(pname);
                var model = (GameObject)PrefabUtility.InstantiatePrefab(asset);
                PrefabUtility.UnpackPrefabInstance(model, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
                model.transform.SetParent(root.transform, false);
                foreach (var a in model.GetComponentsInChildren<Animator>(true)) { Object.DestroyImmediate(a); }
                foreach (var a in model.GetComponentsInChildren<Animation>(true)) { Object.DestroyImmediate(a); }
                foreach (Transform t in model.GetComponentsInChildren<Transform>(true)) { if (t.name.StartsWith("prop_")) { t.gameObject.SetActive(false); } }
                if (!Nativise(model, w, pname)) { Debug.LogWarning("[Peds24] kept glTFast materials for " + w.name + " (re-export with export_peds.mjs v6)"); }

                var all = root.GetComponentsInChildren<Transform>(true);
                var human = new List<HumanBone>();
                foreach (var kv in Map)
                {
                    string hn = HumanName(kv.Key);
                    if (hn == null || !all.Any(t => t.name == kv.Value)) { continue; }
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
                Avatar av = AvatarBuilder.BuildHumanAvatar(root, desc);
                if (av == null || !av.isValid || !av.isHuman)
                {
                    Debug.LogWarning("[Peds24] avatar invalid for " + w.name);
                    Object.DestroyImmediate(root);
                    continue;
                }
                av.name = pname + "Avatar";
                string avPath = OutAvatars + "/" + pname + "Avatar.asset";
                AssetDatabase.DeleteAsset(avPath);
                AssetDatabase.CreateAsset(av, avPath);

                var anim = root.AddComponent<Animator>();
                anim.avatar = av;
                anim.runtimeAnimatorController = tAnim.runtimeAnimatorController;
                anim.applyRootMotion = tAnim.applyRootMotion;
                anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                var rb = template.GetComponent<Rigidbody>();
                if (rb != null && UnityEditorInternal.ComponentUtility.CopyComponent(rb)) { UnityEditorInternal.ComponentUtility.PasteComponentAsNew(root); }
                var cc = template.GetComponent<CapsuleCollider>();
                if (cc != null && UnityEditorInternal.ComponentUtility.CopyComponent(cc)) { UnityEditorInternal.ComponentUtility.PasteComponentAsNew(root); }

                PrefabUtility.SaveAsPrefabAsset(root, OutPrefabs + "/" + pname + ".prefab");
                Object.DestroyImmediate(root);
                list.Add(pname + "\t" + w.name + "\t" + w.gender + "\t" + w.age + "\t" + (w.uniform ?? ""));
                ok++;
            }
            File.WriteAllLines(Path.Combine(OutAvatars, "..", "peds24_prefabs.tsv"), list);
            AssetDatabase.SaveAssets();
            Debug.Log("[Peds24] built " + ok + " humanoid prefabs");
        }

        /// <summary>A front and a three-quarter thumbnail of every built prefab, one PNG each, for picking outfits.</summary>
        public static void Thumbs()
        {
            string outDir = System.Environment.GetEnvironmentVariable("PEDS24_THUMBS") ?? "D:/SEAN_trial_outputs/peds24_thumbs";
            Directory.CreateDirectory(outDir);
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            ShaderUtil.allowAsyncCompilation = false;
            var lightGo = new GameObject("Light");
            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Directional; light.intensity = 1.1f;
            lightGo.transform.rotation = Quaternion.Euler(35f, 150f, 0f);
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.55f, 0.55f, 0.58f);
            var camGo = new GameObject("Cam");
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = new Color(0.8f, 0.82f, 0.85f);
            cam.fieldOfView = 30f;
            var rt = new RenderTexture(320, 480, 24);
            cam.targetTexture = rt;
            var tex = new Texture2D(320, 480, TextureFormat.RGB24, false);
            foreach (string path in Directory.GetFiles(OutPrefabs, "Peds24_*.prefab"))
            {
                var p = AssetDatabase.LoadAssetAtPath<GameObject>(path.Replace('\\', '/'));
                var go = (GameObject)PrefabUtility.InstantiatePrefab(p);
                go.transform.position = Vector3.zero;
                go.transform.rotation = Quaternion.Euler(0f, -20f, 0f);
                var anim = go.GetComponent<Animator>();
                // arms down a little so the clothes read: sample the humanoid idle from the controller if there is one
                var clip = anim.runtimeAnimatorController != null ? anim.runtimeAnimatorController.animationClips.FirstOrDefault(c => c.name.ToLower().Contains("idle")) : null;
                if (clip != null && System.Environment.GetEnvironmentVariable("PEDS24_POSE") == "1") { clip.SampleAnimation(go, 0.2f); }
                foreach (var r in go.GetComponentsInChildren<Renderer>(true)) { Debug.Log("[Peds24] " + go.name + " r=" + r.name + " en=" + r.enabled + " act=" + r.gameObject.activeInHierarchy + " b=" + r.bounds + " mats=" + string.Join(",", r.sharedMaterials.Select(m => m == null ? "null" : m.shader.name))); }
                camGo.transform.position = new Vector3(0f, 1.0f, 4.3f);
                camGo.transform.LookAt(new Vector3(0f, 0.9f, 0f));
                cam.Render(); cam.Render();
                RenderTexture.active = rt;
                tex.ReadPixels(new Rect(0, 0, 320, 480), 0, 0);
                tex.Apply();
                File.WriteAllBytes(Path.Combine(outDir, Path.GetFileNameWithoutExtension(path) + ".png"), tex.EncodeToPNG());
                Object.DestroyImmediate(go);
            }
            RenderTexture.active = null;
            Debug.Log("[Peds24] thumbnails -> " + outDir);
        }

        /// <summary>Contact sheets of the built prefabs driven by SEAN's own SocialForcesAnimatorController (Forward from
        /// env PEDS24_FORWARD, default 0.5 = walk): a three-quarter view mid-stride and a close-up of the first few, to
        /// check retargeting and materials. Writes one PNG per 10 prefabs to PEDS24_THUMBS.</summary>
        public static void Verify()
        {
            string outDir = System.Environment.GetEnvironmentVariable("PEDS24_THUMBS") ?? "D:/SEAN_trial_outputs/peds24_verify";
            float fwd = float.TryParse(System.Environment.GetEnvironmentVariable("PEDS24_FORWARD"), out float f) ? f : 0.5f;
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
            int W = 2400, H = 1000;
            var rt = new RenderTexture(W, H, 24, RenderTextureFormat.ARGB32) { antiAliasing = 8 };
            cam.targetTexture = rt;
            var tex = new Texture2D(W, H, TextureFormat.RGB24, false);
            string only = System.Environment.GetEnvironmentVariable("PEDS24_ONLY");
            var paths = Directory.GetFiles(OutPrefabs, "Peds24_*.prefab").Select(p => p.Replace('\\', '/')).OrderBy(p => p)
                .Where(p => string.IsNullOrEmpty(only) || System.Text.RegularExpressions.Regex.IsMatch(p, only)).ToList();
            for (int page = 0; page * 10 < paths.Count; page++)
            {
                var gos = new List<GameObject>();
                for (int i = 0; i < 10 && page * 10 + i < paths.Count; i++)
                {
                    var go = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(paths[page * 10 + i]));
                    go.transform.position = new Vector3((i - 4.5f) * 0.95f, 0f, 0f);
                    go.transform.rotation = Quaternion.Euler(0f, 145f, 0f);
                    var an = go.GetComponent<Animator>();
                    an.applyRootMotion = false;
                    an.Rebind();
                    an.SetFloat("Forward", fwd);
                    an.SetBool("OnGround", true);
                    for (int k = 0; k < 40 + i * 3; k++) { an.Update(1f / 30f); }
                    gos.Add(go);
                }
                cam.transform.position = new Vector3(0f, 1.45f, -11.5f);
                cam.transform.LookAt(new Vector3(0f, 0.85f, 0f));
                cam.Render();
                RenderTexture.active = rt;
                tex.ReadPixels(new Rect(0, 0, W, H), 0, 0);
                tex.Apply();
                File.WriteAllBytes(Path.Combine(outDir, $"verify_{page:00}.png"), tex.EncodeToPNG());
                if (page == 0)
                {
                    cam.transform.position = new Vector3(-3.3f, 1.55f, -2.2f);
                    cam.transform.LookAt(new Vector3(-3.3f, 1.05f, 0f));
                    cam.Render();
                    tex.ReadPixels(new Rect(0, 0, W, H), 0, 0);
                    tex.Apply();
                    File.WriteAllBytes(Path.Combine(outDir, "verify_close.png"), tex.EncodeToPNG());
                    cam.transform.position = new Vector3(1.4f, 1.6f, -2.4f);
                    cam.transform.LookAt(new Vector3(1.4f, 1.15f, 0f));
                    cam.Render();
                    tex.ReadPixels(new Rect(0, 0, W, H), 0, 0);
                    tex.Apply();
                    File.WriteAllBytes(Path.Combine(outDir, "verify_close_adults.png"), tex.EncodeToPNG());
                    // face close-up of the 7th walker (an adult): head height from its Animator
                    var hb = gos.Count > 6 ? gos[6].GetComponent<Animator>().GetBoneTransform(HumanBodyBones.Head) : null;
                    if (hb != null)
                    {
                        var hp = hb.position + new Vector3(0f, 0.07f, 0f);
                        var fwdDir = gos[6].transform.forward;
                        cam.transform.position = hp + fwdDir * 0.95f + new Vector3(0.12f, 0.02f, 0f);
                        cam.transform.LookAt(hp);
                        cam.Render();
                        tex.ReadPixels(new Rect(0, 0, W, H), 0, 0);
                        tex.Apply();
                        File.WriteAllBytes(Path.Combine(outDir, "verify_face.png"), tex.EncodeToPNG());
                    }
                }
                RenderTexture.active = null;
                foreach (var g in gos) { Object.DestroyImmediate(g); }
            }
            Debug.Log("[Peds24] verify -> " + outDir + " (" + paths.Count + " prefabs)");
        }
    }

    /// <summary>Import settings of the walker side textures the Standard materials use (linear masks, normal maps).</summary>
    public class Peds24TexPost : AssetPostprocessor
    {
        void OnPreprocessTexture()
        {
            if (!assetPath.Contains("/Valdrada/Peds/tex/")) { return; }
            var ti = (TextureImporter)assetImporter;
            if (assetPath.Contains("_normal_")) { ti.textureType = TextureImporterType.NormalMap; }
            else if (assetPath.Contains("_orm_") || assetPath.Contains("_ormg_") || assetPath.Contains("_msk_")) { ti.sRGBTexture = false; }
        }
    }
}
