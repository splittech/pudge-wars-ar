using Game.Core.Events;
using Game.Core.Geometry;
using Game.Core.Hook;
using Unity.Mathematics;

namespace Game.Core.Match
{
    public sealed partial class MatchSimulation
    {
        private enum HookEventKind
        {
            None,
            Wall,
            Clash,
            Hit,
            Range,
            RoomWall,
            Waypoint,
            Release,
            Returned
        }

        private struct HookStepEvent
        {
            public float Time;
            public HookEventKind Kind;
            public int First;
            public int Second;
            public int Axis;
            public float2 Normal;

            public void Consider(
                float time,
                HookEventKind kind,
                int first,
                int second = -1,
                int axis = -1,
                float2 normal = default)
            {
                if (time > Time || (Kind != HookEventKind.None && time >= Time))
                {
                    return;
                }

                Time = time;
                Kind = kind;
                First = first;
                Second = second;
                Axis = axis;
                Normal = normal;
            }
        }

        private void RebaseHook(int index, float2 velocity, double time)
        {
            ref HookState hook = ref _hooks[index];
            if (!hook.Path.TryAdd(hook.Tip))
            {
                HookSimulation.Turn(ref hook, HookPhase.Retracting, time);
                return;
            }

            hook.Origin = hook.Tip;
            hook.Length = 0;
            hook.StartTime = time;
            hook.Speed = math.length(velocity);
            hook.Dir = math.normalizesafe(velocity, hook.Dir);
        }

        private void StepFlyingHooks(float dt)
        {
            float remaining = dt;
            for (int iteration = 0; iteration < 128 && remaining > 0; iteration++)
            {
                var next = new HookStepEvent { Time = remaining };
                PrepareHookMotion(remaining, ref next);
                FindFlyingHookEvent(remaining, ref next);
                double eventTime = Time - remaining + next.Time;
                AdvanceHookMotion(next.Time, eventTime);
                remaining = math.max(0, remaining - next.Time);
                if (next.Kind == HookEventKind.None)
                {
                    break;
                }

                ResolveHookEvent(next, eventTime);
            }

            // Freeze every actor at the same instant if pathological contacts exhaust the budget.
            if (remaining > 0)
            {
                for (int i = 0; i < _hooks.Length; i++)
                {
                    if (_hooks[i].Phase == HookPhase.Extending)
                    {
                        RebaseHook(i, _hooks[i].Dir * _hooks[i].Speed, Time);
                    }
                }
            }
        }

        private void FindFlyingHookEvent(float remaining, ref HookStepEvent next)
        {
            for (int i = 0; i < _hooks.Length; i++)
            {
                ref HookState hook = ref _hooks[i];
                if (hook.Phase != HookPhase.Extending)
                {
                    continue;
                }

                hook.HalfBounds = IsRoom ? float2.zero : math.max(0, _arena.Size * 0.5f - hook.Radius);
                float2 velocity = _hookVelocities[i];
                if (IsRoom && Room != null)
                {
                    if (!Room.Contains(hook.Tip, hook.Radius))
                    {
                        next.Consider(0, HookEventKind.Range, i);
                        continue;
                    }

                    float fraction = Room.Sweep(
                        hook.Tip,
                        hook.Tip + velocity * remaining,
                        hook.Radius,
                        out float2 normal);
                    if (math.lengthsq(normal) > 0)
                    {
                        next.Consider(fraction * remaining, HookEventKind.RoomWall, i, normal: normal);
                    }
                }

                for (int axis = 0; !IsRoom && axis < 2; axis++)
                {
                    if (math.abs(velocity[axis]) < 1e-8f)
                    {
                        continue;
                    }

                    float wall = math.sign(velocity[axis]) * hook.HalfBounds[axis];
                    float time = math.max(0, (wall - hook.Tip[axis]) / velocity[axis]);
                    next.Consider(time, HookEventKind.Wall, i, axis: axis);
                }

                for (int j = i + 1; j < _hooks.Length; j++)
                {
                    if (_hooks[j].Phase != HookPhase.Extending)
                    {
                        continue;
                    }

                    float2 relative = velocity - _hookVelocities[j];
                    float2 normal = math.normalizesafe(
                        _hooks[j].Tip - hook.Tip,
                        math.normalizesafe(relative, new float2(1, 0)));
                    if (math.dot(relative, normal) <= 1e-6f)
                    {
                        continue;
                    }

                    if (Geo2D.SweptCircle(
                        hook.Tip,
                        hook.Tip + relative * remaining,
                        hook.Radius,
                        _hooks[j].Tip,
                        _hooks[j].Radius,
                        out float fraction))
                    {
                        next.Consider(fraction * remaining, HookEventKind.Clash, i, j);
                    }
                }

                for (int j = 0; j < _heroes.Length; j++)
                {
                    if (j == i || !_heroes[j].Alive)
                    {
                        continue;
                    }

                    float2 relative = velocity - _heroVelocities[j];
                    if (Geo2D.SweptCircle(
                        hook.Tip,
                        hook.Tip + relative * remaining,
                        hook.Radius,
                        _heroes[j].Pos,
                        _heroes[j].Radius,
                        out float fraction))
                    {
                        next.Consider(fraction * remaining, HookEventKind.Hit, i, j);
                    }
                }

                if (hook.Speed > 0)
                {
                    float time = math.max(0, (hook.Range - hook.Travelled) / hook.Speed);
                    next.Consider(time, HookEventKind.Range, i);
                }
            }
        }

