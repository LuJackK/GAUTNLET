using System.Collections.Generic;
using ArenaUI;
using FishNet.Managing;
using FishNet.Transporting;
using Fragsurf.Movement;
using GAUNTLET.Networking;
using UnityEngine;
using UnityEngine.UIElements;

namespace GAUNTLET.UI
{
    /// <summary>
    /// The lobby overlay: the roster, the teams and the rules; during a match, the scoreboard
    /// (teams, stocks, round wins and ping, no rules: they are fixed once the match starts).
    /// It decides itself when to show
    /// (<see cref="Poll"/>, every frame):
    /// <list type="bullet">
    /// <item>while connecting: a "Connecting" card with Cancel;</item>
    /// <item>while a scene loads, and in a lobby without a hub (which waits in the menu): always;</item>
    /// <item>in the lobby hub and during a match: when the player opens it with <see cref="ToggleKey"/>
    /// (Tab), closed again with Tab or Escape. <see cref="MatchHud"/> shows the reminder.</item>
    /// </list>
    /// Everyone can rename themselves and, in a team game, switch team (in the lobby only). The
    /// lobby owner (<see cref="LobbyPlayer.isOwner"/>) also sets the rules, kicks, starts the match
    /// and returns everyone to the lobby. Every change is a request to the server
    /// (<see cref="Lobby.RequestSettings"/> and the others), the host's own included; the server
    /// checks the sender is the owner. Only the host process sees the join password field.
    /// </summary>
    public sealed class LobbyScreen : UIScreen
    {
        public const KeyCode ToggleKey = KeyCode.Tab;

        private Lobby lobby;
        private bool dirty = true;
        private bool connecting;
        private bool overlayOpen;
        private LobbyPhase lastPhase;
        private bool lastInHub;

        private VisualElement backdrop;
        private VisualElement dim;
        private VisualElement connectingCard;
        private Label connectingTarget;
        private VisualElement lobbyCard;
        private Label title;
        private Label phaseTag;
        private Label rosterCount;
        private VisualElement scoreHead;
        private Label winsHead;
        private ScrollView roster;
        private VisualElement side;
        private TextField nameField;
        private VisualElement teamRow;
        private Button switchTeamButton;
        private ArenaSelector mapSelector;
        private ArenaSelector maxPlayersSelector;
        private ArenaSelector teamsSelector;
        private VisualElement accessGroup;
        private TextField passwordField;
        private Label status;
        private Button startButton;
        private Button returnButton;
        private Button closeButton;
        private Button leaveButton;

        private readonly List<MapChoice> mapChoices = new List<MapChoice>();
        private readonly List<int> maxPlayerChoices = new List<int>();
        private readonly List<LobbyPlayer> sorted = new List<LobbyPlayer>();
        private bool matchHooked;

        public override bool ClosesOnMenuReturn => false;

        /// <summary>The player may open and close the overlay now (in the hub, or during a match).</summary>
        public static bool CanToggle => Lobby.TryGetInstance(out Lobby lobby) && CanToggleIn(lobby);

        private static bool CanToggleIn(Lobby lobby)
        {
            return IsClientStarted(lobby) && (lobby.InHub || lobby.Phase == LobbyPhase.InMatch);
        }

        private static bool IsClientStarted(Lobby lobby)
        {
            NetworkManager manager = lobby.Manager;
            return manager != null && manager.TransportManager != null && manager.TransportManager.Transport != null &&
                   manager.TransportManager.Transport.GetConnectionState(false) == LocalConnectionState.Started;
        }

        ///// Showing and hiding /////

        /// <summary>Opens the overlay as Tab does (the pause menu's Lobby button). Nothing when it cannot be opened now.</summary>
        public void OpenOverlay()
        {
            if (!CanToggle)
                return;
            overlayOpen = true;
            dirty = true;
        }

