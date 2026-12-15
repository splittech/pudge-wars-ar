using System;
using System.Collections.Generic;
using Game.Core.Geometry;
using Mirror;
using UnityEngine;

namespace Game.Net
{
    public sealed class LoadTestNetworkManager : NetworkManager
    {
        public LoadTestSettings Settings { get; set; }
        public Transform ArenaRoot { get; set; }
        public GameObject TargetPrefab { get; set; }
        public ArenaInterestManagement Interest { get; private set; }
        public uint SimulationTicks { get; private set; }
        private readonly List<LoadTargetNet> _targets = new();
        private double _accumulator;
        private double _simulationTime;
        private double _nextPublish;
        public int Publications { get; private set; }
        public long DeliveredTargetSnapshots { get; internal set; }

        public override void ConfigureHeadlessFrameRate()
        {
            // Mirror otherwise couples benchmark frame pacing to the send rate.
            Application.targetFrameRate = 60;
        }

        public override void Awake()
        {
            maxConnections = 10;
            sendRate = Settings.SendRate;
            dontDestroyOnLoad = false;
            offlineScene = string.Empty;
            onlineScene = string.Empty;
            transport = GetComponent<kcp2k.KcpTransport>();
            if (transport == null)
            {
                transport = gameObject.AddComponent<kcp2k.KcpTransport>();
            }

            var admission = gameObject.AddComponent<LoadTestAuthenticator>();
            admission.Settings = Settings;
            authenticator = admission;
            Interest = gameObject.AddComponent<ArenaInterestManagement>();
            Interest.Mode = Settings.Mode;
            Interest.Radius = Settings.Radius;
            Interest.Interval = Settings.RebuildInterval;
            base.Awake();
        }

        public override void OnStartServer()
        {
            _accumulator = 0;
            _simulationTime = 0;
            _nextPublish = 0;
            Publications = 0;
            SimulationTicks = 0;
            for (int i = 0; i < Settings.Count; i++)
            {
                GameObject instance = Instantiate(TargetPrefab, ArenaRoot, false);
                var target = instance.GetComponent<LoadTargetNet>();
                target.Index = i;
                target.UseHalf = Settings.HalfPacking;
                Unity.Mathematics.float2 position = LoadTrajectory.Position(i, Settings.Seed, 0);
                target.SetServerPosition(new Vector2(position.x, position.y));
                _targets.Add(target);
                NetworkServer.Spawn(instance);
            }
        }

        public override void OnStopServer()
        {
            _targets.Clear();
            base.OnStopServer();
        }

        public override void OnStartClient()
        {
            NetworkClient.UnregisterPrefab(playerPrefab);
            NetworkClient.RegisterPrefab(TargetPrefab, SpawnTarget, Unspawn);
            NetworkClient.RegisterPrefab(playerPrefab, SpawnObserver, Unspawn);
        }

        private GameObject SpawnTarget(SpawnMessage message)
        {
            return Instantiate(TargetPrefab, ArenaRoot, false);
        }

        private GameObject SpawnObserver(SpawnMessage message)
        {
            return Instantiate(playerPrefab, ArenaRoot, false);
        }

        private void Unspawn(GameObject instance)
        {
            Destroy(instance);
        }

        public override void OnServerAddPlayer(NetworkConnectionToClient connection)
        {
            GameObject player = Instantiate(playerPrefab, ArenaRoot, false);
            NetworkServer.AddPlayerForConnection(connection, player);
        }

        public override void Update()
        {
            base.Update();
            if (!NetworkServer.active)
            {
                return;
            }

            const double delta = 1.0 / 30;
            _accumulator += Time.unscaledDeltaTime;
            int steps = (int)Math.Min(4, Math.Floor(_accumulator / delta));
            for (int i = 0; i < steps; i++)
            {
                _simulationTime += delta;
                SimulationTicks++;
                foreach (LoadTargetNet target in _targets)
                {
                    Unity.Mathematics.float2 position = LoadTrajectory.Position(target.Index, Settings.Seed, _simulationTime);
                    target.SetServerPosition(new Vector2(position.x, position.y));
                }

                foreach (NetworkConnectionToClient connection in NetworkServer.connections.Values)
                {
                    if (connection.identity != null && connection.identity.TryGetComponent(out LoadObserverNet observer))
                    {
                        observer.StepServer((float)delta);
                    }
                }
            }

            if (steps > 0)
            {
                _accumulator %= delta;
            }

            if (NetworkTime.time >= _nextPublish)
            {
                double interval = 1.0 / Settings.SendRate;
                if (_nextPublish == 0)
                {
                    _nextPublish = NetworkTime.time + interval;
                }
                else
                {
                    _nextPublish = Math.Max(_nextPublish + interval, NetworkTime.time - interval);
                }
                Publications++;
                foreach (LoadTargetNet target in _targets)
                {
                    target.Publish();
                }
            }
        }
    }
}
