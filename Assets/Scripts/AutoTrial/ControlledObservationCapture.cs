using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using UnityEngine;

namespace SEAN.AutoTrial
{
    [Serializable]
    public sealed class ControlledObservationSettings
    {
        public bool enabled;
        public float startDelaySeconds = 2f;
        public float decisionTimeSeconds = 6f;
        public float historySeconds = 5f;
        public string sourceHistoryPath = "";
        // Explicit intervention: reuse this actor's ROOT, let its Animator run locally.
        // Camera/robot cannot be excluded. Such actors do NOT claim identical body pose.
        public string[] rootOnlyActorIds = new string[0];
    }

    [Serializable] public sealed class ObservationPose
    {
        public string path, name;
        public bool active;
        public Vector3 position, scale;
        public Quaternion rotation;
    }
    [Serializable] public sealed class ObservationAnimation
    {
        public string path, controller, controllerFingerprint;
        public int[] states;
        public float[] times, weights;
        public bool transitioning;
        public List<ObservationParameter> parameters = new List<ObservationParameter>();
    }
    [Serializable] public sealed class ObservationParameter
    {
        public string name;
        public int type;
        public float floatValue;
        public int intValue;
        public bool boolValue;
    }
    [Serializable] public sealed class ObservationActor
    {
        public string id;
        public bool active;
        public Vector3 position, scale;
        public Quaternion rotation;
        public List<ObservationPose> poses = new List<ObservationPose>();
        // Only optimized rigs need Animator evaluation: exposed rigs use recorded poses.
        public List<ObservationAnimation> optimizedAnimations = new List<ObservationAnimation>();
    }
    [Serializable] public sealed class ObservationFrame
    {
        public float time;
        public float[] projection;
        public List<ObservationActor> actors = new List<ObservationActor>();
    }
    [Serializable] public sealed class ObservationHistory
    {
        public int schemaVersion = 1;
        public string unityVersion, sceneName;
        public int requestedFps;
        public float decisionTimeSeconds, historySeconds;
        public string sourceHistorySha256 = "";
        public string[] rootOnlyActorIds = new string[0];
        public List<ObservationFrame> frames = new List<ObservationFrame>();
    }

    /// <summary>
    /// Separate, opt-in recorder/replayer. Record uses actual live timestamps. Replay renders
    /// the exact saved samples (not a second physics run), and reads back transforms for QA.
    /// Neither distance nor future closest-approach events select the observation window.
    /// The legacy TrialController remains untouched when this mode is disabled.
    /// </summary>
    public sealed class ControlledObservationCapture : MonoBehaviour
    {
        private AutoTrialConfig config;
        private Camera cameraSource;
        private readonly Dictionary<string, Transform> actors = new Dictionary<string, Transform>();
        private readonly Dictionary<Behaviour, bool> disabled = new Dictionary<Behaviour, bool>();
        private readonly Dictionary<Animator, float> animationSpeeds = new Dictionary<Animator, float>();
        private ObservationHistory output;
        private HashSet<string> rootOnly;
        private RenderTexture target;
        private Texture2D pixels;
        private StreamWriter timestamps;

        public static void Begin(GameObject host, AutoTrialConfig config, Transform robot,
            Camera camera, Transform person, List<Transform> extras)
        {
            var capture = host.AddComponent<ControlledObservationCapture>();
            capture.config = config;
            capture.cameraSource = camera;
            capture.actors.Add("robot", robot);
            capture.actors.Add("camera", camera.transform);
            capture.actors.Add("person_01", person);
            for (int i = 0; i < extras.Count; ++i)
                capture.actors.Add("person_" + (i + 2).ToString("D2"), extras[i]);
            capture.StartCoroutine(capture.Run());
        }

        private IEnumerator Run()
        {
            Exception failure = null;
            try { Prepare(); } catch (Exception e) { failure = e; }
            if (failure != null) { Fail(failure); yield break; }
            // Fixed warmup, measured from this capture's readiness, never from encounter distance.
            float ready = Time.time;
            while (Time.time - ready < config.controlledObservation.startDelaySeconds) yield return null;
            IEnumerator operation = Capture();
            while (true)
            {
                bool more = false;
                try { more = operation.MoveNext(); } catch (Exception e) { failure = e; }
                if (failure != null) { Fail(failure); yield break; }
                if (!more) break;
                yield return operation.Current;
            }
            Cleanup();
            Exit(0);
        }

