using System.IO;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.TextCore.LowLevel;

namespace CoinChain.EditorTools
{
    /// <summary>
    /// Builds static TextMeshPro SDF font assets from the TTFs in Assets/Art/Fonts (copied from design/screens2/fonts by
    /// Tools/import-art.py: Nunito Black 900 for display and numbers, ExtraBold 800 and Bold 700 for UI and body; one family)
    /// into Assets/Art/Resources/CoinChainFonts, after importing TMP Essential Resources if they are missing. Sampling 72 pt
    /// with 12 px padding leaves room for the screens2 outlines (up to 2 pt on 15 pt labels).
    /// </summary>
    public static class FontBuilder
    {
        const string FontDir = "Assets/Art/Fonts";
        const string OutDir = "Assets/Art/Resources/CoinChainFonts";
        // Everything the UI can show (ASCII + the few symbols used in labels).
        public const string Charset = " !\"#$%&'()*+,-./0123456789:;<=>?@ABCDEFGHIJKLMNOPQRSTUVWXYZ[\\]^_`abcdefghijklmnopqrstuvwxyz{|}~×·•→←…–—’“”✓¢∞−‘";

        /// <summary>
        /// AssetDatabase.ImportPackage is deferred in batch mode, so unpack the .unitypackage (gzipped tar of
        /// guid/asset, guid/asset.meta, guid/pathname) straight into the project and refresh synchronously.
        /// </summary>
        public static void EnsureTmpEssentials()
        {
            if (File.Exists("Assets/TextMesh Pro/Resources/TMP Settings.asset")) return;
            string pkg = Path.GetFullPath("Packages/com.unity.ugui/Package Resources/TMP Essential Resources.unitypackage");
            if (!File.Exists(pkg)) { Debug.LogError("TMP Essential Resources package not found at " + pkg); return; }
            var entries = new System.Collections.Generic.Dictionary<string, System.Collections.Generic.Dictionary<string, byte[]>>();
            using (var fs = File.OpenRead(pkg))
            using (var gz = new System.IO.Compression.GZipStream(fs, System.IO.Compression.CompressionMode.Decompress))
            using (var ms = new MemoryStream())
            {
                gz.CopyTo(ms);
                byte[] tar = ms.ToArray();
                int pos = 0;
                while (pos + 512 <= tar.Length)
                {
                    string name = System.Text.Encoding.ASCII.GetString(tar, pos, 100).TrimEnd('\0');
                    if (name.Length == 0) break;
                    string prefix = System.Text.Encoding.ASCII.GetString(tar, pos + 345, 155).TrimEnd('\0');
                    if (prefix.Length > 0) name = prefix + "/" + name;
                    string sizeOct = System.Text.Encoding.ASCII.GetString(tar, pos + 124, 12).Trim('\0', ' ');
                    long size = sizeOct.Length > 0 ? System.Convert.ToInt64(sizeOct, 8) : 0;
                    char type = (char)tar[pos + 156];
                    pos += 512;
                    if (type == '0' || type == '\0')
                    {
                        var data = new byte[size];
                        System.Array.Copy(tar, pos, data, 0, size);
                        name = name.TrimStart('.', '/');
                        int slash = name.IndexOf('/');
                        if (slash > 0)
                        {
                            string guid = name.Substring(0, slash), part = name.Substring(slash + 1);
                            if (!entries.ContainsKey(guid)) entries[guid] = new System.Collections.Generic.Dictionary<string, byte[]>();
                            entries[guid][part] = data;
                        }
                    }
                    pos += (int)((size + 511) / 512 * 512);
                }
            }
            int n = 0;
            foreach (var e in entries.Values)
            {
                if (!e.ContainsKey("pathname")) continue;
                string target = System.Text.Encoding.UTF8.GetString(e["pathname"]).Split('\n')[0].Trim();
                if (e.ContainsKey("asset"))
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(target));
                    File.WriteAllBytes(target, e["asset"]);
                    n++;
                }
                else Directory.CreateDirectory(target);
                if (e.ContainsKey("asset.meta")) File.WriteAllBytes(target + ".meta", e["asset.meta"]);
            }
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            Debug.Log("CoinChain: unpacked TMP Essential Resources (" + n + " files)");
        }

        public static void Build()
        {
            EnsureTmpEssentials();
            if (Directory.Exists(OutDir)) foreach (var old in Directory.GetFiles(OutDir, "*.asset")) AssetDatabase.DeleteAsset(old.Replace('\\', '/'));
            Directory.CreateDirectory(OutDir);
            foreach (var ttf in Directory.GetFiles(FontDir, "Nunito-*.ttf"))
            {
                string name = Path.GetFileNameWithoutExtension(ttf);
                string outPath = OutDir + "/" + name + " SDF.asset";
                var font = AssetDatabase.LoadAssetAtPath<Font>(ttf.Replace('\\', '/'));
                if (font == null) { Debug.LogError("CoinChain: cannot load font " + ttf); continue; }
                if (File.Exists(outPath)) AssetDatabase.DeleteAsset(outPath);
                var fa = TMP_FontAsset.CreateFontAsset(font, 72, 12, GlyphRenderMode.SDFAA, 1024, 1024, AtlasPopulationMode.Dynamic, false);
                fa.name = name + " SDF";
                string missing;
                fa.TryAddCharacters(Charset, out missing);
                AssetDatabase.CreateAsset(fa, outPath);
                fa.atlasTextures[0].name = name + " Atlas";
                fa.material.name = name + " Material";
                AssetDatabase.AddObjectToAsset(fa.atlasTextures[0], fa);
                AssetDatabase.AddObjectToAsset(fa.material, fa);
                fa.atlasPopulationMode = AtlasPopulationMode.Static;
                EditorUtility.SetDirty(fa);
                AssetDatabase.SaveAssets();
                Debug.Log("CoinChain font: " + outPath + " glyphs=" + fa.characterTable.Count + (string.IsNullOrEmpty(missing) ? "" : " missing=" + missing));
            }
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
        }
    }
}
