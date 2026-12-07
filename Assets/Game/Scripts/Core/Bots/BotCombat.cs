using Game.Core.Geometry;
using Game.Core.Hook;
using Unity.Mathematics;

namespace Game.Core.Bots
{
    public static class BotCombat
    {
        public const float PredictionHorizon = 1f;
        public const float DodgeHorizon = 0.6f;

        public static bool HasClearShot(
            RoomArena room,
            float2 origin,
            float2 target,
            float hookRadius,
            float targetRadius)
        {
            if (room == null || !room.Contains(origin, hookRadius)
                || !math.all(math.isfinite(target)) || !math.isfinite(targetRadius) || targetRadius < 0)
            {
                return false;
            }

            if (!Geo2D.SweptCircle(
                origin,
                target,
                hookRadius,
                target,
                targetRadius,
                out float contact))
            {
                return false;
            }

            // The target is hit before its center; a wall after that contact cannot block the shot.
            return room.Sweep(origin, target, hookRadius) >= contact;
        }

        public static bool TryIntercept(
            float2 origin,
            float2 target,
            float2 velocity,
            float speed,
            float range,
            out float2 point)
        {
            point = target;
            if (speed <= 0 || range <= 0)
            {
                return false;
            }

            float2 offset = target - origin;
            float a = math.lengthsq(velocity) - speed * speed;
            float b = 2 * math.dot(offset, velocity);
            float c = math.lengthsq(offset);
            float time;
            if (math.abs(a) < 0.0001f)
            {
                if (math.abs(b) < 0.0001f)
                {
                    return false;
                }

                time = -c / b;
            }
            else
            {
                float discriminant = b * b - 4 * a * c;
                if (discriminant < 0)
                {
                    return false;
                }

                float root = math.sqrt(discriminant);
                float first = (-b - root) / (2 * a);
                float second = (-b + root) / (2 * a);
                time = float.PositiveInfinity;
                if (first > 0)
                {
                    time = first;
                }

                if (second > 0)
                {
                    time = math.min(time, second);
                }
            }

            if (!math.isfinite(time) || time <= 0 || time > PredictionHorizon || time * speed > range)
            {
                return false;
            }

            point = target + velocity * time;
            return true;
        }

        public static float Danger(
            RoomArena room,
            float2 position,
            float2 destination,
            float radius,
            float moveSpeed,
            HookState hook)
        {
            if (hook.Phase != HookPhase.Extending || hook.Speed <= 0)
            {
                return 0;
            }

            float horizon = math.min(DodgeHorizon, math.max(0, hook.Range - hook.Travelled) / hook.Speed);
            float2 hookVelocity = hook.Dir * hook.Speed;
            horizon *= room.Sweep(hook.Tip, hook.Tip + hookVelocity * horizon, hook.Radius);
            if (horizon <= 0)
            {
                return 0;
            }

            float2 offset = destination - position;
            float travelTime = 0;
            float2 velocity = float2.zero;
            if (moveSpeed > 0 && math.lengthsq(offset) > 0.0001f)
            {
                travelTime = math.min(horizon, math.length(offset) / moveSpeed);
                velocity = math.normalizesafe(offset) * moveSpeed;
            }

            float combinedRadius = radius + hook.Radius + 0.15f;
            float risk = SegmentDanger(position - hook.Tip, velocity - hookVelocity, travelTime, combinedRadius);
            if (travelTime < horizon)
            {
                float2 remainingOffset = position + velocity * travelTime - hook.Tip - hookVelocity * travelTime;
                risk = math.max(risk, SegmentDanger(remainingOffset, -hookVelocity, horizon - travelTime, combinedRadius));
            }

            return risk;
        }

        private static float SegmentDanger(float2 offset, float2 velocity, float duration, float radius)
        {
            float time = 0;
            float speedSquared = math.lengthsq(velocity);
            if (speedSquared > 0.0001f)
            {
                time = math.clamp(-math.dot(offset, velocity) / speedSquared, 0, duration);
            }

            float distance = math.length(offset + velocity * time);
            return math.max(0, 1.5f - distance / radius);
        }
    }
}