        private void Prepare()
        {
            var s = config.controlledObservation;
            if (!Finite(s.decisionTimeSeconds) || s.decisionTimeSeconds <= 0 ||
                !Finite(s.historySeconds) || s.historySeconds <= 0 || s.historySeconds > s.decisionTimeSeconds ||
                !Finite(s.startDelaySeconds) || s.startDelaySeconds < 0 || config.fps < 1 || config.fps > 120)
                throw new ArgumentException("Invalid controlled observation times/fps.");
            rootOnly = new HashSet<string>(s.rootOnlyActorIds ?? new string[0]);
            foreach (string id in rootOnly)
                if (!actors.ContainsKey(id) || id == "robot" || id == "camera")
                    throw new ArgumentException("rootOnlyActorIds must name existing people: " + id);
            foreach (var actor in actors)
                if (!actor.Value) throw new ArgumentException("Missing actor: " + actor.Key);
            output = new ObservationHistory { decisionTimeSeconds = s.decisionTimeSeconds,
                historySeconds = s.historySeconds, rootOnlyActorIds = s.rootOnlyActorIds ?? new string[0],
                unityVersion = Application.unityVersion, sceneName = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name,
                requestedFps = config.fps };
            Directory.CreateDirectory(Path.Combine(config.outDir, "controlled_raw"));
            target = new RenderTexture(TrialController.CaptureWidth, TrialController.CaptureHeight, 24);
            pixels = new Texture2D(TrialController.CaptureWidth, TrialController.CaptureHeight, TextureFormat.RGB24, false);
            timestamps = new StreamWriter(Path.Combine(config.outDir, "controlled_frames.csv"));
            timestamps.WriteLine("frame_idx,time,image");
        }

        private IEnumerator Capture()
        {
            string source = config.controlledObservation.sourceHistoryPath;
            if (!string.IsNullOrEmpty(source))
            {
                byte[] bytes = File.ReadAllBytes(source);
                ObservationHistory history = JsonUtility.FromJson<ObservationHistory>(System.Text.Encoding.UTF8.GetString(bytes));
                ValidateHistory(history);
                using (var sha = SHA256.Create())
                    output.sourceHistorySha256 = BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
                DisableLiveWriters();
                // Wall-clock ROS time is irrelevant during playback: render only saved instants.
                foreach (var frame in history.frames)
                {
                    Apply(frame);
                    Save(frame.time);
                    yield return null;
                }
            }
            else
            {
                float origin = Time.time, next = 0f, interval = 1f / config.fps;
                while (true)
                {
                    float elapsed = Time.time - origin;
                    if (elapsed > config.controlledObservation.decisionTimeSeconds) break;
                    if (elapsed >= next)
                    {
                        Save(elapsed);
                        next = elapsed + interval;
                    }
                    yield return null;
                }
            }
            if (output.frames.Count < 2) throw new InvalidOperationException("Insufficient history samples.");
            File.WriteAllText(Path.Combine(config.outDir, "controlled_history.json"), JsonUtility.ToJson(output, true));
        }

