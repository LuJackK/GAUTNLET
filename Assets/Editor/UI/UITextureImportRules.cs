using UnityEditor;

/// <summary>
/// Import settings for the UI's textures (<c>Assets/Resources/UI/Art/</c>, and anything under
/// <c>Assets/UI/</c>): the kit's frames, icons and gradients are drawn at their pixel size and
/// 9-sliced by USS, so no mipmaps, no compression (it smears the 1px edges), clamped, with alpha
/// as transparency. Applies on import; to redo existing files, right-click the folder and Reimport.
/// </summary>
public sealed class UITextureImportRules : AssetPostprocessor
{
    private static readonly string[] Folders = { "Assets/Resources/UI/", "Assets/UI/" };

    public override uint GetVersion() => 1;

    private void OnPreprocessTexture()
    {
        bool ui = false;
        foreach (string folder in Folders)
            ui |= assetPath.StartsWith(folder, System.StringComparison.Ordinal);
        if (!ui)
            return;

        var importer = (TextureImporter)assetImporter;
        importer.textureType = TextureImporterType.Default;
        importer.textureShape = TextureImporterShape.Texture2D;
        importer.mipmapEnabled = false;
        importer.textureCompression = TextureImporterCompression.Uncompressed;
        importer.wrapMode = UnityEngine.TextureWrapMode.Clamp;
        importer.alphaIsTransparency = true;
        importer.npotScale = TextureImporterNPOTScale.None;
    }
}
