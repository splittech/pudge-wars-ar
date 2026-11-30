using System;
using System.Reflection;
using Game.Core.Commands;
using Game.Core.Configs;
using Game.Core.Geometry;
using Game.Core.Hero;
using Game.Core.Hook;
using Game.Core.Match;
using Game.Net;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEngine;

namespace Game.Tests.EditMode
{
    public sealed class HeroTurningTests
    {
        [TestCase(180, 45)]
        [TestCase(360, 90)]
        public void Step_MoveNeedsTurn_RotatesAtConfiguredSpeedBeforeMoving(float speed, float expectedAngle)
        {
            // Arrange
            MatchSimulation simulation = Simulation(speed);
            simulation.Enqueue(new MoveIntent(1, new float2(-4, 3)));

            // Act
            simulation.Step(0.25f);

            // Assert
            HeroState hero = simulation.GetHero(0);
            float angle = math.degrees(math.atan2(hero.Facing.y, hero.Facing.x));
            Assert.That(angle, Is.EqualTo(expectedAngle).Within(0.001f));
            Assert.That(hero.Pos, Is.EqualTo(new float2(-4, 0)));
        }

        [Test]
        public void Step_TurnCompleted_StartsMovementOnFollowingTick()
        {
            // Arrange
            MatchSimulation simulation = Simulation();
            simulation.Enqueue(new MoveIntent(1, new float2(-4, 3)));
            simulation.Step(0.25f);

            // Act
            simulation.Step(0.1f);

            // Assert
            Assert.That(simulation.GetHero(0).Pos.y, Is.EqualTo(0.32f).Within(0.00001f));
        }

        [Test]
        public void Step_ThrowNeedsTurn_WaitsWithoutStartingCooldown()
        {
            // Arrange
            MatchSimulation simulation = Simulation();
            simulation.Enqueue(new ThrowHookIntent(1, new float2(0, 1), 0));

            // Act
            simulation.Step(0.125f);

            // Assert
            Assert.That(simulation.GetHero(0).HasPendingThrow, Is.True);
            Assert.That(simulation.GetHook(0).Phase, Is.EqualTo(HookPhase.Idle));
            Assert.That(simulation.Throws.Count, Is.Zero);
            Assert.That(simulation.GetHero(0).HookCooldownEnd, Is.Zero);
            simulation.Step(0.125f);
            simulation.Step(0.01f);
            Assert.That(simulation.Throws.Count, Is.EqualTo(1));
            Assert.That(simulation.Throws[0].Time, Is.EqualTo(0.25).Within(0.00001));
        }

        [Test]
        public void Step_MoveDuringThrowTurn_CancelsShotAndTurnsFromCurrentFacing()
        {
            // Arrange
            MatchSimulation simulation = Simulation();
            simulation.Enqueue(new ThrowHookIntent(1, new float2(0, 1), 0));
            simulation.Step(0.125f);
            simulation.Enqueue(new MoveIntent(1, new float2(-7, 0)));

            // Act
            simulation.Step(0.125f);

            // Assert
            Assert.That(simulation.GetHero(0).HasPendingThrow, Is.False);
            Assert.That(simulation.GetHero(0).Facing.y, Is.EqualTo(1).Within(0.00001));
            Assert.That(simulation.GetHero(0).Pos, Is.EqualTo(new float2(-4, 0)));
            Setup.Advance(simulation, 20);
            Assert.That(simulation.Throws.Count, Is.Zero);
            Assert.That(simulation.GetHook(0).Phase, Is.EqualTo(HookPhase.Idle));
            Assert.That(simulation.GetHero(0).Pos.x, Is.LessThan(-4));
            Assert.That(simulation.GetHero(0).HookCooldownEnd, Is.Zero);
        }

        [Test]
        public void Step_NewThrowDuringTurn_ReplacesDirectionAndEmitsOneShot()
        {
            // Arrange
            MatchSimulation simulation = Simulation();
            simulation.Enqueue(new ThrowHookIntent(1, new float2(0, 1), 0));
            simulation.Step(0.125f);
            simulation.Enqueue(new ThrowHookIntent(1, new float2(1, 0), simulation.Time));
            simulation.Step(0.125f);

            // Act
            simulation.Step(0.01f);

            // Assert
            Assert.That(simulation.Throws.Count, Is.EqualTo(1));
            Assert.That(simulation.GetHook(0).Dir, Is.EqualTo(new float2(1, 0)));
        }

