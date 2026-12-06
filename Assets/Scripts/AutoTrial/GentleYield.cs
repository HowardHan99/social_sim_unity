using UnityEngine;

namespace SEAN.AutoTrial
{
    /// <summary>
    /// Reaction unit test (--gentle-yield, the "yield" stimulus): step aside and wait. Noticing the
    /// robot early, the pedestrian eases off its pace and curves to its own side of the path, then
    /// stops there and stands facing the robot until it has gone by, and walks on. Stopping is what
    /// makes the give-way visible from the robot: a give-way that kept walking (Scared's flee, or this
    /// with no stop) moves only ~0.4 m aside on the sidewalk and read as not reacting at all, and
    /// turning side-on while stopped read the same as a veer.
    ///
    ///   WALK     own behaviour (and the approach line hold) until the robot is within triggerMeters
    ///   EASE     speed smoothsteps to slowFactor x cruise and the lateral target to the room
    ///            available (sideways raycast to the corridor walls, capped at maxLateralMeters)
    ///            over easeSeconds; the velocity itself changes at most `accel` m/s^2
    ///   PASS     robot within passStartMeters ahead: come to a stop at the edge and turn to face
    ///            the robot at sideTurnDegPerSec, and wave it through ("after you": the arm on the
    ///            open side held out low toward the free path, palm up). Standing at the edge alone
    ///            read as someone merely standing there.
    ///   RECOVER  robot passEndMeters behind: turn back and return to cruise over easeSeconds
    ///
    /// The pace goes through PedestrianModulator (IPedestrianVelocityOverride; the velocity is along
    /// the line, so the walk cycle slows with it). The sideways curve is placed directly in
    /// LateUpdate, body turned along the curve: a sideways velocity is not reliably walked the way
    /// it points (the gentle_open_r1 trial asked for -z and drifted 1.4 m toward +z, across the
    /// robot's line). The approach line hold and S35's line correction are switched off at the
    /// trigger.
    /// </summary>
    [DefaultExecutionOrder(10001)]
    public class GentleYield : MonoBehaviour, IPedestrianVelocityOverride
    {
        public float triggerMeters = 9f;
        public float slowFactor = 0.55f;
        public float easeSeconds = 3f;
        public float maxLateralMeters = 1.2f;
        public float accel = 0.5f;
        public float turnDegPerSec = 30f;
        public float passStartMeters = 5.5f;
        public float passEndMeters = 1.0f;
        // Stopped and facing the robot before its decision point (~5 m), so these are brisk.
        public float stopDecel = 1.5f;
        public float sideTurnDegPerSec = 150f;
        public float gestureRampSeconds = 0.6f;

        private enum Phase { Walk, Ease, Pass, Recover }
        private Phase phase = Phase.Walk;
        private Scenario.Agents.PedestrianModulator modulator;
        private Animator animator;
        private Vector3 lineDir, side, origin, velocity;
        private float cruise, room, phaseStart, slowAtRecover, lateral, gesture;

        public bool IsControllingDestination { get { return false; } }

        void Awake()
        {
            modulator = GetComponent<Scenario.Agents.PedestrianModulator>();
            if (modulator == null) { enabled = false; return; }
            modulator.velocityOverride = this;
        }

        void Start()
        {
            animator = IVI.AvatarAnimatorUtility.GetLocomotionAnimator(gameObject);
            if (animator != null && !animator.hasTransformHierarchy) { AnimatorUtility.DeoptimizeTransformHierarchy(animator.gameObject); }
        }

        public bool TryModulate(Vector3 socialForceVelocity, Scenario.Agents.Base self,
                                Scenario.Robot robot, out Vector3 result)
        {
            result = socialForceVelocity;
            Vector3 p = transform.position;
            Vector3 toRobot = robot.position - p;
            toRobot.y = 0f;
            if (phase == Phase.Walk)
            {
                if (toRobot.magnitude > triggerMeters) { return false; }
                Begin(socialForceVelocity, toRobot);
            }
            float ahead = Vector3.Dot(toRobot, lineDir);
            if (phase == Phase.Ease && ahead < passStartMeters)
            {
                phase = Phase.Pass;
                Debug.Log("[GentleYield] stopping side-on, robot " + toRobot.magnitude.ToString("F2") + " m");
            }
            if (phase == Phase.Pass && ahead < -passEndMeters)
            {
                slowAtRecover = 0f;
                phase = Phase.Recover;
                phaseStart = Time.time;
                Debug.Log("[GentleYield] robot passed, walking on");
            }
            if (phase == Phase.Pass)
            {
                velocity = Vector3.MoveTowards(velocity, Vector3.zero, stopDecel * Time.deltaTime);
                result = velocity;
                return true;
            }
            float pace = phase == Phase.Ease
                ? Mathf.Lerp(1f, slowFactor, Ease())
                : Mathf.Lerp(slowAtRecover, 1f, Ease());
            velocity = Vector3.MoveTowards(velocity, lineDir * (cruise * pace), accel * Time.deltaTime);
            result = velocity;
            return true;
        }

