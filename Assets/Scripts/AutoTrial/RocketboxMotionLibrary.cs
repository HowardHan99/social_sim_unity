using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace SEAN.AutoTrial
{
    [Serializable]
    public class RocketboxMotion
    {
        public string id;
        public AnimationClip clip;
        public bool locomotion;
        public string requiredProp;
        public float authoredSpeed;
    }

    public class RocketboxMotionLibrary : ScriptableObject
    {
        public const string ResourcePath = "Rocketbox/MotionLibrary";
        public string upstreamCommit;
        public RocketboxMotion[] motions = new RocketboxMotion[0];

        public static RocketboxMotion Find(string id)
        {
            var library = Resources.Load<RocketboxMotionLibrary>(ResourcePath);
            if (library == null) throw new InvalidOperationException("Rocketbox library missing. Run SEAN > Rocketbox > Build enhancement.");
            var result = library.motions.SingleOrDefault(m => m.id == id);
            if (result == null || result.clip == null || !result.clip.humanMotion)
                throw new InvalidOperationException("Unknown or invalid Rocketbox motion: " + id);
            return result;
        }

        public static void Validate(AutoTrialConfig config, string zone)
        {
            if (string.IsNullOrEmpty(config.rocketboxMotion)) return;
            if (zone != "A" || !string.IsNullOrEmpty(config.mixamoClip) || config.carriedBox)
                throw new InvalidOperationException("rocketboxMotion requires a generic Rocketbox actor and cannot be combined with mixamoClip/carriedBox.");
            var motion = Find(config.rocketboxMotion);
            if (!motion.locomotion && config.pedMotion != "standing")
                throw new InvalidOperationException("Stationary Rocketbox motion requires pedMotion=standing.");
            if (!string.IsNullOrEmpty(motion.requiredProp) && !config.rocketboxPropsStaged)
                throw new InvalidOperationException("Stage and verify the required prop (" + motion.requiredProp + "), then set rocketboxPropsStaged=true. Props are not auto-created.");
        }

        // Clip identity overrides preserve the original controller's reactions, parameters and turns.
        public static AnimatorOverrideController Build(RuntimeAnimatorController controller, RocketboxMotion motion)
        {
            if (controller == null) throw new InvalidOperationException("Actor has no locomotion controller.");
            var names = motion.locomotion ? new[] { "HumanoidWalk", "Walk" } : new[] { "HumanoidIdle", "Idle" };
            var matches = controller.animationClips.Distinct().Where(c => names.Contains(c.name)).ToArray();
            if (matches.Length != 1) throw new InvalidOperationException("Expected exactly one " + (motion.locomotion ? "walk" : "idle") + " clip in " + controller.name);
            var result = new AnimatorOverrideController(controller);
            result.name = "Rocketbox_" + motion.id;
            var pairs = new List<KeyValuePair<AnimationClip, AnimationClip>>();
            result.GetOverrides(pairs);
            for (int i = 0; i < pairs.Count; i++)
                if (pairs[i].Key == matches[0] || pairs[i].Value == matches[0])
                    pairs[i] = new KeyValuePair<AnimationClip, AnimationClip>(pairs[i].Key, motion.clip);
            result.ApplyOverrides(pairs);
            return result;
        }
    }
}
