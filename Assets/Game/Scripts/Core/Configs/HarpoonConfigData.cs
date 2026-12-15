using System;

namespace Game.Core.Configs
{
    public readonly struct HarpoonConfigData
    {
        public readonly float Range;
        public readonly int Damage;
        public readonly double Cooldown;
        public readonly double MaximumRewind;
        public static HarpoonConfigData Default => new(12, 175, 2, 0.5);

        public HarpoonConfigData(float range = 12, int damage = 175, double cooldown = 2, double maximumRewind = 0.5)
        {
            if (!float.IsFinite(range) || range <= 0 || damage <= 0 || !double.IsFinite(cooldown)
                || cooldown <= 0 || !double.IsFinite(maximumRewind) || maximumRewind <= 0 || maximumRewind > 1)
            {
                throw new ArgumentOutOfRangeException(nameof(range));
            }

            Range = range;
            Damage = damage;
            Cooldown = cooldown;
            MaximumRewind = maximumRewind;
        }
    }
}
