using UnityEditor;
using UnityEngine;

namespace SEAN.AutoTrial.EditorTools
{
    /// <summary>
    /// Import settings for the props, ground textures and skies copied from the UrbanSim export
    /// (Assets/ExternalAssets/UrbanSim, see its Props/props.json): *_Normal maps as normal maps,
    /// ground textures repeat with anisotropic filtering, HDR skies as 2D lat-long textures for the
    /// Skybox/Panoramic shader, and the FBX props without animation, rigs or cameras.
    /// </summary>
    public class UrbanSimImport : AssetPostprocessor
    {
        private const string Root = "Assets/ExternalAssets/UrbanSim/";

        void OnPreprocessTexture()
        {
            if (!assetPath.StartsWith(Root)) { return; }
            var ti = (TextureImporter)assetImporter;
            if (assetPath.Contains("/Ground/"))
            {
                ti.wrapMode = TextureWrapMode.Repeat;
                ti.anisoLevel = 8;
                ti.mipmapEnabled = true;
                ti.maxTextureSize = 2048;
                if (assetPath.Contains("_Normal")) { ti.textureType = TextureImporterType.NormalMap; }
            }
            else if (assetPath.Contains("/Skies/"))
            {
                ti.textureShape = TextureImporterShape.Texture2D;
                ti.wrapModeU = TextureWrapMode.Repeat;
                ti.wrapModeV = TextureWrapMode.Clamp;
                ti.mipmapEnabled = false;
                ti.maxTextureSize = 4096;
                ti.textureCompression = TextureImporterCompression.Uncompressed;
            }
        }

        void OnPreprocessModel()
        {
            if (!assetPath.StartsWith(Root)) { return; }
            var mi = (ModelImporter)assetImporter;
            mi.importAnimation = false;
            mi.animationType = ModelImporterAnimationType.None;
            mi.importCameras = false;
            mi.importLights = false;
            mi.materialImportMode = ModelImporterMaterialImportMode.ImportViaMaterialDescription;
            mi.isReadable = false;
        }
    }
}
