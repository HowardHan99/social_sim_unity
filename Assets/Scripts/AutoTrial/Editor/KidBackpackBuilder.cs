using System.IO;
using UnityEditor;
using UnityEngine;

namespace SEAN.AutoTrial
{
    /// <summary>
    /// Builds school-kid variants of the four Rocketbox children: each wears a backpack (simple
    /// box body, front pocket, top handle and shoulder straps in a per-child colour) attached to the
    /// chest bone by IVI.AttachPropToHand, so a child reads as a schoolchild at street distance.
    /// The Female/MaleChildContainer avatar lists are pointed at these variants, replacing the
    /// cartoon Community-informed children.
    ///
    /// Output: Assets/Resources/Prefabs/Kids/{name}_Backpack.prefab (+ Materials/)
    /// Menu: SEAN/Rocketbox/Build school-kid variants
    /// -executeMethod SEAN.AutoTrial.KidBackpackBuilder.Apply
    /// </summary>
    public static class KidBackpackBuilder
    {
        const string OutDir = "Assets/Resources/Prefabs/Kids";
        const string Source = "Assets/Resources/Prefabs/Rocketbox";

        static readonly (string name, Color color, bool female)[] Kids =
        {
            ("Female_Child_01", new Color(0.85f, 0.18f, 0.32f), true),
            ("Female_Child_02", new Color(0.55f, 0.30f, 0.75f), true),
            ("Male_Child_01", new Color(0.18f, 0.60f, 0.28f), false),
            ("Male_Child_02", new Color(0.95f, 0.62f, 0.10f), false),
        };

        public static void Apply()
        {
            Run();
            if (Application.isBatchMode) EditorApplication.Exit(0);
        }

        [MenuItem("SEAN/Rocketbox/Build school-kid variants")]
        public static void Run()
        {
            Directory.CreateDirectory(OutDir + "/Materials");
            var female = new System.Collections.Generic.List<GameObject>();
            var male = new System.Collections.Generic.List<GameObject>();
            foreach (var (name, color, isFemale) in Kids)
            {
                var src = AssetDatabase.LoadAssetAtPath<GameObject>(Source + "/" + name + ".prefab");
                if (src == null) { Debug.LogError("[KidBackpackBuilder] missing " + name); continue; }
                var root = (GameObject)PrefabUtility.InstantiatePrefab(src);
                try
                {
                    var bag = BuildBackpack(name, color);
                    bag.transform.SetParent(root.transform, false);
                    var attach = root.AddComponent<IVI.AttachPropToHand>();
                    attach.prop = bag.transform;
                    attach.handBone = HumanBodyBones.Chest;
                    attach.autoTagBoneName = "Bip01 Spine2";
                    attach.localPosition = Vector3.zero;
                    attach.localEulerAngles = Vector3.zero;
                    attach.applyLocalScale = false;
                    attach.levelToBody = true;
                    attach.align = IVI.AttachPropToHand.AlignMode.BoundsCenterToBone;
                    // Behind the back, slightly below the chest joint (body axes: z forward).
                    attach.alignOffset = new Vector3(0f, -0.06f, -0.16f);
                    attach.sweepWhileWalking = false;
                    var path = OutDir + "/" + name + "_Backpack.prefab";
                    var saved = PrefabUtility.SaveAsPrefabAsset(root, path);
                    (isFemale ? female : male).Add(saved);
                    Debug.Log("[KidBackpackBuilder] wrote " + path);
                }
                finally { Object.DestroyImmediate(root); }
            }
            SetAvatars("Assets/Resources/Prefabs/FemaleChildContainer.prefab", female.ToArray());
            SetAvatars("Assets/Resources/Prefabs/MaleChildContainer.prefab", male.ToArray());
            AssetDatabase.SaveAssets();
        }

        static GameObject BuildBackpack(string kid, Color color)
        {
            var body = Mat(kid + "_Bag", color, 0.25f);
            var trim = Mat(kid + "_BagTrim", Color.Lerp(color, Color.black, 0.55f), 0.15f);
            var bag = new GameObject("Backpack");
            // Sizes in metres for a ~1.45 m child: 30 cm wide, 38 cm tall, 14 cm deep.
            Part(bag, "Body", PrimitiveType.Cube, new Vector3(0, 0, 0), new Vector3(0.30f, 0.38f, 0.14f), body);
            Part(bag, "Lid", PrimitiveType.Cylinder, new Vector3(0, 0.19f, 0), new Vector3(0.14f, 0.15f, 0.07f), body, Quaternion.Euler(0, 0, 90));
            Part(bag, "Pocket", PrimitiveType.Cube, new Vector3(0, -0.07f, -0.085f), new Vector3(0.24f, 0.17f, 0.04f), trim);
            Part(bag, "Handle", PrimitiveType.Cube, new Vector3(0, 0.27f, 0.02f), new Vector3(0.09f, 0.02f, 0.02f), trim);
            Part(bag, "StrapL", PrimitiveType.Cube, new Vector3(-0.09f, 0.04f, 0.085f), new Vector3(0.04f, 0.38f, 0.015f), trim, Quaternion.Euler(8, 0, 0));
            Part(bag, "StrapR", PrimitiveType.Cube, new Vector3(0.09f, 0.04f, 0.085f), new Vector3(0.04f, 0.38f, 0.015f), trim, Quaternion.Euler(8, 0, 0));
            return bag;
        }

        static void Part(GameObject parent, string name, PrimitiveType type, Vector3 pos, Vector3 scale, Material mat, Quaternion? rot = null)
        {
            var go = GameObject.CreatePrimitive(type);
            go.name = name;
            Object.DestroyImmediate(go.GetComponent<Collider>());
            go.transform.SetParent(parent.transform, false);
            go.transform.localPosition = pos;
            go.transform.localRotation = rot ?? Quaternion.identity;
            go.transform.localScale = scale;
            go.GetComponent<Renderer>().sharedMaterial = mat;
        }

        static Material Mat(string name, Color color, float smoothness)
        {
            var path = OutDir + "/Materials/" + name + ".mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null) { mat = new Material(Shader.Find("Standard")); AssetDatabase.CreateAsset(mat, path); }
            mat.color = color;
            mat.SetFloat("_Glossiness", smoothness);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        static void SetAvatars(string containerPath, GameObject[] avatars)
        {
            if (avatars.Length == 0) return;
            var root = PrefabUtility.LoadPrefabContents(containerPath);
            try
            {
                var appearance = root.GetComponentInChildren<global::SEAN.Scenario.Agents.AppearanceAvatar>(true);
                appearance.avatars = avatars;
                PrefabUtility.SaveAsPrefabAsset(root, containerPath);
                Debug.Log("[KidBackpackBuilder] " + containerPath + " avatars -> " + avatars.Length + " school-kid variants");
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }
    }
}