        [TestCase(HookPhase.Extending)]
        [TestCase(HookPhase.Retracting)]
        [TestCase(HookPhase.Pulling)]
        public void Step_ActiveHook_RejectsMovementWithoutQueuing(HookPhase phase)
        {
            // Arrange
            MatchSimulation simulation = Simulation();
            simulation.Enqueue(new ThrowHookIntent(1, new float2(1, 0), 0));
            simulation.Step(0.01f);
            HookState[] hooks = (HookState[])typeof(MatchSimulation)
                .GetField("_hooks", BindingFlags.Instance | BindingFlags.NonPublic)
                .GetValue(simulation);
            hooks[0].Phase = phase;
            hooks[0].Tip = new float2(-1, 0);
            hooks[0].ReturnIndex = 0;
            float2 position = simulation.GetHero(0).Pos;
            simulation.Enqueue(new MoveIntent(1, new float2(-7, 0)));

            // Act
            simulation.Step(0.01f);

            // Assert
            Assert.That(simulation.GetHero(0).Pos, Is.EqualTo(position));
            Assert.That(simulation.GetHero(0).MoveTarget, Is.EqualTo(position));
        }

        [Test]
        public void StopMovement_PreparingThrow_CancelsPreparation()
        {
            // Arrange
            MatchSimulation simulation = Simulation();
            simulation.Enqueue(new ThrowHookIntent(1, new float2(0, 1), 0));
            simulation.Step(0.1f);

            // Act
            simulation.StopMovement(1);
            Setup.Advance(simulation, 30);

            // Assert
            Assert.That(simulation.GetHero(0).HasPendingThrow, Is.False);
            Assert.That(simulation.GetHook(0).Phase, Is.EqualTo(HookPhase.Idle));
        }

        [Test]
        public void Step_MovingThenNewDirection_StopsAtCurrentPositionToTurn()
        {
            // Arrange
            MatchSimulation simulation = Simulation();
            simulation.Enqueue(new MoveIntent(1, new float2(-3, 0)));
            simulation.Step(0.1f);
            float2 position = simulation.GetHero(0).Pos;
            simulation.Enqueue(new MoveIntent(1, position + new float2(0, 3)));

            // Act
            simulation.Step(0.1f);

            // Assert
            Assert.That(simulation.GetHero(0).Pos, Is.EqualTo(position));
            Assert.That(simulation.GetHero(0).Facing.y, Is.GreaterThan(0));
        }

        [Test]
        public void CompleteStep_ThrowStillTurning_DelaysReplyUntilActualRelease()
        {
            // Arrange
            MatchSimulation simulation = Simulation();
            var commands = new ServerPlayerCommands(simulation, Setup.Arena());
            int replies = 0;
            commands.ThrowCompleted += (_, _, _, accepted, _) =>
            {
                Assert.That(accepted, Is.True);
                replies++;
            };
            commands.TryThrow(1, new float2(0, 1), 0, true, 1, 1, out _, 1);

            // Act
            commands.Flush(0);
            simulation.Step(0.125f);
            commands.CompleteStep();

            // Assert
            Assert.That(replies, Is.Zero);
            simulation.Step(0.125f);
            commands.CompleteStep();
            Assert.That(replies, Is.Zero);
            simulation.Step(0.01f);
            commands.CompleteStep();
            commands.CompleteStep();
            Assert.That(replies, Is.EqualTo(1));
        }

