using UnityEngine;

namespace IVI
{
    /// <summary>
    /// Drives the Sepeda bike's pedal/wheel clip from how fast the rig actually travels,
    /// and keeps the rider's pedalling in step with it.
    ///
    /// The bike clip turns the crank and the wheels exactly once per loop, so playing it
    /// at (speed / wheel circumference) loops per second makes the wheels roll with the
    /// ground, the cranks stop when the rig stops and run backwards when it reverses.
    /// The rider's seated pedal clip makes two crank turns per loop; it is played from the same phase so her hips and torso
    /// move with the stroke, while <see cref="RiderPedalIK"/> puts her feet on the pedals
    /// (her legs are longer than this bike's crank, so the clip alone leaves the feet
    /// hanging ~20 cm below them).
    ///
    /// Added by <see cref="BikeAnimateInPlace"/>, so every Sepeda rig (player Cyclist,
    /// World Building cyclists) gets it without prefab changes. Runs before the Animators
    /// evaluate (they update after all Update calls), so the poses use this frame's phase.
    /// </summary>
    [DefaultExecutionOrder(150)]
    public class BikePedalDriver : MonoBehaviour
    {
        // Measured on the Sepeda rig (play-mode probe): 1 crank turn and 1 wheel turn per
        // bike loop; 2 crank turns per loop of anim_Relaxed_Pedal_Seated_Loop.
        const float BikeCrankTurnsPerLoop = 1f;
        const float RiderCrankTurnsPerLoop = 2f;
        const float MaxLoopsPerSecond = 3f;
        const string BikeRideState = "Armature_sepeda|jalan";

        Animator bike;
        Animator rider;
        Transform rigRoot;
        int bikeStateHash;
        int riderStateHash;
        bool riderStateKnown;
        float wheelRadius = 0.33f;
        float crankPhase;            // in crank turns
        Vector3 lastRootPosition;
        bool hasLastPosition;
        float smoothedSpeed;         // signed: + forward, - reversing
        Vector3 riderLocalPosition;
        Quaternion riderLocalRotation;

        public Transform PedalLeft { get; private set; }
        public Transform PedalRight { get; private set; }

        void Awake()
        {
            bike = GetComponent<Animator>();
            rigRoot = FindRigRoot();
            foreach (Animator a in rigRoot.GetComponentsInChildren<Animator>(true))
                if (a != bike && a.isHuman) { rider = a; break; }

            // Keep evaluating when off-screen (first-person view, mini cameras): a culled
            // rider skips OnAnimatorIK and her feet drop off the pedals.
            if (bike != null) bike.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            if (rider != null) rider.cullingMode = AnimatorCullingMode.AlwaysAnimate;

            // The rider sits on the saddle: her clip must not move her (the prefab had Apply
            // Root Motion on, which slid her off the back of the bike when reversing).
            if (rider != null)
            {
                rider.applyRootMotion = false;
                riderLocalPosition = rider.transform.localPosition;
                riderLocalRotation = rider.transform.localRotation;
            }

            PedalLeft = FindDeep(transform, "pedal_kiri");
            PedalRight = FindDeep(transform, "pedal_kanan");
            bikeStateHash = Animator.StringToHash(BikeRideState);

            // Wheel radius from the front hub's height above the bottom of the bike.
            Transform hub = FindDeep(transform, "ban_sepeda_depan");
            Renderer[] renderers = GetComponentsInChildren<Renderer>(true);
            if (hub != null && renderers.Length > 0)
            {
                float bottom = float.MaxValue;
                foreach (Renderer r in renderers) bottom = Mathf.Min(bottom, r.bounds.min.y);
                float r0 = hub.position.y - bottom;
                if (r0 > 0.1f && r0 < 1f) wheelRadius = r0;
            }

            if (rider != null && PedalLeft != null && PedalRight != null)
            {
                var ik = rider.GetComponent<RiderPedalIK>();
                if (ik == null)
                    ik = rider.gameObject.AddComponent<RiderPedalIK>();
                ik.driver = this;
            }
        }

        Transform FindRigRoot()
        {
            // The rig root is the object that moves (PWDPlayer / WB agent): the parent of
            // both the bike and the rider.
            return transform.parent != null ? transform.parent : transform;
        }

        void Update()
        {
            if (bike == null)
                return;

            float dt = Time.deltaTime;
            Vector3 position = rigRoot.position;
            float speed = 0f;
            if (hasLastPosition && dt > 1e-5f)
            {
                // Signed along the direction the rider faces, so reversing turns the wheels
                // (and the cranks, which share the clip) backwards instead of skidding.
                Vector3 forward = rider != null ? rider.transform.forward : transform.forward;
                forward.y = 0f;
                Vector3 delta = position - lastRootPosition;
                delta.y = 0f;
                speed = forward.sqrMagnitude > 1e-6f ? Vector3.Dot(delta, forward.normalized) / dt : 0f;
            }
            lastRootPosition = position;
            hasLastPosition = true;
            // A little smoothing hides physics jitter without lagging visibly.
            smoothedSpeed = Mathf.Lerp(smoothedSpeed, speed, 1f - Mathf.Exp(-dt * 10f));
            // Dead zone on the output only: zeroing the filter state itself pinned it at 0
            // whenever one frame's step was smaller than the dead zone (high frame rates),
            // e.g. while the speed crosses zero on the way into reverse.
            float rollingSpeed = Mathf.Abs(smoothedSpeed) < 0.03f ? 0f : smoothedSpeed;

            float circumference = 2f * Mathf.PI * wheelRadius;
            float maxTurns = MaxLoopsPerSecond * BikeCrankTurnsPerLoop;
            float turnsPerSecond = Mathf.Clamp(rollingSpeed / circumference, -maxTurns, maxTurns);
            crankPhase = Mathf.Repeat(crankPhase + turnsPerSecond * dt, 2f);

            // Time is set explicitly every frame (Play), so the speed value only matters
            // for not being 0.
            bike.speed = 1f;
            bike.Play(bikeStateHash, 0, Mathf.Repeat(crankPhase / BikeCrankTurnsPerLoop, 1f));

            if (rider != null)
            {
                if (!riderStateKnown && rider.isInitialized)
                {
                    riderStateHash = rider.GetCurrentAnimatorStateInfo(0).fullPathHash;
                    riderStateKnown = riderStateHash != 0;
                }
                if (riderStateKnown)
                {
                    rider.speed = 1f;
                    rider.Play(riderStateHash, 0, Mathf.Repeat(crankPhase / RiderCrankTurnsPerLoop, 1f));
                }
            }
        }

        void LateUpdate()
        {
            // Belt and braces: nothing else may move the rider off the saddle either.
            if (rider != null)
            {
                rider.transform.localPosition = riderLocalPosition;
                rider.transform.localRotation = riderLocalRotation;
            }
        }

        static Transform FindDeep(Transform parent, string name)
        {
            foreach (Transform child in parent.GetComponentsInChildren<Transform>(true))
                if (child.name == name)
                    return child;
            return null;
        }
    }
}