        public override void Poll()
        {
            if (lobby == null)
            {
                // GameSession creates it with the NetworkManager; until then there is no session.
                if (!Lobby.TryGetInstance(out lobby))
                    return;
                lobby.Changed += () => dirty = true;
                dirty = true;
            }
            // Created with the NetworkManager, after the lobby.
            if (!matchHooked && MatchState.TryGetInstance(out MatchState match) &&
                RoundController.TryGetInstance(out RoundController rounds) && PlayerPings.TryGetInstance(out PlayerPings pings))
            {
                matchHooked = true;
                match.Changed += () => dirty = true;
                rounds.Changed += () => dirty = true;
                pings.Changed += () => dirty = true;
            }

            // A new phase or scene starts with the overlay closed.
            if (lobby.Phase != lastPhase || lobby.InHub != lastInHub)
            {
                if (lobby.Phase == LobbyPhase.Loading && lastPhase != LobbyPhase.Loading)
                    UISounds.Play(UISound.MatchFound);
                lastPhase = lobby.Phase;
                lastInHub = lobby.InHub;
                overlayOpen = false;
                dirty = true;
            }

            bool canToggle = CanToggleIn(lobby);
            if (canToggle && !UIRoot.IsOpen<PauseMenu>() && UIRoot.KeyDown(ToggleKey))
            {
                overlayOpen = !overlayOpen;
                UISounds.Play(overlayOpen ? UISound.Confirm : UISound.Back);
                dirty = true;
            }
            if (!canToggle)
                overlayOpen = false;

            bool show = ShouldShow(out bool nowConnecting);
            if (nowConnecting != connecting)
            {
                connecting = nowConnecting;
                dirty = true;
            }

            if (show && !IsOpen)
            {
                Open();
                dirty = true;
            }
            else if (!show && IsOpen)
            {
                Close();
            }

            if (IsOpen && dirty)
                Refresh();
        }

        public override bool OnBack()
        {
            // Only the overlay the player opened closes; a forced one (loading, connecting) stays.
            if (!overlayOpen)
                return false;
            overlayOpen = false;
            Close();
            return true;
        }

        private bool ShouldShow(out bool isConnecting)
        {
            isConnecting = false;
            NetworkManager manager = lobby.Manager;
            if (manager == null || manager.TransportManager == null || manager.TransportManager.Transport == null)
                return false;

            LocalConnectionState client = manager.TransportManager.Transport.GetConnectionState(false);
            if (client == LocalConnectionState.Starting || (client == LocalConnectionState.Started && lobby.Phase == LobbyPhase.None))
            {
                isConnecting = true;
                return true;
            }
            if (client != LocalConnectionState.Started)
                return false;

            // While a scene loads, and in a lobby that waits in the menu (no hub), it is the screen.
            if (lobby.Phase == LobbyPhase.Loading || (lobby.Phase == LobbyPhase.Lobby && !lobby.InHub))
                return true;
            return overlayOpen;
        }

        protected override void OnOpen()
        {
            bool menu = UIRoot.InMenuScene;
            Ui.Show(backdrop, menu);
            Ui.Show(dim, !menu);
        }

        ///// Construction /////

