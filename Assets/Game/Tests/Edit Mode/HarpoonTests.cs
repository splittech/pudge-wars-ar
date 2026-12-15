using System.Collections.Generic;
using Game.Core.Combat;
using Game.Core.Configs;
using Game.Core.Geometry;
using Game.Core.Hero;
using Game.Core.Match;
using NUnit.Framework;
using Unity.Mathematics;

namespace Game.Tests.EditMode
{
    public sealed class HarpoonTests
    {
        private static MatchSimulation Simulation(HarpoonMode mode = HarpoonMode.Rewind)
        {
            var arena = new ArenaConfigData(new float2(24, 14), 3.5f,
                new[] { new float2(-4, 0) }, new[] { new float2(4, 0) });
            MatchSimulation simulation = Setup.MatchSimulation(
                new[] { Setup.Hero(), Setup.Hero(id: 2, team: Team.B, x: 4) }, arena: arena);
            simulation.ConfigureHarpoon(mode, HarpoonConfigData.Default);
            simulation.SetHarpoonEpoch(1, 1);
            Setup.Advance(simulation, 6);
            return simulation;
        }

        private static HarpoonRequest Shot(double time, uint id = 1, uint epoch = 1)
        {
            return new HarpoonRequest
            {
                PlayerId = 1,
                RequestId = id,
                Epoch = epoch,
                Direction = new float2(1, 0),
                ViewTime = time
            };
        }

        [TestCase(HarpoonMode.Rewind, 825)]
        [TestCase(HarpoonMode.Instant, 1000)]
        public void Shot_TargetMovedOffRay_RewindUsesHistoricalPosition(HarpoonMode mode, int hp)
        {
            MatchSimulation simulation = Simulation(mode);
            double viewTime = simulation.Time;
            simulation.Enqueue(new Game.Core.Commands.MoveIntent(2, new float2(4, 4)));
            Setup.Advance(simulation, 8);
            float2 current = simulation.GetHero(1).Pos;
            Assert.That(simulation.QueueHarpoon(Shot(viewTime), out _), Is.True);
            Setup.Advance(simulation, 1);
            Assert.That(simulation.GetHero(1).Hp, Is.EqualTo(hp));
            Assert.That(simulation.GetHero(1).Pos.y, Is.GreaterThanOrEqualTo(current.y));
        }

        [TestCase(HarpoonMode.Instant)]
        [TestCase(HarpoonMode.Rewind)]
        public void Shot_ValidHit_DamagesOnceWithoutMovingVictim(HarpoonMode mode)
        {
            MatchSimulation simulation = Simulation(mode);
            float2 position = simulation.GetHero(1).Pos;
            HarpoonRequest shot = Shot(simulation.Time);
            Assert.That(simulation.QueueHarpoon(shot, out _), Is.True);
            Setup.Advance(simulation, 1);
            Assert.That(simulation.GetHero(1).Hp, Is.EqualTo(825));
            Assert.That(simulation.GetHero(1).Pos, Is.EqualTo(position));
            Assert.That(simulation.GetHero(1).IsPulled, Is.False);
            Assert.That(simulation.HarpoonResults[0].DamageApplied, Is.EqualTo(175));
            Assert.That(simulation.QueueHarpoon(shot, out _), Is.False);
            Setup.Advance(simulation, 1);
            Assert.That(simulation.GetHero(1).Hp, Is.EqualTo(825));
        }

        [TestCase(-1)]
        [TestCase(1)]
        [TestCase(double.NaN)]
        [TestCase(double.PositiveInfinity)]
        public void Shot_InvalidTime_RejectsWithoutDamage(double offset)
        {
            MatchSimulation simulation = Simulation();
            simulation.QueueHarpoon(Shot(simulation.Time + offset), out _);
            Setup.Advance(simulation, 1);
            Assert.That(simulation.HarpoonResults[0].Accepted, Is.False);
            Assert.That(simulation.GetHero(1).Hp, Is.EqualTo(1000));
        }

