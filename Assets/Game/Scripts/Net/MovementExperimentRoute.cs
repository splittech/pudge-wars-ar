using System;
using UnityEngine;

namespace Game.Net
{
    public sealed class MovementExperimentRoute
    {
        private int _lastStage = -1;

        public void Reset()
        {
            _lastStage = -1;
        }

        public bool TryTarget(double elapsed, Vector2 origin, Vector2 current, out Vector2 target)
        {
            target = default;
            if (!double.IsFinite(elapsed) || elapsed < 0)
            {
                return false;
            }

            int cycle = (int)Math.Floor(elapsed / 20);
            double time = elapsed % 20;
            int stage = 0;
            if (time >= 12)
            {
                stage = 5;
                target = origin;
            }
            else if (time >= 6)
            {
                stage = 4;
                target = origin + Vector2.down * 100;
            }
            else if (time >= 4)
            {
                stage = 3;
                target = origin + Vector2.down * 4;
            }
            else if (time >= 3)
            {
                stage = 2;
                target = current;
            }
            else if (time >= 1)
            {
                stage = 1;
                target = origin + Vector2.up * 4;
            }

            int key = cycle * 6 + stage;
            if (key == _lastStage)
            {
                return false;
            }

            _lastStage = key;
            return stage != 0;
        }
    }
}
