using System;
using FishNet.Managing;
using GAUNTLET.Networking;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace GAUNTLET.UI
{
    /// <summary>
    /// What the main menu has beyond its scene buttons, built in code on its own canvas:
    /// the "Join test server" button with the join password next to it (remembered between
    /// runs, and sent with every join), the reason the last join or session ended
    /// (<see cref="JoinStatus"/>: a refused build, a wrong password, a kick, an unknown host),
    /// and this build's id in the corner. <see cref="MenuController"/> creates it and shows it
    /// whenever the menu itself is shown.
    /// </summary>
    [AddComponentMenu("")]
    public sealed class MainMenuExtras : MonoBehaviour
    {
        private const string PasswordKey = "gauntlet.joinPassword";

        private GameObject panel;
        private TextMeshProUGUI serverLabel;
        private TextMeshProUGUI statusLabel;
        private TMP_InputField passwordField;
        private Button joinButton;
        private NetworkManager manager;
        private Action joinTestServer;
        private Func<bool> hidden;
        private string lastStatus;

        /// <summary>The join password the player last typed. Empty for none.</summary>
        public static string SavedPassword
        {
            get => PlayerPrefs.GetString(PasswordKey, string.Empty);
            set => PlayerPrefs.SetString(PasswordKey, value ?? string.Empty);
        }

        public static MainMenuExtras Create(Transform parent, NetworkManager manager, Action joinTestServer, Func<bool> hidden)
        {
            GameObject host = new GameObject("Main Menu Extras");
            host.transform.SetParent(parent, false);
            MainMenuExtras extras = host.AddComponent<MainMenuExtras>();
            extras.manager = manager;
            extras.joinTestServer = joinTestServer;
            extras.hidden = hidden;
            extras.Build();
            return extras;
        }

        public void SetVisible(bool visible)
        {
            gameObject.SetActive(visible);
            if (visible)
                Refresh();
        }

        /// <summary>A message of the menu's own, until the next join changes the status.</summary>
        public void ShowMessage(string message)
        {
            statusLabel.text = message ?? string.Empty;
            lastStatus = null;
        }

        private void Update()
        {
            bool covered = hidden != null && hidden();
            if (panel.activeSelf == covered)
            {
                panel.SetActive(!covered);
                // The server browser edits the same saved password while it covers this panel.
                if (!covered)
                    passwordField.SetTextWithoutNotify(SavedPassword);
            }

            string status = JoinStatus.Describe();
            if (status != lastStatus)
            {
                lastStatus = status;
                statusLabel.text = status ?? string.Empty;
            }
        }

        private void Refresh()
        {
            string address = TestServerConfig.Resolve(manager);
            serverLabel.text = string.IsNullOrEmpty(address)
                ? "Test server: not set (NetworkManager prefab, or -testserver host:port)"
                : $"Test server: {address}";
            joinButton.interactable = !string.IsNullOrEmpty(address);
            lastStatus = null;
        }

        private void SavePassword(string text)
        {
            SavedPassword = text;
        }

        private void Build()
        {
            MenuUi.CreateCanvas(gameObject, 10);

            // Bottom left: the test server.
            panel = new GameObject("Test Server", typeof(RectTransform), typeof(Image), typeof(VerticalLayoutGroup));
            panel.transform.SetParent(transform, false);
            RectTransform rect = (RectTransform)panel.transform;
            rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.zero;
            rect.anchoredPosition = new Vector2(24f, 24f);
            rect.sizeDelta = new Vector2(620f, 210f);
            panel.GetComponent<Image>().color = MenuUi.PanelColor;
            VerticalLayoutGroup layout = panel.GetComponent<VerticalLayoutGroup>();
            layout.padding = new RectOffset(18, 18, 14, 14);
            layout.spacing = 8f;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;

            serverLabel = MenuUi.CreateLabel(panel.transform, "Test server", 20f, 26f, TextAlignmentOptions.MidlineLeft);
            serverLabel.color = MenuUi.MutedTextColor;

            RectTransform row = MenuUi.CreateRow(panel.transform, "Join", 50f, 10f);
            passwordField = MenuUi.CreateInputField(row, "Password (if the server has one)", 50f);
            passwordField.contentType = TMP_InputField.ContentType.Password;
            passwordField.SetTextWithoutNotify(SavedPassword);
            passwordField.onEndEdit.AddListener(SavePassword);
            passwordField.onValueChanged.AddListener(SavePassword);
            joinButton = MenuUi.CreateButton(row, "Join test server", () => joinTestServer?.Invoke(), 50f);
            LayoutElement joinLayout = joinButton.GetComponent<LayoutElement>();
            joinLayout.flexibleWidth = 0f;
            joinLayout.preferredWidth = 240f;

            statusLabel = MenuUi.CreateLabel(panel.transform, string.Empty, 18f, 84f, TextAlignmentOptions.TopLeft);
            statusLabel.textWrappingMode = TextWrappingModes.Normal;
            statusLabel.color = new Color(1f, 0.78f, 0.55f, 1f);

            // Bottom right: which build this is, so a tester can say.
            TextMeshProUGUI build = MenuUi.CreateChildText(transform, "Build", 18f, TextAlignmentOptions.BottomRight, 0f);
            RectTransform buildRect = build.rectTransform;
            buildRect.anchorMin = buildRect.anchorMax = buildRect.pivot = new Vector2(1f, 0f);
            buildRect.anchoredPosition = new Vector2(-20f, 14f);
            buildRect.sizeDelta = new Vector2(600f, 30f);
            build.color = MenuUi.MutedTextColor;
            build.text = $"build {BuildIdentity.Id} · protocol {NetProtocol.Version}";

            Refresh();
        }
    }
}
