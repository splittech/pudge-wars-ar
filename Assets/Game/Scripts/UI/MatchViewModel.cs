using Game.Localization;
using System;
using System.Collections.Generic;
using System.Text;
using Game.Core.Configs;
using Game.Core.Economy;
using Game.Core.Match;
using Game.Net;
using Game.UI.Foundation;
using R3;
using UnityEngine;

namespace Game.UI
{
    [CreateAssetMenu(menuName = "Game/UI/Match ViewModel")]
    public sealed class MatchViewModel : UiViewModel
    {
        private HeroConfigData _heroConfig;
        private HookConfigData _hookConfig;
        private EconomyConfigData _economy;
        private Action _leave;
        private Action _reset;
        private Func<string> _training;
        private readonly Queue<string> _kills = new();
        private readonly List<WorldHealthBar> _healthBarsBuffer = new(4);
        private HeroNet _hero;
        private MatchStateNet _match;
        private MatchSummary _summary;
        private HeroStatus _status;
        private IDisposable _heroSubscriptions;
        private IDisposable _matchSubscriptions;
        private bool _initialized;
        private ReactiveProperty<string> _autoFillText;
        public ReactiveProperty<string> AutoFillText => _autoFillText ??= Property<string>(string.Empty);

        public void ToggleAutoFill()
        {
            if (!ReferenceEquals(_hero, null))
            {
                _hero.ToggleAutoFillAction.Invoke();
            }
        }
        private NetworkSessionController _recovery;
        private ReactiveProperty<bool> _recoveryVisible;
        public ReactiveProperty<bool> RecoveryVisible => _recoveryVisible ??= Property<bool>(false);
        private ReactiveProperty<bool> _canRetry;
        public ReactiveProperty<bool> CanRetry => _canRetry ??= Property<bool>(false);
        private ReactiveProperty<string> _recoveryMessage;
        public ReactiveProperty<string> RecoveryMessage => _recoveryMessage ??= Property<string>(string.Empty);

        public void BindRecovery(NetworkSessionController controller)
        {
            _recovery = controller;
        }

        public void RetryConnection()
        {
            _recovery?.RetryConnection();
        }

        public void LeaveRecovery()
        {
            _recovery?.LeaveRecovery();
        }
        private ReactiveProperty<string> _modeText;
        public ReactiveProperty<string> ModeText => _modeText ??= Property<string>(UiText.Get("match.mode.initial_team_duel"));
        private ReactiveProperty<bool> _teamControlsVisible;
        public ReactiveProperty<bool> TeamControlsVisible => _teamControlsVisible ??= Property<bool>(true);

        private ReactiveProperty<bool> _trainingVisible;
        public ReactiveProperty<bool> TrainingVisible => _trainingVisible ??= Property<bool>(false);

        private ReactiveProperty<bool> _lobbyVisible;
        public ReactiveProperty<bool> LobbyVisible => _lobbyVisible ??= Property<bool>(false);

        private ReactiveProperty<bool> _resultsVisible;
        public ReactiveProperty<bool> ResultsVisible => _resultsVisible ??= Property<bool>(false);

        private ReactiveProperty<bool> _hudVisible;
        public ReactiveProperty<bool> HudVisible => _hudVisible ??= Property<bool>(false);

        private ReactiveProperty<bool> _startVisible;
        public ReactiveProperty<bool> StartVisible => _startVisible ??= Property<bool>(false);

        private ReactiveProperty<bool> _botControlsVisible;
        public ReactiveProperty<bool> BotControlsVisible => _botControlsVisible ??= Property<bool>(false);

        private ReactiveProperty<bool> _canStart;
        public ReactiveProperty<bool> CanStart => _canStart ??= Property<bool>(false);

        private ReactiveProperty<bool> _hostActionsVisible;
        public ReactiveProperty<bool> HostActionsVisible => _hostActionsVisible ??= Property<bool>(false);

        private ReactiveProperty<string> _trainingStatus;
        public ReactiveProperty<string> TrainingStatus => _trainingStatus ??= Property<string>("");

        private ReactiveProperty<string> _timer;
        public ReactiveProperty<string> Timer => _timer ??= Property<string>("");

        private ReactiveProperty<string> _health;
        public ReactiveProperty<string> Health => _health ??= Property<string>("");

        private ReactiveProperty<string> _countdown;
        public ReactiveProperty<string> Countdown => _countdown ??= Property<string>("");

