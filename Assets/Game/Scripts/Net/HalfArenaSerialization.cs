using System.IO;
using Mirror;
using Unity.Mathematics;
using UnityEngine;

namespace Game.Net
{
    public static class HalfArenaSerialization
    {
        public const float MaximumError = 0.045f;

        public static void Validate(Vector2 point)
        {
            if (!SessionSerialization.Finite(point) || Mathf.Abs(point.x) > 100 || Mathf.Abs(point.y) > 100)
            {
                throw new InvalidDataException("Arena coordinates must be finite and within [-100,100].");
            }
        }

        public static void WriteHalfArenaPosition(this NetworkWriter writer, Vector2 point)
        {
            Validate(point);
            writer.WriteUShort(new half(point.x).value);
            writer.WriteUShort(new half(point.y).value);
        }

        public static Vector2 ReadHalfArenaPosition(this NetworkReader reader)
        {
            var x = new half { value = reader.ReadUShort() };
            var y = new half { value = reader.ReadUShort() };
            var point = new Vector2((float)x, (float)y);
            Validate(point);
            return point;
        }
    }
}
