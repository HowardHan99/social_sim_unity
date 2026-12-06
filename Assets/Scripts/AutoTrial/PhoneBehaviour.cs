using System.Collections;
using UnityEngine;

namespace SEAN.AutoTrial
{
    /// <summary>
    /// Reaction unit test (--phone texting|photo): the same pedestrian holding a phone in both hands.
    ///
    ///   texting  walks with the phone in front of the chest, screen to the face, head down, and
    ///            never reacts to the robot
    ///   photo    walks texting; at reactionMeters it stops, turns to the robot, raises the phone to
    ///            eye level with its back to the robot and holds it there, lowers it, turns back and
    ///            walks on texting
    ///
    /// The arms are posed with ReactionGesturePose's two-bone IK after the Animator each frame, the
    /// hands either side of the phone, while the legs, hips and spine keep the walk cycle, so the
    /// same locomotion and trajectory serve every reaction. The phone itself is placed between the
    /// hands each frame. (Rocketbox's texting clip held a tiny phone at the side with the other hand
    /// on the hip, and the Kimodo photo clip hid the phone behind the hands.)
    /// </summary>
    [DefaultExecutionOrder(10002)]
    public class PhoneBehaviour : MonoBehaviour
    {
        private const string PhonePath = "Assets/Resources/Prefabs/Community-informed Model/Phone User/Apple iphone 12 pro max.fbx";
        private const float PhoneLength = 0.16f, TurnDegPerSec = 120f;

        public bool photo;
        public float reactionMeters = 6.5f;
        public float raiseSeconds = 0.6f;
        public float holdSeconds = 2.5f;
        public float lowerSeconds = 0.6f;
        // >= 0: ReactionDirector drives the raise (and the stop and turn) itself; photo's own
        // distance-triggered sequence is skipped.
        [System.NonSerialized] public float externalRaise = -1f;

        private Animator animator;
        private Transform phone;
        private Scenario.Agents.PedestrianModulator modulator;
        private bool ready;

        private enum Phase { Texting, Turning, Photo, Resume }
        private Phase phase = Phase.Texting;
        private float phaseStart;
        private Quaternion walkRot, faceRot;

        private IEnumerator Start()
        {
            yield return null;
            yield return null;
            animator = IVI.AvatarAnimatorUtility.GetLocomotionAnimator(gameObject);
            modulator = GetComponent<Scenario.Agents.PedestrianModulator>();
            if (animator == null || animator.avatar == null || !animator.avatar.isHuman)
            {
                Debug.LogError("[Phone] no humanoid animator on '" + name + "'");
                yield break;
            }
            // Rocketbox imports with Optimize GameObjects: no bone Transforms to pose. Deoptimise
            // the spawned clone (memory only, as S89ContactIK does).
            if (!animator.hasTransformHierarchy) { AnimatorUtility.DeoptimizeTransformHierarchy(animator.gameObject); }
            GameObject asset = null;
#if UNITY_EDITOR
            asset = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(PhonePath);
#endif
            if (asset == null) { Debug.LogError("[Phone] missing phone model " + PhonePath); yield break; }
            phone = CreatePhone(asset, transform);
            ready = true;
            Debug.Log("[Phone] " + (photo ? "photo" : "texting") + " on '" + name + "'");
        }

        /// <summary>
        /// The phone model wrapped so that the wrapper's origin is the phone's centre, its up axis
        /// the phone's long side and its forward axis the screen normal, PhoneLength long.
        /// </summary>
        public static Transform CreatePhone(GameObject asset, Transform parent)
        {
            var holder = new GameObject("Phone").transform;
            holder.SetParent(parent, false);
            var model = Object.Instantiate(asset, holder, false).transform;
            foreach (var c in model.GetComponentsInChildren<Collider>(true))
            {
                if (Application.isPlaying) { Object.Destroy(c); } else { Object.DestroyImmediate(c); }
            }
            model.localPosition = Vector3.zero;
            model.localRotation = Quaternion.identity;
            model.localScale = Vector3.one;
            holder.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            holder.localScale = Vector3.one;
            var renderers = model.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0) { return holder; }
            Bounds b = renderers[0].bounds;
            foreach (var r in renderers) { b.Encapsulate(r.bounds); }
            // Axis-aligned with the unrotated model: longest extent = long side, shortest = thickness.
            Vector3 e = b.size;
            int longAxis = e.x >= e.y && e.x >= e.z ? 0 : (e.y >= e.z ? 1 : 2);
            int thinAxis = e.x <= e.y && e.x <= e.z ? 0 : (e.y <= e.z ? 1 : 2);
            Vector3 up = Vector3.zero, fwd = Vector3.zero;
            up[longAxis] = 1f;
            fwd[thinAxis] = 1f;
            float s = PhoneLength / e[longAxis];
            model.localRotation = Quaternion.Inverse(Quaternion.LookRotation(fwd, up));
            model.localScale = Vector3.one * s;
            model.localPosition = -(model.localRotation * (b.center * s));
            return holder;
        }

