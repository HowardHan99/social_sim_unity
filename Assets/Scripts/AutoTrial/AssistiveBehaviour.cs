using System.Collections;
using UnityEngine;

namespace SEAN.AutoTrial
{
    /// <summary>
    /// Special populations for the hospital scenes (--extra-ped assist=MODE[,rider=APPEARANCE]). Props are
    /// built from primitives at runtime (no colliders); hands are posed after the Animator each frame with
    /// ReactionGesturePose's two-bone IK, as in StrollerBehaviour.
    ///   bed            a porter pushes a hospital bed from its head end (two hands on the head bar)
    ///   wheelchair     an attendant pushes a wheelchair (two hands on the push handles); rider= seats a
    ///                  second avatar in it (sit-idle animator)
    ///   ivpole         a patient walks with a rolling IV drip stand, right hand on the pole
    ///   crutches       a patient on two forearm crutches (tips planted ahead and out, hands on the grips,
    ///                  the crutches swing with the gait)
    ///   wheelchair_user  the pedestrian sits in a wheelchair (sit-idle animator) and drives it with both
    ///                  hands on the push rims, a stroke cycle tied to the travel speed
    /// The walker's root is still placed by ScriptedWalker; the walk cycle (legs) is replaced by sitting for
    /// wheelchair_user only.
    /// </summary>
    [DefaultExecutionOrder(10003)]
    public class AssistiveBehaviour : MonoBehaviour
    {
        public string mode = "bed";
        public string rider = "";
        private const string SitController = "Animators/SitIdle";

        private Animator animator, riderAnim;
        private Transform prop, handle, seat, riderRoot, crutchL, crutchR;
        private bool ready;
        private Vector3 lastPos;
        private float phase, speed, groundY;

        private static Material Mat(Color c, float smooth)
        {
            var m = new Material(Shader.Find("Standard")) { color = c };
            m.SetFloat("_Glossiness", smooth);
            return m;
        }

        // part in the prop's frame: x right, y up, z forward (Unity convention), size = scale
        private static Transform Part(Transform g, PrimitiveType t, Vector3 c, Vector3 size, Material m, Vector3 euler = default(Vector3), string name = "part")
        {
            var p = GameObject.CreatePrimitive(t);
            p.name = name;
            Destroy(p.GetComponent<Collider>());
            p.transform.SetParent(g, false);
            p.transform.localPosition = c;
            p.transform.localRotation = Quaternion.Euler(euler);
            p.transform.localScale = size;
            p.GetComponent<Renderer>().sharedMaterial = m;
            return p.transform;
        }

        private IEnumerator Start()
        {
            yield return null;
            yield return null;
            animator = IVI.AvatarAnimatorUtility.GetLocomotionAnimator(gameObject);
            if (animator == null || animator.avatar == null || !animator.avatar.isHuman)
            {
                Debug.LogError("[Assist] no humanoid animator on '" + name + "'");
                yield break;
            }
            if (!animator.hasTransformHierarchy) { AnimatorUtility.DeoptimizeTransformHierarchy(animator.gameObject); }
            var root = new GameObject("Assist_" + mode).transform;
            prop = root;
            switch (mode)
            {
                case "bed": BuildBed(root); break;
                case "wheelchair": case "wheelchair_user": BuildWheelchair(root); break;
                case "ivpole": BuildIvPole(root); break;
                case "crutches": crutchL = BuildCrutch("CrutchL"); crutchR = BuildCrutch("CrutchR"); break;
                default: Debug.LogError("[Assist] unknown mode " + mode); yield break;
            }
            if (mode == "wheelchair_user") { CacheRest(animator); }
            if (mode == "wheelchair" && !string.IsNullOrEmpty(rider)) { SpawnRider(); }
            lastPos = transform.position;
            groundY = transform.position.y;
            ready = true;
            Debug.Log("[Assist] '" + name + "' mode=" + mode + (string.IsNullOrEmpty(rider) ? "" : " rider=" + rider));
        }

