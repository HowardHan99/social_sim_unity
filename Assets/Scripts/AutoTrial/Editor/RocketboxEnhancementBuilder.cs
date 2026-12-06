using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEditor.SceneManagement;

namespace SEAN.AutoTrial
{
    public static class RocketboxEnhancementBuilder
    {
        const string Source = "Assets/ExternalAssets/Microsoft-Rocketbox/Assets/Avatars";
        const string Enhancement = "Assets/ExternalAssets/RocketboxEnhancement";
        const string Prefabs = "Assets/Resources/Prefabs/Rocketbox";
        const string LibraryPath = "Assets/Resources/Rocketbox/MotionLibrary.asset";
        const string ControllerPath = "Assets/Resources/Animation/SocialForcesAnimatorController.controller";
        const string Output = "rocketbox_validation";
        [Serializable] class SourceFile { public string localPath; public string id; public string mode; public bool pilot; }
        [Serializable] class Provenance { public string commit; public SourceFile[] files; }
        [Serializable] class Item { public string id; public bool passed; public string detail; public float length; public float speed; }
        [Serializable] class Report { public string unityVersion; public string upstreamCommit; public int createdPrefabs; public int preservedPrefabs; public List<Item> actors = new List<Item>(); public List<Item> motions = new List<Item>(); public List<string> errors = new List<string>(); }
        [Serializable] class MotionCheck { public string id; public bool passed; public float maximumVertexDelta; public int preservedParameters; public string error; }
        [Serializable] class MotionChecks { public List<MotionCheck> motions = new List<MotionCheck>(); public List<string> errors = new List<string>(); }

