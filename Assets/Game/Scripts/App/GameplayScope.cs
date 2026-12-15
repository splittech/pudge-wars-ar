using Game.Localization;
using Game.Input.Gestures;
using Game.Input.Routing;
using Game.Presentation;
using Game.Net;
using Game.UI;
using Game.Core.Configs;
using Game.Core.Hero;
using Game.Core.Match;
using Mirror;
using UnityEngine;
using VContainer;
using VContainer.Unity;

namespace Game.App
{
    public class GameplayScope : LifetimeScope
    {
        [SerializeField] private OfflineSimulationDriver _offlineDriver;
        [SerializeField] private FlatArenaSpace _arenaSpace;
        [SerializeField] private PlayableArenaView _arenaView;
        [SerializeField] private Transform _arenaRoot;
        [SerializeField] private ArenaPlacementFlow _placementFlow;
        [SerializeField] private PlacementDocument _placementDocument;
        [SerializeField] private MatchDocument _matchDocument;

        protected override void Configure(IContainerBuilder builder)
        {
            if (NetworkServer.active || NetworkClient.active)
            {
                builder.RegisterInstance(_arenaRoot);
                builder.Register(resolver =>
                {
                    var simulation = new MatchSimulation(resolver.Resolve<ArenaConfig>().ToData(),
                        resolver.Resolve<HeroConfig>().ToData(), resolver.Resolve<HookConfig>().ToData(),
                        System.Array.Empty<HeroState>());
                    simulation.ConfigureRules(resolver.Resolve<MatchConfig>().ToData(), resolver.Resolve<EconomyConfig>().ToData());
                    var manager = NetworkManager.singleton as PudgeNetworkManager;
                    if (manager?.Experiment != null)
                    {
                        simulation.ConfigureHarpoon(manager.Experiment.Weapon, HarpoonConfigData.Default);
                    }
                    return simulation;
                }, Lifetime.Scoped);
                builder.Register<MatchStateSink>(Lifetime.Scoped).AsSelf().As<IMatchStateSink>();
                builder.Register<ReconnectRegistry>(Lifetime.Scoped);
                builder.Register<LocalPlayerCommands>(Lifetime.Scoped).AsSelf().AsImplementedInterfaces();
                builder.Register(resolver => new ServerPlayerCommands(resolver.Resolve<MatchSimulation>(),
                    resolver.Resolve<ArenaConfig>()), Lifetime.Scoped);
                builder.RegisterEntryPoint<NetworkPrefabFactory>().AsSelf();
                builder.RegisterEntryPoint<ServerTickRunner>().AsSelf();
            }
            // Input. RegisterEntryPoint binds all implemented interfaces, including ITouchGestures.
            builder.RegisterEntryPoint<EnhancedTouchGestures>();
            builder.RegisterEntryPoint<TouchGesturesDebugLogger>();
            if (NetworkServer.active || NetworkClient.active)
            {
                builder.RegisterComponent(_offlineDriver).AsSelf();
            }
            else
            {
                builder.RegisterComponent(_offlineDriver).AsSelf().AsImplementedInterfaces();
            }

            builder.RegisterComponent(_arenaSpace).As<IArenaSpace>();
            builder.RegisterEntryPoint<InputRouter>().AsSelf();
            builder.RegisterComponent(_arenaView);
            builder.RegisterBuildCallback(resolver =>
            {
                _placementFlow.Initialize(
                    _arenaRoot,
                    _arenaSpace,
                    resolver.Resolve<ITouchGestures>(),
                    resolver.Resolve<InputRouter>(),
                    resolver.Resolve<InputConfig>(),
                    resolver.Resolve<ArenaConfig>());
                _placementDocument.ViewModel.Initialize(_placementFlow);
                _matchDocument.ViewModel.BindRecovery(resolver.Resolve<NetworkSessionController>());
                _matchDocument.ViewModel.Initialize(
                    resolver.Resolve<HeroConfig>().ToData(),
                    resolver.Resolve<HookConfig>().ToData(),
                    resolver.Resolve<EconomyConfig>().ToData(),
                    () => SceneUiNavigation.Navigate(this),
                    () => _offlineDriver.ResetSandbox(),
                    TrainingStatus);
                if (_arenaRoot.GetComponent<HarpoonTraceView>() == null)
                {
                    _arenaRoot.gameObject.AddComponent<HarpoonTraceView>();
                }
            });
        }

        private string TrainingStatus()
        {
            var simulation = _offlineDriver.Simulation;
            if (simulation == null)
            {
                return string.Empty;
            }

            var hero = simulation.GetHero(0);
            var dummy = simulation.GetHero(1);
            var hook = simulation.GetHook(0);
            return UiText.Get("training.status.dummy_hook_cooldown", dummy.Hp, hook.Phase, System.Math.Max(0, hero.HookCooldownEnd - simulation.Time));
        }
    }
}
