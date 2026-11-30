using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace Game.Core.Geometry
{
    public sealed class RoomNavigation
    {
        private readonly RoomArena _room;
        private readonly float _radius;
        private readonly float2 _spacing;
        private readonly bool[] _walkable = new bool[4096];

        public RoomNavigation(RoomArena room, float radius)
        {
            _room = room;
            _radius = radius;
            _spacing = (room.Bounds.Max - room.Bounds.Min) / 64;
            for (int i = 0; i < _walkable.Length; i++)
            {
                _walkable[i] = room.Contains(Point(i), radius);
            }
        }

        public bool TryNext(float2 start, float2 goal, out float2 next)
        {
            next = start;
            if (!_room.Contains(start, _radius) || !_room.Contains(goal, _radius))
            {
                return false;
            }

            if (_room.Sweep(start, goal, _radius) >= 1)
            {
                next = goal;
                return true;
            }

            int source = Nearest(start);
            int destination = Nearest(goal);
            if (source < 0 || destination < 0)
            {
                return false;
            }

            var costs = new float[4096];
            var parents = new int[4096];
            var open = new SortedSet<(float Cost, int Index)>();
            for (int i = 0; i < costs.Length; i++)
            {
                costs[i] = float.PositiveInfinity;
                parents[i] = -1;
            }

            costs[source] = 0;
            open.Add((math.distance(Point(source), goal), source));
            while (open.Count > 0)
            {
                (float Cost, int Index) current = open.Min;
                open.Remove(current);
                int index = current.Index;
                if (index == destination)
                {
                    int waypoint = destination;
                    while (parents[waypoint] >= 0 && parents[waypoint] != source)
                    {
                        waypoint = parents[waypoint];
                    }

                    next = Point(waypoint);
                    if (_room.Sweep(start, next, _radius) < 1)
                    {
                        next = Point(source);
                    }

                    return true;
                }

                for (int y = -1; y <= 1; y++)
                {
                    for (int x = -1; x <= 1; x++)
                    {
                        int column = index % 64 + x;
                        int row = index / 64 + y;
                        if ((x == 0 && y == 0) || column < 0 || column >= 64 || row < 0 || row >= 64)
                        {
                            continue;
                        }

                        int neighbor = row * 64 + column;
                        if (!_walkable[neighbor] || _room.Sweep(Point(index), Point(neighbor), _radius) < 1)
                        {
                            continue;
                        }

                        float candidate = costs[index] + math.distance(Point(index), Point(neighbor));
                        if (candidate >= costs[neighbor])
                        {
                            continue;
                        }

                        float heuristic = math.distance(Point(neighbor), goal);
                        open.Remove((costs[neighbor] + heuristic, neighbor));
                        costs[neighbor] = candidate;
                        parents[neighbor] = index;
                        open.Add((candidate + heuristic, neighbor));
                    }
                }
            }

            return false;
        }

        private int Nearest(float2 point)
        {
            int best = -1;
            float distance = float.PositiveInfinity;
            for (int i = 0; i < _walkable.Length; i++)
            {
                float candidate = math.distancesq(point, Point(i));
                if (_walkable[i] && candidate < distance && _room.Sweep(point, Point(i), _radius) >= 1)
                {
                    best = i;
                    distance = candidate;
                }
            }

            return best;
        }

        private float2 Point(int index)
        {
            return _room.Bounds.Min + new float2(index % 64 + 0.5f, index / 64 + 0.5f) * _spacing;
        }
    }
}
