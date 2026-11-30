using System;
using Game.Core.Commands;
using Game.Core.Configs;
using Game.Input.Gestures;
using R3;
using Unity.Mathematics;
using UnityEngine;
using VContainer;
using VContainer.Unity;

namespace Game.Input.Routing
{
    /// <summary>
    /// Single taps and drags move the hero; a double tap prepares a hook toward its second point.
    /// </summary>
    public sealed class InputRouter : IStartable, ITickable, IDisposable
    {
        private const double DragCommandInterval = 1.0 / 20;

        private readonly ITouchGestures _gestures;
        private readonly IArenaSpace _arenaSpace;
        private readonly ILocalHero _localHero;
        private readonly IPlayerCommands _commands;
        private readonly Func<double> _now;
        private readonly float _doubleTapMaxInterval;
        private readonly float _doubleTapDistanceSquared;
        private IDisposable _subscriptions;
        private bool _hasPendingTap;
        private bool _disposed;
        private Vector2 _pendingScreenPoint;
        private float2 _pendingArenaPoint;
        private double _pendingTime;
        private bool _isDragging;
        private bool _hasDragTarget;
        private Vector2 _dragScreenPoint;
        private float2 _lastDragTarget;
        private double _nextDragCommandTime;

        [Inject]
        public InputRouter(
            ITouchGestures gestures,
            IArenaSpace arenaSpace,
            ILocalHero localHero,
            IPlayerCommands commands,
            InputConfig config)
            : this(
                gestures,
                arenaSpace,
                localHero,
                commands,
                config,
                () => Time.unscaledTimeAsDouble)
        {
        }

        public InputRouter(
            ITouchGestures gestures,
            IArenaSpace arenaSpace,
            ILocalHero localHero,
            IPlayerCommands commands,
            InputConfig config,
            Func<double> now)
        {
            _gestures = gestures;
            _arenaSpace = arenaSpace;
            _localHero = localHero;
            _commands = commands;
            _now = now ?? throw new ArgumentNullException(nameof(now));
            InputConfigData data = config.ToData();
            _doubleTapMaxInterval = data.DoubleTapMaxInterval;
            float dpi = Screen.dpi > 0 ? Screen.dpi : 160;
            float distance = data.DoubleTapDistance * dpi / 160;
            _doubleTapDistanceSquared = distance * distance;
        }

        public void Start()
        {
            _subscriptions = Disposable.Combine(
                _gestures.Tap.Subscribe(OnTap),
                _gestures.Interrupted.Subscribe(_ => CancelPendingInput()),
                _gestures.Drag.Subscribe(OnDrag),
                _gestures.PinchTwist.Subscribe(_ => CancelPendingInput()));
        }

        public void Tick()
        {
            if (_disposed)
            {
                return;
            }

            if (_isDragging)
            {
                UpdateDragTarget(false);
                return;
            }

            if (!_hasPendingTap)
            {
                return;
            }

            if (!_localHero.TryGetPosition(out _) || !_arenaSpace.TryScreenToArena(_pendingScreenPoint, out _))
            {
                CancelPendingInput();
                return;
            }

            if (_now() - _pendingTime > _doubleTapMaxInterval)
            {
                CommitMove();
            }
        }

        public void CancelPendingInput()
        {
            _hasPendingTap = false;
            _isDragging = false;
        }

        public void Dispose()
        {
            _disposed = true;
            CancelPendingInput();
            _subscriptions?.Dispose();
        }

        private void OnTap(Vector2 screenPoint)
        {
            if (_disposed || !_localHero.TryGetPosition(out float2 heroPosition)
                || !_arenaSpace.TryScreenToArena(screenPoint, out float2 arenaPoint)
                || !math.all(math.isfinite(arenaPoint)))
            {
                CancelPendingInput();
                return;
            }

            double now = _now();
            if (_hasPendingTap)
            {
                bool withinTime = now - _pendingTime <= _doubleTapMaxInterval;
                bool nearby = (screenPoint - _pendingScreenPoint).sqrMagnitude <= _doubleTapDistanceSquared;
                if (withinTime && nearby)
                {
                    CancelPendingInput();
                    float2 direction = arenaPoint - heroPosition;
                    if (math.all(math.isfinite(direction)) && math.lengthsq(direction) > 1e-12f)
                    {
                        _commands.ThrowHook(math.normalize(direction));
                    }

                    return;
                }

                CommitMove();
            }

            _hasPendingTap = true;
            _pendingScreenPoint = screenPoint;
            _pendingArenaPoint = arenaPoint;
            _pendingTime = now;
        }

        private void OnDrag(DragGesture drag)
        {
            if (_disposed)
            {
                return;
            }

            _hasPendingTap = false;
            switch (drag.Phase)
            {
                case DragPhase.Began:
                    CancelPendingInput();
                    if (!_localHero.TryGetPosition(out _)
                        || !_arenaSpace.TryScreenToArena(drag.Position, out float2 point)
                        || !math.all(math.isfinite(point)))
                    {
                        return;
                    }

                    _isDragging = true;
                    _hasDragTarget = false;
                    _dragScreenPoint = drag.Position;
                    UpdateDragTarget(true);
                    break;
                case DragPhase.Moved:
                    if (_isDragging)
                    {
                        _dragScreenPoint = drag.Position;
                        UpdateDragTarget(false);
                    }

                    break;
                case DragPhase.Ended:
                    if (_isDragging)
                    {
                        _dragScreenPoint = drag.Position;
                        UpdateDragTarget(true);
                    }

                    _isDragging = false;
                    break;
                case DragPhase.Cancelled:
                    CancelPendingInput();
                    break;
            }
        }

        private void UpdateDragTarget(bool force)
        {
            if (!_localHero.TryGetPosition(out _))
            {
                CancelPendingInput();
                return;
            }

            double now = _now();
            if (!force && now < _nextDragCommandTime)
            {
                return;
            }

            if (!_arenaSpace.TryScreenToArena(_dragScreenPoint, out float2 point)
                || !math.all(math.isfinite(point)))
            {
                return;
            }

            if (_hasDragTarget && math.distancesq(point, _lastDragTarget) <= 1e-8f)
            {
                return;
            }

            // Coalesce frame-rate input below the server's move rate limit; never queue old points.
            _commands.MoveTo(point);
            _lastDragTarget = point;
            _hasDragTarget = true;
            _nextDragCommandTime = now + DragCommandInterval;
        }

        private void CommitMove()
        {
            _hasPendingTap = false;
            _commands.MoveTo(_pendingArenaPoint);
        }
    }
}
