using System.Collections.Generic;
using Game.Core.Match;
using UnityEngine;

namespace Game.Net
{
    public sealed class MatchStateSink : IMatchStateSink
    {
        private readonly Dictionary<uint, HeroNet> _heroes = new(4);

        public void Register(HeroNet hero) => _heroes.Add(hero.SessionPlayerId, hero);
        public void Unregister(uint playerId) => _heroes.Remove(playerId);

        public void Apply(MatchSimulation simulation)
        {
            foreach (var result in simulation.HarpoonResults)
            {
                if (_heroes.TryGetValue(result.Request.PlayerId, out HeroNet owner) && owner != null)
                {
                    owner.PublishHarpoon(result);
                }
            }
            for (int i = 0; i < simulation.HeroCount; i++)
            {
                var state = simulation.GetHero(i);
                if (_heroes.TryGetValue(state.Id, out HeroNet hero) && hero != null)
                {
                    hero.ApplyServerState(state);
                    hero.PublishMovement(simulation.TickCount, simulation.Time, state);
                    var hook = simulation.GetHook(i);
                    uint targetNetId = _heroes.TryGetValue(hook.TargetId, out HeroNet target) && target != null
                        ? target.netId : 0;
                    HookNetState netHook = HookNetState.FromSimulation(hook, targetNetId);
                    if (simulation.IsRoom && hook.Phase == Game.Core.Hook.HookPhase.Extending)
                    {
                        netHook.Origin = new Vector2(hook.Tip.x, hook.Tip.y);
                        netHook.StartTime = simulation.Time;
                        netHook.HalfBounds = Vector2.zero;
                    }

                    hero.ApplyServerHook(netHook, hook.Speed, hook.Range);
                }
            }
            foreach (var hit in simulation.Hits)
            {
                if (_heroes.TryGetValue(hit.OwnerId, out HeroNet owner) && owner != null)
                {
                    owner.RpcHookHit(new Vector2(hit.Position.x, hit.Position.y));
                }
            }

            foreach (var clash in simulation.Clashes)
            {
                Vector2 position = new(clash.Position.x, clash.Position.y);
                if (_heroes.TryGetValue(clash.FirstOwnerId, out HeroNet first) && first != null)
                {
                    first.RpcHookClash(position);
                }

                if (_heroes.TryGetValue(clash.SecondOwnerId, out HeroNet second) && second != null)
                {
                    second.RpcHookClash(position);
                }
            }
            if (simulation.Rules != null)
            {
                foreach (var death in simulation.Deaths)
                {
                    MatchStateNet.Active?.RpcKill(new KillNotice { KillerId = death.KillerId, VictimId = death.HeroId });
                }
            }
        }
    }
}