        private void ValidateHistory(ObservationHistory history)
        {
            if (history == null || history.schemaVersion != 1 || history.frames == null || history.frames.Count < 2 ||
                history.decisionTimeSeconds != output.decisionTimeSeconds || history.historySeconds != output.historySeconds)
                throw new ArgumentException("Reference history schema/window differs from requested observation.");
            float previous = -1;
            foreach (var frame in history.frames)
            {
                if (!Finite(frame.time) || frame.time < 0 || frame.time <= previous || frame.time > output.decisionTimeSeconds ||
                    frame.projection == null || frame.projection.Length != 16 || frame.actors.Count != actors.Count)
                    throw new ArgumentException("Invalid reference timestamps/projection/actor count.");
                previous = frame.time;
                foreach (float value in frame.projection)
                    if (!Finite(value)) throw new ArgumentException("Nonfinite camera projection.");
                var ids = new HashSet<string>();
                foreach (var actor in frame.actors)
                {
                    if (!ids.Add(actor.id) || !actors.ContainsKey(actor.id)) throw new ArgumentException("Reference actor IDs differ.");
                    ValidatePose(actor.position, actor.rotation, actor.scale);
                    if (rootOnly.Contains(actor.id)) continue;
                    Transform root = actors[actor.id];
                    if (root.GetComponentsInChildren<Transform>(true).Length != actor.poses.Count + 1)
                        throw new ArgumentException("Hierarchy differs for " + actor.id + "; declare a root-only intervention if intended.");
                    var paths = new HashSet<string>();
                    foreach (var pose in actor.poses)
                    {
                        ValidatePose(pose.position, pose.rotation, pose.scale);
                        if (!paths.Add(pose.path) || Resolve(root, pose.path).name != pose.name)
                            throw new ArgumentException("Hierarchy paths/names differ: " + actor.id);
                    }
                    foreach (var animation in actor.optimizedAnimations)
                    {
                        Animator a = Resolve(root, animation.path).GetComponent<Animator>();
                        if (!a || a.hasTransformHierarchy || animation.transitioning ||
                            !a.runtimeAnimatorController || a.runtimeAnimatorController.name != animation.controller ||
                            string.IsNullOrEmpty(animation.controllerFingerprint) || ControllerFingerprint(a) != animation.controllerFingerprint ||
                            animation.states.Length != a.layerCount || animation.times.Length != a.layerCount || animation.weights.Length != a.layerCount)
                            throw new ArgumentException("Optimized Animator mismatch/transition cannot be replayed exactly: " + actor.id);
                        for (int layer = 0; layer < a.layerCount; ++layer)
                            if (!a.HasState(layer, animation.states[layer]) || !Finite(animation.times[layer]) || !Finite(animation.weights[layer]))
                                throw new ArgumentException("Animator state differs: " + actor.id);
                        foreach (var parameter in animation.parameters)
                        {
                            bool found = false;
                            foreach (var actual in a.parameters)
                                found |= actual.name == parameter.name && (int)actual.type == parameter.type;
                            if (!found || !Finite(parameter.floatValue)) throw new ArgumentException("Animator parameter differs: " + actor.id);
                        }
                    }
                }
            }
        }

        private void DisableLiveWriters()
        {
            foreach (var c in FindObjectsOfType<Control.ControlSubscriber>()) Disable(c);
            foreach (var t in FindObjectsOfType<Tasks.Base>()) Disable(t);
            foreach (var s in FindObjectsOfType<PovCameraSmoother>()) Disable(s);
            foreach (var item in actors)
            {
                foreach (var b in item.Value.GetComponentsInChildren<MonoBehaviour>(true))
                    if (b != this && !(b is TrialController)) Disable(b);
                foreach (var a in item.Value.GetComponentsInChildren<Animator>(true))
                {
                    if (rootOnly.Contains(item.Key)) { a.applyRootMotion = false; continue; }
                    if (a.hasTransformHierarchy) Disable(a);
                    else { animationSpeeds[a] = a.speed; a.speed = 0; }
                }
                foreach (var rb in item.Value.GetComponentsInChildren<Rigidbody>(true)) rb.isKinematic = true;
                foreach (var body in item.Value.GetComponentsInChildren<ArticulationBody>(true))
                    if (body.isRoot) body.immovable = true;
            }
        }

        private void Disable(Behaviour b)
        {
            if (disabled.ContainsKey(b)) return;
            disabled.Add(b, b.enabled);
            // Disabling a MonoBehaviour alone does not stop already-running coroutines.
            var script = b as MonoBehaviour;
            if (script != null) script.StopAllCoroutines();
            b.enabled = false;
        }

