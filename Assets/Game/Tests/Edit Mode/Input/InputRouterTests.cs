using System.Collections.Generic;
using Game.Core.Configs;
using Game.Core.Commands;
using Game.Input.Gestures;
using Game.Input.Routing;
using NSubstitute;
using NUnit.Framework;
using R3;
using Unity.Mathematics;
using UnityEngine;

namespace Game.Tests.EditMode.Input
{
    public sealed class InputRouterTests
    {
        private Subject<Vector2> _onTap;
        private Subject<DragGesture> _onDrag;
        private Subject<Unit> _onInterrupted;
        private Subject<PinchTwistGesture> _onPinch;
        private IArenaSpace _arenaSpace;
        private ILocalHero _localHero;
        private IPlayerCommands _commands;
        private InputConfig _config;
        private InputRouter _router;
        private double _now;

        [SetUp]
        public void SetUp()
        {
            _now = 10;
            _router = Setup.InputRouter(
                out _onTap,
                out _onDrag,
                out _onInterrupted,
                out _onPinch,
                out _arenaSpace,
                out _localHero,
                out _commands,
                out _config,
                () => _now);
        }

        [TearDown]
        public void TearDown()
        {
            _router.Dispose();
            _onTap.Dispose();
            _onDrag.Dispose();
            _onInterrupted.Dispose();
            _onPinch.Dispose();
            Object.DestroyImmediate(_config);
        }

        [Test]
        public void Tick_SingleTap_WaitsForDoubleTapWindowThenMovesOnce()
        {
            // Arrange
            _onTap.OnNext(new Vector2(3, 4));
            _now += 0.1;
            _router.Tick();
            _commands.DidNotReceive().MoveTo(Arg.Any<float2>());

            // Act
            _now += 0.16;
            _router.Tick();
            _router.Tick();

            // Assert
            _commands.Received(1).MoveTo(new float2(3, 4));
            _commands.DidNotReceive().ThrowHook(Arg.Any<float2>());
        }

        [Test]
        public void Tap_DoubleTap_ThrowsWithoutSendingMovement()
        {
            // Arrange
            _onTap.OnNext(new Vector2(10, 0));
            _now += 0.1;

            // Act
            _onTap.OnNext(new Vector2(10, 0));
            _now += 1;
            _router.Tick();

            // Assert
            _commands.Received(1).ThrowHook(new float2(1, 0));
            _commands.DidNotReceive().MoveTo(Arg.Any<float2>());
        }

        [Test]
        public void Tap_DoubleTapAfterHeroMoves_UsesCurrentHeroPosition()
        {
            // Arrange
            _onTap.OnNext(new Vector2(2, 5));
            _localHero.TryGetPosition(out Arg.Any<float2>()).Returns(call =>
            {
                call[0] = new float2(2, 0);
                return true;
            });
            _now += 0.1;

            // Act
            _onTap.OnNext(new Vector2(2, 5));

            // Assert
            _commands.Received(1).ThrowHook(new float2(0, 1));
        }

        [Test]
        public void Tap_DoubleTapOnHero_DoesNotSendZeroDirectionOrMovement()
        {
            _onTap.OnNext(Vector2.zero);
            _now += 0.1;
            _onTap.OnNext(Vector2.zero);
            _now += 1;
            _router.Tick();

            _commands.DidNotReceive().ThrowHook(Arg.Any<float2>());
            _commands.DidNotReceive().MoveTo(Arg.Any<float2>());
        }

        [Test]
        public void Tap_FarApart_ProducesSeparateMovesInsteadOfThrow()
        {
            _onTap.OnNext(new Vector2(3, 4));
            _now += 0.1;
            _onTap.OnNext(new Vector2(1000, 0));
            _now += 0.26;
            _router.Tick();

            _commands.Received(1).MoveTo(new float2(3, 4));
            _commands.Received(1).MoveTo(new float2(1000, 0));
            _commands.DidNotReceive().ThrowHook(Arg.Any<float2>());
        }

