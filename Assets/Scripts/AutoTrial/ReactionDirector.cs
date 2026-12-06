using UnityEngine;

namespace SEAN.AutoTrial
{
    /// <summary>
    /// Reaction unit test (--reaction-script NAME): every reaction as one fixed timeline, started at
    /// the same robot distance, so all reactions share the same onset frame and are equally far
    /// along at the decision point.
    ///
    /// The earlier reactions each had their own trigger (Scared's flee radius, the Assertive
    /// guardian's stop, GentleYield's 9 m / 5.5 m, the phone's 6.5 m, S68's planner) and their
    /// motion came from the social-force agent, so onsets ranged 3.5-8.4 m and the same reaction
    /// moved differently in each environment. Here the pedestrian keeps its scripted approach line
    /// (ScriptedPedestrianLine, constant speed) until the robot is within onsetMeters; from then on
    /// this component writes the root position and yaw every frame from the timeline below (along
    /// the line, sideways off it, facing), and poses the head, spine and arms. The agent only
    /// supplies the walk cycle: TryModulate returns the scripted velocity, and while the timeline
    /// stands still the modulator's hold stands the walk cycle down.
    ///
    /// Timelines, tau = seconds since onset ("side" is away from the robot's line):
    ///   indifferent / phone  keep walking (phone: PhoneBehaviour's texting pose throughout)
    ///   photo      stop by 0.8, face the robot, raise the phone 1.0-1.6 and hold it on the robot
    ///   yield      slow to a stop by 1.4 while stepping to the side, face the robot, then sweep the
    ///              open-side arm out toward the free path ("after you") with a slight bow
    ///   scared     startle: brake to a stop by ~0.5 while both hands come up and the body leans
    ///              back, freeze; at 1.1 turn and hurry diagonally away to the side, then at 2.7
    ///              turn back and stand there, hands half up, watching the robot
    ///   surprised  stop by 0.5, face the robot, lean back, both hands over the mouth
    ///   curious    stop by 1.0 a little toward the robot, face it, crouch down 1.0-2.2 and watch
    ///   hurry      glance at the wristwatch 0-1.5, speed up to 1.6 m/s over 1.2-2.0, sidestep and lean in,
    ///              flick a look at the robot ~1.8-2.6 and rush past without slowing (keeps the pace)
    ///   blocking   step across onto the robot's line by 1.4, stop facing it, palm held out (stop);
    ///              steps back to its own line once the robot is within blockReleaseMeters
    /// Once the robot is passEndMeters past, gestures lower and the pedestrian walks on.
    /// </summary>
    [DefaultExecutionOrder(10001)]
    public class ReactionDirector : MonoBehaviour, IPedestrianVelocityOverride
    {
        public string script = "indifferent";
        public float onsetMeters = 8f;
        public float passEndMeters = 1.0f;
        public float blockReleaseMeters = 2.5f;
        public PhoneBehaviour phone;

        private Scenario.Agents.PedestrianModulator modulator;
        private Animator animator;
        private bool started, resumed, crouchActive;
        private float t0, resumeAt, cruise = 0.82f, room;
        private Vector3 origin, lineDir, side;
        private float along, lateral, vAlong, vLat;
        private float blockStepBackAt = -1f, lateralToRobotLine;
        private RuntimeAnimatorController crouchController, originalController;
        private static readonly int CrouchPoseHash = Animator.StringToHash(S68CuriousCrouch.StatePose);

        public bool IsControllingDestination { get { return started; } }
        public float Tau { get { return started ? Time.time - t0 : -1f; } }

        void Awake()
        {
            modulator = GetComponent<Scenario.Agents.PedestrianModulator>();
            if (modulator != null) { modulator.velocityOverride = this; }
        }

        void Start()
        {
            animator = IVI.AvatarAnimatorUtility.GetLocomotionAnimator(gameObject);
            if (animator != null && !animator.hasTransformHierarchy) { AnimatorUtility.DeoptimizeTransformHierarchy(animator.gameObject); }
            if (script == "curious")
            {
                crouchController = Resources.Load<RuntimeAnimatorController>("S68_CuriousCrouch");
                if (crouchController == null) { Debug.LogError("[Reaction] no S68_CuriousCrouch controller -- curious will not crouch"); }
            }
            Debug.Log("[Reaction] script '" + script + "' onset at " + onsetMeters.ToString("F1") + " m");
        }

