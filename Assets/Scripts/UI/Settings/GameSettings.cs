using System;
using UnityEngine;

namespace GAUNTLET.UI
{
    /// <summary>
    /// The player's own settings: mouse, camera, audio and video. Saved in PlayerPrefs under
    /// <c>gauntlet.settings.*</c> as soon as they change, and applied at startup.
    ///
    /// These are this machine's preferences only. They never touch the simulation: sensitivity
    /// and invert act on look input before it becomes an <c>InputFrame</c>, the field of view on
    /// the local camera. Key bindings live in <see cref="KeyBindings"/>.
    ///
    /// To add a setting: a property here (with its key and default), a row in
    /// <see cref="SettingsScreen"/>, and whatever reads it.
    /// </summary>
    public static class GameSettings
    {
        private const string Prefix = "gauntlet.settings.";

        public const float DefaultMouseSensitivity = 1f;
        public const float DefaultVolume = 1f;
        public const float DefaultMusicVolume = 0.8f;
        public const float DefaultInterfaceVolume = 0.7f;
        public const float MinFieldOfView = 55f;
        public const float MaxFieldOfView = 100f;
        public const int DefaultFrameLimit = 0;

        /// <summary>Frame limits offered, 0 being none.</summary>
        public static readonly int[] FrameLimits = { 0, 30, 60, 120, 144, 165, 240 };

        /// <summary>Raised after any setting changes (and after <see cref="ResetAll"/>).</summary>
        public static event Action Changed;

        ///// Gameplay /////

        /// <summary>Multiplies the player prefab's mouse sensitivity. 1 is the tuned value.</summary>
        public static float MouseSensitivity
        {
            get => GetFloat("mouseSensitivity", DefaultMouseSensitivity);
            set => SetFloat("mouseSensitivity", Mathf.Clamp(value, 0.05f, 10f));
        }

        public static bool InvertLook
        {
            get => GetBool("invertLook", false);
            set => SetBool("invertLook", value);
        }

        /// <summary>
        /// Vertical field of view in degrees, before the speed widening. 0 means the player
        /// prefab's own (tuned) value, which <see cref="AuthoredFieldOfView"/> reports.
        /// </summary>
        public static float FieldOfView
        {
            get => GetFloat("fieldOfView", 0f);
            set => SetFloat("fieldOfView", value <= 0f ? 0f : Mathf.Clamp(value, MinFieldOfView, MaxFieldOfView));
        }

        /// <summary>The player camera's authored field of view, once one has been seen this run.</summary>
        public static float AuthoredFieldOfView { get; set; } = 71.4f;

        /// <summary>The field of view the camera should use as its base.</summary>
        public static float EffectiveFieldOfView(float authored)
        {
            float chosen = FieldOfView;
            return chosen > 0f ? chosen : authored;
        }

        ///// Audio /////

        /// <summary>Everything the game plays (AudioListener.volume).</summary>
        public static float MasterVolume
        {
            get => GetFloat("masterVolume", DefaultVolume);
            set => SetFloat("masterVolume", Mathf.Clamp01(value));
        }

        /// <summary>Menu and map music (SceneMusicPlayer), under the master volume.</summary>
        public static float MusicVolume
        {
            get => GetFloat("musicVolume", DefaultMusicVolume);
            set => SetFloat("musicVolume", Mathf.Clamp01(value));
        }

        /// <summary>Gameplay sounds (SoundEffectsManager, PlayerSoundController), under the master volume.</summary>
        public static float EffectsVolume
        {
            get => GetFloat("effectsVolume", DefaultVolume);
            set => SetFloat("effectsVolume", Mathf.Clamp01(value));
        }

        /// <summary>Menu clicks and ticks (UISounds), under the master volume.</summary>
        public static float InterfaceVolume
        {
            get => GetFloat("interfaceVolume", DefaultInterfaceVolume);
            set => SetFloat("interfaceVolume", Mathf.Clamp01(value));
        }

        ///// Video (resolution and window mode are kept by Unity itself) /////

        public static bool VSync
        {
            get => GetBool("vsync", true);
            set => SetBool("vsync", value);
        }

        /// <summary>Frames per second without vsync; 0 for no limit.</summary>
        public static int FrameLimit
        {
            get => PlayerPrefs.GetInt(Prefix + "frameLimit", DefaultFrameLimit);
            set
            {
                PlayerPrefs.SetInt(Prefix + "frameLimit", Mathf.Max(0, value));
                Apply();
            }
        }

        /// <summary>The quality level (Project Settings > Quality); -1 keeps the project's default.</summary>
        public static int QualityLevel
        {
            get => PlayerPrefs.GetInt(Prefix + "quality", -1);
            set
            {
                PlayerPrefs.SetInt(Prefix + "quality", value);
                Apply();
            }
        }

        ///// Reset and apply /////

        public static void ResetGameplay()
        {
            Delete("mouseSensitivity", "invertLook", "fieldOfView");
        }

        public static void ResetAudio()
        {
            Delete("masterVolume", "musicVolume", "effectsVolume", "interfaceVolume");
        }

        public static void ResetVideo()
        {
            Delete("vsync", "frameLimit", "quality");
        }

        public static void ResetAll()
        {
            ResetGameplay();
            ResetAudio();
            ResetVideo();
            KeyBindings.ResetAll();
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void ApplyAtStartup()
        {
            // A dedicated server sets its own frame rate and silences itself (DedicatedServer).
            if (Application.isBatchMode)
                return;
            Apply();
        }

        /// <summary>Pushes the engine-wide settings (volume, vsync, frame limit, quality) to Unity.</summary>
        public static void Apply()
        {
            if (!Application.isBatchMode)
            {
                AudioListener.volume = MasterVolume;
                int quality = QualityLevel;
                if (quality >= 0 && quality < QualitySettings.names.Length && quality != QualitySettings.GetQualityLevel())
                    QualitySettings.SetQualityLevel(quality, true);
                QualitySettings.vSyncCount = VSync ? 1 : 0;
                Application.targetFrameRate = !VSync && FrameLimit > 0 ? FrameLimit : -1;
            }
            Changed?.Invoke();
        }

        private static float GetFloat(string key, float fallback) => PlayerPrefs.GetFloat(Prefix + key, fallback);
        private static bool GetBool(string key, bool fallback) => PlayerPrefs.GetInt(Prefix + key, fallback ? 1 : 0) != 0;

        private static void SetFloat(string key, float value)
        {
            PlayerPrefs.SetFloat(Prefix + key, value);
            Apply();
        }

        private static void SetBool(string key, bool value)
        {
            PlayerPrefs.SetInt(Prefix + key, value ? 1 : 0);
            Apply();
        }

        private static void Delete(params string[] keys)
        {
            foreach (string key in keys)
                PlayerPrefs.DeleteKey(Prefix + key);
            Apply();
        }
    }
}