        [Test]
        public void Tap_SecondTapAfterWindow_ProducesSeparateMoves()
        {
            _onTap.OnNext(new Vector2(10, 0));
            _now += 0.26;
            _onTap.OnNext(new Vector2(10, 0));
            _now += 0.26;
            _router.Tick();

            _commands.Received(2).MoveTo(new float2(10, 0));
            _commands.DidNotReceive().ThrowHook(Arg.Any<float2>());
        }

        [Test]
        public void Tap_TripleTap_ConsumesOnePairAndLeavesOneSingleTap()
        {
            _onTap.OnNext(new Vector2(10, 0));
            _now += 0.1;
            _onTap.OnNext(new Vector2(10, 0));
            _now += 0.1;
            _onTap.OnNext(new Vector2(10, 0));
            _now += 0.26;
            _router.Tick();

            _commands.Received(1).ThrowHook(new float2(1, 0));
            _commands.Received(1).MoveTo(new float2(10, 0));
        }

        [Test]
        public void Tick_CameraProjectionChanges_PreservesPointCapturedAtTap()
        {
            _onTap.OnNext(new Vector2(3, 4));
            _arenaSpace.TryScreenToArena(Arg.Any<Vector2>(), out Arg.Any<float2>()).Returns(call =>
            {
                call[1] = new float2(100, 100);
                return true;
            });
            _now += 0.26;
            _router.Tick();

            _commands.Received(1).MoveTo(new float2(3, 4));
        }

        [Test]
        public void Tap_PointOutsideArena_DoesNotSendCommands()
        {
            _arenaSpace.TryScreenToArena(Arg.Any<Vector2>(), out Arg.Any<float2>()).Returns(false);
            _onTap.OnNext(new Vector2(10, 0));
            _now += 0.1;
            _onTap.OnNext(new Vector2(10, 0));
            _now += 1;
            _router.Tick();

            _commands.DidNotReceive().MoveTo(Arg.Any<float2>());
            _commands.DidNotReceive().ThrowHook(Arg.Any<float2>());
        }

        [Test]
        public void Tick_ArenaBecomesUnavailable_DiscardsPendingTap()
        {
            _onTap.OnNext(new Vector2(10, 0));
            _arenaSpace.TryScreenToArena(Arg.Any<Vector2>(), out Arg.Any<float2>()).Returns(false);
            _now += 0.26;
            _router.Tick();

            _commands.DidNotReceive().MoveTo(Arg.Any<float2>());
        }

        [Test]
        public void Tick_HeroDies_DiscardsPendingTap()
        {
            _onTap.OnNext(new Vector2(10, 0));
            _localHero.TryGetPosition(out Arg.Any<float2>()).Returns(false);
            _now += 0.26;
            _router.Tick();

            _commands.DidNotReceive().MoveTo(Arg.Any<float2>());
        }

        [Test]
        public void Interrupted_UiInteraction_DiscardsPendingTap()
        {
            _onTap.OnNext(new Vector2(10, 0));
            _onInterrupted.OnNext(Unit.Default);
            _now += 0.26;
            _router.Tick();

            _commands.DidNotReceive().MoveTo(Arg.Any<float2>());
        }

        [Test]
        public void Drag_Swipe_DiscardsPendingTapAndMovesWithoutThrowing()
        {
            _onTap.OnNext(new Vector2(10, 0));
            _onDrag.OnNext(new DragGesture(DragPhase.Began, Vector2.zero, new Vector2(4, 0)));
            _onDrag.OnNext(new DragGesture(DragPhase.Ended, Vector2.zero, new Vector2(8, 0)));
            _now += 1;
            _router.Tick();

            _commands.Received(1).MoveTo(new float2(4, 0));
            _commands.Received(1).MoveTo(new float2(8, 0));
            _commands.DidNotReceive().MoveTo(new float2(10, 0));
            _commands.DidNotReceive().ThrowHook(Arg.Any<float2>());
        }

