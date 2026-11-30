using Game.Core.Bots;
using Game.Core.Commands;
using Game.Core.Configs;
using Game.Core.Geometry;
using Game.Core.Hook;
using Game.Core.Match;
using NUnit.Framework;
using Unity.Mathematics;

namespace Game.Tests.EditMode
{
    public sealed class BotCombatTests
    {
        [Test]
        public void Intercept_LateralTarget_MeetsTargetAtFlightTime()
        {
            var target = new float2(8, 0);
            var velocity = new float2(0, 3);
            Assert.That(BotCombat.TryIntercept(float2.zero, target, velocity, 20, 12, out float2 point), Is.True);
            float time = math.length(point) / 20;
            Assert.That(math.distance(point, target + velocity * time), Is.LessThan(0.001f));
            Assert.That(point.y, Is.GreaterThan(1));
        }

        [TestCase(30, 20, 12)]
        [TestCase(0, 20, 5)]
        [TestCase(0, 5, 20)]
        public void Intercept_ImpossibleRangeOrPredictionHorizon_Rejects(float targetSpeed, float hookSpeed, float range)
        {
            Assert.That(BotCombat.TryIntercept(
                float2.zero,
                new float2(8, 0),
                new float2(targetSpeed, 0),
                hookSpeed,
                range,
                out _), Is.False);
        }

        [Test]
        public void Intercept_EqualSpeedsApproaching_UsesLinearSolution()
        {
            Assert.That(BotCombat.TryIntercept(
                float2.zero,
                new float2(8, 0),
                new float2(-20, 0),
                20,
                12,
                out float2 point), Is.True);
            Assert.That(point.x, Is.EqualTo(4).Within(0.001f));
        }

        [Test]
        public void Danger_SidestepReducesRisk_OutgoingHookIsSafe()
        {
            var room = new RoomArena(RoomArenaTests.Rectangle(-10, -8, 10, 8));
            HookState hook = IncomingHook();
            float stationary = BotCombat.Danger(room, float2.zero, float2.zero, 0.5f, 3.2f, hook);
            float sidestep = BotCombat.Danger(room, float2.zero, new float2(0, 2), 0.5f, 3.2f, hook);
            Assert.That(stationary, Is.GreaterThan(1));
            Assert.That(sidestep, Is.LessThan(stationary));
            hook.Dir = new float2(-1, 0);
            Assert.That(BotCombat.Danger(room, float2.zero, float2.zero, 0.5f, 3.2f, hook), Is.Zero);
        }

        [Test]
        public void Danger_WallOrExhaustedRange_StopsThreatPrediction()
        {
            var room = new RoomArena(
                RoomArenaTests.Rectangle(-10, -8, 10, 8),
                RoomArenaTests.Rectangle(-2, -3, -1, 3));
            HookState hook = IncomingHook();
            Assert.That(BotCombat.Danger(room, float2.zero, float2.zero, 0.5f, 3.2f, hook), Is.Zero);
            hook.Travelled = hook.Range;
            Assert.That(BotCombat.Danger(room, float2.zero, float2.zero, 0.5f, 3.2f, hook), Is.Zero);
            hook.Phase = HookPhase.Retracting;
            Assert.That(BotCombat.Danger(room, float2.zero, float2.zero, 0.5f, 3.2f, hook), Is.Zero);
        }

        [Test]
        public void Brain_ObservedLateralMotion_LeadsWithoutReadingMoveIntent()
        {
            MatchSimulation simulation = CreateBattle();
            var brain = new BotBrain();
            Assert.That(brain.Decide(simulation, 1, out _, out float2 initialAim), Is.True);
            Assert.That(initialAim.y, Is.EqualTo(0).Within(0.01f));
            simulation.Enqueue(new MoveIntent(2, new float2(4, 4)));
            Assert.That(brain.Decide(simulation, 1, out _, out float2 unchangedAim), Is.True);
            Assert.That(unchangedAim, Is.EqualTo(initialAim));
            Setup.Advance(simulation, 6);
            Assert.That(brain.Decide(simulation, 1, out _, out float2 aim), Is.True);
            float2 direct = math.normalize(simulation.GetHero(1).Pos - simulation.GetHero(0).Pos);
            Assert.That(aim.y, Is.GreaterThan(direct.y + 0.05f));
        }

