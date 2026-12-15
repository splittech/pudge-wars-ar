using System;
using Alchemy.Inspector;
using Game.Core.Match;
using Cysharp.Threading.Tasks;
using Mirror;
using UnityEngine;
using VContainer;

namespace Game.Net
{
    [DisallowMultipleComponent]
    public sealed class PudgeNetworkManager : NetworkManager
    {
        private INetworkSceneLoader _sceneLoader;
        private string _pendingScene;
        private string _currentScene;
        private int _transitionVersion;
        private bool _quitting;
        private NetworkPrefabFactory _matchFactory;
        private bool _playerRequested;
        private bool _stoppingServer;
        private bool _leavingSession;
        public bool IsRecoveringSession { get; private set; }

        public void ExitRecovery()
        {
            IsRecoveringSession = false;
            StopSession();
            RequestOfflineScene();
        }

        public bool IsChangingScene
        {
            get; private set;
        }
        public bool CanBeginSession => CanStartSession();
        public bool HasActiveSession => NetworkServer.active || NetworkClient.active;
        public LanDiscovery Discovery
        {
            get; private set;
        }
        public SessionRoster Roster { get; } = new();
        public NetworkExperimentSettings Experiment { get; private set; }
        public GameMode HostedGameMode { get; private set; }
        public event Action ClientConnected;
        public event Action<bool> SessionEnded;
        public event Action<string> ClientConnectionError;

        public void PrepareDirectLaboratorySession()
        {
            if (Debug.isDebugBuild && Experiment != null && !HasActiveSession && Discovery != null)
            {
                Discovery.enabled = false;
            }
        }

        public bool ConfigureHostedGameMode(GameMode mode)
        {
            if (HasActiveSession || IsChangingScene || (mode != GameMode.TeamDuel && mode != GameMode.RoomFreeForAll))
            {
                return false;
            }

            HostedGameMode = mode;
            return true;
        }

        public override void Awake()
        {
            // Boot owns the lifetime. Mirror must never move this object into Gameplay.
            dontDestroyOnLoad = false;
            offlineScene = string.Empty;
            autoCreatePlayer = false;
            playerPrefab = null;
            spawnPrefabs.Clear();
            sendRate = 30;
            // Four player slots plus bounded handshake connections for explicit full-session refusals.
            maxConnections = 8;
            VersionAuthenticator versionAuthenticator = GetComponent<VersionAuthenticator>();
            if (versionAuthenticator == null)
            {
                versionAuthenticator = gameObject.AddComponent<VersionAuthenticator>();
            }

            authenticator = versionAuthenticator;
            versionAuthenticator.Configure(Roster);
            versionAuthenticator.Rejected += reason => ClientConnectionError?.Invoke(reason);
            ConfigureExperimentTransport();
            base.Awake();
            Discovery = GetComponent<LanDiscovery>();
            if (Discovery == null)
            {
                Discovery = gameObject.AddComponent<LanDiscovery>();
            }

            Discovery.transport = transport;
            if (GetComponent<NetworkStatsRecorder>() == null)
            {
                gameObject.AddComponent<NetworkStatsRecorder>();
            }
        }

        [Inject]
        public void Construct(INetworkSceneLoader sceneLoader)
        {
            _sceneLoader = sceneLoader;
            onlineScene = sceneLoader.OnlineScenePath;
        }

        private void ConfigureExperimentTransport()
        {
            if (!Debug.isDebugBuild)
            {
                return;
            }

            Experiment = NetworkExperimentSettings.Parse(Environment.GetCommandLineArgs());
            if (Experiment == null)
            {
                return;
            }

            Transport underlying = transport;
            if (underlying == null)
            {
                underlying = GetComponent<Transport>();
            }

            var simulation = underlying as LatencySimulation;
            if (simulation == null)
            {
                var container = new GameObject("Laboratory latency transport");
                container.SetActive(false);
                container.transform.SetParent(transform, false);
                simulation = container.AddComponent<LatencySimulation>();
                simulation.wrap = underlying;
                container.SetActive(true);
            }

            simulation.latency = Experiment.RttMs / 2f;
            simulation.jitter = 0;
            simulation.unreliableLoss = Experiment.LossPercent;
            simulation.unreliableScramble = 0;
            transport = simulation;
        }