        [Test]
        public void Drag_MovesAcrossArena_UpdatesDestinationWhileHeld()
        {
            _onDrag.OnNext(new DragGesture(DragPhase.Began, Vector2.zero, new Vector2(4, 0)));
            _now += 0.06;
            _onDrag.OnNext(new DragGesture(DragPhase.Moved, Vector2.zero, new Vector2(5, 1)));
            _now += 0.06;
            _onDrag.OnNext(new DragGesture(DragPhase.Moved, Vector2.zero, new Vector2(6, 2)));

            _commands.Received(1).MoveTo(new float2(4, 0));
            _commands.Received(1).MoveTo(new float2(5, 1));
            _commands.Received(1).MoveTo(new float2(6, 2));
            _commands.DidNotReceive().ThrowHook(Arg.Any<float2>());
        }

        [Test]
        public void Tick_FastDrag_CoalescesPointsAndPreservesFinalDestination()
        {
            var points = new List<float2>();
            _commands.When(value => value.MoveTo(Arg.Any<float2>()))
                .Do(call => points.Add(call.Arg<float2>()));
            _onDrag.OnNext(new DragGesture(DragPhase.Began, Vector2.zero, new Vector2(4, 0)));
            for (int i = 1; i <= 120; i++)
            {
                _now = 10 + i / 120.0;
                _onDrag.OnNext(new DragGesture(DragPhase.Moved, Vector2.zero, new Vector2(4 + i, 0)));
                _router.Tick();
            }

            Assert.That(points.Count, Is.InRange(15, 22));
            _onDrag.OnNext(new DragGesture(DragPhase.Ended, Vector2.zero, new Vector2(200, 0)));
            Assert.That(points[points.Count - 1], Is.EqualTo(new float2(200, 0)));
            int count = points.Count;
            _now += 1;
            _router.Tick();
            Assert.That(points.Count, Is.EqualTo(count));
        }

        [Test]
        public void Tick_DragPointChangesBeforeNextSend_UsesLatestPointOnly()
        {
            _onDrag.OnNext(new DragGesture(DragPhase.Began, Vector2.zero, new Vector2(4, 0)));
            _now += 0.01;
            _onDrag.OnNext(new DragGesture(DragPhase.Moved, Vector2.zero, new Vector2(5, 0)));
            _onDrag.OnNext(new DragGesture(DragPhase.Moved, Vector2.zero, new Vector2(6, 0)));
            _now += 0.05;
            _router.Tick();

            _commands.DidNotReceive().MoveTo(new float2(5, 0));
            _commands.Received(1).MoveTo(new float2(6, 0));
        }

        [Test]
        public void Tick_DragScreenPointIsStationary_ReprojectsAfterCameraChanges()
        {
            _onDrag.OnNext(new DragGesture(DragPhase.Began, Vector2.zero, new Vector2(4, 0)));
            _arenaSpace.TryScreenToArena(Arg.Any<Vector2>(), out Arg.Any<float2>()).Returns(call =>
            {
                call[1] = new float2(7, 3);
                return true;
            });
            _now += 0.06;
            _router.Tick();

            _commands.Received(1).MoveTo(new float2(7, 3));
        }

        [Test]
        public void Tick_DragDestinationUnchanged_DoesNotRepeatCommands()
        {
            _onDrag.OnNext(new DragGesture(DragPhase.Began, Vector2.zero, new Vector2(4, 0)));
            _now += 0.1;
            _router.Tick();
            _onDrag.OnNext(new DragGesture(DragPhase.Ended, Vector2.zero, new Vector2(4, 0)));

            _commands.Received(1).MoveTo(Arg.Any<float2>());
        }

        [TestCase(DragPhase.Cancelled)]
        [TestCase(DragPhase.Moved)]
        [TestCase(DragPhase.Ended)]
        public void Drag_WithoutActiveBegin_DoesNotMove(DragPhase phase)
        {
            _onDrag.OnNext(new DragGesture(phase, Vector2.zero, new Vector2(4, 0)));
            _now += 1;
            _router.Tick();

            _commands.DidNotReceive().MoveTo(Arg.Any<float2>());
        }

