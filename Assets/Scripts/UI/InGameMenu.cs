using FishNet.Managing;
using GAUNTLET.Networking;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

#if UNITY_EDITOR
using UnityEditor;
#endif

namespace GAUNTLET.UI
{
    [AddComponentMenu("GAUNTLET/UI/In-Game Menu")]
    public class InGameMenu : MonoBehaviour
    {
        [Header("Input")]
        [SerializeField] private KeyCode toggleKey = KeyCode.Escape;

        [Header("Appearance")]
        [SerializeField] private Color overlayColor = new Color(0f, 0f, 0f, 0.72f);
        [SerializeField] private Color panelColor = new Color(0.055f, 0.055f, 0.065f, 0.96f);
        [SerializeField] private Color buttonColor = new Color(0.14f, 0.14f, 0.17f, 1f);
        [SerializeField] private Color buttonHighlightColor = new Color(0.9f, 0.18f, 0.04f, 1f);

        private const string MenuObjectName = "In-Game Menu";

        private static InGameMenu instance;

        private GameObject root;
        private Button resumeButton;
        private Button returnToLobbyButton;
        private Button mainMenuButton;
        private bool isOpen;
        private bool isReturningToMenu;

        public static bool IsOpen => instance != null && instance.isOpen;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            if (instance != null)
                return;

            GameObject menuObject = new GameObject(MenuObjectName);
            DontDestroyOnLoad(menuObject);
            instance = menuObject.AddComponent<InGameMenu>();
        }

        private void Awake()
        {
            if (instance != null && instance != this)
            {
                Destroy(gameObject);
                return;
            }

            instance = this;
            DontDestroyOnLoad(gameObject);
            SceneManager.sceneLoaded += OnSceneLoaded;
            BuildMenu();
            SetOpen(false);
            ApplyCursorForCurrentState();
        }

        private void OnDestroy()
        {
            if (instance == this)
                instance = null;

            SceneManager.sceneLoaded -= OnSceneLoaded;

            if (isOpen)
                ApplyGameplayCursor();
        }

        private void Update()
        {
            if (isReturningToMenu)
                return;

            // The lobby overlay takes Escape first when it is open.
            if (Input.GetKeyDown(toggleKey) && !(toggleKey == KeyCode.Escape && LobbyScreen.HandlesEscape))
                SetOpen(!isOpen);
        }

        private void LateUpdate()
        {
            // Cursor state is global and other components (or a focus change) can
            // overwrite it after the menu opens. Keep UI scenes authoritative.
            if (isOpen || IsMainMenuActive())
                ApplyMenuCursor();
        }

        private void OnApplicationFocus(bool hasFocus)
        {
            if (hasFocus)
                ApplyCursorForCurrentState();
        }

        public void ResumeGame()
        {
            SetOpen(false);
        }

        public void ReturnToMainMenu()
        {
            if (isReturningToMenu)
                return;

            isReturningToMenu = true;
            CloseForExit();
            StopNetworkConnections();
            GameSession.ReturnToMenu();
        }

        /// <summary>The lobby owner, during a match: everyone back to the hub.</summary>
        public void ReturnToLobby()
        {
            if (Lobby.TryGetInstance(out Lobby lobby))
                lobby.RequestReturnToLobby();
            SetOpen(false);
        }

        private static bool CanReturnToLobby()
        {
            return Lobby.TryGetInstance(out Lobby lobby) && lobby.Phase == LobbyPhase.InMatch &&
                   lobby.HubEnabled && lobby.IsLocalOwner;
        }

        public void QuitGame()
        {
            if (isReturningToMenu)
                return;

            isReturningToMenu = true;
            CloseForExit();
            StopNetworkConnections();
            StartCoroutine(QuitAfterShutdown());
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            isReturningToMenu = false;

            if (scene.name == GameSession.MenuSceneName)
                CloseForExit();
            else
                ApplyCursorForCurrentState();
        }

        private void SetOpen(bool open)
        {
            if (open == isOpen)
            {
                if (root != null)
                    root.SetActive(open);

                return;
            }

            isOpen = open;

            if (root != null)
                root.SetActive(open);

            if (open)
            {
                // Clicks need the EventSystem, whatever the scene did or did not bring.
                SingleEventSystemGuard.Ensure();
                // From the main menu there is nowhere to return to; the overlay is Resume and Quit.
                if (mainMenuButton != null)
                    mainMenuButton.gameObject.SetActive(!IsMainMenuActive());
                if (returnToLobbyButton != null)
                    returnToLobbyButton.gameObject.SetActive(CanReturnToLobby());
                ApplyMenuCursor();
                SelectButton(resumeButton);
            }
            else
            {
                ApplyCursorForCurrentState();
            }
        }

        private void ApplyCursorForCurrentState()
        {
            if (isOpen || IsMainMenuActive())
                ApplyMenuCursor();
            else
                ApplyGameplayCursor();
        }

        private static void ApplyMenuCursor()
        {
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }

        private static void ApplyGameplayCursor()
        {
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
        }

        private bool IsMainMenuActive()
        {
            Scene activeScene = SceneManager.GetActiveScene();
            return activeScene.IsValid()
                && activeScene.isLoaded
                && activeScene.name == GameSession.MenuSceneName;
        }

        private void CloseForExit()
        {
            isOpen = false;

            if (root != null)
                root.SetActive(false);

            ApplyMenuCursor();
        }

