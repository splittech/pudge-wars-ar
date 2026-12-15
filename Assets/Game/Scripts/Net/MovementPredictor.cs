using System;
using System.Collections.Generic;
using Game.Core.Geometry;
using Game.Core.Hero;
using Unity.Mathematics;
using UnityEngine;

namespace Game.Net
{
    public sealed class MovementPredictor
    {
        public const int Capacity = 120;
        public const float Delta = 1f / 30f;
        private struct Entry
        {
            public uint Tick;
            public MovementFrame Frame;
            public HeroState State;
            public HeroState[] Obstacles;
        }
        private IReadOnlyList<HeroState> _obstacles;
        private readonly Entry[] _history = new Entry[Capacity];
        private HeroState _state;
        private Rect2 _bounds;
        private Rect2 _homeBounds;
        private float _speed;
        private float _turnSpeed;
        private uint _actionSequence;
        private uint _lastAppliedAction;
        private bool _isThrowTarget;
        private uint _epoch;
        private uint _sequence;
        private uint _targetSequence;
        private bool _pendingTarget;
        private float2 _target;
        private bool _initialized;
        private RoomArena _room;

        public void SetRoom(RoomArena room)
        {
            _room = room;
        }
        public uint Tick
        {
            get; private set;
        }
        public uint LastServerTick
        {
            get; private set;
        }
        public uint AckSequence
        {
            get; private set;
        }
        public int HistorySize
        {
            get; private set;
        }
        public int Corrections
        {
            get; private set;
        }
        public int Resyncs
        {
            get; private set;
        }
        public float Error
        {
            get; private set;
        }
        public bool Ready => _initialized;
        public bool HasErrorSample { get; private set; }
        public bool CanMove => _state.Alive && !_state.IsPulled && !_state.HookActive;
        public bool HookActive => _state.HookActive;
        public bool HasPendingThrow => _state.HasPendingThrow;
        public Vector2 Facing => new(_state.Facing.x, _state.Facing.y);
        public Vector2 Position => new(_state.Pos.x, _state.Pos.y);
        public Vector2 Target => new(_state.MoveTarget.x, _state.MoveTarget.y);
        public Vector2 AuthoritativePosition
        {
            get; private set;
        }
        public double ServerTime
        {
            get; private set;
        }

        public void SetCollisionContext(uint id, float radius, IReadOnlyList<HeroState> obstacles)
        {
            _state.Id = id;
            _state.Radius = radius;
            _obstacles = obstacles;
        }

        private void Predict(IReadOnlyList<HeroState> obstacles)
        {
            SelectBank(_state.Pos.x);
            HeroState previous = _state;
            if (_state.HasPendingThrow && _turnSpeed == 0)
            {
                HeroFacing.Turn(ref _state, _state.PendingThrowDirection, 0, Delta);
            }

            if (_state.HasPendingThrow && HeroFacing.IsAligned(_state.Facing, _state.PendingThrowDirection))
            {
                _state.HasPendingThrow = false;
                _state.HookActive = true;
            }

            HeroMovement.Step(ref _state, _speed, _bounds, Delta, _turnSpeed);
            _state.Pos = HeroCollision.Move(previous, _state.Pos, obstacles);
            if (_room != null)
            {
                _state.Pos = _room.Move(previous.Pos, _state.Pos, _state.Radius);
            }
        }

        public void Reset(uint epoch, Rect2 bounds)
        {
            _homeBounds = bounds;
            _epoch = epoch;
            _bounds = bounds;
            _sequence = 0;
            Tick = 0;
            LastServerTick = 0;
            AckSequence = 0;
            HistorySize = 0;
            _pendingTarget = false;
            _actionSequence = 0;
            _lastAppliedAction = 0;
            _isThrowTarget = false;
            _initialized = false;
            Error = 0;
            HasErrorSample = false;
            Corrections = 0;
            Resyncs = 0;
            Array.Clear(_history, 0, Capacity);
        }