        [Test]
        public void Drag_Cancelled_DoesNotSendFinalOrDeferredPoint()
        {
            _onDrag.OnNext(new DragGesture(DragPhase.Began, Vector2.zero, new Vector2(4, 0)));
            _onDrag.OnNext(new DragGesture(DragPhase.Moved, Vector2.zero, new Vector2(5, 0)));
            _onDrag.OnNext(new DragGesture(DragPhase.Cancelled, Vector2.zero, new Vector2(6, 0)));
            _now += 1;
            _router.Tick();

            _commands.Received(1).MoveTo(new float2(4, 0));
            _commands.DidNotReceive().MoveTo(new float2(5, 0));
            _commands.DidNotReceive().MoveTo(new float2(6, 0));
        }

        [Test]
        public void Drag_RayMissesArena_ResumesAtNextValidPoint()
        {
            _onDrag.OnNext(new DragGesture(DragPhase.Began, Vector2.zero, new Vector2(4, 0)));
            _arenaSpace.TryScreenToArena(Arg.Any<Vector2>(), out Arg.Any<float2>()).Returns(false);
            _now += 0.1;
            _onDrag.OnNext(new DragGesture(DragPhase.Moved, Vector2.zero, new Vector2(5, 0)));
            _arenaSpace.TryScreenToArena(Arg.Any<Vector2>(), out Arg.Any<float2>()).Returns(call =>
            {
                call[1] = new float2(6, 0);
                return true;
            });
            _onDrag.OnNext(new DragGesture(DragPhase.Moved, Vector2.zero, new Vector2(6, 0)));

            _commands.DidNotReceive().MoveTo(new float2(5, 0));
            _commands.Received(1).MoveTo(new float2(6, 0));
        }

        [Test]
        public void Tick_HeroDiesDuringDrag_CancelsHeldGesture()
        {
            _onDrag.OnNext(new DragGesture(DragPhase.Began, Vector2.zero, new Vector2(4, 0)));
            _localHero.TryGetPosition(out Arg.Any<float2>()).Returns(false);
            _now += 0.1;
            _router.Tick();
            _localHero.TryGetPosition(out Arg.Any<float2>()).Returns(true);
            _onDrag.OnNext(new DragGesture(DragPhase.Moved, Vector2.zero, new Vector2(5, 0)));

            _commands.DidNotReceive().MoveTo(new float2(5, 0));
        }

        [Test]
        public void Pinch_DuringDrag_StopsDestinationUpdates()
        {
            _onDrag.OnNext(new DragGesture(DragPhase.Began, Vector2.zero, new Vector2(4, 0)));
            _onPinch.OnNext(new PinchTwistGesture(1.1f, 10));
            _now += 0.1;
            _onDrag.OnNext(new DragGesture(DragPhase.Moved, Vector2.zero, new Vector2(5, 0)));

            _commands.DidNotReceive().MoveTo(new float2(5, 0));
        }

        [Test]
        public void Pinch_TwoFingerGesture_DiscardsPendingTap()
        {
            _onTap.OnNext(new Vector2(10, 0));
            _onPinch.OnNext(new PinchTwistGesture(1.1f, 10));
            _now += 0.26;
            _router.Tick();

            _commands.DidNotReceive().MoveTo(Arg.Any<float2>());
        }

        [Test]
        public void CancelPendingInput_PlacementTransition_DiscardsTap()
        {
            _onTap.OnNext(new Vector2(10, 0));
            _router.CancelPendingInput();
            _now += 0.26;
            _router.Tick();

            _commands.DidNotReceive().MoveTo(Arg.Any<float2>());
        }

        [Test]
        public void Dispose_PendingTap_DoesNotSendCommandsAfterwards()
        {
            _onTap.OnNext(new Vector2(10, 0));
            _router.Dispose();
            _now += 0.26;
            _router.Tick();
            _onTap.OnNext(new Vector2(10, 0));

            _commands.DidNotReceive().MoveTo(Arg.Any<float2>());
            _commands.DidNotReceive().ThrowHook(Arg.Any<float2>());
        }
    }
}