        [Test]
        public void Shot_CooldownAndEpoch_RejectWithoutDamage()
        {
            MatchSimulation simulation = Simulation();
            simulation.QueueHarpoon(Shot(simulation.Time), out _);
            Setup.Advance(simulation, 1);
            simulation.QueueHarpoon(Shot(simulation.Time, 2), out _);
            Setup.Advance(simulation, 1);
            Assert.That(simulation.HarpoonResults[0].Reason, Does.Contain("cooldown"));
            Assert.That(simulation.QueueHarpoon(Shot(simulation.Time, 3, 2), out _), Is.False);
            simulation.SetHarpoonEpoch(1, 2);
            Assert.That(simulation.QueueHarpoon(Shot(simulation.Time, 1, 1), out _), Is.False);
            Assert.That(simulation.GetHero(1).Hp, Is.EqualTo(825));
        }

        [Test]
        public void History_InterpolatesOnlyWithinSameLifeAndRejectsOutsideWindow()
        {
            var history = new HitboxHistory();
            var result = new List<HistoricalHero>();
            var hero = Setup.Hero();
            hero.SpawnId = 1;
            history.Record(1, new[] { hero });
            hero.Pos.x = 0;
            history.Record(2, new[] { hero });
            Assert.That(history.TrySample(1.5, result), Is.True);
            Assert.That(result[0].Position.x, Is.EqualTo(-2));
            hero.SpawnId = 2;
            history.Record(3, new[] { hero });
            Assert.That(history.TrySample(2.5, result), Is.True);
            Assert.That(result, Is.Empty);
            Assert.That(history.TrySample(0.9, result), Is.False);
            Assert.That(history.TrySample(3.1, result), Is.False);
            history.Clear();
            Assert.That(history.TrySample(2, result), Is.False);
        }

        [Test]
        public void History_RingBuffer_DiscardsOldestAndDoesNotInterpolateThroughDeath()
        {
            var history = new HitboxHistory();
            var result = new List<HistoricalHero>();
            var hero = Setup.Hero();
            for (int i = 0; i < 40; i++)
            {
                hero.Alive = i < 39;
                history.Record(i, new[] { hero });
            }

            Assert.That(history.TrySample(7, result), Is.False);
            Assert.That(history.TrySample(8, result), Is.True);
            Assert.That(history.TrySample(38.5, result), Is.True);
            Assert.That(result, Is.Empty);
        }

        [Test]
        public void Ray_FirstTargetAndObstacle_BlockFurtherHits()
        {
            var targets = new[]
            {
                new HistoricalHero { Id = 2, Position = new float2(4, 0), Radius = 0.5f, Alive = true },
                new HistoricalHero { Id = 3, Position = new float2(2, 0), Radius = 0.5f, Alive = true }
            };
            uint first = HarpoonRay.Cast(float2.zero, new float2(1, 0), 12, 1, targets, null, out float2 end);
            Assert.That(first, Is.EqualTo(3));
            Assert.That(end.x, Is.EqualTo(1.5f));
            var room = new RoomArena(new[]
            {
                new float2(-10, -10), new float2(1, -10), new float2(1, 10), new float2(-10, 10)
            });
            Assert.That(HarpoonRay.Cast(float2.zero, new float2(1, 0), 12, 1, targets, room, out end), Is.Zero);
            Assert.That(end.x, Is.EqualTo(1).Within(0.001f));
        }

        [Test]
        public void Shot_NewLifeAndResetRound_DoNotCarryHistoricalDamage()
        {
            MatchSimulation simulation = Simulation();
            double oldTime = simulation.Time;
            simulation.SetTeam(2, Team.B);
            simulation.QueueHarpoon(Shot(oldTime), out _);
            Setup.Advance(simulation, 1);
            Assert.That(simulation.GetHero(1).Hp, Is.EqualTo(1000));
            simulation.ResetRound();
            simulation.QueueHarpoon(Shot(oldTime, 2), out _);
            Setup.Advance(simulation, 1);
            Assert.That(simulation.HarpoonResults[0].Accepted, Is.False);
        }
    }
}