        protected override void Build(VisualElement root)
        {
            backdrop = Ui.Backdrop();
            dim = Ui.Dim();
            root.Add(backdrop);
            root.Add(dim);

            // Connecting: a small card.
            VisualElement connectingCenter = Ui.Panel(out connectingCard);
            connectingCard.style.width = 460;
            var head = Ui.El("au-dialog-head");
            head.Add(Ui.Icon("network", "au-icon-lg"));
            head.Add(Ui.Text("CONNECTING…", "au-heading"));
            connectingCard.Add(head);
            connectingTarget = Ui.PlainText(string.Empty, "au-dialog-body");
            connectingCard.Add(connectingTarget);
            var connectingFoot = Ui.El("au-dialog-foot");
            connectingFoot.Add(Ui.Button("Cancel", Leave, ButtonStyle.Ghost, ButtonSize.Small, back: true));
            connectingCard.Add(connectingFoot);
            root.Add(connectingCenter);

            // The lobby.
            VisualElement lobbyCenter = Ui.Panel(out lobbyCard, "g-lobby");
            root.Add(lobbyCenter);

            var top = Ui.El("g-panel-head");
            top.Add(Ui.Icon("host", "au-icon-lg", "au-icon-accent"));
            title = Ui.PlainText("LOBBY", "au-display-lg");
            title.style.flexShrink = 1;
            title.style.overflow = Overflow.Hidden;
            title.style.textOverflow = TextOverflow.Ellipsis;
            top.Add(title);
            top.Add(Ui.El("au-spacer"));
            phaseTag = Ui.Text("LOBBY", "g-tag", "g-tag-gold");
            phaseTag.style.marginBottom = 12;
            top.Add(phaseTag);
            // One way out, the corner X (Tab and Escape do the same); no extra buttons saying so.
            closeButton = Ui.IconButton("close", "Close (Tab)", CloseOverlay, back: true);
            closeButton.style.marginLeft = 12;
            closeButton.style.marginBottom = 6;
            top.Add(closeButton);
            lobbyCard.Add(top);

            var body = Ui.El("g-lobby-body");
            lobbyCard.Add(body);

            // Left: the roster.
            var rosterColumn = Ui.El("g-roster", "au-roster");
            rosterColumn.style.width = StyleKeyword.Auto;
            var rosterHead = Ui.El("au-roster-head");
            rosterHead.Add(Ui.Text("PLAYERS", "au-heading"));
            rosterHead.Add(Ui.El("au-spacer"));
            rosterCount = Ui.Text(string.Empty, "au-label", "au-roster-count");
            rosterHead.Add(rosterCount);
            rosterColumn.Add(rosterHead);
            // Column heads, during a match only.
            scoreHead = Ui.El("g-score-head");
            scoreHead.Add(Ui.Text("PLAYER", "au-label", "g-col-name"));
            scoreHead.Add(Ui.Text("STOCKS", "au-label", "g-col-stocks"));
            winsHead = Ui.Text("WINS", "au-label", "g-col-wins");
            scoreHead.Add(winsHead);
            scoreHead.Add(Ui.Text("PING", "au-label", "g-col-ping"));
            rosterColumn.Add(scoreHead);
            roster = new ScrollView(ScrollViewMode.Vertical);
            roster.AddToClassList("g-roster-list");
            rosterColumn.Add(roster);
            body.Add(rosterColumn);

            // Right: you, the rules, access.
            side = new ScrollView(ScrollViewMode.Vertical);
            side.AddToClassList("g-side");
            body.Add(side);

            side.Add(Ui.SettingGroup("You"));
            nameField = Ui.Field("Name", maxLength: LobbyRules.MaxNameLength);
            nameField.isDelayed = true;
            nameField.RegisterValueChangedCallback(evt =>
            {
                if (evt.target != nameField || lobby == null)
                    return;
                lobby.SetLocalName(evt.newValue);
                dirty = true;
            });
            side.Add(Ui.SettingRow("Name", null, nameField));
            switchTeamButton = Ui.Button("Switch team", SwitchTeam, size: ButtonSize.Small);
            teamRow = Ui.SettingRow("Team", null, switchTeamButton);
            side.Add(teamRow);

            side.Add(Ui.SettingGroup("Rules"));
            mapSelector = Ui.Selector(new[] { "—" }, 0, SelectMap);
            side.Add(Ui.SettingRow("Map", null, mapSelector));
            maxPlayersSelector = Ui.Selector(new[] { "—" }, 0, SelectMaxPlayers);
            side.Add(Ui.SettingRow("Max players", null, maxPlayersSelector));
            var teamChoices = new List<string> { "OFF" };
            for (int t = 2; t <= LobbyRules.MaxTeams; t++)
                teamChoices.Add($"{t} TEAMS");
            teamsSelector = Ui.Selector(teamChoices, 0, SelectTeams);
            side.Add(Ui.SettingRow("Teams", null, teamsSelector));

            accessGroup = Ui.El();
            accessGroup.Add(Ui.SettingGroup("Access"));
            passwordField = Ui.Field("No password", password: true);
            passwordField.isDelayed = true;
            passwordField.RegisterValueChangedCallback(evt =>
            {
                if (evt.target == passwordField && lobby != null && lobby.IsServer)
                    lobby.ServerSetPassword(evt.newValue);
            });
            accessGroup.Add(Ui.SettingRow("Join password", "Empty: anyone can join.", passwordField));
            side.Add(accessGroup);

            status = Ui.Text(string.Empty, "g-lobby-status");
            lobbyCard.Add(status);

            var foot = Ui.El("g-lobby-foot");
            leaveButton = Ui.Button("Leave", ConfirmLeave, ButtonStyle.Danger, ButtonSize.Medium, "leave");
            leaveButton.style.marginLeft = 0;
            foot.Add(leaveButton);
            foot.Add(Ui.El("au-spacer"));
            returnButton = Ui.Button("Return to lobby", ReturnToLobby, icon: "back");
            foot.Add(returnButton);
            startButton = Ui.Button("Start match", StartMatch, ButtonStyle.Primary, ButtonSize.Large, "play");
            foot.Add(startButton);
            lobbyCard.Add(foot);
        }