        private static void Sit(Animator a)
        {
            var ctl = Resources.Load<RuntimeAnimatorController>(SitController);
            if (ctl == null) { Debug.LogError("[Assist] missing Resources/" + SitController); return; }
            a.runtimeAnimatorController = ctl;
            a.applyRootMotion = false;
        }

        private void SpawnRider()
        {
            string res = "Prefabs/Rocketbox/" + string.Join("_", System.Array.ConvertAll(rider.Split('_'), s => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s.Substring(1)));
            var asset = Resources.Load<GameObject>(res);
            if (asset == null) { Debug.LogError("[Assist] rider not found: " + res); return; }
            var go = Instantiate(asset);
            go.name = "Rider_" + rider;
            foreach (var c in go.GetComponentsInChildren<Collider>(true)) { Destroy(c); }
            foreach (var rb in go.GetComponentsInChildren<Rigidbody>(true)) { Destroy(rb); }
            foreach (var mb in go.GetComponentsInChildren<MonoBehaviour>(true)) { mb.enabled = false; }
            riderRoot = go.transform;
            riderAnim = go.GetComponentInChildren<Animator>();
            if (riderAnim != null)
            {
                if (!riderAnim.hasTransformHierarchy) { AnimatorUtility.DeoptimizeTransformHierarchy(riderAnim.gameObject); }
                Sit(riderAnim);
                riderAnim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            }
        }

        private void BuildBed(Transform g)
        {
            var frame = Mat(new Color(0.82f, 0.83f, 0.85f), 0.5f);
            var mattress = Mat(new Color(0.30f, 0.55f, 0.62f), 0.3f);
            var sheet = Mat(new Color(0.95f, 0.95f, 0.96f), 0.2f);
            var dark = Mat(new Color(0.15f, 0.15f, 0.16f), 0.5f);
            // origin = head-end push bar centre on the ground; bed extends forward (+z)
            float L = 2.05f;
            Part(g, PrimitiveType.Cube, new Vector3(0f, 0.55f, 0.1f + L * 0.5f), new Vector3(0.92f, 0.1f, L), frame);
            Part(g, PrimitiveType.Cube, new Vector3(0f, 0.67f, 0.1f + L * 0.5f), new Vector3(0.86f, 0.14f, L - 0.1f), mattress);
            Part(g, PrimitiveType.Cube, new Vector3(0f, 0.75f, 0.1f + L * 0.6f), new Vector3(0.88f, 0.03f, L * 0.7f), sheet);
            Part(g, PrimitiveType.Cube, new Vector3(0f, 0.77f, 0.1f + L * 0.68f), new Vector3(0.9f, 0.03f, L * 0.55f), Mat(new Color(0.35f, 0.52f, 0.72f), 0.2f));
            Part(g, PrimitiveType.Cube, new Vector3(0f, 0.78f, 0.35f), new Vector3(0.6f, 0.1f, 0.35f), sheet);
            Part(g, PrimitiveType.Cube, new Vector3(0f, 0.75f, 0.1f), new Vector3(0.92f, 0.5f, 0.05f), frame);
            Part(g, PrimitiveType.Cube, new Vector3(0f, 0.63f, 0.1f + L), new Vector3(0.92f, 0.2f, 0.04f), Mat(new Color(0.55f, 0.62f, 0.7f), 0.4f));
            handle = Part(g, PrimitiveType.Cylinder, new Vector3(0f, 0.98f, 0.04f), new Vector3(0.035f, 0.42f, 0.035f), Mat(new Color(0.7f, 0.72f, 0.75f), 0.8f), new Vector3(0f, 0f, 90f), "Handle");
            for (int k = -1; k <= 1; k += 2)
            {
                Part(g, PrimitiveType.Cube, new Vector3(k * 0.46f, 0.9f, 0.1f + L * 0.45f), new Vector3(0.03f, 0.2f, L * 0.4f), frame);
                for (int j = 0; j < 2; j++)
                {
                    float z = 0.2f + j * (L - 0.2f);
                    Part(g, PrimitiveType.Cube, new Vector3(k * 0.38f, 0.3f, z), new Vector3(0.05f, 0.45f, 0.05f), frame);
                    Part(g, PrimitiveType.Cylinder, new Vector3(k * 0.38f, 0.06f, z), new Vector3(0.11f, 0.02f, 0.11f), dark, new Vector3(0f, 0f, 90f));
                }
            }
        }

