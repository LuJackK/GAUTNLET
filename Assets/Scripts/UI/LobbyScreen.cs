using System.Collections.Generic;
using System.IO;
using FishNet.Managing;
using FishNet.Transporting;
using Fragsurf.Movement;
using GAUNTLET.Networking;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace GAUNTLET.UI
{
    /// <summary>
    /// The lobby overlay. Created at startup, persists across scenes and builds its own canvas in
    /// code, like the in-game menu.
    ///
    /// In the lobby hub, and during a match, it is an overlay the player opens and closes with
    /// <see cref="ToggleKey"/> (Tab); a line at the top of the screen says so while in the hub. It
    /// shows by itself while connecting, while a scene loads, and in a lobby without a hub (which
    /// waits in the menu).
    ///
    /// Everyone sees the roster, the teams and the rules, can rename themselves and, in a team
    /// game, change team. The lobby owner (<see cref="LobbyPlayer.isOwner"/>) also gets the rules
    /// and the map as buttons, Start match, Kick on each row, and Return to lobby during a match.
    /// Every change is a request to the server (<see cref="Lobby.RequestSettings"/> and the
    /// others), the host's own included; the server checks the sender is the owner. The host
    /// process alone also sees the join password field.
    /// </summary>
    [AddComponentMenu("")]
    public sealed class LobbyScreen : MonoBehaviour
    {
        public const KeyCode ToggleKey = KeyCode.Tab;

        private const float PanelWidth = 1180f;
        private const float SideColumnWidth = 360f;
        private const float BodyHeight = 620f;
        private const float RosterHeaderHeight = 34f;
        private const int RosterColumns = 2;
        private const float RosterSpacing = 8f;

        private static LobbyScreen instance;

        private GameObject root;
        private GameObject body;
        private GameObject hint;
        private TextMeshProUGUI hintText;
        private TextMeshProUGUI title;
        private TextMeshProUGUI subtitle;
        private TextMeshProUGUI status;
        private TextMeshProUGUI rosterHeader;
        private RectTransform rosterContainer;
        private GridLayoutGroup rosterGrid;
        private TMP_InputField nameField;
        private GameObject passwordGroup;
        private TMP_InputField passwordField;
        private Button mapButton;
        private Button maxPlayersButton;
        private Button teamsButton;
        private Button friendlyFireButton;
        private Button paletteButton;
        private Button switchTeamButton;
        private Button startButton;
        private Button returnButton;
        private Button closeButton;
        private Button leaveButton;

        private Lobby lobby;
        private bool visible;
        private bool dirty = true;
        private bool connecting;
        private bool overlayOpen;
        private int escapeFrame = -1;
        private LobbyPhase lastPhase;
        private bool lastInHub;

        /// <summary>The overlay is up in a scene with a character: gameplay input waits.</summary>
        public static bool BlocksGameplay => instance != null && instance.visible;

        /// <summary>Escape this frame belongs to the overlay (it is open, or Escape just closed it).</summary>
        public static bool HandlesEscape => instance != null && (instance.overlayOpen || instance.escapeFrame == Time.frameCount);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            if (instance != null)
                return;

            GameObject screenObject = new GameObject("Lobby Screen");
            DontDestroyOnLoad(screenObject);
            instance = screenObject.AddComponent<LobbyScreen>();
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
            hint.SetActive(false);
        }

        private void OnDestroy()
        {
            if (instance == this)
                instance = null;
            if (lobby != null)
                lobby.Changed -= MarkDirty;
        }

        private void MarkDirty() => dirty = true;

        private void Update()
        {
            if (lobby == null)
            {
                // GameSession creates it with the NetworkManager; until then there is no session.
                if (!Lobby.TryGetInstance(out lobby))
                    return;
                lobby.Changed += MarkDirty;
                dirty = true;
            }

            // A new phase or scene starts with the overlay closed.
            if (lobby.Phase != lastPhase || lobby.InHub != lastInHub)
            {
                lastPhase = lobby.Phase;
                lastInHub = lobby.InHub;
                overlayOpen = false;
            }

            bool canToggle = CanToggle();
            if (canToggle && !InGameMenu.IsOpen && Input.GetKeyDown(ToggleKey))
            {
                overlayOpen = !overlayOpen;
                dirty = true;
            }
            else if (overlayOpen && Input.GetKeyDown(KeyCode.Escape))
            {
                overlayOpen = false;
                escapeFrame = Time.frameCount;
            }
            if (!canToggle)
                overlayOpen = false;

            bool show = ShouldShow(out bool nowConnecting);
            if (nowConnecting != connecting)
            {
                connecting = nowConnecting;
                dirty = true;
            }

            if (show != visible)
            {
                visible = show;
                root.SetActive(show);
                dirty = true;
                if (show)
                    SingleEventSystemGuard.Ensure();
                else
                    ApplyGameplayCursorIfPlaying();
            }

            bool showHint = !visible && lobby.InHub && IsClientStarted();
            if (hint.activeSelf != showHint)
                hint.SetActive(showHint);

            if ((visible || showHint) && dirty)
                Refresh();
        }

        private void LateUpdate()
        {
            // Over a scene with a character the gameplay cursor is locked; the overlay needs it free.
            if (visible)
            {
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
            }
        }

        private bool IsClientStarted()
        {
            NetworkManager manager = lobby.Manager;
            return manager != null && manager.TransportManager != null && manager.TransportManager.Transport != null &&
                   manager.TransportManager.Transport.GetConnectionState(false) == LocalConnectionState.Started;
        }

        // In the hub, and during a match, the overlay is the player's to open.
        private bool CanToggle()
        {
            return IsClientStarted() && (lobby.InHub || lobby.Phase == LobbyPhase.InMatch);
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

        private static void ApplyGameplayCursorIfPlaying()
        {
            if (InGameMenu.IsOpen)
                return;
            Scene active = SceneManager.GetActiveScene();
            if (active.IsValid() && active.name == GameSession.MenuSceneName)
                return;
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
        }

        ///// Contents /////

        private void Refresh()
        {
            dirty = false;
            LobbySettings settings = lobby.Settings;
            bool lobbyPhase = lobby.Phase == LobbyPhase.Lobby || lobby.Phase == LobbyPhase.Loading;
            bool inMatch = lobby.Phase == LobbyPhase.InMatch;
            bool hosting = lobby.IsServer;
            bool owner = lobby.IsLocalOwner;
            bool editable = owner && lobby.Phase == LobbyPhase.Lobby && (lobby.InHub || !lobby.HubEnabled);
            bool teams = LobbyRules.TeamsEnabled(settings.teamCount);

            hintText.text = owner
                ? $"LOBBY  ·  {ToggleKey}: players, rules and Start match"
                : $"LOBBY  ·  {ToggleKey}: players and rules";

            body.SetActive(!connecting);
            startButton.gameObject.SetActive(!connecting && lobbyPhase && owner);
            startButton.interactable = editable;
            returnButton.gameObject.SetActive(!connecting && inMatch && owner && lobby.HubEnabled);
            closeButton.gameObject.SetActive(!connecting && CanToggle());
            MenuUi.SetButtonText(closeButton, $"Back to the game ({ToggleKey})");
            MenuUi.SetButtonText(leaveButton, connecting ? "Cancel" : hosting ? "Close lobby" : "Leave");

            if (connecting)
            {
                title.text = "Connecting…";
                Transport transport = lobby.Manager.TransportManager.Transport;
                subtitle.text = JoinStatus.Target ?? $"{transport.GetClientAddress()}:{transport.GetPort()}";
                status.text = string.Empty;
                return;
            }

            title.text = settings.name;
            // The map being played once the server has picked it, the lobby's choice until then.
            string mapText = string.IsNullOrEmpty(lobby.CurrentMap)
                ? LobbyRules.MapLabel(settings)
                : settings.mapMode == MapMode.Specific ? lobby.CurrentMap : $"{lobby.CurrentMap} (random pick)";
            subtitle.text = $"{mapText}   ·   {lobby.Players.Count} / {settings.maxPlayers} players   ·   " +
                            (teams ? $"{settings.teamCount} teams" : "Free-for-all") +
                            (inMatch ? "   ·   match in progress" : string.Empty);

            MenuUi.SetButtonText(mapButton, $"Map: {LobbyRules.MapLabel(settings)}");
            MenuUi.SetButtonText(maxPlayersButton, $"Max players: {settings.maxPlayers}");
            MenuUi.SetButtonText(teamsButton, teams ? $"Teams: {settings.teamCount}" : "Teams: off (free-for-all)");
            MenuUi.SetButtonText(friendlyFireButton, $"Friendly fire: {(settings.friendlyFire ? "on" : "off")}");
            MenuUi.SetButtonText(paletteButton, $"Colours: {PlayerMaterialManager.PaletteName(settings.palette)}");
            mapButton.interactable = editable && MapChoices(settings).Count > 1;
            maxPlayersButton.interactable = editable;
            teamsButton.interactable = editable;
            friendlyFireButton.interactable = editable && teams;
            paletteButton.interactable = editable;
            switchTeamButton.gameObject.SetActive(teams);
            switchTeamButton.interactable = lobby.Phase == LobbyPhase.Lobby;

            if (!nameField.isFocused)
                nameField.SetTextWithoutNotify(lobby.TryGetLocalPlayer(out LobbyPlayer me) ? me.name : Lobby.LocalPlayerName);
            // Only the process that runs the session knows the password; nobody else sees the field.
            passwordGroup.SetActive(hosting);
            // A new session starts with no password, but the field kept the last one's text:
            // it showed a password that no longer applied. Show what is really set.
            if (hosting && !passwordField.isFocused && !lobby.ServerHasPassword && passwordField.text.Length > 0)
                passwordField.SetTextWithoutNotify(string.Empty);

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
                status.text = "You run this lobby: set the rules, pick the map and start when everyone is here.";
            else
                status.text = ownerName != null ? $"Waiting for {ownerName} to start the match." : "Waiting for the match to start.";

            RebuildRoster(settings, owner);
        }

        private void RebuildRoster(LobbySettings settings, bool owner)
        {
            MenuUi.DestroyChildren(rosterContainer);
            int count = lobby.Players.Count;
            rosterHeader.text = $"Players ({count})";

            // Two columns; rows get shorter as the lobby fills so 32 players still fit.
            int rows = Mathf.Max(1, Mathf.CeilToInt(count / (float)RosterColumns));
            float available = BodyHeight - RosterHeaderHeight - 10f;
            float cellHeight = Mathf.Clamp(available / rows - RosterSpacing, 20f, 40f);
            float cellWidth = (PanelWidth - 80f - SideColumnWidth - 24f - RosterSpacing * (RosterColumns - 1)) / RosterColumns;
            rosterGrid.cellSize = new Vector2(cellWidth, cellHeight);

            int localId = lobby.LocalClientId;
            bool teams = LobbyRules.TeamsEnabled(settings.teamCount);
            for (int i = 0; i < count; i++)
            {
                LobbyPlayer player = lobby.Players[i];
                PlayerMaterialManager.TryGetColor(settings.palette, LobbyRules.ColorIndex(player, settings.teamCount), out Color color);
                bool isLocal = player.clientId == localId;
                bool canKick = owner && !isLocal && !player.isHost;
                CreateRosterRow(player, color, isLocal, teams, canKick, cellHeight);
            }
        }

        private void CreateRosterRow(LobbyPlayer player, Color color, bool isLocal, bool teams, bool canKick, float height)
        {
            GameObject row = new GameObject($"Player {player.clientId}", typeof(RectTransform), typeof(Image));
            row.transform.SetParent(rosterContainer, false);
            row.GetComponent<Image>().color = isLocal ? MenuUi.ButtonColor : MenuUi.RowColor;

            float swatchSize = height - 10f;
            GameObject swatch = new GameObject("Colour", typeof(RectTransform), typeof(Image));
            swatch.transform.SetParent(row.transform, false);
            RectTransform swatchRect = (RectTransform)swatch.transform;
            swatchRect.anchorMin = swatchRect.anchorMax = swatchRect.pivot = new Vector2(0f, 0.5f);
            swatchRect.anchoredPosition = new Vector2(6f, 0f);
            swatchRect.sizeDelta = new Vector2(swatchSize, swatchSize);
            swatch.GetComponent<Image>().color = color;

            float kickWidth = canKick ? 64f : 0f;
            float teamWidth = teams ? 88f : 0f;
            float fontSize = Mathf.Min(22f, height * 0.6f);
            string name = player.name + (player.isOwner ? "  (owner)" : string.Empty) +
                          (player.isHost ? "  (host)" : string.Empty) + (isLocal ? "  (you)" : string.Empty);
            TextMeshProUGUI nameText = MenuUi.CreateChildText(row.transform, "Name", fontSize, TextAlignmentOptions.MidlineLeft, 0f);
            nameText.rectTransform.offsetMin = new Vector2(swatchSize + 16f, 0f);
            nameText.rectTransform.offsetMax = new Vector2(-8f - teamWidth - kickWidth, 0f);
            nameText.textWrappingMode = TextWrappingModes.NoWrap;
            nameText.text = name;

            if (teams)
            {
                TextMeshProUGUI teamText = MenuUi.CreateChildText(row.transform, "Team", fontSize, TextAlignmentOptions.MidlineRight, 0f);
                teamText.rectTransform.anchorMin = new Vector2(1f, 0f);
                teamText.rectTransform.offsetMin = new Vector2(-4f - teamWidth - kickWidth, 0f);
                teamText.rectTransform.offsetMax = new Vector2(-8f - kickWidth, 0f);
                teamText.color = color;
                teamText.text = LobbyRules.TeamLabel(player.team);
            }

            if (canKick)
            {
                int clientId = player.clientId;
                Button kick = MenuUi.CreateButton(row.transform, "Kick", () => lobby.RequestKick(clientId), height);
                Object.Destroy(kick.GetComponent<LayoutElement>());
                RectTransform kickRect = (RectTransform)kick.transform;
                kickRect.anchorMin = new Vector2(1f, 0f);
                kickRect.anchorMax = new Vector2(1f, 1f);
                kickRect.pivot = new Vector2(1f, 0.5f);
                kickRect.offsetMin = new Vector2(-kickWidth, 0f);
                kickRect.offsetMax = Vector2.zero;
                kick.GetComponentInChildren<TMP_Text>().fontSizeMax = fontSize;
            }
        }

        ///// Actions: every one a request to the server /////

        // One step of the map button: a map, Random, or the session's pool.
        private struct MapChoice
        {
            public MapMode mode;
            public string map;
        }

        /// <summary>
        /// What the map button steps through: every playable map in the build, then Random (when
        /// there are two maps to pick from), then the pool if the session has one (a dedicated
        /// server's -mappool; the screen cannot build one).
        /// </summary>
        private static List<MapChoice> MapChoices(LobbySettings settings)
        {
            var choices = new List<MapChoice>();
            foreach (string map in Lobby.PlayableMapsInBuild())
                choices.Add(new MapChoice { mode = MapMode.Specific, map = map });
            if (Lobby.RandomMapsInBuild().Count > 1)
                choices.Add(new MapChoice { mode = MapMode.Random });
            if (settings.mapPool != null && settings.mapPool.Length > 0)
                choices.Add(new MapChoice { mode = MapMode.Pool });
            return choices;
        }

        private void CycleMap()
        {
            LobbySettings settings = lobby.Settings;
            List<MapChoice> choices = MapChoices(settings);
            if (choices.Count == 0)
                return;
            int index = choices.FindIndex(c => c.mode == settings.mapMode &&
                                               (c.mode != MapMode.Specific || c.map == settings.map));
            MapChoice next = choices[(index + 1) % choices.Count];
            settings.mapMode = next.mode;
            // Random and the pool keep the last specific map, to come back to.
            if (next.mode == MapMode.Specific)
                settings.map = next.map;
            lobby.RequestSettings(settings);
        }

        private void CycleMaxPlayers()
        {
            LobbySettings settings = lobby.Settings;
            int[] choices = LobbyRules.MaxPlayerChoices;
            int next = choices[0];
            for (int i = 0; i < choices.Length; i++)
            {
                if (choices[i] > settings.maxPlayers)
                {
                    next = choices[i];
                    break;
                }
            }
            settings.maxPlayers = next;
            lobby.RequestSettings(settings);
        }

        private void CycleTeams()
        {
            LobbySettings settings = lobby.Settings;
            settings.teamCount = settings.teamCount < 2 ? 2 : settings.teamCount >= LobbyRules.MaxTeams ? 0 : settings.teamCount + 1;
            lobby.RequestSettings(settings);
        }

        private void ToggleFriendlyFire()
        {
            LobbySettings settings = lobby.Settings;
            settings.friendlyFire = !settings.friendlyFire;
            lobby.RequestSettings(settings);
        }

        private void CyclePalette()
        {
            LobbySettings settings = lobby.Settings;
            settings.palette = (settings.palette + 1) % Mathf.Max(1, PlayerMaterialManager.PaletteCount);
            lobby.RequestSettings(settings);
        }

        private void SwitchTeam()
        {
            int teamCount = lobby.Settings.teamCount;
            if (LobbyRules.TeamsEnabled(teamCount) && lobby.TryGetLocalPlayer(out LobbyPlayer me))
                lobby.RequestTeam((Mathf.Max(0, me.team) + 1) % teamCount);
        }

        private void StartMatch()
        {
            lobby.RequestStartMatch();
        }

        private void ReturnToLobby()
        {
            lobby.RequestReturnToLobby();
            overlayOpen = false;
        }

        private void CloseOverlay()
        {
            overlayOpen = false;
        }

        private void Leave()
        {
            overlayOpen = false;
            GameSession.Leave(lobby.Manager);
            // From the hub or a map, back to the menu; from the menu this does nothing.
            GameSession.ReturnToMenu();
        }

        private void RenameSelf(string text)
        {
            lobby.SetLocalName(text);
            dirty = true;
        }

        private void SetPassword(string text)
        {
            if (lobby.IsServer)
                lobby.ServerSetPassword(text);
        }

        ///// Construction /////

        private void Build()
        {
            // Under the in-game menu, over everything a scene brings.
            MenuUi.CreateCanvas(gameObject, short.MaxValue - 2);

            // The hub's reminder, top centre, with no backdrop and no clicks.
            hintText = MenuUi.CreateChildText(transform, "Hub hint", 24f, TextAlignmentOptions.Top, 0f);
            hint = hintText.gameObject;
            RectTransform hintRect = hintText.rectTransform;
            hintRect.anchorMin = new Vector2(0.5f, 1f);
            hintRect.anchorMax = new Vector2(0.5f, 1f);
            hintRect.pivot = new Vector2(0.5f, 1f);
            hintRect.anchoredPosition = new Vector2(0f, -18f);
            hintRect.sizeDelta = new Vector2(900f, 36f);
            hintText.color = new Color(1f, 1f, 1f, 0.85f);

            root = MenuUi.CreateOverlay(transform, "Root");
            RectTransform panel = MenuUi.CreatePanel(root.transform, new Vector2(PanelWidth, 920f));

            title = MenuUi.CreateLabel(panel, "Lobby", 44f, 56f);
            subtitle = MenuUi.CreateLabel(panel, string.Empty, 22f, 30f);
            subtitle.color = MenuUi.MutedTextColor;

            RectTransform bodyRow = MenuUi.CreateRow(panel, "Body", BodyHeight, 24f);
            bodyRow.GetComponent<HorizontalLayoutGroup>().childAlignment = TextAnchor.UpperLeft;
            body = bodyRow.gameObject;

            RectTransform rosterColumn = MenuUi.CreateColumn(bodyRow, "Roster", 0f);
            rosterHeader = MenuUi.CreateLabel(rosterColumn, "Players", 22f, RosterHeaderHeight, TextAlignmentOptions.MidlineLeft);
            rosterHeader.color = MenuUi.MutedTextColor;

            GameObject grid = new GameObject("Players", typeof(RectTransform), typeof(GridLayoutGroup), typeof(LayoutElement));
            grid.transform.SetParent(rosterColumn, false);
            rosterContainer = (RectTransform)grid.transform;
            grid.GetComponent<LayoutElement>().flexibleHeight = 1f;
            rosterGrid = grid.GetComponent<GridLayoutGroup>();
            rosterGrid.spacing = new Vector2(RosterSpacing, RosterSpacing);
            rosterGrid.startAxis = GridLayoutGroup.Axis.Vertical;
            rosterGrid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            rosterGrid.constraintCount = RosterColumns;
            rosterGrid.childAlignment = TextAnchor.UpperLeft;

            RectTransform side = MenuUi.CreateColumn(bodyRow, "Rules", SideColumnWidth, 8f);
            MenuUi.CreateLabel(side, "Your name", 20f, 26f, TextAlignmentOptions.MidlineLeft).color = MenuUi.MutedTextColor;
            nameField = MenuUi.CreateInputField(side, "Name");
            nameField.characterLimit = LobbyRules.MaxNameLength;
            nameField.onEndEdit.AddListener(RenameSelf);
            switchTeamButton = MenuUi.CreateButton(side, "Switch team", SwitchTeam, 50f);

            RectTransform password = MenuUi.CreateColumn(side, "Password", 0f, 6f);
            MenuUi.SetHeight(password.gameObject, 80f);
            passwordGroup = password.gameObject;
            MenuUi.CreateLabel(password, "Join password (empty: anyone can join)", 18f, 24f, TextAlignmentOptions.MidlineLeft).color = MenuUi.MutedTextColor;
            passwordField = MenuUi.CreateInputField(password, "No password", 50f);
            passwordField.contentType = TMP_InputField.ContentType.Password;
            passwordField.onEndEdit.AddListener(SetPassword);

            MenuUi.CreateLabel(side, "Rules (the lobby owner sets them)", 20f, 30f, TextAlignmentOptions.BottomLeft).color = MenuUi.MutedTextColor;
            mapButton = MenuUi.CreateButton(side, "Map", CycleMap, 50f);
            maxPlayersButton = MenuUi.CreateButton(side, "Max players", CycleMaxPlayers, 50f);
            teamsButton = MenuUi.CreateButton(side, "Teams", CycleTeams, 50f);
            friendlyFireButton = MenuUi.CreateButton(side, "Friendly fire", ToggleFriendlyFire, 50f);
            paletteButton = MenuUi.CreateButton(side, "Colours", CyclePalette, 50f);

            status = MenuUi.CreateLabel(panel, string.Empty, 20f, 28f);
            status.color = MenuUi.MutedTextColor;

            RectTransform buttons = MenuUi.CreateRow(panel, "Buttons", 58f, 16f);
            startButton = MenuUi.CreateButton(buttons, "Start match", StartMatch, 58f);
            returnButton = MenuUi.CreateButton(buttons, "Return to lobby", ReturnToLobby, 58f);
            closeButton = MenuUi.CreateButton(buttons, "Back to the game", CloseOverlay, 58f);
            leaveButton = MenuUi.CreateButton(buttons, "Leave", Leave, 58f);
        }
    }
}