        ///// Contents /////

        private void Refresh()
        {
            dirty = false;
            Ui.Show(connectingCard.parent, connecting);
            Ui.Show(lobbyCard.parent, !connecting);

            if (connecting)
            {
                Transport transport = lobby.Manager.TransportManager.Transport;
                connectingTarget.text = JoinStatus.Target ?? $"{transport.GetClientAddress()}:{transport.GetPort()}";
                return;
            }

            LobbySettings settings = lobby.Settings;
            bool lobbyPhase = lobby.Phase == LobbyPhase.Lobby || lobby.Phase == LobbyPhase.Loading;
            bool inMatch = lobby.Phase == LobbyPhase.InMatch;
            bool hosting = lobby.IsServer;
            bool owner = lobby.IsLocalOwner;
            bool editable = owner && lobby.Phase == LobbyPhase.Lobby && (lobby.InHub || !lobby.HubEnabled);
            bool teams = LobbyRules.TeamsEnabled(settings.teamCount);
            bool canToggle = CanToggleIn(lobby);

            title.text = inMatch && !string.IsNullOrEmpty(lobby.CurrentMap) ? lobby.CurrentMap.ToUpperInvariant() : settings.name;
            phaseTag.text = lobby.Phase == LobbyPhase.Loading ? "LOADING" : inMatch ? RoundLabel() : "LOBBY";
            Ui.Show(phaseTag, phaseTag.text.Length > 0);
            // In a match the rules are fixed: the overlay is the scoreboard, without them.
            Ui.Show(side, !inMatch);
            Ui.Show(scoreHead, inMatch);
            Ui.Show(winsHead, inMatch && !teams);

            Ui.Show(startButton, lobbyPhase && owner);
            startButton.SetEnabled(editable);
            Ui.Show(returnButton, inMatch && owner && lobby.HubEnabled);
            Ui.Show(closeButton, canToggle);

            // Rules: the owner's to change, everyone sees them.
            RefreshMapChoices(settings);
            mapSelector.SetEnabled(editable && mapChoices.Count > 1);
            RefreshMaxPlayers(settings);
            maxPlayersSelector.SetEnabled(editable);
            teamsSelector.SetValueWithoutNotify(teams ? settings.teamCount - 1 : 0);
            teamsSelector.SetEnabled(editable);

            Ui.Show(teamRow, teams);
            switchTeamButton.SetEnabled(lobby.Phase == LobbyPhase.Lobby);
            bool editingName = nameField.panel?.focusController.focusedElement is VisualElement focused &&
                               (focused == nameField || nameField.Contains(focused));
            if (!editingName)
                nameField.SetValueWithoutNotify(lobby.TryGetLocalPlayer(out LobbyPlayer me) ? me.name : Lobby.LocalPlayerName);

            // Only the process that runs the session knows the password; nobody else sees the field.
            Ui.Show(accessGroup, hosting);
            // A new session starts with no password, but the field kept the last one's text.
            if (hosting && !lobby.ServerHasPassword && passwordField.value.Length > 0)
                passwordField.SetValueWithoutNotify(string.Empty);

            string ownerName = lobby.TryGetOwner(out LobbyPlayer lobbyOwner) ? lobbyOwner.name : null;
            if (lobby.Phase == LobbyPhase.Loading)
                status.text = string.IsNullOrEmpty(lobby.CurrentMap) ? "Loading…" : $"Loading {lobby.CurrentMap}…";
            else if (lobby.Phase == LobbyPhase.Lobby && lobby.HubEnabled && !lobby.InHub)
                status.text = "Loading the lobby…";
            else if (inMatch || owner)
                status.text = string.Empty;
            else
                status.text = ownerName != null ? $"Waiting for {ownerName} to start the match." : "Waiting for the match to start.";
            Ui.Show(status, status.text.Length > 0);

            RebuildRoster(settings, owner, inMatch);
            Ui.Chrome(Root);
        }

