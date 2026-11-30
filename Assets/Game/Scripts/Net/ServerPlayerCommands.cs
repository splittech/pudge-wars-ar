using System.Collections.Generic;
using System;
using Game.Core.Commands;
using Game.Core.Configs;
using Game.Core.Geometry;
using Game.Core.Hero;
using Game.Core.Hook;
using Game.Core.Match;
using Unity.Mathematics;

namespace Game.Net
{
    public sealed class ServerPlayerCommands
    {
        private sealed class Pending
        {
            public double WindowStart;
            public int Moves;
            public int Throws;
            public bool HasMove;
            public bool HasThrow;
            public float2 Move;
            public float2 Direction;
            public uint RequestId;
            public uint SessionEpoch;
            public bool Submitted;
            public uint MovementEpoch;
            public uint LastSequence;
            public uint LastClientTick;
            public uint PendingAck;
            public uint Ack;
            public int MovementFrames;
            public uint LastActionSequence;
            public uint AppliedActionSequence;
        }

        private readonly MatchSimulation _simulation;
        private readonly ArenaConfigData _arena;
        private readonly Dictionary<uint, Pending> _pending = new(4);
        public event Action<uint, uint, uint, bool, string> ThrowCompleted;
        public uint ServerTick => _simulation.TickCount;
        public MatchSimulation Simulation => _simulation;
        public double ServerTime => _simulation.Time;
        public void ResyncMovementClock(uint id)
        {
            if (_pending.TryGetValue(id, out var pending))
            {
                pending.LastClientTick = 0;
            }
        }
        public uint MovementAck(uint id) => _pending.TryGetValue(id, out var pending) ? pending.Ack : 0;
        public uint ActionAck(uint id) => _pending.TryGetValue(id, out var pending) ? pending.AppliedActionSequence : 0;

        public bool TryMovement(uint id, MovementFrame frame, uint epoch, double now, bool owner, out string reason)
        {
            reason = string.Empty;
            if (!owner || epoch == 0 || frame.SessionEpoch != epoch || frame.Sequence == 0
                || !math.isfinite(now) || (frame.HasMoveTarget && !SessionSerialization.Finite(frame.Target)))
            {
                return Reject("Invalid movement identity or coordinates", out reason);
            }

            if (!_simulation.CanPlay)
            {
                return Reject("Match is not playing", out reason);
            }

            if (!_simulation.TryGetHero(id, out var hero))
            {
                return Reject("Unknown hero", out reason);
            }

            if (Math.Abs((long)frame.ClientTick - _simulation.TickCount) > MovementPredictor.Capacity)
            {
                return Reject("Movement tick outside history window", out reason);
            }

            var pending = GetPending(id, now);
            if (pending.MovementEpoch != epoch)
            {
                pending.MovementEpoch = epoch;
                pending.LastSequence = 0;
                pending.LastClientTick = 0;
                pending.Ack = 0;
                pending.PendingAck = 0;
                pending.LastActionSequence = 0;
                pending.AppliedActionSequence = 0;
            }
            if (++pending.MovementFrames > 60 || frame.Sequence <= pending.LastSequence
                || (pending.LastSequence != 0 && frame.ClientTick <= pending.LastClientTick))
            {
                return Reject("Repeated movement or rate limit", out reason);
            }

            pending.LastSequence = frame.Sequence;
            pending.LastClientTick = frame.ClientTick;
            pending.PendingAck = frame.Sequence;
            if (frame.HasMoveTarget && !frame.IsThrow
                && (frame.ActionSequence == 0 || frame.ActionSequence > pending.LastActionSequence))
            {
                pending.LastActionSequence = frame.ActionSequence;
                if (hero.Alive && !hero.IsPulled && !hero.HookActive)
                {
                    CancelThrow(id, pending);
                    pending.Move = Geo2D.ClampToRect(new float2(frame.Target.x, frame.Target.y), MovementBounds(hero));
                    pending.HasMove = true;
                }
            }
            return true;
        }

        public ServerPlayerCommands(MatchSimulation simulation, ArenaConfig arena)
            : this(simulation, arena.ToData()) { }

        public ServerPlayerCommands(MatchSimulation simulation, ArenaConfigData arena)
        {
            _simulation = simulation;
            _arena = arena;
        }

        private Rect2 MovementBounds(HeroState hero)
        {
            RoomArena room = _simulation.Room;
            if (_simulation.IsRoom && room != null)
            {
                return new Rect2(room.Bounds.Min + hero.Radius, room.Bounds.Max - hero.Radius);
            }

            return ArenaBounds.ForPosition(_arena, hero.Pos, hero.Radius);
        }

        public bool TryMove(
            uint id,
            float2 point,
            double now,
            bool ownsHero,
            out string reason,
            uint actionSequence = 0,
            uint epoch = 0)
        {
            if (!Validate(id, point, now, ownsHero, out HeroState hero, out reason))
            {
                return false;
            }

            Pending pending = GetPending(id, now);
            if (epoch != 0 && pending.MovementEpoch == 0)
            {
                pending.MovementEpoch = epoch;
            }

            if (actionSequence != 0 && actionSequence <= pending.LastActionSequence)
            {
                return Reject("Stale action", out reason);
            }

            pending.LastActionSequence = actionSequence;
            if (hero.HookActive)
            {
                return Reject("Hook is busy", out reason);
            }

            if (++pending.Moves > 30)
            {
                return Reject("Move rate exceeded", out reason);
            }

            CancelThrow(id, pending);
            pending.LastActionSequence = actionSequence;
            pending.Move = Geo2D.ClampToRect(point, MovementBounds(hero));
            pending.HasMove = true;
            return true;
        }