        [BoxGroup("Session", -10)]
        [HorizontalGroup("Session/Start")]
        [Button, LabelText("Start Host"), EnableIf(nameof(CanStartSession))]
        public void StartHostSession()
        {
            if (CanStartSession())
            {
                (authenticator as VersionAuthenticator)?.ClearReconnect();
                StartHost();
            }
        }

        [BoxGroup("Session", -10)]
        [HorizontalGroup("Session/Start")]
        [Button, LabelText("Start Client"), EnableIf(nameof(CanStartSession))]
        public void StartClientSession()
        {
            if (CanStartSession())
            {
                StartClient();
            }
        }

        [BoxGroup("Session", -10)]
        [Button, LabelText("Stop Session"), EnableIf(nameof(CanStopSession))]
        public void StopSession() => StopSessionCore(true);

        internal void StopSessionAfterFailure() => StopSessionCore(false);

        private void StopSessionCore(bool forgetReconnect)
        {
            if (forgetReconnect)
            {
                (authenticator as VersionAuthenticator)?.ClearReconnect();
            }

            if (NetworkServer.active)
            {
                _stoppingServer = true;
            }
            else if (forgetReconnect && NetworkClient.isConnected && NetworkClient.connection != null
                && NetworkClient.connection.isAuthenticated)
            {
                if (_leavingSession)
                {
                    return;
                }

                _leavingSession = true;
                NetworkClient.Send(new LeaveSessionMessage());
                FinishLeavingAsync(NetworkClient.connection).Forget();
                return;
            }
            // During StartHost's scene load, ConnectHost has not created the local client yet.
            if (mode == NetworkManagerMode.Host && NetworkClient.active)
            {
                StopHost();
            }
            else if (NetworkServer.active)
            {
                StopServer();
            }
            else if (NetworkClient.active)
            {
                StopClient();
            }
        }

        private async UniTaskVoid FinishLeavingAsync(NetworkConnectionToServer connection)
        {
            try
            {
                await UniTask.Delay(1000, ignoreTimeScale: true, cancellationToken: destroyCancellationToken);
                if (NetworkClient.active && ReferenceEquals(NetworkClient.connection, connection))
                {
                    StopClient();
                }
            }
            catch (OperationCanceledException)
            {
                // Application shutdown destroys the session owner.
            }
        }

        private bool CanStartSession()
        {
            return Application.isPlaying && _sceneLoader != null && !IsChangingScene
                && _sceneLoader.IsReadyToStart
                && !NetworkServer.active && !NetworkClient.active;
        }

        private bool CanStopSession()
        {
            return Application.isPlaying && (NetworkServer.active || NetworkClient.active);
        }

        public override void ServerChangeScene(string newSceneName)
        {
            if (_sceneLoader == null || newSceneName != _sceneLoader.OnlineScenePath)
            {
                throw new ArgumentException("Only the configured online scene is allowed.", nameof(newSceneName));
            }

            if (!NetworkServer.active)
            {
                throw new InvalidOperationException("An active server is required to change the network scene.");
            }

            NetworkServer.SetAllClientsNotReady();
            networkSceneName = newSceneName;
            NetworkServer.isLoadingScene = true;
            OnServerChangeScene(newSceneName);
            NetworkServer.SendToAll(new SceneMessage { sceneName = newSceneName, customHandling = true });
            startPositionIndex = 0;
            startPositions.Clear();
            RequestScene(newSceneName);
        }

        public override void OnStartClient()
        {
            _matchFactory?.RegisterClientPrefabs();
            _stoppingServer = false;
            base.OnStartClient();
            // Also handles the normal SceneMessage sent to late joiners during authentication.
            NetworkClient.ReplaceHandler<SceneMessage>(OnSceneMessage);
        }

