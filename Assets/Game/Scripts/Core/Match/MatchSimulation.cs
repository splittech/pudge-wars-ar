using System;
using System.Collections.Generic;
using Game.Core.Commands;
using Game.Core.Combat;
using Game.Core.Configs;
using Game.Core.Events;
using Game.Core.Geometry;
using Game.Core.Hero;
using Game.Core.Hook;
using Unity.Mathematics;

namespace Game.Core.Match
{
    public sealed partial class MatchSimulation
    {
        private readonly struct Intent
        {
            public readonly uint Id;
            public readonly float2 Value;
            public readonly bool Throw;

            public Intent(uint id, float2 value, bool isThrow)
            {
                Id = id;
                Value = value;
                Throw = isThrow;
            }
        }

        private HeroState[] _heroes;
        private HookState[] _hooks;
        private readonly ArenaConfigData _arena;
        private readonly HeroConfigData _heroConfig;
        private readonly HookConfigData _hookConfig;
        private readonly Queue<Intent> _intents = new(32);
        private readonly List<HookThrown> _throws = new(8);
        private readonly List<HookHit> _hits = new(8);
        private readonly List<HookClash> _clashes = new(8);
        private readonly List<HeroDamaged> _damage = new(8);
        private readonly List<HeroDied> _deaths = new(8);

        public int HeroCount => _heroes.Length;
        public float HeroMoveSpeed => _heroConfig.MoveSpeed;
        public float HeroTurnSpeed => _heroConfig.TurnSpeed;
        public uint TickCount { get; private set; }
        public double Time { get; private set; }

        public IReadOnlyList<HookThrown> Throws => _throws;
        public IReadOnlyList<HookHit> Hits => _hits;
        public IReadOnlyList<HookClash> Clashes => _clashes;
        public IReadOnlyList<HeroDamaged> Damage => _damage;
        public IReadOnlyList<HeroDied> Deaths => _deaths;
        public HeroState GetHero(int index) => _heroes[index];
        public HookState GetHook(int index) => _hooks[index];

        public MatchSimulation(
            ArenaConfigData arena,
            HeroConfigData heroConfig,
            HookConfigData hookConfig,
            HeroState[] heroes,
            double initialTime = 0)
        {
            if (heroes == null || !math.isfinite(initialTime))
                throw new ArgumentException("Heroes and a finite initial timestamp are required.");

            if (!math.isfinite(hookConfig.Speed) || hookConfig.Speed <= 0 ||
                !math.isfinite(hookConfig.Range) || hookConfig.Range <= 0 ||
                !math.isfinite(hookConfig.Radius) || hookConfig.Radius < 0 ||
                !math.isfinite(hookConfig.Cooldown) || hookConfig.Cooldown < 0 ||
                !math.isfinite(heroConfig.MoveSpeed) || heroConfig.MoveSpeed < 0)
            {
                throw new ArgumentException("Simulation configuration is invalid.");
            }

            _arena = arena;
            _heroConfig = heroConfig;
            _hookConfig = hookConfig;
            _heroes = (HeroState[])heroes.Clone();
            _hooks = new HookState[heroes.Length];

            Time = initialTime;

            for (int i = 0; i < heroes.Length; i++)
            {
                _heroes[i].SpawnId = 1;
                if (_heroes[i].Id == 0 || !math.all(math.isfinite(_heroes[i].Pos)))
                    throw new ArgumentException("Heroes require unique nonzero IDs and finite positions.");

                for (int j = 0; j < i; j++)
                {
                    if (_heroes[i].Id == _heroes[j].Id)
                        throw new ArgumentException("Duplicate hero ID.");
                }

                var bounds = ArenaBounds.ForTeam(arena, _heroes[i].Team, _heroes[i].Radius);
                _heroes[i].Pos = Geo2D.ClampToRect(_heroes[i].Pos, bounds);
                _heroes[i].MoveTarget = _heroes[i].Pos;
                InitializeFacing(ref _heroes[i]);
                InitializeHookStats(ref _heroes[i]);
                _hooks[i].OwnerId = _heroes[i].Id;
            }
        }