        public bool TryThrow(uint id, float2 direction, double now, bool ownsHero, out string reason)
            => TryThrow(id, direction, now, ownsHero, 0, 0, out reason);

        public bool TryThrow(
            uint id,
            float2 direction,
            double now,
            bool ownsHero,
            uint requestId,
            uint epoch,
            out string reason,
            uint actionSequence = 0)
        {
            if (!Validate(id, direction, now, ownsHero, out HeroState hero, out reason))
            {
                return false;
            }

            float lengthSquared = math.lengthsq(direction);
            if (!math.isfinite(lengthSquared) || lengthSquared < 1e-12f)
            {
                return Reject("Invalid direction", out reason);
            }

            Pending pending = GetPending(id, now);
            if (epoch != 0 && pending.MovementEpoch == 0)
            {
                pending.MovementEpoch = epoch;
            }

            if (actionSequence != 0 && actionSequence <= pending.LastActionSequence)
            {
                return Reject("Stale action", out reason);
            }

            if (++pending.Throws > 10)
            {
                return Reject("Throw rate exceeded", out reason);
            }

            if (actionSequence == 0 && (pending.HasThrow || pending.Submitted))
            {
                return Reject("Throw already pending", out reason);
            }

            for (int i = 0; i < _simulation.HeroCount; i++)
            {
                if (_simulation.GetHero(i).Id == id && _simulation.GetHook(i).Phase != HookPhase.Idle)
                {
                    return Reject("Hook is busy", out reason);
                }
            }

            if (now < hero.HookCooldownEnd)
            {
                return Reject("Hook cooldown", out reason);
            }

            CancelThrow(id, pending);
            pending.HasMove = false;
            pending.LastActionSequence = actionSequence;
            pending.Direction = math.normalize(direction);
            pending.HasThrow = true;
            pending.RequestId = requestId;
            pending.SessionEpoch = epoch;
            return true;
        }

        public void Flush(double now)
        {
            foreach (var entry in _pending)
            {
                Pending pending = entry.Value;
                pending.Ack = pending.PendingAck;
                if (pending.HasMove)
                {
                    _simulation.Enqueue(new MoveIntent(entry.Key, pending.Move));
                }

                if (pending.HasThrow)
                {
                    _simulation.Enqueue(new ThrowHookIntent(entry.Key, pending.Direction, now));
                    pending.Submitted = true;
                }
                pending.HasMove = false;
                pending.HasThrow = false;
            }
        }

        public void CompleteStep()
        {
            foreach (var entry in _pending)
            {
                Pending pending = entry.Value;
                pending.AppliedActionSequence = pending.LastActionSequence;
                if (!pending.Submitted)
                {
                    continue;
                }

                bool accepted = false;
                foreach (var thrown in _simulation.Throws)
                {
                    if (thrown.OwnerId == entry.Key)
                    {
                        accepted = true;
                    }
                }

                if (!accepted && _simulation.CanPlay && _simulation.TryGetHero(entry.Key, out HeroState hero)
                    && hero.Alive && !hero.IsPulled && hero.HasPendingThrow)
                {
                    continue;
                }

                pending.Submitted = false;

                ThrowCompleted?.Invoke(entry.Key, pending.RequestId, pending.SessionEpoch, accepted,
                    accepted ? string.Empty : "Hero state changed before simulation step");
            }
        }

        public void Remove(uint id) => _pending.Remove(id);

        private void CancelThrow(uint id, Pending pending)
        {
            if (pending.HasThrow || pending.Submitted)
            {
                ThrowCompleted?.Invoke(id, pending.RequestId, pending.SessionEpoch, false, "Throw preparation cancelled");
            }

            pending.HasThrow = false;
            pending.Submitted = false;
        }

        private bool Validate(uint id, float2 value, double now, bool ownsHero,
            out HeroState hero, out string reason)
        {
            hero = default;
            reason = string.Empty;
            if (!ownsHero)
            {
                return Reject("Sender does not own hero", out reason);
            }

            if (!_simulation.CanPlay)
            {
                return Reject("Match is not playing", out reason);
            }

            if (!math.isfinite(now) || !math.all(math.isfinite(value)))
            {
                return Reject("Non-finite input", out reason);
            }

            if (!_simulation.TryGetHero(id, out hero))
            {
                return Reject("Hero is not registered", out reason);
            }

            if (!hero.Alive || hero.IsPulled)
            {
                return Reject("Hero cannot act", out reason);
            }

            return true;
        }

        private Pending GetPending(uint id, double now)
        {
            if (!_pending.TryGetValue(id, out Pending pending))
            {
                pending = new Pending { WindowStart = now };
                _pending.Add(id, pending);
            }
            if (now - pending.WindowStart >= 1)
            {
                pending.WindowStart = now;
                pending.Moves = 0;
                pending.Throws = 0;
                pending.MovementFrames = 0;
            }
            return pending;
        }

        private static bool Reject(string message, out string reason)
        {
            reason = message;
            return false;
        }
    }
}