        internal bool ChangeBots(bool add)
        {
            return _matchFactory != null && _matchFactory.ChangeBots(add);
        }

        internal void AttachMatchFactory(NetworkPrefabFactory factory)
        {
            if (_matchFactory != null && _matchFactory != factory)
            {
                throw new InvalidOperationException("A network match factory is already attached.");
            }

            _matchFactory = factory;
        }

        internal void DetachMatchFactory(NetworkPrefabFactory factory)
        {
            if (_matchFactory == factory)
            {
                _matchFactory = null;
            }
        }

        public override void OnStartServer()
        {
            Roster.Clear();
            base.OnStartServer();
            _stoppingServer = false;
            NetworkServer.RegisterHandler<LeaveSessionMessage>(OnLeaveSession);
            // In host mode Gameplay is loaded before OnStartServer; dedicated servers load afterwards.
            _matchFactory?.EnsureMatchState();
            try
            {
                if (Discovery != null && Discovery.isActiveAndEnabled)
                {
                    Discovery.AdvertiseServer();
                }
            }
            catch (Exception exception)
            {
                Discovery.StopSearch();
                Debug.LogWarning($"LAN advertising unavailable: {exception.Message}. Join by IP is still available.");
            }
        }

        public override void OnServerSceneChanged(string sceneName)
        {
            base.OnServerSceneChanged(sceneName);
            _matchFactory?.EnsureMatchState();
        }

        public override void OnClientConnect()
        {
            base.OnClientConnect();
            TryRequestPlayer();
            ClientConnected?.Invoke();
        }

        public override void OnClientError(TransportError error, string reason)
        {
            base.OnClientError(error, reason);
            ClientConnectionError?.Invoke(reason);
        }

        public override void OnClientSceneChanged()
        {
            base.OnClientSceneChanged();
            TryRequestPlayer();
        }

        private void TryRequestPlayer()
        {
            if (_matchFactory != null && NetworkClient.ready && !_playerRequested && NetworkClient.localPlayer == null)
            {
                _playerRequested = NetworkClient.AddPlayer();
            }
        }

        public override void OnServerAddPlayer(NetworkConnectionToClient connection)
        {
            try
            {
                if (_matchFactory == null)
                {
                    throw new InvalidOperationException("Gameplay DI scope is not ready.");
                }

                _matchFactory.SpawnPlayer(connection);
            }
            catch (Exception exception)
            {
                Debug.LogWarning($"Player spawn rejected: {exception.Message}");
                connection.Disconnect();
            }
        }

        internal void ExpirePlacementPlayer(uint id)
        {
            NetworkConnectionToClient connection = null;
            foreach (var candidate in NetworkServer.connections.Values)
            {
                if (candidate.authenticationData is SessionPlayer player && player.Info.SessionPlayerId == id)
                {
                    connection = candidate;
                    break;
                }
            }

            if (connection != null && connection == NetworkServer.localConnection)
            {
                StopSession();
                return;
            }
            if (connection != null)
            {
                _matchFactory?.DisconnectPlayer(connection, false);
            }
            else
            {
                _matchFactory?.RemovePlayer(id);
            }

            connection?.Disconnect();
        }

        public override void OnServerDisconnect(NetworkConnectionToClient connection)
        {
            _matchFactory?.DisconnectPlayer(connection, !_stoppingServer && !_quitting);
            if (connection.authenticationData is SessionPlayer player
                && (player.Connection == null || ReferenceEquals(player.Connection, connection)))
            {
                Roster.Disconnect(player, !_stoppingServer && !_quitting);
            }

            base.OnServerDisconnect(connection);
        }

        private void OnLeaveSession(NetworkConnectionToClient connection, LeaveSessionMessage message)
        {
            _matchFactory?.DisconnectPlayer(connection, false);
            if (connection.authenticationData is SessionPlayer player)
            {
                Roster.Disconnect(player, false);
            }

            connection.Disconnect();
        }

        public override void OnStopHost()
        {
            _stoppingServer = true;
            base.OnStopHost();
        }

