using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Game.Core.Economy;
using Game.Core.Geometry;
using Game.Core.Match;
using Game.Net;
using Mirror;
using R3;
using Unity.Mathematics;
using UnityEngine;
using VContainer;

namespace Game.App
{
    public sealed class LaboratorySessionDriver : MonoBehaviour
    {
        private const string FixturePassword = "LaboratoryRoomFixture";
        private readonly Dictionary<HeroNet, CompositeDisposable> _observers = new();
        private NetworkSessionController _session;
        private PudgeNetworkManager _manager;
        private StreamWriter _writer;
        private StreamWriter _connectionWriter;
        private StreamWriter _eventWriter;
        private IDisposable _killSubscription;
        private MatchStateNet _killState;
        private string _role;
        private string _scenario;
        private string _resultsAction;
        private double _started;
        private double _playingSince = double.NaN;
        private double _nextSample;
        private double _nextAction;
        private double _nextConnectionSample;
        private double _retryAt;
        private double _duration;
        private bool _readySent;
        private bool _disconnected;
        private bool _retried;
        private bool _autoFillSent;
        private bool _botRemoved;
        private bool _roomSubmitted;
        private bool _roomConfirmed;
        private bool _rematchSent;
        private bool _lobbyRequested;
        private bool _leaveRequested;
        private double _leaveRequestedAt;
        private AuthCode _expectedAuth;
        private int _attempts;
        private uint _originalPlayer;
        private uint _originalEpoch;
        private MatchPhase? _observedPhase;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Create()
        {
            if (!Debug.isDebugBuild || Array.IndexOf(Environment.GetCommandLineArgs(), "--sessionlab-role") < 0)
            {
                return;
            }

            var root = new GameObject("Laboratory session driver");
            DontDestroyOnLoad(root);
            root.AddComponent<LaboratorySessionDriver>();
            PudgeNetworkManager manager = FindAnyObjectByType<PudgeNetworkManager>();
            manager?.PrepareDirectLaboratorySession();
        }

        private static string Option(string name, string fallback)
        {
            string[] arguments = Environment.GetCommandLineArgs();
            int index = Array.IndexOf(arguments, name);
            return index >= 0 && index + 1 < arguments.Length ? arguments[index + 1] : fallback;
        }

        private void Start()
        {
            _role = Option("--sessionlab-role", "client");
            _scenario = Option("--sessionlab-scenario", "movement");
            _resultsAction = Option("--sessionlab-results", "rematch");
            _duration = double.Parse(Option("--sessionlab-duration", "220"), CultureInfo.InvariantCulture);
            if ((_role != "host" && _role != "client")
                || (_scenario != "movement" && _scenario != "combat" && _scenario != "reconnect"
                    && _scenario != "autofill" && _scenario != "admission"
                    && _scenario != "economy" && _scenario != "clash")
                || (_resultsAction != "rematch" && _resultsAction != "lobby")
                || !double.IsFinite(_duration) || _duration < 10 || _duration > 900)
            {
                throw new ArgumentException("Invalid laboratory session arguments.");
            }

            if (!Enum.TryParse(Option("--sessionlab-expected-auth", "Accepted"), out _expectedAuth))
            {
                throw new ArgumentException("Invalid expected authentication code.");
            }

            string directory = Option("--sessionlab-output", Path.Combine(Application.persistentDataPath, "SessionReports"));
            Directory.CreateDirectory(directory);
            _writer = new StreamWriter(Path.Combine(directory, _role + "-state.csv"));
            _writer.WriteLine("realtime_s,network_time,role,scenario,phase,players,local_id,epoch,player_id,hp,gold,hook_level,kills,deaths,hits,x,y,throw_attempts,reconnect_requested,reconnect_verified,build_guid,roster_connected,list_kills,list_deaths,list_hits");
            _connectionWriter = new StreamWriter(Path.Combine(directory, _role + "-connection.csv"));
            _connectionWriter.WriteLine("realtime_s,client_active,connected,ready,recovering,can_retry,changing_scene,auth_code,auth_player_id,retried");
            _eventWriter = new StreamWriter(Path.Combine(directory, _role + "-events.csv"));
            _eventWriter.WriteLine("network_time,player_id,event,request_id,epoch,accepted,reason,arena_x,arena_y");
            _started = Time.realtimeSinceStartupAsDouble;
            Application.runInBackground = true;
            Application.targetFrameRate = 60;
        }