        /// <summary>
        /// Poses both arms holding the phone: raise 0 = texting at the chest with the head down,
        /// 1 = held up at eye level, back of the phone forward, as for taking a photo.
        /// </summary>
        public static void Pose(Animator a, float raise, Transform phone)
        {
            Vector3 f = a.transform.forward;
            f.y = 0f;
            f.Normalize();
            Vector3 u = Vector3.up;
            Vector3 r = Vector3.Cross(u, f);
            Transform head = a.GetBoneTransform(HumanBodyBones.Head);
            Transform neck = a.GetBoneTransform(HumanBodyBones.Neck);
            if (head == null) { return; }
            // Looking down at the phone while texting.
            float pitch = 30f * (1f - raise);
            if (neck != null) { neck.rotation = Quaternion.AngleAxis(pitch * 0.5f, r) * neck.rotation; }
            head.rotation = Quaternion.AngleAxis(pitch * 0.5f, r) * head.rotation;

            Vector3 eyes = head.position + f * 0.09f + u * 0.07f;
            Vector3 low = head.position + f * 0.30f - u * 0.40f;
            // A little below the eyes and elbows bent, so the face stays visible above the phone.
            Vector3 high = eyes + f * 0.30f - u * 0.11f;
            Vector3 centre = Vector3.Lerp(low, high, raise);
            // Screen normal: toward the eyes when texting, straight back at the face for the photo.
            Vector3 normal = Vector3.Slerp((eyes - low).normalized, -f, raise).normalized;
            Vector3 phoneUp = Vector3.ProjectOnPlane(u, normal).normalized;
            if (phone != null) { phone.SetPositionAndRotation(centre, Quaternion.LookRotation(normal, phoneUp)); }

            // A hand at each long edge, wrist just below the phone and behind it, palm turned in to
            // the phone's back and edge, fingers curled round the edge.
            for (int side = 0; side < 2; side++)
            {
                bool right = side == 0;
                Vector3 out_ = right ? r : -r;
                Vector3 wrist = centre + out_ * 0.06f - phoneUp * 0.10f - normal * 0.025f;
                Vector3 finger = (phoneUp - out_ * 0.25f).normalized;
                Vector3 palm = (normal * 0.45f - out_ * 0.9f).normalized;
                ReactionGesturePose.Arm(a, right, wrist, finger, palm, (-u + out_ * 0.6f).normalized, 1f);
                ReactionGesturePose.CurlFingers(a, right, palm, 35f);
            }
        }

        void LateUpdate()
        {
            if (!ready) { return; }
            float raise = 0f;
            if (externalRaise >= 0f) { raise = externalRaise; }
            else if (photo)
            {
                StepPhoto();
                if (phase == Phase.Photo)
                {
                    float t = Time.time - phaseStart;
                    raise = t < raiseSeconds + holdSeconds
                        ? Mathf.SmoothStep(0f, 1f, t / raiseSeconds)
                        : 1f - Mathf.SmoothStep(0f, 1f, (t - raiseSeconds - holdSeconds) / lowerSeconds);
                }
            }
            Pose(animator, raise, phone);
        }

        private void StepPhoto()
        {
            if (SEAN.instance == null) { return; }
            Vector3 toRobot = SEAN.instance.robot.position - transform.position;
            toRobot.y = 0f;
            switch (phase)
            {
                case Phase.Texting:
                    if (toRobot.magnitude <= reactionMeters && phaseStart == 0f)
                    {
                        walkRot = transform.rotation;
                        faceRot = toRobot.sqrMagnitude > 1e-4f ? Quaternion.LookRotation(toRobot, Vector3.up) : walkRot;
                        phase = Phase.Turning;
                        phaseStart = Time.time;
                        Debug.Log("[Phone] stopping to photograph the robot at " + toRobot.magnitude.ToString("F2") + " m");
                    }
                    break;
                case Phase.Turning:
                    Hold(true);
                    transform.rotation = Quaternion.RotateTowards(transform.rotation, faceRot, TurnDegPerSec * Time.deltaTime);
                    if (Quaternion.Angle(transform.rotation, faceRot) < 1f) { phase = Phase.Photo; phaseStart = Time.time; }
                    break;
                case Phase.Photo:
                    Hold(true);
                    transform.rotation = faceRot;
                    if (Time.time - phaseStart >= raiseSeconds + holdSeconds + lowerSeconds) { phase = Phase.Resume; phaseStart = Time.time; }
                    break;
                case Phase.Resume:
                    transform.rotation = Quaternion.RotateTowards(transform.rotation, walkRot, TurnDegPerSec * Time.deltaTime);
                    bool done = Quaternion.Angle(transform.rotation, walkRot) < 1f;
                    Hold(!done);
                    // phaseStart stays non-zero, so the photo is taken once.
                    if (done) { phase = Phase.Texting; }
                    break;
            }
        }

        // The modulator's hold zeroes velocity and steering; Idling stands the walk cycle down.
        private void Hold(bool on)
        {
            if (modulator != null) { modulator.inspectorHold = on; }
            if (on) { animator.SetBool("Idling", true); }
        }
    }
}
