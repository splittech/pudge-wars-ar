using System;
using Game.Core.Configs;
using Game.Net;
using Game.Core.Match;
using NSubstitute;
using Mirror;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using VContainer;

namespace Game.Tests.EditMode
{
    public sealed class NetworkPrefabFactoryTests
    {
        private sealed class CapturedConnection : NetworkConnectionToClient
        {
            public readonly System.Collections.Generic.List<byte[]> Packets = new();
            public CapturedConnection(int id) : base(id) { }
            protected override void SendToTransport(ArraySegment<byte> segment, int channelId = Channels.Reliable)
            {
                var packet = new byte[segment.Count];
                Array.Copy(segment.Array, segment.Offset, packet, 0, segment.Count);
                Packets.Add(packet);
            }
            protected override void UpdatePing()
            {
            }
            public void Flush() => typeof(NetworkConnection).GetMethod("Update",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(this, null);
        }
        private GameObject _managerRoot;
        private GameObject _arenaRoot;
        private ArenaConfig _arenaConfig;
        private MatchConfig _matchConfig;
        private HeroConfig _heroConfig;
        private HookConfig _hookConfig;
        private IObjectResolver _resolver;
        private NetworkPrefabList _catalog;
        private NetworkPrefabFactory _factory;
        private MatchSimulation _simulation;
        private ServerPlayerCommands _commands;
        private MatchStateSink _sink;
        private ReconnectRegistry _reconnect;
        private bool _serverStarted;
        private Transport _previousTransport;
        private bool _previousListen;
        private Action<NetworkWriter, PlayerInfo> _previousPlayerWriter;
        private Func<NetworkReader, PlayerInfo> _previousPlayerReader;

        [SetUp]
        public void SetUp()
        {
            // EditMode does not run Mirror's runtime writer registration.
            _previousPlayerWriter = Writer<PlayerInfo>.write;
            _previousPlayerReader = Reader<PlayerInfo>.read;
            Writer<PlayerInfo>.write = SessionSerialization.WritePlayerInfo;
            Reader<PlayerInfo>.read = SessionSerialization.ReadPlayerInfo;
            _arenaConfig = ScriptableObject.CreateInstance<ArenaConfig>();
            _matchConfig = ScriptableObject.CreateInstance<MatchConfig>();
            _heroConfig = ScriptableObject.CreateInstance<HeroConfig>();
            _hookConfig = ScriptableObject.CreateInstance<HookConfig>();
            _simulation = Setup.MatchSimulation(System.Array.Empty<Game.Core.Hero.HeroState>(), arena: _arenaConfig.ToData());
            _commands = new ServerPlayerCommands(_simulation, _arenaConfig);
            _resolver = Setup.NetworkSpawnContainer(_arenaConfig, _matchConfig, _commands, _hookConfig, _heroConfig);
            _arenaRoot = new GameObject("Local arena");
            _arenaRoot.transform.SetPositionAndRotation(new Vector3(23, 7, -11), Quaternion.Euler(0, 65, 0));
            _arenaRoot.transform.localScale = Vector3.one * 0.05f;
            _catalog = AssetDatabase.LoadAssetAtPath<NetworkPrefabList>(
                "Assets/Game/Configs/Gameplay/Network Prefab List.asset");
            var loader = Setup.NetworkSceneLoader(out _, out _);
            var manager = Setup.NetworkManager(loader, out _managerRoot);
            _sink = new MatchStateSink();
            _reconnect = new ReconnectRegistry();
            _factory = new NetworkPrefabFactory(Setup.EditModeNetworkSpawnResolver(_resolver),
                _catalog, _arenaRoot.transform, manager,
                _simulation,
                _sink, _reconnect, _arenaConfig, _heroConfig, _commands);
            _factory.Initialize();
        }

        [TearDown]
        public void TearDown()
        {
            if (_serverStarted)
            {
                NetworkServer.Shutdown();
                NetworkServer.listen = _previousListen;
                Transport.active = _previousTransport;
                _serverStarted = false;
            }
            _factory.Dispose();
            UnityEngine.Object.DestroyImmediate(_arenaRoot);
            UnityEngine.Object.DestroyImmediate(_managerRoot);
            _resolver.Dispose();
            UnityEngine.Object.DestroyImmediate(_arenaConfig);
            UnityEngine.Object.DestroyImmediate(_matchConfig);
            UnityEngine.Object.DestroyImmediate(_heroConfig);
            UnityEngine.Object.DestroyImmediate(_hookConfig);
            Writer<PlayerInfo>.write = _previousPlayerWriter;
            Reader<PlayerInfo>.read = _previousPlayerReader;
        }

