using System;
using Mirror.Discovery;
using UnityEngine;
using Mirror;
using Game.Core.Match;
using System.Net;

namespace Game.Net
{
    [DisallowMultipleComponent]
    public sealed class LanDiscovery : NetworkDiscoveryBase<ServerRequest, LanRoomResponse>
    {
        // Stable across installations; the authenticator checks the wire protocol separately.
        public const long GameHandshake = 0x50574441524C4132;
        public ServerFoundUnityEvent<LanRoomResponse> OnServerFound = new();
        private readonly LanServerList _servers = new();
        public LanServerList Results => _servers;
        public bool IsSearching
        {
            get; private set;
        }

        private void Awake()
        {
            secretHandshake = GameHandshake;
            OnServerFound ??= new ServerFoundUnityEvent<LanRoomResponse>();
            OnServerFound.AddListener(OnFound);
        }

#if UNITY_EDITOR
        public override void OnValidate()
        {
            secretHandshake = GameHandshake;
            base.OnValidate();
        }
#endif

        public void Search()
        {
            _servers.Clear();
            IsSearching = false;
            try
            {
                StartDiscovery();
                IsSearching = true;
            }
            catch
            {
                StopDiscovery();
                throw;
            }
        }

        public void StopSearch()
        {
            IsSearching = false;
            _servers.Clear();
            if (this != null)
            {
                StopDiscovery();
            }
        }

        private void Update()
        {
            if (IsSearching)
            {
                _servers.RemoveExpired(Time.realtimeSinceStartupAsDouble);
            }
        }

        protected override ServerRequest GetRequest()
        {
            return new ServerRequest();
        }

        protected override LanRoomResponse ProcessRequest(ServerRequest request, IPEndPoint endpoint)
        {
            var manager = GetComponent<PudgeNetworkManager>();
            return new LanRoomResponse
            {
                serverId = ServerId,
                uri = transport.ServerUri(),
                Protocol = Game.Core.NetworkProtocol.ProtocolVersion,
                Mode = manager.HostedGameMode,
                Phase = MatchStateNet.Active?.Summary.Phase ?? MatchPhase.Lobby,
                Occupied = (byte)manager.Roster.Players.Count,
                HasPassword = manager.Roster.HasPassword
            };
        }

        protected override void ProcessResponse(LanRoomResponse response, IPEndPoint endpoint)
        {
            response.EndPoint = endpoint;
            OnServerFound.Invoke(response);
        }

        private void OnFound(LanRoomResponse response)
        {
            if (!IsSearching || response.uri == null || response.uri.Scheme != "kcp" || response.uri.Port != 7777)
            {
                return;
            }

            if (response.EndPoint == null || response.Occupied > 4
                || !Enum.IsDefined(typeof(GameMode), response.Mode) || !Enum.IsDefined(typeof(MatchPhase), response.Phase))
            {
                return;
            }

            _servers.Observe(response.serverId, response.EndPoint.Address.ToString(), Time.realtimeSinceStartupAsDouble,
                response.Protocol, response.Mode, response.Phase, response.Occupied, response.HasPassword);
        }
    }

    public struct LanRoomResponse : NetworkMessage
    {
        public long serverId;
        public Uri uri;
        public int Protocol;
        public GameMode Mode;
        public MatchPhase Phase;
        public byte Occupied;
        public bool HasPassword;
        [NonSerialized] public IPEndPoint EndPoint;
    }
}
