using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace SEAN.AutoTrial
{
    /// <summary>
    /// WeatherOutfit grows clothing shells from each pedestrian's skinned mesh at runtime, which needs
    /// the mesh vertices on the CPU. Turns on Read/Write for every model the pedestrian prefabs in
    /// Resources/Prefabs/Rocketbox use (import setting only; GUIDs unchanged).
    ///   Unity -batchmode -projectPath ... -executeMethod SEAN.AutoTrial.OutfitMeshReadable.Run -quit
    /// </summary>
    public static class OutfitMeshReadable
    {
        public static void Run()
        {
            var models = new HashSet<string>();
            foreach (string guid in AssetDatabase.FindAssets("t:Prefab", new[] { "Assets/Resources/Prefabs" }))
            {
                string p = AssetDatabase.GUIDToAssetPath(guid);
                foreach (string d in AssetDatabase.GetDependencies(p, true))
                {
                    if (d.EndsWith(".fbx", System.StringComparison.OrdinalIgnoreCase) || d.EndsWith(".glb", System.StringComparison.OrdinalIgnoreCase)) { models.Add(d); }
                }
            }
            int changed = 0;
            AssetDatabase.StartAssetEditing();
            try
            {
                foreach (string m in models.OrderBy(x => x))
                {
                    var mi = AssetImporter.GetAtPath(m) as ModelImporter;
                    if (mi == null || mi.isReadable || mi.animationType != ModelImporterAnimationType.Human) { continue; }
                    mi.isReadable = true;
                    mi.SaveAndReimport();
                    changed++;
                }
            }
            finally { AssetDatabase.StopAssetEditing(); }
            AssetDatabase.SaveAssets();
            Debug.Log("[OutfitMeshReadable] " + models.Count + " models, " + changed + " switched to Read/Write");
        }
    }
}
