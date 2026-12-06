using UnityEditor;
using UnityEditorInternal;
using UnityEngine;

namespace SEAN.AutoTrial
{
    /// <summary>
    /// Rebuilds PhoneUser_Ped.prefab (in place, so its GUID and the PhoneUserContainer reference
    /// survive) on a body that has real bones. The previous body was the flat
    /// Rocketbox/Female_Adult_05.prefab (SkinnedMeshRenderer with no bone transforms), so
    /// AttachPropToHand never found "Bip01 R Hand" and the iPhone stayed unattached at the hip
    /// with its 3.7532x scale override -- the "model looks weird" / 3.7532x defect in
    /// docs/SPECIAL_PEDESTRIAN_SETUP.md 7.8.
    ///
    /// New layout: root = the Phone User folder's "Female_Adult_05 1.fbx" model (unoptimized,
    /// full Bip01 hierarchy) with the shared Female_Adult_02Avatar (its own hand-made avatar tears
    /// the face), the flat prefab's root Rigidbody + CapsuleCollider copied over unchanged so
    /// physics/trigger behaviour matches the S21-verified prefab, and the iPhone attached with the
    /// AttachPropToHand values verified on the old Phone_User.prefab.
    ///
    /// Menu: SEAN/Rocketbox/Rebuild PhoneUser_Ped on boned body
    /// </summary>
    public static class PhoneUserPedBuilder
    {
        const string OutPath = "Assets/Resources/Prefabs/PedetrainAvatars/PhoneUser_Ped.prefab";
        const string PhoneDir = "Assets/Resources/Prefabs/Community-informed Model/Phone User";
        const string BodyFbx = PhoneDir + "/Female_Adult_05 1.fbx";
        const string PhoneFbx = PhoneDir + "/Apple iphone 12 pro max.fbx";
        const string FlatBody = "Assets/Resources/Prefabs/Rocketbox/Female_Adult_05.prefab";
        const string SharedAvatarGuid = "b706f2514495b41c6b4c0b4a5c6e9ca6"; // Female_Adult_02Avatar

        [MenuItem("SEAN/Rocketbox/Rebuild PhoneUser_Ped on boned body")]
        public static string Run()
        {
            var bodyAsset = AssetDatabase.LoadAssetAtPath<GameObject>(BodyFbx);
            var phoneAsset = AssetDatabase.LoadAssetAtPath<GameObject>(PhoneFbx);
            var flat = AssetDatabase.LoadAssetAtPath<GameObject>(FlatBody);
            var avatar = AssetDatabase.LoadAssetAtPath<Avatar>(AssetDatabase.GUIDToAssetPath(SharedAvatarGuid));
            if (!bodyAsset || !phoneAsset || !flat || !avatar)
                return "BUILDPHONE missing input: body=" + bodyAsset + " phone=" + phoneAsset + " flat=" + flat + " avatar=" + avatar;

            var root = (GameObject)PrefabUtility.InstantiatePrefab(bodyAsset);
            try
            {
                root.name = "PhoneUser_Ped";
                root.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);

                var animator = root.GetComponent<Animator>() ?? root.AddComponent<Animator>();
                var flatAnimator = flat.GetComponent<Animator>();
                animator.avatar = avatar;
                if (flatAnimator)
                {
                    animator.applyRootMotion = flatAnimator.applyRootMotion;
                    animator.cullingMode = flatAnimator.cullingMode;
                    animator.updateMode = flatAnimator.updateMode;
                }

                foreach (var src in new Component[] { flat.GetComponent<Rigidbody>(), flat.GetComponent<CapsuleCollider>() })
                    if (src && ComponentUtility.CopyComponent(src))
                        ComponentUtility.PasteComponentAsNew(root);

                var phone = (GameObject)PrefabUtility.InstantiatePrefab(phoneAsset);
                phone.transform.SetParent(root.transform, false);
                phone.transform.localPosition = new Vector3(0.36176f, 0.95836f, 0.12294f);
                phone.transform.localScale = Vector3.one * 3.7532f;

                var attach = root.AddComponent<IVI.AttachPropToHand>();
                attach.prop = phone.transform;
                attach.handBone = HumanBodyBones.RightHand;
                attach.autoTagBoneName = "Bip01 R Hand";
                attach.localPosition = new Vector3(-0.1f, 0.05f, 0.004f);
                attach.localEulerAngles = new Vector3(-100f, 100f, 100f);
                attach.localScale = Vector3.one * 4f;
                attach.applyLocalScale = true;
                attach.align = IVI.AttachPropToHand.AlignMode.Pivot;
                attach.alignOffset = Vector3.zero;
                attach.sweepWhileWalking = false;

                PrefabUtility.SaveAsPrefabAsset(root, OutPath);
                return "BUILDPHONE wrote " + OutPath + " (body " + BodyFbx + ", avatar " + avatar.name + ")";
            }
            finally { Object.DestroyImmediate(root); }
        }
    }
}
