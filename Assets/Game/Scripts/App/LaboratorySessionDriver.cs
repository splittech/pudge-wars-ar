using System;
using System.Globalization;
using System.IO;
using Game.Core.Economy;
using Game.Core.Match;
using Game.Net;
using Mirror;
using Unity.Mathematics;
using UnityEngine;
using VContainer;

namespace Game.App
{
    public sealed class LaboratorySessionDriver : MonoBehaviour
    {
        private NetworkSessionController _session;
        private PudgeNetworkManager _manager;
        private StreamWriter _writer;
        private string _role;
        private string _scenario;
        private double _started;
        private double _playingSince = double.NaN;
        private double _nextSample;
        private double _nextAction;
        private double _retryAt;
        private double _duration;
        private bool _readySent;
        private bool _disconnected;
        private bool _retried;
        private int _attempts;
        private uint _originalPlayer;
        private uint _originalEpoch;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Create()
        {
            if (!Debug.isDebugBuild || Array.IndexOf(Environment.GetCommandLineArgs(), "--lab-auto-role") < 0)
            {
                return;
            }

            var root = new GameObject("Laboratory session driver");
            DontDestroyOnLoad(root);
            root.AddComponent<LaboratorySessionDriver>();
        }

        private static string Option(string name, string fallback)
        {
            string[] arguments = Environment.GetCommandLineArgs();
            int index = Array.IndexOf(arguments, name);
            return index >= 0 && index + 1 < arguments.Length ? arguments[index + 1] : fallback;
        }

        private void Start()
        {
            _role = Option("--lab-auto-role", "client");
            _scenario = Option("--lab-auto-scenario", "movement");
            _duration = double.Parse(Option("--lab-auto-duration", "220"), CultureInfo.InvariantCulture);
            if ((_role != "host" && _role != "client")
                || (_scenario != "movement" && _scenario != "combat" && _scenario != "reconnect")
                || !double.IsFinite(_duration) || _duration < 10 || _duration > 900)
            {
                throw new ArgumentException("Invalid laboratory session arguments.");
            }

            string directory = Option("--lab-auto-output", Path.Combine(Application.persistentDataPath, "SessionReports"));
            Directory.CreateDirectory(directory);
            _writer = new StreamWriter(Path.Combine(directory, _role + "-state.csv"));
            _writer.WriteLine("realtime_s,network_time,role,scenario,phase,players,local_id,epoch,player_id,hp,gold,hook_level,kills,deaths,hits,x,y,throw_attempts,reconnect_requested,reconnect_verified,build_guid");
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
            if (_scenario == "reconnect" && _disconnected && !_retried && now >= _retryAt && _session.CanRetry)
            {
                _session.RetryConnection();
                _retried = true;
            }

            if (local == null || state == null)
            {
                return;
            }

            if (!_readySent && state.Summary.Phase == MatchPhase.Lobby)
            {
                local.SetReady(true);
                _readySent = true;
            }

            if (_role == "host" && state.Players.Count == 2 && state.CanStart)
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
                if (now - _playingSince >= _duration)
                {
                    bool restored = _scenario != "reconnect" || _role == "host"
                        || (_retried && local.SessionPlayerId == _originalPlayer && local.SessionEpoch > _originalEpoch);
                    Sample(local, state, now);
                    Finish(restored ? 0 : 3);
                    return;
                }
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
                transport.Port = ushort.Parse(Option("--lab-auto-port", "7777"), CultureInfo.InvariantCulture);
            }
            else
            {
                throw new InvalidOperationException("The laboratory requires a configurable transport port.");
            }
            _session.SetNickname(_role == "host" ? "LabHost" : "LabClient");
            _session.SetGameMode(GameMode.TeamDuel);
            if (_role == "host")
            {
                _session.CreateGame();
            }
            else
            {
                _session.Connect("127.0.0.1");
            }
        }

        private void AdvanceScenario(HeroNet local, double now)
        {
            double elapsed = now - _playingSince;
            if (_scenario == "reconnect" && _role == "client" && !_disconnected && elapsed >= 15)
            {
                _disconnected = true;
                _retryAt = now + 10;
                NetworkClient.connection.Disconnect();
                return;
            }

            if (_scenario != "combat" || now < _nextAction)
            {
                return;
            }

            _nextAction = now + 2.2;
            if (_role == "host")
            {
                local.MoveTo(new float2(-4, (float)Math.Sin(elapsed * 0.6) * 4));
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

            if (local.CurrentStatus.Gold >= 100 && local.CurrentStatus.HookLevel < 4)
            {
                local.BuyUpgrade(UpgradeId.Hook);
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
                _writer.WriteLine(FormattableString.Invariant(
                    $"{now - _started},{NetworkTime.time},{_role},{_scenario},{state.Summary.Phase},{state.Players.Count},{local.SessionPlayerId},{local.SessionEpoch},{hero.SessionPlayerId},{hero.Hp},{status.Gold},{status.HookLevel},{status.Kills},{status.Deaths},{status.HookHits},{position.x},{position.z},{_attempts},{_disconnected},{restored},{Application.buildGUID}"));
            }

            _writer.Flush();
        }

        private void Finish(int exitCode)
        {
            _manager?.GetComponent<NetworkStatsRecorder>()?.StopCapture();
            _writer?.Dispose();
            _writer = null;
            enabled = false;
            Application.Quit(exitCode);
        }

        private void OnDestroy()
        {
            _writer?.Dispose();
        }
    }
}
