using System;
using System.Collections.Generic;
using GAUNTLET.Networking;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;
using Cursor = UnityEngine.Cursor;

namespace GAUNTLET.UI
{
    /// <summary>
    /// The one UI panel of the game. Created at startup (not in batch mode), it survives every
    /// scene load and owns:
    /// <list type="bullet">
    /// <item>the UIDocument and its PanelSettings, built in code with the theme from
    /// <c>Resources/UI/GauntletTheme.tss</c> (Unity's controls, the Arena UI kit, Gauntlet.uss);</item>
    /// <item>the screens (<see cref="UIScreen"/>), one per type, on three layers: HUD, screens, modals;</item>
    /// <item>Escape: it goes to the top open screen's <see cref="UIScreen.OnBack"/>, and with nothing
    /// open over gameplay it opens the <see cref="PauseMenu"/>;</item>
    /// <item>the cursor: free while the menu scene or any screen that frees it is up, locked otherwise;</item>
    /// <item>whether gameplay input is blocked (<see cref="BlocksGameplay"/>);</item>
    /// <item>key capture for rebinding (<see cref="CaptureKey"/>) and the UI sounds.</item>
    /// </list>
    /// Nothing else sets the cursor or reads Escape. That is what keeps the menus clickable:
    /// there used to be three canvases each fighting over both.
    /// </summary>
    [AddComponentMenu("")]
    [DefaultExecutionOrder(-50)]
    public sealed class UIRoot : MonoBehaviour
    {
        /// <summary>The Arena UI kit's sizes are for this resolution; the panel scales from it.</summary>
        public static readonly Vector2Int ReferenceResolution = new Vector2Int(1280, 720);
        private const string ThemePath = "UI/GauntletTheme";

        private static UIRoot instance;
        private static KeyCode[] capturableKeys;

        private readonly Dictionary<Type, UIScreen> screens = new Dictionary<Type, UIScreen>();
        private readonly List<UIScreen> all = new List<UIScreen>();
        private readonly List<UIScreen> open = new List<UIScreen>();
        private readonly List<UIScreen> scratch = new List<UIScreen>();

        private UIDocument document;
        private VisualElement[] layers;
        private UISounds sounds;
        private Action<KeyCode> captureDone;
        private Action captureCancelled;
        private int captureFrame = -1;
        private bool cursorFree;

        /// <summary>A screen that blocks gameplay is open: LocalInputCollector and PlayerAiming ignore input.</summary>
        public static bool BlocksGameplay
        {
            get
            {
                if (instance == null)
                    return false;
                foreach (UIScreen screen in instance.open)
                    if (screen.BlocksGameplay)
                        return true;
                return false;
            }
        }

        /// <summary>The main menu scene is the active scene.</summary>
        public static bool InMenuScene
        {
            get
            {
                Scene active = SceneManager.GetActiveScene();
                return active.IsValid() && active.name == GameSession.MenuSceneName;
            }
        }

        /// <summary>Waiting for a key to bind (<see cref="CaptureKey"/>).</summary>
        public static bool IsCapturingKey => instance != null && instance.captureDone != null;

        /// <summary>A capture started, ended or was cancelled this frame: the key that did it is spent.</summary>
        public static bool CaptureChangedThisFrame => instance != null && instance.captureFrame == Time.frameCount;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            // A dedicated server draws nothing.
            if (Application.isBatchMode || instance != null)
                return;
            Create();
            // The screens that decide for themselves when to show.
            Get<LobbyScreen>();
            Get<MatchHud>();
        }

        private static UIRoot Create()
        {
            SingleEventSystemGuard.Ensure();

            var host = new GameObject("UI Root");
            host.SetActive(false);
            DontDestroyOnLoad(host);

            var settings = ScriptableObject.CreateInstance<PanelSettings>();
            settings.name = "Gauntlet Panel Settings";
            settings.themeStyleSheet = Resources.Load<ThemeStyleSheet>(ThemePath);
            if (settings.themeStyleSheet == null)
                Debug.LogError($"UIRoot: no theme at Resources/{ThemePath}.tss. The UI will draw unstyled.");
            settings.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            settings.referenceResolution = ReferenceResolution;
            settings.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight;
            settings.match = 0.5f;
            // Over every uGUI canvas (the HUD).
            settings.sortingOrder = 100;

            UIDocument doc = host.AddComponent<UIDocument>();
            doc.panelSettings = settings;
            UIRoot root = host.AddComponent<UIRoot>();
            root.document = doc;
            root.sounds = host.AddComponent<UISounds>();
            host.SetActive(true);
            root.EnsureBuilt();
            return root;
        }