        private void Update()
        {
            double now = Time.realtimeSinceStartupAsDouble;
            if (now - _started > _duration + 120)
            {
                Finish(2);
                return;
            }

            if (_session == null)
            {
                TryStart();
                return;
            }

            HeroNet local = HeroNet.Local;
            MatchStateNet state = MatchStateNet.Active;
            if (now >= _nextConnectionSample)
            {
                _nextConnectionSample = now + 1;
                RecordConnection(now);
            }
            if (_disconnected && !_retried && now >= _retryAt && _session.CanRetry)
            {
                _session.RetryConnection();
                _retried = true;
            }

            if (_scenario == "admission")
            {
                AdvanceAdmission(local, state, now);
                return;
            }

            if (!double.IsNaN(_playingSince) && now - _playingSince >= _duration)
            {
                bool restored = local != null && state != null
                    && ((_scenario != "reconnect" && _scenario != "autofill") || _role == "host"
                        || (_retried && local.SessionPlayerId == _originalPlayer && local.SessionEpoch > _originalEpoch));
                if (local != null && state != null)
                {
                    Sample(local, state, now);
                }

                Finish(restored ? 0 : 3);
                return;
            }

            if (local == null || state == null)
            {
                return;
            }

            if (_scenario == "economy" || _scenario == "clash" || _scenario == "combat")
            {
                ObserveEvents();
            }

            if (_observedPhase != state.Summary.Phase)
            {
                Sample(local, state, now);
                _observedPhase = state.Summary.Phase;
            }

            if (_scenario == "autofill")
            {
                AdvanceAutoFill(local, state);
            }

            if ((_scenario == "autofill" || _scenario == "economy")
                && _role == "host" && state.Summary.Phase == MatchPhase.Results && !_rematchSent)
            {
                if (_resultsAction == "lobby")
                {
                    local.ReturnToLobby();
                    _lobbyRequested = true;
                }
                else
                {
                    local.Rematch();
                }

                _rematchSent = true;
            }

            bool mayReady = _scenario != "autofill" || _role == "client" || now - _started >= 40;
            if (!_readySent && mayReady && state.Summary.Phase == MatchPhase.Lobby)
            {
                local.SetReady(true);
                _readySent = true;
            }

            if (!_lobbyRequested && _scenario != "autofill" && _role == "host"
                && state.Players.Count == 2 && state.CanStart)
            {
                local.StartMatch();
            }

            if (state.Summary.Phase == MatchPhase.Playing)
            {
                if (double.IsNaN(_playingSince))
                {
                    _playingSince = now;
                    _originalPlayer = local.SessionPlayerId;
                    _originalEpoch = local.SessionEpoch;
                }

                AdvanceScenario(local, now);
            }

            if (now >= _nextSample)
            {
                _nextSample = now + 1;
                Sample(local, state, now);
            }
        }

        private void TryStart()
        {
            ProjectScope scope = FindAnyObjectByType<ProjectScope>();
            if (scope == null || scope.Container == null)
            {
                return;
            }

            var session = scope.Container.Resolve<NetworkSessionController>();
            if (!session.CanStart)
            {
                return;
            }

            _session = session;
            _manager = scope.Container.Resolve<PudgeNetworkManager>();
            if (_manager.GetComponent<Transport>() is PortTransport transport)
            {
                transport.Port = ushort.Parse(Option("--sessionlab-port", "7777"), CultureInfo.InvariantCulture);
            }
            else
            {
                throw new InvalidOperationException("The laboratory requires a configurable transport port.");
            }
            _session.SetNickname(Option("--sessionlab-nickname", _role == "host" ? "LabHost" : "LabClient"));
            string passwordMode = Option("--sessionlab-password", "none");
            if (passwordMode == "correct")
            {
                _session.SetPassword(FixturePassword);
            }
            else if (passwordMode == "wrong")
            {
                _session.SetPassword("IncorrectLaboratoryFixture");
            }
            _session.SetGameMode(_scenario == "autofill" ? GameMode.RoomFreeForAll : GameMode.TeamDuel);
            if (_role == "host")
            {
                _session.CreateGame();
            }
            else
            {
                _session.Connect("127.0.0.1");
                if (_expectedAuth == AuthCode.InvalidNickname || _expectedAuth == AuthCode.IncompatibleVersion)
                {
                    NetworkClient.ReplaceHandler<VersionAuthResponse>(SendDiagnosticAuth, false);
                }
            }
        }

        private void SendDiagnosticAuth(VersionAuthResponse response)
        {
            if (response.ProtocolVersion != Game.Core.NetworkProtocol.ProtocolVersion)
            {
                Finish(4);
                return;
            }

            int protocol = Game.Core.NetworkProtocol.ProtocolVersion;
            string nickname = _session.Nickname;
            if (_expectedAuth == AuthCode.IncompatibleVersion)
            {
                protocol--;
            }

            if (_expectedAuth == AuthCode.InvalidNickname)
            {
                nickname = "A";
            }

            NetworkClient.Send(new AuthRequest
            {
                ProtocolVersion = protocol,
                Nickname = nickname,
                Password = _session.Password
            });
        }

