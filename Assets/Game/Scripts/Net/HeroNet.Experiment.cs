using Mirror;
using Unity.Mathematics;
using UnityEngine;

namespace Game.Net
{
    public sealed partial class HeroNet
    {
        private readonly MovementExperimentRoute _experimentRoute = new();
        private double _experimentStart = double.NaN;
        private Vector2 _experimentOrigin;

        private void ConfigureExperiment()
        {
            var manager = NetworkManager.singleton as PudgeNetworkManager;
            NetworkExperimentSettings settings = manager?.Experiment;
            if (settings == null)
            {
                return;
            }

            _predictionEnabled = settings.Prediction;
            _movementSendRate = settings.InputRate;
            _movementSnapshotRate = settings.SnapshotRate;
        }

        private void UpdateExperimentRoute()
        {
            var manager = NetworkManager.singleton as PudgeNetworkManager;
            if (manager?.Experiment?.Route != true)
            {
                return;
            }

            if (!CanAct || !_movement.Ready || !_alive || _isPulled)
            {
                _experimentStart = double.NaN;
                _experimentRoute.Reset();
                return;
            }

            if (double.IsNaN(_experimentStart))
            {
                _experimentStart = NetworkTime.time;
                Vector3 position = DisplayPosition;
                _experimentOrigin = new Vector2(position.x, position.z);
            }

            Vector3 current = DisplayPosition;
            if (_experimentRoute.TryTarget(
                NetworkTime.time - _experimentStart,
                _experimentOrigin,
                new Vector2(current.x, current.z),
                out Vector2 target))
            {
                MoveTo(new float2(target.x, target.y));
            }
        }
    }
}