        /// <summary>The screen of type <typeparamref name="T"/>, built on first use.</summary>
        public static T Get<T>() where T : UIScreen, new()
        {
            if (instance == null)
                Create();
            if (instance.screens.TryGetValue(typeof(T), out UIScreen existing))
                return (T)existing;

            var screen = new T();
            instance.EnsureBuilt();
            instance.screens.Add(typeof(T), screen);
            instance.all.Add(screen);
            screen.Attach(instance.layers[(int)screen.Layer]);
            return screen;
        }

        /// <summary>The screen of type <typeparamref name="T"/> exists and is open.</summary>
        public static bool IsOpen<T>() where T : UIScreen
        {
            return instance != null && instance.screens.TryGetValue(typeof(T), out UIScreen screen) && screen.IsOpen;
        }

        internal static void Open(UIScreen screen)
        {
            if (instance == null || screen.Root == null)
                return;
            instance.open.Remove(screen);
            instance.open.Add(screen);
            screen.Root.BringToFront();
            screen.SetOpen(true);
        }

        internal static void Close(UIScreen screen)
        {
            if (instance == null || !instance.open.Remove(screen))
                return;
            screen.SetOpen(false);
        }

        /// <summary>
        /// A key was pressed this frame and belongs to the UI's shortcuts: false while the player
        /// types in a text field or a key is being bound, so typing never fires a shortcut.
        /// </summary>
        public static bool KeyDown(KeyCode key)
        {
            if (instance == null || instance.captureDone != null || instance.captureFrame == Time.frameCount)
                return false;
            if (key != KeyCode.Escape && instance.TextFieldFocused())
                return false;
            return Input.GetKeyDown(key);
        }

        /// <summary>
        /// Waits for the next key or mouse button and hands it to <paramref name="done"/>. Escape
        /// cancels. Shortcuts and Escape do nothing else meanwhile.
        /// </summary>
        public static void CaptureKey(Action<KeyCode> done, Action cancelled)
        {
            if (instance == null)
                return;
            instance.captureCancelled?.Invoke();
            instance.captureDone = done;
            instance.captureCancelled = cancelled;
            instance.captureFrame = Time.frameCount;
        }

        /// <summary>Runs a coroutine on the persistent UI object (survives scene loads).</summary>
        public static void Run(System.Collections.IEnumerator routine)
        {
            if (instance == null)
                Create();
            instance.StartCoroutine(routine);
        }

        public static void CancelCapture()
        {
            if (instance == null || instance.captureDone == null)
                return;
            Action cancelled = instance.captureCancelled;
            instance.captureDone = null;
            instance.captureCancelled = null;
            instance.captureFrame = Time.frameCount;
            cancelled?.Invoke();
        }