        public bool Move(Vector2 point, uint actionSequence = 0)
        {
            if (!_initialized || !CanMove || !SessionSerialization.Finite(point))
            {
                return false;
            }

            _target = Geo2D.ClampToRect(new float2(point.x, point.y), _bounds);
            _actionSequence = actionSequence;
            _isThrowTarget = false;
            _pendingTarget = true;
            _targetSequence = 0;
            ApplyAction(_target, false, actionSequence);
            return true;
        }

        public bool PrepareThrow(Vector2 direction, uint actionSequence)
        {
            if (!_initialized || !CanMove || !SessionSerialization.Finite(direction) || direction.sqrMagnitude < 1e-12f)
            {
                return false;
            }

            _target = math.normalize(new float2(direction.x, direction.y));
            _actionSequence = actionSequence;
            _isThrowTarget = true;
            _pendingTarget = true;
            _targetSequence = 0;
            ApplyAction(_target, true, actionSequence);
            return true;
        }

        private void ApplyAction(float2 target, bool isThrow, uint sequence)
        {
            if (sequence != 0 && sequence <= _lastAppliedAction)
            {
                return;
            }

            _lastAppliedAction = sequence;
            _state.HasPendingThrow = isThrow;
            if (isThrow)
            {
                _state.PendingThrowDirection = target;
                _state.MoveTarget = _state.Pos;
            }
            else
            {
                _state.MoveTarget = target;
            }
        }

        public void CancelThrow()
        {
            _state.HasPendingThrow = false;
            _state.HookActive = false;
            _state.MoveTarget = _state.Pos;
            _pendingTarget = false;
        }

        public void Suspend(bool alive, bool pulled)
        {
            _state.Alive = alive;
            _state.IsPulled = pulled;
            _state.MoveTarget = _state.Pos;
            _state.HasPendingThrow = false;
            _pendingTarget = false;
        }

        public bool Step(out MovementFrame frame, bool predict = true)
        {
            frame = default;
            if (!_initialized || _sequence == uint.MaxValue || Tick == uint.MaxValue)
            {
                return false;
            }

            frame = new MovementFrame
            {
                Sequence = ++_sequence,
                ClientTick = ++Tick,
                SessionEpoch = _epoch,
                HasMoveTarget = _pendingTarget,
                Target = new Vector2(_target.x, _target.y),
                ActionSequence = _actionSequence,
                IsThrow = _isThrowTarget
            };
            if (_pendingTarget && _targetSequence == 0)
            {
                _targetSequence = frame.Sequence;
            }

            ref Entry entry = ref _history[Tick % Capacity];
            int count = _obstacles?.Count ?? 0;
            if (entry.Obstacles == null || entry.Obstacles.Length != count)
            {
                entry.Obstacles = new HeroState[count];
            }

            for (int i = 0; i < count; i++)
            {
                entry.Obstacles[i] = _obstacles[i];
            }

            if (predict)
            {
                Predict(entry.Obstacles);
            }

            entry.Tick = Tick;
            entry.Frame = frame;
            entry.State = _state;
            HistorySize = Math.Min(Capacity, HistorySize + 1);
            return true;
        }

