using Game.Core;
using Game.Core.Geometry;
using Game.Net;
using Mirror;
using NUnit.Framework;
using Unity.Mathematics;

namespace Game.Tests.EditMode
{
    public sealed class RoomBotTests
    {
        [Test]
        public void Brain_ServerCommandsAndSimulation_ProduceKillAndStopAtResults()
        {
            var simulation = new Game.Core.Match.MatchSimulation(
                Setup.Arena(),
                new Game.Core.Configs.HeroConfigData(100, 3.2f, 0.5f, 4),
                Setup.HookConfig(),
                new[] { Setup.Hero(hp: 100), Setup.Hero(id: 2, hp: 100) });
            simulation.ConfigureRules(
                Setup.MatchConfig(1),
                new Game.Core.Configs.EconomyConfigData(150, 50, 10, 0, new[] { 100 }));
            simulation.Rules.SetMode(Game.Core.Match.GameMode.RoomFreeForAll);
            simulation.Rules.Begin(0, true, true, 2, 0);
            var brain = new Game.Core.Bots.BotBrain();
            Assert.That(brain.Decide(simulation, 2, out _, out _), Is.False);
            Assert.That(simulation.TrySetRoom(new RoomArena(RoomArenaTests.Rectangle(-10, -8, 10, 8))), Is.True);
            simulation.Rules.ArenaPlaced(0);
            simulation.Step(1f / 30, 3);
            var commands = new ServerPlayerCommands(simulation, Setup.Arena());
            for (int i = 0; i < 900 && simulation.CanPlay; i++)
            {
                if (i % 6 == 0 && brain.Decide(simulation, 2, out float2 move, out float2 aim))
                {
                    commands.TryMove(2, move, simulation.Time, true, out _);
                    if (math.lengthsq(aim) > 0)
                    {
                        commands.TryThrow(2, aim, simulation.Time, true, out _);
                    }
                }

                commands.Flush(simulation.Time);
                simulation.Step(1f / 30);
                commands.CompleteStep();
            }

            Assert.That(simulation.GetHero(1).Kills, Is.EqualTo(1));
            Assert.That(brain.Decide(simulation, 2, out _, out _), Is.False);
        }
        [Test]
        public void Navigation_TraversesFurnitureDetourWithoutCrossingEdges()
        {
            var room = new RoomArena(
                RoomArenaTests.Rectangle(-10, -8, 10, 8),
                RoomArenaTests.Rectangle(-1, -3, 1, 3));
            var navigation = new RoomNavigation(room, 0.5f);
            var position = new float2(-5, 0);
            var goal = new float2(5, 0);
            for (int step = 0; step < 200 && math.distance(position, goal) > 0.01f; step++)
            {
                Assert.That(navigation.TryNext(position, goal, out float2 next), Is.True);
                Assert.That(room.Sweep(position, next, 0.5f), Is.EqualTo(1));
                Assert.That(room.Contains(next, 0.5f), Is.True);
                position = next;
            }

            Assert.That(math.distance(position, goal), Is.LessThan(0.01f));
        }

        [Test]
        public void Navigation_ImpassableGap_ReturnsFalse()
        {
            var room = new RoomArena(
                RoomArenaTests.Rectangle(-10, -8, 10, 8),
                RoomArenaTests.Rectangle(-1, -7.9f, 1, 7.9f));
            var navigation = new RoomNavigation(room, 0.5f);
            Assert.That(navigation.TryNext(new float2(-5, 0), new float2(5, 0), out _), Is.False);
            Assert.That(navigation.TryNext(new float2(-5, 0), float2.zero, out _), Is.False);
        }

        [Test]
        public void Roster_BotsShareCapacityWithHumansAndStayReady()
        {
            var roster = new SessionRoster();
            Assert.That(roster.TryJoin(new AuthRequest
            {
                ProtocolVersion = NetworkProtocol.ProtocolVersion,
                Nickname = "Human"
            }, out SessionPlayer human), Is.EqualTo(AuthCode.Accepted));
            roster.MarkSpawned(human);
            for (int i = 0; i < 3; i++)
            {
                SessionPlayer bot = roster.AddBot();
                Assert.That(bot, Is.Not.Null);
                Assert.That(bot.Info.IsBot, Is.True);
                Assert.That(bot.Info.SessionPlayerId, Is.Not.EqualTo(human.Info.SessionPlayerId));
                roster.MarkSpawned(bot);
            }

            Assert.That(roster.AddBot(), Is.Null);
            roster.ClearReady();
            foreach (PlayerInfo info in roster.Players)
            {
                Assert.That(info.Ready, Is.EqualTo(info.IsBot));
            }
        }

        [Test]
        public void Serialization_BotIdentitySurvivesRoundTrip()
        {
            var writer = new NetworkWriter();
            writer.WritePlayerInfo(new PlayerInfo
            {
                SessionPlayerId = 8,
                Nickname = "Bot",
                IsBot = true,
                Connected = true,
                Ready = true
            });
            var reader = new NetworkReader(writer.ToArray());
            PlayerInfo restored = reader.ReadPlayerInfo();
            Assert.That(restored.IsBot, Is.True);
            Assert.That(restored.Ready, Is.True);
        }
    }
}
