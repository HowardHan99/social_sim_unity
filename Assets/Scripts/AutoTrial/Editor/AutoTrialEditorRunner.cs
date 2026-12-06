using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SEAN.AutoTrial
{
    /// <summary>
    /// -executeMethod target for batchmode trial runs:
    ///   Unity -batchmode -executeMethod SEAN.AutoTrial.AutoTrialEditorRunner.EnterPlay -trialConfig <path>
    /// Deliberately never paired with -quit on the Unity command line -- AutoTrialBootstrap/
    /// TrialController own the exit (EditorApplication.Exit(0/1)) once the trial finishes or a
    /// setup step fails, so the editor process itself is what ends the batchmode invocation.
    /// </summary>
    public static class AutoTrialEditorRunner
    {
        // Confirmed via recon (2026-07-15) as the active development scene: most recently
        // modified, contains ConfigurableSpawnerRoot, matches the exported nav map. A fresh
        // batchmode Editor session does not reliably reopen whichever scene was last open in the
        // GUI -- observed opening a stale Temp/__Backupscenes/*.backup instead (no SEAN singleton
        // in it), which made AutoTrialBootstrap time out waiting for SEAN.instance. Opening the
        // scene explicitly here removes that nondeterminism without touching any scene file.
        private const string TargetScenePath = "Assets/Scenes/SEAN/Outdoor.unity";

        public static void EnterPlay()
        {
            Scene active = EditorSceneManager.GetActiveScene();
            if (active.path != TargetScenePath)
            {
                Debug.Log("[AutoTrial] active scene is '" + active.path + "', opening " + TargetScenePath + " instead.");
                EditorSceneManager.OpenScene(TargetScenePath, OpenSceneMode.Single);
            }
            if (System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-keepSceneCrowd") < 0)
                DeactivateSceneCrowdSpawners();
            EditorApplication.isPlaying = true;
        }

        // Crowd/demo spawners added to Outdoor.unity after the AutoTrial pipeline was built
        // (Assets/Scripts/Custom). Several spawn in Awake/OnEnable, before
        // AutoTrialBootstrap's runtime hygiene pass, and their clones aren't INavigable, so the
        // census never removes them: trials showed a scooter user, a wheelchair user and a group of
        // adults in front of the robot. Deactivating the host objects in edit mode, before play,
        // keeps them from ever running. Not saved -- the scene file is untouched.
        private static readonly string[] SceneCrowdSpawnerTypes =
        {
            "DynamicAttentionGroupSpawner", "DynamicMovingAttentionGroupSpawner_WJC_SAFE_SlotFlip",
            "MovingSocialGroupSpawner_WJC_SlotFlip", "StaticSocialGroupSpawner", "InspectorPedestrianDemo",
            "PopulationScenarioGenerator", "SpecialPopulationSpawner", "StationaryInspectorPedestrian",
        };

        private static void DeactivateSceneCrowdSpawners()
        {
            int count = 0;
            foreach (var mb in Object.FindObjectsOfType<MonoBehaviour>(true))
            {
                if (mb == null || System.Array.IndexOf(SceneCrowdSpawnerTypes, mb.GetType().Name) < 0)
                    continue;
                // Only hosts that carry nothing but the spawner, so nothing else gets switched off.
                if (mb.GetComponents<Component>().Length > 2)
                {
                    mb.enabled = false;
                    Debug.LogWarning("[AutoTrial] crowd spawner " + mb.GetType().Name + " on shared object '" + mb.name + "': component disabled only.");
                }
                else
                {
                    mb.gameObject.SetActive(false);
                }
                count++;
            }
            Debug.Log("[AutoTrial] scene crowd: deactivated " + count + " crowd/demo spawner(s) before play (-keepSceneCrowd skips this).");
        }
    }
}