        private void AdvanceAdmission(HeroNet local, MatchStateNet state, double now)
        {
            var authenticator = (VersionAuthenticator)_manager.authenticator;
            AuthResponse response = authenticator.LastResponse;
            if (_expectedAuth != AuthCode.Accepted && response.ProtocolVersion != 0)
            {
                Finish(response.Code == _expectedAuth ? 0 : 4);
                return;
            }

            if (_leaveRequested)
            {
                if (now - _leaveRequestedAt >= 2)
                {
                    Finish(0);
                }

                return;
            }

            if (local != null && state != null && now >= _nextSample)
            {
                _nextSample = now + 1;
                Sample(local, state, now);
            }

            if (now - _started >= _duration)
            {
                bool accepted = response.Code == AuthCode.Accepted && local != null && state != null;
                if (accepted && Option("--sessionlab-explicit-leave", "off") == "on")
                {
                    _leaveRequested = true;
                    _leaveRequestedAt = now;
                    _manager.StopSession();
                    return;
                }

                Finish(accepted ? 0 : 4);
            }
        }

        private void AdvanceScenario(HeroNet local, double now)
        {
            double elapsed = now - _playingSince;
            bool reconnect = _scenario == "reconnect" || _scenario == "autofill" || _scenario == "economy";
            double disconnectAt = _scenario == "economy" ? 100 : 15;
            if (reconnect && _role == "client" && !_disconnected && elapsed >= disconnectAt)
            {
                _disconnected = true;
                _retryAt = now + 10;
                NetworkClient.connection.Disconnect();
                return;
            }

            if ((_scenario != "combat" && _scenario != "economy" && _scenario != "clash") || now < _nextAction)
            {
                return;
            }

            _nextAction = now + 5.1;
            if (_scenario == "clash" && elapsed < 5)
            {
                float x = _role == "host" ? -4 : 4;
                local.MoveTo(new float2(x, 0));
                return;
            }

            if (_scenario == "clash" && _role == "host" && elapsed >= 20)
            {
                return;
            }

            if (_role == "host" && _scenario != "clash")
            {
                local.MoveTo(new float2(-4, (float)Math.Sin(elapsed * 0.6) * 4));
                return;
            }

            if (elapsed < 6 && _scenario != "clash")
            {
                local.MoveTo(new float2(4, 0));
                return;
            }

            foreach (HeroNet target in HeroNet.ClientHeroes)
            {
                if (target == null || target == local || target.Team == local.Team || !target.Alive)
                {
                    continue;
                }

                Vector3 origin = local.DisplayPosition;
                Vector3 point = target.DisplayPosition;
                local.ThrowHook(new float2(point.x - origin.x, point.z - origin.z));
                _attempts++;
                break;
            }

            if (_scenario == "economy" && local.CurrentStatus.Gold >= 100 && local.CurrentStatus.HookLevel < 4)
            {
                local.BuyUpgrade(UpgradeId.Hook);
            }
        }

        private void ObserveEvents()
        {
            MatchStateNet state = MatchStateNet.Active;
            if (state != null && state != _killState)
            {
                _killSubscription?.Dispose();
                _killState = state;
                HeroNet receiver = HeroNet.Local;
                _killSubscription = state.Events.Kills.Subscribe(notice => RecordEvent(
                    notice.KillerId,
                    "KillNotice",
                    0,
                    receiver.SessionEpoch,
                    true,
                    "victim=" + notice.VictimId,
                    null));
            }

            foreach (HeroNet hero in HeroNet.ClientHeroes)
            {
                if (hero == null || _observers.ContainsKey(hero))
                {
                    continue;
                }

                var subscriptions = new CompositeDisposable();
                subscriptions.Add(hero.ActionResults.Subscribe(result => RecordEvent(
                    hero.SessionPlayerId,
                    result.Kind.ToString(),
                    result.RequestId,
                    result.SessionEpoch,
                    result.Accepted,
                    result.Reason,
                    null)));
                subscriptions.Add(hero.HookHits.Subscribe(point => RecordEvent(
                    hero.SessionPlayerId,
                    "HookHit",
                    0,
                    hero.SessionEpoch,
                    true,
                    string.Empty,
                    point)));
                subscriptions.Add(hero.HookClashes.Subscribe(point => RecordEvent(
                    hero.SessionPlayerId,
                    "HookClash",
                    0,
                    hero.SessionEpoch,
                    true,
                    string.Empty,
                    point)));
                _observers.Add(hero, subscriptions);
            }
        }

