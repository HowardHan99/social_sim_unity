using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace SEAN.AutoTrial
{
    /// <summary>
    /// Pedestrian faces tear (chin/lips dragged onto the neck, eyelids shut) as soon as any
    /// animation plays, while the bind pose looks fine. Hit every Rocketbox child, most profession
    /// actors, and the cane / phone / cyclist riders.
    ///
    /// Root cause: these Humanoid models are imported with Optimize Game Objects ON. The facial
    /// bones (jaw, lips, eyelids) are not part of the Humanoid map, so with the hierarchy stripped
    /// their pose comes from the Avatar's internal skeleton defaults, which are wrong for every model
    /// that carries its own auto-generated Avatar. Same failure and same fix as the cyclist rider in
    /// the social_sim_unity project (SessionReview/CyclistRiderFaceFix): keep Humanoid, import with
    /// the bone hierarchy kept, and keep FixRocketboxMaxImport's Biped surgery off those rigs (it
    /// now skips Humanoid models that are not optimized).
    ///
    /// Only prefabs that instantiate the model (nested model prefab) get the hierarchy back. The
    /// flat legacy prefabs (a SkinnedMeshRenderer with no bones plus an Animator sharing
    /// Male_Adult_01Avatar / Female_Adult_02Avatar) were never torn and can only skin through an
    /// optimized rig, so every model they use, including the shared avatar sources, stays optimized.
    ///
    /// Menu: SEAN/Rocketbox/Fix torn faces
    /// -executeMethod SEAN.AutoTrial.RocketboxFaceFix.Apply
    /// </summary>
    public static class RocketboxFaceFix
    {
        // "Rocketbox - Original" is the pre-enhancement archive (only the warehouse/deprecated scenes
        // use it); of it only the wheelchair user is a live pedestrian.
        static readonly string[] PrefabFolders =
        {
            "Assets/Resources/Prefabs/Rocketbox",
            "Assets/Resources/Prefabs/Community-informed Model",
            "Assets/Resources/Prefabs/PedetrainAvatars",
        };
        static readonly string[] ExtraPrefabs = { "Assets/Resources/Prefabs/Rocketbox - Original/Wheelchair_Female.prefab" };

        public static void Apply()
        {
            int changed = Run();
            if (Application.isBatchMode) EditorApplication.Exit(changed >= 0 ? 0 : 1);
        }

        [MenuItem("SEAN/Rocketbox/Fix torn faces")]
        public static int Run()
        {
            var keepOptimized = new SortedSet<string>();   // used by flat prefabs
            var keepHierarchy = new SortedSet<string>();   // instantiated as nested models
            var prefabPaths = AssetDatabase.FindAssets("t:Prefab", PrefabFolders).Select(AssetDatabase.GUIDToAssetPath).Concat(ExtraPrefabs);
            foreach (var prefabPath in prefabPaths)
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
                if (prefab == null) continue;
                foreach (var animator in prefab.GetComponentsInChildren<Animator>(true))
                {
                    string model = ModelSource(animator.gameObject);
                    if (model != null)
                    {
                        keepHierarchy.Add(model);
                        continue;
                    }
                    if (animator.avatar) keepOptimized.Add(AssetDatabase.GetAssetPath(animator.avatar));
                    foreach (var smr in animator.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                        if (smr.sharedMesh) keepOptimized.Add(AssetDatabase.GetAssetPath(smr.sharedMesh));
                }
            }
            keepHierarchy.ExceptWith(keepOptimized);

            var changes = new List<(string path, bool optimize)>();
            foreach (var path in keepOptimized.Concat(keepHierarchy))
            {
                var importer = AssetImporter.GetAtPath(path) as ModelImporter;
                if (importer == null || importer.animationType != ModelImporterAnimationType.Human) continue;
                bool optimize = keepOptimized.Contains(path);
                // Legacy Rocketbox rigs are always re-imported so FixRocketboxMaxImport's current
                // rule (no Biped surgery on unoptimized Humanoids) is applied to them.
                if (importer.optimizeGameObjects != optimize || path.Contains("/Microsoft-Rocketbox/Assets/Avatars/"))
                    changes.Add((path, optimize));
            }

            AssetDatabase.StartAssetEditing();
            try
            {
                foreach (var (path, optimize) in changes)
                {
                    var importer = (ModelImporter)AssetImporter.GetAtPath(path);
                    importer.optimizeGameObjects = optimize;
                    // A hand-authored bone map saved against the optimized, surgery-modified
                    // skeleton does not drive the authored one (children stood frozen); let the
                    // importer map the real hierarchy instead.
                    if (!optimize && path.Contains("/Microsoft-Rocketbox/Assets/Avatars/") && importer.humanDescription.human.Length > 0)
                    {
                        var description = importer.humanDescription;
                        description.human = new HumanBone[0];
                        description.skeleton = new SkeletonBone[0];
                        importer.humanDescription = description;
                        importer.autoGenerateAvatarMappingIfUnspecified = true;
                    }
                    importer.SaveAndReimport();
                }
            }
            finally { AssetDatabase.StopAssetEditing(); }

            foreach (var (path, optimize) in changes)
                Debug.Log("[RocketboxFaceFix] " + (optimize ? "optimize on (flat prefab): " : "optimize off (nested model): ") + path);
            Debug.Log("[RocketboxFaceFix] " + changes.Count + " models re-imported; " + keepHierarchy.Count + " keep their bone hierarchy, "
                + keepOptimized.Count + " stay optimized for flat prefabs.");
            return changes.Count;
        }

        // Path of the model file this GameObject was instantiated from, or null for objects authored
        // directly in the prefab (the flat legacy Rocketbox prefabs).
        static string ModelSource(GameObject go)
        {
            var source = PrefabUtility.GetCorrespondingObjectFromOriginalSource(go);
            if (source == null || source == go) return null;
            string path = AssetDatabase.GetAssetPath(source);
            return AssetImporter.GetAtPath(path) is ModelImporter ? path : null;
        }
    }
}
