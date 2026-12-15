using Mirror;
using UnityEngine;

namespace Game.Net
{
    public sealed class LoadObserverNet : NetworkBehaviour
    {
        [SyncVar(hook = nameof(OnPositionChanged))] private Vector2 _arenaPosition;
        private Vector2 _direction;
        private double _nextCommand;
        private double _lastCommand;
        public Vector2 ArenaPosition => _arenaPosition;

        public override void OnStartClient()
        {
            ApplyPosition();
        }

        private void Update()
        {
            if (!isLocalPlayer || !NetworkClient.ready || NetworkTime.time < _nextCommand)
            {
                return;
            }

            _nextCommand = NetworkTime.time + 0.1;
            var manager = NetworkManager.singleton as LoadTestNetworkManager;
            Vector2 direction = Vector2.zero;
            if (manager != null && manager.Settings.Route)
            {
                direction = new Vector2(Mathf.Sin((float)NetworkTime.time / 8), Mathf.Cos((float)NetworkTime.time / 8));
            }

            CmdDirection(direction);
        }

        [Command]
        private void CmdDirection(Vector2 direction)
        {
            if (!SessionSerialization.Finite(direction) || direction.sqrMagnitude > 1.01f
                || NetworkTime.time - _lastCommand < 0.05)
            {
                return;
            }

            _lastCommand = NetworkTime.time;
            _direction = Vector2.ClampMagnitude(direction, 1);
        }

        public void StepServer(float delta)
        {
            Vector2 next = _arenaPosition + _direction * (15 * delta);
            _arenaPosition = new Vector2(Mathf.Clamp(next.x, -99, 99), Mathf.Clamp(next.y, -99, 99));
            ApplyPosition();
        }

        private void OnPositionChanged(Vector2 previous, Vector2 current)
        {
            ApplyPosition();
        }

        private void ApplyPosition()
        {
            transform.localPosition = new Vector3(_arenaPosition.x, 1, _arenaPosition.y);
        }
    }
}
