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

        ResolveMapSelectScreen();
        if (mapSelectScreen != null)
        {
            mapSelectScreen.MapSelected.RemoveListener(OnMapSelectedForHosting);
            mapSelectScreen.MapSelected.AddListener(OnMapSelectedForHosting);
            mapSelectScreen.Hide();
        }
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
    }

    private void HideMenu()
    {
        if (menuCanvas != null) menuCanvas.SetActive(false);
    }

    private void OnDestroy()
    {
        if (networkManager != null)
        {
            networkManager.ClientManager.OnClientConnectionState -= OnClientConnectionState;
            networkManager.ServerManager.OnServerConnectionState -= OnServerConnectionState;
        }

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
        if (networkManager == null || networkManager.ClientManager.Started) return;

        GameSession.Join(networkManager, address, port);
        HideMenu();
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
    private void HostLobby(string mapSceneName)
    {
        if (networkManager == null || networkManager.ServerManager.Started) return;
        if (!Application.CanStreamedLevelBeLoaded(mapSceneName))
        {
            Debug.LogError($"MenuController: map '{mapSceneName}' is not in the build's scene list.");
            return;
        }

        Debug.Log($"Hosting a lobby for map: {mapSceneName}...");
        if (mapSelectScreen != null)
            mapSelectScreen.Hide();
        GameSession.HostLobby(networkManager, LobbySettings.Default(mapSceneName, $"{Lobby.LocalPlayerName}'s game"));
        HideMenu();
    }
}
