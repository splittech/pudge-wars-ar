using Unity.Mathematics;

namespace Game.Core.Hero
{
    public static class HeroFacing
    {
        public static bool IsAligned(float2 facing, float2 direction)
        {
            return math.dot(math.normalizesafe(facing), math.normalizesafe(direction)) >= 0.999999f;
        }

        public static void Turn(ref HeroState hero, float2 direction, float degreesPerSecond, float dt)
        {
            float2 target = math.normalizesafe(direction, new float2(1, 0));
            float2 facing = math.normalizesafe(hero.Facing, target);
            float angle = math.atan2(
                facing.x * target.y - facing.y * target.x,
                math.dot(facing, target));
            float step = math.radians(degreesPerSecond) * dt;
            if (degreesPerSecond == 0 || math.abs(angle) <= step)
            {
                hero.Facing = target;
                return;
            }

            float rotation = math.clamp(angle, -step, step);
            math.sincos(rotation, out float sine, out float cosine);
            hero.Facing = new float2(
                facing.x * cosine - facing.y * sine,
                facing.x * sine + facing.y * cosine);
        }
    }
}