        [Test]
        public void TryMovement_OlderActionArrivesAfterThrow_DoesNotCancelPreparation()
        {
            // Arrange
            MatchSimulation simulation = Simulation();
            var commands = new ServerPlayerCommands(simulation, Setup.Arena());
            commands.TryThrow(1, new float2(0, 1), 0, true, 1, 1, out _, 2);
            var frame = new MovementFrame
            {
                Sequence = 1,
                ClientTick = 1,
                SessionEpoch = 1,
                HasMoveTarget = true,
                ActionSequence = 1,
                Target = new Vector2(-7, 0)
            };

            // Act
            commands.TryMovement(1, frame, 1, 0, true, out _);
            commands.Flush(0);
            simulation.Step(0.1f);

            // Assert
            Assert.That(simulation.GetHero(0).HasPendingThrow, Is.True);
            Assert.That(simulation.GetHero(0).MoveTarget, Is.EqualTo(simulation.GetHero(0).Pos));
        }

        [Test]
        public void TryMove_NewActionCancelsThrow_RejectsOldRequestAndDoesNotConsumeCooldown()
        {
            // Arrange
            MatchSimulation simulation = Simulation();
            var commands = new ServerPlayerCommands(simulation, Setup.Arena());
            int rejected = 0;
            commands.ThrowCompleted += (_, request, _, accepted, _) =>
            {
                Assert.That(request, Is.EqualTo(7));
                Assert.That(accepted, Is.False);
                rejected++;
            };
            commands.TryThrow(1, new float2(0, 1), 0, true, 7, 1, out _, 1);
            commands.Flush(0);
            simulation.Step(0.1f);
            commands.CompleteStep();

            // Act
            commands.TryMove(1, new float2(-7, 0), simulation.Time, true, out _, 2, 1);
            commands.Flush(simulation.Time);
            simulation.Step(0.1f);
            commands.CompleteStep();

            // Assert
            Assert.That(rejected, Is.EqualTo(1));
            Assert.That(simulation.GetHero(0).HasPendingThrow, Is.False);
            Assert.That(simulation.GetHero(0).HookCooldownEnd, Is.Zero);
        }

        [Test]
        public void Prediction_TurnAndReconciliation_MatchesServerOnSameTick()
        {
            // Arrange
            MatchSimulation simulation = Simulation();
            MovementPredictor predictor = Predictor();
            predictor.Move(new Vector2(-4, 3), 1);
            simulation.Enqueue(new MoveIntent(1, new float2(-4, 3)));

            // Act
            for (int tick = 1; tick <= 12; tick++)
            {
                simulation.Step(Setup.TickDeltaTime);
                predictor.Step(out _);
                HeroState hero = simulation.GetHero(0);
                Assert.That(Vector2.Distance(predictor.Position, new Vector2(hero.Pos.x, hero.Pos.y)), Is.LessThan(0.00001f));
                Assert.That(Vector2.Distance(predictor.Facing, new Vector2(hero.Facing.x, hero.Facing.y)), Is.LessThan(0.00001f));
                if (tick == 4)
                {
                    predictor.Receive(Snapshot(hero, 4, 1));
                }
            }
        }

        [Test]
        public void Prediction_MoveCancelsPreparingThrow_DoesNotLockMovementLater()
        {
            // Arrange
            MovementPredictor predictor = Predictor();
            predictor.PrepareThrow(Vector2.up, 1);
            predictor.Step(out _);

            // Act
            predictor.Move(new Vector2(-3, 0), 2);
            for (int tick = 0; tick < 12; tick++)
            {
                predictor.Step(out _);
            }

            // Assert
            Assert.That(predictor.HasPendingThrow, Is.False);
            Assert.That(predictor.HookActive, Is.False);
            Assert.That(predictor.Position.x, Is.GreaterThan(-4));
        }