        private void ResolveHookEvent(HookStepEvent next, double time)
        {
            ref HookState hook = ref _hooks[next.First];
            switch (next.Kind)
            {
                case HookEventKind.Wall:
                    float2 velocity = _hookVelocities[next.First];
                    velocity[next.Axis] = -velocity[next.Axis];
                    RebaseHook(next.First, velocity, time);
                    break;
                case HookEventKind.RoomWall:
                    float2 incoming = _hookVelocities[next.First];
                    float2 reflected = incoming - 2 * math.dot(incoming, next.Normal) * next.Normal;
                    hook.Tip += next.Normal * 0.001f;
                    RebaseHook(next.First, reflected, time);
                    break;
                case HookEventKind.Clash:
                    float2 firstVelocity = _hookVelocities[next.First];
                    float2 secondVelocity = _hookVelocities[next.Second];
                    float2 normal = math.normalizesafe(
                        _hooks[next.Second].Tip - hook.Tip,
                        math.normalizesafe(firstVelocity - secondVelocity, new float2(1, 0)));
                    float impulse = math.dot(firstVelocity - secondVelocity, normal);
                    RebaseHook(next.First, firstVelocity - impulse * normal, time);
                    RebaseHook(next.Second, secondVelocity + impulse * normal, time);
                    _clashes.Add(new HookClash(
                        hook.OwnerId,
                        _hooks[next.Second].OwnerId,
                        (hook.Tip + _hooks[next.Second].Tip) * 0.5f,
                        time));
                    break;
                case HookEventKind.Hit:
                    ResolveHookHit(next.First, next.Second, time);
                    break;
                case HookEventKind.Waypoint:
                    hook.Tip = hook.Path.Get(hook.ReturnIndex);
                    hook.ReturnIndex--;
                    break;
                case HookEventKind.Release:
                    ReleaseHookPassenger(next.First, time);
                    break;
                case HookEventKind.Returned:
                    if (hook.Phase == HookPhase.Pulling)
                    {
                        ReleaseHookPassenger(next.First, time);
                    }

                    hook.Tip = _heroes[next.First].Pos;
                    hook.ReturnIndex = -1;
                    hook.Phase = HookPhase.Idle;
                    hook.TargetId = 0;
                    hook.Length = 0;
                    _heroes[next.First].HookCooldownEnd = time + _hookConfig.Cooldown;
                    break;
                case HookEventKind.Range:
                    HookSimulation.Turn(ref hook, HookPhase.Retracting, time);
                    break;
            }
        }
    }
}
