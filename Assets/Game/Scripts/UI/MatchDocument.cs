using System.Collections.Generic;
using Game.UI.Foundation;
using UnityEngine;
using UnityEngine.UIElements;

namespace Game.UI
{
    public sealed class MatchDocument : DocumentView
    {
        private readonly Dictionary<uint, ProgressBar> _bars = new();
        private readonly HashSet<uint> _visibleBars = new();
        private Camera _camera;

        public MatchViewModel ViewModel => (MatchViewModel)Model;

        protected override void BindElements()
        {
            Element<VisualElement>("worldBars").Clear();
            _bars.Clear();
            MatchViewModel model = ViewModel;
            Visible("recovery", model.RecoveryVisible);
            Text("recoveryMessage", model.RecoveryMessage);
            Enabled("retryConnection", model.CanRetry);
            Button("retryConnection", model.RetryConnection);
            Button("leaveRecovery", model.LeaveRecovery);
            Visible("trainingPanel", model.TrainingVisible);
            Visible("lobby", model.LobbyVisible);
            Observe(model.LobbyVisible, visible =>
            {
                Element<VisualElement>("matchScreen").EnableInClassList("lobby-background", visible);
            });
            Visible("results", model.ResultsVisible);
            Visible("hud", model.HudVisible);
            Text("trainingStatus", model.TrainingStatus);
            Text("timer", model.Timer);
            Text("hookLevel", model.HookLevelText);
            Text("countdown", model.Countdown);
            Text("feed", model.Feed);
            Text("score", model.Score);
            Text("teamA", model.TeamA);
            Text("teamB", model.TeamB);
            Text("gameMode", model.ModeText);
            Visible("selectA", model.TeamControlsVisible);
            Visible("selectB", model.TeamControlsVisible);
            Text("ready", model.ReadyText);
            Text("gold", model.Gold);
            Text("actionFeedback", model.ActionFeedback);
            Text("laboratoryWeapon", model.LaboratoryWeaponText);
            Visible("laboratoryWeapon", model.LaboratoryControlsVisible);
            Button("laboratoryWeapon", model.CycleLaboratoryWeapon);
            Text("statistics", model.Statistics);
            VisualElement cooldown = Element<VisualElement>("cooldown");
            cooldown.generateVisualContent -= DrawCooldown;
            cooldown.generateVisualContent += DrawCooldown;
            Observe(model.Cooldown, value => cooldown.MarkDirtyRepaint());
            Visible("start", model.StartVisible);
            Enabled("start", model.CanStart);
            Visible("rematch", model.HostActionsVisible);
            Visible("returnToLobby", model.HostActionsVisible);
            Text("buyHook", model.HookUpgradeText);
            Text("hookStats", model.HookStatsText);
            Enabled("buyHook", model.CanBuyHook);
            Button("buyHook", model.BuyHook);
            Button("selectA", model.SelectTeamA);
            Button("selectB", model.SelectTeamB);
            Button("ready", model.ToggleReady);
            Visible("addBot", model.BotControlsVisible);
            Visible("removeBot", model.BotControlsVisible);
            Button("addBot", model.AddBot);
            Text("autoFill", model.AutoFillText);
            Visible("autoFill", model.BotControlsVisible);
            Button("autoFill", model.ToggleAutoFill);
            Button("removeBot", model.RemoveBot);
            Button("start", model.StartMatch);
            Button("rematch", model.Rematch);
            Button("returnToLobby", model.ReturnToLobby);
            Button("leave", model.Leave);
            Button("lobbyLeave", model.Leave);
            Observe(model.LobbyVisible, visible =>
            {
                Element<Button>("leave").EnableInClassList("hidden", visible);
            });
            Button("resetTraining", model.ResetTraining);
        }

        private void DrawCooldown(MeshGenerationContext context)
        {
            VisualElement element = context.visualElement;
            Vector2 center = element.contentRect.center;
            float radius = Mathf.Min(element.contentRect.width, element.contentRect.height) * 0.5f - 5f;
            Painter2D painter = context.painter2D;
            painter.lineWidth = 5f;

            DrawRing(painter, center, radius, 1f, new Color(1f, 1f, 1f, 0.2f));
            DrawRing(painter, center, radius, Mathf.Clamp01(ViewModel.Cooldown.Value), Color.white);
        }

        private static void DrawRing(
            Painter2D painter,
            Vector2 center,
            float radius,
            float progress,
            Color color)
        {
            if (progress <= 0f || radius <= 0f)
            {
                return;
            }

            painter.strokeColor = color;
            painter.BeginPath();
            painter.MoveTo(center + new Vector2(0f, -radius));
            int segments = Mathf.CeilToInt(64f * progress);

            for (int i = 1; i <= segments; i++)
            {
                float angle = (progress * i / segments * 360f - 90f) * Mathf.Deg2Rad;
                painter.LineTo(center + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * radius);
            }

            painter.Stroke();
        }
        protected override void UpdateView()
        {
            if (Root?.panel == null)
            {
                return;
            }

            if (_camera == null || !_camera.isActiveAndEnabled)
            {
                _camera = Camera.main;

                if (_camera == null && Camera.allCamerasCount > 0)
                {
                    _camera = Camera.allCameras[0];
                }
            }

            _visibleBars.Clear();

            if (_camera != null)
            {
                foreach (WorldHealthBar state in ViewModel.HealthBars.Value)
                {
                    Vector3 screen = _camera.WorldToScreenPoint(state.Position);

                    if (screen.z <= 0)
                    {
                        continue;
                    }

                    if (!_bars.TryGetValue(state.PlayerId, out ProgressBar bar))
                    {
                        bar = new ProgressBar
                        {
                            name = "world_" + state.PlayerId,
                            lowValue = 0,
                            highValue = 1,
                            pickingMode = PickingMode.Ignore
                        };
                        bar.AddToClassList("world-health");
                        Element<VisualElement>("worldBars").Add(bar);
                        _bars.Add(state.PlayerId, bar);
                    }

                    Vector2 point = RuntimePanelUtils.ScreenToPanel(
                        Root.panel,
                        new Vector2(screen.x, Screen.height - screen.y));
                    bar.style.translate = new Translate(point.x - 50, point.y, 0);
                    bar.value = state.Health;
                    bar.EnableInClassList("hidden", false);
                    _visibleBars.Add(state.PlayerId);
                }
            }

            foreach (KeyValuePair<uint, ProgressBar> entry in _bars)
            {
                if (!_visibleBars.Contains(entry.Key))
                {
                    entry.Value.EnableInClassList("hidden", true);
                }
            }
        }
    }
}
