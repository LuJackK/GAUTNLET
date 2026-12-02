using GAUNTLET.Networking;
using Fragsurf.Movement;
using UnityEngine;
using UnityEngine.UIElements;

namespace GAUNTLET.UI
{
    /// <summary>
    /// The HUD over gameplay: in the lobby hub, the banner reminding that Tab opens the lobby; in a
    /// match, the local player's stocks as small hexes in their colour (filled for each left,
    /// outlined for each lost). A HUD: it never takes clicks or input. The health, stamina and
    /// speed readouts are still the uGUI ones on the player prefab (Hud/).
    /// </summary>
    public sealed class MatchHud : UIScreen
    {
        private VisualElement lobbyBanner;
        private Label lobbyText;
        private VisualElement stockRow;

        // What the stock row shows now, to rebuild it only when that changes.
        private int shownStocks = -1;
        private int shownTotal = -1;
        private Color shownColor;

        public override UILayer Layer => UILayer.Hud;
        public override bool ClosesOnMenuReturn => false;

        protected override void Build(VisualElement root)
        {
            var top = Ui.El("g-hud-top");
            root.Add(top);

            lobbyBanner = Ui.El("g-banner");
            lobbyBanner.Add(Ui.Text("TAB", "au-key"));
            lobbyText = Ui.Text(string.Empty);
            lobbyBanner.Add(lobbyText);
            top.Add(lobbyBanner);

            stockRow = Ui.El("g-hud-stocks");
            root.Add(stockRow);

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

            bool stocks = lobby != null && RefreshStocks(lobby);
            Ui.Show(stockRow, stocks);

            // Under a menu the HUD is noise (and would show through its scrim).
            bool show = (hint || stocks) && !UIRoot.BlocksGameplay;
            if (show && !IsOpen)
                Open();
            else if (!show && IsOpen)
                Close();
        }

        // True when the local player is in a running round and has stocks to show.
        private bool RefreshStocks(Lobby lobby)
        {
            if (lobby.Phase != LobbyPhase.InMatch
                || !MatchState.TryGetInstance(out MatchState match) || !match.Active
                || !lobby.TryGetPlayer(lobby.LocalClientId, out LobbyPlayer me)
                || !match.TryGetPlayer(me.clientId, out MatchPlayer standing)
                || standing.spectator)
                return false;

            int left = standing.Alive ? standing.stocks : 0;
            int total = Mathf.Max(left, match.RoundStartingStocks);
            PlayerMaterialManager.TryGetColor(PlayerMaterialManager.DefaultPalette,
                LobbyRules.ColorIndex(me, lobby.Settings.teamCount), out Color color);

            if (left != shownStocks || total != shownTotal || color != shownColor)
            {
                shownStocks = left;
                shownTotal = total;
                shownColor = color;
                stockRow.Clear();
                for (int i = 0; i < total; i++)
                {
                    var hex = new HexStock(color, filled: i < left);
                    hex.AddToClassList("g-hud-stock");
                    hex.pickingMode = PickingMode.Ignore;
                    stockRow.Add(hex);
                }
            }
            return total > 0;
        }

        /// <summary>A flat-topped hexagon drawn in a player's colour: filled, or outlined when lost.</summary>
        private sealed class HexStock : VisualElement
        {
            private readonly Color color;
            private readonly bool filled;

            public HexStock(Color color, bool filled)
            {
                this.color = color;
                this.filled = filled;
                generateVisualContent += Draw;
            }

            private void Draw(MeshGenerationContext ctx)
            {
                Rect r = contentRect;
                float radius = Mathf.Min(r.width, r.height) * 0.5f - 1.5f;
                if (radius <= 0f)
                    return;
                Vector2 c = r.center;

                Painter2D p = ctx.painter2D;
                p.BeginPath();
                for (int i = 0; i < 6; i++)
                {
                    float a = Mathf.Deg2Rad * (60f * i);
                    var v = new Vector2(c.x + radius * Mathf.Cos(a), c.y + radius * Mathf.Sin(a));
                    if (i == 0) p.MoveTo(v); else p.LineTo(v);
                }
                p.ClosePath();

                if (filled)
                {
                    p.fillColor = color;
                    p.Fill();
                    p.strokeColor = new Color(0f, 0f, 0f, 0.55f);
                    p.lineWidth = 1.5f;
                    p.Stroke();
                }
                else
                {
                    p.strokeColor = new Color(color.r, color.g, color.b, 0.45f);
                    p.lineWidth = 1.5f;
                    p.Stroke();
                }
            }
        }
    }
}