        private ReactiveProperty<string> _feed;
        public ReactiveProperty<string> Feed => _feed ??= Property<string>("");

        private ReactiveProperty<string> _score;
        public ReactiveProperty<string> Score => _score ??= Property<string>("");

        private ReactiveProperty<string> _teamA;
        public ReactiveProperty<string> TeamA => _teamA ??= Property<string>("");

        private ReactiveProperty<string> _teamB;
        public ReactiveProperty<string> TeamB => _teamB ??= Property<string>("");

        private ReactiveProperty<string> _readyText;
        public ReactiveProperty<string> ReadyText => _readyText ??= Property<string>("");

        private ReactiveProperty<string> _gold;
        public ReactiveProperty<string> Gold => _gold ??= Property<string>("");

        private ReactiveProperty<string> _actionFeedback;
        public ReactiveProperty<string> ActionFeedback => _actionFeedback ??= Property<string>(string.Empty);
        private ReactiveProperty<string> _laboratoryWeaponText;
        public ReactiveProperty<string> LaboratoryWeaponText => _laboratoryWeaponText ??= Property<string>(string.Empty);
        private ReactiveProperty<bool> _laboratoryControlsVisible;
        public ReactiveProperty<bool> LaboratoryControlsVisible => _laboratoryControlsVisible ??= Property<bool>(false);

        public void CycleLaboratoryWeapon()
        {
            if (!ReferenceEquals(_hero, null))
            {
                _hero.LaboratoryWeaponCycle.Invoke();
            }
        }

        private ReactiveProperty<string> _statistics;
        public ReactiveProperty<string> Statistics => _statistics ??= Property<string>("");

        private ReactiveProperty<float> _cooldown;
        public ReactiveProperty<float> Cooldown => _cooldown ??= Property<float>(0f);

        private ReactiveProperty<string> _hookLevelText;
        public ReactiveProperty<string> HookLevelText => _hookLevelText ??= Property<string>("");

        private ReactiveProperty<IReadOnlyList<WorldHealthBar>> _healthBars;
        public ReactiveProperty<IReadOnlyList<WorldHealthBar>> HealthBars => _healthBars ??= Property<IReadOnlyList<WorldHealthBar>>(Array.Empty<WorldHealthBar>());

        private ReactiveProperty<string> _hookUpgradeText;
        public ReactiveProperty<string> HookUpgradeText => _hookUpgradeText ??= Property<string>("");

        private ReactiveProperty<string> _hookStatsText;
        public ReactiveProperty<string> HookStatsText => _hookStatsText ??= Property<string>("");

        private ReactiveProperty<bool> _canBuyHook;
        public ReactiveProperty<bool> CanBuyHook => _canBuyHook ??= Property<bool>(false);

        public void Initialize(
            HeroConfigData hero,
            HookConfigData hook,
            EconomyConfigData economy,
            Action leave,
            Action reset,
            Func<string> training)
        {
            Disconnect();
            _heroConfig = hero;
            _hookConfig = hook;
            _economy = economy;
            _leave = leave;
            _reset = reset;
            _training = training;
            _initialized = true;
            Tick();
        }

