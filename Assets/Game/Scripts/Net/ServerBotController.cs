using System.Collections.Generic;
using Game.Core.Bots;
using Game.Core.Economy;
using Game.Core.Match;
using Unity.Mathematics;

namespace Game.Net
{
    public sealed class ServerBotController
    {
        private readonly MatchSimulation _simulation;
        private readonly ServerPlayerCommands _commands;
        private readonly Dictionary<uint, BotBrain> _brains = new();
        private double _nextDecision;

        public ServerBotController(MatchSimulation simulation, ServerPlayerCommands commands)
        {
            _simulation = simulation;
            _commands = commands;
        }

        public void Register(uint id)
        {
            _brains.Add(id, new BotBrain());
        }

        public void Unregister(uint id)
        {
            _brains.Remove(id);
        }

        public void Step(double now)
        {
            if (!_simulation.CanPlay || now < _nextDecision)
            {
                return;
            }

            _nextDecision = now + 0.2;
            foreach (var entry in _brains)
            {
                if (!entry.Value.Decide(_simulation, entry.Key, out float2 move, out float2 aim))
                {
                    continue;
                }

                if (_simulation.TryGetHero(entry.Key, out var hero) && hero.HasPendingThrow)
                {
                    continue;
                }

                _commands.TryMove(entry.Key, move, now, true, out _);
                if (math.lengthsq(aim) > 0)
                {
                    _commands.TryThrow(entry.Key, aim, now, true, out _);
                }

                _simulation.TryBuyUpgrade(entry.Key, UpgradeId.Hook, out _);
            }
        }
    }
}
