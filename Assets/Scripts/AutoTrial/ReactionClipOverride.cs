using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using PersonalityType = SEAN.Scenario.Agents.PedestrianModulator.PersonalityType;

namespace SEAN.AutoTrial
{
    /// <summary>
    /// Reaction unit test (--reaction-clips): swaps the stock Mixamo reaction gestures for the
    /// reaction clips in Resources (Kimodo clips baked by KimodoReactionClipBaker, and the Mixamo
    /// startle), with ReactionGesturePose posing the arms on top.
    ///
    ///   Surprised  SurprisedReaction clip (Pointing_towards, read as pointing) -> startle with both
    ///              hands over the mouth.
    ///              PedestrianModulator already freezes the pedestrian and turns it to the robot
    ///              while that state plays.
    ///   Assertive  AssertiveGesture clip (point_backwards, small at 3.5 m) -> arm held out toward
    ///              the robot. The straight-line guardian stops at 5 m instead of 3.5 m and holds
    ///              for the new clip's length. With blockPath the pedestrian first steps across
    ///              onto the robot's line, so it stands in the robot's way while it gestures, and
    ///              steps back to its own line once the robot is within blockReleaseMeters.
    ///   Scared     no stock clip at all -- the flee alone reads as yielding. With scaredFlinch the
    ///              AssertiveGesture state (never used by Scared) carries a startle clip, fired
    ///              once at the scared trigger distance while the pedestrian is held facing the
    ///              robot; it then turns away and the flee follows.
    ///
    /// Same (name, length) clip identity and AnimatorOverrideController composition as
    /// S79GaitOverrideBuilder.ApplySurpriseOverride.
    /// </summary>
    [DefaultExecutionOrder(10000)]
    public class ReactionClipOverride : MonoBehaviour
    {
        // The stock Mixamo startle (CustomAnimations/Surprised.fbx), copied into Resources; the
        // hands-over-mouth comes from ReactionGesturePose.
        public const string SurprisedResource = "react_surprised_startle";
        public const string AssertiveResource = "kimodo_react_assertive";
        public const string ScaredResource = "kimodo_react_scared";
        // AssertiveGesture's stock clip identity (S83 dump: point_backwards.fbx).
        private const float AssertiveClipLength = 3.6f;
        private const float AssertiveStopMeters = 5f;
        private const float TurnAwaySeconds = 0.6f;

        public PersonalityType personality;
        public bool scaredFlinch = true;
        public float scaredTriggerMeters = 4.5f;
        // > 0: robot distance at which Surprised reacts and Assertive stops (instead of 4 m / 5 m),
        // so every reaction is under way before the robot starts its avoidance.
        public float reactionMeters;
        public bool blockPath = true;
        public float blockStepAheadMeters = 1.5f;   // starts this much before the stop
        public float blockStepSeconds = 1.2f;
        public float blockReleaseMeters = 2.5f;

        private Animator animator;
        private AnimationClip installed;
        private bool flinched;
        private float holdUntil = -1f;
        private Quaternion holdRot;
        private Quaternion awayRot;
        private Scenario.Agents.PedestrianModulator modulator;
        private enum Block { Walking, StepIn, Blocking, StepOut, Done }
        private Block block = Block.Walking;
        private float blockStart, blockLateral, blockFrom, blockTo;
        private Vector3 blockPerp;

        private IEnumerator Start()
        {
            // Let any gait install (S41 defers one frame) settle before composing onto it.
            yield return null;
            yield return null;
            string resource; float sourceLength;
            switch (personality)
            {
                case PersonalityType.Surprised:
                    resource = SurprisedResource; sourceLength = S79GaitOverrideBuilder.SurprisedClipLength; break;
                case PersonalityType.Assertive:
                    resource = AssertiveResource; sourceLength = AssertiveClipLength; break;
                case PersonalityType.Scared:
                    if (!scaredFlinch) { yield break; }
                    resource = ScaredResource; sourceLength = AssertiveClipLength; break;
                default:
                    yield break;
            }
            animator = IVI.AvatarAnimatorUtility.GetLocomotionAnimator(gameObject);
            var clip = Resources.Load<AnimationClip>(resource);
            if (animator == null || animator.runtimeAnimatorController == null || clip == null)
            {
                Debug.LogError("[ReactionClips] cannot install '" + resource + "' (animator="
                    + (animator != null) + " clip=" + (clip != null) + ") -- stock gesture stays.");
                yield break;
            }
            var current = animator.runtimeAnimatorController;
            var aoc = current as AnimatorOverrideController ?? new AnimatorOverrideController(current);
            var pairs = new List<KeyValuePair<AnimationClip, AnimationClip>>(aoc.overridesCount);
            aoc.GetOverrides(pairs);
            string how;
            var source = S79GaitOverrideBuilder.FindClipByNameAndLength(pairs, S79GaitOverrideBuilder.SurprisedClipName, sourceLength, out how);
            if (source == null) { yield break; }
            aoc[source] = clip;
            if (aoc != current) { animator.runtimeAnimatorController = aoc; }
            installed = clip;
            // The clips alone never showed these gestures clearly; pose the arms exactly on top.
            var gesture = gameObject.AddComponent<ReactionGesturePose>();
            gesture.kind = personality == PersonalityType.Surprised ? ReactionGesturePose.Kind.CoverMouth
                : personality == PersonalityType.Assertive ? ReactionGesturePose.Kind.StopPalm
                : ReactionGesturePose.Kind.Defend;
            gesture.clip = clip;

            if (personality == PersonalityType.Assertive)
            {
                var guardian = GetComponent<S32AssertiveStraightLineGuardian>();
                if (guardian != null)
                {
                    guardian.gestureHoldSeconds = clip.length;
                    // At the stock 3.5 m stop the low POV camera already crops the raised hand and
                    // head; 5 m keeps the whole gesture in frame.
                    guardian.emergencyStopDistanceMeters = reactionMeters > 0f ? reactionMeters : AssertiveStopMeters;
                }
            }
            if (personality == PersonalityType.Surprised && reactionMeters > 0f)
            {
                var mod = GetComponent<Scenario.Agents.PedestrianModulator>();
                if (mod != null) { mod.surpriseRadius = reactionMeters; }
            }
            Debug.Log("[ReactionClips] " + personality + ": " + how + " -> '" + clip.name + "' len "
                + clip.length.ToString("F2") + "s");
        }

