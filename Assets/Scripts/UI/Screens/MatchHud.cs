using GAUNTLET.Networking;
using UnityEngine.UIElements;

namespace GAUNTLET.UI
{
    /// <summary>
    /// The text banner at the top of the screen over gameplay: in the lobby hub, the reminder
    /// that Tab opens the lobby. A HUD: it never takes clicks or input. The health, stamina and
    /// speed readouts are still the uGUI ones on the player prefab (Hud/).
    /// </summary>
    public sealed class MatchHud : UIScreen
    {
        private VisualElement lobbyBanner;
        private Label lobbyText;

        public override UILayer Layer => UILayer.Hud;
        public override bool ClosesOnMenuReturn => false;

        protected override void Build(VisualElement root)
        {
            var top = Ui.El("g-hud-top");
            top.pickingMode = PickingMode.Ignore;
            root.Add(top);

            lobbyBanner = Ui.El("g-banner");
            lobbyBanner.Add(Ui.Text("TAB", "au-key"));
            lobbyText = Ui.Text(string.Empty);
            lobbyBanner.Add(lobbyText);
            top.Add(lobbyBanner);

            foreach (VisualElement e in root.Query<VisualElement>().ToList())
                e.pickingMode = PickingMode.Ignore;
        }

        public override void Poll()
        {
            bool menu = UIRoot.InMenuScene;
            Lobby lobby = !menu && Lobby.TryGetInstance(out Lobby found) ? found : null;

            bool hint = lobby != null && lobby.InHub && LobbyScreen.CanToggle && !UIRoot.IsOpen<LobbyScreen>();
            if (hint)
                lobbyText.text = "LOBBY";
            Ui.Show(lobbyBanner, hint);

            // Under a menu the banner is noise (and would show through its scrim).
            bool show = hint && !UIRoot.BlocksGameplay;
            if (show && !IsOpen)
                Open();
            else if (!show && IsOpen)
                Close();
        }
    }
}
