using UnityEngine;

namespace SEAN.AutoTrial
{
    /// <summary>
    /// Reaction unit test: puts the arms in an exact gesture while a reaction clip plays, because no
    /// available clip (stock Mixamo, Rocketbox, Kimodo, CMU, Bandai Namco) shows these gestures
    /// unambiguously.
    ///
    ///   CoverMouth  both palms flat over the mouth (Surprised)
    ///   StopPalm    right arm held out toward the robot, palm facing it, fingers up (Assertive)
    ///   Defend      both hands up in front of the chest, palms out, warding off (Scared's startle;
    ///               its clip brought the hands to the face and read as Surprised)
    ///
    /// Runs after the Animator (and ReactionClipOverride) each frame: a two-bone IK puts each wrist
    /// at a target placed relative to the head or shoulder in the body's own frame, then the hand
    /// is turned so its fingers and palm face the given directions (palm normal taken from the
    /// index and little finger bones, so it does not depend on the rig's bone axes). Legs, hips,
    /// spine and head keep the clip. The weight follows the clip's playback: it ramps in at the
    /// start of the clip and out at its end, so the gesture lasts exactly as long as the reaction.
    /// </summary>
    [DefaultExecutionOrder(10003)]
    public class ReactionGesturePose : MonoBehaviour
    {
        public enum Kind { CoverMouth, StopPalm, Defend }

        public Kind kind;
        // The reaction clip installed in the animator; the gesture is shown while it plays.
        public AnimationClip clip;
        public float rampInSeconds = 0.35f;
        public float rampOutSeconds = 0.5f;

        private Animator animator;

        void Start()
        {
            animator = IVI.AvatarAnimatorUtility.GetLocomotionAnimator(gameObject);
            if (animator != null && !animator.hasTransformHierarchy) { AnimatorUtility.DeoptimizeTransformHierarchy(animator.gameObject); }
            if (animator == null || clip == null) { Debug.LogError("[Gesture] no animator or clip on '" + name + "'"); enabled = false; return; }
            Debug.Log("[Gesture] " + kind + " on '" + name + "' while '" + clip.name + "' plays");
        }

        void LateUpdate()
        {
            float w = PlaybackWeight();
            if (w > 0f) { Apply(animator, kind, w); }
        }

        private float PlaybackWeight()
        {
            float w = 0f;
            for (int next = 0; next < 2; next++)
            {
                var infos = next == 0 ? animator.GetCurrentAnimatorClipInfo(0) : animator.GetNextAnimatorClipInfo(0);
                var state = next == 0 ? animator.GetCurrentAnimatorStateInfo(0) : animator.GetNextAnimatorStateInfo(0);
                foreach (var info in infos)
                {
                    if (info.clip != clip) { continue; }
                    float t = Mathf.Min(state.normalizedTime, 1f) * clip.length;
                    w = Mathf.Max(w, info.weight * Envelope(t, clip.length, rampInSeconds, rampOutSeconds));
                }
            }
            return w;
        }

        public static float Envelope(float t, float length, float rampIn, float rampOut)
        {
            return Mathf.SmoothStep(0f, 1f, t / rampIn) * Mathf.SmoothStep(0f, 1f, (length - t) / rampOut);
        }

        /// <summary>Poses the arms of an animated humanoid; weight 0 leaves the animated pose.</summary>
        public static void Apply(Animator a, Kind kind, float weight)
        {
            Vector3 f = a.transform.forward;
            f.y = 0f;
            f.Normalize();
            Vector3 u = Vector3.up;
            Vector3 r = Vector3.Cross(u, f);
            Transform head = a.GetBoneTransform(HumanBodyBones.Head);
            if (head == null) { return; }
            switch (kind)
            {
                case Kind.CoverMouth:
                {
                    // The head bone sits at the base of the skull; the mouth is in front of and a
                    // little below it. Right hand flat on the mouth, left hand over it.
                    Vector3 mouth = head.position + f * 0.10f - u * 0.02f;
                    Arm(a, true, mouth + f * 0.05f - u * 0.08f + r * 0.03f, (u - r * 0.45f).normalized, -f, (-u + r * 1.2f).normalized, weight);
                    Arm(a, false, mouth + f * 0.08f - u * 0.06f - r * 0.04f, (u + r * 0.45f).normalized, -f, (-u - r * 1.2f).normalized, weight);
                    break;
                }
                case Kind.Defend:
                {
                    for (int side = 0; side < 2; side++)
                    {
                        Vector3 out_ = side == 0 ? r : -r;
                        // Well out in front of the chest and apart, clear of the face: up near the
                        // face it still read as covering the mouth from 6-8 m.
                        Vector3 wrist = head.position + f * 0.45f - u * 0.42f + out_ * 0.24f;
                        Arm(a, side == 0, wrist, (u + f * 0.2f).normalized, f, (-u + out_ * 0.8f).normalized, weight);
                    }
                    break;
                }
                case Kind.StopPalm:
                {
                    Transform shoulder = a.GetBoneTransform(HumanBodyBones.RightUpperArm);
                    if (shoulder == null) { return; }
                    // Seen from the robot the outstretched arm is foreshortened, so the palm is held
                    // low and central, in front of the chest, where it reads as "stop" not a wave.
                    Vector3 wrist = shoulder.position + f * 0.48f - u * 0.14f - r * 0.12f;
                    Arm(a, true, wrist, (u + f * 0.1f).normalized, f, (-u + r * 0.8f).normalized, weight);
                    break;
                }
            }
        }

