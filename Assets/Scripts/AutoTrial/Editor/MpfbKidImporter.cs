using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace SEAN.AutoTrial
{
    /// <summary>
    /// Turns a child exported from Blender's MPFB2 (MakeHuman, CC0 assets, mixamo_unity rig) into a
    /// Zone A pedestrian prefab next to the Rocketbox ones, so it is usable as an appearance
    /// ("Mpfb_Child_Boy" -> --appearance mpfb_child_boy). The Rocketbox children are ~1.43 m with
    /// adult proportions and read as adults from the robot camera even when scaled down; the MPFB
    /// child (age ~6) has a child's head-to-body ratio.
    ///
    /// Input:  Assets/PedestrianAssets/MPFBKids/{name}/{name}.fbx and Textures/*.png
    /// Output: Materials/ beside the FBX, Assets/Resources/Prefabs/Rocketbox/{prefabName}.prefab
    ///
    /// The FBX is imported as Humanoid. Each mesh gets a Standard material with its diffuse texture
    /// (alpha-cutout for hair, eyebrows and eyelashes). The prefab mirrors Rocketbox Male_Child_01:
    /// the same animator controller and Animator settings, Rigidbody and CapsuleCollider, the
    /// capsule scaled to the child's height.
    /// </summary>
    public static class MpfbKidImporter
    {
        const string Reference = "Assets/Resources/Prefabs/Rocketbox/Male_Child_01.prefab";

        public static string Run(string name, string prefabName)
        {
            string dir = "Assets/PedestrianAssets/MPFBKids/" + name;
            string fbx = dir + "/" + name + ".fbx";
            var importer = (ModelImporter)AssetImporter.GetAtPath(fbx);
            if (importer == null) return "[MpfbKid] no model at " + fbx;
            importer.animationType = ModelImporterAnimationType.Human;
            importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
            importer.importAnimation = false;
            importer.materialImportMode = ModelImporterMaterialImportMode.None;
            importer.SaveAndReimport();
            var avatar = AssetDatabase.LoadAllAssetsAtPath(fbx).OfType<Avatar>().FirstOrDefault();
            if (avatar == null || !avatar.isValid || !avatar.isHuman) return "[MpfbKid] humanoid avatar failed for " + fbx;

            var textures = Directory.GetFiles(dir + "/Textures", "*.png").Select(p => p.Replace('\\', '/')).ToArray();
            foreach (var t in textures.Where(IsCutout))
            {
                var ti = (TextureImporter)AssetImporter.GetAtPath(t);
                if (!ti.alphaIsTransparency) { ti.alphaIsTransparency = true; ti.SaveAndReimport(); }
            }
            Directory.CreateDirectory(dir + "/Materials");

            var root = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(fbx));
            var log = new System.Text.StringBuilder();
            try
            {
                PrefabUtility.UnpackPrefabInstance(root, PrefabUnpackMode.OutermostRoot, InteractionMode.AutomatedAction);
                root.name = prefabName;
                foreach (var r in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    // Blender object names are "<name>.<asset>", e.g. kid_boy.short02.
                    string part = r.name.Contains(".") ? r.name.Substring(r.name.LastIndexOf('.') + 1) : r.name;
                    string tex = TextureFor(part, textures);
                    var mat = MaterialFor(dir + "/Materials/" + part + ".mat", tex, IsCutout(tex ?? part));
                    r.sharedMaterials = Enumerable.Repeat(mat, Mathf.Max(1, r.sharedMaterials.Length)).ToArray();
                    log.Append(part + "=" + (tex == null ? "none" : Path.GetFileName(tex)) + " ");
                }

                var reference = AssetDatabase.LoadAssetAtPath<GameObject>(Reference);
                var animator = root.GetComponent<Animator>() ?? root.AddComponent<Animator>();
                EditorUtility.CopySerialized(reference.GetComponent<Animator>(), animator);
                animator.avatar = avatar;
                var body = root.AddComponent<Rigidbody>();
                EditorUtility.CopySerialized(reference.GetComponent<Rigidbody>(), body);
                var capsule = root.AddComponent<CapsuleCollider>();
                var refCapsule = reference.GetComponent<CapsuleCollider>();
                EditorUtility.CopySerialized(refCapsule, capsule);
                float height = root.GetComponentsInChildren<SkinnedMeshRenderer>().Select(r => r.bounds.max.y).Max() - root.transform.position.y;
                float k = height / Mathf.Max(0.01f, refCapsule.height);
                capsule.height = refCapsule.height * k;
                capsule.center = refCapsule.center * k;
                capsule.radius = refCapsule.radius * Mathf.Sqrt(k);

                string prefabPath = "Assets/Resources/Prefabs/Rocketbox/" + prefabName + ".prefab";
                PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
                return "[MpfbKid] " + prefabPath + " height=" + height.ToString("F2") + " avatar ok; " + log;
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        static bool IsCutout(string path)
        {
            string n = Path.GetFileNameWithoutExtension(path).ToLowerInvariant();
            return n.StartsWith("eyebrow") || n.StartsWith("eyelash") || n.StartsWith("short") || n.StartsWith("long")
                || n.StartsWith("bob") || n.StartsWith("ponytail") || n.StartsWith("braid") || n.StartsWith("afro");
        }

        static string TextureFor(string part, string[] textures)
        {
            string Find(string prefix) => textures.FirstOrDefault(t => Path.GetFileName(t).StartsWith(prefix));
            if (part == "body") return textures.FirstOrDefault(t => Path.GetFileName(t).StartsWith("young_") || Path.GetFileName(t).Contains("skin"));
            if (part.Contains("low-poly") || part.Contains("high-poly")) return Find("brown_eye") ?? textures.FirstOrDefault(t => t.Contains("_eye"));
            return Find(part + "_diffuse") ?? Find(part);
        }

        static Material MaterialFor(string path, string texture, bool cutout)
        {
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null) { mat = new Material(Shader.Find("Standard")); AssetDatabase.CreateAsset(mat, path); }
            mat.mainTexture = texture != null ? AssetDatabase.LoadAssetAtPath<Texture2D>(texture) : null;
            mat.SetFloat("_Glossiness", 0.15f);
            if (cutout)
            {
                mat.SetFloat("_Mode", 1f);
                mat.SetFloat("_Cutoff", 0.5f);
                mat.EnableKeyword("_ALPHATEST_ON");
                mat.SetOverrideTag("RenderType", "TransparentCutout");
                mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.AlphaTest;
            }
            EditorUtility.SetDirty(mat);
            return mat;
        }
    }
}
