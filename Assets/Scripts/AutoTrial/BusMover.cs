using UnityEngine;

namespace SEAN.AutoTrial
{
    /// <summary>
    /// --element bus:...: drives the primitive bus CommercialEnvironment builds along the kerb lane,
    /// on the scene clock (ScriptedRobotDriver.Clock), so its arrival is a fixed point of the scene
    /// timetable like the walkers' keys. It comes from behind the robot (same direction of travel
    /// as the kerb lane), brakes at decel to a stop with its doors at the stop, opens the doors
    /// doorDelay seconds later, closes them at departClock - 1.5 s and pulls away at departClock.
    /// The bus root is in the environment root's frame: local +z = the robot's travel.
    /// </summary>
    public class BusMover : MonoBehaviour
    {
        public float stopX, laneZ, arriveClock, departClock = -1f;
        public float cruise = 7f, decel = 1.6f, accel = 1.0f, doorDelay = 0.8f;
        public Transform[] doors;
        private Vector3[] doorClosed;

        void Start()
        {
            doorClosed = new Vector3[doors.Length];
            for (int i = 0; i < doors.Length; i++) { doorClosed[i] = doors[i].localPosition; }
            Place();
        }

        void LateUpdate() { Place(); }

        // Distance (m) still to go before the stop, tau seconds before arrival.
        private float ToGo(float tau)
        {
            float tb = cruise / decel;
            return tau <= tb ? 0.5f * decel * tau * tau : 0.5f * cruise * tb + cruise * (tau - tb);
        }

        private float Gone(float tau)
        {
            float ta = cruise / accel;
            return tau <= ta ? 0.5f * accel * tau * tau : 0.5f * cruise * ta + cruise * (tau - ta);
        }

        private void Place()
        {
            var d = ScriptedRobotDriver.Instance;
            float clock = d != null && d.Active ? d.Clock : 0f;
            float v = d != null ? Mathf.Max(d.speedMps, 0.05f) : 0.6f;
            float tArr = (arriveClock - clock) / v;            // seconds until it stops
            float x;
            float open = 0f;
            if (tArr > 0f) { x = stopX - ToGo(tArr); }
            else if (departClock > 0f && clock >= departClock) { x = stopX + Gone((clock - departClock) / v); }
            else
            {
                x = stopX;
                float since = -tArr;
                float untilGo = departClock > 0f ? (departClock - clock) / v : 999f;
                open = Mathf.Clamp01((since - doorDelay) / 0.8f) * Mathf.Clamp01((untilGo - 1.5f) / 0.8f);
            }
            transform.localPosition = new Vector3(-laneZ, transform.localPosition.y, x);
            for (int i = 0; i < doors.Length; i++)
            {
                // Each door leaf swings out a little and slides along the body.
                float sgn = (i & 1) == 0 ? 1f : -1f;
                doors[i].localPosition = doorClosed[i] + new Vector3(-0.12f * open, 0f, sgn * 0.5f * open);
            }
        }
    }
}