        private void RebuildRoster(LobbySettings settings, bool owner, bool inMatch)
        {
            roster.Clear();
            int count = lobby.Players.Count;
            rosterCount.text = $"{count} / {settings.maxPlayers}";
            int localId = lobby.LocalClientId;
            bool teams = LobbyRules.TeamsEnabled(settings.teamCount);
            MatchState match = null;
            bool scoring = inMatch && MatchState.TryGetInstance(out match) && match.Active;
            RoundController.TryGetInstance(out RoundController rounds);
            PlayerPings.TryGetInstance(out PlayerPings pings);

            sorted.Clear();
            for (int i = 0; i < count; i++)
                sorted.Add(lobby.Players[i]);
            sorted.Sort((a, b) =>
            {
                if (teams && a.team != b.team)
                    return (a.team < 0 ? int.MaxValue : a.team).CompareTo(b.team < 0 ? int.MaxValue : b.team);
                if (scoring)
                {
                    int byStanding = Standing(match, b.clientId).CompareTo(Standing(match, a.clientId));
                    if (byStanding != 0)
                        return byStanding;
                }
                return a.slot.CompareTo(b.slot);
            });

            int lastTeam = int.MinValue;
            foreach (LobbyPlayer player in sorted)
            {
                PlayerMaterialManager.TryGetColor(PlayerMaterialManager.DefaultPalette, LobbyRules.ColorIndex(player, settings.teamCount), out Color color);
                if (inMatch && teams && player.team != lastTeam)
                {
                    lastTeam = player.team;
                    roster.Add(TeamHeader(player.team, color, Wins(rounds, player.team)));
                }
                bool isLocal = player.clientId == localId;
                bool canKick = owner && !isLocal && !player.isHost;
                VisualElement row = RosterRow(player, color, isLocal, teams && !inMatch, canKick && !inMatch);
                if (inMatch)
                    AddScoreColumns(row, player, color, scoring ? match : null, teams ? -1 : Wins(rounds, player.clientId));
                AddPing(row, pings, player.clientId);
                roster.Add(row);
            }
        }

        // Higher is better: still in with more stocks, then out later.
        private static int Standing(MatchState match, int clientId)
        {
            if (!match.TryGetPlayer(clientId, out MatchPlayer p) || p.spectator)
                return int.MinValue;
            return p.Alive ? 1000 + p.stocks : p.eliminationOrder;
        }

        private static int Wins(RoundController rounds, int side)
        {
            RoundScore[] scores = rounds != null ? rounds.State.scores : null;
            if (scores != null)
                foreach (RoundScore score in scores)
                    if (score.side == side)
                        return score.wins;
            return 0;
        }

        private string RoundLabel()
        {
            if (!RoundController.TryGetInstance(out RoundController rounds) || rounds.State.phase == RoundPhase.None || rounds.State.round <= 0)
                return string.Empty;
            RoundStateBroadcast state = rounds.State;
            string rule = state.settings.winRule == RoundWinRule.BestOf ? $"BEST OF {state.settings.rounds}" : $"FIRST TO {state.settings.rounds}";
            return $"ROUND {state.round} · {rule}";
        }

        private static VisualElement TeamHeader(int team, Color color, int wins)
        {
            var head = Ui.El("g-team-head");
            var stripe = Ui.El("g-team-head-stripe");
            stripe.style.backgroundColor = color;
            head.Add(stripe);
            Label name = Ui.Text(LobbyRules.TeamLabel(team).ToUpperInvariant(), "g-team-head-name");
            name.style.color = color;
            head.Add(name);
            head.Add(Ui.El("au-spacer"));
            head.Add(Ui.Text(wins == 1 ? "1 WIN" : $"{wins} WINS", "g-team-head-wins"));
            return head;
        }

