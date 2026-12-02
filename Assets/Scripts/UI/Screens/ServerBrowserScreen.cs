using System;
using GAUNTLET.Networking;
using UnityEngine;
using UnityEngine.UIElements;

namespace GAUNTLET.UI
{
    /// <summary>
    /// The Join screen: the test server (when one is set) pinned at the top, the games found on
    /// the local network (<see cref="LanBrowser"/>, searched only while this is open), and fields to
    /// join by address and for the join password (remembered, sent with every join).
    ///
    /// Click a game to select it, double-click (or Join) to join. Games of another build or
    /// protocol (<see cref="LanServerInfo.VersionProblem"/>) and full games cannot be joined. Text
    /// from the network is drawn as plain text, never rich text. It connects to nothing itself:
    /// <see cref="Show"/> is given what to do with the chosen address.
    /// </summary>
    public sealed class ServerBrowserScreen : UIScreen
    {
        private const string PasswordKey = "gauntlet.joinPassword";
        private const float QueryInterval = 1f;

        /// <summary>The join password the player last typed. Empty for none.</summary>
        public static string SavedPassword
        {
            get => PlayerPrefs.GetString(PasswordKey, string.Empty);
            set => PlayerPrefs.SetString(PasswordKey, value ?? string.Empty);
        }

        private ScrollView list;
        private Label status;
        private TextField addressField;
        private TextField passwordField;
        private Button joinButton;
        private LanBrowser browser;
        private Action<string, ushort?> onJoin;
        private Func<string> testServer;
        private float nextQuery;

        // The selected row: an address and port, and whether it can be joined.
        private VisualElement selectedRow;
        private string selectedAddress;
        private ushort? selectedPort;

        protected override Focusable InitialFocus => addressField;

        /// <summary>Opens the screen. <paramref name="join"/> gets the address and, if one was given, the port.</summary>
        public void Show(Action<string, ushort?> join, Func<string> testServerAddress)
        {
            onJoin = join;
            testServer = testServerAddress;
            Open();
        }

        protected override void Build(VisualElement root)
        {
            var screen = Ui.El("au-screen");
            root.Add(screen);
            screen.Add(Ui.Backdrop());
            var main = Ui.El("au-screen-main");
            screen.Add(main);

            VisualElement header = Ui.Header("Join a game", Close, out _);
            status = Ui.Text(string.Empty, "au-caption");
            header.Add(status);
            main.Add(header);

            var head = Ui.El("au-srow", "au-srow-head");
            head.style.maxWidth = 1040;
            head.Add(Ui.El("au-scol-lock"));
            head.Add(Ui.Text("NAME", "au-scol-name"));
            head.Add(Ui.Text("MAP", "au-scol-map"));
            head.Add(Ui.Text("MODE", "au-scol-map"));
            head.Add(Ui.Text("PLAYERS", "au-scol-players"));
            head.Add(Ui.Text("STATUS", "g-scol-state"));
            main.Add(head);

            list = new ScrollView(ScrollViewMode.Vertical);
            list.AddToClassList("g-browser-list");
            main.Add(list);

            var bar = Ui.El("g-join-bar");
            var addressCol = Ui.El("g-col");
            addressCol.Add(Ui.Text("ADDRESS", "au-label"));
            addressField = Ui.Field("host or host:port (empty: this machine)");
            addressField.RegisterCallback<KeyDownEvent>(evt =>
            {
                if (evt.keyCode == KeyCode.Return || evt.keyCode == KeyCode.KeypadEnter)
                    JoinTypedAddress();
            });
            addressCol.Add(addressField);
            bar.Add(addressCol);
            var passwordCol = Ui.El("g-col");
            passwordCol.Add(Ui.Text("PASSWORD", "au-label"));
            passwordField = Ui.Field("only for games with a lock", password: true);
            passwordField.RegisterValueChangedCallback(evt => SavedPassword = evt.newValue);
            passwordCol.Add(passwordField);
            bar.Add(passwordCol);
            bar.Add(Ui.Button("Connect", JoinTypedAddress, icon: "network"));
            bar.Add(Ui.El("au-spacer"));
            joinButton = Ui.Button("Join", JoinSelected, ButtonStyle.Primary, ButtonSize.Large, "play");
            bar.Add(joinButton);
            main.Add(bar);
            main.style.paddingBottom = 56;

            screen.Add(Ui.HintBar(("Esc", "Back"), ("2× click", "Join a game")));
        }

        protected override void OnOpen()
        {
            passwordField.SetValueWithoutNotify(SavedPassword);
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
            Select(null, null, null);
            RebuildList();
        }

