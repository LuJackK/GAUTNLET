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
}