        private static void AddScoreColumns(VisualElement row, LobbyPlayer player, Color color, MatchState match, int wins)
        {
            var stocks = Ui.El("g-col-stocks", "g-stocks");
            if (match != null && match.TryGetPlayer(player.clientId, out MatchPlayer standing))
            {
                if (standing.spectator)
                    stocks.Add(Ui.Text("WATCHING", "g-tag"));
                else if (!standing.Alive)
                {
                    row.AddToClassList("is-out");
                    stocks.Add(Ui.Text("OUT", "g-tag"));
                }
                else
                {
                    int total = Mathf.Max(standing.stocks, match.RoundStartingStocks);
                    for (int i = 0; i < total; i++)
                    {
                        var pip = Ui.El("g-stock");
                        if (i < standing.stocks)
                            pip.style.backgroundColor = color;
                        else
                            pip.AddToClassList("is-lost");
                        stocks.Add(pip);
                    }
                }
            }
            row.Add(stocks);
            if (wins >= 0)
                row.Add(Ui.Text(wins.ToString(), "g-col-wins", "g-wins"));
        }

        private static void AddPing(VisualElement row, PlayerPings pings, int clientId)
        {
            var ping = Ui.El("au-ping", "g-col-ping");
            if (pings != null && pings.TryGetPing(clientId, out int ms))
            {
                string level = ms < 80 ? "good" : ms < 150 ? "mid" : "bad";
                ping.AddToClassList(level);
                ping.Add(Ui.Icon("ping-" + level, "au-icon-sm"));
                ping.Add(Ui.Text($"{ms} ms", "au-ping-label"));
            }
            else
            {
                ping.Add(Ui.Text("—", "au-ping-label"));
            }
            row.Add(ping);
        }

        private VisualElement RosterRow(LobbyPlayer player, Color color, bool isLocal, bool teams, bool canKick)
        {
            var row = Ui.El("au-slot", "g-slot");
            row.EnableInClassList("is-you", isLocal);
            row.Add(Ui.El("au-slot-glow"));
            var stripe = Ui.El("au-stripe");
            stripe.style.backgroundColor = color;
            row.Add(stripe);

            var avatar = Ui.El("au-avatar");
            Label initials = Ui.PlainText(Initials(player.name));
            initials.style.color = color;
            avatar.Add(initials);
            row.Add(avatar);

            var who = Ui.El("au-slot-who", "g-col-name");
            if (player.isOwner)
            {
                VisualElement crown = Ui.Icon("crown", "au-icon-sm", "au-icon-gold", "g-crown");
                crown.tooltip = "Lobby owner";
                who.Add(crown);
            }
            who.Add(Ui.PlainText(player.name, "au-pname"));
            row.Add(who);

            if (teams)
            {
                Label team = Ui.Text(LobbyRules.TeamLabel(player.team).ToUpperInvariant(), "g-team-label");
                team.style.color = color;
                row.Add(team);
            }
            if (canKick)
            {
                int clientId = player.clientId;
                string name = player.name;
                row.Add(Ui.IconButton("close", $"Kick {name}", () =>
                    UIDialog.Confirm($"Kick {name}?", "They are sent back to the main menu.", "Kick",
                                     () => lobby.RequestKick(clientId), danger: true, icon: "leave"),
                    danger: true));
            }
            return row;
        }

        private static string Initials(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
                return "?";
            string trimmed = name.Trim();
            return trimmed.Length == 1 ? trimmed.ToUpperInvariant() : trimmed.Substring(0, 2).ToUpperInvariant();
        }

        ///// Rule controls: every change a request to the server /////

        // One step of the map selector: a map, Random, or the session's pool.
        private struct MapChoice
        {
            public MapMode mode;
            public string map;
        }

