using System.Reflection;
using Game.Core.Configs;
using Game.Core.Hero;
using Game.Core.Hook;
using Game.Core.Match;
using NUnit.Framework;
using Unity.Mathematics;

namespace Game.Tests.EditMode
{
    public sealed class HookMovingTargetTests
    {
        [TestCase(Team.A, false)]
        [TestCase(Team.A, true)]
        [TestCase(Team.B, false)]
        [TestCase(Team.B, true)]
        public void Step_PassengerCrossesFlyingHook_ResolvesEarliestHit(Team interceptorTeam, bool reverseOrder)
        {
            // Arrange
            MatchSimulation simulation = CarryingVictim(interceptorTeam, reverseOrder);
            double start = simulation.Time;

            // Act
            simulation.Step(Setup.TickDeltaTime);

            // Assert
            Assert.That(simulation.Hits.Count, Is.EqualTo(1));
            Assert.That(simulation.Hits[0].TargetId, Is.EqualTo(2));
            Assert.That(simulation.Hits[0].Time, Is.InRange(start + 0.01, start + 0.02));
            Assert.That(simulation.TryGetHero(2, out HeroState victim), Is.True);
            Assert.That(victim.Hp, Is.EqualTo(interceptorTeam == Team.A ? 0 : 825));
            Assert.That(simulation.Deaths.Count, Is.EqualTo(interceptorTeam == Team.A ? 1 : 0));
            Assert.That(simulation.Damage.Count, Is.EqualTo(interceptorTeam == Team.A ? 1 : 0));
            Assert.That(FindHook(simulation, 1).TargetId, Is.Zero);
            if (interceptorTeam == Team.B)
            {
                Assert.That(FindHook(simulation, 3).TargetId, Is.EqualTo(2));
                Assert.That(victim.IsPulled, Is.True);
                Assert.That(victim.Pos.y, Is.LessThan(-1));
            }

            simulation.Step(Setup.TickDeltaTime);
            Assert.That(simulation.Deaths.Count, Is.Zero);
            Assert.That(simulation.Damage.Count, Is.Zero);
        }

        [Test]
        public void Step_OnlyFinalPassengerPositionIntersectsHook_DoesNotReportHit()
        {
            // Arrange
            MatchSimulation simulation = CarryingVictim(Team.A, false, hookX: -6);

            // Act
            simulation.Step(Setup.TickDeltaTime);

            // Assert
            Assert.That(simulation.Hits.Count, Is.Zero);
            Assert.That(simulation.GetHero(1).Hp, Is.EqualTo(825));
            Assert.That(simulation.GetHero(1).Pos.x, Is.EqualTo(-6).Within(0.0001f));
            Assert.That(FindHook(simulation, 1).TargetId, Is.EqualTo(2));
        }

        [TestCase(Team.A, 0, 650)]
        [TestCase(Team.B, 0, 825)]
        [TestCase(Team.A, 1.5f, 0)]
        [TestCase(Team.B, 1.5f, 825)]
        public void Step_InterceptionAndDeliveryShareTick_UsesStateAtContact(
            Team interceptorTeam,
            float hookLead,
            int expectedHp)
        {
            // Arrange
            MatchSimulation simulation = CarryingVictim(
                interceptorTeam,
                false,
                carrierX: -5,
                hookY: -4 + hookLead);

            // Act
            simulation.Step(Setup.TickDeltaTime);

            // Assert
            Assert.That(simulation.Hits.Count, Is.EqualTo(1));
            Assert.That(simulation.GetHero(1).Hp, Is.EqualTo(expectedHp));
            Assert.That(FindHook(simulation, 1).TargetId, Is.Zero);
            Assert.That(simulation.Deaths.Count, Is.EqualTo(expectedHp == 0 ? 1 : 0));
            Assert.That(simulation.Damage.Count, Is.EqualTo(interceptorTeam == Team.A ? 1 : 0));
        }

        [Test]
        public void Step_WalkingHeroCrossesHookBetweenEndpoints_ReportsHit()
        {
            // Arrange
            var simulation = new MatchSimulation(
                Setup.Arena(),
                new HeroConfigData(1000, 120, 0.5f, 4),
                Setup.HookConfig(120),
                new[] { Setup.Hero(x: -8), Setup.Hero(2, Team.B, 4) });
            HeroState[] heroes = Heroes(simulation);
            heroes[1].Pos = new float2(-4, -2);
            heroes[1].MoveTarget = new float2(-4, 2);
            Hooks(simulation)[0] = FlyingHook(1, new float2(-8, 0), new float2(-6, 0), new float2(1, 0));

            // Act
            simulation.Step(Setup.TickDeltaTime);

            // Assert
            Assert.That(simulation.Hits.Count, Is.EqualTo(1));
            Assert.That(simulation.GetHero(1).Hp, Is.EqualTo(825));
            Assert.That(simulation.Hits[0].Time, Is.LessThan(Setup.TickDeltaTime));
        }

