using System.IO;
using UnityEditor;
using UnityEngine;

namespace SEAN.AutoTrial
{
    /// <summary>
    /// Assembles the AE_New_York residential street (copied from the social_sim_unity backup) into
    /// one environment prefab. SidewalkEnvironment.prefab holds the buildings, props and road
    /// markings but not the ground; the asphalt and sidewalk surfaces are the pack's
    /// Optimized_Scene_01..05 meshes, authored in the same coordinate frame, so they are added at
    /// their own positions. Ground meshes get MeshColliders so NavMesh baking and ground snapping
    /// find a surface.
    ///
    /// Output: Assets/Environments/Prefabs/ResidentialNY.prefab
    /// Menu: SEAN/Environments/Build residential (AE New York)
    /// </summary>
    public static class ResidentialEnvironmentBuilder
    {
        const string Pack = "Assets/SidewalkEnvironment";
        const string OutPath = "Assets/Environments/Prefabs/ResidentialNY.prefab";

        [MenuItem("SEAN/Environments/Build residential (AE New York)")]
        public static string Run()
        {
            var root = new GameObject("ResidentialNY");
            try
            {
                var buildings = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(Pack + "/SidewalkEnvironment.prefab"));
                buildings.transform.SetParent(root.transform, false);

                var ground = new GameObject("Ground");
                ground.transform.SetParent(root.transform, false);
                for (int i = 1; i <= 5; i++)
                {
                    var src = AssetDatabase.LoadAssetAtPath<GameObject>(Pack + "/AE_New_York/Prefabs/Optimized_Scene_0" + i + ".prefab");
                    if (src == null) continue;
                    var piece = (GameObject)PrefabUtility.InstantiatePrefab(src);
                    piece.transform.SetParent(ground.transform, false);
                    foreach (var mf in piece.GetComponentsInChildren<MeshFilter>(true))
                        if (!mf.GetComponent<Collider>()) mf.gameObject.AddComponent<MeshCollider>().sharedMesh = mf.sharedMesh;
                    GameObjectUtility.SetStaticEditorFlags(piece, StaticEditorFlags.NavigationStatic | StaticEditorFlags.BatchingStatic);
                }

                Directory.CreateDirectory(Path.GetDirectoryName(OutPath));
                PrefabUtility.SaveAsPrefabAsset(root, OutPath);
                Debug.Log("[ResidentialEnvironmentBuilder] wrote " + OutPath);
                return OutPath;
            }
            finally { Object.DestroyImmediate(root); }
        }
    }
}