        private void Apply(ObservationFrame frame)
        {
            foreach (var actor in frame.actors)
            {
                Transform root = actors[actor.id];
                root.gameObject.SetActive(actor.active);
                if (!rootOnly.Contains(actor.id))
                    foreach (var pose in actor.poses) Resolve(root, pose.path).gameObject.SetActive(pose.active);
                if (!rootOnly.Contains(actor.id))
                    foreach (var animation in actor.optimizedAnimations)
                    {
                        Animator a = Resolve(root, animation.path).GetComponent<Animator>();
                        foreach (var p in animation.parameters)
                        {
                            if (p.type == (int)AnimatorControllerParameterType.Float) a.SetFloat(p.name, p.floatValue);
                            else if (p.type == (int)AnimatorControllerParameterType.Int) a.SetInteger(p.name, p.intValue);
                            else if (p.type == (int)AnimatorControllerParameterType.Bool) a.SetBool(p.name, p.boolValue);
                        }
                        for (int layer = 0; layer < animation.states.Length; ++layer)
                        { a.SetLayerWeight(layer, animation.weights[layer]); a.Play(animation.states[layer], layer, animation.times[layer]); }
                        a.Update(0);
                    }
                root.SetPositionAndRotation(actor.position, actor.rotation); root.localScale = actor.scale;
                if (!rootOnly.Contains(actor.id))
                    foreach (var pose in actor.poses)
                    {
                        Transform t = Resolve(root, pose.path);
                        t.localPosition = pose.position; t.localRotation = pose.rotation; t.localScale = pose.scale;
                    }
                foreach (var body in root.GetComponentsInChildren<ArticulationBody>(true))
                    if (body.isRoot) body.TeleportRoot(body.transform.position, body.transform.rotation);
            }
            Matrix4x4 projection = new Matrix4x4();
            for (int i = 0; i < 16; ++i) projection[i] = frame.projection[i];
            cameraSource.projectionMatrix = projection;
        }

        private void Save(float time)
        {
            var frame = new ObservationFrame { time = time, projection = new float[16] };
            for (int i = 0; i < 16; ++i) frame.projection[i] = cameraSource.projectionMatrix[i];
            foreach (var item in actors)
            {
                Transform root = item.Value;
                var actor = new ObservationActor { id = item.Key, active = root.gameObject.activeSelf,
                    position = root.position, rotation = root.rotation, scale = root.localScale };
                foreach (var t in root.GetComponentsInChildren<Transform>(true))
                    if (t != root) actor.poses.Add(new ObservationPose { path = PathOf(root, t), name = t.name,
                        active = t.gameObject.activeSelf, position = t.localPosition, rotation = t.localRotation, scale = t.localScale });
                foreach (var a in root.GetComponentsInChildren<Animator>(true))
                    if (!a.hasTransformHierarchy)
                    {
                        var animation = new ObservationAnimation { path = PathOf(root, a.transform),
                            controller = a.runtimeAnimatorController ? a.runtimeAnimatorController.name : "",
                            controllerFingerprint = ControllerFingerprint(a),
                            states = new int[a.layerCount], times = new float[a.layerCount], weights = new float[a.layerCount],
                            transitioning = false };
                        for (int layer = 0; layer < a.layerCount; ++layer)
                        {
                            var state = a.GetCurrentAnimatorStateInfo(layer);
                            animation.states[layer] = state.fullPathHash; animation.times[layer] = state.normalizedTime;
                            animation.weights[layer] = a.GetLayerWeight(layer);
                            animation.transitioning |= a.IsInTransition(layer);
                        }
                        foreach (var p in a.parameters)
                        {
                            if (p.type == AnimatorControllerParameterType.Trigger) continue;
                            var parameter = new ObservationParameter { name = p.name, type = (int)p.type };
                            if (p.type == AnimatorControllerParameterType.Float) parameter.floatValue = a.GetFloat(p.name);
                            else if (p.type == AnimatorControllerParameterType.Int) parameter.intValue = a.GetInteger(p.name);
                            else if (p.type == AnimatorControllerParameterType.Bool) parameter.boolValue = a.GetBool(p.name);
                            animation.parameters.Add(parameter);
                        }
                        actor.optimizedAnimations.Add(animation);
                    }
                frame.actors.Add(actor);
            }
            // Read-back states above, not a copy of requested playback states: enables pair QA.
            int index = output.frames.Count;
            RenderTexture oldTarget = cameraSource.targetTexture, oldActive = RenderTexture.active;
            try
            {
                cameraSource.targetTexture = target; cameraSource.Render(); RenderTexture.active = target;
                pixels.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0); pixels.Apply();
                string name = "frame_" + index.ToString("D5") + ".jpg";
                File.WriteAllBytes(Path.Combine(config.outDir, "controlled_raw", name), pixels.EncodeToJPG(config.jpgQuality));
                timestamps.WriteLine(index + "," + time.ToString("R", CultureInfo.InvariantCulture) + ",controlled_raw/" + name);
                output.frames.Add(frame);
            }
            finally { cameraSource.targetTexture = oldTarget; RenderTexture.active = oldActive; }
        }