        private void OnSceneMessage(SceneMessage message)
        {
            if (NetworkServer.active)
            {
                return;
            }

            if (_sceneLoader == null || message.sceneName != _sceneLoader.OnlineScenePath
                || message.sceneOperation != SceneOperation.Normal)
            {
                Debug.LogError("Server requested an unsupported network scene.");
                StopSession();
                return;
            }

            networkSceneName = message.sceneName;
            if (IsRecoveringSession && _matchFactory != null)
            {
                IsRecoveringSession = false;
                NetworkClient.isLoadingScene = false;
                FinishLoadScene();
                return;
            }
            NetworkClient.isLoadingScene = true;
            RequestScene(message.sceneName);
        }

        public override void OnStopServer()
        {
            Discovery?.StopSearch();
            _stoppingServer = true;
            _matchFactory?.ClearSession();
            Roster.Clear();
            NetworkServer.UnregisterHandler<LeaveSessionMessage>();
            base.OnStopServer();
            RequestOfflineScene();
            SessionEnded?.Invoke(true);
        }

        public override void OnStopClient()
        {
            bool expected = _leavingSession || _stoppingServer || _quitting;
            _leavingSession = false;
            _playerRequested = false;
            base.OnStopClient();
            // StopHost calls StopClient before StopServer; the server requests the return.
            if (!expected && _matchFactory != null && !NetworkServer.active)
            {
                IsRecoveringSession = true;
            }
            else if (!NetworkServer.active)
            {
                IsRecoveringSession = false;
                RequestOfflineScene();
            }

            SessionEnded?.Invoke(expected);
        }

        private void RequestOfflineScene()
        {
            if (!_quitting && _sceneLoader != null)
            {
                RequestScene(_sceneLoader.OfflineScenePath);
            }
        }

        private void RequestScene(string scenePath)
        {
            if (_pendingScene == scenePath
                || (IsChangingScene && _pendingScene == null && _currentScene == scenePath))
            {
                return;
            }

            _pendingScene = scenePath;
            _transitionVersion++;
            if (!IsChangingScene)
            {
                ProcessScenesAsync().Forget();
            }
        }

        private async UniTask ProcessScenesAsync()
        {
            IsChangingScene = true;
            try
            {
                // Mirror must finish its synchronous start/stop callbacks before we complete a load.
                await UniTask.Yield();
                while (_pendingScene != null)
                {
                    string scenePath = _pendingScene;
                    _currentScene = scenePath;
                    int version = _transitionVersion;
                    _pendingScene = null;
                    await _sceneLoader.LoadAsync(scenePath, destroyCancellationToken);
                    if (version != _transitionVersion || _quitting)
                    {
                        continue;
                    }

                    if (scenePath == _sceneLoader.OnlineScenePath
                        && (NetworkServer.active || NetworkClient.active))
                    {
                        if (_matchFactory == null)
                        {
                            throw new InvalidOperationException("Network scene loaded without its DI spawn factory.");
                        }

                        FinishLoadScene();
                    }
                    else
                    {
                        NetworkServer.isLoadingScene = false;
                        NetworkClient.isLoadingScene = false;
                    }
                }
            }
            catch (OperationCanceledException) when (this == null || _quitting)
            {
                // Editor shutdown or application exit destroys Boot.
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                _pendingScene = null;
                StopSession();
                _pendingScene = null;
                // Recover once after an online load failure; never retry a failed menu forever.
                if (!_quitting && _currentScene != _sceneLoader.OfflineScenePath)
                {
                    try
                    {
                        await _sceneLoader.LoadAsync(_sceneLoader.OfflineScenePath, destroyCancellationToken);
                    }
                    catch (Exception recoveryException)
                    {
                        Debug.LogException(recoveryException);
                    }
                }
            }
            finally
            {
                IsChangingScene = false;
                _currentScene = null;
                NetworkServer.isLoadingScene = false;
                NetworkClient.isLoadingScene = false;
            }
        }

        public override void OnApplicationQuit()
        {
            _quitting = true;
            base.OnApplicationQuit();
        }
    }
}
