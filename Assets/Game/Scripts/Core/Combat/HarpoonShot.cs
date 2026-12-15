using System.Collections.Generic;
using Game.Core.Geometry;
using Unity.Mathematics;

namespace Game.Core.Combat
{
    public enum HarpoonMode : byte
    {
        Projectile,
        Instant,
        Rewind
    }

    public struct HarpoonRequest
    {
        public uint PlayerId;
        public uint RequestId;
        public uint Epoch;
        public float2 Direction;
        public double ViewTime;
    }

    public struct HarpoonResult
    {
        public HarpoonRequest Request;
        public bool Accepted;
        public string Reason;
        public uint TargetId;
        public float2 Origin;
        public float2 End;
        public double ServerTime;
        public int DamageApplied;
    }

    public static class HarpoonRay
    {
        public static uint Cast(
            float2 origin,
            float2 direction,
            float range,
            uint owner,
            IReadOnlyList<HistoricalHero> heroes,
            RoomArena room,
            out float2 end)
        {
            float2 destination = origin + math.normalizesafe(direction) * range;
            float nearest = room == null ? 1 : room.Sweep(origin, destination, 0);
            uint target = 0;
            foreach (HistoricalHero hero in heroes)
            {
                if (!hero.Alive || hero.Id == owner)
                {
                    continue;
                }

                if (Geo2D.SweptCircle(origin, destination, 0, hero.Position, hero.Radius, out float fraction)
                    && (fraction < nearest || (fraction == nearest && room == null && target == 0)))
                {
                    nearest = fraction;
                    target = hero.Id;
                }
            }

            end = math.lerp(origin, destination, nearest);
            return target;
        }
    }
}
