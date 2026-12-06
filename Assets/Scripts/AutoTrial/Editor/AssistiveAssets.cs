using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace SEAN.AutoTrial
{
    /// <summary>Builds Resources/Animators/SitIdle.controller for AssistiveBehaviour (wheelchair users and riders):
    /// one looping sit-idle state (IVI MVN Sit_Idle_01, humanoid) plus every parameter of the pedestrians'
    /// locomotion controller, so the agent's per-frame SetFloat/SetBool calls find their parameters.
    ///   Unity -batchmode -executeMethod SEAN.AutoTrial.AssistiveAssets.BuildSitController -quit</summary>
    public static class AssistiveAssets
    {
        const string ClipFbx = "Assets/IVI/Animations/MVN/sit/Sit_Idle_01.fbx";
        const string Out = "Assets/Resources/Animators/SitIdle.controller";
        const string Template = "Assets/Resources/Prefabs/Rocketbox/Male_Adult_01.prefab";

        public static void BuildSitController()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Out));
            var clip = AssetDatabase.LoadAllAssetsAtPath(ClipFbx).OfType<AnimationClip>().FirstOrDefault(c => !c.name.StartsWith("__preview"));
            if (clip == null) { Debug.LogError("[Assist] no clip in " + ClipFbx); return; }
            AssetDatabase.DeleteAsset(Out);
            var ctl = AnimatorController.CreateAnimatorControllerAtPath(Out);
            var tmpl = AssetDatabase.LoadAssetAtPath<GameObject>(Template).GetComponent<Animator>().runtimeAnimatorController as AnimatorController;
            if (tmpl != null)
            {
                foreach (var p in tmpl.parameters) { if (ctl.parameters.All(x => x.name != p.name)) { ctl.AddParameter(p.name, p.type); } }
            }
            var sm = ctl.layers[0].stateMachine;
            var st = sm.AddState("SitIdle");
            st.motion = clip;
            st.writeDefaultValues = true;
            sm.defaultState = st;
            // loop the idle
            var settings = AnimationUtility.GetAnimationClipSettings(clip);
            if (!settings.loopTime)
            {
                var imp = (ModelImporter)AssetImporter.GetAtPath(ClipFbx);
                var clips = imp.clipAnimations.Length > 0 ? imp.clipAnimations : imp.defaultClipAnimations;
                foreach (var c in clips) { c.loopTime = true; }
                imp.clipAnimations = clips;
                imp.SaveAndReimport();
            }
            AssetDatabase.SaveAssets();
            Debug.Log($"[Assist] built {Out} with {clip.name} ({ctl.parameters.Length} parameters)");
        }
    }
}
