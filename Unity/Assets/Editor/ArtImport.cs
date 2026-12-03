using System.IO;
using UnityEditor;
using UnityEngine;

namespace CoinChain.EditorTools
{
    /// <summary>
    /// Import settings for the art Tools/import-art.py writes into Assets/Art/Resources/CoinChainUI: atlas pages
    /// (atlas_N.png) are plain textures (the game cuts sprites out of them from ui.json at run time), no mipmaps, bilinear,
    /// clamped, ASTC 6x6 on WebGL (about 3.6 bits per pixel). Backgrounds are JPEG bytes (TextAssets) decoded on first use.
    /// Nothing is hand-set in the editor: re-running the importer and building restyles the game.
    /// </summary>
    public sealed class ArtImport : AssetPostprocessor
    {
        public const string ArtDir = "Assets/Art/Resources/CoinChainUI";

        void OnPreprocessTexture()
        {
            string p = assetPath.Replace('\\', '/');
            if (!p.StartsWith(ArtDir + "/") || !p.EndsWith(".png")) return;
            var ti = (TextureImporter)assetImporter;
            ti.textureType = TextureImporterType.Default;
            ti.mipmapEnabled = false;
            ti.filterMode = FilterMode.Bilinear;
            ti.wrapMode = TextureWrapMode.Clamp;
            ti.alphaIsTransparency = true;
            ti.alphaSource = TextureImporterAlphaSource.FromInput;
            ti.sRGBTexture = true;
            ti.npotScale = TextureImporterNPOTScale.None;
            ti.isReadable = false;
            ti.maxTextureSize = 2048;
            ti.textureCompression = TextureImporterCompression.Compressed;
            var web = ti.GetPlatformTextureSettings("WebGL");
            web.overridden = true;
            web.maxTextureSize = 2048;
            web.format = TextureImporterFormat.ASTC_6x6;
            web.compressionQuality = 100;
            ti.SetPlatformTextureSettings(web);
        }

        /// <summary>Re-import the art folder (after python Tools/import-art.py).</summary>
        public static void ReimportAll()
        {
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            if (!Directory.Exists(ArtDir)) { Debug.LogError("CoinChain: " + ArtDir + " missing - run python Tools/import-art.py"); return; }
            foreach (var guid in AssetDatabase.FindAssets("t:Texture2D", new[] { ArtDir }))
                AssetDatabase.ImportAsset(AssetDatabase.GUIDToAssetPath(guid), ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
        }
    }
}
