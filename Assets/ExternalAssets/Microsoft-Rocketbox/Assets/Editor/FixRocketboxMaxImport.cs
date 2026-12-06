using UnityEngine;
using UnityEditor;

public class FixRocketboxMaxImport : AssetPostprocessor
{
    // Legacy skeleton surgery belongs only to the original avatars.
    // New motions and other providers must keep their authored skeletons.
    private bool IsLegacyRocketbox => assetPath.StartsWith("Assets/ExternalAssets/Microsoft-Rocketbox/Assets/Avatars/", System.StringComparison.Ordinal);
    void OnPostprocessMaterial(Material material)
    {
        if (!IsLegacyRocketbox) return;
        // This fixes two problems with importing 3DSMax materials. The first is that the Max materials
        // assumed that diffuse material was set by the texture, whereas Unity multiplies the texture 
        // colour with the flat colour. 
        material.color = Color.white;
        // Second Unity's transparent  materials still show specular highlights and thus hair looks 
        // like glass sheets. The material mode "Fade" goes to full transparent. 
        if (material.GetFloat("_Mode") == 3f)
            material.SetFloat("_Mode", 2f);
    }

    void OnPostprocessMeshHierarchy(GameObject gameObject)
    {
        if (!IsLegacyRocketbox) return;
        // This function selects only the highest resolution mesh as being activated by default.
        // You might choose another poly level (they are "hipoly", "midpoly", "lowpoly" and "ultralowpoly")
        // to be selected. Or you could choose not to import, by changing OnPreprocessMeshHierarchy
        if (gameObject.name.ToLower().Contains("poly") &&
            !gameObject.name.ToLower().Contains("hipoly"))
            gameObject.SetActive(false);
    }
    
    void OnPreprocessTexture()
    {
        if (!IsLegacyRocketbox) return;
        // This function changes textures that are labelled with "normal" in their title to be loaded as 
        // NormalMaps. This just avoids a warning dialogue box that would otherwise fix it.
        if (assetPath.ToLower().Contains("normal"))
        {
            TextureImporter textureImporter = (TextureImporter)assetImporter;
            textureImporter.textureType = TextureImporterType.NormalMap;
            textureImporter.convertToNormalmap = false;
        }
    }

    void OnPostprocessModel(GameObject g)
    {
        if (!IsLegacyRocketbox) return;

        // Humanoid models imported with their bone hierarchy (Optimize Game Objects off, see
        // SEAN.AutoTrial.RocketboxFaceFix) keep the authored Biped skeleton untouched: the surgery
        // below re-parents thighs/clavicles and overwrites arm rotations (arms straight out, stiff
        // legs), and renaming Bip02 -> Bip01 after the Avatar was mapped on the file's Bip02 names
        // leaves every bone unbound (the children stood frozen). Optimized rigs keep the legacy path.
        var modelImporter = (ModelImporter)assetImporter;
        if (modelImporter.animationType == ModelImporterAnimationType.Human && !modelImporter.optimizeGameObjects) return;

        if (g.transform.Find("Bip02") != null) RenameBip(g);

        //Transform pelvis = g.transform.Find("Bip01").Find("Bip01 Pelvis");

        Transform bip01 = g.transform.Find("Bip01");
        if (bip01 == null) return;
        Transform pelvis = bip01.Find("Bip01 Pelvis");
        if (pelvis == null) return;
        Transform spine2 = pelvis.Find("Bip01 Spine").Find("Bip01 Spine1").Find("Bip01 Spine2");
        Transform RClavicle = spine2.Find("Bip01 Neck").Find("Bip01 R Clavicle");
        Transform LClavicle = spine2.Find("Bip01 Neck").Find("Bip01 L Clavicle");

        pelvis.Find("Bip01 Spine").Find("Bip01 L Thigh").parent = pelvis;
        pelvis.Find("Bip01 Spine").Find("Bip01 R Thigh").parent = pelvis;
        LClavicle.parent = spine2;
        RClavicle.parent = spine2;


        LClavicle.rotation = new Quaternion(-0.7215106f, 0, 0, 0.6924035f);
        RClavicle.rotation = new Quaternion(0, -0.6925546f, 0.721365f, 0);
        LClavicle.Find("Bip01 L UpperArm").rotation = new Quaternion(0, 0, 0, 0);
        RClavicle.Find("Bip01 R UpperArm").rotation = new Quaternion(0, 0, 0, 0);



        // Preserve the configured rig type. Forcing Generic here breaks
        // Humanoid retargeting and contradicts the existing .fbx.meta settings.
    }
    private void RenameBip(GameObject currentBone)
    {
        currentBone.name = currentBone.name.Replace("Bip02", "Bip01");
        for (int i = 0; i < currentBone.transform.childCount; i++)
        {
            RenameBip(currentBone.transform.GetChild(i).gameObject);
        }

    }
}
