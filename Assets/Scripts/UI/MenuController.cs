using UnityEngine;
using TMPro;
using FishNet.Managing;
using FishNet.Transporting;
using GAUNTLET.Networking;
using GAUNTLET.UI;

/// <summary>
/// The main menu's buttons. It decides nothing about sessions itself: Host opens a lobby
/// (<see cref="GameSession.HostLobby"/>) on the map picked in <see cref="MapSelectScreen"/>, Join
/// opens the server browser or joins the typed address, Tutorial hosts a private match. The
/// lobby and browser screens draw themselves on their own canvases; this only hides the menu
/// while a session is being joined or is on, and shows it again when that ends.
/// </summary>
public class MenuController : MonoBehaviour
{
    [Header("Scenes")]
    [SerializeField] private string tutorialSceneName = "TutorialScene";
    [SerializeField] private string gameMapSceneName = "Map1";

    [Header("Networking")]
    [Tooltip("Optional. With an address typed in, Join connects to it directly; left empty, Join opens the server browser.")]
    [SerializeField] private TMP_InputField ipInputField;
    [SerializeField] private GameObject menuCanvas;
    [SerializeField] private MapSelectScreen mapSelectScreen;
    private NetworkManager networkManager;
    private MainMenuExtras extras;

    private void Start()
    {
        // The session's NetworkManager comes from a prefab and outlives the menu scene, so the
        // menu works the same on first launch and after returning from a match.
        networkManager = GameSession.EnsureNetworkManager();
        if (networkManager != null)
        {
            networkManager.ClientManager.OnClientConnectionState += OnClientConnectionState;
            networkManager.ServerManager.OnServerConnectionState += OnServerConnectionState;
        }
        GameSession.JoinFailed += OnJoinFailed;

        ResolveMapSelectScreen();
        if (mapSelectScreen != null)
        {
            mapSelectScreen.MapSelected.RemoveListener(OnMapSelectedForHosting);
            mapSelectScreen.MapSelected.AddListener(OnMapSelectedForHosting);
            mapSelectScreen.Hide();
        }

        // Join test server, the join password, why the last join ended, and the build id.
        extras = MainMenuExtras.Create(transform, networkManager, OnJoinTestServerClicked,
            () => (mapSelectScreen != null && mapSelectScreen.IsOpen) || ServerBrowserScreen.IsOpen);
        extras.SetVisible(menuCanvas == null || menuCanvas.activeSelf);

        // -jointestserver: press the button at start, once per run (a desktop shortcut for testers).
        if (!autoJoinDone && System.Array.Exists(System.Environment.GetCommandLineArgs(),
                a => string.Equals(a, "-jointestserver", System.StringComparison.OrdinalIgnoreCase)))
        {
            autoJoinDone = true;
            OnJoinTestServerClicked();
        }
    }

    private static bool autoJoinDone;

    // A host name that could not be found, or a client that could not start.
    private void OnJoinFailed(string reason)
    {
        ShowMenu();
    }

    // A join that fails or times out, a lobby that is left or closed by its host: all end here.
    // Without this the menu stayed hidden and there was nothing left on screen to click.
    private void OnClientConnectionState(ClientConnectionStateArgs args)
    {
        if (args.ConnectionState == LocalConnectionState.Stopped)
            ShowMenu();
    }

    // A host whose server could not start (port in use) never gets as far as a client.
    private void OnServerConnectionState(ServerConnectionStateArgs args)
    {
        if (args.ConnectionState == LocalConnectionState.Stopped && !networkManager.ClientManager.Started)
            ShowMenu();
    }

    private void ShowMenu()
    {
        if (menuCanvas != null) menuCanvas.SetActive(true);
        if (extras != null) extras.SetVisible(true);
    }

    private void HideMenu()
    {
        if (menuCanvas != null) menuCanvas.SetActive(false);
        if (extras != null) extras.SetVisible(false);
    }

    private void OnDestroy()
    {
        if (networkManager != null)
        {
            networkManager.ClientManager.OnClientConnectionState -= OnClientConnectionState;
            networkManager.ServerManager.OnServerConnectionState -= OnServerConnectionState;
        }
        GameSession.JoinFailed -= OnJoinFailed;

        if (mapSelectScreen != null)
        {
            mapSelectScreen.MapSelected.RemoveListener(OnMapSelectedForHosting);
        }

        ServerBrowserScreen.Hide();
    }