        [MenuItem("SEAN/Rocketbox/Build enhancement")]
        public static void Build()
        {
            var report = new Report { unityVersion = Application.unityVersion };
            Directory.CreateDirectory(Output);
            try
            {
                var provenance = JsonUtility.FromJson<Provenance>(File.ReadAllText(Enhancement + "/provenance.json"));
                report.upstreamCommit = provenance.commit;
                var controller = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(ControllerPath);
                if (controller == null) throw new InvalidOperationException("Missing SEAN locomotion controller.");
                foreach (string raw in Directory.GetFiles(Source, "*.fbx", SearchOption.AllDirectories).OrderBy(p => p))
                {
                    string path = raw.Replace('\\', '/');
                    string name = Path.GetFileNameWithoutExtension(path);
                    string target = Prefabs + "/" + name + ".prefab";
                    try
                    {
                        if (path.Contains("/Children/")) ConfigureBody(path);
                        if (File.Exists(target)) { report.preservedPrefabs++; }
                        else
                        {
                            ConfigureBody(path);
                            var model = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                            var go = (GameObject)PrefabUtility.InstantiatePrefab(model);
                            try
                            {
                                go.name = name;
                                var animator = go.GetComponentInChildren<Animator>();
                                RequireHumanoid(animator, name);
                                animator.runtimeAnimatorController = controller;
                                animator.applyRootMotion = true;
                                animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                                if (go.GetComponent<Rigidbody>() == null) go.AddComponent<Rigidbody>();
                                if (go.GetComponent<CapsuleCollider>() == null)
                                {
                                    var capsule = go.AddComponent<CapsuleCollider>();
                                    var renderers = go.GetComponentsInChildren<SkinnedMeshRenderer>().Where(r => r.gameObject.activeInHierarchy).ToArray();
                                    if (renderers.Length == 0) throw new InvalidOperationException("No active skinned mesh");
                                    var bounds = renderers[0].bounds;
                                    foreach (var r in renderers.Skip(1)) bounds.Encapsulate(r.bounds);
                                    capsule.height = bounds.size.y;
                                    capsule.radius = 0.2f;
                                    capsule.center = go.transform.InverseTransformPoint(bounds.center);
                                }
                                if (PrefabUtility.SaveAsPrefabAsset(go, target) == null) throw new InvalidOperationException("Prefab save failed");
                                report.createdPrefabs++;
                            }
                            finally { UnityEngine.Object.DestroyImmediate(go); }
                        }
                        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(target);
                        RequireHumanoid(prefab.GetComponentInChildren<Animator>(), name);
                        report.actors.Add(new Item { id = name, passed = true, detail = target });
                    }
                    catch (Exception e) { report.actors.Add(new Item { id = name, detail = e.Message }); report.errors.Add(name + ": " + e.Message); }
                }

                var motions = new List<RocketboxMotion>();
                foreach (var file in provenance.files.Where(f => f.pilot).OrderBy(f => f.id))
                {
                    try
                    {
                        ConfigureMotion(file);
                        var clips = AssetDatabase.LoadAllAssetsAtPath(file.localPath).OfType<AnimationClip>().Where(c => !c.name.StartsWith("__preview")).ToArray();
                        if (clips.Length != 1 || !clips[0].humanMotion || clips[0].length <= 0f)
                            throw new InvalidOperationException("Expected one non-empty Humanoid clip, got " + clips.Length);
                        var clip = clips[0];
                        bool gait = file.mode == "gait";
                        float speed = new Vector2(clip.averageSpeed.x, clip.averageSpeed.z).magnitude;
                        if (gait && speed < 0.05f) throw new InvalidOperationException("Walking clip has no usable root translation");
                        var motion = new RocketboxMotion { id = file.id, clip = clip, locomotion = gait, authoredSpeed = speed,
                            requiredProp = file.id.Contains("cell_phone") ? "phone" : file.id.Contains("documents") ? "documents" : file.id.Contains("sit_chair") ? "chair" : "" };
                        var check = RocketboxMotionLibrary.Build(controller, motion);
                        UnityEngine.Object.DestroyImmediate(check);
                        PreviewController(motion);
                        motions.Add(motion);
                        report.motions.Add(new Item { id = file.id, passed = true, length = clip.length, speed = speed, detail = file.localPath });
                    }
                    catch (Exception e) { report.motions.Add(new Item { id = file.id, detail = e.Message }); report.errors.Add(file.id + ": " + e.Message); }
                }
                EnsureFolder("Assets/Resources/Rocketbox");
                var library = AssetDatabase.LoadAssetAtPath<RocketboxMotionLibrary>(LibraryPath);
                if (library == null) { library = ScriptableObject.CreateInstance<RocketboxMotionLibrary>(); AssetDatabase.CreateAsset(library, LibraryPath); }
                library.upstreamCommit = provenance.commit;
                library.motions = motions.ToArray();
                EditorUtility.SetDirty(library);
                AssetDatabase.SaveAssets();
                Debug.Log("[Rocketbox] " + report.createdPrefabs + " new prefabs, " + motions.Count + " motions, " + report.errors.Count + " failures");
            }
            catch (Exception e) { report.errors.Add(e.ToString()); Debug.LogException(e); }
            File.WriteAllText(Output + "/build.json", JsonUtility.ToJson(report, true));
            if (Application.isBatchMode) EditorApplication.Exit(report.errors.Count == 0 ? 0 : 1);
        }

        static void RequireHumanoid(Animator animator, string name)
        {
            if (animator == null || animator.avatar == null || !animator.avatar.isValid || !animator.avatar.isHuman)
                throw new InvalidOperationException(name + " has no valid Humanoid Avatar");
        }

        static void ConfigureBody(string path)
        {
            var importer = (ModelImporter)AssetImporter.GetAtPath(path);
            if (importer.animationType != ModelImporterAnimationType.Human || importer.avatarSetup != ModelImporterAvatarSetup.CreateFromThisModel)
            {
                importer.animationType = ModelImporterAnimationType.Human;
                importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
                // Keep the bone hierarchy: with Optimize Game Objects the facial bones tear
                // during playback (see RocketboxFaceFix).
                importer.optimizeGameObjects = false;
                importer.SaveAndReimport();
            }
        }

