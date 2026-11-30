using Game.Core.Bots;
using Game.Core.Commands;
using Game.Core.Configs;
using Game.Core.Economy;
using Game.Core.Geometry;
using Game.Core.Hero;
using Game.Core.Match;
using Game.Net;
using NUnit.Framework;
using Unity.Mathematics;

namespace Game.Tests.EditMode
{
    public sealed class BotWallRecoveryTests
    {
        [Test]
        public void Decide_UpgradedBotInCorner_ChoosesSpaceForItsHook()
        {
            // Arrange
            MatchSimulation simulation = CreateBattle(2, false);
            simulation.Enqueue(new MoveIntent(1, new float2(-3.499f, -3.499f)));
            simulation.Enqueue(new MoveIntent(2, new float2(3.499f, 3.499f)));
            Setup.Advance(simulation, 180);
            var brain = new BotBrain();

            // Act
            bool decided = brain.Decide(simulation, 1, out float2 move, out _);

            // Assert
            HeroState hero = simulation.GetHero(0);
            Assert.That(decided, Is.True);
            Assert.That(simulation.Room.Contains(hero.Pos, hero.Radius), Is.True);
            Assert.That(simulation.Room.Contains(hero.Pos, hero.HookRadius), Is.False);
            Assert.That(math.distance(move, hero.Pos), Is.GreaterThan(0.1f));
            Assert.That(simulation.Room.Contains(move, hero.HookRadius + 0.02f), Is.True);
        }

        [Test]
        public void Decide_TargetHugsWall_AimsAtContactBeforeWall()
        {
            // Arrange
            MatchSimulation simulation = CreateBattle(2, false);
            simulation.Enqueue(new MoveIntent(1, float2.zero));
            simulation.Enqueue(new MoveIntent(2, new float2(3.499f, 0)));
            Setup.Advance(simulation, 180);
            var brain = new BotBrain();

            // Act
            brain.Decide(simulation, 1, out _, out float2 aim);

            // Assert
            Assert.That(aim.x, Is.GreaterThan(0.99f));
            Assert.That(math.abs(aim.y), Is.LessThan(0.01f));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Step_FourUpgradedBotsNearWalls_KeepAttacking(bool furniture)
        {
            // Arrange
            MatchSimulation simulation = CreateBattle(4, furniture);
            var commands = new ServerPlayerCommands(simulation, Setup.Arena());
            var bots = new ServerBotController(simulation, commands);
            var lastShot = new double[4];
            for (uint id = 1; id <= 4; id++)
            {
                bots.Register(id);
            }

            // Act
            for (int tick = 0; tick < 1800; tick++)
            {
                bots.Step(simulation.Time);
                commands.Flush(simulation.Time);
                simulation.Step(Setup.TickDeltaTime);
                commands.CompleteStep();
                foreach (var shot in simulation.Throws)
                {
                    lastShot[shot.OwnerId - 1] = simulation.Time;
                }

                for (int i = 0; i < simulation.HeroCount; i++)
                {
                    HeroState hero = simulation.GetHero(i);
                    Assert.That(simulation.Room.Contains(hero.Pos, hero.Radius), Is.True);
                }
            }

            // Assert
            for (int i = 0; i < simulation.HeroCount; i++)
            {
                Assert.That(simulation.Time - lastShot[i], Is.LessThan(10), $"Bot {i + 1} stopped attacking.");
            }
        }

        [Test]
        public void HasClearShot_FurnitureBeforeTarget_RemainsBlocked()
        {
            // Arrange
            var room = new RoomArena(
                RoomArenaTests.Rectangle(-4, -4, 4, 4),
                RoomArenaTests.Rectangle(-0.25f, -2, 0.25f, 2));

            // Act
            bool clear = BotCombat.HasClearShot(
                room,
                new float2(-2, 0),
                new float2(2, 0),
                0.67f,
                0.5f);

            // Assert
            Assert.That(clear, Is.False);
        }

        [Test]
        public void HasClearShot_OriginTooCloseToWall_RequiresRepositioning()
        {
            // Arrange
            var room = new RoomArena(RoomArenaTests.Rectangle(-4, -4, 4, 4));

            // Act
            bool clear = BotCombat.HasClearShot(
                room,
                new float2(3.499f, 0),
                float2.zero,
                0.67f,
                0.5f);

            // Assert
            Assert.That(clear, Is.False);
        }

        private static MatchSimulation CreateBattle(int count, bool furniture)
        {
            var heroes = new HeroState[count];
            for (int i = 0; i < count; i++)
            {
                heroes[i] = Setup.Hero((uint)i + 1, hp: 1000000);
            }

            var simulation = new MatchSimulation(
                Setup.Arena(),
                new HeroConfigData(1000000, 3.2f, 0.5f, 4, turnSpeed: 360),
                Setup.HookConfig(),
                heroes);
            simulation.ConfigureRules(
                Setup.MatchConfig(100000, 10000),
                new EconomyConfigData(150, 50, 10, 1000, new[] { 100, 200, 300, 400 }));
            simulation.Rules.SetMode(GameMode.RoomFreeForAll);
            simulation.Rules.Begin(0, true, true, count, 0);
            float2[] boundary = RoomArenaTests.Rectangle(-4, -4, 4, 4);
            RoomArena room = new RoomArena(boundary);
            if (furniture)
            {
                room = new RoomArena(boundary, RoomArenaTests.Rectangle(-0.5f, -1, 0.5f, 1));
            }

            Assert.That(simulation.TrySetRoom(room), Is.True);
            simulation.Rules.ArenaPlaced(0);
            simulation.Step(Setup.TickDeltaTime, 3);
            for (uint id = 1; id <= count; id++)
            {
                for (int level = 0; level < 4; level++)
                {
                    Assert.That(simulation.TryBuyUpgrade(id, UpgradeId.Hook, out _), Is.True);
                }
            }

            return simulation;
        }
    }
}
