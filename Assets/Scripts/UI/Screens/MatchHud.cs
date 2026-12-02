using GAUNTLET.Networking;
using UnityEngine.UIElements;

namespace GAUNTLET.UI
{
    /// <summary>
    /// The text banners at the top of the screen over gameplay: the round line
    /// (<see cref="RoundController.Describe"/>: round, rule, phase, score) and, in the lobby hub,
    /// the reminder that Tab opens the lobby. A HUD: it never takes clicks or input. The health,
    /// stamina and speed readouts are still the uGUI ones on the player prefab (Hud/).
    /// </summary>
    public sealed class MatchHud : UIScreen
    {
        private VisualElement roundBanner;
        private Label roundText;
        private VisualElement lobbyBanner;
        private Label lobbyText;
        private string lastRound;

        public override UILayer Layer => UILayer.Hud;
        public override bool ClosesOnMenuReturn => false;

        protected override void Build(VisualElement root)
        {
            var top = Ui.El("g-hud-top");
            top.pickingMode = PickingMode.Ignore;
            root.Add(top);

            roundBanner = Ui.El("g-banner", "g-banner-gold");
            roundText = Ui.PlainText(string.Empty);
            roundBanner.Add(roundText);
            top.Add(roundBanner);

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
            // The HUD's own text replaces RoundController's OnGUI line while the UI exists.
            RoundController.ReadoutDrawnByHud = true;

            bool menu = UIRoot.InMenuScene;
            Lobby lobby = !menu && Lobby.TryGetInstance(out Lobby found) ? found : null;

            string round = string.Empty;
            if (lobby != null && lobby.Manager != null && lobby.Manager.TimeManager != null &&
                RoundController.TryGetInstance(out RoundController rounds))
                round = rounds.Describe(lobby.Manager.TimeManager.Tick, lobby.Manager.TimeManager.TickRate);
            if (round != lastRound)
            {
                lastRound = round;
                roundText.text = round.ToUpperInvariant();
            }
            bool hasRound = round.Length > 0;
            Ui.Show(roundBanner, hasRound);

            bool hint = lobby != null && lobby.InHub && LobbyScreen.CanToggle && !UIRoot.IsOpen<LobbyScreen>();
            if (hint)
                lobbyText.text = "LOBBY";
            Ui.Show(lobbyBanner, hint);

            // Under a menu the banners are noise (and would show through its scrim).
            bool show = (hasRound || hint) && !UIRoot.BlocksGameplay;
            if (show && !IsOpen)
                Open();
            else if (!show && IsOpen)
                Close();
        }
    }
}