        private void BuildWheelchair(Transform g)
        {
            var frame = Mat(new Color(0.12f, 0.13f, 0.14f), 0.6f);
            var chrome = Mat(new Color(0.78f, 0.79f, 0.8f), 0.85f);
            var fabric = Mat(new Color(0.10f, 0.18f, 0.32f), 0.2f);
            // origin = seat centre projected on the ground; forward +z
            seat = Part(g, PrimitiveType.Cube, new Vector3(0f, 0.5f, 0f), new Vector3(0.44f, 0.05f, 0.45f), fabric, default, "Seat");
            Part(g, PrimitiveType.Cube, new Vector3(0f, 0.75f, -0.23f), new Vector3(0.42f, 0.45f, 0.04f), fabric);
            for (int k = -1; k <= 1; k += 2)
            {
                Part(g, PrimitiveType.Cylinder, new Vector3(k * 0.29f, 0.3f, -0.08f), new Vector3(0.6f, 0.015f, 0.6f), frame, new Vector3(0f, 0f, 90f), k < 0 ? "WheelL" : "WheelR");
                Part(g, PrimitiveType.Cylinder, new Vector3(k * 0.31f, 0.3f, -0.08f), new Vector3(0.52f, 0.01f, 0.52f), chrome, new Vector3(0f, 0f, 90f));
                Part(g, PrimitiveType.Cylinder, new Vector3(k * 0.2f, 0.07f, 0.28f), new Vector3(0.13f, 0.02f, 0.13f), frame, new Vector3(0f, 0f, 90f));
                Part(g, PrimitiveType.Cube, new Vector3(k * 0.24f, 0.65f, 0f), new Vector3(0.04f, 0.03f, 0.4f), frame);
                Part(g, PrimitiveType.Cube, new Vector3(k * 0.2f, 0.95f, -0.3f), new Vector3(0.03f, 0.03f, 0.12f), frame);
                Part(g, PrimitiveType.Cube, new Vector3(k * 0.12f, 0.25f, 0.3f), new Vector3(0.03f, 0.35f, 0.03f), chrome);
                Part(g, PrimitiveType.Cube, new Vector3(k * 0.12f, 0.08f, 0.33f), new Vector3(0.1f, 0.02f, 0.12f), frame);
            }
            handle = new GameObject("Handle").transform;
            handle.SetParent(g, false);
            handle.localPosition = new Vector3(0f, 0.95f, -0.36f);
        }

        private void BuildIvPole(Transform g)
        {
            var steel = Mat(new Color(0.78f, 0.79f, 0.8f), 0.85f);
            Part(g, PrimitiveType.Cylinder, new Vector3(0f, 0.95f, 0f), new Vector3(0.025f, 0.9f, 0.025f), steel);
            for (int k = 0; k < 5; k++)
            {
                float a = k * 72f * Mathf.Deg2Rad;
                Part(g, PrimitiveType.Cube, new Vector3(Mathf.Sin(a) * 0.14f, 0.05f, Mathf.Cos(a) * 0.14f), new Vector3(0.03f, 0.02f, 0.28f), steel, new Vector3(0f, k * 72f, 0f));
            }
            Part(g, PrimitiveType.Cube, new Vector3(0f, 1.82f, 0f), new Vector3(0.3f, 0.015f, 0.015f), steel);
            Part(g, PrimitiveType.Cube, new Vector3(0.1f, 1.66f, 0f), new Vector3(0.1f, 0.2f, 0.04f), Mat(new Color(0.85f, 0.92f, 0.95f), 0.9f));
            handle = new GameObject("Handle").transform;
            handle.SetParent(g, false);
            handle.localPosition = new Vector3(0f, 0.98f, 0f);
        }