        private static readonly HumanBodyBones[] RightFingers =
        {
            HumanBodyBones.RightIndexProximal, HumanBodyBones.RightIndexIntermediate, HumanBodyBones.RightIndexDistal,
            HumanBodyBones.RightMiddleProximal, HumanBodyBones.RightMiddleIntermediate, HumanBodyBones.RightMiddleDistal,
            HumanBodyBones.RightRingProximal, HumanBodyBones.RightRingIntermediate, HumanBodyBones.RightRingDistal,
            HumanBodyBones.RightLittleProximal, HumanBodyBones.RightLittleIntermediate, HumanBodyBones.RightLittleDistal,
        };
        private static readonly HumanBodyBones[] LeftFingers =
        {
            HumanBodyBones.LeftIndexProximal, HumanBodyBones.LeftIndexIntermediate, HumanBodyBones.LeftIndexDistal,
            HumanBodyBones.LeftMiddleProximal, HumanBodyBones.LeftMiddleIntermediate, HumanBodyBones.LeftMiddleDistal,
            HumanBodyBones.LeftRingProximal, HumanBodyBones.LeftRingIntermediate, HumanBodyBones.LeftRingDistal,
            HumanBodyBones.LeftLittleProximal, HumanBodyBones.LeftLittleIntermediate, HumanBodyBones.LeftLittleDistal,
        };

        /// <summary>Bends each joint of the four fingers by degrees toward the palm (a grip).</summary>
        public static void CurlFingers(Animator a, bool right, Vector3 palm, float degrees)
        {
            var bones = right ? RightFingers : LeftFingers;
            for (int i = 0; i < bones.Length; i++)
            {
                Transform bone = a.GetBoneTransform(bones[i]);
                if (bone == null) { continue; }
                // The segment runs to the next joint (or, for a fingertip, keeps the joint before's direction).
                Transform next = i % 3 < 2 ? a.GetBoneTransform(bones[i + 1]) : null;
                Vector3 dir = next != null ? next.position - bone.position
                    : (bone.parent != null ? bone.position - bone.parent.position : Vector3.zero);
                if (dir.sqrMagnitude < 1e-8f) { continue; }
                Vector3 bent = Vector3.RotateTowards(dir, palm * dir.magnitude, degrees * Mathf.Deg2Rad, 0f);
                bone.rotation = Quaternion.FromToRotation(dir, bent) * bone.rotation;
            }
        }

        // Two-bone IK on one arm: wrist to target with the elbow bent toward pole, then the hand
        // turned so its fingers point along finger and its palm faces palm. Blended by weight.
        public static void Arm(Animator a, bool right, Vector3 target, Vector3 finger, Vector3 palm, Vector3 pole, float weight)
        {
            Transform up = a.GetBoneTransform(right ? HumanBodyBones.RightUpperArm : HumanBodyBones.LeftUpperArm);
            Transform lo = a.GetBoneTransform(right ? HumanBodyBones.RightLowerArm : HumanBodyBones.LeftLowerArm);
            Transform hand = a.GetBoneTransform(right ? HumanBodyBones.RightHand : HumanBodyBones.LeftHand);
            Transform index = a.GetBoneTransform(right ? HumanBodyBones.RightIndexProximal : HumanBodyBones.LeftIndexProximal);
            Transform little = a.GetBoneTransform(right ? HumanBodyBones.RightLittleProximal : HumanBodyBones.LeftLittleProximal);
            Transform middle = a.GetBoneTransform(right ? HumanBodyBones.RightMiddleProximal : HumanBodyBones.LeftMiddleProximal);
            if (up == null || lo == null || hand == null) { return; }
            Quaternion up0 = up.localRotation, lo0 = lo.localRotation, hand0 = hand.localRotation;

            Vector3 s = up.position;
            float la = Vector3.Distance(s, lo.position), lb = Vector3.Distance(lo.position, hand.position);
            Vector3 toT = target - s;
            Vector3 dir = toT.normalized;
            float d = Mathf.Clamp(toT.magnitude, Mathf.Abs(la - lb) + 1e-3f, (la + lb) * 0.999f);
            float x = (la * la - lb * lb + d * d) / (2f * d);
            float h = Mathf.Sqrt(Mathf.Max(0f, la * la - x * x));
            Vector3 bend = Vector3.ProjectOnPlane(pole, dir).normalized;
            Vector3 elbow = s + dir * x + bend * h;
            up.rotation = Quaternion.FromToRotation(lo.position - s, elbow - s) * up.rotation;
            lo.rotation = Quaternion.FromToRotation(hand.position - lo.position, s + dir * d - lo.position) * lo.rotation;

            if (index != null && little != null && middle != null)
            {
                Vector3 curFinger = middle.position - hand.position;
                Vector3 across = little.position - index.position;
                Vector3 curPalm = right ? Vector3.Cross(across, curFinger) : -Vector3.Cross(across, curFinger);
                hand.rotation = Quaternion.LookRotation(finger, palm) * Quaternion.Inverse(Quaternion.LookRotation(curFinger, curPalm)) * hand.rotation;
            }

            up.localRotation = Quaternion.Slerp(up0, up.localRotation, weight);
            lo.localRotation = Quaternion.Slerp(lo0, lo.localRotation, weight);
            hand.localRotation = Quaternion.Slerp(hand0, hand.localRotation, weight);
        }
    }
}