        void LateUpdate()
        {
            if (installed == null || SEAN.instance == null) { return; }
            if (personality == PersonalityType.Assertive) { if (blockPath) { BlockPath(); } return; }
            if (personality != PersonalityType.Scared) { return; }
            Vector3 robot = SEAN.instance.robot.position;
            if (!flinched && Util.Geometry.GroundPlaneDist(robot, transform.position) <= scaredTriggerMeters)
            {
                flinched = true;
                animator.SetTrigger("AssertiveGesture");
                holdUntil = Time.time + installed.length;
                modulator = GetComponent<Scenario.Agents.PedestrianModulator>();
                Vector3 toRobot = robot - transform.position;
                toRobot.y = 0f;
                holdRot = toRobot.sqrMagnitude > 1e-4f ? Quaternion.LookRotation(toRobot, Vector3.up) : transform.rotation;
                awayRot = holdRot * Quaternion.Euler(0f, 180f, 0f);
                Debug.Log("[ReactionClips] scared startle at " + Util.Geometry.GroundPlaneDist(robot, transform.position).ToString("F2") + " m");
            }
            // The modulator's own hold (zero velocity, no steering, no root motion) keeps the
            // pedestrian still, facing the robot, while the startle plays. Released facing the
            // robot, the flee velocity would point straight behind it (Forward about -1.5, a
            // backwards walk while it turns round), so it stays held a little longer and turns in
            // place to face away first. The hold also stops the agent writing the gait
            // parameters, so Idling is set here to stand rather than keep its walking value.
            bool holding = Time.time < holdUntil + TurnAwaySeconds;
            if (modulator != null) { modulator.inspectorHold = holding; }
            if (holding) { animator.SetBool("Idling", true); }
            if (Time.time < holdUntil) { transform.rotation = holdRot; }
            else if (holding)
            {
                transform.rotation = Quaternion.RotateTowards(transform.rotation, awayRot,
                    180f / TurnAwaySeconds * Time.deltaTime * 1.2f);
            }
        }

        // Runs after S32AssertiveStraightLineGuardian has placed the pedestrian on its own line
        // this frame (execution order 9999 vs 10000) and adds the step across on top of it.
        private void BlockPath()
        {
            Vector3 robot = SEAN.instance.robot.position;
            Vector3 toRobot = robot - transform.position;
            toRobot.y = 0f;
            float stop = reactionMeters > 0f ? reactionMeters : AssertiveStopMeters;
            switch (block)
            {
                case Block.Walking:
                    if (toRobot.magnitude > stop + blockStepAheadMeters) { return; }
                    Vector3 fwd = transform.forward;
                    fwd.y = 0f;
                    blockPerp = Vector3.Cross(Vector3.up, fwd.normalized);
                    blockFrom = 0f;
                    blockTo = Vector3.Dot(toRobot, blockPerp);   // the robot's line, sideways
                    block = Block.StepIn;
                    blockStart = Time.time;
                    Debug.Log("[ReactionClips] blocking: stepping " + blockTo.ToString("F2") + " m across at "
                        + toRobot.magnitude.ToString("F2") + " m");
                    break;
                case Block.Blocking:
                    if (toRobot.magnitude <= blockReleaseMeters)
                    {
                        block = Block.StepOut;
                        blockStart = Time.time;
                        blockFrom = blockLateral;
                        blockTo = 0f;
                        Debug.Log("[ReactionClips] blocking: stepping back at " + toRobot.magnitude.ToString("F2") + " m");
                    }
                    break;
            }
            if (block == Block.StepIn || block == Block.StepOut)
            {
                float u = Mathf.Clamp01((Time.time - blockStart) / blockStepSeconds);
                float prev = blockLateral;
                blockLateral = Mathf.Lerp(blockFrom, blockTo, Mathf.SmoothStep(0f, 1f, u));
                if (block == Block.StepIn && Time.deltaTime > 0f)
                {
                    // Walking diagonally across: turn the body toward the step, at most ~35 deg.
                    float sideSpeed = (blockLateral - prev) / Time.deltaTime;
                    float yaw = Mathf.Clamp(Mathf.Atan2(sideSpeed, 0.8f) * Mathf.Rad2Deg, -35f, 35f);
                    transform.rotation = Quaternion.AngleAxis(Vector3.Dot(Vector3.up, Vector3.Cross(transform.forward, blockPerp)) >= 0f ? yaw : -yaw, Vector3.up) * transform.rotation;
                }
                if (u >= 1f) { block = block == Block.StepIn ? Block.Blocking : Block.Done; }
            }
            transform.position += blockPerp * blockLateral;
            // Planted in the robot's way: once the gesture is over the guardian holds the position
            // but the agent would keep walking on the spot, so stand it down until it steps back.
            bool planted = block == Block.Blocking || block == Block.StepOut;
            if (modulator == null) { modulator = GetComponent<Scenario.Agents.PedestrianModulator>(); }
            if (modulator != null) { modulator.inspectorHold = planted; }
            if (planted) { animator.SetBool("Idling", true); }
        }
    }
}