        private Transform BuildCrutch(string nm)
        {
            var g = new GameObject(nm).transform;
            var alu = Mat(new Color(0.55f, 0.6f, 0.68f), 0.75f);
            var grip = Mat(new Color(0.08f, 0.08f, 0.09f), 0.3f);
            // local: +y along the crutch from the tip (origin) up; grip at 0.78, cuff at 1.0
            Part(g, PrimitiveType.Cylinder, new Vector3(0f, 0.5f, 0f), new Vector3(0.025f, 0.5f, 0.025f), alu);
            Part(g, PrimitiveType.Cylinder, new Vector3(0f, 0.02f, 0f), new Vector3(0.04f, 0.02f, 0.04f), grip);
            Part(g, PrimitiveType.Cube, new Vector3(0f, 0.78f, 0.05f), new Vector3(0.03f, 0.03f, 0.12f), grip);
            Part(g, PrimitiveType.Cube, new Vector3(0f, 1.0f, -0.02f), new Vector3(0.08f, 0.06f, 0.03f), grip);
            return g;
        }

        void LateUpdate()
        {
            if (!ready) { return; }
            Vector3 f = transform.forward; f.y = 0f; f.Normalize();
            Vector3 u = Vector3.up;
            Vector3 r = Vector3.Cross(u, f);
            Vector3 p = transform.position;
            Vector3 ground = new Vector3(p.x, p.y, p.z);
            float dt = Mathf.Max(Time.deltaTime, 1e-4f);
            Vector3 d = p - lastPos; d.y = 0f;
            speed = Mathf.Lerp(speed, d.magnitude / dt, 0.2f);
            lastPos = p;
            Quaternion rot = Quaternion.LookRotation(f, u);

            switch (mode)
            {
                case "bed":
                {
                    // head bar 0.5 m ahead of the root
                    prop.SetPositionAndRotation(ground + f * 0.5f, rot);
                    Vector3 bar = handle.position;
                    TwoHands(bar, 0.22f, f, u, r);
                    break;
                }
                case "wheelchair":
                {
                    // push handles 0.45 m ahead, the chair beyond them
                    prop.SetPositionAndRotation(ground + f * (0.45f + 0.36f), rot);
                    TwoHands(handle.position, 0.2f, f, u, r);
                    if (riderRoot != null && riderAnim != null)
                    {
                        riderRoot.rotation = rot;
                        Upright(riderAnim, f, 5f);
                        // seat the rider: hips onto the seat cushion
                        Transform hips = riderAnim.GetBoneTransform(HumanBodyBones.Hips);
                        Vector3 want = seat.position + u * 0.09f - f * 0.03f;
                        riderRoot.position += want - hips.position;
                    }
                    break;
                }
                case "ivpole":
                {
                    // the stand rolls beside the right hip, a little ahead
                    prop.SetPositionAndRotation(ground + r * 0.27f + f * 0.2f, rot);
                    Vector3 grip = handle.position;
                    ReactionGesturePose.Arm(animator, true, grip - r * 0.03f, u, -r, (-u + r * 0.4f - f * 0.3f).normalized, 1f);
                    ReactionGesturePose.CurlFingers(animator, true, -r, 70f);
                    break;
                }
                case "crutches":
                {
                    // planted ahead and out, swinging slightly with the gait; hands on the grips
                    phase += speed * dt * 1.6f;
                    float sw = Mathf.Sin(phase) * 0.12f;
                    for (int s = 0; s < 2; s++)
                    {
                        bool right = s == 0;
                        Vector3 o = right ? r : -r;
                        Transform c = right ? crutchR : crutchL;
                        Vector3 tip = ground + f * (0.32f + sw) + o * 0.32f;
                        Transform fore = animator.GetBoneTransform(right ? HumanBodyBones.RightLowerArm : HumanBodyBones.LeftLowerArm);
                        Vector3 top = fore != null ? fore.position + o * 0.02f : ground + u * 1.0f + o * 0.25f;
                        Vector3 axis = (top - tip).normalized;
                        c.SetPositionAndRotation(tip, Quaternion.LookRotation(Vector3.ProjectOnPlane(f, axis).normalized, axis));
                        Vector3 gp = tip + axis * 0.78f + c.forward * 0.06f;
                        ReactionGesturePose.Arm(animator, right, gp, c.forward, -o, (-f + o * 0.5f).normalized, 1f);
                        ReactionGesturePose.CurlFingers(animator, right, -o, 70f);
                    }
                    break;
                }
                case "wheelchair_user":
                {
                    // procedural wheelchair sitting pose (replaces the walk cycle): rest-pose trunk upright with
                    // a slight forward lean, head level; thighs forward, knees 90 deg, shins vertical, feet on
                    // the footrests. The hips joint sits 9 cm above the 0.5 m seat, 10 cm behind its centre.
                    // push stroke, about one push per second: grab the rim behind the top, drive it forward
                    // over ~100 deg with the trunk leaning into the push, release in front and swing the
                    // hands back above and outside the rim
                    phase += (0.75f + 0.4f * Mathf.Min(speed, 1.2f)) * dt;
                    float cyc = Mathf.Repeat(phase, 1f);
                    const float drive = 0.5f;
                    float dk = cyc < drive ? cyc / drive : (cyc - drive) / (1f - drive);
                    float ease = dk * dk * (3f - 2f * dk);
                    // angle from straight back (0) over the top (90) to straight ahead (180)
                    float ang = cyc < drive ? Mathf.Lerp(50f, 150f, ease) : Mathf.Lerp(150f, 50f, ease);
                    float lift = cyc < drive ? 0f : Mathf.Sin(dk * Mathf.PI) * 0.12f;
                    float lean = cyc < drive ? 5f + 14f * Mathf.Sin(dk * Mathf.PI) : 5f;
                    Vector3 groundP = new Vector3(p.x, groundY, p.z);
                    prop.SetPositionAndRotation(groundP + f * 0.1f, rot);
                    SeatedPose(f, u, r, groundP + u * 0.59f, lean);
                    for (int s = 0; s < 2; s++)
                    {
                        bool right = s == 0;
                        Vector3 o = right ? r : -r;
                        Vector3 hub = prop.position + u * 0.3f - f * 0.08f + o * 0.33f;
                        float a = ang * Mathf.Deg2Rad;
                        Vector3 rim = hub + (-f * Mathf.Cos(a) + u * Mathf.Sin(a)) * (0.27f + lift) + o * (0.02f + lift * 0.5f);
                        ReactionGesturePose.Arm(animator, right, rim, (-u * 0.3f + f).normalized, -o, (-f + o * 0.6f).normalized, 1f);
                        ReactionGesturePose.CurlFingers(animator, right, -o, 55f);
                    }
                    break;
                }
            }
        }

