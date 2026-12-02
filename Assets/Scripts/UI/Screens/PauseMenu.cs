using System.Collections;
using FishNet.Managing;
using GAUNTLET.Networking;
using UnityEngine;
using UnityEngine.UIElements;

#if UNITY_EDITOR
using UnityEditor;
#endif

namespace GAUNTLET.UI
{
    /// <summary>
    /// The Escape menu over gameplay: Resume, Lobby (the Tab overlay), Return to lobby (the lobby
    /// owner, during a match), Settings, Main menu and Quit. <see cref="UIRoot"/> opens it when
    /// Escape is pressed outside the main menu with no other screen to close. While it is open
    /// the cursor is free and gameplay input is ignored, like every screen.
    /// </summary>
    public sealed class PauseMenu : UIScreen
    {
        private Button resumeButton;
        private Button lobbyButton;
        private Button returnToLobbyButton;
        private Label context;
        private static bool leaving;

        protected override Focusable InitialFocus => resumeButton;

        protected override void Build(VisualElement root)
        {
            var screen = Ui.El("au-screen", "g-menu-screen");
            root.Add(screen);
            screen.Add(Ui.Dim());
            var main = Ui.El("au-screen-main");
            screen.Add(main);

            main.Add(Ui.Text("PAUSED", "au-display-lg"));
            context = Ui.PlainText(string.Empty, "au-label", "g-tagline");
            context.style.marginBottom = 32;
            main.Add(context);

            var menu = Ui.El("g-menu");
            resumeButton = Ui.MenuButton("Resume", "play", Close);
            menu.Add(resumeButton);
            lobbyButton = Ui.MenuButton("Lobby", "player", OpenLobby);
            menu.Add(lobbyButton);
            returnToLobbyButton = Ui.MenuButton("Return to lobby", "back", ReturnToLobby);
            menu.Add(returnToLobbyButton);
            menu.Add(Ui.MenuButton("Settings", "settings", () => UIRoot.Get<SettingsScreen>().Open()));
            menu.Add(Ui.MenuButton("Main menu", "leave", ConfirmMainMenu));
            menu.Add(Ui.MenuButton("Quit", "quit", ConfirmQuit));
            main.Add(menu);

            screen.Add(Ui.HintBar(("Esc", "Resume")));
        }

        protected override void OnOpen()
        {
            bool hasLobby = Lobby.TryGetInstance(out Lobby lobby);
            Ui.Show(lobbyButton, LobbyScreen.CanToggle);
            Ui.Show(returnToLobbyButton, hasLobby && lobby.Phase == LobbyPhase.InMatch && lobby.HubEnabled && lobby.IsLocalOwner);
            string scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;
            context.text = hasLobby && lobby.Phase == LobbyPhase.InMatch
                ? $"MATCH · {scene.ToUpperInvariant()}"
                : hasLobby && lobby.InHub ? "LOBBY" : scene.ToUpperInvariant();
        }

        private void OpenLobby()
        {
            Close();
            UIRoot.Get<LobbyScreen>().OpenOverlay();
        }

        private void ReturnToLobby()
        {
            if (Lobby.TryGetInstance(out Lobby lobby))
                lobby.RequestReturnToLobby();
            Close();
        }

        private static void ConfirmMainMenu()
        {
            bool hosting = Lobby.TryGetInstance(out Lobby lobby) && lobby.IsServer;
            UIDialog.Confirm(hosting ? "End the session?" : "Leave to the main menu?",
                hosting ? "You are hosting: everyone is disconnected." : "You leave this game.",
                hosting ? "End session" : "Leave", LeaveToMainMenu, danger: true, icon: "leave");
        }

        private static void ConfirmQuit()
        {
            UIDialog.Confirm("Quit GAUNTLET?", "Leaves this game and closes the game.", "Quit", QuitApplication, danger: true, icon: "quit");
        }

        public static void LeaveToMainMenu()
        {
            if (leaving)
                return;
            leaving = true;
            StopNetwork();
            GameSession.ReturnToMenu();
            UIRoot.Run(ClearLeavingNextFrame());
        }

        /// <summary>Leaves any session, then quits (or stops play mode).</summary>
        public static void QuitApplication()
        {
            if (leaving)
                return;
            leaving = true;
            StopNetwork();
            UIRoot.Run(QuitAfterShutdown());
        }

        private static void StopNetwork()
        {
            NetworkManager networkManager = UnityEngine.Object.FindFirstObjectByType<NetworkManager>();
            // Leaving on purpose: the menu has nothing to explain afterwards.
            if (networkManager != null)
                GameSession.Leave(networkManager);
        }

        private static IEnumerator ClearLeavingNextFrame()
        {
            yield return null;
            leaving = false;
        }

        private static IEnumerator QuitAfterShutdown()
        {
            yield return null;
            leaving = false;
#if UNITY_EDITOR
            EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }
    }
}