        /// <summary>
        /// Every playable map in the build, then Random (when there are two maps to pick from),
        /// then the pool if the session has one (a dedicated server's -mappool; this screen cannot build one).
        /// </summary>
        private void RefreshMapChoices(LobbySettings settings)
        {
            mapChoices.Clear();
            var labels = new List<string>();
            foreach (string map in Lobby.PlayableMapsInBuild())
            {
                mapChoices.Add(new MapChoice { mode = MapMode.Specific, map = map });
                labels.Add(map.ToUpperInvariant());
            }
            if (Lobby.RandomMapsInBuild().Count > 1)
            {
                mapChoices.Add(new MapChoice { mode = MapMode.Random });
                labels.Add("RANDOM");
            }
            if (settings.mapPool != null && settings.mapPool.Length > 0)
            {
                mapChoices.Add(new MapChoice { mode = MapMode.Pool });
                labels.Add("MAP POOL");
            }
            int index = mapChoices.FindIndex(c => c.mode == settings.mapMode && (c.mode != MapMode.Specific || c.map == settings.map));
            if (labels.Count == 0)
                labels.Add(LobbyRules.MapLabel(settings).ToUpperInvariant());
            mapSelector.SetChoices(labels, Mathf.Max(0, index));
        }

        private void RefreshMaxPlayers(LobbySettings settings)
        {
            maxPlayerChoices.Clear();
            maxPlayerChoices.AddRange(LobbyRules.MaxPlayerChoices);
            if (!maxPlayerChoices.Contains(settings.maxPlayers))
            {
                maxPlayerChoices.Add(settings.maxPlayers);
                maxPlayerChoices.Sort();
            }
            var labels = new List<string>();
            foreach (int n in maxPlayerChoices)
                labels.Add(n.ToString());
            maxPlayersSelector.SetChoices(labels, maxPlayerChoices.IndexOf(settings.maxPlayers));
        }

        private void SelectMap(int index)
        {
            if (index < 0 || index >= mapChoices.Count)
                return;
            LobbySettings settings = lobby.Settings;
            settings.mapMode = mapChoices[index].mode;
            // Random and the pool keep the last specific map, to come back to.
            if (settings.mapMode == MapMode.Specific)
                settings.map = mapChoices[index].map;
            lobby.RequestSettings(settings);
        }

        private void SelectMaxPlayers(int index)
        {
            if (index < 0 || index >= maxPlayerChoices.Count)
                return;
            LobbySettings settings = lobby.Settings;
            settings.maxPlayers = maxPlayerChoices[index];
            lobby.RequestSettings(settings);
        }

        private void SelectTeams(int index)
        {
            LobbySettings settings = lobby.Settings;
            settings.teamCount = index == 0 ? 0 : index + 1;
            lobby.RequestSettings(settings);
        }

        ///// Buttons /////

        private void SwitchTeam()
        {
            int teamCount = lobby.Settings.teamCount;
            if (LobbyRules.TeamsEnabled(teamCount) && lobby.TryGetLocalPlayer(out LobbyPlayer me))
                lobby.RequestTeam((Mathf.Max(0, me.team) + 1) % teamCount);
        }

        private void StartMatch() => lobby.RequestStartMatch();

        private void ReturnToLobby()
        {
            lobby.RequestReturnToLobby();
            overlayOpen = false;
        }

        private void CloseOverlay()
        {
            overlayOpen = false;
            dirty = true;
        }

        private void ConfirmLeave()
        {
            bool inMatch = lobby.Phase == LobbyPhase.InMatch;
            if (inMatch && lobby.IsServer)
                UIDialog.Confirm("Leave and end the match?", "You are hosting: everyone in it is disconnected.", "Leave", Leave, danger: true, icon: "leave");
            else if (inMatch)
                UIDialog.Confirm("Leave the match?", "You go back to the main menu. Leaving counts as being eliminated.", "Leave", Leave, danger: true, icon: "leave");
            else if (lobby.IsServer)
                UIDialog.Confirm("Leave and end the lobby?", "You are hosting: everyone in it is disconnected.", "Leave", Leave, danger: true, icon: "leave");
            else
                UIDialog.Confirm("Leave the lobby?", "You go back to the main menu.", "Leave", Leave, danger: true, icon: "leave");
        }

        private void Leave()
        {
            overlayOpen = false;
            GameSession.Leave(lobby.Manager);
            // From the hub or a map, back to the menu; from the menu this does nothing.
            GameSession.ReturnToMenu();
        }
    }
}