        private readonly System.Collections.Generic.Dictionary<string, Quaternion> rest = new System.Collections.Generic.Dictionary<string, Quaternion>();

        private static readonly HumanBodyBones[] RestBones =
        {
            HumanBodyBones.Spine, HumanBodyBones.Chest, HumanBodyBones.UpperChest, HumanBodyBones.Neck, HumanBodyBones.Head,
            HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot, HumanBodyBones.LeftToes,
            HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot, HumanBodyBones.RightToes,
        };

        /// <summary>Rest (bind) local rotations from the avatar description: upright trunk, level head, straight legs.</summary>
        private void CacheRest(Animator a)
        {
            rest.Clear();
            foreach (var sb in a.avatar.humanDescription.skeleton)
            {
                if (!rest.ContainsKey(sb.name)) { rest[sb.name] = sb.rotation; }
            }
        }

        private Quaternion RestLocal(Transform t) { return rest.TryGetValue(t.name, out var q) ? q : t.localRotation; }

        private Quaternion RestWorld(Transform t)
        {
            if (t == null || t == animator.transform) { return animator.transform.rotation; }
            return RestWorld(t.parent) * RestLocal(t);
        }

        private static void Aim(Transform bone, Transform child, Vector3 dir)
        {
            if (bone == null || child == null) { return; }
            bone.rotation = Quaternion.FromToRotation(child.position - bone.position, dir) * bone.rotation;
        }

