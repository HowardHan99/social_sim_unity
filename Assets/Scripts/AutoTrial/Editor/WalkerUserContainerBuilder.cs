using UnityEditor;
using UnityEngine;

namespace SEAN.AutoTrial
{
    /// <summary>
    /// Builds WalkerUserContainer.prefab, the AutoTrial "older_adult" appearance: the walker-frame
    /// elderly man copied from the social_sim_unity backup (Community-informed Model/Walker User).
    /// Set up like the wheelchair container: animationController left null so the avatar keeps its
    /// own WalkerController (arms on the walker; a locomotion blend tree would swing them off it),
    /// and directVelocityDrive on, since that holding-walk clip's root motion does not follow the
    /// commanded velocity.
    ///
    /// Output: Assets/Resources/Prefabs/WalkerUserContainer.prefab
    /// Menu: SEAN/AutoTrial/Build WalkerUserContainer
    /// </summary>
    public static class WalkerUserContainerBuilder
    {
        const string AvatarPath = "Assets/Resources/Prefabs/Community-informed Model/Walker User/Walker_User.prefab";
        const string OutPath = "Assets/Resources/Prefabs/WalkerUserContainer.prefab";

        const string Dir = "Assets/Resources/Prefabs/Community-informed Model/Walker User";
        // The holding-walk clip keeps the hands at ~1.12 m; the walker mesh is 0.94 m tall at scale 10.
        const float WalkerHeightScale = 10f * 1.12f / 0.94f;

        /// <summary>
        /// Avatar fixes: man.fbx's embedded material emits its own albedo at full white (the orange,
        /// over-exposed look), so it is remapped to the folder's Material_1.mat with emission off; and
        /// the walker frame is stretched vertically so its handles meet the hands.
        /// </summary>
        static string FixAvatar()
        {
            var mat = AssetDatabase.LoadAssetAtPath<Material>(Dir + "/Material_1.mat");
            // Its saved _MainTex points at a texture that is not in the project; the embedded
            // material used texture_0.png.
            mat.mainTexture = AssetDatabase.LoadAssetAtPath<Texture2D>(Dir + "/texture_0.png");
            mat.SetTexture("_EmissionMap", null);
            mat.DisableKeyword("_EMISSION");
            mat.SetColor("_EmissionColor", Color.black);
            mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.EmissiveIsBlack;
            EditorUtility.SetDirty(mat);

            var importer = (ModelImporter)AssetImporter.GetAtPath(Dir + "/man.fbx");
            importer.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), "Material_1"), mat);
            importer.SaveAndReimport();

            var root = PrefabUtility.LoadPrefabContents(AvatarPath);
            try
            {
                // The walker's top-level transform under the root (the folding-walker mesh's ancestor).
                Transform walker = null;
                foreach (var r in root.GetComponentsInChildren<MeshRenderer>(true))
                    if (r.GetComponent<MeshFilter>()?.sharedMesh != null && r.sharedMaterial != null && r.sharedMaterial.name == "Object001Mat")
                        walker = r.transform;
                if (walker == null) return "no walker mesh in " + AvatarPath;
                while (walker.parent != root.transform) walker = walker.parent;
                var s = walker.localScale;
                // Height follows width so a re-run doesn't keep stretching it.
                walker.localScale = new Vector3(s.x, s.x * WalkerHeightScale / 10f, s.z);
                Debug.Log("[WalkerUserContainerBuilder] scaled " + walker.name + " " + s + " -> " + walker.localScale);
                // ManualWheelchairController / TrackedObject from the backup project don't exist here,
                // and a prefab with missing scripts won't save.
                foreach (var t in root.GetComponentsInChildren<Transform>(true))
                    GameObjectUtility.RemoveMonoBehavioursWithMissingScript(t.gameObject);
                PrefabUtility.SaveAsPrefabAsset(root, AvatarPath);
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
            AssetDatabase.SaveAssets();
            return "emission off, walker y-scale " + WalkerHeightScale.ToString("F2");
        }

        [MenuItem("SEAN/AutoTrial/Build WalkerUserContainer")]
        public static string Run()
        {
            var fix = FixAvatar();
            var avatar = AssetDatabase.LoadAssetAtPath<GameObject>(AvatarPath);
            if (avatar == null) return "missing " + AvatarPath;
            var root = new GameObject("WalkerUserContainer");
            try
            {
                var appearance = root.AddComponent<global::SEAN.Scenario.Agents.AppearanceAvatar>();
                appearance.animationController = null;
                appearance.avatars = new[] { avatar };
                appearance.directVelocityDrive = true;
                PrefabUtility.SaveAsPrefabAsset(root, OutPath);
                return "wrote " + OutPath + " (" + fix + ")";
            }
            finally { Object.DestroyImmediate(root); }
        }
    }
}