        private void RecordEvent(
            uint playerId,
            string kind,
            uint request,
            uint epoch,
            bool accepted,
            string reason,
            Vector2? point)
        {
            string x = "N/A";
            string y = "N/A";
            if (point.HasValue)
            {
                x = point.Value.x.ToString("R", CultureInfo.InvariantCulture);
                y = point.Value.y.ToString("R", CultureInfo.InvariantCulture);
            }

            string quotedReason = "\"" + (reason ?? string.Empty).Replace("\"", "\"\"") + "\"";
            _eventWriter.WriteLine(FormattableString.Invariant(
                $"{NetworkTime.time:R},{playerId},{kind},{request},{epoch},{accepted},{quotedReason},{x},{y}"));
            _eventWriter.Flush();
        }

        private void DisposeObservers()
        {
            foreach (CompositeDisposable subscriptions in _observers.Values)
            {
                subscriptions.Dispose();
            }

            _observers.Clear();
            _killSubscription?.Dispose();
            _killSubscription = null;
        }

        private void RecordConnection(double now)
        {
            var authenticator = (VersionAuthenticator)_manager.authenticator;
            _connectionWriter.WriteLine(FormattableString.Invariant(
                $"{now - _started},{NetworkClient.active},{NetworkClient.isConnected},{NetworkClient.ready},{_session.IsRecovering},{_session.CanRetry},{_manager.IsChangingScene},{authenticator.LastResponse.Code},{authenticator.LastResponse.SessionPlayerId},{_retried}"));
            _connectionWriter.Flush();
        }

        private void AdvanceAutoFill(HeroNet local, MatchStateNet state)
        {
            if (_role == "host" && state.Summary.Phase == MatchPhase.Lobby)
            {
                if (!_autoFillSent)
                {
                    local.ToggleAutoFillAction.Invoke();
                    _autoFillSent = true;
                }

                if (state.Players.Count == 4 && !_botRemoved)
                {
                    Sample(local, state, Time.realtimeSinceStartupAsDouble);
                    local.ChangeBots(false);
                    _botRemoved = true;
                }
            }

            if (state.Summary.Phase != MatchPhase.Placement)
            {
                return;
            }

            if (_role == "host" && state.Room == null && !_roomSubmitted)
            {
                var room = new RoomArena(new[]
                {
                    new float2(-10, -8),
                    new float2(10, -8),
                    new float2(10, 8),
                    new float2(-10, 8)
                });
                local.SubmitRoom(room);
                _roomSubmitted = true;
            }

            if (state.Room != null && state.RoomRevision > 0 && !_roomConfirmed)
            {
                local.ConfirmRoom(state.RoomRevision);
                _roomConfirmed = true;
            }
        }

        private void Sample(HeroNet local, MatchStateNet state, double now)
        {
            bool restored = _retried && local.SessionPlayerId == _originalPlayer && local.SessionEpoch > _originalEpoch;
            foreach (HeroNet hero in HeroNet.ClientHeroes)
            {
                if (hero == null)
                {
                    continue;
                }

                HeroStatus status = hero.CurrentStatus;
                Vector3 position = hero.DisplayPosition;
                bool connected = false;
                string listKills = "N/A";
                string listDeaths = "N/A";
                string listHits = "N/A";
                foreach (PlayerInfo player in state.Players)
                {
                    if (player.SessionPlayerId == hero.SessionPlayerId)
                    {
                        connected = player.Connected;
                        break;
                    }
                }

                foreach (PlayerMatchStats statistics in state.Statistics)
                {
                    if (statistics.PlayerId == hero.SessionPlayerId)
                    {
                        listKills = statistics.Kills.ToString(CultureInfo.InvariantCulture);
                        listDeaths = statistics.Deaths.ToString(CultureInfo.InvariantCulture);
                        listHits = statistics.HookHits.ToString(CultureInfo.InvariantCulture);
                        break;
                    }
                }

                _writer.WriteLine(FormattableString.Invariant(
                    $"{now - _started},{NetworkTime.time},{_role},{_scenario},{state.Summary.Phase},{state.Players.Count},{local.SessionPlayerId},{local.SessionEpoch},{hero.SessionPlayerId},{hero.Hp},{status.Gold},{status.HookLevel},{status.Kills},{status.Deaths},{status.HookHits},{position.x},{position.z},{_attempts},{_disconnected},{restored},{Application.buildGUID},{connected},{listKills},{listDeaths},{listHits}"));
            }

            _writer.Flush();
        }

        private void Finish(int exitCode)
        {
            if (_session != null && _manager != null)
            {
                RecordConnection(Time.realtimeSinceStartupAsDouble);
            }

            _manager?.GetComponent<NetworkStatsRecorder>()?.StopCapture();
            DisposeObservers();
            _eventWriter?.Dispose();
            _writer?.Dispose();
            _connectionWriter?.Dispose();
            _writer = null;
            enabled = false;
            Application.Quit(exitCode);
        }

        private void OnDestroy()
        {
            DisposeObservers();
            _eventWriter?.Dispose();
            _writer?.Dispose();
            _connectionWriter?.Dispose();
        }
    }
}