        public override void Tick()
        {
            if (!_initialized)
            {
                return;
            }

            Bind();
            bool autoFill = !ReferenceEquals(_match, null) && _match.AutoFillEnabled;
            string autoFillKey = autoFill ? "lobby.autofill.on" : "lobby.autofill.off";
            AutoFillText.Value = UiText.Get(autoFillKey);
            RecoveryVisible.Value = _recovery?.IsRecovering == true;
            CanRetry.Value = _recovery?.CanRetry == true;
            RecoveryMessage.Value = UiText.Message(_recovery?.Message ?? string.Empty);
            LaboratoryControlsVisible.Value = !ReferenceEquals(_hero, null) && _hero.CanSelectLaboratoryWeapon;
            string weaponKey = "lab.weapon.projectile";
            if (!ReferenceEquals(_hero, null) && _hero.LaboratoryWeapon == Game.Core.Combat.HarpoonMode.Instant)
            {
                weaponKey = "lab.weapon.instant";
            }
            else if (!ReferenceEquals(_hero, null) && _hero.LaboratoryWeapon == Game.Core.Combat.HarpoonMode.Rewind)
            {
                weaponKey = "lab.weapon.rewind";
            }

            LaboratoryWeaponText.Value = UiText.Get(weaponKey);
            bool network = !ReferenceEquals(_match, null);
            TrainingVisible.Value = !network && !RecoveryVisible.Value;
            LobbyVisible.Value = network && _summary.Phase == MatchPhase.Lobby;
            ResultsVisible.Value = network && _summary.Phase == MatchPhase.Results;
            HudVisible.Value = network && (_summary.Phase == MatchPhase.Playing || _summary.Phase == MatchPhase.Countdown);
            if (!network)
            {
                TrainingStatus.Value = _training?.Invoke() ?? string.Empty;
            }

            if (!ReferenceEquals(_hero, null) && network)
            {
                double now = _hero.NetworkNow;
                double seconds = Math.Max(0, _summary.MatchEnd - now);
                Timer.Value = UiText.Get("hud.timer.minutes_seconds", (int)seconds / 60, (int)seconds % 60);
                Cooldown.Value = 1 - Mathf.Clamp01((float)(_hero.HookCooldownEnd - now) / Math.Max(0.001f, _hookConfig.Cooldown));
                if (_hero.Alive)
                {
                    Health.Value = UiText.Get("hud.health.current", _hero.Hp, _heroConfig.MaxHp);
                }
                else
                {
                    double respawnSeconds = Math.Max(0, _status.RespawnAt - now);
                    Health.Value = UiText.Get("hud.health.respawn_countdown", respawnSeconds);
                }

                int count = 0;

                if (_summary.Phase == MatchPhase.Countdown)
                {
                    count = Mathf.CeilToInt((float)Math.Max(0, _summary.CountdownEnd - now));
                }

                Countdown.Value = count > 0 ? count.ToString() : string.Empty;
            }
            else
            {
                Countdown.Value = string.Empty;
            }

            UpdateBars();
        }

        private void Bind()
        {
            if (!ReferenceEquals(_match, MatchStateNet.Active))
            {
                _matchSubscriptions?.Dispose();
                _matchSubscriptions = null;
                _match = MatchStateNet.Active;
                _kills.Clear();
                Feed.Value = string.Empty;
                if (!ReferenceEquals(_match, null))
                {
                    _matchSubscriptions = Disposable.Combine(
                        _match.State.Subscribe(value =>
                        {
                            if (_summary.Phase != value.Phase && (value.Phase == MatchPhase.Lobby || value.Phase == MatchPhase.Countdown))
                            {
                                _kills.Clear();
                                Feed.Value = string.Empty;
                            }
                            _summary = value;
                            ActionFeedback.Value = string.Empty;
                            RenderShop();
                            RenderScore();
                            RenderLobby();
                            RenderResults();
                        }),
                        _match.ContentRevision.Subscribe(_ =>
                        {
                            RenderScore();
                            RenderLobby();
                            RenderResults();
                        }),
                        _match.Events.Kills.Subscribe(value =>
                        {
                            _kills.Enqueue(UiText.Get("hud.feed.kill", PlayerName(value.KillerId), PlayerName(value.VictimId)));
                            while (_kills.Count > 4)
                            {
                                _kills.Dequeue();
                            }

                            Feed.Value = string.Join("\n", _kills);
                        }));
                }
            }
            if (ReferenceEquals(_hero, HeroNet.Local))
            {
                return;
            }

            _heroSubscriptions?.Dispose();
            _heroSubscriptions = null;
            _hero = HeroNet.Local;
            ActionFeedback.Value = string.Empty;
            if (!ReferenceEquals(_hero, null))
            {
                _heroSubscriptions = Disposable.Combine(
                    _hero.Health.Subscribe(value => Health.Value = UiText.Get("hud.health.changed", value, _heroConfig.MaxHp)),
                    _hero.Status.Subscribe(value =>
                    {
                        _status = value;
                        RenderShop();
                    }),
                    _hero.ActionResults.Subscribe(ShowActionResult));
            }

            RenderLobby();
        }