        public bool Receive(MovementSnapshot snapshot, bool predict = true)
        {
            if (snapshot.SessionEpoch != _epoch || (_initialized && snapshot.ServerTick <= LastServerTick)
                || !SessionSerialization.Finite(snapshot.Pos) || !SessionSerialization.Finite(snapshot.MoveTarget)
                || !SessionSerialization.TimeValid(snapshot.ServerTime) || !float.IsFinite(snapshot.MoveSpeed)
                || snapshot.MoveSpeed < 0 || snapshot.AckSequence > _sequence
                || !SessionSerialization.Finite(snapshot.Facing) || !SessionSerialization.Finite(snapshot.PendingThrowDirection)
                || !float.IsFinite(snapshot.TurnSpeed) || snapshot.TurnSpeed < 0)
            {
                return false;
            }

            bool forced = !snapshot.Alive || snapshot.IsPulled || (_initialized
                && (_state.Alive != snapshot.Alive || _state.IsPulled != snapshot.IsPulled));
            bool found = _initialized && snapshot.ServerTick <= Tick && Tick - snapshot.ServerTick < Capacity
                && _history[snapshot.ServerTick % Capacity].Tick == snapshot.ServerTick;
            HasErrorSample = found && predict;
            Error = found ? math.distance(_history[snapshot.ServerTick % Capacity].State.Pos,
                new float2(snapshot.Pos.x, snapshot.Pos.y)) : 0;
            if (Error > 0.00001f)
            {
                Corrections++;
            }

            uint replayEnd = Tick;
            _state.Pos = new float2(snapshot.Pos.x, snapshot.Pos.y);
            SelectBank(_state.Pos.x);
            _state.MoveTarget = new float2(snapshot.MoveTarget.x, snapshot.MoveTarget.y);
            _state.Alive = snapshot.Alive;
            _state.IsPulled = snapshot.IsPulled;
            _state.Facing = new float2(snapshot.Facing.x, snapshot.Facing.y);
            _state.PendingThrowDirection = new float2(snapshot.PendingThrowDirection.x, snapshot.PendingThrowDirection.y);
            _state.HasPendingThrow = snapshot.HasPendingThrow;
            _state.HookActive = snapshot.HookActive;
            _turnSpeed = snapshot.TurnSpeed;
            _lastAppliedAction = snapshot.ActionSequence;
            _speed = snapshot.MoveSpeed;
            AuthoritativePosition = snapshot.Pos;
            ServerTime = snapshot.ServerTime;
            LastServerTick = snapshot.ServerTick;
            AckSequence = snapshot.AckSequence;
            bool actionAcknowledged = _actionSequence != 0 && snapshot.ActionSequence >= _actionSequence;
            bool legacyAcknowledged = _actionSequence == 0 && _targetSequence != 0 && AckSequence >= _targetSequence;
            if (_pendingTarget && (actionAcknowledged || legacyAcknowledged))
            {
                _pendingTarget = false;
            }

            if (!found || forced)
            {
                if (_initialized && !found)
                {
                    Resyncs++;
                }

                Tick = snapshot.ServerTick;
                HistorySize = 0;
                Array.Clear(_history, 0, Capacity);
                if (forced)
                {
                    _pendingTarget = false;
                }

                _targetSequence = 0;
            }
            else
            {
                for (uint tick = snapshot.ServerTick + 1; tick <= replayEnd; tick++)
                {
                    ref Entry entry = ref _history[tick % Capacity];
                    if (entry.Frame.HasMoveTarget && (entry.Frame.ActionSequence > snapshot.ActionSequence
                        || (entry.Frame.ActionSequence == 0 && entry.Frame.Sequence > AckSequence)))
                    {
                        ApplyAction(
                            new float2(entry.Frame.Target.x, entry.Frame.Target.y),
                            entry.Frame.IsThrow,
                            entry.Frame.ActionSequence);
                    }

                    if (predict)
                    {
                        Predict(entry.Obstacles);
                    }

                    entry.State = _state;
                }
                HistorySize = (int)(replayEnd - snapshot.ServerTick);
            }
            if (_pendingTarget)
            {
                ApplyAction(_target, _isThrowTarget, _actionSequence);
            }

            _initialized = true;
            return true;
        }

        private void SelectBank(float x)
        {
            if (_room != null)
            {
                _bounds = new Rect2(_room.Bounds.Min + _state.Radius, _room.Bounds.Max - _state.Radius);
                return;
            }

            bool sameSide = (x <= 0) == (_homeBounds.Max.x <= 0);
            _bounds = sameSide ? _homeBounds : new Rect2(
                new float2(-_homeBounds.Max.x, _homeBounds.Min.y),
                new float2(-_homeBounds.Min.x, _homeBounds.Max.y));
        }
    }
}
