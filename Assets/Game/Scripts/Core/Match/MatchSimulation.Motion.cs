using System;
using Game.Core.Geometry;
using Game.Core.Hero;
using Game.Core.Hook;
using Unity.Mathematics;

namespace Game.Core.Match
{
    public sealed partial class MatchSimulation
    {
        private float2[] _heroStartPositions = Array.Empty<float2>();
        private float2[] _heroVelocities = Array.Empty<float2>();
        private float2[] _hookVelocities = Array.Empty<float2>();

        private void PrepareHeroMotion(float dt)
        {
            if (_heroVelocities.Length != _heroes.Length)
            {
                Array.Resize(ref _heroStartPositions, _heroes.Length);
                Array.Resize(ref _heroVelocities, _heroes.Length);
                Array.Resize(ref _hookVelocities, _heroes.Length);
            }

            for (int i = 0; i < _heroes.Length; i++)
            {
                HeroState previous = _heroes[i];
                _heroStartPositions[i] = previous.Pos;
                HeroMovement.Step(
                    ref _heroes[i],
                    _heroConfig.MoveSpeed,
                    MovementBounds(previous.Pos, previous.Radius),
                    dt,
                    _heroConfig.TurnSpeed);
                _heroes[i].Pos = HeroCollision.Move(previous, _heroes[i].Pos, _heroes);
                _heroes[i].Pos = MoveInRoom(previous.Pos, _heroes[i].Pos, previous.Radius);
                _heroVelocities[i] = (_heroes[i].Pos - previous.Pos) / dt;
            }

            for (int i = 0; i < _heroes.Length; i++)
            {
                _heroes[i].Pos = _heroStartPositions[i];
            }
        }

        private void PrepareHookMotion(float remaining, ref HookStepEvent next)
        {
            for (int i = 0; i < _heroes.Length; i++)
            {
                if (_heroes[i].IsPulled || !_heroes[i].Alive)
                {
                    _heroVelocities[i] = float2.zero;
                }
            }

            for (int i = 0; i < _hooks.Length; i++)
            {
                ref HookState hook = ref _hooks[i];
                _hookVelocities[i] = float2.zero;
                if (hook.Phase == HookPhase.Idle)
                {
                    continue;
                }

                if (hook.Phase == HookPhase.Extending)
                {
                    _hookVelocities[i] = hook.Dir * hook.Speed;
                    continue;
                }

                float2 destination = _heroes[i].Pos;
                if (hook.ReturnIndex >= 0)
                {
                    destination = hook.Path.Get(hook.ReturnIndex);
                    float time = math.distance(hook.Tip, destination) / hook.Speed;
                    next.Consider(time, HookEventKind.Waypoint, i);
                }

                _hookVelocities[i] = math.normalizesafe(destination - hook.Tip) * hook.Speed;
                int passenger = Find(hook.TargetId);
                if (hook.Phase == HookPhase.Pulling && passenger >= 0)
                {
                    _heroVelocities[passenger] = _hookVelocities[i];
                }
            }

            // Return events win ties so a hit at delivery time sees the released passenger.
            for (int i = 0; i < _hooks.Length; i++)
            {
                ref HookState hook = ref _hooks[i];
                if (hook.Phase != HookPhase.Pulling && hook.Phase != HookPhase.Retracting)
                {
                    continue;
                }

                bool finalLeg = hook.ReturnIndex < 0;
                if (hook.ReturnIndex == 0 && math.distancesq(hook.Path.Get(0), _heroes[i].Pos) < 1e-10f)
                {
                    finalLeg = true;
                }

                float2 velocity = _hookVelocities[i];
                if (finalLeg && Geo2D.SweptCircle(
                    hook.Tip,
                    hook.Tip + (velocity - _heroVelocities[i]) * remaining,
                    hook.Radius,
                    _heroes[i].Pos,
                    _heroes[i].Radius,
                    out float fraction))
                {
                    next.Consider(fraction * remaining, HookEventKind.Returned, i);
                }

                int passenger = Find(hook.TargetId);
                if (hook.Phase != HookPhase.Pulling || passenger < 0)
                {
                    continue;
                }

                HeroState hero = _heroes[passenger];
                float2 destination = hero.Pos + velocity * remaining;
                float2 allowed = MoveInRoom(hero.Pos, destination, hero.Radius);
                if (math.distancesq(allowed, destination) > 1e-10f)
                {
                    float time = math.distance(hero.Pos, allowed) / hook.Speed;
                    next.Consider(time, HookEventKind.Release, i);
                }

                for (int j = 0; j < _heroes.Length; j++)
                {
                    if (j == passenger || !_heroes[j].Alive)
                    {
                        continue;
                    }

                    float2 relative = velocity - _heroVelocities[j];
                    if (math.dot(hero.Pos - _heroes[j].Pos, relative) >= 0)
                    {
                        continue;
                    }

                    if (Geo2D.SweptCircle(
                        hero.Pos,
                        hero.Pos + relative * remaining,
                        hero.Radius,
                        _heroes[j].Pos,
                        _heroes[j].Radius,
                        out float contact))
                    {
                        next.Consider(contact * remaining, HookEventKind.Release, i);
                    }
                }
            }
        }

        private void AdvanceHookMotion(float dt, double time)
        {
            for (int i = 0; i < _heroes.Length; i++)
            {
                _heroes[i].Pos += _heroVelocities[i] * dt;
            }

            for (int i = 0; i < _hooks.Length; i++)
            {
                ref HookState hook = ref _hooks[i];
                hook.Tip += _hookVelocities[i] * dt;
                if (hook.Phase == HookPhase.Extending)
                {
                    float distance = hook.Speed * dt;
                    hook.Length += distance;
                    hook.Travelled += distance;
                }
                else if (hook.Phase != HookPhase.Idle)
                {
                    hook.SampleTime = time;
                }
            }
        }

        private void ReleaseHookPassenger(int index, double time)
        {
            ref HookState hook = ref _hooks[index];
            int passenger = Find(hook.TargetId);
            if (passenger >= 0)
            {
                _heroes[passenger].IsPulled = false;
                _heroes[passenger].MoveTarget = _heroes[passenger].Pos;
                _heroVelocities[passenger] = float2.zero;
            }

            DetachHook(index, time);
        }
    }
}