        [TestCase(float.NaN)]
        [TestCase(float.PositiveInfinity)]
        [TestCase(-1)]
        public void HeroConfigData_InvalidTurnSpeed_RejectsConfiguration(float speed)
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => Simulation(speed));
        }

        [Test]
        public void Prediction_DelayedSnapshotDuringThrow_ReplaysTurnWithoutRestartingPreparation()
        {
            // Arrange
            MatchSimulation simulation = Simulation();
            MovementPredictor predictor = Predictor();
            predictor.PrepareThrow(Vector2.up, 1);
            simulation.Enqueue(new ThrowHookIntent(1, new float2(0, 1), 0));
            MovementSnapshot delayed = default;
            for (int tick = 1; tick <= 8; tick++)
            {
                simulation.Step(Setup.TickDeltaTime);
                predictor.Step(out _);
                if (tick == 4)
                {
                    delayed = Snapshot(simulation.GetHero(0), 4, 1);
                }
            }

            // Act
            predictor.Receive(delayed);
            simulation.Step(Setup.TickDeltaTime);
            predictor.Step(out _);

            // Assert
            Assert.That(simulation.Throws.Count, Is.EqualTo(1));
            Assert.That(predictor.HookActive, Is.True);
            Assert.That(predictor.HasPendingThrow, Is.False);
            Assert.That(Vector2.Distance(predictor.Facing, Vector2.up), Is.LessThan(0.00001f));
        }

        [Test]
        public void HookPrediction_LongTurn_HidesTipAndStartsFlightOnlyAfterTurn()
        {
            // Arrange
            var prediction = new HookThrowPrediction();
            prediction.Reset(1);
            prediction.TryBegin(Vector2.zero, Vector2.up, 0, out _);
            prediction.WaitForTurn(3);

            // Act
            prediction.TryGetState(2.5, default, out HookNetState waiting);

            // Assert
            Assert.That(prediction.IsPending, Is.True);
            Assert.That(waiting.Phase, Is.EqualTo(HookPhase.Idle));
            prediction.StartFlight(Vector2.right, 3);
            prediction.TryGetState(3.1, default, out HookNetState flying);
            Assert.That(flying.Phase, Is.EqualTo(HookPhase.Extending));
            Assert.That(flying.StartTime, Is.EqualTo(3));
            Assert.That(flying.Origin, Is.EqualTo(Vector2.right));
        }

        [Test]
        public void Step_HookReturns_RejectedMovementDoesNotResumeAndNewMovementWorks()
        {
            // Arrange
            MatchSimulation simulation = Simulation();
            simulation.Enqueue(new ThrowHookIntent(1, new float2(1, 0), 0));
            simulation.Step(Setup.TickDeltaTime);
            simulation.Enqueue(new MoveIntent(1, new float2(-3, 0)));
            Setup.Advance(simulation, 60);

            // Act
            Assert.That(simulation.GetHook(0).Phase, Is.EqualTo(HookPhase.Idle));
            Assert.That(simulation.GetHero(0).Pos, Is.EqualTo(new float2(-4, 0)));
            simulation.Enqueue(new MoveIntent(1, new float2(-3, 0)));
            simulation.Step(Setup.TickDeltaTime);

            // Assert
            Assert.That(simulation.GetHero(0).Pos.x, Is.GreaterThan(-4));
        }

        private static MatchSimulation Simulation(float turnSpeed = 360)
        {
            return new MatchSimulation(
                Setup.Arena(),
                new HeroConfigData(1000, 3.2f, 0.5f, 4, turnSpeed: turnSpeed),
                Setup.HookConfig(),
                new[] { Setup.Hero() });
        }

        private static MovementPredictor Predictor()
        {
            var predictor = new MovementPredictor();
            predictor.Reset(1, ArenaBounds.ForTeam(Setup.Arena(), Team.A, 0.5f));
            predictor.Receive(Snapshot(Simulation().GetHero(0), 0, 0));
            return predictor;
        }

        private static MovementSnapshot Snapshot(HeroState hero, uint tick, uint action)
        {
            return new MovementSnapshot
            {
                ServerTick = tick,
                ServerTime = tick * (double)Setup.TickDeltaTime,
                SessionEpoch = 1,
                ActionSequence = action,
                AckSequence = tick,
                Pos = new Vector2(hero.Pos.x, hero.Pos.y),
                MoveTarget = new Vector2(hero.MoveTarget.x, hero.MoveTarget.y),
                Facing = new Vector2(hero.Facing.x, hero.Facing.y),
                PendingThrowDirection = new Vector2(hero.PendingThrowDirection.x, hero.PendingThrowDirection.y),
                HasPendingThrow = hero.HasPendingThrow,
                HookActive = hero.HookActive,
                Alive = true,
                MoveSpeed = 3.2f,
                TurnSpeed = 360
            };
        }
    }
}
