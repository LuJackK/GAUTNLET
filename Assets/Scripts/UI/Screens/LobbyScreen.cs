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
    /// The lobby overlay: the roster, the teams and the rules. It decides itself when to show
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
        private Label subtitle;
        private Label rosterCount;
        private ScrollView roster;
        private TextField nameField;
        private VisualElement teamRow;
        private Button switchTeamButton;
        private ArenaSelector mapSelector;
        private ArenaSelector maxPlayersSelector;
        private ArenaSelector teamsSelector;
        private ArenaSwitch friendlyFireSwitch;
        private ArenaSelector paletteSelector;
        private Label rulesNote;
        private VisualElement accessGroup;
        private TextField passwordField;
        private Label status;
        private Button startButton;
        private Button returnButton;
        private Button closeButton;
        private Button leaveButton;
        private VisualElement closeHint;

        private readonly List<MapChoice> mapChoices = new List<MapChoice>();
        private readonly List<int> maxPlayerChoices = new List<int>();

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
            lobbyCard.Add(top);
            subtitle = Ui.PlainText(string.Empty, "g-lobby-sub");
            lobbyCard.Add(subtitle);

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
            roster = new ScrollView(ScrollViewMode.Vertical);
            roster.AddToClassList("g-roster-list");
            rosterColumn.Add(roster);
            body.Add(rosterColumn);

            // Right: you, the rules, access.
            var side = new ScrollView(ScrollViewMode.Vertical);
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
            rulesNote = Ui.Text(string.Empty, "au-caption");
            rulesNote.style.marginLeft = 12;
            rulesNote.style.marginBottom = 4;
            side.Add(rulesNote);
            mapSelector = Ui.Selector(new[] { "—" }, 0, SelectMap);
            side.Add(Ui.SettingRow("Map", null, mapSelector));
            maxPlayersSelector = Ui.Selector(new[] { "—" }, 0, SelectMaxPlayers);
            side.Add(Ui.SettingRow("Max players", null, maxPlayersSelector));
            var teamChoices = new List<string> { "OFF" };
            for (int t = 2; t <= LobbyRules.MaxTeams; t++)
                teamChoices.Add($"{t} TEAMS");
            teamsSelector = Ui.Selector(teamChoices, 0, SelectTeams);
            side.Add(Ui.SettingRow("Teams", null, teamsSelector));
            friendlyFireSwitch = Ui.Switch(false, SetFriendlyFire);
            side.Add(Ui.SettingRow("Friendly fire", null, friendlyFireSwitch));
            paletteSelector = Ui.Selector(new[] { "—" }, 0, SelectPalette);
            side.Add(Ui.SettingRow("Colours", null, paletteSelector));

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
            closeHint = Ui.Hint("Tab", "Close");
            foot.Add(closeHint);
            closeButton = Ui.Button("Back to game", CloseOverlay, ButtonStyle.Ghost, back: true);
            foot.Add(closeButton);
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

            title.text = settings.name;
            phaseTag.text = lobby.Phase == LobbyPhase.Loading ? "LOADING" : inMatch ? "MATCH IN PROGRESS" : "LOBBY";
            // The map being played once the server has picked it, the lobby's choice until then.
            string mapText = string.IsNullOrEmpty(lobby.CurrentMap)
                ? LobbyRules.MapLabel(settings)
                : settings.mapMode == MapMode.Specific ? lobby.CurrentMap : $"{lobby.CurrentMap} (random pick)";
            subtitle.text = $"{mapText}   ·   {lobby.Players.Count} / {settings.maxPlayers} players   ·   " +
                            (teams ? $"{settings.teamCount} teams" : "Free-for-all") +
                            (settings.friendlyFire && teams ? "   ·   friendly fire" : string.Empty);

            Ui.Show(startButton, lobbyPhase && owner);
            startButton.SetEnabled(editable);
            Ui.Show(returnButton, inMatch && owner && lobby.HubEnabled);
            Ui.Show(closeButton, canToggle);
            Ui.Show(closeHint, canToggle);
            Ui.SetLabel(leaveButton, hosting ? "Close lobby" : "Leave");

            // Rules: the owner's to change, everyone sees them.
            rulesNote.text = owner
                ? (editable ? "You run this lobby." : "Rules are fixed once the match starts.")
                : "The lobby owner sets these.";
            RefreshMapChoices(settings);
            mapSelector.SetEnabled(editable && mapChoices.Count > 1);
            RefreshMaxPlayers(settings);
            maxPlayersSelector.SetEnabled(editable);
            teamsSelector.SetValueWithoutNotify(teams ? settings.teamCount - 1 : 0);
            teamsSelector.SetEnabled(editable);
            friendlyFireSwitch.SetValueWithoutNotify(settings.friendlyFire);
            friendlyFireSwitch.SetEnabled(editable && teams);
            var palettes = new List<string>();
            for (int i = 0; i < Mathf.Max(1, PlayerMaterialManager.PaletteCount); i++)
                palettes.Add(PlayerMaterialManager.PaletteName(i).ToUpperInvariant());
            paletteSelector.SetChoices(palettes, settings.palette);
            paletteSelector.SetEnabled(editable);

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
            else if (inMatch)
                status.text = owner && lobby.HubEnabled
                    ? "Match in progress. Return to lobby brings everyone back to the hub."
                    : "Match in progress.";
            else if (owner)
                status.text = "Set the rules, pick the map and start when everyone is here.";
            else
                status.text = ownerName != null ? $"Waiting for {ownerName} to start the match." : "Waiting for the match to start.";

            RebuildRoster(settings, owner);
            Ui.Chrome(Root);
        }

        private void RebuildRoster(LobbySettings settings, bool owner)
        {
            roster.Clear();
            int count = lobby.Players.Count;
            rosterCount.text = $"{count} / {settings.maxPlayers}";
            int localId = lobby.LocalClientId;
            bool teams = LobbyRules.TeamsEnabled(settings.teamCount);
            for (int i = 0; i < count; i++)
            {
                LobbyPlayer player = lobby.Players[i];
                PlayerMaterialManager.TryGetColor(settings.palette, LobbyRules.ColorIndex(player, settings.teamCount), out Color color);
                bool isLocal = player.clientId == localId;
                bool canKick = owner && !isLocal && !player.isHost;
                roster.Add(RosterRow(player, color, isLocal, teams, canKick));
            }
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

            var who = Ui.El("au-slot-who");
            who.Add(Ui.PlainText(player.name, "au-pname"));
            if (player.isOwner)
                who.Add(Ui.Text("OWNER", "g-tag", "g-tag-gold"));
            if (player.isHost)
                who.Add(Ui.Text("HOST", "g-tag"));
            if (isLocal)
                who.Add(Ui.Text("YOU", "g-tag", "g-tag-accent"));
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

        private void SetFriendlyFire(bool on)
        {
            LobbySettings settings = lobby.Settings;
            settings.friendlyFire = on;
            lobby.RequestSettings(settings);
        }

        private void SelectPalette(int index)
        {
            LobbySettings settings = lobby.Settings;
            settings.palette = index;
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
            if (lobby.IsServer)
                UIDialog.Confirm("Close the lobby?", "Everyone in it is disconnected.", "Close lobby", Leave, danger: true, icon: "leave");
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
