using System;
using GAUNTLET.Networking;
using UnityEngine;
using UnityEngine.UIElements;

namespace GAUNTLET.UI
{
    /// <summary>
    /// The main menu: Host, Join, Test server, Tutorial, Settings, Quit; the reason the last join
    /// or session ended (<see cref="JoinStatus"/>); the build id in the corner. It decides nothing
    /// about sessions: <see cref="MenuController"/> opens it with what each button does, and
    /// closes it while a session is being joined or is on.
    /// </summary>
    public sealed class MainMenuScreen : UIScreen
    {
        /// <summary>What the buttons do. Set by <see cref="MenuController"/>.</summary>
        public struct Actions
        {
            public Action host;
            public Action join;
            public Action joinTestServer;
            public Action tutorial;
            /// <summary>The test server's address, or null when none is set.</summary>
            public Func<string> testServer;
        }

        private Actions actions;
        private Button hostButton;
        private Button testServerButton;
        private Label testServerLabel;
        private VisualElement statusRow;
        private Label status;
        private string message;
        private string lastStatus;

        protected override Focusable InitialFocus => hostButton;

        public void Show(Actions menuActions)
        {
            actions = menuActions;
            message = null;
            lastStatus = null;
            Open();
        }

        /// <summary>A message of the menu's own, until the next join changes the status.</summary>
        public void ShowMessage(string text)
        {
            message = text;
            lastStatus = null;
        }

        protected override void Build(VisualElement root)
        {
            var screen = Ui.El("au-screen", "g-menu-screen");
            root.Add(screen);
            screen.Add(Ui.Backdrop());

            var main = Ui.El("au-screen-main");
            screen.Add(main);
            main.Add(Ui.Text("GAUNTLET", "au-display-xl", "g-title"));
            main.Add(Ui.Text("MULTIPLAYER MELEE ARENA", "au-label", "g-tagline"));

            var menu = Ui.El("g-menu");
            hostButton = Ui.MenuButton("Host game", "host", () => actions.host?.Invoke());
            menu.Add(hostButton);
            menu.Add(Ui.MenuButton("Join game", "servers", () => actions.join?.Invoke()));
            testServerButton = Ui.MenuButton("Test server", "network", () => actions.joinTestServer?.Invoke());
            menu.Add(testServerButton);
            testServerLabel = Ui.PlainText(string.Empty, "g-meta");
            menu.Add(testServerLabel);
            menu.Add(Ui.MenuButton("Tutorial", "play", () => actions.tutorial?.Invoke()));
            menu.Add(Ui.MenuButton("Settings", "settings", () => UIRoot.Get<SettingsScreen>().Open()));
            menu.Add(Ui.MenuButton("Quit", "quit", ConfirmQuit));
            main.Add(menu);

            statusRow = Ui.El("g-status-row");
            statusRow.Add(Ui.Icon("warning", "au-icon-warning"));
            status = Ui.PlainText(string.Empty, "g-status");
            statusRow.Add(status);
            main.Add(statusRow);

            var footer = Ui.El("g-footer");
            footer.pickingMode = PickingMode.Ignore;
            footer.Add(Ui.El("au-spacer"));
            footer.Add(Ui.Text($"BUILD {BuildIdentity.Id}  ·  PROTOCOL {NetProtocol.Version}", "g-build"));
            screen.Add(footer);
        }

        protected override void OnOpen()
        {
            string address = actions.testServer?.Invoke();
            bool set = !string.IsNullOrEmpty(address);
            testServerButton.SetEnabled(set);
            testServerLabel.text = set ? address : "not set (NetworkManager prefab, or -testserver host:port)";
            Refresh();
        }

        // The root menu stays: Escape here does nothing.
        public override bool OnBack() => false;

        public override void Tick() => Refresh();

        private void Refresh()
        {
            string text = JoinStatus.Describe();
            if (string.IsNullOrEmpty(text))
                text = message;
            if (text == lastStatus)
                return;
            lastStatus = text;
            status.text = text ?? string.Empty;
            Ui.Show(statusRow, !string.IsNullOrEmpty(text));
        }

        private static void ConfirmQuit()
        {
            UIDialog.Confirm("Quit GAUNTLET?", "Close the game.", "Quit", PauseMenu.QuitApplication, danger: true, icon: "quit");
        }
    }
}
