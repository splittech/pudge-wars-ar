using Mirror;
using UnityEngine;

namespace Game.Net
{
    public sealed class LoadTargetNet : NetworkBehaviour
    {
        public static event System.Action<LoadTargetNet, double, Vector2, bool, bool> SnapshotObserved;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetObservers()
        {
            SnapshotObserved = null;
        }

        public int Index;
        private Vector2 _arenaPosition;
        public bool UseHalf { get; set; }
        public int ReceivedSnapshots { get; private set; }
        public double SnapshotTime { get; private set; }
        public float PackingError { get; private set; }
        public Vector2 ArenaPosition => _arenaPosition;

        public void SetServerPosition(Vector2 position)
        {
            HalfArenaSerialization.Validate(position);
            if (UseHalf)
            {
                var packed = new Vector2(
                    (float)new Unity.Mathematics.half(position.x),
                    (float)new Unity.Mathematics.half(position.y));
                PackingError = Vector2.Distance(position, packed);
            }

            _arenaPosition = position;
            ApplyPosition();
        }

        public override void OnStartClient()
        {
            ApplyPosition();
        }

        public void Publish()
        {
            SetSyncVarDirtyBit(1);
        }

        public override void OnSerialize(NetworkWriter writer, bool initialState)
        {
            if (initialState)
            {
                writer.WriteInt(Index);
            }

            writer.WriteBool(UseHalf);
            double time = NetworkTime.time;
            writer.WriteDouble(time);
            HalfArenaSerialization.Validate(_arenaPosition);
            if (UseHalf)
            {
                writer.WriteHalfArenaPosition(_arenaPosition);
            }
            else
            {
                writer.WriteVector2(_arenaPosition);
            }

            SnapshotObserved?.Invoke(this, time, _arenaPosition, initialState, true);
        }

        public override void OnDeserialize(NetworkReader reader, bool initialState)
        {
            int index = initialState ? reader.ReadInt() : Index;
            bool half = reader.ReadBool();
            double time = reader.ReadDouble();
            Vector2 point = half ? reader.ReadHalfArenaPosition() : reader.ReadVector2();
            HalfArenaSerialization.Validate(point);
            if (!double.IsFinite(time) || time < 0 || index < 0 || index >= 100)
            {
                throw new System.IO.InvalidDataException("Invalid load snapshot.");
            }

            Index = index;
            UseHalf = half;
            SnapshotTime = time;
            _arenaPosition = point;
            ReceivedSnapshots++;
            if (NetworkManager.singleton is LoadTestNetworkManager manager)
            {
                manager.DeliveredTargetSnapshots++;
            }

            ApplyPosition();
            SnapshotObserved?.Invoke(this, time, point, initialState, false);
        }

        private void ApplyPosition()
        {
            transform.localPosition = new Vector3(_arenaPosition.x, 0.5f, _arenaPosition.y);
        }
    }
}