        static void ConfigureMotion(SourceFile file)
        {
            var importer = (ModelImporter)AssetImporter.GetAtPath(file.localPath);
            if (importer == null) throw new InvalidOperationException("Motion not imported: " + file.localPath);
            importer.animationType = ModelImporterAnimationType.Human;
            importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
            importer.importAnimation = true;
            importer.importCameras = false;
            importer.importLights = false;
            importer.optimizeGameObjects = false;
            importer.animationCompression = ModelImporterAnimationCompression.Off;
            var clips = importer.defaultClipAnimations;
            foreach (var clip in clips)
            {
                clip.name = file.id;
                clip.loopTime = !file.id.Contains("wave_");
                clip.loopPose = clip.loopTime;
                clip.keepOriginalOrientation = true;
                clip.keepOriginalPositionXZ = true;
                clip.keepOriginalPositionY = true;
                clip.lockRootRotation = true;
                clip.lockRootHeightY = true;
                clip.lockRootPositionXZ = file.mode != "gait";
            }
            importer.clipAnimations = clips;
            importer.SaveAndReimport();
        }

        static void EnsureFolder(string folder)
        {
            if (AssetDatabase.IsValidFolder(folder)) return;
            string parent = Path.GetDirectoryName(folder).Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(folder));
        }

        static AnimatorController PreviewController(RocketboxMotion motion)
        {
            const string folder = "Assets/Resources/Rocketbox/PreviewControllers";
            EnsureFolder(folder);
            string path = folder + "/" + motion.id + ".controller";
            var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(path);
            if (controller != null) return controller;
            controller = AnimatorController.CreateAnimatorControllerAtPath(path);
            var state = controller.layers[0].stateMachine.AddState("Motion");
            state.motion = motion.clip;
            controller.layers[0].stateMachine.defaultState = state;
            EditorUtility.SetDirty(controller); AssetDatabase.SaveAssets();
            return controller;
        }