        public void Enqueue(MoveIntent intent)
        {
            _intents.Enqueue(new Intent(intent.PlayerId, intent.ArenaPoint, false));
        }

        public void Enqueue(ThrowHookIntent intent)
        {
            _intents.Enqueue(new Intent(intent.PlayerId, intent.Direction, true));
        }

        public void AddHero(HeroState hero)
        {
            hero.SpawnId = 1;
            if (hero.Id == 0 || Find(hero.Id) >= 0 || !math.all(math.isfinite(hero.Pos)) ||
                !math.isfinite(hero.Radius) || hero.Radius < 0)
            {
                throw new ArgumentException("A unique nonzero ID and finite position and radius are required.", nameof(hero));
            }

            hero.Pos = Geo2D.ClampToRect(hero.Pos, ArenaBounds.ForTeam(_arena, hero.Team, hero.Radius));
            hero.MoveTarget = hero.Pos;

            InitializeFacing(ref hero);
            InitializeHookStats(ref hero);

            if (Rules != null)
                hero.Gold = _economy.StartGold;

            int index = _heroes.Length;

            Array.Resize(ref _heroes, index + 1);
            Array.Resize(ref _hooks, index + 1);

            _heroes[index] = hero;
            _hooks[index] = new HookState { OwnerId = hero.Id };
        }

        public bool TryGetHero(uint playerId, out HeroState hero)
        {
            int index = Find(playerId);
            hero = index >= 0 ? _heroes[index] : default;
            return index >= 0;
        }

        public void StopMovement(uint playerId)
        {
            int index = Find(playerId);
            if (index >= 0)
            {
                _heroes[index].MoveTarget = _heroes[index].Pos;
                _heroes[index].HasPendingThrow = false;
            }

            // Discard queued input from the disconnected controller, preserving other players' order.
            int count = _intents.Count;
            for (int i = 0; i < count; i++)
            {
                Intent intent = _intents.Dequeue();

                if (intent.Id != playerId)
                    _intents.Enqueue(intent);
            }
        }

        public bool RemoveHero(uint playerId)
        {
            int index = Find(playerId);
            if (index < 0)
            {
                return false;
            }

            StopMovement(playerId);

            int pulled = Find(_hooks[index].TargetId);
            if (_hooks[index].Phase == HookPhase.Pulling && pulled >= 0)
            {
                _heroes[pulled].IsPulled = false;
                _heroes[pulled].MoveTarget = _heroes[pulled].Pos;
            }

            for (int i = 0; i < _hooks.Length; i++)
            {
                if (_hooks[i].Phase == HookPhase.Pulling && _hooks[i].TargetId == playerId)
                {
                    HookSimulation.Turn(ref _hooks[i], HookPhase.Retracting, Time);
                    _hooks[i].TargetId = 0;
                }
            }

            Array.Copy(_heroes, index + 1, _heroes, index, _heroes.Length - index - 1);
            Array.Copy(_hooks, index + 1, _hooks, index, _hooks.Length - index - 1);
            Array.Resize(ref _heroes, _heroes.Length - 1);
            Array.Resize(ref _hooks, _hooks.Length - 1);
            return true;
        }

        public void Step(float dt) => Step(dt, Time);

        public void Step(float dt, double stepStartTime)
        {
            if (!math.isfinite(dt) || dt <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(dt));
            }

            if (!math.isfinite(stepStartTime) || stepStartTime < Time)
            {
                throw new ArgumentOutOfRangeException(nameof(stepStartTime));
            }

