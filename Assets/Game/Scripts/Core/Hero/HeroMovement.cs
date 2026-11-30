using System;
using Game.Core.Geometry;
using Unity.Mathematics;

namespace Game.Core.Hero
{
    public static class HeroMovement
    {
        public static void Step(ref HeroState hero, float speed, Rect2 bounds, float dt)
        {
            Step(ref hero, speed, bounds, dt, 0);
        }

        public static void Step(
            ref HeroState hero,
            float speed,
            Rect2 bounds,
            float dt,
            float turnSpeed)
        {
            if (!math.isfinite(dt) || dt < 0 || !math.isfinite(speed) || speed < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(dt));
            }

            if (!hero.Alive || hero.IsPulled || hero.HookActive)
            {
                return;
            }

            if (hero.HasPendingThrow)
            {
                HeroFacing.Turn(ref hero, hero.PendingThrowDirection, turnSpeed, dt);
                return;
            }
            // A released hero may be outside its half and must stay there until a new move command.
            if (math.all(hero.Pos == hero.MoveTarget))
            {
                return;
            }

            hero.MoveTarget = Geo2D.ClampToRect(hero.MoveTarget, bounds);
            float2 delta = hero.MoveTarget - hero.Pos;
            if (!HeroFacing.IsAligned(hero.Facing, delta))
            {
                HeroFacing.Turn(ref hero, delta, turnSpeed, dt);
                if (turnSpeed > 0)
                {
                    return;
                }
            }

            float distance = math.length(delta);
            hero.Pos = distance <= speed * dt ? hero.MoveTarget :
                hero.Pos + math.normalizesafe(delta) * (speed * dt);
        }
    }
}
