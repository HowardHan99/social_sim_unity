using System;
using UnityEngine;

namespace SEAN.AutoTrial
{
    [DefaultExecutionOrder(600)]
    public class RocketboxMotionApplier : MonoBehaviour
    {
        public string motionId;
        void Start()
        {
            try
            {
                var motion = RocketboxMotionLibrary.Find(motionId);
                var animator = IVI.AvatarAnimatorUtility.GetLocomotionAnimator(gameObject);
                if (animator == null || animator.avatar == null || !animator.avatar.isHuman || !animator.avatar.isValid)
                    throw new InvalidOperationException("Actor requires a valid Humanoid Avatar.");
                animator.runtimeAnimatorController = RocketboxMotionLibrary.Build(animator.runtimeAnimatorController, motion);
                var scaler = GetComponent<S32AnimatorSpeedScaler>();
                if (scaler != null)
                {
                    scaler.referenceSpeedMps = motion.locomotion ? motion.authoredSpeed : 0f;
                    scaler.referenceSpeedMpsExplicit = true;
                }
                Debug.Log("[Rocketbox] Installed " + motionId + "; existing state machine retained.");
            }
            catch (Exception e) { AutoTrialBootstrap.Fail("Rocketbox motion: " + e.Message); }
        }
    }
}