        private void Awake()
        {
            if (instance != null && instance != this)
            {
                Destroy(gameObject);
                return;
            }
            instance = this;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private void OnDestroy()
        {
            if (instance == this)
                instance = null;
            SceneManager.sceneLoaded -= OnSceneLoaded;
        }

        private bool EnsureBuilt()
        {
            if (layers != null)
                return true;
            VisualElement root = document != null ? document.rootVisualElement : null;
            if (root == null)
                return false;

            root.AddToClassList("au-root");
            root.pickingMode = PickingMode.Ignore;
            string[] names = Enum.GetNames(typeof(UILayer));
            layers = new VisualElement[names.Length];
            for (int i = 0; i < names.Length; i++)
            {
                var layer = new VisualElement { name = names[i], pickingMode = PickingMode.Ignore };
                layer.AddToClassList("g-layer");
                root.Add(layer);
                layers[i] = layer;
            }
            return true;
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            SingleEventSystemGuard.Ensure();
            if (scene.name != GameSession.MenuSceneName)
                return;
            // Back in the menu, a session is over: its pause menu, dialogs and settings go too.
            scratch.Clear();
            scratch.AddRange(open);
            foreach (UIScreen screen in scratch)
                if (screen.ClosesOnMenuReturn)
                    screen.Close();
            CancelCapture();
        }

        private void Update()
        {
            if (!EnsureBuilt())
                return;

            if (captureDone != null)
                PollCapture();
            else if (captureFrame != Time.frameCount && Input.GetKeyDown(KeyCode.Escape))
                HandleEscape();

            // Copies: a screen may open or close others while it runs.
            scratch.Clear();
            scratch.AddRange(all);
            foreach (UIScreen screen in scratch)
                screen.Poll();
            scratch.Clear();
            scratch.AddRange(open);
            foreach (UIScreen screen in scratch)
                if (screen.IsOpen)
                    screen.Tick();
        }

        private void LateUpdate()
        {
            // Set every frame while free: a component that locks the cursor on its own (a spawning
            // character, the editor's focus handling) must not leave a menu unclickable.
            bool wantFree = WantsFreeCursor();
            if (wantFree)
            {
                if (Cursor.lockState != CursorLockMode.None || !Cursor.visible)
                {
                    Cursor.lockState = CursorLockMode.None;
                    Cursor.visible = true;
                }
            }
            else if (cursorFree)
            {
                LockCursor();
            }
            cursorFree = wantFree;
        }

        private void OnApplicationFocus(bool hasFocus)
        {
            if (hasFocus && !WantsFreeCursor())
                LockCursor();
        }

        private bool WantsFreeCursor()
        {
            if (InMenuScene)
                return true;
            foreach (UIScreen screen in open)
                if (screen.FreesCursor)
                    return true;
            return false;
        }

        private static void LockCursor()
        {
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
        }

        private void HandleEscape()
        {
            // Escape in a text field leaves the field first.
            if (TextFieldFocused())
            {
                (document.rootVisualElement.panel.focusController.focusedElement as VisualElement)?.Blur();
                return;
            }

            UIScreen top = TopInteractiveScreen();
            if (top != null && top.OnBack())
            {
                UISounds.Play(UISound.Back);
                return;
            }

            // Over gameplay with nothing (or only something that keeps Escape) open: the pause menu.
            if (!InMenuScene && !IsOpen<PauseMenu>())
                Get<PauseMenu>().Open();
        }

        private UIScreen TopInteractiveScreen()
        {
            for (int i = open.Count - 1; i >= 0; i--)
            {
                if (open[i].Layer == UILayer.Modal)
                    return open[i];
            }
            for (int i = open.Count - 1; i >= 0; i--)
            {
                if (open[i].Layer == UILayer.Screen)
                    return open[i];
            }
            return null;
        }

        private bool TextFieldFocused()
        {
            IPanel panel = document != null && document.rootVisualElement != null ? document.rootVisualElement.panel : null;
            if (panel == null || !(panel.focusController.focusedElement is VisualElement focused))
                return false;
            return focused is TextField || focused.GetFirstAncestorOfType<TextField>() != null;
        }

        private void PollCapture()
        {
            // The click that started listening does not count.
            if (captureFrame == Time.frameCount)
                return;
            if (Input.GetKeyDown(KeyCode.Escape))
            {
                CancelCapture();
                UISounds.Play(UISound.Back);
                return;
            }
            if (!Input.anyKeyDown)
                return;

            if (capturableKeys == null)
            {
                var keys = new List<KeyCode>();
                foreach (KeyCode key in Enum.GetValues(typeof(KeyCode)))
                {
                    // Keyboard and mouse; joystick buttons start after Mouse6.
                    if (key != KeyCode.None && key != KeyCode.Escape && (int)key <= (int)KeyCode.Mouse6 && !keys.Contains(key))
                        keys.Add(key);
                }
                capturableKeys = keys.ToArray();
            }

            foreach (KeyCode key in capturableKeys)
            {
                if (!Input.GetKeyDown(key))
                    continue;
                Action<KeyCode> done = captureDone;
                captureDone = null;
                captureCancelled = null;
                captureFrame = Time.frameCount;
                done?.Invoke(key);
                return;
            }
        }
    }
}
