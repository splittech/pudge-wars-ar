using System.Collections.Generic;
using Game.Core.Combat;
using Game.Core.Configs;
using Game.Core.Events;
using Game.Core.Geometry;
using Unity.Mathematics;

namespace Game.Core.Match
{
    public sealed partial class MatchSimulation
    {
        private sealed class HarpoonController
        {
            public uint Epoch;
            public uint LastRequest;
            public double CooldownEnd;
            public bool Pending;
        }

        private readonly HitboxHistory _hitboxHistory = new();
        private readonly List<HistoricalHero> _historicalHeroes = new(4);
        private readonly Dictionary<uint, HarpoonController> _harpoonControllers = new();
        private readonly Queue<HarpoonRequest> _harpoonQueue = new();
        private readonly List<HarpoonResult> _harpoonResults = new();
        private HarpoonConfigData _harpoonConfig;
        private RoomArena _harpoonBounds;
        public HarpoonMode HarpoonMode { get; private set; }
        public IReadOnlyList<HarpoonResult> HarpoonResults => _harpoonResults;

        public void ConfigureHarpoon(HarpoonMode mode, HarpoonConfigData config)
        {
            if (Rules?.Phase == MatchPhase.Playing || !System.Enum.IsDefined(typeof(HarpoonMode), mode) || config.Range <= 0)
            {
                throw new System.InvalidOperationException("Configure laboratory weapons before Playing.");
            }

            HarpoonMode = mode;
            _harpoonConfig = config;
            float2 half = _arena.Size * 0.5f;
            _harpoonBounds = new RoomArena(new[]
            {
                new float2(-half.x, -half.y), new float2(half.x, -half.y),
                new float2(half.x, half.y), new float2(-half.x, half.y)
            });
        }

        public void SetHarpoonEpoch(uint playerId, uint epoch)
        {
            if (!_harpoonControllers.TryGetValue(playerId, out HarpoonController controller))
            {
                controller = new HarpoonController();
                _harpoonControllers.Add(playerId, controller);
            }

            controller.Epoch = epoch;
            controller.LastRequest = 0;
            controller.Pending = false;
        }

        public double HarpoonCooldown(uint playerId)
        {
            return _harpoonControllers.TryGetValue(playerId, out HarpoonController controller) ? controller.CooldownEnd : 0;
        }

        public bool QueueHarpoon(HarpoonRequest request, out string reason)
        {
            reason = string.Empty;
            if (HarpoonMode == HarpoonMode.Projectile || !_harpoonControllers.TryGetValue(request.PlayerId, out HarpoonController controller)
                || request.Epoch == 0 || request.Epoch != controller.Epoch)
            {
                reason = "Stale session epoch";
                return false;
            }

            if (request.RequestId == 0 || request.RequestId <= controller.LastRequest)
            {
                reason = "Stale request ID";
                return false;
            }

            controller.LastRequest = request.RequestId;
            if (controller.Pending || _harpoonQueue.Count >= 32)
            {
                reason = "Harpoon request already pending";
                return false;
            }

            controller.Pending = true;
            _harpoonQueue.Enqueue(request);
            return true;
        }

        private void StepHarpoons()
        {
            if (HarpoonMode == HarpoonMode.Projectile)
            {
                return;
            }

            _hitboxHistory.Record(Time, _heroes);
            while (_harpoonQueue.Count > 0)
            {
                HarpoonRequest request = _harpoonQueue.Dequeue();
                HarpoonController controller = _harpoonControllers[request.PlayerId];
                controller.Pending = false;
                var result = new HarpoonResult { Request = request, ServerTime = Time, Reason = string.Empty };
                result.Reason = ValidateHarpoon(request, controller);
                if (result.Reason.Length == 0)
                {
                    result.Accepted = true;
                    controller.CooldownEnd = Time + _harpoonConfig.Cooldown;
                    int shooter = Find(request.PlayerId);
                    float2 origin = _heroes[shooter].Pos;
                    foreach (HistoricalHero hero in _historicalHeroes)
                    {
                        if (hero.Id == request.PlayerId)
                        {
                            origin = hero.Position;
                        }
                    }

                    result.Origin = origin;
                    result.TargetId = HarpoonRay.Cast(origin, request.Direction, _harpoonConfig.Range,
                        request.PlayerId, _historicalHeroes, Room ?? _harpoonBounds, out result.End);
                    int target = Find(result.TargetId);
                    if (target >= 0)
                    {
                        HistoricalHero historical = _historicalHeroes.Find(hero => hero.Id == result.TargetId);
                        if (_heroes[target].SpawnId == historical.SpawnId && _heroes[target].Alive)
                        {
                            int damage = Combat.Combat.ApplyHit(ref _heroes[target], _heroes[shooter], _harpoonConfig.Damage, IsRoom);
                            result.DamageApplied = damage;
                            if (damage > 0)
                            {
                                _heroes[shooter].HookHits++;
                                _damage.Add(new HeroDamaged(result.TargetId, request.PlayerId, damage, _heroes[target].Hp, Time));
                                if (!_heroes[target].Alive)
                                {
                                    _deaths.Add(new HeroDied(result.TargetId, request.PlayerId, Time));
                                }
                            }
                        }
                    }
                }

                _harpoonResults.Add(result);
            }
        }

        private string ValidateHarpoon(HarpoonRequest request, HarpoonController controller)
        {
            if (request.Epoch != controller.Epoch)
            {
                return "Stale session epoch";
            }

            if (!CanPlay || !TryGetHero(request.PlayerId, out var shooter) || !shooter.Alive || shooter.IsPulled
                || shooter.HookActive || shooter.HasPendingThrow)
            {
                return "Harpoon is unavailable";
            }

            if (Time < controller.CooldownEnd)
            {
                return "Harpoon cooldown is active";
            }

            if (!math.all(math.isfinite(request.Direction)) || !math.isfinite(math.lengthsq(request.Direction))
                || math.lengthsq(request.Direction) < 1e-12f || !double.IsFinite(request.ViewTime)
                || request.ViewTime > Time || Time - request.ViewTime > _harpoonConfig.MaximumRewind)
            {
                return "Invalid harpoon time or direction";
            }

            double sampleTime = HarpoonMode == HarpoonMode.Rewind ? request.ViewTime : Time;
            if (!_hitboxHistory.TrySample(sampleTime, _historicalHeroes)
                || !_historicalHeroes.Exists(hero => hero.Id == shooter.Id && hero.Alive && hero.SpawnId == shooter.SpawnId))
            {
                return "Harpoon history is unavailable";
            }

            return string.Empty;
        }
    }
}