        [Test]
        public void Step_ReturnPathTurnsBeforeInterception_ChecksEachLegAtItsOwnTime()
        {
            // Arrange
            MatchSimulation simulation = CarryingVictim(Team.A, false);
            HeroState[] heroes = Heroes(simulation);
            HookState[] hooks = Hooks(simulation);
            heroes[0].Pos = new float2(-8, -1);
            heroes[0].MoveTarget = heroes[0].Pos;
            heroes[1].Pos = new float2(-2, 1);
            heroes[1].MoveTarget = heroes[1].Pos;
            var path = new HookPath();
            path.TryAdd(heroes[0].Pos);
            path.TryAdd(new float2(-2, -1));
            hooks[0].Path = path;
            hooks[0].ReturnIndex = 1;
            hooks[0].Tip = heroes[1].Pos;
            hooks[2] = FlyingHook(3, heroes[2].Pos, new float2(-4, -5), new float2(0, 1));

            // Act
            simulation.Step(Setup.TickDeltaTime);

            // Assert
            Assert.That(simulation.Hits.Count, Is.EqualTo(1));
            Assert.That(simulation.Hits[0].TargetId, Is.EqualTo(2));
            Assert.That(simulation.Hits[0].Time, Is.InRange(0.028, 0.029));
            Assert.That(simulation.Hits[0].Position.y, Is.EqualTo(-1.601f).Within(0.002f));
            Assert.That(simulation.GetHero(1).Hp, Is.Zero);
            Assert.That(simulation.Deaths.Count, Is.EqualTo(1));
            Assert.That(hooks[0].TargetId, Is.Zero);
        }

        [Test]
        public void Step_RescuerDeliversInRemainingTick_ReleasesPassengerOnlyOnce()
        {
            // Arrange
            MatchSimulation simulation = CarryingVictim(Team.B, false);
            HeroState[] heroes = Heroes(simulation);
            HookState[] hooks = Hooks(simulation);
            heroes[2].Pos = new float2(-4, -2.8f);
            heroes[2].MoveTarget = heroes[2].Pos;
            hooks[2] = FlyingHook(3, heroes[2].Pos, new float2(-4, -2), new float2(0, 1));

            // Act
            simulation.Step(Setup.TickDeltaTime);

            // Assert
            Assert.That(simulation.Hits.Count, Is.EqualTo(1));
            Assert.That(simulation.GetHero(1).Hp, Is.EqualTo(825));
            Assert.That(simulation.GetHero(1).IsPulled, Is.False);
            Assert.That(hooks[0].TargetId, Is.Zero);
            Assert.That(hooks[2].TargetId, Is.Zero);
            Assert.That(hooks[2].Phase, Is.EqualTo(HookPhase.Idle));
            Assert.That(simulation.Damage.Count, Is.Zero);
            Assert.That(simulation.Deaths.Count, Is.Zero);
            float2 deliveredPosition = simulation.GetHero(1).Pos;

            simulation.Step(Setup.TickDeltaTime);
            Assert.That(simulation.GetHero(1).Pos, Is.EqualTo(deliveredPosition));
            Assert.That(simulation.Hits.Count, Is.Zero);
        }

        private static MatchSimulation CarryingVictim(
            Team interceptorTeam,
            bool reverseOrder,
            float carrierX = -8,
            float hookX = -4,
            float hookY = -2)
        {
            HeroState carrier = Setup.Hero(x: carrierX);
            HeroState victim = Setup.Hero(2, Team.B, 4, hp: 825, isPulled: true);
            HeroState interceptor = Setup.Hero(3, interceptorTeam, hookX, -6);
            HeroState[] initial = { carrier, victim, interceptor };
            if (reverseOrder)
            {
                initial = new[] { interceptor, victim, carrier };
            }

            MatchSimulation simulation = Setup.MatchSimulation(initial, 120);
            HeroState[] heroes = Heroes(simulation);
            HookState[] hooks = Hooks(simulation);
            var path = new HookPath();
            path.TryAdd(new float2(carrierX, 0));
            for (int i = 0; i < heroes.Length; i++)
            {
                if (heroes[i].Id == 1)
                {
                    hooks[i] = new HookState
                    {
                        OwnerId = 1,
                        TargetId = 2,
                        Phase = HookPhase.Pulling,
                        Tip = new float2(-2, 0),
                        Speed = 120,
                        Radius = 0.35f,
                        Range = 100,
                        Path = path,
                        ReturnIndex = 0
                    };
                }
                else if (heroes[i].Id == 2)
                {
                    heroes[i].Pos = new float2(-2, 0);
                    heroes[i].MoveTarget = heroes[i].Pos;
                }
                else
                {
                    heroes[i].Pos = new float2(hookX, -6);
                    heroes[i].MoveTarget = heroes[i].Pos;
                    hooks[i] = FlyingHook(3, heroes[i].Pos, new float2(hookX, hookY), new float2(0, 1));
                }
            }

            return simulation;
        }

        private static HookState FlyingHook(uint ownerId, float2 origin, float2 tip, float2 direction)
        {
            var path = new HookPath();
            path.TryAdd(origin);
            return new HookState
            {
                OwnerId = ownerId,
                Phase = HookPhase.Extending,
                Origin = origin,
                Tip = tip,
                Dir = direction,
                Speed = 120,
                Radius = 0.35f,
                Damage = 175,
                Range = 100,
                Path = path,
                ReturnIndex = -1
            };
        }

        private static HookState FindHook(MatchSimulation simulation, uint ownerId)
        {
            for (int i = 0; i < simulation.HeroCount; i++)
            {
                if (simulation.GetHook(i).OwnerId == ownerId)
                {
                    return simulation.GetHook(i);
                }
            }

            Assert.Fail("Hook owner was not found.");
            return default;
        }

        private static HeroState[] Heroes(MatchSimulation simulation)
        {
            return (HeroState[])typeof(MatchSimulation)
                .GetField("_heroes", BindingFlags.Instance | BindingFlags.NonPublic)
                .GetValue(simulation);
        }

        private static HookState[] Hooks(MatchSimulation simulation)
        {
            return (HookState[])typeof(MatchSimulation)
                .GetField("_hooks", BindingFlags.Instance | BindingFlags.NonPublic)
                .GetValue(simulation);
        }
    }
}
