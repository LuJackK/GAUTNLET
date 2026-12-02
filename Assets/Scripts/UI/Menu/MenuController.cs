using UnityEngine;
using UnityEngine.Serialization;
using FishNet.Managing;
using FishNet.Transporting;
using GAUNTLET.Networking;
using GAUNTLET.UI;

/// <summary>
/// The main menu scene's controller. It opens <see cref="MainMenuScreen"/> and decides what its
/// buttons do: Host picks a map (<see cref="MapSelectScreen"/>, from the scene's
/// <see cref="MapCatalog"/>) and opens a lobby on it (<see cref="GameSession.HostLobby"/>), Join
/// opens <see cref="ServerBrowserScreen"/>, Test server joins the address on the NetworkManager
/// prefab, Tutorial hosts a private match. It closes the menu while a session is being joined or
/// is on, and opens it again when that ends.
/// </summary>
public class MenuController : MonoBehaviour
{
    [Header("Scenes")]
    [SerializeField] private string tutorialSceneName = "TutorialScene";
    [SerializeField] private string gameMapSceneName = "Map1-a";

    [Header("Scene objects")]
    [Tooltip("The maps offered when hosting. Found on this object if left empty.")]
    [FormerlySerializedAs("mapSelectScreen")]
    [SerializeField] private MapCatalog mapCatalog;
    [Tooltip("The old uGUI menu canvas, hidden at start. Delete it from the scene and clear this.")]
    [FormerlySerializedAs("menuCanvas")]
    [SerializeField] private GameObject legacyMenuCanvas;

    private NetworkManager networkManager;
    private static bool autoJoinDone;

    private void Start()
    {
        // The UI is UI Toolkit now (UIRoot); the scene's old canvas only gets in the way.
        if (legacyMenuCanvas != null)
            legacyMenuCanvas.SetActive(false);
        if (mapCatalog == null)
            mapCatalog = GetComponent<MapCatalog>();

        // The session's NetworkManager comes from a prefab and outlives the menu scene, so the
        // menu works the same on first launch and after returning from a match.
        networkManager = GameSession.EnsureNetworkManager();
        if (networkManager != null)
        {
            networkManager.ClientManager.OnClientConnectionState += OnClientConnectionState;
            networkManager.ServerManager.OnServerConnectionState += OnServerConnectionState;
        }
        GameSession.JoinFailed += OnJoinFailed;

        ShowMenu();

        // -jointestserver: press the button at start, once per run (a desktop shortcut for testers).
        if (!autoJoinDone && System.Array.Exists(System.Environment.GetCommandLineArgs(),
                a => string.Equals(a, "-jointestserver", System.StringComparison.OrdinalIgnoreCase)))
        {
            autoJoinDone = true;
            OnJoinTestServerClicked();
        }
    }

    private void OnDestroy()
    {
        if (networkManager != null)
        {
            networkManager.ClientManager.OnClientConnectionState -= OnClientConnectionState;
            networkManager.ServerManager.OnServerConnectionState -= OnServerConnectionState;
        }
        GameSession.JoinFailed -= OnJoinFailed;
        HideMenu();
    }

    // A host name that could not be found, or a client that could not start.
    private void OnJoinFailed(string reason) => ShowMenu();

    // A join that fails or times out, a lobby that is left or closed by its host: all end here.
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
        if (!UIRoot.InMenuScene)
            return;
        UIRoot.Get<MainMenuScreen>().Show(new MainMenuScreen.Actions
        {
            host = OnHostClicked,
            join = OnJoinClicked,
            joinTestServer = OnJoinTestServerClicked,
            tutorial = OnTutorialClicked,
            testServer = () => networkManager != null ? TestServerConfig.Resolve(networkManager) : null,
        });
    }

    private static void HideMenu()
    {
        if (UIRoot.IsOpen<MapSelectScreen>()) UIRoot.Get<MapSelectScreen>().Close();
        if (UIRoot.IsOpen<ServerBrowserScreen>()) UIRoot.Get<ServerBrowserScreen>().Close();
        if (UIRoot.IsOpen<MainMenuScreen>()) UIRoot.Get<MainMenuScreen>().Close();
    }

    public void OnTutorialClicked()
    {
        if (networkManager == null || networkManager.ServerManager.Started) return;
        if (!Application.CanStreamedLevelBeLoaded(tutorialSceneName))
        {
            Debug.LogError($"MenuController: tutorial scene '{tutorialSceneName}' is not in the build's scene list.");
            UIRoot.Get<MainMenuScreen>().ShowMessage($"The tutorial scene '{tutorialSceneName}' is not in this build.");
            return;
        }

        // A match of one, with no lobby and not shown to the network.
        LobbySettings settings = LobbySettings.Default(tutorialSceneName, "Tutorial");
        settings.maxPlayers = 1;
        GameSession.UseDefaultPort(networkManager);
        GameSession.HostMatch(networkManager, settings, advertise: false);
        HideMenu();
    }

    public void OnJoinClicked()
    {
        if (networkManager == null) return;
        UIRoot.Get<ServerBrowserScreen>().Show(Join, () => networkManager != null ? TestServerConfig.Resolve(networkManager) : null);
    }

    private void Join(string address, ushort? port)
    {
        if (networkManager == null || GameSession.ClientActive(networkManager) || GameSession.Resolving) return;

        // The saved join password goes with every join; a server without one ignores it.
        GameSession.Join(networkManager, address, port, ServerBrowserScreen.SavedPassword);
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
            UIRoot.Get<MainMenuScreen>().ShowMessage("No test server is set. Put its host:port on the TestServerConfig of the NetworkManager prefab, or start the game with -testserver host:port.");
            return;
        }

        GameSession.ParseAddress(configured, out string address, out ushort? port);
        Join(address, port);
    }

    public void OnHostClicked()
    {
        if (networkManager == null) return;
        if (mapCatalog != null && mapCatalog.HasSelectableMaps)
        {
            UIRoot.Get<MapSelectScreen>().Show(mapCatalog, HostLobby);
            return;
        }
        HostLobby(gameMapSceneName);
    }

    // The map is chosen first; the lobby then gathers the players for it.
    // "Random" (the map select's Random card) hosts with MapMode.Random: the server picks the
    // map when the match starts, and the default map stays the lobby's specific choice.
    private void HostLobby(string mapSceneName)
    {
        if (string.IsNullOrEmpty(mapSceneName))
            mapSceneName = gameMapSceneName;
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
            UIRoot.Get<MainMenuScreen>().ShowMessage($"The map '{mapSceneName}' is not in this build's scene list.");
            return;
        }

        Debug.Log($"Hosting a lobby for map: {(random ? LobbyRules.RandomMapName : mapSceneName)}...");
        LobbySettings settings = LobbySettings.Default(mapSceneName, $"{Lobby.LocalPlayerName}'s game");
        if (random)
            settings.mapMode = MapMode.Random;
        // On the game's own port, not on whichever port the last join used.
        GameSession.UseDefaultPort(networkManager);
        GameSession.HostLobby(networkManager, settings);
        HideMenu();
    }
}
