using Game.Core.Combat;
using Mirror;
using Unity.Mathematics;
using UnityEngine;

namespace Game.Net
{
    public sealed partial class HeroNet
    {
        [SyncVar] private HarpoonMode _harpoonMode;
        [SyncVar] private double _harpoonCooldownEnd;
        private uint _nextHarpoonRequest;
        private double _harpoonRequestWindow;
        private int _harpoonRequestsInWindow;
        public HarpoonMode LaboratoryWeapon => _harpoonMode;
        public System.Action LaboratoryWeaponCycle => CycleLaboratoryWeapon;
        public bool CanSelectLaboratoryWeapon => Debug.isDebugBuild
            && NetworkManager.singleton is PudgeNetworkManager manager && manager.Experiment != null
            && isServer && isLocalPlayer && MatchStateNet.Active?.Summary.Phase == Game.Core.Match.MatchPhase.Lobby;

        public Transform ViewArenaRoot => transform.parent;
        public int HarpoonAttempts { get; private set; }
        public int HarpoonAccepted { get; private set; }
        public int HarpoonHits { get; private set; }
        public int HarpoonRejected { get; private set; }
        public static event System.Action<HeroNet, Vector2, Vector2> HarpoonTrace;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetHarpoonTrace()
        {
            HarpoonTrace = null;
        }

        public void CycleLaboratoryWeapon()
        {
            if (isLocalPlayer)
            {
                CmdCycleLaboratoryWeapon();
            }
        }

        [Command]
        private void CmdCycleLaboratoryWeapon()
        {
            var manager = NetworkManager.singleton as PudgeNetworkManager;
            if (OwnsHero(connectionToClient) && connectionToClient == NetworkServer.localConnection
                && manager?.Experiment != null && MatchStateNet.Active?.Summary.Phase == Game.Core.Match.MatchPhase.Lobby)
            {
                var mode = (HarpoonMode)(((int)_serverCommands.Simulation.HarpoonMode + 1) % 3);
                _serverCommands.Simulation.ConfigureHarpoon(mode, Game.Core.Configs.HarpoonConfigData.Default);
                _harpoonMode = mode;
            }
        }

        private void ThrowHarpoon(float2 direction)
        {
            if (!isLocalPlayer || !NetworkClient.ready || !CanAct || !_alive || _isPulled
                || NetworkTime.time < _harpoonCooldownEnd || _nextHarpoonRequest == uint.MaxValue)
            {
                return;
            }

            CmdHarpoon(new Vector2(direction.x, direction.y), NetworkTime.time, ++_nextHarpoonRequest, _sessionEpoch);
        }

        [Command(requiresAuthority = false)]
        private void CmdHarpoon(Vector2 direction, double viewTime, uint requestId, uint epoch,
            NetworkConnectionToClient sender = null)
        {
            if (!OwnsHero(sender) || epoch != _sessionEpoch)
            {
                return;
            }

            if (NetworkTime.time - _harpoonRequestWindow >= 1)
            {
                _harpoonRequestWindow = NetworkTime.time;
                _harpoonRequestsInWindow = 0;
            }

            _harpoonRequestsInWindow++;
            if (_harpoonRequestsInWindow > 10)
            {
                return;
            }

            var request = new HarpoonRequest
            {
                PlayerId = _sessionPlayerId,
                RequestId = requestId,
                Epoch = epoch,
                Direction = new float2(direction.x, direction.y),
                ViewTime = viewTime
            };
            if (!_serverCommands.Simulation.QueueHarpoon(request, out string reason))
            {
                TargetHarpoonResult(sender, requestId, epoch, false, false, reason);
            }
        }

        internal void PublishHarpoon(HarpoonResult result)
        {
            if (result.Request.Epoch != _sessionEpoch)
            {
                return;
            }

            if (connectionToClient != null)
            {
                TargetHarpoonResult(connectionToClient, result.Request.RequestId, result.Request.Epoch,
                    result.Accepted, result.DamageApplied > 0, result.Reason);
            }

            if (result.Accepted)
            {
                RpcHarpoonTrace(new Vector2(result.Origin.x, result.Origin.y), new Vector2(result.End.x, result.End.y));
            }
        }

        [TargetRpc]
        private void TargetHarpoonResult(NetworkConnectionToClient target, uint requestId, uint epoch,
            bool accepted, bool hit, string reason)
        {
            if (!isLocalPlayer || epoch != _sessionEpoch)
            {
                return;
            }

            HarpoonAttempts++;
            if (accepted)
            {
                HarpoonAccepted++;
                if (hit)
                {
                    HarpoonHits++;
                }
            }
            else
            {
                HarpoonRejected++;
            }

            _actionResults.OnNext(new ActionResult(ActionKind.Harpoon, requestId, epoch, accepted, reason));
        }

        [ClientRpc]
        private void RpcHarpoonTrace(Vector2 origin, Vector2 end)
        {
            HarpoonTrace?.Invoke(this, origin, end);
        }
    }
}
