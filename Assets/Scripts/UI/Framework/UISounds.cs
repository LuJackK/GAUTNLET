using UnityEngine;
using UnityEngine.UIElements;

namespace GAUNTLET.UI
{
    public enum UISound
    {
        None,
        Hover,
        Confirm,
        Back,
        Deny,
        Tab,
        SliderTick,
        Ready,
        MatchFound,
        Countdown,
    }

    /// <summary>
    /// The UI's sounds, on <see cref="UIRoot"/>'s object. Clips are loaded by name from
    /// <c>Resources/UI/Sounds</c> (the Arena UI placeholders: replace a file with the same name to
    /// change a sound). The volume is <see cref="GameSettings.InterfaceVolume"/>, under the master volume.
    /// The <see cref="Ui"/> builders hook their controls up already; call <see cref="Hook"/> only
    /// for a clickable element made some other way.
    /// </summary>
    [AddComponentMenu("")]
    public sealed class UISounds : MonoBehaviour
    {
        private const string Folder = "UI/Sounds/";
        private const float SliderTickInterval = 0.05f;

        private static UISounds instance;

        private AudioSource source;
        private AudioClip[] clips;
        private float nextSliderTick;

        private void Awake()
        {
            instance = this;
            source = gameObject.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.spatialBlend = 0f;
            source.ignoreListenerPause = true;

            clips = new AudioClip[System.Enum.GetValues(typeof(UISound)).Length];
            clips[(int)UISound.Hover] = Load("ui-hover");
            clips[(int)UISound.Confirm] = Load("ui-confirm");
            clips[(int)UISound.Back] = Load("ui-back");
            clips[(int)UISound.Deny] = Load("ui-deny");
            clips[(int)UISound.Tab] = Load("ui-tab");
            clips[(int)UISound.SliderTick] = Load("ui-slider-tick");
            clips[(int)UISound.Ready] = Load("ui-ready");
            clips[(int)UISound.MatchFound] = Load("ui-match-found");
            clips[(int)UISound.Countdown] = Load("ui-countdown");
        }

        private void OnDestroy()
        {
            if (instance == this)
                instance = null;
        }

        private static AudioClip Load(string name) => Resources.Load<AudioClip>(Folder + name);

        public static void Play(UISound sound)
        {
            if (instance == null || sound == UISound.None)
                return;
            if (sound == UISound.SliderTick)
            {
                if (Time.unscaledTime < instance.nextSliderTick)
                    return;
                instance.nextSliderTick = Time.unscaledTime + SliderTickInterval;
            }
            AudioClip clip = instance.clips[(int)sound];
            float volume = GameSettings.InterfaceVolume;
            if (clip != null && volume > 0f)
                instance.source.PlayOneShot(clip, volume);
        }

        /// <summary>Hover tick on pointer enter and keyboard focus, <paramref name="click"/> when a button is pressed.</summary>
        public static void Hook(VisualElement element, UISound click)
        {
            if (element.ClassListContains("au-sfx"))
                return;
            element.AddToClassList("au-sfx");
            element.RegisterCallback<PointerEnterEvent>(_ =>
            {
                if (element.enabledInHierarchy)
                    Play(UISound.Hover);
            });
            element.RegisterCallback<FocusInEvent>(evt =>
            {
                if (evt.target == element)
                    Play(UISound.Hover);
            });
            if (element is Button button)
                button.clicked += () => Play(click);
        }
    }
}
