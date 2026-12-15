using System.Collections.Generic;
using System.Diagnostics;
using Game.Core.Geometry;
using Mirror;
using Unity.Mathematics;

namespace Game.Net
{
    public sealed class ArenaInterestManagement : InterestManagement
    {
        public ArenaInterestMode Mode { get; set; } = ArenaInterestMode.Grid;
        public float Radius { get; set; } = 30;
        public double Interval { get; set; } = 0.25;
        public long Rebuilds { get; private set; }
        public double TotalMilliseconds { get; private set; }
        private double _nextRebuild;
        private readonly Dictionary<int, int2> _observerCells = new();

        public override bool OnCheckObserver(NetworkIdentity identity, NetworkConnectionToClient observer)
        {
            if (observer == null || !observer.isReady || observer.identity == null)
            {
                return false;
            }

            if (identity.connectionToClient == observer || !identity.TryGetComponent(out LoadTargetNet target))
            {
                return true;
            }

            if (!observer.identity.TryGetComponent(out LoadObserverNet player))
            {
                return false;
            }

            var origin = new float2(player.ArenaPosition.x, player.ArenaPosition.y);
            var point = new float2(target.ArenaPosition.x, target.ArenaPosition.y);
            if (Mode == ArenaInterestMode.Grid)
            {
                int2 cell = ArenaInterest.Cell(origin);
                if (_observerCells.TryGetValue(observer.connectionId, out int2 previous))
                {
                    cell = ArenaInterest.StableCell(origin, previous);
                }

                _observerCells[observer.connectionId] = cell;
                return ArenaInterest.VisibleFromCell(cell, point, identity.observers.ContainsKey(observer.connectionId));
            }

            return ArenaInterest.Visible(origin, point, Mode, Radius, identity.observers.ContainsKey(observer.connectionId));
        }

        public override void OnRebuildObservers(NetworkIdentity identity, HashSet<NetworkConnectionToClient> observers)
        {
            foreach (NetworkConnectionToClient connection in NetworkServer.connections.Values)
            {
                if (OnCheckObserver(identity, connection))
                {
                    observers.Add(connection);
                }
            }
        }

        private void Update()
        {
            if (!NetworkServer.active || NetworkTime.time < _nextRebuild)
            {
                return;
            }

            _nextRebuild = NetworkTime.time + System.Math.Max(0.01, Interval);
            long start = Stopwatch.GetTimestamp();
            RebuildAll();
            TotalMilliseconds += (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;
            Rebuilds++;
        }

        public override void ResetState()
        {
            _observerCells.Clear();
            _nextRebuild = 0;
            Rebuilds = 0;
            TotalMilliseconds = 0;
        }
    }
}
