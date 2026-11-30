using System.Collections.Generic;
using Game.Core.Geometry;
using Game.Core.Hero;
using Game.Core.Match;
using Unity.Mathematics;

namespace Game.Core.Bots
{
    public sealed class BotBrain
    {
        private readonly Dictionary<uint, Observation> _observations = new();
        private RoomArena _room;
        private RoomNavigation _navigation;
        private uint _targetId;

        private struct Observation
        {
            public float2 Position;
            public float2 Velocity;
            public double Time;
            public bool Alive;
        }

        public bool Decide(MatchSimulation simulation, uint id, out float2 move, out float2 aim)
        {
            move = float2.zero;
            aim = float2.zero;
            if (!simulation.CanPlay || simulation.Room == null
                || !simulation.TryGetHero(id, out HeroState hero) || !hero.Alive || hero.IsPulled)
            {
                _observations.Clear();
                _targetId = 0;
                return false;
            }

            if (!ReferenceEquals(_room, simulation.Room))
            {
                _room = simulation.Room;
                _navigation = new RoomNavigation(_room, hero.Radius);
                _observations.Clear();
                _targetId = 0;
            }

            Observe(simulation);
            move = hero.Pos;
            HeroState target = default;
            float bestScore = float.PositiveInfinity;
            for (int i = 0; i < simulation.HeroCount; i++)
            {
                HeroState candidate = simulation.GetHero(i);
                if (candidate.Id == id || !candidate.Alive)
                {
                    continue;
                }

                float score = math.distance(hero.Pos, candidate.Pos)
                    + math.min(4, (float)candidate.Hp / math.max(1, hero.HookDamage)) * 1.5f;
                if (candidate.Id == _targetId)
                {
                    score -= 2;
                }

                if (BotCombat.HasClearShot(
                    _room,
                    hero.Pos,
                    candidate.Pos,
                    hero.HookRadius,
                    candidate.Radius))
                {
                    score -= 1.5f;
                }

                if (score < bestScore && _navigation.TryNext(hero.Pos, candidate.Pos, out float2 waypoint))
                {
                    target = candidate;
                    move = waypoint;
                    bestScore = score;
                }
            }

            _targetId = target.Id;
            if (target.Id == 0)
            {
                // Stop a previous pursuit, but keep evasion available without a reachable target.
                move = ChooseMovement(simulation, hero, target, move);
                return true;
            }

            float2 velocity = _observations[target.Id].Velocity;
            if (BotCombat.TryIntercept(
                hero.Pos,
                target.Pos,
                velocity,
                hero.HookSpeed,
                hero.HookRange,
                out float2 intercept))
            {
                float2 prediction = _room.Move(target.Pos, intercept, target.Radius);
                bool clearShot = BotCombat.HasClearShot(
                    _room,
                    hero.Pos,
                    prediction,
                    hero.HookRadius,
                    target.Radius);
                if (clearShot && math.distance(hero.Pos, prediction) <= hero.HookRange)
                {
                    aim = math.normalizesafe(prediction - hero.Pos);
                }
            }

            move = ChooseMovement(simulation, hero, target, move);
            return true;
        }

        private void Observe(MatchSimulation simulation)
        {
            for (int i = 0; i < simulation.HeroCount; i++)
            {
                HeroState hero = simulation.GetHero(i);
                float2 velocity = float2.zero;
                if (_observations.TryGetValue(hero.Id, out Observation previous))
                {
                    double elapsed = simulation.Time - previous.Time;
                    float2 displacement = hero.Pos - previous.Position;
                    if (elapsed == 0)
                    {
                        continue;
                    }

                    if (previous.Alive && hero.Alive && !hero.IsPulled && elapsed > 0 && elapsed <= 0.5
                        && math.length(displacement) <= simulation.HeroMoveSpeed * elapsed + 0.01)
                    {
                        velocity = displacement / (float)elapsed;
                    }
                }

                _observations[hero.Id] = new Observation
                {
                    Position = hero.Pos,
                    Velocity = velocity,
                    Time = simulation.Time,
                    Alive = hero.Alive
                };
            }
        }