        public bool TryModulate(Vector3 socialForceVelocity, Scenario.Agents.Base self,
                                Scenario.Robot robot, out Vector3 result)
        {
            result = socialForceVelocity;
            if (!started) { return false; }
            result = lineDir * vAlong + side * vLat;
            return true;
        }

        // ---- helpers ----

        private static float S(float t, float a, float b)
        {
            return b <= a ? (t >= a ? 1f : 0f) : Mathf.SmoothStep(0f, 1f, (t - a) / (b - a));
        }

        private Vector3 RobotPos { get { return SEAN.instance != null ? SEAN.instance.robot.position : transform.position + lineDir * 10f; } }

        // Free space on one side, less a body's clearance from any wall or building front.
        private float SideRoom(Vector3 dir, float cap)
        {
            Vector3 from = transform.position + Vector3.up * 1f;
            float nearest = 5f;
            foreach (var hit in Physics.RaycastAll(from, dir, 5f, ~0, QueryTriggerInteraction.Ignore))
            {
                if (hit.transform.IsChildOf(transform)) { continue; }
                nearest = Mathf.Min(nearest, hit.distance);
            }
            return Mathf.Clamp(nearest - 0.45f, 0f, cap);
        }

        private void Begin()
        {
            started = true;
            t0 = Time.time;
            origin = transform.position;
            lineDir = new Vector3(transform.forward.x, 0f, transform.forward.z).normalized;
            Vector3 perp = Vector3.Cross(Vector3.up, lineDir);
            Vector3 fromRobot = transform.position - RobotPos;
            side = Vector3.Dot(fromRobot, perp) >= 0f ? perp : -perp;
            vAlong = cruise;
            var line = GetComponent<ScriptedPedestrianLine>();
            if (line != null) { line.enabled = false; }
            var heading = GetComponent<S35HeadingAlignmentGuardian>();
            if (heading != null) { heading.enabled = false; }
            room = SideRoom(side, script == "scared" ? 1.6f : 0.8f);
            lateralToRobotLine = -Vector3.Dot(origin - LineOrigin(), side);
            Debug.Log("[Reaction] onset '" + script + "' at robot distance "
                + Util.Geometry.GroundPlaneDist(RobotPos, transform.position).ToString("F2") + " m, t=" + Time.time.ToString("F2")
                + ", side room " + room.ToString("F2") + " m");
        }