        private void Begin(Vector3 socialForceVelocity, Vector3 toRobot)
        {
            // The approach line hold still faces the body exactly along the line here; the social
            // force velocity is already bent ~12 deg by the robot, which over 9 m outweighs the
            // 0.8 m pass offset when choosing the side.
            Vector3 flat = new Vector3(socialForceVelocity.x, 0f, socialForceVelocity.z);
            lineDir = new Vector3(transform.forward.x, 0f, transform.forward.z).normalized;
            cruise = Mathf.Max(flat.magnitude, 0.5f);
            velocity = lineDir * cruise;
            Vector3 perp = Vector3.Cross(Vector3.up, lineDir);
            // Give way to whichever side of the robot the pedestrian is already on.
            side = Vector3.Dot(-toRobot, perp) >= 0f ? perp : -perp;
            origin = transform.position;
            room = Mathf.Min(maxLateralMeters, SideRoom());
            phase = Phase.Ease;
            phaseStart = Time.time;
            var line = GetComponent<ScriptedPedestrianLine>();
            if (line != null) { line.enabled = false; }
            var heading = GetComponent<S35HeadingAlignmentGuardian>();
            if (heading != null) { heading.enabled = false; }
            Debug.Log("[GentleYield] easing aside at " + toRobot.magnitude.ToString("F2") + " m, cruise "
                + cruise.ToString("F2") + " m/s, room " + room.ToString("F2") + " m");
        }

        // Free space on the yielding side, less a body's clearance from any wall.
        private float SideRoom()
        {
            Vector3 from = transform.position + Vector3.up * 1f;
            float nearest = float.PositiveInfinity;
            foreach (var hit in Physics.RaycastAll(from, side, 5f, ~0, QueryTriggerInteraction.Ignore))
            {
                if (hit.transform.IsChildOf(transform)) { continue; }
                nearest = Mathf.Min(nearest, hit.distance);
            }
            return Mathf.Max(0f, nearest - 0.45f);
        }

        // "After you": the arm on the free-path side (away from the edge the pedestrian stepped to)
        // out low and to the side, palm up, fingers toward the path. Out to the side so it stands
        // clear of the body from the robot's head-on view.
        private void WaveThrough(float weight)
        {
            if (animator == null || weight <= 0f) { return; }
            Vector3 f = transform.forward;
            f.y = 0f;
            f.Normalize();
            Vector3 u = Vector3.up;
            Vector3 r = Vector3.Cross(u, f);
            Vector3 open = -side;
            open.y = 0f;
            open.Normalize();
            bool right = Vector3.Dot(open, r) > 0f;
            Transform shoulder = animator.GetBoneTransform(right ? HumanBodyBones.RightUpperArm : HumanBodyBones.LeftUpperArm);
            if (shoulder == null) { return; }
            Vector3 out_ = right ? r : -r;
            // Wrist at about waist height, forward and out (inside arm's reach, so the elbow keeps a
            // slight bend; level and straight it read as balancing, not inviting).
            Vector3 wrist = shoulder.position + out_ * 0.30f + f * 0.28f - u * 0.40f;
            Vector3 finger = (out_ + f * 0.5f - u * 0.1f).normalized;
            ReactionGesturePose.Arm(animator, right, wrist, finger, u, (-u - f * 0.3f).normalized, weight);
        }

        private float Ease()
        {
            return Mathf.SmoothStep(0f, 1f, (Time.time - phaseStart) / easeSeconds);
        }

        void LateUpdate()
        {
            if (phase == Phase.Walk || Time.deltaTime <= 0f) { return; }
            float target = phase == Phase.Ease ? room * Ease() : room;
            if (phase == Phase.Pass)
            {
                // Hold the full offset (the ease may not have finished) and watch the robot go by.
                lateral = Mathf.MoveTowards(lateral, room, 0.3f * Time.deltaTime);
                Vector3 hold = transform.position;
                transform.position = hold + side * (lateral - Vector3.Dot(hold - origin, side));
                Vector3 look = SEAN.instance != null ? SEAN.instance.robot.position - transform.position : -side;
                look.y = 0f;
                if (look.sqrMagnitude > 1e-4f)
                {
                    transform.rotation = Quaternion.RotateTowards(transform.rotation,
                        Quaternion.LookRotation(look, Vector3.up), sideTurnDegPerSec * Time.deltaTime);
                }
                gesture = Mathf.MoveTowards(gesture, 1f, Time.deltaTime / gestureRampSeconds);
                WaveThrough(Mathf.SmoothStep(0f, 1f, gesture));
                return;
            }
            if (gesture > 0f)
            {
                gesture = Mathf.MoveTowards(gesture, 0f, Time.deltaTime / gestureRampSeconds);
                WaveThrough(Mathf.SmoothStep(0f, 1f, gesture));
            }
            float rate = (target - lateral) / Time.deltaTime;
            lateral = target;
            Vector3 p = transform.position;
            p += side * (lateral - Vector3.Dot(p - origin, side));
            transform.position = p;
            Vector3 heading = lineDir * Mathf.Max(velocity.magnitude, 0.2f) + side * rate;
            transform.rotation = Quaternion.RotateTowards(transform.rotation,
                Quaternion.LookRotation(heading, Vector3.up),
                (phase == Phase.Recover ? sideTurnDegPerSec : turnDegPerSec) * Time.deltaTime);
        }
    }
}
