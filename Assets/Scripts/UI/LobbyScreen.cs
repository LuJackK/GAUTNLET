using FishNet.Managing;
using FishNet.Transporting;
using Fragsurf.Movement;
using GAUNTLET.Networking;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace GAUNTLET.UI
{
    /// <summary>
    /// The waiting room. Created at startup, persists across scenes and builds its own canvas in
    /// code, like the in-game menu. It shows itself whenever this peer is connecting to a
    /// session, or is in one whose match has not begun, and hides once the match is running.
    ///
    /// Everyone sees the roster and the rules, can rename themselves and, in a team game, change
    /// team. The process that hosts the session also gets the rules as buttons and Start.
    /// It only reads <see cref="Lobby"/> and calls it; all the state is there.
    /// </summary>
    [AddComponentMenu("")]
    public sealed class LobbyScreen : MonoBehaviour
    {
        private const float PanelWidth = 1180f;
        private const float SideColumnWidth = 360f;
        private const float BodyHeight = 560f;
        private const float RosterHeaderHeight = 34f;
        private const int RosterColumns = 2;
        private const float RosterSpacing = 8f;

        private static LobbyScreen instance;

        private GameObject root;
        private GameObject body;
        private TextMeshProUGUI title;
        private TextMeshProUGUI subtitle;
        private TextMeshProUGUI status;
        private TextMeshProUGUI rosterHeader;
        private RectTransform rosterContainer;
        private GridLayoutGroup rosterGrid;
        private TMP_InputField nameField;
        private GameObject passwordGroup;
        private TMP_InputField passwordField;
        private Button maxPlayersButton;
        private Button teamsButton;
        private Button friendlyFireButton;
        private Button paletteButton;
        private Button switchTeamButton;
        private Button startButton;
        private Button leaveButton;

        private Lobby lobby;
        private bool visible;
        private bool dirty = true;
        private bool connecting;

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
            }

            if (visible && dirty)
                Refresh();
        }

        private bool ShouldShow(out bool isConnecting)
        {
            isConnecting = false;
            NetworkManager manager = lobby.Manager;
            if (manager == null || manager.TransportManager == null || manager.TransportManager.Transport == null)
                return false;

            // A match that is running shows the match, also to the host whose client is still joining it.
            if (lobby.Phase == LobbyPhase.InMatch)
                return false;

            LocalConnectionState client = manager.TransportManager.Transport.GetConnectionState(false);
            if (client == LocalConnectionState.Starting || (client == LocalConnectionState.Started && lobby.Phase == LobbyPhase.None))
            {
                isConnecting = true;
                return true;
            }

            return client == LocalConnectionState.Started;
        }

        ///// Contents /////

        private void Refresh()
        {
            dirty = false;
            LobbySettings settings = lobby.Settings;
            bool inLobby = !connecting && (lobby.Phase == LobbyPhase.Lobby || lobby.Phase == LobbyPhase.Loading);
            bool hosting = lobby.IsServer;
            bool editable = hosting && lobby.Phase == LobbyPhase.Lobby;
            bool teams = LobbyRules.TeamsEnabled(settings.teamCount);

            body.SetActive(inLobby);
            startButton.gameObject.SetActive(inLobby && hosting);
            startButton.interactable = editable;
            MenuUi.SetButtonText(leaveButton, inLobby ? (hosting ? "Close lobby" : "Leave") : "Cancel");

            if (!inLobby)
            {
                title.text = "Connecting…";
                Transport transport = lobby.Manager.TransportManager.Transport;
                subtitle.text = $"{transport.GetClientAddress()}:{transport.GetPort()}";
                status.text = string.Empty;
                return;
            }

            title.text = settings.name;
            subtitle.text = $"{settings.map}   ·   {lobby.Players.Count} / {settings.maxPlayers} players   ·   " +
                            (teams ? $"{settings.teamCount} teams" : "Free-for-all");

            MenuUi.SetButtonText(maxPlayersButton, $"Max players: {settings.maxPlayers}");
            MenuUi.SetButtonText(teamsButton, teams ? $"Teams: {settings.teamCount}" : "Teams: off (free-for-all)");
            MenuUi.SetButtonText(friendlyFireButton, $"Friendly fire: {(settings.friendlyFire ? "on" : "off")}");
            MenuUi.SetButtonText(paletteButton, $"Colours: {PlayerMaterialManager.PaletteName(settings.palette)}");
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

            if (lobby.Phase == LobbyPhase.Loading)
                status.text = "Loading the map…";
            else if (hosting)
                status.text = $"Players on your network find this game under Join. By address: port {lobby.Manager.TransportManager.Transport.GetPort()}.";
            else
                status.text = "Waiting for the host to start the match.";

            RebuildRoster(settings);
        }

        private void RebuildRoster(LobbySettings settings)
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
                CreateRosterRow(player, color, player.clientId == localId, teams, cellHeight);
            }
        }

        private void CreateRosterRow(LobbyPlayer player, Color color, bool isLocal, bool teams, float height)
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

            float fontSize = Mathf.Min(22f, height * 0.6f);
            string name = player.name + (player.isHost ? "  (host)" : string.Empty) + (isLocal ? "  (you)" : string.Empty);
            TextMeshProUGUI nameText = MenuUi.CreateChildText(row.transform, "Name", fontSize, TextAlignmentOptions.MidlineLeft, 0f);
            nameText.rectTransform.offsetMin = new Vector2(swatchSize + 16f, 0f);
            nameText.rectTransform.offsetMax = new Vector2(teams ? -96f : -8f, 0f);
            nameText.textWrappingMode = TextWrappingModes.NoWrap;
            nameText.text = name;

            if (!teams)
                return;

            TextMeshProUGUI teamText = MenuUi.CreateChildText(row.transform, "Team", fontSize, TextAlignmentOptions.MidlineRight, 0f);
            teamText.rectTransform.anchorMin = new Vector2(1f, 0f);
            teamText.rectTransform.offsetMin = new Vector2(-92f, 0f);
            teamText.rectTransform.offsetMax = new Vector2(-8f, 0f);
            teamText.color = color;
            teamText.text = LobbyRules.TeamLabel(player.team);
        }

        ///// Actions /////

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
            lobby.ServerApplySettings(settings);
        }

        private void CycleTeams()
        {
            LobbySettings settings = lobby.Settings;
            settings.teamCount = settings.teamCount < 2 ? 2 : settings.teamCount >= LobbyRules.MaxTeams ? 0 : settings.teamCount + 1;
            lobby.ServerApplySettings(settings);
        }

        private void ToggleFriendlyFire()
        {
            LobbySettings settings = lobby.Settings;
            settings.friendlyFire = !settings.friendlyFire;
            lobby.ServerApplySettings(settings);
        }

        private void CyclePalette()
        {
            LobbySettings settings = lobby.Settings;
            settings.palette = (settings.palette + 1) % Mathf.Max(1, PlayerMaterialManager.PaletteCount);
            lobby.ServerApplySettings(settings);
        }

        private void SwitchTeam()
        {
            int teamCount = lobby.Settings.teamCount;
            if (LobbyRules.TeamsEnabled(teamCount) && lobby.TryGetLocalPlayer(out LobbyPlayer me))
                lobby.RequestTeam((Mathf.Max(0, me.team) + 1) % teamCount);
        }

        private void StartMatch()
        {
            lobby.ServerStartMatch();
        }

        private void Leave()
        {
            GameSession.Leave(lobby.Manager);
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
            root = MenuUi.CreateOverlay(transform, "Root");
            RectTransform panel = MenuUi.CreatePanel(root.transform, new Vector2(PanelWidth, 860f));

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

            RectTransform side = MenuUi.CreateColumn(bodyRow, "Rules", SideColumnWidth);
            MenuUi.CreateLabel(side, "Your name", 20f, 26f, TextAlignmentOptions.MidlineLeft).color = MenuUi.MutedTextColor;
            nameField = MenuUi.CreateInputField(side, "Name");
            nameField.characterLimit = LobbyRules.MaxNameLength;
            nameField.onEndEdit.AddListener(RenameSelf);
            switchTeamButton = MenuUi.CreateButton(side, "Switch team", SwitchTeam);

            RectTransform password = MenuUi.CreateColumn(side, "Password", 0f, 6f);
            MenuUi.SetHeight(password.gameObject, 84f);
            passwordGroup = password.gameObject;
            MenuUi.CreateLabel(password, "Join password (empty: anyone can join)", 18f, 24f, TextAlignmentOptions.MidlineLeft).color = MenuUi.MutedTextColor;
            passwordField = MenuUi.CreateInputField(password, "No password", 50f);
            passwordField.contentType = TMP_InputField.ContentType.Password;
            passwordField.onEndEdit.AddListener(SetPassword);

            MenuUi.CreateLabel(side, "Rules", 20f, 34f, TextAlignmentOptions.BottomLeft).color = MenuUi.MutedTextColor;
            maxPlayersButton = MenuUi.CreateButton(side, "Max players", CycleMaxPlayers);
            teamsButton = MenuUi.CreateButton(side, "Teams", CycleTeams);
            friendlyFireButton = MenuUi.CreateButton(side, "Friendly fire", ToggleFriendlyFire);
            paletteButton = MenuUi.CreateButton(side, "Colours", CyclePalette);

            status = MenuUi.CreateLabel(panel, string.Empty, 20f, 28f);
            status.color = MenuUi.MutedTextColor;

            RectTransform buttons = MenuUi.CreateRow(panel, "Buttons", 58f, 16f);
            startButton = MenuUi.CreateButton(buttons, "Start match", StartMatch, 58f);
            leaveButton = MenuUi.CreateButton(buttons, "Leave", Leave, 58f);
        }
    }
}