        private void RenderLobby()
        {
            if (ReferenceEquals(_match, null))
            {
                return;
            }

            BotControlsVisible.Value = _match.IsRoom && _match.IsHost;
            TeamA.Value = TeamText(Team.A);
            TeamB.Value = TeamText(Team.B);
            TeamControlsVisible.Value = !_match.IsRoom;
            ModeText.Value = _match.IsRoom ? UiText.Get("match.mode.room_free_for_all") : UiText.Get("match.mode.team_duel");
            if (_match.IsRoom)
            {
                var players = new StringBuilder(UiText.Get("lobby.heading.free_for_all"));
                foreach (PlayerInfo player in _match.PlayerRows)
                {
                    string readiness = player.Ready ? UiText.Get("lobby.player.ready") : UiText.Get("lobby.player.waiting");

                    if (!player.Connected)
                    {
                        readiness = UiText.Get("lobby.player.disconnected");
                    }
                    players.AppendLine(UiText.Get("lobby.player.room_row", player.Nickname, readiness));
                }

                TeamA.Value = players.ToString();
                TeamB.Value = UiText.Get("lobby.hint.room_alignment");
            }
            ReadyText.Value = IsReady() ? UiText.Get("lobby.action.mark_not_ready") : UiText.Get("lobby.action.mark_ready");
            StartVisible.Value = _match.IsHost;
            CanStart.Value = _match.CanStart;
            HostActionsVisible.Value = _match.IsHost;
        }

        private string TeamText(Team team)
        {
            string heading = team == Team.A ? UiText.Get("lobby.heading.team_a") : UiText.Get("lobby.heading.team_b");
            var text = new StringBuilder(heading);

            foreach (PlayerInfo player in _match.PlayerRows)
            {
                if (player.Team == team)
                {
                    string readiness = player.Ready ? UiText.Get("lobby.team_player.ready") : UiText.Get("lobby.player.waiting");

                    if (!player.Connected)
                    {
                        readiness = UiText.Get("lobby.team_player.disconnected");
                    }

                    text.AppendLine(UiText.Get("lobby.player.team_row", player.Nickname, readiness));
                }
            }

            return text.ToString();
        }

        private bool IsReady()
        {
            if (!ReferenceEquals(_match, null) && !ReferenceEquals(_hero, null))
            {
                foreach (PlayerInfo player in _match.PlayerRows)
                {
                    if (player.SessionPlayerId == _hero.SessionPlayerId)
                    {
                        return player.Ready;
                    }
                }
            }

            return false;
        }

        private void ShowActionResult(ActionResult result)
        {
            if (result.Kind != ActionKind.BuyUpgrade && result.Kind != ActionKind.Harpoon)
            {
                return;
            }

            if (result.Accepted)
            {
                string key = result.Kind == ActionKind.BuyUpgrade ? "shop.purchase.accepted" : "lab.harpoon.accepted";
                ActionFeedback.Value = UiText.Get(key);
            }
            else
            {
                ActionFeedback.Value = UiText.Message(result.Reason);
            }
        }

        private void RenderShop()
        {
            Gold.Value = UiText.Get("hud.gold.balance", _status.Gold);
            int level = _status.HookLevel;
            HookLevelText.Value = UiText.Get("shop.hook.level", level, _hookConfig.MaxLevel);
            bool max = level >= _hookConfig.MaxLevel || level >= _economy.UpgradePrices.Count;
            int price = 0;
            string priceText = UiText.Get("shop.upgrade.maximum_level");
            if (!max)
            {
                price = _economy.UpgradePrices[level];
                priceText = price.ToString();
            }

            HookUpgradeText.Value = UiText.Get("shop.upgrade.buy", priceText);
            HookStatsText.Value = UiText.Get("shop.hook.damage_and_speed", _status.Damage, _status.Speed)
                + UiText.Get("shop.hook.range_and_radius", _status.Range, _status.Radius);
            CanBuyHook.Value = _summary.Phase == MatchPhase.Playing && !max && _status.Gold >= price;
        }

        private string PlayerName(uint id)
        {
            if (id == 0)
            {
                return UiText.Get("match.player.environment");
            }

            if (!ReferenceEquals(_match, null))
            {
                foreach (PlayerMatchStats row in _match.StatRows)
                {
                    if (row.PlayerId == id)
                    {
                        return row.Nickname ?? id.ToString();
                    }
                }
            }

            return id.ToString();
        }