    public void OnTutorialClicked()
    {
        if (networkManager == null || networkManager.ServerManager.Started) return;
        if (!Application.CanStreamedLevelBeLoaded(tutorialSceneName))
        {
            Debug.LogError($"MenuController: tutorial scene '{tutorialSceneName}' is not in the build's scene list.");
            return;
        }

        // A match of one, with no lobby and not shown to the network.
        Debug.Log("Starting Tutorial (Local Host)...");
        LobbySettings settings = LobbySettings.Default(tutorialSceneName, "Tutorial");
        settings.maxPlayers = 1;
        GameSession.UseDefaultPort(networkManager);
        GameSession.HostMatch(networkManager, settings, advertise: false);
        HideMenu();
    }

    public void OnJoinClicked()
    {
        if (networkManager == null) return;

        // An address typed into the menu's own field joins it directly, as it always has.
        if (ipInputField != null && !string.IsNullOrWhiteSpace(ipInputField.text))
        {
            GameSession.ParseAddress(ipInputField.text, out string address, out ushort? port);
            Join(address, port);
            return;
        }

        ServerBrowserScreen.Show(Join);
    }

    private void Join(string address, ushort? port)
    {
        if (networkManager == null || GameSession.ClientActive(networkManager) || GameSession.Resolving) return;

        // The menu's join password goes with every join; a server without one ignores it.
        GameSession.Join(networkManager, address, port, MainMenuExtras.SavedPassword);
        // A host name is looked up first; the menu stays up until the connection starts.
        if (!GameSession.Resolving)
            HideMenu();
        else
            StartCoroutine(HideWhenConnecting());
    }

    private System.Collections.IEnumerator HideWhenConnecting()
    {
        while (GameSession.Resolving)
            yield return null;
        // Still connecting at this point (not Started yet); the lobby screen says so.
        if (GameSession.ClientActive(networkManager))
            HideMenu();
    }

    /// <summary>Joins the address set on the NetworkManager prefab, or given on the command line.</summary>
    public void OnJoinTestServerClicked()
    {
        if (networkManager == null) return;
        string configured = TestServerConfig.Resolve(networkManager);
        if (string.IsNullOrEmpty(configured))
        {
            extras.ShowMessage("No test server is set. Put its host:port on the TestServerConfig of the NetworkManager prefab, or start the game with -testserver host:port.");
            return;
        }

        GameSession.ParseAddress(configured, out string address, out ushort? port);
        Join(address, port);
    }

    public void OnHostClicked()
    {
        if (networkManager == null) return;

        ResolveMapSelectScreen();
        if (mapSelectScreen != null && mapSelectScreen.HasSelectableMaps)
        {
            mapSelectScreen.Show();
            return;
        }

        HostLobby(gameMapSceneName);
    }

    private void ResolveMapSelectScreen()
    {
        if (mapSelectScreen != null)
            return;

        mapSelectScreen = GetComponent<MapSelectScreen>();
        if (mapSelectScreen == null)
            mapSelectScreen = FindFirstObjectByType<MapSelectScreen>(FindObjectsInactive.Include);
    }

    private void OnMapSelectedForHosting(string selectedSceneName)
    {
        HostLobby(string.IsNullOrEmpty(selectedSceneName) ? gameMapSceneName : selectedSceneName);
    }

    // The map is chosen first; the lobby then gathers the players for it.
    // "Random" (the map select's Random card) hosts with MapMode.Random: the server picks the
    // map when the match starts, and the default map stays the lobby's specific choice.
    private void HostLobby(string mapSceneName)
    {
        if (networkManager == null || networkManager.ServerManager.Started) return;
        bool random = LobbyRules.IsRandomMapName(mapSceneName);
        if (random)
        {
            if (Lobby.RandomMapsInBuild().Count == 0)
            {
                Debug.LogError("MenuController: Random needs a map in the build's scene list, and there is none.");
                return;
            }
            mapSceneName = Application.CanStreamedLevelBeLoaded(gameMapSceneName) ? gameMapSceneName : Lobby.RandomMapsInBuild()[0];
        }
        if (!Application.CanStreamedLevelBeLoaded(mapSceneName))
        {
            Debug.LogError($"MenuController: map '{mapSceneName}' is not in the build's scene list.");
            return;
        }

        Debug.Log($"Hosting a lobby for map: {(random ? LobbyRules.RandomMapName : mapSceneName)}...");
        if (mapSelectScreen != null)
            mapSelectScreen.Hide();
        LobbySettings settings = LobbySettings.Default(mapSceneName, $"{Lobby.LocalPlayerName}'s game");
        if (random)
            settings.mapMode = MapMode.Random;
        // On the game's own port, not on whichever port the last join used.
        GameSession.UseDefaultPort(networkManager);
        GameSession.HostLobby(networkManager, settings);
        HideMenu();
    }
}
