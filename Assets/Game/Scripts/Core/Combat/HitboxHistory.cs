using System;
using System.Collections.Generic;
using Game.Core.Hero;
using Unity.Mathematics;

namespace Game.Core.Combat
{
    public struct HistoricalHero
    {
        public uint Id;
        public uint SpawnId;
        public float2 Position;
        public float Radius;
        public bool Alive;
    }

    public sealed class HitboxHistory
    {
        public const int Capacity = 32;
        private sealed class Frame
        {
            public double Time;
            public HistoricalHero[] Heroes = new HistoricalHero[4];
            public int Count;
        }

        private readonly Frame[] _frames = new Frame[Capacity];
        private int _next;
        private int _count;

        public HitboxHistory()
        {
            for (int i = 0; i < Capacity; i++)
            {
                _frames[i] = new Frame();
            }
        }

        public void Clear()
        {
            _count = 0;
            _next = 0;
        }

        public void Record(double time, IReadOnlyList<HeroState> heroes)
        {
            if (!double.IsFinite(time) || time < 0 || (_count > 0 && time <= At(_count - 1).Time))
            {
                throw new ArgumentOutOfRangeException(nameof(time));
            }

            Frame frame = _frames[_next];
            if (frame.Heroes.Length < heroes.Count)
            {
                Array.Resize(ref frame.Heroes, heroes.Count);
            }

            frame.Time = time;
            frame.Count = heroes.Count;
            for (int i = 0; i < heroes.Count; i++)
            {
                HeroState hero = heroes[i];
                frame.Heroes[i] = new HistoricalHero
                {
                    Id = hero.Id,
                    SpawnId = hero.SpawnId,
                    Position = hero.Pos,
                    Radius = hero.Radius,
                    Alive = hero.Alive
                };
            }

            _next = (_next + 1) % Capacity;
            _count = Math.Min(Capacity, _count + 1);
        }

        public bool TrySample(double time, List<HistoricalHero> result)
        {
            result.Clear();
            if (!double.IsFinite(time) || _count == 0 || time < At(0).Time || time > At(_count - 1).Time)
            {
                return false;
            }

            Frame before = At(0);
            Frame after = before;
            for (int i = 0; i < _count; i++)
            {
                after = At(i);
                if (after.Time >= time)
                {
                    break;
                }

                before = after;
            }

            float fraction = 0;
            if (after.Time > before.Time)
            {
                fraction = (float)((time - before.Time) / (after.Time - before.Time));
            }

            for (int i = 0; i < after.Count; i++)
            {
                HistoricalHero next = after.Heroes[i];
                if (time == after.Time)
                {
                    result.Add(next);
                    continue;
                }

                for (int j = 0; j < before.Count; j++)
                {
                    HistoricalHero previous = before.Heroes[j];
                    if (previous.Id != next.Id || previous.SpawnId != next.SpawnId || previous.Alive != next.Alive)
                    {
                        continue;
                    }

                    next.Position = math.lerp(previous.Position, next.Position, fraction);
                    next.Radius = math.lerp(previous.Radius, next.Radius, fraction);
                    result.Add(next);
                    break;
                }
            }

            return true;
        }

        private Frame At(int index)
        {
            return _frames[(_next - _count + index + Capacity) % Capacity];
        }
    }
}