        private float2 ChooseMovement(MatchSimulation simulation, HeroState hero, HeroState target, float2 waypoint)
        {
            float desiredDistance = hero.HookRange * 0.6f;
            bool retreat = simulation.Time < hero.HookCooldownEnd || hero.Hp <= target.HookDamage;
            if (retreat)
            {
                desiredDistance = hero.HookRange * 0.8f;
            }

            bool visible = target.Id != 0 && _room.Sweep(hero.Pos, target.Pos, hero.Radius) >= 1;
            float2 preferred = waypoint;
            if (visible)
            {
                float2 direction = math.normalizesafe(target.Pos - hero.Pos, new float2(1, 0));
                float2 tangent = new float2(-direction.y, direction.x);
                float side = 1;
                if (((int)(simulation.Time / 2) + hero.Id) % 2 == 0)
                {
                    side = -1;
                }

                preferred = target.Pos - direction * desiredDistance
                    + tangent * side * simulation.HeroMoveSpeed * BotCombat.DodgeHorizon;
            }

            preferred = _room.Move(hero.Pos, preferred, hero.Radius);
            float2 best = hero.Pos;
            float bestScore = MovementScore(simulation, hero, target, best, preferred, desiredDistance, visible);
            ConsiderMovement(
                simulation,
                hero,
                target,
                preferred,
                preferred,
                desiredDistance,
                visible,
                ref best,
                ref bestScore);
            bool lacksHookSpace = !_room.Contains(hero.Pos, math.max(hero.Radius, hero.HookRadius) + 0.02f);
            if (visible || Danger(simulation, hero, preferred) > 0 || lacksHookSpace)
            {
                for (int i = 0; i < 12; i++)
                {
                    float angle = i * (2 * math.PI / 12);
                    float2 direction = new float2(math.cos(angle), math.sin(angle));
                    float2 candidate = hero.Pos + direction * simulation.HeroMoveSpeed * BotCombat.DodgeHorizon;
                    candidate = _room.Move(hero.Pos, candidate, hero.Radius);
                    ConsiderMovement(
                        simulation,
                        hero,
                        target,
                        candidate,
                        preferred,
                        desiredDistance,
                        visible,
                        ref best,
                        ref bestScore);
                }
            }

            return best;
        }

        private void ConsiderMovement(
            MatchSimulation simulation,
            HeroState hero,
            HeroState target,
            float2 candidate,
            float2 preferred,
            float desiredDistance,
            bool visible,
            ref float2 best,
            ref float bestScore)
        {
            for (int i = 0; i < simulation.HeroCount; i++)
            {
                HeroState other = simulation.GetHero(i);
                if (other.Id != hero.Id && other.Alive
                    && Geo2D.SweptCircle(hero.Pos, candidate, hero.Radius, other.Pos, other.Radius, out float contact))
                {
                    bool leavingContact = contact == 0
                        && math.distancesq(candidate, other.Pos) > math.distancesq(hero.Pos, other.Pos);
                    if (!leavingContact)
                    {
                        return;
                    }
                }
            }

            float score = MovementScore(simulation, hero, target, candidate, preferred, desiredDistance, visible);
            if (score < bestScore)
            {
                best = candidate;
                bestScore = score;
            }
        }

        private float MovementScore(
            MatchSimulation simulation,
            HeroState hero,
            HeroState target,
            float2 candidate,
            float2 preferred,
            float desiredDistance,
            bool visible)
        {
            float score = Danger(simulation, hero, candidate) * 100;
            float2 endpoint = candidate;
            float distance = math.distance(hero.Pos, candidate);
            float travel = simulation.HeroMoveSpeed * BotCombat.DodgeHorizon;
            if (distance > travel)
            {
                endpoint = hero.Pos + math.normalizesafe(candidate - hero.Pos) * travel;
            }

            score += math.distance(endpoint, preferred) * 0.2f;
            float clearance = math.max(hero.Radius, hero.HookRadius) + 0.02f;
            if (!_room.Contains(endpoint, clearance))
            {
                // Range upgrades must not make a corner preferable to every usable firing position.
                score += 4;
            }

            if (visible)
            {
                score += math.abs(math.distance(endpoint, target.Pos) - desiredDistance);
            }

            return score;
        }

        private float Danger(MatchSimulation simulation, HeroState hero, float2 destination)
        {
            float risk = 0;
            for (int i = 0; i < simulation.HeroCount; i++)
            {
                if (simulation.GetHook(i).OwnerId == hero.Id)
                {
                    continue;
                }

                risk += BotCombat.Danger(
                    _room,
                    hero.Pos,
                    destination,
                    hero.Radius,
                    simulation.HeroMoveSpeed,
                    simulation.GetHook(i));
            }

            return risk;
        }
    }
}