        private void SeatedPose(Vector3 f, Vector3 u, Vector3 r, Vector3 hipsAt, float lean)
        {
            Transform hips = animator.GetBoneTransform(HumanBodyBones.Hips);
            hips.rotation = Quaternion.AngleAxis(lean, r) * RestWorld(hips);
            hips.position = hipsAt;
            foreach (var b in RestBones)
            {
                Transform t = animator.GetBoneTransform(b);
                if (t != null) { t.localRotation = RestLocal(t); }
            }
            for (int s = 0; s < 2; s++)
            {
                bool right = s == 0;
                Vector3 o = right ? r : -r;
                Transform up = animator.GetBoneTransform(right ? HumanBodyBones.RightUpperLeg : HumanBodyBones.LeftUpperLeg);
                Transform lo = animator.GetBoneTransform(right ? HumanBodyBones.RightLowerLeg : HumanBodyBones.LeftLowerLeg);
                Transform ft = animator.GetBoneTransform(right ? HumanBodyBones.RightFoot : HumanBodyBones.LeftFoot);
                Aim(up, lo, (f - u * 0.06f + o * 0.07f).normalized);
                Aim(lo, ft, (-u + f * 0.08f).normalized);
            }
        }

        /// <summary>The sit-idle clip slumps forward (MVN desk sitting): straighten the spine so the trunk leans
        /// only lean degrees forward of vertical, head kept level.</summary>
        private static void Upright(Animator a, Vector3 f, float lean)
        {
            Transform spine = a.GetBoneTransform(HumanBodyBones.Spine), neck = a.GetBoneTransform(HumanBodyBones.Neck), head = a.GetBoneTransform(HumanBodyBones.Head);
            if (spine == null || neck == null) { return; }
            Quaternion headW = head != null ? head.rotation : Quaternion.identity;
            Vector3 cur = neck.position - spine.position;
            Vector3 want = Quaternion.AngleAxis(lean, Vector3.Cross(Vector3.up, f)) * Vector3.up;
            spine.rotation = Quaternion.FromToRotation(cur, want) * spine.rotation;
            if (head != null) { head.rotation = headW; }
        }

        private void TwoHands(Vector3 bar, float half, Vector3 f, Vector3 u, Vector3 r)
        {
            for (int side = 0; side < 2; side++)
            {
                bool right = side == 0;
                Vector3 o = right ? r : -r;
                Vector3 wrist = bar + o * half - f * 0.07f + u * 0.03f;
                Vector3 finger = (f - u * 0.5f).normalized;
                Vector3 palm = (-u + f * 0.2f).normalized;
                ReactionGesturePose.Arm(animator, right, wrist, finger, palm, (-u + o * 0.5f - f * 0.3f).normalized, 1f);
                ReactionGesturePose.CurlFingers(animator, right, palm, 60f);
            }
        }

        void OnDestroy()
        {
            if (prop != null) { Destroy(prop.gameObject); }
            if (crutchL != null) { Destroy(crutchL.gameObject); }
            if (crutchR != null) { Destroy(crutchR.gameObject); }
            if (riderRoot != null) { Destroy(riderRoot.gameObject); }
        }
    }
}