        void LateUpdate()
        {
            if (Time.deltaTime <= 0f) { return; }
            if (!started)
            {
                if (SEAN.instance == null || GetComponent<ScriptedPedestrianLine>() == null) { return; }
                if (Util.Geometry.GroundPlaneDist(RobotPos, transform.position) > onsetMeters) { return; }
                Begin();
            }
            float tau = Time.time - t0;
            float dt = Time.deltaTime;
            Vector3 toRobot = RobotPos - transform.position;
            toRobot.y = 0f;
            float ahead = Vector3.Dot(toRobot, lineDir);
            if (!resumed && script != "indifferent" && script != "phone" && script != "hurry" && ahead < -passEndMeters)
            {
                resumed = true;
                resumeAt = tau;
                Debug.Log("[Reaction] robot passed at tau=" + tau.ToString("F2") + ", walking on");
            }
            float r = resumed ? S(tau, resumeAt, resumeAt + 0.8f) : 0f;   // 0 = reacting, 1 = walking on

            // Targets for this frame.
            float vTarget = cruise, accel = 1.2f, latTarget = 0f, turnRate = 150f, lean = 0f, look = 0f;
            Vector3 face = lineDir;
            ReactionGesturePose.Kind kind = ReactionGesturePose.Kind.Defend;
            float gesture = 0f, wave = 0f, raise = 0f, crouch = 0f, watch = 0f;
            bool faceRobot = false;
            switch (script)
            {
                case "photo":
                    vTarget = cruise * (1f - S(tau, 0f, 0.8f)); accel = 2f;
                    faceRobot = tau > 0.4f;
                    raise = S(tau, 1.0f, 1.6f);
                    break;
                case "yield":
                    vTarget = cruise * (1f - S(tau, 0f, 1.4f)); accel = 2f;
                    latTarget = room * S(tau, 0f, 1.4f);
                    faceRobot = tau > 1.1f;
                    look = S(tau, 0.6f, 1.2f);
                    wave = S(tau, 1.4f, 2.0f);
                    lean = 8f * wave;
                    break;
                case "scared":
                {
                    // Startle: brake to a stop within ~half a step while the hands come up and the body
                    // leans away, freeze for a moment, then turn and hurry off. (The old version stopped
                    // dead and slid backwards on frozen feet with the palms out, which read as walking
                    // into an invisible wall.)
                    const float turnAt = 1.1f, settleAt = 2.7f;
                    float recoil = S(tau, 0.1f, 0.5f);
                    float flee = S(tau, turnAt, settleAt);
                    // Turn round and hurry back the way it came (and a little aside): a sidewalk leaves
                    // only ~0.4 m to the side, so moving away is what shows the fear.
                    bool fleeing = tau >= turnAt && tau < settleAt;
                    vTarget = fleeing ? -1.15f : 0f;
                    accel = tau < turnAt ? 2.6f : 2.4f;
                    latTarget = room * flee;
                    kind = ReactionGesturePose.Kind.Defend;
                    // Arms drop while hurrying away, half come back up when it turns to watch the robot.
                    gesture = recoil * (tau < turnAt ? 0.85f : (fleeing ? Mathf.Lerp(0.85f, 0.3f, S(tau, turnAt, turnAt + 0.4f)) : Mathf.Lerp(0.3f, 0.7f, S(tau, settleAt, settleAt + 0.5f))));
                    lean = -8f * recoil * (fleeing ? 0.25f : 1f);
                    look = recoil;
                    if (!fleeing) { faceRobot = true; turnRate = tau < turnAt ? 200f : 240f; }
                    else
                    {
                        // Hurrying away: body turned toward the side and away from the robot.
                        face = (side * 0.45f - lineDir).normalized;
                        turnRate = 300f;
                    }
                    break;
                }
                case "surprised":
                    vTarget = cruise * (1f - S(tau, 0f, 0.5f)); accel = 3f;
                    faceRobot = tau > 0.2f;
                    kind = ReactionGesturePose.Kind.CoverMouth;
                    gesture = S(tau, 0.15f, 0.55f);
                    lean = -9f * S(tau, 0f, 0.3f);
                    look = S(tau, 0.1f, 0.4f);
                    break;
                case "curious":
                    vTarget = cruise * (1f - S(tau, 0f, 1.0f)); accel = 2f;
                    latTarget = -0.2f * S(tau, 0f, 1.0f);
                    faceRobot = tau > 0.6f;
                    crouch = S(tau, 1.0f, 2.2f);
                    break;
                case "hurry":
                {
                    // In a hurry: a glance at the wristwatch, then speeds up to a brisk half-jog,
                    // leaning into it, flicks a look at the robot and cuts past it on its own side
                    // without slowing down; it keeps the pace after passing.
                    watch = S(tau, 0f, 0.3f) * (1f - S(tau, 1.2f, 1.5f));
                    vTarget = Mathf.Lerp(cruise, 1.6f, S(tau, 1.2f, 2.0f)); accel = 2.0f;
                    latTarget = room * S(tau, 1.2f, 2.2f);
                    lean = 7f * S(tau, 1.2f, 2.0f);
                    look = 0.8f * S(tau, 1.7f, 1.9f) * (1f - S(tau, 2.4f, 2.7f));
                    break;
                }
                case "blocking":
                {
                    vTarget = cruise * (1f - S(tau, 0f, 1.4f)); accel = 2f;
                    float stepIn = S(tau, 0f, 1.4f);
                    if (blockStepBackAt < 0f && tau > 1.4f && toRobot.magnitude <= blockReleaseMeters)
                    {
                        blockStepBackAt = tau;
                        Debug.Log("[Reaction] blocking: stepping back at " + toRobot.magnitude.ToString("F2") + " m");
                    }
                    float stepOut = blockStepBackAt >= 0f ? S(tau, blockStepBackAt, blockStepBackAt + 1.0f) : 0f;
                    latTarget = lateralToRobotLine * stepIn * (1f - stepOut);
                    faceRobot = tau > 1.0f;
                    kind = ReactionGesturePose.Kind.StopPalm;
                    gesture = S(tau, 1.0f, 1.5f) * (1f - stepOut);
                    look = S(tau, 0.8f, 1.2f);
                    break;
                }
            }
            if (r > 0f)
            {
                vTarget = Mathf.Lerp(vTarget, cruise, r); accel = 1.2f;
                gesture *= 1f - r; wave *= 1f - r; raise *= 1f - r; lean *= 1f - r; look *= 1f - r;
                crouch = Mathf.Min(crouch, 1f - S(tau, resumeAt, resumeAt + 1.5f));
                faceRobot = false; face = lineDir;
                if (script == "blocking") { latTarget = 0f; }
                if (crouch > 0.01f) { vTarget = 0f; }
            }

            // Root: along the line and sideways off it, both integrated from the targets.
            vAlong = Mathf.MoveTowards(vAlong, vTarget, accel * dt);
            along += vAlong * dt;
            float latPrev = lateral;
            lateral = Mathf.MoveTowards(lateral, latTarget, (script == "scared" ? 1.5f : 0.9f) * dt);
            vLat = (lateral - latPrev) / dt;
            Vector3 p = origin + lineDir * along + side * lateral;
            transform.position = new Vector3(p.x, transform.position.y, p.z);

            // Facing: the robot, a scripted heading, or the walking direction (incl. the sidestep).
            Vector3 want;
            if (faceRobot && toRobot.sqrMagnitude > 1e-4f) { want = toRobot.normalized; }
            else if (face != lineDir) { want = face; }
            else
            {
                Vector3 vel = lineDir * Mathf.Max(vAlong, 0.25f) + side * vLat;
                want = vel.sqrMagnitude > 1e-4f ? vel.normalized : lineDir;
            }
            transform.rotation = Quaternion.RotateTowards(transform.rotation, Quaternion.LookRotation(want, Vector3.up), turnRate * dt);

            // Walk cycle: stand it down while the timeline is (nearly) still.
            bool still = Mathf.Abs(vAlong) < 0.08f && Mathf.Abs(vLat) < 0.08f;
            if (modulator != null) { modulator.inspectorHold = still || crouch > 0.01f; }
            if (animator != null && (still || crouch > 0.01f) && !crouchActive) { animator.SetBool("Idling", true); }

            if (animator == null) { return; }
            Crouch(crouch);
            if (crouchActive) { return; }
            if (Mathf.Abs(lean) > 0.01f) { Lean(lean); }
            if (look > 0f) { LookAt(RobotPos + Vector3.up * 0.45f, look); }
            if (gesture > 0f) { ReactionGesturePose.Apply(animator, kind, gesture); }
            if (wave > 0f) { WaveThrough(wave, tau); }
            if (watch > 0f) { CheckWatch(watch); }
            if (phone != null) { phone.externalRaise = raise; }
        }

