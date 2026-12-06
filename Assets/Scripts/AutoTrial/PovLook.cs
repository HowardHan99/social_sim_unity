using UnityEngine;
using UnityEngine.Rendering.PostProcessing;

namespace SEAN.AutoTrial
{
    /// <summary>
    /// Camera look for the busstreet POV (2026-11-18): Post Processing v2 on the POV camera only
    /// (depth and other sensor cameras are untouched). ACES tone mapping with a little exposure
    /// and contrast, scalable ambient obscurance so props and people sit on the ground, a faint
    /// bloom on highlights, and SMAA. Skipped quietly if the package resources are missing.
    /// </summary>
    public static class PovLook
    {
        private const string ResPath = "Packages/com.unity.postprocessing/PostProcessing/PostProcessResources.asset";

        public static void Apply(Camera cam)
        {
            PostProcessResources res = null;
#if UNITY_EDITOR
            res = UnityEditor.AssetDatabase.LoadAssetAtPath<PostProcessResources>(ResPath);
#endif
            if (res == null) { Debug.LogWarning("[PovLook] PostProcessResources not found; POV left unprocessed."); return; }
            cam.allowHDR = true;
            int layer = 31;   // a layer only the volume uses
            var layerComp = cam.gameObject.AddComponent<PostProcessLayer>();
            layerComp.Init(res);
            layerComp.volumeLayer = 1 << layer;
            layerComp.volumeTrigger = cam.transform;
            layerComp.antialiasingMode = PostProcessLayer.Antialiasing.SubpixelMorphologicalAntialiasing;

            var profile = ScriptableObject.CreateInstance<PostProcessProfile>();
            var grading = profile.AddSettings<ColorGrading>();
            grading.enabled.Override(true);
            grading.gradingMode.Override(GradingMode.HighDefinitionRange);
            grading.tonemapper.Override(Tonemapper.ACES);
            grading.postExposure.Override(0.35f);
            grading.contrast.Override(8f);
            grading.saturation.Override(4f);
            var ao = profile.AddSettings<AmbientOcclusion>();
            ao.enabled.Override(true);
            ao.mode.Override(AmbientOcclusionMode.ScalableAmbientObscurance);
            ao.intensity.Override(0.7f);
            ao.radius.Override(0.6f);
            ao.quality.Override(AmbientOcclusionQuality.High);
            var bloom = profile.AddSettings<Bloom>();
            bloom.enabled.Override(false);
            bloom.intensity.Override(0.6f);
            bloom.threshold.Override(1.3f);

            var go = new GameObject("PovLookVolume") { layer = layer };
            var vol = go.AddComponent<PostProcessVolume>();
            vol.isGlobal = true;
            vol.priority = 10f;
            vol.sharedProfile = profile;
            Debug.Log("[PovLook] post-processing on " + cam.name + " (ACES, SAO, SMAA)");
        }
    }
}