        private static bool Finite(float value) { return !float.IsNaN(value) && !float.IsInfinity(value); }
        private static string ControllerFingerprint(Animator animator)
        {
            if (!animator.runtimeAnimatorController) return "";
#if UNITY_EDITOR
            string path = UnityEditor.AssetDatabase.GetAssetPath(animator.runtimeAnimatorController);
            if (!string.IsNullOrEmpty(path)) return UnityEditor.AssetDatabase.GetAssetDependencyHash(path).ToString();
            // Existing gait adapters can build override controllers at runtime. Fingerprint
            // their asset-backed base and effective clip mapping, not transient instance IDs.
            var overrides = animator.runtimeAnimatorController as AnimatorOverrideController;
            if (overrides == null) return "";
            string basePath = UnityEditor.AssetDatabase.GetAssetPath(overrides.runtimeAnimatorController);
            if (string.IsNullOrEmpty(basePath)) return "";
            var clips = new List<KeyValuePair<AnimationClip, AnimationClip>>();
            overrides.GetOverrides(clips);
            var entries = new List<string>();
            foreach (var pair in clips)
            {
                AnimationClip value = pair.Value ? pair.Value : pair.Key;
                string keyPath = UnityEditor.AssetDatabase.GetAssetPath(pair.Key);
                string valuePath = UnityEditor.AssetDatabase.GetAssetPath(value);
                if (string.IsNullOrEmpty(keyPath) || string.IsNullOrEmpty(valuePath)) return "";
                entries.Add(keyPath + ":" + pair.Key.name + "=" + valuePath + ":" + value.name + ":" +
                    UnityEditor.AssetDatabase.GetAssetDependencyHash(valuePath));
            }
            entries.Sort(StringComparer.Ordinal);
            string text = UnityEditor.AssetDatabase.GetAssetDependencyHash(basePath) + "\n" + string.Join("\n", entries.ToArray());
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(text))).Replace("-", "").ToLowerInvariant();
#else
            return ""; // Record allowed; strict optimized replay rejects an absent fingerprint.
#endif
        }
        private static void ValidatePose(Vector3 p, Quaternion q, Vector3 s)
        {
            if (!Finite(p.x) || !Finite(p.y) || !Finite(p.z) || !Finite(q.x) || !Finite(q.y) || !Finite(q.z) || !Finite(q.w) ||
                !Finite(s.x) || !Finite(s.y) || !Finite(s.z) || q.x*q.x + q.y*q.y + q.z*q.z + q.w*q.w < 1e-12f)
                throw new ArgumentException("Invalid/nonfinite reference pose.");
        }
        private static string PathOf(Transform root, Transform child)
        {
            var indices = new List<string>();
            while (child != root) { indices.Add(child.GetSiblingIndex().ToString()); child = child.parent; }
            indices.Reverse(); return string.Join("/", indices.ToArray());
        }
        private static Transform Resolve(Transform root, string path)
        {
            if (path == "") return root;
            foreach (string part in path.Split('/')) root = root.GetChild(int.Parse(part, CultureInfo.InvariantCulture));
            return root;
        }
        private void Cleanup()
        {
            if (timestamps != null) { timestamps.Dispose(); timestamps = null; }
            if (target != null) { target.Release(); Destroy(target); target = null; }
            if (pixels != null) { Destroy(pixels); pixels = null; }
            foreach (var entry in disabled) if (entry.Key) entry.Key.enabled = entry.Value;
            foreach (var entry in animationSpeeds) if (entry.Key) entry.Key.speed = entry.Value;
        }
        private void Fail(Exception e) { Debug.LogError("[ControlledObservation] " + e); Cleanup(); Exit(2); }
        private void OnDestroy() { Cleanup(); }
        private static void Exit(int code)
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.Exit(code);
#else
            Application.Quit(code);
#endif
        }
    }
}