        protected override void OnClose() => StopSearching();

        private void StopSearching()
        {
            browser?.Dispose();
            browser = null;
        }

        public override void Tick()
        {
            if (browser == null)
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
            string keep = selectedAddress;
            ushort? keepPort = selectedPort;
            list.Clear();
            Select(null, null, null);

            string test = testServer?.Invoke();
            if (!string.IsNullOrEmpty(test))
            {
                GameSession.ParseAddress(test, out string address, out ushort? port);
                VisualElement row = Row("Test server", test, "—", "—", "rented", false, false, address, port);
                row.AddToClassList("g-srow-pinned");
                list.Add(row);
                if (address == keep && port == keepPort)
                    Select(row, address, port);
            }

            int count = browser != null ? browser.Servers.Count : 0;
            for (int i = 0; i < count; i++)
            {
                LanServerInfo server = browser.Servers[i];
                string version = server.VersionProblem(BuildIdentity.Id, NetProtocol.Version);
                string state = version ?? (server.IsFull ? "full" : PhaseText(server.Phase));
                string mode = LobbyRules.TeamsEnabled(server.teamCount) ? $"{server.teamCount} teams" : "free-for-all";
                bool blocked = server.IsFull || version != null;
                ushort port = (ushort)server.port;
                VisualElement row = Row(server.name, server.map, mode, $"{server.players}/{server.maxPlayers}", state,
                                        server.hasPassword, blocked, server.address, port);
                list.Add(row);
                if (!blocked && server.address == keep && port == keepPort)
                    Select(row, server.address, port);
            }

            if (browser == null)
                status.text = "LAN SEARCH UNAVAILABLE · JOIN BY ADDRESS";
            else if (count == 0)
                status.text = "SEARCHING THE LOCAL NETWORK…";
            else
                status.text = count == 1 ? "1 GAME FOUND" : $"{count} GAMES FOUND";

            if (count == 0 && string.IsNullOrEmpty(test))
                list.Add(Ui.Text("No games on the local network yet. Host one, or join by address below.", "g-empty"));
            Ui.Chrome(list);
        }

        private VisualElement Row(string name, string map, string mode, string players, string state,
                                  bool locked, bool blocked, string address, ushort? port)
        {
            var row = Ui.El("au-srow");
            row.style.maxWidth = 1040;
            row.EnableInClassList("is-full", blocked);
            row.EnableInClassList("is-bad", blocked);
            var lockCol = Ui.El("au-scol-lock");
            if (locked)
                lockCol.Add(Ui.Icon("lock", "au-icon-sm", "au-icon-gold"));
            row.Add(lockCol);
            // Everything here but the test server's label came from the network.
            row.Add(Ui.PlainText(name, "au-scol-name"));
            row.Add(Ui.PlainText(map, "au-scol-map"));
            row.Add(Ui.PlainText(mode, "au-scol-map"));
            row.Add(Ui.PlainText(players, "au-scol-players"));
            row.Add(Ui.PlainText(state.ToUpperInvariant(), "g-scol-state"));
            if (locked)
                row.tooltip = "Needs the join password: type it in the password field first.";

            if (!blocked)
            {
                row.RegisterCallback<PointerEnterEvent>(_ => UISounds.Play(UISound.Hover));
                row.RegisterCallback<ClickEvent>(evt =>
                {
                    Select(row, address, port);
                    if (evt.clickCount >= 2)
                        JoinSelected();
                });
            }
            else
            {
                row.RegisterCallback<ClickEvent>(_ => UISounds.Play(UISound.Deny));
            }
            return row;
        }

        private void Select(VisualElement row, string address, ushort? port)
        {
            selectedRow?.RemoveFromClassList("is-selected");
            selectedRow = row;
            selectedAddress = address;
            selectedPort = port;
            row?.AddToClassList("is-selected");
            joinButton?.SetEnabled(row != null);
        }

        private static string PhaseText(LobbyPhase phase)
        {
            switch (phase)
            {
                case LobbyPhase.InMatch: return "in match";
                case LobbyPhase.Loading: return "loading";
                default: return "in lobby";
            }
        }

        private void JoinSelected()
        {
            if (selectedRow == null)
                return;
            Join(selectedAddress, selectedPort);
        }

        private void JoinTypedAddress()
        {
            GameSession.ParseAddress(addressField.value, out string address, out ushort? port);
            Join(address, port);
        }

        private void Join(string address, ushort? port)
        {
            Action<string, ushort?> join = onJoin;
            UISounds.Play(UISound.Confirm);
            Close();
            join?.Invoke(address, port);
        }
    }
}
