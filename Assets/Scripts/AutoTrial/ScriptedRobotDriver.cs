using System.Reflection;
using UnityEngine;

namespace SEAN.AutoTrial
{
    /// <summary>
    /// Scripted-robot mode (config.scriptedRobotSpeed &gt; 0): the robot drives a fixed straight
    /// line from where the task places it toward config.goalPose at a constant speed, with no ROS
    /// planner in the loop, plus one basic encounter-avoidance manoeuvre. For stimuli that evaluate
    /// social reasoning rather than navigation the robot's behaviour must not depend on who it
    /// meets, so the avoidance reads only geometry (where the pedestrian is, where walls are) --
    /// never the pedestrian's type -- and the per-trial variance comes from a seed:
    ///
    ///   * once the pedestrian is within onset metres ahead, sidestep away from its side until the
    ///     centre-to-centre lateral clearance reaches `clearance` (capped by the free space to a
    ///     wall on that side), easing off speed to speedFactor x cruise;
    ///   * once it is `recover` metres behind, drift back onto the line at cruise speed.
    ///
    /// nominalPedestrian: avoid a stand-in walking the pedestrian's line at nominalPedSpeedMps from
    /// the moment the real one is released, not the real one. A reacting pedestrian stops, backs
    /// off or steps aside, and a robot that followed it would move differently for each reaction
    /// -- its manoeuvre would itself give the reaction away in a "what should the robot do"
    /// question. With the stand-in the robot's path depends on the seed alone.
    ///
    /// Drives through the scene's existing Control.VelocityController by writing the same private
    /// command fields its cmd_vel callback writes, so the robot's body, gait and camera mount
    /// behave exactly as under ROS -- only the command source changes. Heading follows a
    /// pure-pursuit point on the (possibly offset) line; the robot first turns in place to face it.
    /// </summary>
    public class ScriptedRobotDriver : MonoBehaviour
    {
        public float speedMps = 0.6f;
        public Vector3 goal;
        public float lookaheadMeters = 1.2f;
        public float headingGain = 2.5f;
        public float maxAngularRadPerSec = 1.0f;
        public float alignToleranceDeg = 3.0f;

        // Avoidance ranges; each trial draws one value from each with its seed.
        public Vector2 onsetRangeMeters = new Vector2(4.5f, 6.5f);
        public Vector2 clearanceRangeMeters = new Vector2(1.1f, 1.4f);
        public Vector2 speedFactorRange = new Vector2(0.8f, 1.0f);
        public Vector2 recoverRangeMeters = new Vector2(1.0f, 2.0f);
        public float maxLateralSpeedMps = 0.35f;
        public float accelMps2 = 0.5f;
        public float wallMarginMeters = 0.45f;   // robot half-width plus a little

        // Line origin/direction, fixed at activation (once the task has placed the robot).
        public bool Active { get; private set; }
        public static ScriptedRobotDriver Instance { get; private set; }
        // Conflict scenes: the robot brakes to a stop once the clock passes stopAtClock (<= 0 never),
        // so it never drives into the people the scene puts across its path after the decision point.
        public float stopAtClock = 0f;
        private bool braking;
        public bool Braking { get { return braking; } }
        private float brakeClock, brakeTime;
        /// <summary>Scene clock: the robot's distance along its line, carried on at the cruise speed
        /// once it brakes, so scripted walkers keep their timetable while the robot stops.</summary>
        public float Clock { get; private set; }
        public Vector3 LineOrigin { get; private set; }
        public Vector3 LineDirection { get; private set; }

        private Scenario.Robot robot;
        private Transform pedestrian;
        private Control.VelocityController controller;
        private FieldInfo linField, angField, tsField;
        private bool aligned;
        private float onset, clearance, speedFactor, recover;
        private float lateral, speed;
        public bool nominalPedestrian;
        public float nominalPedSpeedMps = 0.82f;
        private Vector3 nominalStart;
        private float nominalT0 = -1f;

        public void Init(Scenario.Robot robot, float speedMps, Vector3 goal, Transform pedestrian, int seed)
        {
            this.robot = robot;
            this.speedMps = speedMps;
            this.goal = goal;
            this.pedestrian = pedestrian;
            var rng = new System.Random(seed);
            float Draw(Vector2 r) { return Mathf.Lerp(r.x, r.y, (float)rng.NextDouble()); }
            onset = Draw(onsetRangeMeters);
            clearance = Draw(clearanceRangeMeters);
            speedFactor = Draw(speedFactorRange);
            recover = Draw(recoverRangeMeters);
            Debug.Log("[ScriptedRobot] seed=" + seed + " avoidance: onset=" + onset.ToString("F2") + "m clearance="
                + clearance.ToString("F2") + "m speedFactor=" + speedFactor.ToString("F2") + " recover=" + recover.ToString("F2") + "m");

            controller = FindObjectOfType<Control.VelocityController>();
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            if (controller != null)
            {
                var t = typeof(Control.VelocityController);
                linField = t.GetField("targetLinVelocity", flags);
                angField = t.GetField("targetAngVelocity", flags);
                tsField = t.GetField("lastMessageTS", flags);
            }
            if (controller == null || linField == null || angField == null || tsField == null)
            {
                Debug.LogError("[ScriptedRobot] no VelocityController with the expected command fields -- robot will not move.");
                enabled = false;
            }
        }

