using UnityEngine;

namespace IVI
{
    /// <summary>
    /// Plants the cyclist's feet on the bike's pedals with foot IK (knees hinted forward),
    /// so the legs follow the crank exactly whatever the rider clip does. Lives on the
    /// rider's Animator object (OnAnimatorIK only reaches that object) and is added by
    /// <see cref="BikePedalDriver"/>. Needs IK Pass on the rider controller layer (on in
    /// CyclistController).
    /// </summary>
    [RequireComponent(typeof(Animator))]
    public class RiderPedalIK : MonoBehaviour
    {
        [Tooltip("Ankle height above the pedal axle (the IK target is the ankle, not the sole).")]
        public float ankleAbovePedal = 0.08f;

        [HideInInspector] public BikePedalDriver driver;

        Animator animator;

        void Awake()
        {
            animator = GetComponent<Animator>();
        }

        void OnAnimatorIK(int layerIndex)
        {
            if (driver == null || animator == null || driver.PedalLeft == null || driver.PedalRight == null)
                return;

            Vector3 up = driver.transform.up;
            Plant(AvatarIKGoal.LeftFoot, AvatarIKHint.LeftKnee, driver.PedalLeft.position + up * ankleAbovePedal);
            Plant(AvatarIKGoal.RightFoot, AvatarIKHint.RightKnee, driver.PedalRight.position + up * ankleAbovePedal);
        }

        void Plant(AvatarIKGoal goal, AvatarIKHint hint, Vector3 target)
        {
            animator.SetIKPositionWeight(goal, 1f);
            animator.SetIKPosition(goal, target);

            // Knees point forward over the pedals, not splayed out.
            Vector3 forward = animator.bodyRotation * Vector3.forward;
            forward.y = 0f;
            forward.Normalize();
            Vector3 hip = animator.GetBoneTransform(goal == AvatarIKGoal.LeftFoot ? HumanBodyBones.LeftUpperLeg : HumanBodyBones.RightUpperLeg).position;
            animator.SetIKHintPositionWeight(hint, 0.8f);
            animator.SetIKHintPosition(hint, Vector3.Lerp(hip, target, 0.5f) + forward * 0.5f + Vector3.up * 0.1f);
        }
    }
}