        private void RenderResults()
        {
            if (ReferenceEquals(_match, null))
            {
                return;
            }

            string heading = UiText.Get("results.heading.team_draw");

            if (_summary.Winner != MatchWinner.Draw)
            {
                heading = UiText.Get("results.heading.team_winner", _summary.Winner);
            }
            if (_match.IsRoom)
            {
                heading = UiText.Get("results.heading.room_draw");

                if (_summary.WinnerPlayerId != 0)
                {
                    heading = UiText.Get("results.heading.room_winner", PlayerName(_summary.WinnerPlayerId));
                }
            }
            var text = new StringBuilder(heading);
            if (_match.IsRoom)
            {
                text.AppendLine(UiText.Get("results.columns.room_statistics"));
            }
            else
            {
                text.AppendLine(UiText.Get("results.columns.team_statistics", _summary.ScoreA, _summary.ScoreB));
            }

            foreach (PlayerMatchStats row in _match.StatRows)
            {
                if (_match.IsRoom)
                {
                    text.AppendLine(UiText.Get("results.player.room_row", row.Nickname, row.Kills, row.Deaths, row.HookHits));
                }
                else
                {
                    text.AppendLine(UiText.Get(
                        "MatchViewModel.format6",
                        row.Nickname,
                        row.Team,
                        row.Kills,
                        row.Deaths,
                        row.Assists,
                        row.HookHits));
                }
            }

            Statistics.Value = text.ToString();
        }

        private void RenderScore()
        {
            if (ReferenceEquals(_match, null) || !_match.IsRoom)
            {
                Score.Value = UiText.Get("hud.score.team_duel", _summary.ScoreA, _summary.ScoreB);
                return;
            }

            var score = new StringBuilder();
            foreach (PlayerMatchStats row in _match.StatRows)
            {
                score.AppendLine(UiText.Get("hud.score.room_player", row.Nickname, row.Kills));
            }

            Score.Value = score.ToString();
        }

        private void UpdateBars()
        {
            _healthBarsBuffer.Clear();

            foreach (HeroNet hero in HeroNet.ClientHeroes)
            {
                if (ReferenceEquals(hero, null) || !hero.Alive || !hero.CanAct || !hero.IsViewAvailable)
                {
                    continue;
                }

                Vector3 position = hero.WorldViewPosition + Vector3.up * (1.8f * hero.ArenaScale);
                float health = Mathf.Clamp01((float)hero.Hp / _heroConfig.MaxHp);
                _healthBarsBuffer.Add(new WorldHealthBar(hero.SessionPlayerId, position, health));
            }

            IReadOnlyList<WorldHealthBar> current = HealthBars.Value;
            bool changed = current.Count != _healthBarsBuffer.Count;

            for (int i = 0; !changed && i < current.Count; i++)
            {
                changed = !current[i].Equals(_healthBarsBuffer[i]);
            }

            if (!changed)
            {
                return;
            }

            if (_healthBarsBuffer.Count == 0)
            {
                HealthBars.Value = Array.Empty<WorldHealthBar>();
            }
            else
            {
                HealthBars.Value = Array.AsReadOnly(_healthBarsBuffer.ToArray());
            }
        }

        public void Leave()
        {
            if (_recovery?.IsRecovering == true)
            {
                LeaveRecovery();
                return;
            }

            _leave?.Invoke();
        }

        public void ResetTraining()
        {
            _reset?.Invoke();
        }

        public void SelectTeamA()
        {
            _hero?.MatchActions?.SelectTeam(Team.A);
        }

        public void SelectTeamB()
        {
            _hero?.MatchActions?.SelectTeam(Team.B);
        }

        public void ToggleReady()
        {
            _hero?.MatchActions?.SetReady(!IsReady());
        }

        public void AddBot()
        {
            _hero?.MatchActions?.ChangeBots(true);
        }

        public void RemoveBot()
        {
            _hero?.MatchActions?.ChangeBots(false);
        }

        public void StartMatch()
        {
            _hero?.MatchActions?.StartMatch();
        }

        public void Rematch()
        {
            _hero?.MatchActions?.Rematch();
        }

        public void ReturnToLobby()
        {
            _hero?.MatchActions?.ReturnToLobby();
        }

        public void BuyHook()
        {
            _hero?.MatchActions?.BuyUpgrade(UpgradeId.Hook);
        }

        public override void Disconnect()
        {
            _initialized = false;
            _heroSubscriptions?.Dispose();
            _matchSubscriptions?.Dispose();
            _heroSubscriptions = null;
            _matchSubscriptions = null;
            _hero = null;
            _match = null;
            _leave = null;
            _reset = null;
            _training = null;
            _kills.Clear();
            HealthBars.Value = Array.Empty<WorldHealthBar>();
        }
    }
}