        // The robot's straight line, as the point on it level with this pedestrian's onset position.
        private Vector3 LineOrigin()
        {
            if (SEAN.instance == null) { return origin; }
            Vector3 robot = SEAN.instance.robot.position;
            Vector3 d = origin - robot;
            return robot + lineDir * Vector3.Dot(d, lineDir);
        }

        private void Crouch(float u)
        {
            if (crouchController == null) { return; }
            if (u > 0.001f && !crouchActive)
            {
                originalController = animator.runtimeAnimatorController;
                animator.runtimeAnimatorController = crouchController;
                crouchActive = true;
                Debug.Log("[Reaction] crouching");
            }
            if (!crouchActive) { return; }
            if (u <= 0.001f && resumed)
            {
                animator.runtimeAnimatorController = originalController;
                crouchActive = false;
                Debug.Log("[Reaction] standing up, walking on");
                return;
            }
            // Kneeling Down runs stand -> kneel; standing through u~0.40, kneeling by ~0.6-1.0.
            animator.Play(CrouchPoseHash, 0, Mathf.Lerp(0.36f, 1f, u));
            animator.Update(0f);
        }

        // Bends the spine forward (degrees > 0) or back, split over spine and chest.
        private void Lean(float degrees)
        {
            Vector3 right = Vector3.Cross(Vector3.up, new Vector3(transform.forward.x, 0f, transform.forward.z).normalized);
            foreach (var b in new[] { HumanBodyBones.Spine, HumanBodyBones.Chest })
            {
                Transform t = animator.GetBoneTransform(b);
                if (t != null) { t.rotation = Quaternion.AngleAxis(degrees * 0.5f, right) * t.rotation; }
            }
        }