        [Test]
        public void Disconnect_WithRetainedFactory_PreservesGameplayUntilExplicitExit()
        {
            var manager = _managerRoot.GetComponent<PudgeNetworkManager>();
            manager.OnStopClient();
            Assert.That(manager.IsRecoveringSession, Is.True);
            Assert.That(manager.IsChangingScene, Is.False);
            _factory.RegisterClientPrefabs();
            manager.ExitRecovery();
            Assert.That(manager.IsRecoveringSession, Is.False);
        }

        private NetworkConnectionToClient StartTestServer()
        {
            _previousTransport = Transport.active;
            _previousListen = NetworkServer.listen;
            _serverStarted = true;
            Transport.active = _managerRoot.GetComponent<Transport>();
            // EditMode does not invoke Awake on the inactive test root. Initialize KCP without opening sockets.
            typeof(kcp2k.KcpTransport).GetMethod("Awake",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                .Invoke(Transport.active, null);
            NetworkServer.listen = false;
            NetworkServer.Listen(4);
            return AuthenticatedConnection(1);
        }

        private NetworkConnectionToClient AuthenticatedConnection(int connectionId)
        {
            var manager = _managerRoot.GetComponent<PudgeNetworkManager>();
            var code = manager.Roster.TryJoin(new AuthRequest
            {
                ProtocolVersion = Game.Core.NetworkProtocol.ProtocolVersion,
                Nickname = "Player" + connectionId
            }, out SessionPlayer player);
            if (code != AuthCode.Accepted)
            {
                throw new InvalidOperationException("Test handshake failed.");
            }

            return new CapturedConnection(connectionId)
            {
                isAuthenticated = true,
                isReady = true,
                authenticationData = player
            };
        }

        [Test]
        public void IsViewAvailable_DestroyedHero_ReturnsFalseWithoutAccessingTransform()
        {
            // Arrange.
            var connection = StartTestServer();
            var hero = _factory.SpawnPlayer(connection);
            UnityEngine.Object.DestroyImmediate(hero.gameObject);
            // Act.
            bool available = hero.IsViewAvailable;
            // Assert.
            Assert.That(available, Is.False);
        }

        [Test]
        public void Reconnect_UpgradedHero_PreservesEconomyAndMatchPhase()
        {
            // Arrange.
            var original = StartTestServer();
            _simulation.ConfigureRules(Setup.MatchConfig(), new EconomyConfigData(150, 50, 10, 1000, new[] { 100, 200, 300, 400 }));
            var hero = _factory.SpawnPlayer(original);
            _factory.SpawnPlayer(AuthenticatedConnection(2));
            var admission = (SessionPlayer)original.authenticationData;
            string token = (string)typeof(SessionPlayer).GetProperty("Token",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(admission);
            var manager = _managerRoot.GetComponent<PudgeNetworkManager>();
            _simulation.Rules.Begin(NetworkTime.time, true, true, 1, 1);
            _simulation.Rules.ArenaPlaced(NetworkTime.time);
            _simulation.Step(Setup.TickDeltaTime, _simulation.Rules.CountdownEnd);
            _simulation.TryBuyUpgrade(hero.SessionPlayerId, Game.Core.Economy.UpgradeId.Hook, out _);
            manager.OnServerDisconnect(original);
            _simulation.Step(Setup.TickDeltaTime);

            // Act.
            var result = manager.Roster.TryJoin(new AuthRequest
            {
                ProtocolVersion = Game.Core.NetworkProtocol.ProtocolVersion,
                Nickname = admission.Info.Nickname,
                ReconnectToken = token
            }, out var restored);
            var connection = new CapturedConnection(3) { isAuthenticated = true, isReady = true, authenticationData = restored };
            var sameHero = _factory.SpawnPlayer(connection);
            _sink.Apply(_simulation);

            // Assert.
            Assert.That(result, Is.EqualTo(AuthCode.Accepted));
            Assert.That(sameHero, Is.SameAs(hero));
            Assert.That(hero.CurrentStatus.Gold, Is.EqualTo(900));
            Assert.That(hero.CurrentStatus.HookLevel, Is.EqualTo(1));
            Assert.That(hero.CurrentStatus.Range, Is.EqualTo(13.5f));
            Assert.That(_simulation.Rules.Phase, Is.EqualTo(MatchPhase.Playing));
            Assert.That(_simulation.HeroCount, Is.EqualTo(2));
        }

        [Test]
        public void Advance_ReservedTeam_WinsOnlyAfterReservationExpires()
        {
            // Arrange.
            var first = StartTestServer();
            _simulation.ConfigureRules(Setup.MatchConfig(), new EconomyConfigData(150, 50, 10, 0, new[] { 100, 200, 300, 400 }));
            _factory.SpawnPlayer(first);
            var second = AuthenticatedConnection(2);
            _factory.SpawnPlayer(second);
            _simulation.Rules.Begin(NetworkTime.time, true, true, 1, 1);
            _simulation.Rules.ArenaPlaced(NetworkTime.time);
            _simulation.Step(Setup.TickDeltaTime, _simulation.Rules.CountdownEnd);
            _managerRoot.GetComponent<PudgeNetworkManager>().OnServerDisconnect(second);
            _simulation.Step(Setup.TickDeltaTime);
            Assert.That(_simulation.Rules.Phase, Is.EqualTo(MatchPhase.Playing));

            // Act.
            new ServerTickRunner(_simulation, _sink, _factory, _commands)
                .Advance(ServerTickRunner.StepDelta, NetworkTime.time + 31, true);

            // Assert.
            Assert.That(_simulation.Rules.Phase, Is.EqualTo(MatchPhase.Results));
            Assert.That(_simulation.Rules.Winner, Is.EqualTo(MatchWinner.A));
        }

        [TestCase(ActionKind.Throw)]
        [TestCase(ActionKind.BuyUpgrade)]
        public void Command_RejectedAction_SendsRpcOnlyToInitiator(ActionKind kind)
        {
            // Arrange.
            var initiator = (CapturedConnection)StartTestServer();
            HeroNet hero = _factory.SpawnPlayer(initiator);
            var other = (CapturedConnection)AuthenticatedConnection(2);
            _factory.SpawnPlayer(other);
            initiator.Flush();
            other.Flush();
            initiator.Packets.Clear();
            other.Packets.Clear();
            string prefix = kind == ActionKind.Throw ? "UserCode_CmdThrowHook" : "UserCode_CmdBuyUpgrade";
            var method = Array.Find(typeof(HeroNet).GetMethods(System.Reflection.BindingFlags.Instance
                | System.Reflection.BindingFlags.NonPublic), value => value.Name.StartsWith(prefix, StringComparison.Ordinal));
            Assert.That(method, Is.Not.Null);
            if (kind == ActionKind.Throw)
            {
                UnityEngine.TestTools.LogAssert.Expect(LogType.Warning,
                    new System.Text.RegularExpressions.Regex("Throw rejected for player"));
            }

            object input = kind == ActionKind.Throw ? (object)Vector2.zero : Game.Core.Economy.UpgradeId.Hook;

            // Act.
            object[] arguments = { input, 1u, hero.SessionEpoch, initiator };
            if (kind == ActionKind.Throw)
            {
                arguments = new object[] { input, 1u, hero.SessionEpoch, 1u, initiator };
            }

            method.Invoke(hero, arguments);
            initiator.Flush();
            other.Flush();

            // Assert.
            Assert.That(initiator.Packets.Count, Is.EqualTo(1));
            Assert.That(other.Packets, Is.Empty);
            var unbatcher = new Unbatcher();
            unbatcher.AddBatch(new ArraySegment<byte>(initiator.Packets[0]));
            Assert.That(unbatcher.GetNextMessage(out var message, out _), Is.True);
            using var reader = NetworkReaderPool.Get(message);
            Assert.That(reader.ReadUShort(), Is.EqualTo(NetworkMessageId<RpcMessage>.Id));
        }

        [Test]
        public void SpawnPlayer_WithoutHandshakeIdentity_RejectsBeforeCreatingHero()
        {
            // Arrange.
            StartTestServer();
            var forged = new NetworkConnectionToClient(9) { isAuthenticated = true, isReady = true };
            // Act and Assert.
            Assert.That(() => _factory.SpawnPlayer(forged), Throws.TypeOf<InvalidOperationException>());
            Assert.That(_simulation.HeroCount, Is.Zero);
        }

        [Test]
        public void Reconnect_ReservedHero_PreservesSimulationAndRejectsOldDisconnect()
        {
            // Arrange.
            var original = StartTestServer();
            var hero = _factory.SpawnPlayer(original);
            var admission = (SessionPlayer)original.authenticationData;
            string token = (string)typeof(SessionPlayer).GetProperty("Token",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(admission);
            uint netId = hero.netId;
            double now = NetworkTime.time;
            var manager = _managerRoot.GetComponent<PudgeNetworkManager>();
            _commands.TryThrow(hero.SessionPlayerId, new Unity.Mathematics.float2(1, 0), now, true, out _);
            var runner = new ServerTickRunner(_simulation, _sink, _factory, _commands);
            runner.Advance(ServerTickRunner.StepDelta, now + ServerTickRunner.StepDelta, true);
            manager.OnServerDisconnect(original);
            runner.Advance(ServerTickRunner.StepDelta, now + 2 * ServerTickRunner.StepDelta, true);
            var expected = _simulation.GetHero(0);
            var hook = _simulation.GetHook(0);

            // Act.
            var code = manager.Roster.TryJoin(new AuthRequest
            {
                ProtocolVersion = Game.Core.NetworkProtocol.ProtocolVersion,
                Nickname = admission.Info.Nickname,
                ReconnectToken = token
            }, out var restored);
            var replacement = new CapturedConnection(2)
            {
                isAuthenticated = true,
                isReady = true,
                authenticationData = restored
            };
            var sameHero = _factory.SpawnPlayer(replacement);
            manager.OnServerDisconnect(original);

            // Assert.
            Assert.That(code, Is.EqualTo(AuthCode.Accepted));
            Assert.That(sameHero, Is.SameAs(hero));
            Assert.That(hero.netId, Is.EqualTo(netId));
            Assert.That(hero.SessionEpoch, Is.EqualTo(2));
            Assert.That(replacement.identity, Is.SameAs(hero.netIdentity));
            Assert.That(_reconnect.Count, Is.Zero);
            Assert.That(_simulation.HeroCount, Is.EqualTo(1));
            Assert.That(_simulation.GetHero(0).Pos, Is.EqualTo(expected.Pos));
            Assert.That(_simulation.GetHero(0).Hp, Is.EqualTo(expected.Hp));
            Assert.That(_simulation.GetHook(0).Phase, Is.EqualTo(hook.Phase));
            Assert.That(_simulation.GetHook(0).StartTime, Is.EqualTo(hook.StartTime));
            Assert.That(manager.Roster.Players[0].Connected, Is.True);
        }

        [Test]
        public void Roster_DisconnectAndExpiry_UpdatesSynchronizedPlayerList()
        {
            // Arrange.
            var connection = StartTestServer();
            _factory.EnsureMatchState();
            HeroNet hero = _factory.SpawnPlayer(connection);
            var match = _arenaRoot.GetComponentInChildren<MatchStateNet>();
            var manager = _managerRoot.GetComponent<PudgeNetworkManager>();
            // Act.
            manager.OnServerDisconnect(connection);
            // Assert.
            Assert.That(match.Players.Count, Is.EqualTo(1));
            Assert.That(match.Players[0].SessionPlayerId, Is.EqualTo(hero.SessionPlayerId));
            Assert.That(match.Players[0].Connected, Is.False);
            // Act.
            new ServerTickRunner(_simulation, _sink, _factory, _commands)
                .Advance(ServerTickRunner.StepDelta, NetworkTime.time + 31, true);
            // Assert.
            Assert.That(match.Players, Is.Empty);
            Assert.That(manager.Roster.Players, Is.Empty);
        }

        [Test]
        public void AutoFill_RemovedBotStaysRemoved_AndLateHumanReadinessStartsPlacement()
        {
            var manager = _managerRoot.GetComponent<PudgeNetworkManager>();
            Assert.That(manager.ConfigureHostedGameMode(GameMode.RoomFreeForAll), Is.True);
            NetworkConnectionToClient connection = StartTestServer();
            _simulation.ConfigureRules(
                Setup.MatchConfig(),
                new EconomyConfigData(150, 50, 10, 0, new[] { 100 }));
            _factory.EnsureMatchState();
            HeroNet human = _factory.SpawnPlayer(connection);
            var match = _arenaRoot.GetComponentInChildren<MatchStateNet>();
            const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance
                | System.Reflection.BindingFlags.NonPublic;
            var toggle = typeof(MatchStateNet).GetMethod("ToggleAutoFill", flags);
            var advance = typeof(MatchStateNet).GetMethod("AdvanceAutoFill", flags);
            var lobby = typeof(MatchStateNet).GetMethod("LobbyAction", flags);

            toggle.Invoke(match, new object[] { true });
            advance.Invoke(match, new object[] { 10.0 });
            advance.Invoke(match, new object[] { 40.0 });
            Assert.That(match.Players.Count, Is.EqualTo(4));
            Assert.That(_simulation.Rules.Phase, Is.EqualTo(MatchPhase.Lobby));

            Assert.That(lobby.Invoke(
                match,
                new object[] { human.SessionPlayerId, (byte)7, Team.A, false, true }), Is.True);
            advance.Invoke(match, new object[] { 41.0 });
            Assert.That(match.Players.Count, Is.EqualTo(3));
            Assert.That(_simulation.HeroCount, Is.EqualTo(3));

            manager.Roster.SetReady(human.SessionPlayerId, true);
            advance.Invoke(match, new object[] { 42.0 });
            Assert.That(_simulation.Rules.Phase, Is.EqualTo(MatchPhase.Placement));
            Assert.That(match.Players.Count, Is.EqualTo(3));
        }

        [Test]
        public void RoomBots_HostOnlySpawnAndHumanPlacement_StartSoloMatch()
        {
            var manager = _managerRoot.GetComponent<PudgeNetworkManager>();
            Assert.That(manager.ConfigureHostedGameMode(GameMode.RoomFreeForAll), Is.True);
            NetworkConnectionToClient connection = StartTestServer();
            _simulation.ConfigureRules(
                Setup.MatchConfig(),
                new EconomyConfigData(150, 50, 10, 0, new[] { 100 }));
            _factory.EnsureMatchState();
            HeroNet human = _factory.SpawnPlayer(connection);
            var match = _arenaRoot.GetComponentInChildren<MatchStateNet>();
            const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance
                | System.Reflection.BindingFlags.NonPublic;
            var lobby = typeof(MatchStateNet).GetMethod("LobbyAction", flags);
            Assert.That(lobby.Invoke(match, new object[] { human.SessionPlayerId, (byte)6, Team.A, false, false }), Is.False);
            Assert.That(lobby.Invoke(match, new object[] { human.SessionPlayerId, (byte)6, Team.A, false, true }), Is.True);
            Assert.That(match.Players.Count, Is.EqualTo(2));
            Assert.That(match.Players[1].IsBot, Is.True);
            Assert.That(match.Players[1].Ready, Is.True);
            Assert.That(_simulation.HeroCount, Is.EqualTo(2));
            Assert.That(lobby.Invoke(match, new object[] { human.SessionPlayerId, (byte)7, Team.A, false, true }), Is.True);
            Assert.That(_simulation.HeroCount, Is.EqualTo(1));
            Assert.That(lobby.Invoke(match, new object[] { human.SessionPlayerId, (byte)6, Team.A, false, true }), Is.True);
            manager.Roster.SetReady(human.SessionPlayerId, true);
            Assert.That(match.CanStart, Is.True);
            Assert.That(lobby.Invoke(match, new object[] { human.SessionPlayerId, (byte)2, Team.A, false, true }), Is.True);
            Assert.That(lobby.Invoke(match, new object[] { human.SessionPlayerId, (byte)6, Team.A, false, true }), Is.False);
            byte[] payload = Game.Core.Geometry.RoomArenaCodec.Encode(
                new Game.Core.Geometry.RoomArena(RoomArenaTests.Rectangle(-10, -8, 10, 8)));
            var submit = typeof(MatchStateNet).GetMethod("SubmitRoom", flags);
            Assert.That(submit.Invoke(match, new object[] { payload, true, null }), Is.True);
            var confirm = typeof(MatchStateNet).GetMethod("ConfirmRoom", flags);
            Assert.That(confirm.Invoke(match, new object[] { human.SessionPlayerId, match.RoomRevision }), Is.True);
            Assert.That(_simulation.Rules.Phase, Is.EqualTo(MatchPhase.Countdown));
        }
        [Test]
        public void RoomMap_HostOnlyAndRevisionGate_PreventPrematureCountdown()
        {
            var manager = _managerRoot.GetComponent<PudgeNetworkManager>();
            Assert.That(manager.ConfigureHostedGameMode(GameMode.RoomFreeForAll), Is.True);
            NetworkConnectionToClient connection = StartTestServer();
            _simulation.ConfigureRules(Setup.MatchConfig(), new EconomyConfigData(150, 50, 10, 0, new[] { 100 }));
            _factory.EnsureMatchState();
            HeroNet first = _factory.SpawnPlayer(connection);
            HeroNet second = _factory.SpawnPlayer(AuthenticatedConnection(2));
            var match = _arenaRoot.GetComponentInChildren<MatchStateNet>();
            const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            Assert.That(match.IsRoom, Is.True);
            Assert.That(_simulation.Rules.Mode, Is.EqualTo(GameMode.RoomFreeForAll));
            Assert.That(manager.ConfigureHostedGameMode(GameMode.TeamDuel), Is.False);
            manager.Roster.SetReady(first.SessionPlayerId, true);
            manager.Roster.SetReady(second.SessionPlayerId, true);
            var lobbyMethod = typeof(MatchStateNet).GetMethod("LobbyAction", flags);
            Assert.That(lobbyMethod.Invoke(match, new object[] { first.SessionPlayerId, (byte)2, Team.A, false, true }), Is.True);
            Assert.That(_simulation.Rules.Phase, Is.EqualTo(MatchPhase.Placement));
            var submitMethod = typeof(MatchStateNet).GetMethod("SubmitRoom", flags);
            byte[] payload = Game.Core.Geometry.RoomArenaCodec.Encode(new Game.Core.Geometry.RoomArena(RoomArenaTests.Rectangle(-10, -8, 10, 8)));
            Assert.That(submitMethod.Invoke(match, new object[] { payload, false, null }), Is.False);
            Assert.That(submitMethod.Invoke(match, new object[] { new byte[] { 1, 255 }, true, null }), Is.False);
            Assert.That(submitMethod.Invoke(match, new object[] { payload, true, null }), Is.True);
            Assert.That(submitMethod.Invoke(match, new object[] { payload, true, null }), Is.False);
            var copy = _factory.SpawnClient(new SpawnMessage
            {
                assetId = _catalog.MatchState.GetComponent<NetworkIdentity>().assetId,
                rotation = Quaternion.identity,
                scale = Vector3.one
            }).GetComponent<MatchStateNet>();
            // EditMode skips Mirror's runtime registration; statistics are covered by their own tests.
            match.Statistics.Clear();
            var writer = new NetworkWriter();
            match.OnSerialize(writer, true);
            copy.OnDeserialize(new NetworkReader(writer.ToArray()), true);
            Assert.That(copy.IsRoom, Is.True);
            Assert.That(copy.RoomRevision, Is.EqualTo(match.RoomRevision));
            Assert.That(copy.Room.GetPolygon(0), Is.EqualTo(match.Room.GetPolygon(0)));
            var confirmMethod = typeof(MatchStateNet).GetMethod("ConfirmRoom", flags);
            Assert.That(confirmMethod.Invoke(match, new object[] { first.SessionPlayerId, match.RoomRevision + 1 }), Is.False);
            Assert.That(confirmMethod.Invoke(match, new object[] { first.SessionPlayerId, match.RoomRevision }), Is.True);
            Assert.That(_simulation.Rules.Phase, Is.EqualTo(MatchPhase.Placement));
            Assert.That(confirmMethod.Invoke(match, new object[] { second.SessionPlayerId, match.RoomRevision }), Is.True);
            Assert.That(_simulation.Rules.Phase, Is.EqualTo(MatchPhase.Countdown));
            Assert.Throws<InvalidOperationException>(() => _factory.SpawnPlayer(AuthenticatedConnection(3)));
        }
        [Test]
        public void Apply_ConfirmedThrow_CopiesRequestCorrelationToHookSnapshot()
        {
            // Arrange.
            NetworkConnectionToClient connection = StartTestServer();
            HeroNet hero = _factory.SpawnPlayer(connection);
            _commands.TryThrow(hero.SessionPlayerId, new Unity.Mathematics.float2(1, 0),
                100, true, 17, hero.SessionEpoch, out _);
            var runner = new ServerTickRunner(_simulation, _sink, _factory, _commands);

            // Act.
            runner.Advance(ServerTickRunner.StepDelta, 100, true);

            // Assert.
            Assert.That(hero.HookState.RequestId, Is.EqualTo(17));
            Assert.That(hero.HookState.SessionEpoch, Is.EqualTo(hero.SessionEpoch));
            Assert.That(hero.HookState.Phase, Is.EqualTo(Game.Core.Hook.HookPhase.Extending));
        }

        [Test]
        public void Apply_HookHitsHero_ExportsNetworkTargetAndReactiveDamage()
        {
            // Arrange.
            NetworkConnectionToClient connection = StartTestServer();
            _factory.EnsureMatchState();
            HeroNet owner = _factory.SpawnPlayer(connection);
            HeroNet target = _factory.SpawnPlayer(AuthenticatedConnection(2));
            _commands.TryMove(owner.SessionPlayerId, new Unity.Mathematics.float2(-3, -4), 100, true, out _);
            _commands.TryMove(target.SessionPlayerId, new Unity.Mathematics.float2(3, -4), 100, true, out _);
            var runner = new ServerTickRunner(_simulation, _sink, _factory, _commands);
            for (int i = 0; i < 60; i++)
            {
                runner.Advance(ServerTickRunner.StepDelta, 100 + (i + 1) * (double)ServerTickRunner.StepDelta, true);
            }

            // Act.
            _commands.TryThrow(owner.SessionPlayerId, new Unity.Mathematics.float2(1, 0), 103, true, out _);
            for (int i = 0; i < 30 && owner.HookState.Phase != Game.Core.Hook.HookPhase.Pulling; i++)
            {
                runner.Advance(ServerTickRunner.StepDelta, 103 + (i + 1) * (double)ServerTickRunner.StepDelta, true);
            }

            // Assert.
            Assert.That(owner.HookState.Phase, Is.EqualTo(Game.Core.Hook.HookPhase.Pulling));
            Assert.That(owner.HookState.TargetNetId, Is.EqualTo(target.netId));
            Assert.That(target.netId, Is.Not.EqualTo(target.SessionPlayerId));
            Assert.That(target.Health.CurrentValue, Is.EqualTo(825));
            Assert.That(target.Health.CurrentValue, Is.EqualTo(target.Hp));
        }

        [Test]
        public void HeroPrefab_NetworkTransform_UsesServerLocalPositionOnly()
        {
            // Arrange.
            NetworkBehaviour component = Array.Find(_catalog.Hero.GetComponents<NetworkBehaviour>(),
                value => value.GetType().Name == "NetworkTransformUnreliable");

            // Act.
            Assert.That(component, Is.Not.Null);
            var settings = new SerializedObject(component);

            // Assert.
            Assert.That(settings.FindProperty("coordinateSpace").enumValueIndex, Is.Zero);
            Assert.That(component.syncDirection, Is.EqualTo(SyncDirection.ServerToClient));
            Assert.That(settings.FindProperty("syncPosition").boolValue, Is.True);
            Assert.That(settings.FindProperty("syncRotation").boolValue, Is.False);
            Assert.That(settings.FindProperty("syncScale").boolValue, Is.False);
            Assert.That(settings.FindProperty("target").objectReferenceValue,
                Is.SameAs(_catalog.Hero.transform));
        }

        [Test]
        public void Apply_HookKeepsExtending_PreservesCompactSnapshotAndReactiveHp()
        {
            // Arrange.
            NetworkConnectionToClient connection = StartTestServer();
            HeroNet hero = _factory.SpawnPlayer(connection);
            _commands.TryThrow(hero.SessionPlayerId, new Unity.Mathematics.float2(1, 0), 100, true, out _);
            var runner = new ServerTickRunner(_simulation, _sink, _factory, _commands);
            runner.Advance(ServerTickRunner.StepDelta, 100, true);
            HookNetState first = hero.HookState;

            // Act.
            runner.Advance(ServerTickRunner.StepDelta, 100 + ServerTickRunner.StepDelta, true);

            // Assert.
            Assert.That(first.Phase, Is.EqualTo(Game.Core.Hook.HookPhase.Extending));
            Assert.That(hero.HookState, Is.EqualTo(first));
            Assert.That(hero.Health.CurrentValue, Is.EqualTo(hero.Hp));
            Assert.That(_simulation.GetHook(0).Length, Is.GreaterThan(0));
        }

        [Test]
        public void SpawnPlayer_ServerTick_RegistersAndProjectsArenaCoordinates()
        {
            // Arrange.
            NetworkConnectionToClient connection = StartTestServer();
            HeroNet hero = _factory.SpawnPlayer(connection);
            hero.transform.localPosition += Vector3.up * 0.75f;
            var target = _arenaConfig.ToData().TeamASpawnPoints[0];
            target.x += 1;
            _commands.TryMove(hero.SessionPlayerId, target, 100, true, out _);
            var runner = new ServerTickRunner(_simulation, _sink, _factory, _commands);

            // Act.
            runner.Advance(ServerTickRunner.StepDelta, 100, true);

            // Assert.
            Assert.That(_simulation.HeroCount, Is.EqualTo(1));
            Assert.That(hero.Hp, Is.EqualTo(_heroConfig.ToData().MaxHp));
            Assert.That(hero.Alive, Is.True);
            var position = _simulation.GetHero(0).Pos;
            Assert.That(hero.transform.localPosition, Is.EqualTo(new Vector3(position.x, 0.75f, position.y)));
            Assert.That(hero.transform.parent, Is.SameAs(_arenaRoot.transform));
        }

        [Test]
        public void OnServerDisconnect_DeadlineExpires_PreservesThenRemovesHeroAndReleasesSlot()
        {
            // Arrange.
            NetworkConnectionToClient connection = StartTestServer();
            HeroNet hero = _factory.SpawnPlayer(connection);
            uint playerId = hero.SessionPlayerId;
            var manager = _managerRoot.GetComponent<PudgeNetworkManager>();
            var runner = new ServerTickRunner(_simulation, _sink, _factory, _commands);

            // Act.
            manager.OnServerDisconnect(connection);

            // Assert.
            Assert.That(connection.identity, Is.Null);
            Assert.That(hero == null, Is.False);
            Assert.That(_simulation.HeroCount, Is.EqualTo(1));
            Assert.That(_reconnect.Count, Is.EqualTo(1));

            // Act.
            var secondConnection = AuthenticatedConnection(2);
            HeroNet second = _factory.SpawnPlayer(secondConnection);
            runner.Advance(ServerTickRunner.StepDelta, NetworkTime.time + 31, true);
            var thirdConnection = AuthenticatedConnection(3);
            HeroNet replacement = _factory.SpawnPlayer(thirdConnection);

            // Assert.
            Assert.That(second.Slot, Is.EqualTo(1));
            Assert.That(replacement.Slot, Is.Zero);
            Assert.That(replacement.SessionPlayerId, Is.Not.EqualTo(playerId));
            Assert.That(_reconnect.Count, Is.Zero);
            Assert.That(_simulation.TryGetHero(playerId, out _), Is.False);
            Assert.That(_simulation.HeroCount, Is.EqualTo(2));
        }

        [Test]
        public void Advance_ServerInactive_DoesNotStepOrPublish()
        {
            // Arrange.
            var sink = Substitute.For<IMatchStateSink>();
            var runner = new ServerTickRunner(_simulation, sink, _factory, _commands);

            // Act.
            int steps = runner.Advance(1, 100, false);

            // Assert.
            Assert.That(steps, Is.Zero);
            Assert.That(_simulation.Time, Is.Zero);
            sink.DidNotReceive().Apply(Arg.Any<MatchSimulation>());
        }

        [Test]
        public void Advance_LongFrame_PublishesFourStepsAndDropsBacklog()
        {
            // Arrange.
            var sink = Substitute.For<IMatchStateSink>();
            var runner = new ServerTickRunner(_simulation, sink, _factory, _commands);

            // Act.
            int steps = runner.Advance(1, 100, true);
            int nextSteps = runner.Advance(0, 100, true);

            // Assert.
            Assert.That(steps, Is.EqualTo(4));
            Assert.That(nextSteps, Is.Zero);
            Assert.That(_simulation.Time, Is.EqualTo(100).Within(0.000001));
            sink.Received(4).Apply(_simulation);
        }

        [Test]
        public void SpawnClient_HeroUnderTransformedArena_InjectsBeforeNetworkCallbackAndPreservesLocalPose()
        {
            // Arrange.
            var message = new SpawnMessage
            {
                assetId = _catalog.Hero.GetComponent<NetworkIdentity>().assetId,
                position = new Vector3(-8f, 0f, 4f),
                rotation = Quaternion.Euler(0, 30, 0),
                scale = Vector3.one
            };

            // Act.
            GameObject instance = _factory.SpawnClient(message);
            var hero = instance.GetComponent<HeroNet>();
            hero.OnStartClient();

            // Assert.
            Assert.That(hero.HasDependencies, Is.True);
            Assert.That(hero.ClientStartedAfterInjection, Is.True);
            Assert.That(instance.transform.parent, Is.SameAs(_arenaRoot.transform));
            Assert.That(instance.transform.localPosition, Is.EqualTo(message.position));
            Assert.That(Quaternion.Angle(instance.transform.localRotation, message.rotation), Is.LessThan(0.001f));
            Assert.That(instance.transform.localScale, Is.EqualTo(message.scale));
            Assert.That(Vector3.Distance(instance.transform.position,
                _arenaRoot.transform.TransformPoint(message.position)), Is.LessThan(0.001f));
        }

        [Test]
        public void SpawnClient_MatchState_InjectsBeforeNetworkCallback()
        {
            // Arrange.
            var message = new SpawnMessage
            {
                assetId = _catalog.MatchState.GetComponent<NetworkIdentity>().assetId,
                rotation = Quaternion.identity,
                scale = Vector3.one
            };

            // Act.
            var state = _factory.SpawnClient(message).GetComponent<MatchStateNet>();
            state.OnStartClient();

            // Assert.
            Assert.That(state.HasDependencies, Is.True);
            Assert.That(state.ClientStartedAfterInjection, Is.True);
            Assert.That(state.transform.parent, Is.SameAs(_arenaRoot.transform));
        }

        [Test]
        public void SpawnClient_UnknownAssetId_RejectsWithoutCreatingObject()
        {
            // Act and Assert.
            Assert.That(() => _factory.SpawnClient(new SpawnMessage { assetId = 0 }),
                Throws.TypeOf<ArgumentException>());
            Assert.That(_arenaRoot.transform.childCount, Is.Zero);
        }

        [Test]
        public void SpawnServer_NoActiveServer_RejectsWithoutCreatingObject()
        {
            // Act and Assert.
            Assert.That(() => _factory.SpawnServer(_catalog.MatchState.gameObject),
                Throws.TypeOf<InvalidOperationException>());
            Assert.That(_arenaRoot.transform.childCount, Is.Zero);
        }

        [Test]
        public void SpawnClient_FactoryDisposed_RejectsWithoutCreatingObject()
        {
            // Arrange.
            _factory.Dispose();
            var message = new SpawnMessage { assetId = _catalog.Hero.GetComponent<NetworkIdentity>().assetId };

            // Act and Assert.
            Assert.That(() => _factory.SpawnClient(message), Throws.TypeOf<ArgumentException>());
            Assert.That(_arenaRoot.transform.childCount, Is.Zero);
        }

        [Test]
        public void Validate_EmptyCatalog_RejectsMissingPrefabs()
        {
            // Arrange.
            var empty = ScriptableObject.CreateInstance<NetworkPrefabList>();
            try
            {
                // Act and Assert.
                Assert.That(() => empty.Validate(), Throws.TypeOf<InvalidOperationException>());
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(empty);
            }
        }

        [Test]
        public void OnStartClient_HeroCreatedWithoutDI_RejectsBeforeClientInitialization()
        {
            // Arrange.
            var instance = UnityEngine.Object.Instantiate(_catalog.Hero, _arenaRoot.transform, false);

            // Act and Assert.
            Assert.That(() => instance.OnStartClient(), Throws.TypeOf<InvalidOperationException>());
            Assert.That(instance.ClientStartedAfterInjection, Is.False);
        }
    }
}
