using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Renders the poster scene (<c>Assets/Scenes/Dev/posterImage.unity</c>) from its camera into
/// <c>Assets/Resources/UI/Art/Backgrounds/menu-backdrop.png</c>, the menu's background
/// (<c>.g-backdrop</c> in <c>Gauntlet.uss</c>). Run it again after changing the poster scene.
/// </summary>
public static class MenuBackdropCapture
{
    private const string PosterScenePath = "Assets/Scenes/Dev/posterImage.unity";
    private const string CameraName = "Camera";
    private const string OutputPath = "Assets/Resources/UI/Art/Backgrounds/menu-backdrop.png";
    private const int Width = 1920;
    private const int Height = 1080;

    [MenuItem("GAUNTLET/UI/Capture Menu Backdrop From Poster Scene")]
    public static void Capture()
    {
        Scene scene = SceneManager.GetSceneByPath(PosterScenePath);
        bool openedHere = !scene.IsValid() || !scene.isLoaded;
        if (openedHere)
            scene = EditorSceneManager.OpenScene(PosterScenePath, OpenSceneMode.Additive);

        try
        {
            Camera camera = FindCamera(scene);
            if (camera == null)
            {
                Debug.LogError($"[MenuBackdropCapture] No camera named '{CameraName}' in {PosterScenePath}.");
                return;
            }
            // Particles do not run outside play mode: freeze the ones that would be playing
            // part-way through, so they show in the still the way the dash lines do.
            ParticleSystem[] particles = FreezeParticles(scene);
            try
            {
                Render(camera);
            }
            finally
            {
                foreach (ParticleSystem system in particles)
                    system.Clear(false);
            }
        }
        finally
        {
            if (openedHere)
                EditorSceneManager.CloseScene(scene, true);
        }
    }

    /// <summary>Seconds of simulation a particle effect gets before the still is taken.</summary>
    private const float ParticleFreezeTime = 0.5f;

    private static ParticleSystem[] FreezeParticles(Scene scene)
    {
        var frozen = new System.Collections.Generic.List<ParticleSystem>();
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            foreach (ParticleSystem system in root.GetComponentsInChildren<ParticleSystem>(false))
            {
                // Sub-emitters and children are simulated by their top system.
                if (system.transform.parent != null && system.transform.parent.GetComponentInParent<ParticleSystem>() != null)
                    continue;
                if (!system.main.playOnAwake)
                    continue; // Fired by gameplay (melee fire, hits): not part of a still scene.
                float time = Mathf.Min(ParticleFreezeTime, Mathf.Max(0.01f, system.main.duration * 0.5f));
                if (system.main.loop || system.main.prewarm)
                    time = ParticleFreezeTime;
                system.Simulate(time, true, true, true);
                frozen.Add(system);
            }
        }
        return frozen.ToArray();
    }

    /// <summary>Batch mode: <c>-executeMethod MenuBackdropCapture.CaptureBatch</c>.</summary>
    public static void CaptureBatch()
    {
        EditorSceneManager.OpenScene(PosterScenePath, OpenSceneMode.Single);
        Capture();
    }

    private static Camera FindCamera(Scene scene)
    {
        Camera fallback = null;
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            foreach (Camera camera in root.GetComponentsInChildren<Camera>(true))
            {
                if (camera.gameObject.name == CameraName)
                    return camera;
                fallback ??= camera;
            }
        }
        return fallback;
    }

    private static void Render(Camera camera)
    {
        var target = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB)
        {
            antiAliasing = 8,
        };
        RenderTexture previousTarget = camera.targetTexture;
        RenderTexture previousActive = RenderTexture.active;
        var image = new Texture2D(Width, Height, TextureFormat.RGB24, false);
        try
        {
            camera.targetTexture = target;
            camera.aspect = (float)Width / Height;
            camera.Render();

            RenderTexture.active = target;
            image.ReadPixels(new Rect(0, 0, Width, Height), 0, 0);
            image.Apply();

            Directory.CreateDirectory(Path.GetDirectoryName(OutputPath));
            File.WriteAllBytes(OutputPath, image.EncodeToPNG());
        }
        finally
        {
            camera.targetTexture = previousTarget;
            camera.ResetAspect();
            RenderTexture.active = previousActive;
            Object.DestroyImmediate(image);
            target.Release();
            Object.DestroyImmediate(target);
        }

        AssetDatabase.ImportAsset(OutputPath, ImportAssetOptions.ForceUpdate);
        Debug.Log($"[MenuBackdropCapture] Wrote {OutputPath} ({Width} x {Height}) from {PosterScenePath}.");
    }
}