        // Turns the head (and part of the neck) toward a point, at most 70 degrees off the body.
        private void LookAt(Vector3 target, float weight)
        {
            Transform head = animator.GetBoneTransform(HumanBodyBones.Head);
            if (head == null) { return; }
            Transform neck = animator.GetBoneTransform(HumanBodyBones.Neck);
            Vector3 f = transform.forward;
            Vector3 want = target - head.position;
            if (want.sqrMagnitude < 1e-4f) { return; }
            want = Vector3.RotateTowards(f, want.normalized, 70f * Mathf.Deg2Rad, 0f);
            Quaternion full = Quaternion.FromToRotation(f, want);
            Quaternion part = Quaternion.Slerp(Quaternion.identity, full, weight * 0.4f);
            if (neck != null) { neck.rotation = part * neck.rotation; }
            // The head ends up at the full turn: what the neck already did plus the rest.
            Quaternion rest = Quaternion.Slerp(Quaternion.identity, full, weight) * Quaternion.Inverse(neck != null ? part : Quaternion.identity);
            head.rotation = rest * head.rotation;
        }

        // Checking the time: the left forearm comes up across the front of the chest, back of the
        // wrist up, and the head tips down to look at it.
        private void CheckWatch(float weight)
        {
            Transform head = animator.GetBoneTransform(HumanBodyBones.Head);
            if (head == null) { return; }
            Vector3 f = new Vector3(transform.forward.x, 0f, transform.forward.z).normalized;
            Vector3 u = Vector3.up;
            Vector3 r = Vector3.Cross(u, f);
            Vector3 wrist = head.position + f * 0.34f - u * 0.36f - r * 0.02f;
            ReactionGesturePose.Arm(animator, false, wrist, (r + f * 0.15f).normalized, -u, (-u - r).normalized, weight);
            LookAt(wrist, weight);
        }

        // "After you": the open-side arm sweeps from in front of the body out toward the free path,
        // palm up, twice, then holds out low. The free path is the robot's side.
        private void WaveThrough(float weight, float tau)
        {
            Vector3 f = new Vector3(transform.forward.x, 0f, transform.forward.z).normalized;
            Vector3 u = Vector3.up;
            Vector3 r = Vector3.Cross(u, f);
            Vector3 open = -side;
            bool right = Vector3.Dot(open, r) > 0f;
            Transform shoulder = animator.GetBoneTransform(right ? HumanBodyBones.RightUpperArm : HumanBodyBones.LeftUpperArm);
            if (shoulder == null) { return; }
            Vector3 out_ = right ? r : -r;
            // out -> in -> out (1.5 cycles of a cosine over 1.8 s), then held out.
            float sweepT = Mathf.Clamp01((tau - 1.4f) / 1.8f);
            float s = 0.5f - 0.5f * Mathf.Cos(sweepT * Mathf.PI * 3f);
            // Ushering: the hand starts in front of the belly and sweeps out toward the free path,
            // elbow bent, palm up, fingers leading toward the path and a little down. A straight arm
            // held out level read as a T-pose.
            // Both targets ~0.43 m from the shoulder, well inside the ~0.55 m reach, so the elbow
            // stays bent (a target out of reach pulls the arm straight).
            Vector3 front = shoulder.position + f * 0.28f - out_ * 0.06f - u * 0.32f;
            Vector3 side_ = shoulder.position + f * 0.24f + out_ * 0.24f - u * 0.28f;
            Vector3 wrist = Vector3.Lerp(front, side_, s);
            Vector3 finger = Vector3.Slerp((out_ * 0.8f + f * 0.4f).normalized, (out_ + f * 0.7f - u * 0.25f).normalized, s).normalized;
            Vector3 palm = (u - out_ * 0.15f).normalized;
            ReactionGesturePose.Arm(animator, right, wrist, finger, palm, (-u + out_ * 0.6f - f * 0.2f).normalized, weight);
        }
    }
}
