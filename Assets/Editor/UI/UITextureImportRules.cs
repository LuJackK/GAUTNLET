using UnityEditor;

/// <summary>
/// Import settings for every texture under <c>Assets/UI/</c>: the UI kit's frames, icons and
/// vignette are drawn at their pixel size and 9-sliced by USS, so no mipmaps, no compression
/// (it smears the 1px edges), clamped, with alpha as transparency. Applies on import; to redo
/// existing files, right-click the folder and Reimport.
/// </summary>
public sealed class UITextureImportRules : AssetPostprocessor
{
    private const string Folder = "Assets/UI/";

    private void OnPreprocessTexture()
    {
        if (!assetPath.StartsWith(Folder, System.StringComparison.Ordinal))
            return;

        var importer = (TextureImporter)assetImporter;
        importer.textureType = TextureImporterType.Default;
        importer.mipmapEnabled = false;
        importer.textureCompression = TextureImporterCompression.Uncompressed;
        importer.wrapMode = UnityEngine.TextureWrapMode.Clamp;
        importer.alphaIsTransparency = true;
        importer.npotScale = TextureImporterNPOTScale.None;
    }

    // On a fresh clone Unity can import the style sheets before the textures they use; each
    // url() then keeps Unity's yellow warning placeholder instead of the image. After any UI
    // texture imports, reimport the sheets so they pick the real images up.
    private static void OnPostprocessAllAssets(string[] imported, string[] deleted, string[] moved, string[] movedFrom)
    {
        bool textures = false;
        foreach (string path in imported)
        {
            if (path.StartsWith(Folder, System.StringComparison.Ordinal) && path.EndsWith(".png", System.StringComparison.OrdinalIgnoreCase))
            {
                textures = true;
                break;
            }
        }
        if (!textures)
            return;

        // Delayed: reimporting from inside an import is not allowed.
        EditorApplication.delayCall += ReimportStyleSheets;
    }

    private static void ReimportStyleSheets()
    {
        AssetDatabase.StartAssetEditing();
        try
        {
            foreach (string guid in AssetDatabase.FindAssets("t:StyleSheet", new[] { "Assets/UI", "Assets/Resources/UI" }))
                AssetDatabase.ImportAsset(AssetDatabase.GUIDToAssetPath(guid), ImportAssetOptions.ForceUpdate);
        }
        finally
        {
            AssetDatabase.StopAssetEditing();
        }
    }
}