        [Test]
        public void Brain_IncomingHook_PicksSaferReachableMovement()
        {
            MatchSimulation simulation = CreateBattle();
            simulation.Enqueue(new ThrowHookIntent(2, new float2(-1, 0), simulation.Time));
            Setup.Advance(simulation, 3);
            var brain = new BotBrain();
            Assert.That(brain.Decide(simulation, 1, out float2 move, out _), Is.True);
            var hero = simulation.GetHero(0);
            HookState hook = simulation.GetHook(1);
            float standingRisk = BotCombat.Danger(
                simulation.Room,
                hero.Pos,
                hero.Pos,
                hero.Radius,
                simulation.HeroMoveSpeed,
                hook);
            float movingRisk = BotCombat.Danger(
                simulation.Room,
                hero.Pos,
                move,
                hero.Radius,
                simulation.HeroMoveSpeed,
                hook);
            Assert.That(movingRisk, Is.LessThan(standingRisk));
            Assert.That(simulation.Room.Contains(move, hero.Radius), Is.True);
            Assert.That(simulation.Room.Sweep(hero.Pos, move, hero.Radius), Is.EqualTo(1));
        }

        [Test]
        public void Brain_ClearShot_DoesNotRunIntoOpponent()
        {
            MatchSimulation simulation = CreateBattle();
            var brain = new BotBrain();
            Assert.That(brain.Decide(simulation, 1, out float2 move, out float2 aim), Is.True);
            Assert.That(math.lengthsq(aim), Is.GreaterThan(0.9f));
            Assert.That(move, Is.Not.EqualTo(simulation.GetHero(1).Pos));
            Assert.That(math.distance(move, simulation.GetHero(1).Pos), Is.GreaterThan(5));
        }

        [TestCase(1000, false)]
        [TestCase(1, true)]
        public void Brain_TargetMemoryResistsSmallDistanceChange_ButPrefersFinishingBlow(int health, bool changesTarget)
        {
            MatchSimulation simulation = CreateBattle();
            var brain = new BotBrain();
            brain.Decide(simulation, 1, out _, out _);
            simulation.AddHero(Setup.Hero(id: 3, team: Team.B, x: 3, y: 2, hp: health));
            Assert.That(brain.Decide(simulation, 1, out _, out float2 aim), Is.True);
            if (changesTarget)
            {
                Assert.That(aim.y, Is.GreaterThan(0.1f));
            }
            else
            {
                Assert.That(aim.y, Is.EqualTo(0).Within(0.01f));
            }
        }
        private static HookState IncomingHook()
        {
            return new HookState
            {
                OwnerId = 2,
                Phase = HookPhase.Extending,
                Tip = new float2(-4, 0),
                Dir = new float2(1, 0),
                Speed = 10,
                Range = 12,
                Radius = 0.3f
            };
        }

        private static MatchSimulation CreateBattle()
        {
            var simulation = new MatchSimulation(
                Setup.Arena(),
                Setup.HeroConfig(),
                Setup.HookConfig(),
                new[] { Setup.Hero(), Setup.Hero(id: 2) });
            simulation.ConfigureRules(
                Setup.MatchConfig(),
                new EconomyConfigData(150, 50, 10, 0, new[] { 100 }));
            simulation.Rules.SetMode(GameMode.RoomFreeForAll);
            simulation.Rules.Begin(0, true, true, 2, 0);
            Assert.That(simulation.TrySetRoom(new RoomArena(RoomArenaTests.Rectangle(-10, -8, 10, 8))), Is.True);
            simulation.Rules.ArenaPlaced(0);
            simulation.Step(1f / 30, 3);
            simulation.Enqueue(new MoveIntent(1, new float2(-4, 0)));
            simulation.Enqueue(new MoveIntent(2, new float2(4, 0)));
            Setup.Advance(simulation, 240);
            return simulation;
        }
    }
}
