using System;
using GAUNTLET.Networking;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace GAUNTLET.UI
{
    /// <summary>
    /// The Join screen: the games found on the local network (<see cref="LanBrowser"/>), plus a
    /// field for joining by address. Created at startup and builds its own canvas in code. It
    /// searches only while it is open.
    ///
    /// It does not connect to anything itself: <see cref="Show"/> is given what to do with the
    /// address the player picked.
    /// </summary>
    [AddComponentMenu("")]
    public sealed class ServerBrowserScreen : MonoBehaviour
    {
        private const float QueryInterval = 1f;
        private const int MaxRows = 8;

        private static ServerBrowserScreen instance;

        private GameObject root;
        private RectTransform list;
        private TextMeshProUGUI status;
        private TMP_InputField addressField;
        private LanBrowser browser;
        private Action<string, ushort?> onJoin;
        private float nextQuery;

        public static bool IsOpen => instance != null && instance.root != null && instance.root.activeSelf;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            if (instance != null)
                return;

            GameObject screenObject = new GameObject("Server Browser Screen");
            DontDestroyOnLoad(screenObject);
            instance = screenObject.AddComponent<ServerBrowserScreen>();
        }

        /// <summary>Opens the screen. <paramref name="join"/> gets the address and, if one was given, the port.</summary>
        public static void Show(Action<string, ushort?> join)
        {
            if (instance == null)
                Bootstrap();
            instance.Open(join);
        }

        public static void Hide()
        {
            if (instance != null)
                instance.Close();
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
            Build();
            root.SetActive(false);
        }

        private void OnDestroy()
        {
            StopSearching();
            if (instance == this)
                instance = null;
        }

        private void Open(Action<string, ushort?> join)
        {
            onJoin = join;
            SingleEventSystemGuard.Ensure();
            root.SetActive(true);
            StopSearching();
            try
            {
                browser = new LanBrowser();
            }
            catch (Exception e)
            {
                Debug.LogWarning($"ServerBrowserScreen: cannot search the local network ({e.Message}). Joining by address still works.");
            }
            nextQuery = 0f;
            RebuildList();
        }

        private void Close()
        {
            StopSearching();
            if (root != null)
                root.SetActive(false);
        }

        private void StopSearching()
        {
            browser?.Dispose();
            browser = null;
        }

        private void Update()
        {
            if (browser == null || !root.activeSelf)
                return;

            float now = Time.realtimeSinceStartup;
            if (now >= nextQuery)
            {
                nextQuery = now + QueryInterval;
                browser.Query();
            }

            if (browser.Poll(now))
                RebuildList();
        }

        private void RebuildList()
        {
            MenuUi.DestroyChildren(list);
            int count = browser != null ? browser.Servers.Count : 0;
            if (browser == null)
                status.text = "Searching the local network is unavailable. Join by address below.";
            else if (count == 0)
                status.text = "Searching the local network…";
            else
                status.text = count == 1 ? "1 game found" : $"{count} games found";

            for (int i = 0; i < count && i < MaxRows; i++)
            {
                LanServerInfo server = browser.Servers[i];
                string state = server.IsFull ? "full" : server.Phase == LobbyPhase.InMatch ? "in match" : "in lobby";
                string mode = LobbyRules.TeamsEnabled(server.teamCount) ? $"{server.teamCount} teams" : "free-for-all";
                string text = $"{server.name}   ·   {server.map}   ·   {server.players}/{server.maxPlayers}   ·   {mode}   ·   {state}";

                Button row = MenuUi.CreateButton(list, text, () => Join(server.address, (ushort)server.port), 48f);
                row.interactable = !server.IsFull;
                TMP_Text label = row.GetComponentInChildren<TMP_Text>();
                label.alignment = TextAlignmentOptions.MidlineLeft;
            }
        }

        private void JoinTypedAddress()
        {
            GameSession.ParseAddress(addressField.text, out string address, out ushort? port);
            Join(address, port);
        }

        private void Join(string address, ushort? port)
        {
            Action<string, ushort?> join = onJoin;
            Close();
            join?.Invoke(address, port);
        }

        private void Build()
        {
            MenuUi.CreateCanvas(gameObject, short.MaxValue - 3);
            root = MenuUi.CreateOverlay(transform, "Root");
            RectTransform panel = MenuUi.CreatePanel(root.transform, new Vector2(1180f, 800f));

            MenuUi.CreateLabel(panel, "Join a game", 44f, 56f);
            status = MenuUi.CreateLabel(panel, string.Empty, 22f, 30f);
            status.color = MenuUi.MutedTextColor;

            RectTransform listColumn = MenuUi.CreateRow(panel, "Games", 450f);
            list = MenuUi.CreateColumn(listColumn, "List", 0f, 8f);

            MenuUi.CreateLabel(panel, "Or by address (address or address:port; empty is this machine)", 20f, 26f,
                               TextAlignmentOptions.MidlineLeft).color = MenuUi.MutedTextColor;
            RectTransform direct = MenuUi.CreateRow(panel, "Direct", 52f, 16f);
            addressField = MenuUi.CreateInputField(direct, "192.168.1.20:7770", 52f);
            addressField.onSubmit.AddListener(_ => JoinTypedAddress());
            Button connect = MenuUi.CreateButton(direct, "Connect", JoinTypedAddress, 52f);
            LayoutElement connectLayout = connect.GetComponent<LayoutElement>();
            connectLayout.flexibleWidth = 0f;
            connectLayout.preferredWidth = 220f;

            RectTransform buttons = MenuUi.CreateRow(panel, "Buttons", 58f, 16f);
            MenuUi.CreateButton(buttons, "Back", Close, 58f);
        }
    }
}
