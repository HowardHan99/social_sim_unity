using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace SEAN.AutoTrial
{
    /// <summary>
    /// Conflict scenes (--extra-ped keys=...): a pedestrian whose whole path is a timetable.
    ///
    /// Keys are "s:x:z|s:x:z|..." in the scripted robot's frame (x metres along its line from its
    /// line origin, z metres to its left), and s is the scene clock: the robot's distance along its
    /// line, extrapolated at its cruise speed once it brakes (ScriptedRobotDriver.Clock). The root
    /// is placed at the linear interpolation of the keys every frame, before the first key it
    /// stands at the first one, after the last it stands at the last. Since the robot drives at a
    /// constant speed, a key is a time, so crossing angles, arrival times at a conflict point,
    /// stops, and the positions at the decision point are all fixed by design and identical run
    /// to run (tools/conflict_scenes.py designs them and computes the conflict labels from them).
    ///
    /// appearAt / vanishAt (clock values, -1 = never) hide the body before / after, e.g. someone
    /// stepping off a bus or boarding it. faceYaw (degrees in the frame, 0 = the robot's travel
    /// direction, 90 = its left; NaN = keep the last walking direction) sets the facing while
    /// standing; lookAtRobot turns the standing body toward the robot instead. The agent supplies
    /// only the walk cycle (TryModulate returns the keyed velocity; standing holds the modulator).
    /// </summary>
    [DefaultExecutionOrder(10002)]
    public class ScriptedWalker : MonoBehaviour, IPedestrianVelocityOverride
    {
        public float appearAt = -1f, vanishAt = -1f;
        public float faceYaw = float.NaN;
        public bool lookAtRobot;
        public string label = "";

        private readonly List<Vector3> keys = new List<Vector3>();   // (s, x, z)
        private Scenario.Agents.PedestrianModulator modulator;
        private Animator animator;
        private Renderer[] renderers;
        private bool visible = true;
        private Vector3 vel, keyVel, lastDir;
        private float lastClock = -1f, paused;

        public bool IsControllingDestination { get { return true; } }

        public static List<Vector3> ParseKeys(string spec)
        {
            var list = new List<Vector3>();
            if (string.IsNullOrEmpty(spec)) { return list; }
            foreach (string k in spec.Split('|'))
            {
                string[] p = k.Split(':');
                if (p.Length != 3) { continue; }
                list.Add(new Vector3(float.Parse(p[0], CultureInfo.InvariantCulture),
                                     float.Parse(p[1], CultureInfo.InvariantCulture),
                                     float.Parse(p[2], CultureInfo.InvariantCulture)));
            }
            list.Sort((a, b) => a.x.CompareTo(b.x));
            return list;
        }

        public void SetKeys(string spec) { keys.Clear(); keys.AddRange(ParseKeys(spec)); }

        void Awake()
        {
            modulator = GetComponent<Scenario.Agents.PedestrianModulator>();
            if (modulator != null) { modulator.velocityOverride = this; }
        }

        void Start()
        {
            animator = IVI.AvatarAnimatorUtility.GetLocomotionAnimator(gameObject);
            renderers = GetComponentsInChildren<Renderer>(true);
            Debug.Log("[Walker] '" + label + "' " + keys.Count + " keys, appear " + appearAt.ToString("F2") + ", vanish " + vanishAt.ToString("F2"));
        }

        public bool TryModulate(Vector3 socialForceVelocity, Scenario.Agents.Base self, Scenario.Robot robot, out Vector3 result)
        {
            result = vel;
            return true;
        }

        // Position in the frame at clock s, and the keyed velocity there (frame units per clock unit).
        private Vector2 At(float s, out Vector2 dPerS)
        {
            dPerS = Vector2.zero;
            if (keys.Count == 0) { return Vector2.zero; }
            if (s <= keys[0].x) { return new Vector2(keys[0].y, keys[0].z); }
            for (int i = 0; i + 1 < keys.Count; i++)
            {
                Vector3 a = keys[i], b = keys[i + 1];
                if (s <= b.x)
                {
                    float u = b.x > a.x ? (s - a.x) / (b.x - a.x) : 1f;
                    dPerS = b.x > a.x ? new Vector2(b.y - a.y, b.z - a.z) / (b.x - a.x) : Vector2.zero;
                    return Vector2.Lerp(new Vector2(a.y, a.z), new Vector2(b.y, b.z), u);
                }
            }
            Vector3 l = keys[keys.Count - 1];
            return new Vector2(l.y, l.z);
        }

        private void SetVisible(bool v)
        {
            if (v == visible || renderers == null) { return; }
            visible = v;
            foreach (var r in renderers) { if (r != null) { r.enabled = v; } }
        }

        void LateUpdate()
        {
            var driver = ScriptedRobotDriver.Instance;
            if (driver == null || !driver.Active || keys.Count == 0) { return; }
            var line = GetComponent<ScriptedPedestrianLine>();
            if (line != null) { line.enabled = false; }
            var heading = GetComponent<S35HeadingAlignmentGuardian>();
            if (heading != null) { heading.enabled = false; }

            // After the decision point the robot brakes and stands; a walker whose timetable would
            // take it into the stopped robot waits instead (its own clock pauses).
            float dClock = lastClock < 0f ? 0f : driver.Clock - lastClock;
            lastClock = driver.Clock;
            bool waiting = false;
            if (driver.Braking && keyVel.sqrMagnitude > 0.01f)
            {
                Vector3 toRobot = SEAN.instance.robot.position - transform.position;
                toRobot.y = 0f;
                // only a walker whose line actually runs into the robot (small lateral offset) waits; one
                // passing beside it (ORCA timetables keep ~1 m) used to satisfy dot>0 forever and froze.
                Vector3 kd = keyVel.normalized;
                float along = Vector3.Dot(toRobot, kd), lateral = Mathf.Abs(kd.x * toRobot.z - kd.z * toRobot.x);
                if (toRobot.magnitude < 1.1f && along > 0f && lateral < 0.6f) { paused += dClock; waiting = true; }
            }
            float s = driver.Clock - paused;
            SetVisible(!(appearAt >= 0f && s < appearAt) && !(vanishAt >= 0f && s >= vanishAt));

            Vector3 fwd = driver.LineDirection, left = -Vector3.Cross(Vector3.up, fwd);
            Vector2 q = At(s, out Vector2 dPerS);
            Vector3 p = driver.LineOrigin + fwd * q.x + left * q.y;
            transform.position = new Vector3(p.x, transform.position.y, p.z);
            keyVel = (fwd * dPerS.x + left * dPerS.y) * driver.speedMps;   // clock runs at the cruise speed
            vel = waiting ? Vector3.zero : keyVel;
            float speed = vel.magnitude;
            bool still = speed < 0.08f;
            if (!still) { lastDir = vel / speed; }

            Vector3 want = lastDir;
            if (still)
            {
                if (lookAtRobot)
                {
                    Vector3 to = SEAN.instance.robot.position - transform.position;
                    to.y = 0f;
                    if (to.sqrMagnitude > 1e-4f) { want = to.normalized; }
                }
                else if (!float.IsNaN(faceYaw))
                {
                    float r = faceYaw * Mathf.Deg2Rad;
                    want = fwd * Mathf.Cos(r) + left * Mathf.Sin(r);
                }
            }
            if (want.sqrMagnitude < 1e-4f) { want = transform.forward; }
            float turn = still ? 180f : 360f;
            transform.rotation = Quaternion.RotateTowards(transform.rotation, Quaternion.LookRotation(want, Vector3.up),
                (visible ? turn : 10000f) * Time.deltaTime);

            if (modulator != null) { modulator.inspectorHold = still; }
            if (animator != null && still) { animator.SetBool("Idling", true); }
        }
    }
}