        [MenuItem("SEAN/Rocketbox/Validate motion playback")]
        public static void ValidateMotions()
        {
            Directory.CreateDirectory(Output);
            var report = new MotionChecks();
            var library = AssetDatabase.LoadAssetAtPath<RocketboxMotionLibrary>(LibraryPath);
            var baseController = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
            foreach (var motion in library.motions)
            {
                var check = new MotionCheck { id = motion.id };
                var go = UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(Prefabs + "/Business_Male_01.prefab"));
                var mesh = new Mesh();
                AnimatorOverrideController aoc = null;
                try
                {
                    var animator = go.GetComponentInChildren<Animator>();
                    aoc = RocketboxMotionLibrary.Build(baseController, motion);
                    animator.runtimeAnimatorController = aoc;
                    animator.cullingMode = AnimatorCullingMode.AlwaysAnimate; animator.applyRootMotion = false;
                    animator.Rebind(); animator.Update(0f);
                    if (!animator.parameters.Select(p => p.name).OrderBy(n => n).SequenceEqual(baseController.parameters.Select(p => p.name).OrderBy(n => n)))
                        throw new InvalidOperationException("Controller parameters changed");
                    check.preservedParameters = animator.parameters.Length;
                    var overrides = new List<KeyValuePair<AnimationClip, AnimationClip>>(); aoc.GetOverrides(overrides);
                    if (overrides.Count(p => p.Value == motion.clip) != 1)
                        throw new InvalidOperationException("Motion must replace exactly one clip identity");
                    var config = new AutoTrialConfig { rocketboxMotion = motion.id, pedMotion = motion.locomotion ? "normal" : "standing", rocketboxPropsStaged = true };
                    RocketboxMotionLibrary.Validate(config, "A");
                    config.mixamoClip = "conflict";
                    bool rejected = false;
                    try { RocketboxMotionLibrary.Validate(config, "A"); } catch (InvalidOperationException) { rejected = true; }
                    if (!rejected) throw new InvalidOperationException("Conflicting animation config accepted");
                    config.mixamoClip = "";
                    if (!motion.locomotion)
                    {
                        config.pedMotion = "normal"; rejected = false;
                        try { RocketboxMotionLibrary.Validate(config, "A"); } catch (InvalidOperationException) { rejected = true; }
                        if (!rejected) throw new InvalidOperationException("Stationary action accepted on travelling actor");
                    }
                    if (!string.IsNullOrEmpty(motion.requiredProp))
                    {
                        config.pedMotion = "standing"; config.rocketboxPropsStaged = false; rejected = false;
                        try { RocketboxMotionLibrary.Validate(config, "A"); } catch (InvalidOperationException) { rejected = true; }
                        if (!rejected) throw new InvalidOperationException("Missing-prop acknowledgement accepted");
                    }
                    // Sample actual deformed mesh, not merely clip metadata or hidden bone transforms.
                    animator.runtimeAnimatorController = PreviewController(motion); animator.Rebind(); animator.Update(0f);
                    var smr = go.GetComponentInChildren<SkinnedMeshRenderer>();
                    Vector3[] first = null;
                    foreach (float phase in new[] { 0.1f, 0.35f, 0.7f })
                    {
                        animator.Play("Motion", 0, phase); animator.Update(0.001f); smr.BakeMesh(mesh);
                        var vertices = mesh.vertices;
                        if (first == null) first = vertices;
                        else for (int i = 0; i < vertices.Length; i++)
                        {
                            float delta = Vector3.Distance(first[i], vertices[i]);
                            if (float.IsNaN(delta) || float.IsInfinity(delta)) throw new InvalidOperationException("Invalid sampled geometry");
                            check.maximumVertexDelta = Mathf.Max(check.maximumVertexDelta, delta);
                        }
                    }
                    if (check.maximumVertexDelta < 0.00001f) throw new InvalidOperationException("Mesh did not animate across samples");
                    check.passed = true;
                }
                catch (Exception e) { check.error = e.Message; report.errors.Add(motion.id + ": " + e.Message); }
                finally { if (aoc != null) UnityEngine.Object.DestroyImmediate(aoc); UnityEngine.Object.DestroyImmediate(mesh); UnityEngine.Object.DestroyImmediate(go); }
                report.motions.Add(check);
            }
            File.WriteAllText(Output + "/motion-validation.json", JsonUtility.ToJson(report, true));
            Debug.Log("[Rocketbox] Playback checks: " + report.motions.Count + ", errors: " + report.errors.Count);
            if (Application.isBatchMode) EditorApplication.Exit(report.errors.Count == 0 ? 0 : 1);
        }

        [MenuItem("SEAN/Rocketbox/Render validation gallery")]
        public static void RenderGallery()
        {
            Directory.CreateDirectory(Output);
            var scene = EditorSceneManager.NewPreviewScene();
            var errors = new List<string>();
            try
            {
                var cameraGo = new GameObject("RocketboxValidationCamera"); SceneManager.MoveGameObjectToScene(cameraGo, scene);
                var camera = cameraGo.AddComponent<Camera>(); camera.scene = scene;
                camera.clearFlags = CameraClearFlags.SolidColor; camera.backgroundColor = new Color(0.20f, 0.23f, 0.27f);
                camera.transform.position = new Vector3(0, 1, 3.4f); camera.transform.LookAt(new Vector3(0, 0.9f, 0));
                camera.orthographic = true; camera.orthographicSize = 1.12f;
                var lightGo = new GameObject("Key"); SceneManager.MoveGameObjectToScene(lightGo, scene);
                var light = lightGo.AddComponent<Light>(); light.type = LightType.Directional; light.intensity = 1.3f;
                light.transform.rotation = Quaternion.Euler(35, 160, 0);
                var names = new[] { "Female_Adult_06", "Female_Adult_10", "Female_Adult_16", "Female_Child_01", "Male_Child_01", "Construction_Female_01", "Construction_Male_01", "Medical_Female_01", "Medical_Male_01", "Sports_Female_01", "Sports_Male_01", "Business_Male_01" };
                var library = AssetDatabase.LoadAssetAtPath<RocketboxMotionLibrary>(LibraryPath);
                foreach (var name in names)
                {
                    var asset = AssetDatabase.LoadAssetAtPath<GameObject>(Prefabs + "/" + name + ".prefab");
                    if (asset == null) { errors.Add("Missing " + name); continue; }
                    var go = (GameObject)PrefabUtility.InstantiatePrefab(asset, scene);
                    try
                    {
                        var animator = go.GetComponentInChildren<Animator>(); RequireHumanoid(animator, name);
                        foreach (var id in new[] { "static_m_idle_waiting_01", "static_f_wave_01", "xy_m_walk_neutral_01" })
                        {
                            var motion = library.motions.Single(m => m.id == id);
                            animator.runtimeAnimatorController = PreviewController(motion);
                            animator.applyRootMotion = false; animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                            animator.Rebind(); animator.Update(0f);
                            animator.Play("Motion", 0, 0.35f); animator.Update(0.001f);
                            foreach (var smr in go.GetComponentsInChildren<SkinnedMeshRenderer>())
                            {
                                smr.forceMatrixRecalculationPerRender = true;
                                smr.updateWhenOffscreen = true;
                                var bake = new Mesh(); smr.BakeMesh(bake); UnityEngine.Object.DestroyImmediate(bake);
                            }
                            go.transform.position = Vector3.zero;
                            var rt = new RenderTexture(384, 512, 24);
                            var tex = new Texture2D(384, 512, TextureFormat.RGB24, false);
                            var previous = RenderTexture.active;
                            try { camera.targetTexture = rt; camera.Render(); RenderTexture.active = rt; tex.ReadPixels(new Rect(0, 0, 384, 512), 0, 0); tex.Apply(); File.WriteAllBytes(Output + "/" + name + "__" + id + ".png", tex.EncodeToPNG()); }
                            finally { camera.targetTexture = null; RenderTexture.active = previous; UnityEngine.Object.DestroyImmediate(tex); UnityEngine.Object.DestroyImmediate(rt); }
                        }
                    }
                    catch (Exception e) { errors.Add(name + ": " + e.Message); }
                    finally { UnityEngine.Object.DestroyImmediate(go); }
                }
            }
            finally { EditorSceneManager.ClosePreviewScene(scene); }
            File.WriteAllLines(Output + "/gallery-errors.txt", errors);
            if (Application.isBatchMode) EditorApplication.Exit(errors.Count == 0 ? 0 : 1);
        }

        public static void ValidateActors()
        {
            var report = new MotionChecks();
            var library = AssetDatabase.LoadAssetAtPath<RocketboxMotionLibrary>(LibraryPath);
            var controller = PreviewController(library.motions.Single(m => m.id == "static_f_wave_01"));
            foreach (string path in Directory.GetFiles(Prefabs, "*.prefab").OrderBy(p => p))
            {
                var check = new MotionCheck { id = Path.GetFileNameWithoutExtension(path) };
                var go = UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(path.Replace('\\', '/')));
                var mesh = new Mesh();
                try
                {
                    var animator = go.GetComponentInChildren<Animator>(); RequireHumanoid(animator, check.id);
                    animator.runtimeAnimatorController = controller; animator.cullingMode = AnimatorCullingMode.AlwaysAnimate; animator.applyRootMotion = false;
                    animator.Rebind(); animator.Update(0f);
                    var smr = go.GetComponentInChildren<SkinnedMeshRenderer>();
                    Vector3[] first = null;
                    foreach (float phase in new[] { 0.1f, 0.35f, 0.7f })
                    {
                        animator.Play("Motion", 0, phase); animator.Update(0.001f); smr.BakeMesh(mesh);
                        var vertices = mesh.vertices;
                        if (first == null) first = vertices;
                        else for (int i = 0; i < vertices.Length; i++) check.maximumVertexDelta = Mathf.Max(check.maximumVertexDelta, Vector3.Distance(first[i], vertices[i]));
                    }
                    if (check.maximumVertexDelta < 0.00001f) throw new InvalidOperationException("Actor mesh did not animate");
                    check.passed = true;
                }
                catch (Exception e) { check.error = e.Message; report.errors.Add(check.id + ": " + e.Message); }
                finally { UnityEngine.Object.DestroyImmediate(mesh); UnityEngine.Object.DestroyImmediate(go); }
                report.motions.Add(check);
            }
            File.WriteAllText(Output + "/actor-playback-validation.json", JsonUtility.ToJson(report, true));
            if (Application.isBatchMode) EditorApplication.Exit(report.errors.Count == 0 ? 0 : 1);
        }
    }
}