        private void StopNetworkConnections()
        {
            NetworkManager networkManager = FindFirstObjectByType<NetworkManager>();
            if (networkManager == null)
                return;

            // Leaving on purpose: the menu has nothing to explain afterwards.
            GameSession.Leave(networkManager);
        }

        private System.Collections.IEnumerator QuitAfterShutdown()
        {
            yield return null;

#if UNITY_EDITOR
            EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        private void BuildMenu()
        {
            Canvas canvas = gameObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = short.MaxValue;

            CanvasScaler scaler = gameObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            gameObject.AddComponent<GraphicRaycaster>();

            root = new GameObject("Root", typeof(RectTransform), typeof(Image));
            root.transform.SetParent(canvas.transform, false);

            RectTransform rootRect = (RectTransform)root.transform;
            rootRect.anchorMin = Vector2.zero;
            rootRect.anchorMax = Vector2.one;
            rootRect.offsetMin = Vector2.zero;
            rootRect.offsetMax = Vector2.zero;

            root.GetComponent<Image>().color = overlayColor;

            GameObject panel = CreatePanel(root.transform);
            CreateTitle(panel.transform);

            Transform buttonStack = CreateButtonStack(panel.transform);
            resumeButton = CreateButton(buttonStack, "Resume", ResumeGame);
            returnToLobbyButton = CreateButton(buttonStack, "Return to lobby", ReturnToLobby);
            returnToLobbyButton.gameObject.SetActive(false);
            mainMenuButton = CreateButton(buttonStack, "Main Menu", ReturnToMainMenu);
            CreateButton(buttonStack, "Quit Game", QuitGame);
        }

        private GameObject CreatePanel(Transform parent)
        {
            GameObject panel = new GameObject("Panel", typeof(RectTransform), typeof(Image), typeof(VerticalLayoutGroup));
            panel.transform.SetParent(parent, false);

            RectTransform rect = (RectTransform)panel.transform;
            rect.anchorMin = new Vector2(0.5f, 0.5f);
            rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.sizeDelta = new Vector2(440f, 490f);

            panel.GetComponent<Image>().color = panelColor;

            VerticalLayoutGroup layout = panel.GetComponent<VerticalLayoutGroup>();
            layout.padding = new RectOffset(42, 42, 36, 36);
            layout.spacing = 20f;
            layout.childAlignment = TextAnchor.MiddleCenter;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;

            return panel;
        }

        private void CreateTitle(Transform parent)
        {
            GameObject titleObject = new GameObject("Title", typeof(RectTransform), typeof(TextMeshProUGUI), typeof(LayoutElement));
            titleObject.transform.SetParent(parent, false);

            LayoutElement layoutElement = titleObject.GetComponent<LayoutElement>();
            layoutElement.preferredHeight = 64f;

            TextMeshProUGUI title = titleObject.GetComponent<TextMeshProUGUI>();
            title.text = "Menu";
            title.alignment = TextAlignmentOptions.Center;
            title.color = Color.white;
            title.fontSize = 48f;
            title.enableAutoSizing = true;
            title.fontSizeMin = 24f;
            title.fontSizeMax = 48f;
        }

        private Transform CreateButtonStack(Transform parent)
        {
            GameObject stack = new GameObject("Buttons", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(LayoutElement));
            stack.transform.SetParent(parent, false);

            LayoutElement layoutElement = stack.GetComponent<LayoutElement>();
            layoutElement.preferredHeight = 268f;

            VerticalLayoutGroup layout = stack.GetComponent<VerticalLayoutGroup>();
            layout.spacing = 12f;
            layout.childAlignment = TextAnchor.MiddleCenter;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;

            return stack.transform;
        }

        private Button CreateButton(Transform parent, string label, UnityEngine.Events.UnityAction action)
        {
            GameObject buttonObject = new GameObject(label, typeof(RectTransform), typeof(Image), typeof(Button), typeof(LayoutElement));
            buttonObject.transform.SetParent(parent, false);

            LayoutElement layoutElement = buttonObject.GetComponent<LayoutElement>();
            layoutElement.preferredHeight = 58f;

            Image image = buttonObject.GetComponent<Image>();
            image.color = buttonColor;

            Button button = buttonObject.GetComponent<Button>();
            ColorBlock colors = button.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = buttonHighlightColor;
            colors.selectedColor = buttonHighlightColor;
            colors.pressedColor = buttonHighlightColor * 0.8f;
            button.colors = colors;
            button.onClick.AddListener(action);

            GameObject labelObject = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI));
            labelObject.transform.SetParent(buttonObject.transform, false);

            RectTransform labelRect = (RectTransform)labelObject.transform;
            labelRect.anchorMin = Vector2.zero;
            labelRect.anchorMax = Vector2.one;
            labelRect.offsetMin = new Vector2(14f, 0f);
            labelRect.offsetMax = new Vector2(-14f, 0f);

            TextMeshProUGUI text = labelObject.GetComponent<TextMeshProUGUI>();
            text.text = label;
            text.alignment = TextAlignmentOptions.Center;
            text.color = Color.white;
            text.fontSize = 26f;
            text.enableAutoSizing = true;
            text.fontSizeMin = 14f;
            text.fontSizeMax = 26f;

            return button;
        }

        private static void SelectButton(Button button)
        {
            if (button == null || EventSystem.current == null)
                return;

            EventSystem.current.SetSelectedGameObject(button.gameObject);
        }
    }
}
