using UnityEngine;

namespace SEAN.AutoTrial
{
    /// <summary>
    /// Scripted-robot mode companion: keeps the pedestrian on its fixed spawn->destination line.
    /// Sideways drift -- social-force repulsion from the robot or corridor walls, avoidance, steering
    /// noise -- is removed every frame and the body faces along the line. With speedMps &gt; 0 the
    /// progress along the line is fixed too (constant speed from release), so the trajectory is the
    /// same for every type even where the agent's own social force would slow it (a wheelchair
    /// between corridor walls); with 0 the agent's own locomotion sets the progress. Runs after
    /// every other script (same execution order as the Assertive guardian).
    ///
    /// releaseWithinMeters &gt; 0 hands the pedestrian back to its own behaviour once the robot is
    /// that close: reaction stimuli keep an identical approach for every personality (the
    /// modulator-driven ones otherwise wander off the line well before reacting) and leave the
    /// reaction itself free.
    /// </summary>
    [DefaultExecutionOrder(9999)]
    public class ScriptedPedestrianLine : MonoBehaviour
    {
        private Vector3 start;
        private Vector3 unit;
        private float length;
        private float speedMps;
        private float releaseWithinMeters;
        private float startTime;
        private bool active;

        public void Activate(Vector3 start, Vector3 dest, float speedMps = 0f, float releaseWithinMeters = 0f)
        {
            Vector3 delta = dest - start;
            delta.y = 0f;
            if (delta.sqrMagnitude < 1e-6f) { return; }
            this.start = start;
            unit = delta.normalized;
            length = delta.magnitude;
            this.speedMps = speedMps;
            this.releaseWithinMeters = releaseWithinMeters;
            startTime = Time.time;
            active = true;
        }

        void LateUpdate()
        {
            if (!active) { return; }
            Vector3 p = transform.position;
            if (releaseWithinMeters > 0f && SEAN.instance != null
                && Util.Geometry.GroundPlaneDist(SEAN.instance.robot.position, p) <= releaseWithinMeters)
            {
                active = false;
                Debug.Log("[ScriptedPedLine] released to own behaviour at " + releaseWithinMeters.ToString("F1") + " m");
                return;
            }
            float along;
            if (speedMps > 0f)
            {
                along = Mathf.Min(speedMps * (Time.time - startTime), length);
            }
            else
            {
                Vector3 flat = p - start;
                flat.y = 0f;
                along = Mathf.Max(Vector3.Dot(flat, unit), 0f);
            }
            Vector3 onLine = start + unit * along;
            transform.position = new Vector3(onLine.x, p.y, onLine.z);
            transform.rotation = Quaternion.LookRotation(unit, Vector3.up);
        }
    }
}
