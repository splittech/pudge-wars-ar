using System;
using System.Collections.Generic;

namespace Game.Net
{
    public readonly struct LanServer
    {
        public readonly long Id;
        public readonly string Address;
        public readonly double LastSeen;
        public readonly int Protocol;
        public readonly Game.Core.Match.GameMode Mode;
        public readonly Game.Core.Match.MatchPhase Phase;
        public readonly byte Occupied;
        public readonly bool HasPassword;

        public LanServer(long id, string address, double lastSeen,
            int protocol = Game.Core.NetworkProtocol.ProtocolVersion,
            Game.Core.Match.GameMode mode = Game.Core.Match.GameMode.TeamDuel,
            Game.Core.Match.MatchPhase phase = Game.Core.Match.MatchPhase.Lobby,
            byte occupied = 0, bool hasPassword = false)
        {
            Id = id;
            Address = address;
            LastSeen = lastSeen;
            Protocol = protocol;
            Mode = mode;
            Phase = phase;
            Occupied = occupied;
            HasPassword = hasPassword;
        }
    }

    public sealed class LanServerList
    {
        public const double ExpirySeconds = 10;
        public const int Capacity = 32;
        private readonly List<LanServer> _servers = new();
        public IReadOnlyList<LanServer> Servers => _servers;

        public void Clear() => _servers.Clear();

        public void Observe(long id, string address, double now,
            int protocol = Game.Core.NetworkProtocol.ProtocolVersion,
            Game.Core.Match.GameMode mode = Game.Core.Match.GameMode.TeamDuel,
            Game.Core.Match.MatchPhase phase = Game.Core.Match.MatchPhase.Lobby,
            byte occupied = 0, bool hasPassword = false)
        {
            if (!Ipv4Endpoint.TryValidate(address, out string validAddress) || !double.IsFinite(now))
            {
                return;
            }

            for (int i = 0; i < _servers.Count; i++)
            {
                if (_servers[i].Id != id)
                {
                    continue;
                }

                _servers[i] = new LanServer(id, validAddress, now, protocol, mode, phase, occupied, hasPassword);
                return;
            }
            if (_servers.Count < Capacity)
            {
                _servers.Add(new LanServer(id, validAddress, now, protocol, mode, phase, occupied, hasPassword));
            }
        }

        public void RemoveExpired(double now) =>
            _servers.RemoveAll(server => now - server.LastSeen >= ExpirySeconds);
    }
}
