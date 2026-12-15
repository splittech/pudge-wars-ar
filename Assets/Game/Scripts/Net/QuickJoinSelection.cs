using System;
using System.Collections.Generic;
using Game.Core.Match;

namespace Game.Net
{
    public static class QuickJoinSelection
    {
        public static bool TrySelect(IReadOnlyList<LanServer> servers, GameMode mode, double now,
            ISet<long> attempted, out LanServer selected)
        {
            selected = default;
            bool found = false;
            foreach (LanServer server in servers)
            {
                if (server.Protocol != Game.Core.NetworkProtocol.ProtocolVersion || server.Mode != mode
                    || server.Phase != MatchPhase.Lobby || server.HasPassword || server.Occupied >= 4
                    || now < server.LastSeen || now - server.LastSeen >= LanServerList.ExpirySeconds
                    || attempted.Contains(server.Id))
                {
                    continue;
                }

                int order = string.Compare(server.Address, selected.Address, StringComparison.Ordinal);
                if (!found || order < 0 || (order == 0 && server.Id < selected.Id))
                {
                    selected = server;
                    found = true;
                }
            }

            return found;
        }
    }

    public sealed class LobbyAutoFill
    {
        public double Deadline { get; private set; }
        public bool HasFilled { get; private set; }

        public bool Advance(double now, bool enabled, bool lobby, bool hasHumans)
        {
            if (!enabled || !lobby || !hasHumans || !double.IsFinite(now))
            {
                Deadline = 0;
                HasFilled = false;
                return false;
            }

            if (Deadline == 0)
            {
                Deadline = now + 30;
            }

            if (HasFilled || now < Deadline)
            {
                return false;
            }

            HasFilled = true;
            return true;
        }
    }
}