        /// <summary>Fix the line at the robot's current position and start driving.</summary>
        public void Activate()
        {
            Vector3 origin = robot.position;
            origin.y = 0f;
            Vector3 dir = goal - origin;
            dir.y = 0f;
            LineOrigin = origin;
            LineDirection = dir.normalized;
            if (pedestrian != null) { nominalStart = pedestrian.position; }
            Active = true;
            Instance = this;
            Clock = 0f;
            speed = 0f;
            Debug.Log("[ScriptedRobot] line origin=(" + origin.x.ToString("F3") + "," + origin.z.ToString("F3")
                + ") dir=(" + LineDirection.x.ToString("F3") + "," + LineDirection.z.ToString("F3")
                + ") speed=" + speedMps.ToString("F2") + " m/s");
        }

        void FixedUpdate()
        {
            if (!Active || controller == null) { return; }
            float dt = Time.fixedDeltaTime;
            Vector3 pos = robot.position;
            pos.y = 0f;
            Vector3 right = Vector3.Cross(Vector3.up, LineDirection);
            float along = Vector3.Dot(pos - LineOrigin, LineDirection);
            if (!braking)
            {
                Clock = along;
                if (stopAtClock > 0f && along >= stopAtClock)
                {
                    braking = true; brakeClock = along; brakeTime = Time.fixedTime;
                    Debug.Log("[ScriptedRobot] braking to a stop at clock " + along.ToString("F2") + " t=" + Time.time.ToString("F2"));
                }
            }
            else { Clock = brakeClock + speedMps * (Time.fixedTime - brakeTime); }

            // --- avoidance target: lateral offset (right-positive) and speed ---
            float targetLateral = 0f, targetSpeed = speedMps;
            if (pedestrian != null)
            {
                Vector3 pedPos = pedestrian.position;
                if (nominalPedestrian)
                {
                    // The stand-in sets off when the real pedestrian is released (first moves).
                    if (nominalT0 < 0f && Vector3.Distance(pedPos, nominalStart) > 0.2f)
                    {
                        nominalT0 = Time.fixedTime;
                        Debug.Log("[ScriptedRobot] nominal pedestrian released at t=" + nominalT0.ToString("F2"));
                    }
                    pedPos = nominalStart - LineDirection * (nominalT0 < 0f ? 0f : nominalPedSpeedMps * (Time.fixedTime - nominalT0));
                }
                Vector3 toPed = pedPos - pos;
                toPed.y = 0f;
                float ahead = Vector3.Dot(toPed, LineDirection);
                if (ahead < onset && ahead > -recover)
                {
                    float pedLateral = Vector3.Dot(pedPos - LineOrigin, right);
                    float side = pedLateral >= 0f ? -1f : 1f;   // away from the pedestrian
                    float shift = Mathf.Max(0f, clearance - Mathf.Abs(pedLateral));
                    shift = Mathf.Min(shift, FreeSpace(pos, right * side) - wallMarginMeters);
                    targetLateral = side * Mathf.Max(0f, shift);
                    targetSpeed = speedMps * speedFactor;
                }
            }
            if (braking) { targetSpeed = 0f; targetLateral = lateral; }
            lateral = Mathf.MoveTowards(lateral, targetLateral, maxLateralSpeedMps * dt);

            // --- pure pursuit on the offset line ---
            Vector3 target = LineOrigin + LineDirection * (along + lookaheadMeters) + right * lateral;
            Vector3 desired = target - pos;
            Vector3 forward = robot.transform.forward;
            forward.y = 0f;
            // Unity's signed angle about +y is clockwise-positive (a right turn); ROS angular.z
            // is counter-clockwise-positive, which VelocityController maps to -y.
            float errDeg = Vector3.SignedAngle(forward, desired, Vector3.up);
            if (!aligned && Mathf.Abs(errDeg) <= alignToleranceDeg) { aligned = true; }
            float w = Mathf.Clamp(-headingGain * errDeg * Mathf.Deg2Rad, -maxAngularRadPerSec, maxAngularRadPerSec);
            speed = aligned ? Mathf.MoveTowards(speed, targetSpeed, accelMps2 * dt) : 0f;
            linField.SetValue(controller, speed);
            angField.SetValue(controller, w);
            tsField.SetValue(controller, Time.time);
        }

        /// <summary>Distance to the nearest solid, non-robot, non-pedestrian collider sideways.</summary>
        private float FreeSpace(Vector3 pos, Vector3 dir)
        {
            const float range = 3f;
            float nearest = range;
            Vector3 origin = pos + Vector3.up * 0.3f;
            foreach (RaycastHit hit in Physics.RaycastAll(origin, dir, range))
            {
                if (hit.collider.isTrigger) { continue; }
                if (hit.collider.transform.IsChildOf(robot.transform)) { continue; }
                if (pedestrian != null && hit.collider.transform.IsChildOf(pedestrian.root)) { continue; }
                nearest = Mathf.Min(nearest, hit.distance);
            }
            return nearest;
        }
    }
}