            Time = stepStartTime;
            TickCount++;
            _throws.Clear();
            _hits.Clear();
            _clashes.Clear();
            _damage.Clear();
            _deaths.Clear();
            _harpoonResults.Clear();
            if (Rules != null)
            {
                AdvanceRules();
                if (Rules.Phase != MatchPhase.Playing)
                {
                    while (_harpoonQueue.Count > 0)
                    {
                        HarpoonRequest request = _harpoonQueue.Dequeue();
                        _harpoonControllers[request.PlayerId].Pending = false;
                        _harpoonResults.Add(new Combat.HarpoonResult
                        {
                            Request = request,
                            Reason = "Match is not playing",
                            ServerTime = Time
                        });
                    }
                    ResolveHeroOverlaps();
                    _intents.Clear();
                    Time += dt;
                    return;
                }
                RespawnHeroes();
            }
            while (_intents.Count > 0)
            {
                Intent intent = _intents.Dequeue();
                int index = Find(intent.Id);
                if (index < 0 || !math.all(math.isfinite(intent.Value)) ||
                    !_heroes[index].Alive || _heroes[index].IsPulled)
                {
                    continue;
                }

                if (intent.Throw)
                {
                    if (_hooks[index].Phase == HookPhase.Idle && Time >= _heroes[index].HookCooldownEnd
                        && math.lengthsq(intent.Value) >= 1e-12f && math.isfinite(math.lengthsq(intent.Value)))
                    {
                        _heroes[index].MoveTarget = _heroes[index].Pos;
                        _heroes[index].PendingThrowDirection = math.normalize(intent.Value);
                        _heroes[index].HasPendingThrow = true;
                    }
                }
                else if (_hooks[index].Phase == HookPhase.Idle)
                {
                    _heroes[index].HasPendingThrow = false;
                    _heroes[index].MoveTarget = Geo2D.ClampToRect(intent.Value,
                        MovementBounds(_heroes[index].Pos, _heroes[index].Radius));
                }
            }
            ResolveHeroOverlaps();
            for (int i = 0; i < _heroes.Length; i++)
            {
                ref HeroState hero = ref _heroes[i];
                hero.HookActive = _hooks[i].Phase != HookPhase.Idle;
                if (!hero.HasPendingThrow || !hero.Alive || hero.IsPulled || hero.HookActive)
                {
                    continue;
                }

                if (_heroConfig.TurnSpeed == 0)
                {
                    HeroFacing.Turn(ref hero, hero.PendingThrowDirection, 0, dt);
                }

                if (HeroFacing.IsAligned(hero.Facing, hero.PendingThrowDirection)
                    && HookSimulation.TryThrow(ref _hooks[i], hero, hero.PendingThrowDirection, Time))
                {
                    hero.HasPendingThrow = false;
                    hero.HookActive = true;
                    _throws.Add(new HookThrown(hero.Id, hero.Pos, _hooks[i].Dir, Time));
                }
            }

            PrepareHeroMotion(dt);
            Time += dt;
            StepFlyingHooks(dt);
            ApplyTerritoryDamage();
            StepHarpoons();
            if (Rules != null)
            {
                ApplyMatchRules();
            }

            ResolveHeroOverlaps();
            for (int i = 0; i < _heroes.Length; i++)
            {
                _heroes[i].HookActive = _hooks[i].Phase != HookPhase.Idle;
                if (!_heroes[i].Alive || _heroes[i].IsPulled)
                {
                    _heroes[i].HasPendingThrow = false;
                }
            }
        }

        private static void InitializeFacing(ref HeroState hero)
        {
            float2 initial = hero.Team == Team.A ? new float2(1, 0) : new float2(-1, 0);
            hero.Facing = math.normalizesafe(hero.Facing, initial);
            hero.HasPendingThrow = false;
            hero.HookActive = false;
        }

        private int Find(uint id)
        {
            for (int i = 0; i < _heroes.Length; i++)
            {
                if (_heroes[i].Id == id)
                {
                    return i;
                }
            }

            return -1;
        }
    }
}
